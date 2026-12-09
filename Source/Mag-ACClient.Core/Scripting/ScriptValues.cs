using System;
using System.Collections.Generic;

using Lua;

using ACE.Entity.Enum;
using ACE.Networking.Client.Messages;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// Makes the tables that a script is given: plain values under plain names, which the script may keep and change as it likes.
    /// Each is what was known when it was made, and doesn't change afterwards.
    /// </summary>
    internal static class ScriptValues
    {
        // A trade event's kind as scripts read it, by TradeUpdateKind.
        private static readonly string[] tradeKinds = { "opened", "closed", "added", "removed", "accepted", "declined", "reset", "failed", "cleared" };

        public static LuaTable FromObject(KnownObject known, float? distance)
        {
            var table = new LuaTable();
            table["id"] = known.Id;
            table["name"] = known.Name ?? string.Empty;
            table["kind"] = ObjectClasses.GetName(ObjectClasses.Of(known));
            table["wcid"] = known.Weenie.ClassId;
            table["type"] = known.Weenie.Type.ToString();
            table["stack"] = known.StackSize;
            table["value"] = known.Value;
            table["burden"] = known.Weenie.Burden;

            if (distance is float meters)
                table["distance"] = meters;

            if (known.ContainerId != 0)
                table["container"] = known.ContainerId;

            if (known.WielderId != 0)
            {
                table["wielder"] = known.WielderId;
                table["slot"] = known.WieldLocation.ToString();
            }

            return table;
        }

        public static LuaTable FromObjects<T>(IReadOnlyList<T> items, Func<T, LuaTable> convert)
        {
            var list = new LuaTable(items.Count, 0);

            for (var i = 0; i < items.Count; i++)
                list[i + 1] = convert(items[i]);

            return list;
        }

        public static LuaTable FromPosition(WorldPosition position)
        {
            var table = new LuaTable();
            table["cell"] = position.Cell;
            table["x"] = position.Origin.X;
            table["y"] = position.Origin.Y;
            table["z"] = position.Origin.Z;
            table["heading"] = WorldGeometry.GetHeading(position);
            table["indoors"] = WorldGeometry.IsIndoors(position);

            if (WorldGeometry.TryGetMapCoordinates(position, out var north, out var east))
            {
                table["north"] = north;
                table["east"] = east;
                table["coordinates"] = WorldGeometry.FormatMapCoordinates(position);
            }

            return table;
        }

        public static LuaTable FromChat(ChatMessage chat)
        {
            var table = new LuaTable();
            table["kind"] = chat.Kind.ToString().ToLowerInvariant();
            table["text"] = chat.Text ?? string.Empty;

            if (chat.SenderName != null)
                table["sender"] = chat.SenderName;

            if (chat.SenderId != 0)
                table["sender_id"] = chat.SenderId;

            if (chat.Kind == ChatKind.Channel)
                table["channel"] = chat.Channel.ToString();

            if (chat.Kind == ChatKind.Room)
                table["room"] = chat.RoomType.ToString();

            // One of the server's numbered errors, by ACE's name for it: "YoureTooBusy".
            if (chat.Kind == ChatKind.Error)
                table["error"] = chat.Error.Error != WeenieError.None ? chat.Error.Error.ToString() : chat.Error.ErrorWithText.ToString();

            return table;
        }

        public static LuaTable FromConfirmation(ConfirmationRequest request)
        {
            var table = new LuaTable();
            table["kind"] = request.Type.ToString();
            table["text"] = request.Text ?? string.Empty;
            return table;
        }

        public static LuaTable FromDeath(VictimNotification death)
        {
            var table = new LuaTable();
            table["text"] = death.Text ?? string.Empty;
            return table;
        }

        /// <summary>
        /// A change to the character's trade. Players and items have their names when the client knows the objects.
        /// </summary>
        public static LuaTable FromTrade(TradeUpdate update, ObjectTable objects)
        {
            var table = new LuaTable();
            table["kind"] = tradeKinds[(int)update.Kind];

            switch (update.Kind)
            {
                case TradeUpdateKind.Registered:
                    SetObject(table, "player", objects, update.PartnerId);
                    break;

                case TradeUpdateKind.Accepted:
                case TradeUpdateKind.Declined:
                case TradeUpdateKind.Reset:
                    SetObject(table, "player", objects, update.SourceId);
                    break;

                case TradeUpdateKind.ItemAdded:
                case TradeUpdateKind.ItemRemoved:
                    SetObject(table, "item", objects, update.ItemId);
                    table["side"] = update.Side == TradeSide.Self ? "own" : "partner";
                    break;

                case TradeUpdateKind.ItemFailed:
                    SetObject(table, "item", objects, update.ItemId);
                    table["reason"] = ((WeenieError)update.Reason).ToString();
                    break;

                case TradeUpdateKind.Closed:
                    table["reason"] = ((WeenieError)update.Reason).ToString();
                    break;
            }

            return table;
        }

        /// <summary>
        /// Sets an object's ID under the name with "_id" after it, and under the name itself what the object is called, if the client knows it.
        /// </summary>
        private static void SetObject(LuaTable table, string name, ObjectTable objects, uint id)
        {
            if (id == 0)
                return;

            table[name + "_id"] = id;

            if (objects.TryGet(id, out var known) && known.Name != null)
                table[name] = known.Name;
        }

        /// <summary>
        /// What the server told about an object: its properties by ACE's names for them, its spells, and a creature's health.
        /// </summary>
        public static LuaTable FromAppraisal(Appraisal appraisal)
        {
            var table = new LuaTable();
            table["id"] = appraisal.ObjectId;
            table["success"] = appraisal.Succeeded;

            var properties = new LuaTable();
            Add(properties, appraisal.Ints, value => value);
            Add(properties, appraisal.Int64s, value => value);
            Add(properties, appraisal.Bools, value => value);
            Add(properties, appraisal.Floats, value => value);
            Add(properties, appraisal.Strings, value => value);
            Add(properties, appraisal.DataIds, value => value);
            table["properties"] = properties;

            var spells = new LuaTable(appraisal.Spells.Count, 0);
            for (var i = 0; i < appraisal.Spells.Count; i++)
                spells[i + 1] = appraisal.Spells[i];
            table["spells"] = spells;

            if (appraisal.Creature is AppraisedCreature creature)
            {
                table["health"] = creature.Health;
                table["max_health"] = creature.MaxHealth;
            }

            return table;
        }

        private static void Add<TKey, TValue>(LuaTable properties, IReadOnlyDictionary<TKey, TValue> values, Func<TValue, LuaValue> convert)
            where TKey : struct, Enum
        {
            if (values == null)
                return;

            foreach (var pair in values)
                properties[pair.Key.ToString()] = convert(pair.Value);
        }
    }
}
