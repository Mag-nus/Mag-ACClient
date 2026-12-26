using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Render;

namespace Mag_ACClient
{
    /// <summary>
    /// What the live bridge asks of the session: where things are, acting on them as a click would, and the client's state as data.
    /// </summary>
    public sealed partial class LiveSessionController
    {
        private const int TrafficKept = 500;
        private const int TrafficBytesShown = 48;

        private readonly object trafficGate = new object();
        private readonly Queue<(long Number, double Time, bool Out, string Name, int Size, string Hex)> traffic = new Queue<(long, double, bool, string, int, string)>();
        private long trafficNumber;

        /// <summary>
        /// Where the client has its own character now, or null out of the world.
        /// </summary>
        public WorldPosition? BodyPlace => playerBodyInitialized ? new WorldPosition(playerBody.CellId, playerBody.Origin, playerBody.Orientation) : null;

        public string SelectedName => client != null && client.Objects.TryGet(selectedTargetId, out var selected) ? selected.Name : null;

        private void KeepTraffic()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            client.Session.TrafficObserver = (outbound, data) =>
            {
                var entry = (Number: 0L, Time: Math.Round(clock.Elapsed.TotalSeconds, 3), Out: outbound, Name: MessageName(data), Size: data.Length,
                    Hex: Convert.ToHexString(data[..Math.Min(data.Length, TrafficBytesShown)]));

                lock (trafficGate)
                {
                    entry.Number = ++trafficNumber;
                    traffic.Enqueue(entry);
                    if (traffic.Count > TrafficKept)
                        traffic.Dequeue();
                }
            };
        }

        // An action's type follows its sequence number, and an event's follows the object and its sequence number.
        private static string MessageName(ReadOnlySpan<byte> data)
        {
            if (data.Length < 4)
                return "?";

            var opcode = (GameMessageOpcode)BitConverter.ToUInt32(data);
            if (opcode == GameMessageOpcode.GameAction && data.Length >= 12)
                return $"Action {(GameActionType)BitConverter.ToUInt32(data[8..])}";
            if (opcode == GameMessageOpcode.GameEvent && data.Length >= 16)
                return $"Event {(GameEventType)BitConverter.ToUInt32(data[12..])}";

            return opcode.ToString();
        }

        /// <summary>
        /// The last messages sent and received, oldest first.
        /// </summary>
        public object DescribeTraffic(int count, string filter, string exclude, long after)
        {
            lock (trafficGate)
                return traffic
                    .Where(entry => entry.Number > after
                        && (string.IsNullOrEmpty(filter) || entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        && (string.IsNullOrEmpty(exclude) || !entry.Name.Contains(exclude, StringComparison.OrdinalIgnoreCase)))
                    .TakeLast(count)
                    .Select(entry => new { n = entry.Number, t = entry.Time, dir = entry.Out ? "out" : "in", name = entry.Name, size = entry.Size, hex = entry.Hex })
                    .ToArray();
        }

        /// <summary>
        /// The object meant by an ID in hexadecimal, "self", or a name: of those around, nearest first, then of those carried.
        /// </summary>
        public KnownObject FindObject(string text)
        {
            if (client == null || string.IsNullOrWhiteSpace(text))
                return null;

            if (string.Equals(text, "self", StringComparison.OrdinalIgnoreCase))
                return client.Objects.Player;

            if (text.Length == 8 && uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var id) && client.Objects.TryGet(id, out var byId))
                return byId;

            var among = ObjectSearch.GetNearby(client.Objects).Select(found => found.Object).Concat(ObjectSearch.GetCarried(client.Objects));
            return ObjectSearch.Find(among, text, partial: true);
        }

        /// <summary>
        /// Selects, uses or examines an object, as a click on it does.
        /// </summary>
        public bool ActOnObject(string verb, KnownObject known)
        {
            if (phase != Phase.InWorld || inPortalSpace || hud == null)
                return false;

            SelectTarget(known.Id, known);
            if (verb == "use")
                RequestUse(known.Id);
            else if (verb == "examine")
                RequestExamine(known.Id);
            return true;
        }

