using System;
using System.Collections.Generic;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// The doors of the world around the character, for one that finds its own way: which of them it could open, and a way to look for a way
    /// as if they were open.<para />
    /// A door is closed while it isn't ethereal.
    /// The server opens one with a motion, whose animation makes the door ethereal, and closes it with another.
    /// A retail server says nothing else of it: in 300 captures no door's state was sent. ACE sends the state as well.<para />
    /// It belongs to <see cref="CharacterWorld"/>, and is used with that one's lock held.
    /// </summary>
    internal sealed class Doors
    {
        private readonly List<PhysicsObj> doors = new List<PhysicsObj>();
        private readonly List<PhysicsObj> held = new List<PhysicsObj>();

        public void Add(PhysicsObj door)
        {
            doors.Add(door);
        }

        public void Remove(PhysicsObj door)
        {
            doors.Remove(door);
        }

        public void Clear()
        {
            doors.Clear();
        }

        /// <summary>
        /// Whether an object is a door that is closed and that a player may use.
        /// Using a door that is open closes it.
        /// </summary>
        public static bool CanBeOpened(PhysicsObj body)
        {
            return (body.State & PhysicsState.Ethereal) == 0 && body.CurCell != null && body.WeenieObj is DescribedWeenie weenie && weenie.IsDoor
                && weenie.CanBeUsed;
        }

        /// <summary>
        /// Whether a door that could be opened is within a distance of a place.
        /// </summary>
        /// <param name="isShut">Whether a door is known not to open.</param>
        public bool IsOneNear(in WorldPosition place, float meters, Func<uint, bool> isShut)
        {
            foreach (var door in doors)
            {
                if (CanBeOpened(door) && !isShut(door.Id) && place.Distance(door.Position) <= meters)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Makes every door that could be opened as it is when open, so that a way is looked for through it, until what this returns is disposed of.
        /// </summary>
        /// <param name="isShut">Whether a door is known not to open. Such a one stays as it is.</param>
        public Holding HoldOpen(Func<uint, bool> isShut)
        {
            foreach (var door in doors)
            {
                if (CanBeOpened(door) && !isShut(door.Id))
                {
                    door.State |= PhysicsState.Ethereal;
                    held.Add(door);
                }
            }

            return new Holding(held);
        }

        /// <summary>
        /// The doors that are held open, which close again when this is disposed of.
        /// </summary>
        public readonly struct Holding : IDisposable
        {
            private readonly List<PhysicsObj> held;

            public Holding(List<PhysicsObj> held)
            {
                this.held = held;
            }

            public void Dispose()
            {
                foreach (var door in held)
                    door.State &= ~PhysicsState.Ethereal;

                held.Clear();
            }
        }
    }
}
