using System;
using System.Numerics;

namespace Mag_ACClient.Physics
{
    /// <summary>
    /// Simulates a physical body (player or creature) in the AC world: gravity, friction, walkable slopes, step-up/step-down, cliff sliding, water blocking, and indoor EnvCell collision.
    /// </summary>
    public sealed class PhysicsBody
    {
        public uint CellId { get; set; }
        public Vector3 Origin { get; set; }
        public Quaternion Orientation { get; set; } = Quaternion.Identity;
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; set; }

        public float Scale { get; set; } = 1.0f;
        public float Radius { get; set; } = PhysicsConstants.DefaultPlayerRadius;
        public float Height { get; set; } = PhysicsConstants.DefaultPlayerHeight;
        public float StepUpHeight { get; set; } = PhysicsConstants.DefaultPlayerStepUp;
        public float StepDownHeight { get; set; } = PhysicsConstants.DefaultPlayerStepDown;
        public float Friction { get; set; } = PhysicsConstants.DefaultFriction;
        public bool GravityEnabled { get; set; } = true;
        public bool EdgeSlide { get; set; } = true;
        public bool Sledding { get; set; }
        public bool UseFixed30HzGate { get; set; }
        public bool UseAcePhysicsWorld { get; set; }
        public uint SetupModelId { get; set; }

        private float quantumRemainder;
        private ACE.Physics.Common.PhysicsObj aceBody;

        public bool OnWalkable { get; private set; }
        public bool InContact { get; private set; }
        public bool HasContactPlane { get; private set; }
        public Vector3 ContactPlaneNormal { get; private set; } = Vector3.UnitZ;
        public float WaterDepth { get; private set; }

        public Vector3 WorldOrigin => DatWorldCollision.ToWorldSpace(CellId, Origin);

        /// <summary>
        /// Sets the body's position directly (e.g. spawn or server teleport/force-position) and clears airborne velocity.
        /// </summary>
        public void Teleport(uint cellId, Vector3 origin, Quaternion orientation, bool grounded = false)
        {
            CellId = cellId;
            Origin = origin;
            Orientation = Quaternion.Normalize(orientation);
            Velocity = Vector3.Zero;
            quantumRemainder = 0f;
            OnWalkable = grounded;
            InContact = grounded;
            HasContactPlane = false;
            ContactPlaneNormal = Vector3.UnitZ;
            aceBody = null;
        }

        /// <summary>
        /// Synchronizes this proxy body directly from an authoritative <c>ACE.Physics</c> object snapshot.
        /// </summary>
        public void SyncFromWorld(uint cellId, Vector3 origin, Quaternion orientation, bool grounded, Vector3? contactPlaneNormal = null, Vector3 velocity = default)
        {
            CellId = cellId;
            Origin = origin;
            Orientation = Quaternion.Normalize(orientation);
            OnWalkable = grounded;
            InContact = grounded;
            if (contactPlaneNormal.HasValue && contactPlaneNormal.Value.LengthSquared() > 1e-4f)
            {
                HasContactPlane = true;
                ContactPlaneNormal = Vector3.Normalize(contactPlaneNormal.Value);
            }
            else
            {
                HasContactPlane = false;
                ContactPlaneNormal = Vector3.UnitZ;
            }
            Velocity = velocity;
        }

        /// <summary>
        /// Applies a server ForcePosition correction, preserving the player's local heading (retail SmartBox::BlipPlayer).
        /// </summary>
        public void ApplyForcedPosition(uint cellId, Vector3 origin)
        {
            CellId = cellId;
            Origin = origin;
            Velocity = Vector3.Zero;
            HasContactPlane = false;
            ContactPlaneNormal = Vector3.UnitZ;
            aceBody = null;
        }