        /// <summary>
        /// How far to turn to face a place in the world, in degrees, positive to the right.
        /// </summary>
        public double? BearingTo(uint objectId) =>
            BodyPlace is WorldPosition place && client.Objects.TryGet(objectId, out var known) && known.Position.IsInWorld
                ? Math.IEEERemainder(place.Heading(known.Position) - WorldGeometry.GetHeading(place), 360)
                : null;

        public PursuitOutcomeTask GoTo(uint objectId, float within, double seconds) =>
            new PursuitOutcomeTask(client.Motion.GoToAsync(objectId, within, TimeSpan.FromSeconds(seconds)));

        public bool Face(uint objectId) => client.Motion.Face(objectId) == Core.Movement.PursuitOutcome.Done;

        /// <summary>
        /// The name of a portal that a straight walk of so many metres would run into, or null. Negative metres go backwards.
        /// </summary>
        public string PortalInTheWay(float metres)
        {
            if (BodyPlace is not WorldPosition place)
                return null;

            var heading = WorldGeometry.GetHeading(place) * Math.PI / 180;
            var ahead = new Vector2((float)Math.Sin(heading), (float)Math.Cos(heading)) * MathF.Sign(metres);

            foreach (var (known, _) in ObjectSearch.GetNearby(client.Objects))
            {
                if ((known.Weenie.ObjectFlags & ObjectDescriptionFlag.Portal) == 0)
                    continue;

                var offset = place.GetOffset(known.Position);
                var along = offset.X * ahead.X + offset.Y * ahead.Y;
                var aside = Math.Abs(offset.X * ahead.Y - offset.Y * ahead.X);

                // The slide after the walk, and the portal's width.
                if (along > 0 && along <= Math.Abs(metres) + 3 && aside < 1.5f)
                    return known.Name;
            }

            return null;
        }

        /// <summary>
        /// The objects around the character, nearest first, or null out of the world.
        /// A bearing is how far to turn to face the object, clockwise. The screen point is that of a spot <paramref name="lift"/> metres
        /// above the object's place, and null when it is out of view.
        /// </summary>
        public object DescribeNearby(GameWindowContext ctx, float radius, string filter, float lift)
        {
            if (BodyPlace is not WorldPosition place)
                return null;

            var (width, height) = ctx.ViewportSize;
            var found = new List<object>();

            foreach (var (known, _) in ObjectSearch.GetNearby(client.Objects))
            {
                var distance = place.Distance(known.Position);
                if (distance > radius || !string.IsNullOrEmpty(filter) && !ObjectSearch.IsNamedLike(known, filter, partial: true))
                    continue;

                var origin = known.Position.Frame.Origin;
                var spot = new Vector3(known.Position.LandblockX * WorldPosition.LandblockLength + origin.X,
                    known.Position.LandblockY * WorldPosition.LandblockLength + origin.Y, origin.Z + lift);
                var shown = ctx.TryProjectWorldToScreen(spot, out var point, out _) && point.X >= 0 && point.X < width && point.Y >= 0 && point.Y < height;

                found.Add(new
                {
                    id = $"{known.Id:X8}",
                    name = known.Name,
                    kind = ObjectClasses.GetName(ObjectClasses.Of(known)),
                    distance = MathF.Round(distance, 2),
                    bearing = Math.Round(BearingTo(known.Id) ?? 0, 1),
                    screen = shown ? new[] { (int)point.X, (int)point.Y } : null,
                    // Doors and chests are On when open; anything without that motion says nothing.
                    open = known.Motion?.State.ForwardCommand switch { MotionCommand.On => true, MotionCommand.Off => false, _ => (bool?)null },
                    // What a click there would reach instead, such as the character standing in front.
                    covered = shown && PickAt(ctx, (int)point.X, (int)point.Y) is uint hit && hit != known.Id
                        ? hit == 0 ? "nothing" : client.Objects.TryGet(hit, out var front) ? front.Name : "?"
                        : null
                });

                if (found.Count == 40)
                    break;
            }

