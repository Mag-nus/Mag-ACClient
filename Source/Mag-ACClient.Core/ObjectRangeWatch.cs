using System;
using System.Threading;

using Mag_ACClient.Core.Movement;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Sees when the character goes out of reach of an object in the world that it has open, such as a container, a shop or a book, or trades with.<para />
    /// retail: CPlayerSystem::RegisterObjectRangeHandler, CPlayerSystem::CalculateObjectRangeChecks
    /// </summary>
    internal sealed class ObjectRangeWatch
    {
        // retail: gmExternalContainerUI::SetGroundObject and gmVendorUI::OpenVendor have the range looked at once a second.
        private static readonly TimeSpan interval = TimeSpan.FromSeconds(1);

        // Without the dat files the client doesn't know how thick things are, which counts: this much is allowed for both, in meters.
        private const float UnknownRadii = 2f;

        private readonly ObjectTable objects;
        private readonly CharacterWorld world;
        private readonly TimeProvider timeProvider;
        private readonly Action<uint> left;
        private readonly Lock gate = new Lock();

        private uint watchedId;
        private float? watchedRange;
        private ITimer timer;

        /// <param name="world">The world with the client's physics, or null for a client without the dat files.</param>
        /// <param name="left">
        /// Told of the object when the character is out of its reach, each time that is looked at until <see cref="Stop"/>.
        /// No lock is held.
        /// </param>
        public ObjectRangeWatch(ObjectTable objects, CharacterWorld world, TimeProvider timeProvider, Action<uint> left)
        {
            this.objects = objects;
            this.world = world;
            this.timeProvider = timeProvider;
            this.left = left;
        }

        /// <summary>
        /// Watches an object, in place of the last.
        /// </summary>
        /// <param name="range">How far off is out of reach, in meters, or null for as far as the object can be used from.</param>
        public void Start(uint objectId, float? range = null)
        {
            lock (gate)
            {
                watchedId = objectId;
                watchedRange = range;
                timer?.Dispose();
                timer = timeProvider.CreateTimer(Check, null, interval, interval);
            }
        }

        public void Stop()
        {
            lock (gate)
            {
                timer?.Dispose();
                timer = null;
            }
        }

        private void Check(object state)
        {
            uint objectId;
            float? range;

            lock (gate)
            {
                if (timer == null)
                    return;

                objectId = watchedId;
                range = watchedRange;
            }

            if (IsOutOfReach(objectId, range))
                left(objectId);
        }

        private bool IsOutOfReach(uint objectId, float? range)
        {
            var player = objects.Player;

            if (player == null || !player.Position.IsInWorld)
                return false;

            // retail: ACCWeenieObject::ObjectsInRange has something that isn't there out of range, and one that left the world is far off.
            if (!objects.TryGet(objectId, out var watched) || !watched.Position.IsInWorld)
                return true;

            // retail: ACCWeenieObject::ObjectsInRange, which goes by the gap between the two and not by their middles.
            var gap = world?.GetGapTo(objectId) ?? WorldGeometry.GetDistance(player.Position, watched.Position) - UnknownRadii;
            return gap > (range ?? watched.Weenie.UseRadius ?? 0);
        }
    }
}