        /// <summary>
        /// Rotates the body around world Z by <paramref name="deltaYawRadians"/> (used by mouse-look steering).
        /// </summary>
        public void RotateYaw(float deltaYawRadians)
        {
            if (MathF.Abs(deltaYawRadians) < 1e-6f)
                return;

            var deltaRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, deltaYawRadians);
            Orientation = Quaternion.Normalize(Quaternion.Concatenate(Orientation, deltaRot));
        }

        /// <summary>
        /// Launches the body into a jump with the given vertical velocity (m/s).
        /// </summary>
        public void ApplyJump(float jumpVelocity)
        {
            if (jumpVelocity <= 0f)
                return;

            Velocity = new Vector3(Velocity.X, Velocity.Y, jumpVelocity);
            OnWalkable = false;
            InContact = false;
        }

        /// <summary>
        /// Advances physics by <paramref name="dt"/> seconds using retail's substep quantum rules.
        /// </summary>
        public void Step(float dt, IWorldCollision world, Vector3 desiredHorizontalVelocity = default)
        {
            if (dt <= PhysicsConstants.Epsilon || dt > PhysicsConstants.HugeQuantum)
                return;

            var remaining = dt + quantumRemainder;
            if (UseFixed30HzGate && remaining < PhysicsConstants.MinQuantum)
            {
                quantumRemainder = remaining;
                return;
            }

            if (remaining > PhysicsConstants.MaxQuantum)
            {
                while (remaining >= PhysicsConstants.MinQuantum)
                {
                    var q = MathF.Min(remaining, PhysicsConstants.MaxQuantum);
                    StepQuantum(q, world, desiredHorizontalVelocity);
                    remaining -= q;
                }
                quantumRemainder = remaining;
            }
            else
            {
                quantumRemainder = 0f;
                StepQuantum(remaining, world, desiredHorizontalVelocity);
            }
        }

        private void StepQuantum(float q, IWorldCollision world, Vector3 desiredHorizontalVelocity)
        {
            // Integrate yaw/angular velocity around world-space axis (System.Numerics Concatenate applies arg1 then arg2).
            var omegaLen = AngularVelocity.Length();
            if (omegaLen > 1e-5f)
            {
                var deltaRot = Quaternion.CreateFromAxisAngle(AngularVelocity / omegaLen, omegaLen * q);
                Orientation = Quaternion.Normalize(Quaternion.Concatenate(Orientation, deltaRot));
            }

            var accel = Vector3.Zero;
            if (OnWalkable)
            {
                if (desiredHorizontalVelocity != Vector3.Zero)
                    Velocity = new Vector3(desiredHorizontalVelocity.X, desiredHorizontalVelocity.Y, Velocity.Z);
                else
                {
                    var f = ComputeFriction();
                    var decay = MathF.Pow(MathF.Max(0f, 1f - f), q);
                    Velocity = new Vector3(Velocity.X * decay, Velocity.Y * decay, Velocity.Z);
                    if (Velocity.X * Velocity.X + Velocity.Y * Velocity.Y < PhysicsConstants.SmallVelocitySq + PhysicsConstants.Epsilon)
                        Velocity = new Vector3(0f, 0f, Velocity.Z);
                }
            }
            else if (GravityEnabled)
                accel = new Vector3(0f, 0f, PhysicsConstants.Gravity);

            var prevOrigin = Origin;
            var candidate = Origin + Velocity * q + 0.5f * accel * (q * q);
            Velocity += accel * q;

            var speedSq = Velocity.LengthSquared();
            if (speedSq > PhysicsConstants.MaxVelocitySq)
                Velocity *= PhysicsConstants.MaxVelocity / MathF.Sqrt(speedSq);

            if (world == null)
            {
                Origin = candidate;
                return;
            }

            if (UseAcePhysicsWorld && world is DatWorldCollision datWorld && TryStepWithAceWorld(datWorld, candidate))
                return;

            if (DatWorldCollision.IsIndoor(CellId))
                ResolveIndoor(world, prevOrigin, candidate);
            else
                ResolveOutdoor(world, prevOrigin, candidate);

            CellId = world.ResolveCell(CellId, Origin, Radius);
        }

        private float ComputeFriction()
        {
            if (Sledding)
            {
                var speedSq = Velocity.X * Velocity.X + Velocity.Y * Velocity.Y;
                if (speedSq < PhysicsConstants.SledMinSpeedSq)
                    return 1.0f;
                if (speedSq >= PhysicsConstants.SledFastSpeedSq && ContactPlaneNormal.Z < PhysicsConstants.SledSlopeCos)
                    return PhysicsConstants.SledLowFriction;
            }
            return Friction;
        }

        private void ResolveOutdoor(IWorldCollision world, Vector3 prevOrigin, Vector3 candidate)
        {
            var (nextCell, wrapped) = DatWorldCollision.WrapOutdoorCell(CellId, candidate);
            var blockX = (int)(nextCell >> 24);
            var blockY = (int)(nextCell >> 16 & 0xFF);
            var sample = world.SampleGround(blockX, blockY, wrapped.X, wrapped.Y);
            WaterDepth = sample.WaterDepth;

            // Retail/ACE only hard-blocks when the entire landblock is EntirelyWater.
            if (sample.LandblockEntirelyWater)
            {
                Origin = prevOrigin;
                Velocity = new Vector3(0f, 0f, Velocity.Z);
                return;
            }

            var groundZ = sample.Height - sample.WaterDepth;
            var walkable = sample.Normal.Z >= PhysicsConstants.FloorZ;
            var stepUp = OnWalkable ? StepUpHeight * Scale : PhysicsConstants.DefaultStepHeight;

            if (OnWalkable)
            {
                var dz = groundZ - prevOrigin.Z;
                if (walkable && dz <= stepUp && dz >= -StepDownHeight * Scale)
                {
                    CellId = nextCell;
                    Origin = new Vector3(wrapped.X, wrapped.Y, groundZ);
                    Velocity = new Vector3(Velocity.X, Velocity.Y, 0f);
                    InContact = true;
                    OnWalkable = true;
                    ContactPlaneNormal = sample.Normal;
                    return;
                }

                if (!walkable && dz > -PhysicsConstants.Epsilon)
                {
                    // Retail cliff_slide (VA 0x50B1A0): slide normal = Normalize(Up x (badNormal x lastContactNormal)).
                    if (EdgeSlide)
                    {
                        var lineDir = Vector3.Cross(sample.Normal, ContactPlaneNormal);
                        var slideNormal = Vector3.Cross(Vector3.UnitZ, lineDir);
                        var normLenSq = slideNormal.LengthSquared();
                        if (normLenSq > PhysicsConstants.EpsilonSq)
                        {
                            slideNormal /= MathF.Sqrt(normLenSq);
                            var disp = candidate - prevOrigin;
                            var adjusted = disp - slideNormal * MathF.Abs(Vector3.Dot(disp, slideNormal));
                            var (slideCell, slideWrapped) = DatWorldCollision.WrapOutdoorCell(CellId, prevOrigin + adjusted);
                            var slideSample = world.SampleGround((int)(slideCell >> 24), (int)((slideCell >> 16) & 0xFF), slideWrapped.X, slideWrapped.Y);
                            var slideGroundZ = slideSample.Height - slideSample.WaterDepth;
                            if (!slideSample.LandblockEntirelyWater && slideSample.Normal.Z >= PhysicsConstants.FloorZ && slideGroundZ - prevOrigin.Z <= stepUp)
                            {
                                CellId = slideCell;
                                Origin = new Vector3(slideWrapped.X, slideWrapped.Y, slideGroundZ);
                                ContactPlaneNormal = slideSample.Normal;
                                return;
                            }
                        }
                    }

                    Origin = prevOrigin;
                    Velocity = new Vector3(0f, 0f, 0f);
                    return;
                }

                // Walked off a ledge steeper/deeper than StepDownHeight: become airborne.
                CellId = nextCell;
                Origin = wrapped;
                OnWalkable = false;
                InContact = false;
                return;
            }

            // Airborne: check landing against ground.
            CellId = nextCell;
            if (wrapped.Z <= groundZ)
            {
                Origin = new Vector3(wrapped.X, wrapped.Y, groundZ);
                InContact = true;
                ContactPlaneNormal = sample.Normal;
                if (walkable)
                {
                    OnWalkable = true;
                    Velocity = new Vector3(Velocity.X, Velocity.Y, 0f);
                }
                else
                {
                    OnWalkable = false;
                    // Slide down unwalkable slope when landing.
                    var vn = Vector3.Dot(Velocity, sample.Normal);
                    if (vn < 0f)
                        Velocity -= sample.Normal * vn;
                }
            }
            else
            {
                Origin = wrapped;
                InContact = false;
                OnWalkable = false;
            }
        }

        private void ResolveIndoor(IWorldCollision world, Vector3 prevOrigin, Vector3 candidate)
        {
            var pos = candidate;
            var walkable = false;
            var contact = false;
            var contactNormal = Vector3.UnitZ;
            var stepUp = OnWalkable ? StepUpHeight * Scale : PhysicsConstants.DefaultStepHeight;

            // Lower sphere (feet) at origin + (0, 0, Radius), probed with +Epsilon so flush standing stays grounded.
            var lowerCenter = pos + new Vector3(0f, 0f, Radius);
            var hits = world.CollideIndoorSphere(CellId, lowerCenter, Radius + PhysicsConstants.Epsilon);
            foreach (var hit in hits)
            {
                if (hit.Normal.Z >= PhysicsConstants.FloorZ)
                {
                    var pen = MathF.Max(0f, hit.Penetration - PhysicsConstants.Epsilon);
                    var lift = pen / hit.Normal.Z;
                    if (lift <= stepUp + Radius)
                    {
                        pos.Z += lift;
                        walkable = true;
                        contact = true;
                        contactNormal = hit.Normal;
                        if (Velocity.Z < 0f)
                            Velocity = new Vector3(Velocity.X, Velocity.Y, 0f);
                    }
                }
                else
                {
                    var pen = MathF.Max(0f, hit.Penetration - PhysicsConstants.Epsilon);
                    if (pen > 0f)
                        pos += hit.Normal * pen;
                    if (hit.Normal.Z > PhysicsConstants.LandingZ)
                    {
                        contact = true;
                        if (!walkable)
                            contactNormal = hit.Normal;
                    }
                    var vn = Vector3.Dot(Velocity, hit.Normal);
                    if (vn < 0f)
                        Velocity -= hit.Normal * vn;
                }
            }

            var upperZ = MathF.Max(Radius * 2f, Height - Radius);
            var upperHits = world.CollideIndoorSphere(CellId, pos + new Vector3(0f, 0f, upperZ), Radius);
            foreach (var hit in upperHits)
            {
                pos += hit.Normal * hit.Penetration;
                var vn = Vector3.Dot(Velocity, hit.Normal);
                if (vn < 0f)
                    Velocity -= hit.Normal * vn;
            }

            Origin = pos;
            InContact = contact;
            OnWalkable = walkable;
            if (contact)
                ContactPlaneNormal = contactNormal;
        }

        private bool TryStepWithAceWorld(DatWorldCollision datWorld, Vector3 candidateOrigin)
        {
            var aceWorld = datWorld.GetOrCreatePhysicsWorld();
            if (aceWorld == null)
                return false;

            if (aceBody == null)
            {
                var setupId = SetupModelId != 0 ? SetupModelId : 0x02000001u;
                aceBody = ACE.Physics.Common.PhysicsObj.MakeObject(aceWorld, setupId, 0x50000001u, dynamic: true);
                if (aceBody.PartArray == null)
                {
                    aceBody = null;
                    return false;
                }
                var state = ACE.Entity.Enum.PhysicsState.PathClipped;
                if (GravityEnabled)
                    state |= ACE.Entity.Enum.PhysicsState.Gravity;
                if (EdgeSlide)
                    state |= ACE.Entity.Enum.PhysicsState.EdgeSlide;
                if (Sledding)
                    state |= ACE.Entity.Enum.PhysicsState.Sledding;
                aceBody.SetState(state, sendEvent: false);
                aceBody.SetScaleStatic(Scale);
                aceBody.EnterWorld(new ACE.Entity.WorldPosition(CellId, Origin, Orientation));
            }

            if (aceBody.CurCell == null)
                return false;

            var oldPos = new ACE.Entity.WorldPosition(CellId, Origin, Orientation);
            var newPos = new ACE.Entity.WorldPosition(CellId, candidateOrigin, Orientation);
            aceBody.SetVelocity(Velocity, sendEvent: false);
            var trans = aceBody.FindTransition(oldPos, newPos, adminMove: false);
            if (trans == null)
                return false;

            try
            {
                if (!aceBody.SetPositionInternal(trans))
                    return false;

                CellId = aceBody.Position.Cell;
                Origin = aceBody.Position.Frame.Origin;
                InContact = (aceBody.TransientState & ACE.Physics.Common.TransientStateFlags.Contact) != 0;
                OnWalkable = (aceBody.TransientState & ACE.Physics.Common.TransientStateFlags.OnWalkable) != 0;
                if (InContact)
                    ContactPlaneNormal = aceBody.ContactPlane.Normal;
                Velocity = aceBody.Velocity;
                if (OnWalkable && Velocity.Z < 0f)
                    Velocity = new Vector3(Velocity.X, Velocity.Y, 0f);
                return true;
            }
            finally
            {
                ACE.Physics.Common.Transition.Release(trans);
            }
        }
    }
}