            return found;
        }

        /// <summary>
        /// What a click at a screen point would reach: the interface, or an object of the world.
        /// </summary>
        public object DescribePick(GameWindowContext ctx, int x, int y)
        {
            if (client == null || bridge == null)
                return null;

            var ui = ctx.ActiveScreen?.ContainsPoint(x, y) == true;
            var pickedId = PickAt(ctx, x, y);
            client.Objects.TryGet(pickedId, out var known);

            return new { ok = true, ui, id = $"{pickedId:X8}", name = known?.Name };
        }

        private uint PickAt(GameWindowContext ctx, int x, int y)
        {
            var (origin, direction) = ctx.ScreenPointToWorldRay(x, y);
            var excludeId = ctx.IsFirstPerson ? client.Objects.PlayerId : 0u;
            return WorldPicker.Pick(origin, direction, bridge.TrackedRootObjects, ctx.IsObjectAdmittedInScene, excludeId);
        }

        /// <summary>
        /// The character's state and what is open around it.
        /// </summary>
        public object DescribeStatus()
        {
            if (phase != Phase.InWorld || client == null)
                return null;

            static object Item(KnownObject known) => new { id = $"{known.Id:X8}", name = known.Name, count = Math.Max(1, known.StackSize) };

            // Things of one name together: the ID is of the first.
            static object[] Items(IEnumerable<KnownObject> objects) => objects.GroupBy(known => known.Name)
                .Select(group => (object)new { id = $"{group.First().Id:X8}", name = group.Key, count = group.Sum(known => Math.Max(1, (int)known.StackSize)) })
                .ToArray();

            var character = client.Character;
            var maximums = client.MaximumVitals;
            client.Objects.TryGet(selectedTargetId, out var selected);
            var containerId = client.Container.OpenId;
            client.Objects.TryGet(containerId, out var container);

            return new
            {
                ok = true,
                game = DescribeGame(),
                health = new[] { character.Health?.Current, maximums.Health },
                stamina = new[] { character.Stamina?.Current, maximums.Stamina },
                mana = new[] { character.Mana?.Current, maximums.Mana },
                combatMode = client.Combat.Mode.ToString(),
                busy = client.ItemUse.IsBusy || client.Combat.IsAttackInProgress,
                selected = selected == null ? null : Item(selected),
                wielded = Items(ObjectSearch.GetWielded(client.Objects)),
                pack = Items(ObjectSearch.GetPacked(client.Objects)),
                container = containerId == 0 ? null : new { name = container?.Name, items = Items(client.Container.GetItems()) },
                shop = client.Shop.VendorId == 0 ? null : new { vendor = $"{client.Shop.VendorId:X8}", money = client.Shop.Money, items = client.Shop.Items.Select(item => item.Object.Name).ToArray() },
                trade = !client.Trade.IsOpen ? null : new { partner = $"{client.Trade.PartnerId:X8}", accepted = client.Trade.HasAccepted, partnerAccepted = client.Trade.PartnerHasAccepted },
                fellowship = client.Fellowship.Current is GameEventFellowshipFullUpdate fellows ? new { name = fellows.Name, members = fellows.Fellows.Select(fellow => fellow.Name).ToArray() } : null,
                patron = client.Allegiance.Patron?.Name,
                vassals = client.Allegiance.Vassals.Select(vassal => vassal.Name).ToArray()
            };
        }
    }

    /// <summary>
    /// A walk to an object that is under way. The outcome is null until it ends.
    /// </summary>
    public sealed class PursuitOutcomeTask
    {
        private readonly System.Threading.Tasks.Task<Core.Movement.PursuitOutcome> task;

        public PursuitOutcomeTask(System.Threading.Tasks.Task<Core.Movement.PursuitOutcome> task) => this.task = task;

        public string Outcome => !task.IsCompleted ? null : task.IsCompletedSuccessfully ? task.Result.ToString() : "Failed";
    }
}
