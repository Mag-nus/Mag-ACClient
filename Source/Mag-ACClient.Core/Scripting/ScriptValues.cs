using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

using Lua;

using ACE.DatLoader.Entity;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Routes;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// Makes the tables that a script is given: plain values under plain names, which the script may keep and change as it likes.
    /// Each is what was known when it was made, and doesn't change afterwards.
    /// </summary>
    internal static class ScriptValues
    {
        // A trade event's kind as scripts read it, by TradeUpdateKind.
        private static readonly string[] tradeKinds = { "opened", "closed", "added", "removed", "accepted", "declined", "reset", "failed", "cleared", "completed" };

        // The same for a fellowship event, by FellowshipChangeKind.
        private static readonly string[] fellowshipKinds = { "joined", "added", "left", "dismissed", "disbanded", "leader" };

        public static LuaTable FromObject(KnownObject known, float? distance)
        {
            var table = new LuaTable();
            table["id"] = known.Id;
            table["name"] = known.Weenie.Name ?? string.Empty;
            table["kind"] = ObjectClasses.GetName(ObjectClasses.Of(known));
            table["wcid"] = known.Weenie.ClassId;
            table["type"] = known.Weenie.Type.ToString();
            table["stack"] = known.StackSize;
            table["value"] = known.Value;
            table["burden"] = known.Weenie.Burden ?? 0;
            table["icon"] = known.Weenie.IconId;

            if (known.Weenie.MaxStackSize is ushort most)
                table["max_stack"] = most;

            // Of a healing kit, a lockpick, a key or a gem that wears out: how often it can still be used.
            if (known.Weenie.MaxStructure is > 0 and ushort uses)
            {
                table["uses"] = known.Weenie.Structure ?? 0;
                table["max_uses"] = uses;
            }

            if (known.IsContainer)
            {
                table["item_slots"] = known.Weenie.ItemsCapacity ?? 0;
                table["pack_slots"] = known.Weenie.ContainersCapacity ?? 0;
            }

            if ((known.Weenie.ObjectFlags & ObjectDescriptionFlag.Door) != 0)
                table["open"] = known.IsOpen;
            else if (known.IsContainer && known.IsInWorld && known.Weenie.Type != ItemType.Creature)
                table["locked"] = known.IsLocked;

            if ((known.Weenie.MonarchId ?? 0) != 0)
                table["monarch"] = known.Weenie.MonarchId.Value;

            if (known.Weenie.Material is MaterialType material && material != MaterialType.Unknown)
                table["material"] = material.ToString();

            if (known.Weenie.Workmanship is float workmanship)
                table["workmanship"] = workmanship;

            if ((known.Weenie.SpellId ?? 0) != 0)
                table["spell"] = known.Weenie.SpellId.Value;

            if (distance is float meters)
                table["distance"] = meters;

            if (known.Weenie.UseRadius is float useRadius)
                table["use_radius"] = useRadius;

            // What belongs to a house: its sign, chests, hooks and doors.
            if ((known.Weenie.HouseOwnerId ?? 0) != 0)
                table["house_owner"] = known.Weenie.HouseOwnerId.Value;

            // Of a hook which kind it is, and of any other thing which hooks take it.
            if ((known.Weenie.HookType ?? HookType.Undef) != HookType.Undef)
                table["hook"] = known.Weenie.HookType.Value.ToString().ToLowerInvariant();

            if (known.ContainerId != 0)
                table["container"] = known.ContainerId;

            if (known.WielderId != 0)
            {
                table["wielder"] = known.WielderId;
                table["slot"] = known.WieldLocation.ToString();
            }

            return table;
        }

        /// <summary>
        /// An object by its ID, with nothing but that if the client doesn't know it any more.
        /// </summary>
        public static LuaTable FromObject(uint id, ObjectTable objects)
        {
            if (objects.TryGet(id, out var known))
                return FromObject(known, known.IsInWorld ? objects.GetDistance(known) : null);

            var table = new LuaTable();
            table["id"] = id;
            return table;
        }

        /// <summary>
        /// One of the account's characters.
        /// </summary>
        /// <param name="place">Its place in the list that the retail client shows, as the command line counts it.</param>
        public static LuaTable FromCharacter(CharacterIdentity character, int? place = null)
        {
            var table = new LuaTable();
            table["id"] = character.Id;
            table["name"] = (character.Name ?? string.Empty).TrimStart('+');

            if (place is int index)
                table["place"] = index;

            if (character.SecondsGreyedOut != 0)
                table["deleted_in"] = character.SecondsGreyedOut;

            return table;
        }

        /// <summary>
        /// The value of a property: a number, text, or true or false.
        /// </summary>
        public static LuaValue FromProperty(object value)
        {
            switch (value)
            {
                case null:
                    return LuaValue.Nil;

                case bool isSet:
                    return isSet;

                case string text:
                    return text;

                default:
                    return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
        }

        /// <summary>
        /// Something the character wears or wields: enough to find it again, in another run of a script too.
        /// </summary>
        public static LuaTable FromOutfitItem(OutfitItem item, ObjectTable objects)
        {
            var table = new LuaTable();
            table["id"] = item.ItemId;

            if (objects.TryGet(item.ItemId, out var known))
                table["name"] = known.Weenie.Name ?? string.Empty;

            if (item.InLeftHand)
                table["hand"] = "left";

            return table;
        }

        /// <summary>
        /// What salvaging gave: a list with an entry for each material.
        /// </summary>
        public static LuaTable FromSalvage(IReadOnlyList<GameEventSalvageOperationsResult> reports)
        {
            var table = new LuaTable();
            var count = 0;

            foreach (var report in reports)
            {
                foreach (var result in report.Results)
                {
                    var entry = new LuaTable();
                    entry["material"] = result.Material.ToString();
                    entry["units"] = result.Units;
                    entry["workmanship"] = result.Workmanship;
                    entry["skill"] = report.SkillUsed.ToString();
                    table[++count] = entry;
                }
            }

            return table;
        }

        /// <summary>
        /// Something a vendor has for sale: an object, with what one costs and how many there are.
        /// </summary>
        public static LuaTable FromShopItem(ShopItem item)
        {
            var table = FromObject(item.Object, null);
            table["cost"] = item.Cost;

            if (item.Amount is int amount)
                table["amount"] = amount;

            return table;
        }

        public static LuaTable FromObjects<T>(IReadOnlyList<T> items, Func<T, LuaTable> convert)
        {
            var list = new LuaTable(items.Count, 0);

            for (var i = 0; i < items.Count; i++)
                list[i + 1] = convert(items[i]);

            return list;
        }

        public static LuaTable FromRecall(Recall recall)
        {
            var table = new LuaTable();
            table["name"] = GetName(recall);
            table["kind"] = recall.Place != null ? "command" : recall.ItemId != 0 ? "item" : "spell";

            if (recall.Position is WorldPosition position)
                table["position"] = FromPosition(position);

            if (recall.ItemId != 0)
            {
                table["id"] = recall.ItemId;
                table["used_up"] = recall.IsUsedUp;
            }

            return table;
        }

        /// <summary>
        /// The name that travel.recall takes.
        /// </summary>
        private static string GetName(Recall recall)
        {
            return recall.Place != null ? recall.Name.ToLowerInvariant() : recall.Name;
        }

        public static LuaTable FromRoute(Route route)
        {
            var steps = new LuaTable();

            foreach (var step in route.Steps)
            {
                var table = new LuaTable();
                table["kind"] = step.Kind.ToString().ToLowerInvariant();
                table["position"] = FromPosition(step.Position);
                table["seconds"] = Math.Round(step.Seconds);

                if (step.Name != null)
                    table["name"] = step.Recall != null ? GetName(step.Recall) : step.Name;

                if (step.Kind == RouteStepKind.Walk)
                    table["meters"] = Math.Round(step.Meters);

                steps[steps.ArrayLength + 1] = table;
            }

            steps["seconds"] = Math.Round(route.Seconds);
            return steps;
        }

        public static LuaTable FromPosition(WorldPosition position)
        {
            var table = new LuaTable();
            table["cell"] = position.Cell;
            table["x"] = position.Frame.Origin.X;
            table["y"] = position.Frame.Origin.Y;
            table["z"] = position.Frame.Origin.Z;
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

        /// <param name="player">The character, which has just arrived from a teleport.</param>
        public static LuaTable FromArrival(KnownObject player)
        {
            var table = new LuaTable();

            if (player != null && player.Position.IsInWorld)
                table["position"] = FromPosition(player.Position);

            return table;
        }

        public static LuaTable FromChat(ChatMessage chat)
        {
            var table = new LuaTable();
            table["kind"] = chat.Kind.ToString().ToLowerInvariant();
            table["text"] = chat.Text ?? string.Empty;

            if (chat.Type is ChatMessageType type)
                table["type"] = type.ToString();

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

        public static LuaTable FromConfirmation(GameEventCharacterConfirmationRequest request)
        {
            var table = new LuaTable();
            table["kind"] = request.Type.ToString();
            table["text"] = request.Text ?? string.Empty;
            return table;
        }

        public static LuaTable FromBook(Book book)
        {
            var table = new LuaTable();
            table["id"] = book.Id;
            table["name"] = book.Name ?? string.Empty;
            table["max_pages"] = book.MaxPages;

            if (!string.IsNullOrEmpty(book.Inscription))
                table["inscription"] = book.Inscription;

            if (!string.IsNullOrEmpty(book.ScribeName))
                table["scribe"] = book.ScribeName;

            table["pages"] = FromObjects(book.Pages, page =>
            {
                var entry = new LuaTable();
                entry["text"] = page.Text ?? string.Empty;
                entry["author"] = page.AuthorName ?? string.Empty;
                return entry;
            });

            return table;
        }

        public static LuaTable FromContract(ContractState contract)
        {
            var table = new LuaTable();
            table["id"] = contract.Id;

            switch (contract.Stage)
            {
                case ContractStage.Available:
                    table["status"] = "available";
                    break;

                case ContractStage.DoneOrPendingRepeat:
                    table["status"] = "done";
                    break;

                default:
                    table["status"] = "in_progress";
                    break;
            }

            if (contract.Stage == ContractStage.ProgressCounter)
                table["count"] = contract.Count;

            if (contract.Progress != null)
                table["progress"] = contract.Progress;

            if (contract.EndsIn is TimeSpan endsIn)
                table["ends_in"] = endsIn.TotalSeconds;

            if (contract.RepeatsIn is TimeSpan repeatsIn)
                table["repeats_in"] = repeatsIn.TotalSeconds;

            if (contract.Contract is not Contract data)
                return table;

            table["name"] = data.ContractName;
            table["description"] = data.Description;
            SetPlace(table, "start", data.NameNPCStart, data.LocationNPCStart);
            SetPlace(table, "finish", data.NameNPCEnd, data.LocationNPCEnd);
            SetPlace(table, "area", null, data.LocationQuestArea);

            return table;
        }

        public static LuaTable FromQuest(SolvedQuest quest, DateTimeOffset now)
        {
            var table = new LuaTable();
            var left = quest.GetTimeLeft(now);
            table["name"] = quest.Name;
            table["message"] = quest.Message;
            table["solves"] = quest.Solves;
            table["solved_ago"] = Math.Max(0, (now - quest.LastSolved).TotalSeconds);
            table["ready"] = left == TimeSpan.Zero;

            if (quest.MaxSolves is int most)
                table["max_solves"] = most;

            if (left is TimeSpan time)
                table["ready_in"] = time.TotalSeconds;

            return table;
        }

        public static LuaTable FromHouse(HouseData house, DateTimeOffset now)
        {
            var table = new LuaTable();
            table["type"] = house.Type.ToString().ToLowerInvariant();
            table["rent"] = FromObjects(house.Rent, FromHousePayment);
            table["rent_paid"] = house.MaintenanceFree || IsPaid(house.Rent);
            table["rent_due_in"] = (Housing.GetRentDue(house) - now).TotalSeconds;
            table["position"] = FromPosition(house.Position);

            return table;
        }

        public static LuaTable FromHouseSign(uint id, HouseProfile house)
        {
            var table = new LuaTable();
            table["id"] = id;
            table["type"] = house.Type.ToString().ToLowerInvariant();
            table["price"] = FromObjects(house.Buy, FromHousePayment);
            table["rent"] = FromObjects(house.Rent, FromHousePayment);
            table["rent_paid"] = house.MaintenanceFree || IsPaid(house.Rent);

            if (house.OwnerId != 0)
            {
                table["owner"] = house.OwnerName ?? string.Empty;
                table["owner_id"] = house.OwnerId;
            }

            if (house.MinLevel > 0)
                table["min_level"] = house.MinLevel;

            return table;
        }

        public static LuaTable FromHouseAccess(HouseAccess access)
        {
            var table = FromObjects(access.Guests, guest =>
            {
                var entry = new LuaTable();
                entry["id"] = guest.CharacterId;
                entry["name"] = guest.Name ?? string.Empty;
                entry["storage"] = guest.HasStorageAccess;
                return entry;
            });

            table["open"] = access.Flags.HasFlag(HARBitfield.OpenHouse);
            table["allegiance"] = access.Flags.HasFlag(HARBitfield.AllegianceGuests);
            table["allegiance_storage"] = access.Flags.HasFlag(HARBitfield.AllegianceStorage);
            return table;
        }

        private static LuaTable FromHousePayment(HousePayment cost)
        {
            var table = new LuaTable();
            table["name"] = cost.Name ?? string.Empty;
            table["wcid"] = cost.ClassId;
            table["amount"] = cost.Amount;
            table["paid"] = cost.Paid;
            return table;
        }

        private static bool IsPaid(IReadOnlyList<HousePayment> costs)
        {
            foreach (var cost in costs)
            {
                if (cost.Paid < cost.Amount)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Adds who or what is at a place of a contract, and the place, when the contract has them.
        /// </summary>
        private static void SetPlace(LuaTable table, string key, string name, ACE.DatLoader.Entity.Position place)
        {
            if (!string.IsNullOrEmpty(name))
                table[key] = name;

            if (place.ObjCellID != 0)
                table[$"{key}_position"] = FromPosition(new WorldPosition(place.ObjCellID, place.Frame.Origin, place.Frame.Orientation));
        }

        /// <summary>
        /// A death that the character hasn't been back from to its corpse.
        /// </summary>
        public static LuaTable FromDeath(Death death, TimeSpan ago, ObjectTable objects)
        {
            var table = new LuaTable();
            table["text"] = death.Text;
            table["ago"] = ago.TotalSeconds;
            table["outfit"] = FromObjects(death.Outfit, item => FromOutfitItem(item, objects));

            if (death.Place is WorldPosition place)
                table["position"] = FromPosition(place);

            return table;
        }

        public static LuaTable FromDeath(GameEventVictimNotification death)
        {
            var table = new LuaTable();
            table["text"] = death.Text ?? string.Empty;
            return table;
        }

        /// <summary>
        /// Something the character has killed. The server says it in a line of text and doesn't name the object, so the creature is there only
        /// when it is the one the character has selected, as what it attacks or casts on is.
        /// </summary>
        public static LuaTable FromKill(GameEventKillerNotification kill, GameClient client)
        {
            var table = new LuaTable();
            table["text"] = kill.Text ?? string.Empty;

            if (client.Objects.TryGet(client.Combat.SelectedId, out var selected) && !string.IsNullOrEmpty(selected.Weenie.Name) && kill.Text != null
                && kill.Text.Contains(selected.Weenie.Name, StringComparison.OrdinalIgnoreCase))
                SetObject(table, "creature", client.Objects, selected.Id);

            return table;
        }

        /// <summary>
        /// A hit of the character's. The server gives only the name of what it hit, so the ID is there when that is what the character has selected.
        /// </summary>
        public static LuaTable FromHit(in HitDealt hit, GameClient client)
        {
            var table = new LuaTable();
            SetTarget(table, hit.Target, client);
            table["damage"] = hit.Damage;
            table["critical"] = hit.IsCritical;

            if (hit.Part is double part)
                table["part"] = part;

            if (hit.Type is DamageType type)
                table["damage_type"] = type.ToString();

            if (hit.Spell != null)
                table["spell"] = hit.Spell;

            return table;
        }

        /// <summary>
        /// An attack that did nothing, the character's own or one on it.
        /// </summary>
        public static LuaTable FromAvoided(in AttackAvoided avoided, GameClient client)
        {
            var table = new LuaTable();
            table["kind"] = avoided.IsSpell ? "resisted" : "evaded";

            if (avoided.IsOwn)
                SetTarget(table, avoided.Other, client);
            else
                table["attacker"] = avoided.Other ?? string.Empty;

            return table;
        }

        private static void SetTarget(LuaTable table, string name, GameClient client)
        {
            table["target"] = name ?? string.Empty;

            if (client.Objects.TryGet(client.Combat.SelectedId, out var selected) && string.Equals(selected.Weenie.Name, name, StringComparison.OrdinalIgnoreCase))
                table["target_id"] = selected.Id;
        }

        /// <summary>
        /// A hit the character has taken, with the health it has left.
        /// </summary>
        public static LuaTable FromHit(in HitTaken hit, CharacterState character)
        {
            var table = new LuaTable();
            table["attacker"] = hit.Attacker ?? string.Empty;
            table["damage"] = hit.Damage;
            table["critical"] = hit.IsCritical;

            if (hit.Type is DamageType type)
                table["damage_type"] = type.ToString();

            if (hit.Location is DamageLocation location)
                table["part"] = location.ToString();

            if (hit.Spell != null)
                table["spell"] = hit.Spell;

            if (character.Health is VitalState health)
                table["health"] = health.Current;

            return table;
        }

        /// <summary>
        /// A change to the number of something that the character carries.
        /// </summary>
        public static LuaTable FromCarriedChange(in ObjectChange change)
        {
            var table = new LuaTable();
            table["kind"] = "item";
            table["item"] = change.Object.Weenie.Name ?? string.Empty;
            table["item_id"] = change.Object.Id;
            table["before"] = change.Before;
            table["now"] = change.Now;
            return table;
        }

        /// <summary>
        /// A change to the character itself.
        /// </summary>
        public static LuaTable FromCharacterChange(in CharacterChange change, GameClient client)
        {
            if (change.Kind == CharacterChangeKind.EnchantmentBegun || change.Kind == CharacterChangeKind.EnchantmentEnded)
            {
                var enchantment = FromEnchantment(change.Enchantment, client);
                enchantment["kind"] = "enchantment";
                enchantment["ended"] = change.Kind == CharacterChangeKind.EnchantmentEnded;

                if (change.Kind == CharacterChangeKind.EnchantmentEnded)
                    enchantment["time_left"] = LuaValue.Nil;

                return enchantment;
            }

            var table = new LuaTable();

            switch (change.Kind)
            {
                case CharacterChangeKind.SpellLearned:
                case CharacterChangeKind.SpellForgotten:
                    table["kind"] = "spell";
                    table["spell"] = change.SpellId;
                    table["learned"] = change.Kind == CharacterChangeKind.SpellLearned;

                    if (client.Spellcasting.Spells != null && client.Spellcasting.Spells.TryGet(change.SpellId, out var spell))
                        table["name"] = spell.Name;

                    break;

                case CharacterChangeKind.Property:
                    table["name"] = change.Name;
                    table["before"] = FromProperty(change.OldValue);
                    table["now"] = FromProperty(change.NewValue);
                    break;

                case CharacterChangeKind.Trained:
                    table["kind"] = "trained";
                    table["name"] = change.Name;
                    table["before"] = ((SkillAdvancementClass)change.Before).ToString().ToLowerInvariant();
                    table["now"] = ((SkillAdvancementClass)change.Now).ToString().ToLowerInvariant();
                    break;

                default:
                    table["kind"] = change.Kind.ToString().ToLowerInvariant();
                    table["before"] = change.Before;
                    table["now"] = change.Now;

                    if (change.Name != null)
                        table["name"] = change.Name;

                    break;
            }

            return table;
        }

        /// <summary>
        /// An enchantment on the character, with its name when the client has the dat files.
        /// </summary>
        public static LuaTable FromEnchantment(in Enchantment enchantment, GameClient client)
        {
            var table = new LuaTable();
            table["spell"] = enchantment.SpellId;
            table["power"] = enchantment.PowerLevel;
            table["beneficial"] = (enchantment.StatModType & EnchantmentTypeFlags.Beneficial) != 0;

            if (client.Spellcasting.Spells != null && client.Spellcasting.Spells.TryGet(enchantment.SpellId, out var spell))
                table["name"] = spell.Name;

            if (client.Character.GetTimeLeft(enchantment) is double left)
                table["time_left"] = left;

            return table;
        }

        /// <summary>
        /// One of the character's skills. How good the character is at it, and what training it costs, take the dat files.
        /// </summary>
        public static LuaTable FromSkill(in SkillState skill, GameClient client)
        {
            var table = new LuaTable();
            table["name"] = skill.Skill.ToString();
            table["training"] = skill.Advancement.ToString().ToLowerInvariant();
            table["ranks"] = skill.Ranks;
            table["bonus"] = skill.Initial;

            if (client.Advancement.GetValue(new Stat(skill.Skill)) is (int value, int current))
            {
                table["base"] = value;
                table["current"] = current;
            }

            if (skill.Advancement < SkillAdvancementClass.Trained && client.Advancement.GetTrainingCost(skill.Skill) is int cost)
                table["train_cost"] = cost;

            return table;
        }

        /// <summary>
        /// A spell, by its number and what the dat files have about it, if anything.
        /// </summary>
        public static LuaTable FromSpell(uint spellId, SpellBase spell)
        {
            var table = new LuaTable();
            table["spell"] = spellId;

            if (spell == null)
                return table;

            table["name"] = spell.Name;
            table["school"] = spell.School.ToString();
            table["level"] = SpellCatalog.GetLevel(spell);
            table["mana"] = spell.BaseMana;
            table["power"] = spell.Power;

            if (spell.Duration > 0)
                table["duration"] = spell.Duration;

            if (((SpellFlags)spell.Bitfield).HasFlag(SpellFlags.SelfTargeted))
                table["target"] = "self";
            else if (SpellCatalog.GetTargetType(spell) is var target && target != ItemType.None)
                table["target"] = target == ItemType.Creature ? "creature" : target == ItemType.PortalMagicTarget ? "portal" : "item";

            return table;
        }

        /// <summary>
        /// A component that a spell takes: how many of it, and how many the character has.
        /// </summary>
        public static LuaTable FromComponent(SpellComponent component)
        {
            var table = new LuaTable();
            table["name"] = component.Name;
            table["count"] = component.Count;
            table["carried"] = component.Carried;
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
                    table["reason"] = update.Reason.ToString();
                    break;

                case TradeUpdateKind.Closed:
                    table["reason"] = update.Reason.ToString();
                    break;
            }

            return table;
        }

        /// <summary>
        /// The trade that is open. An item the client doesn't know has only its ID.
        /// </summary>
        public static LuaTable FromTrade(Trade trade, ObjectTable objects)
        {
            var table = new LuaTable();
            SetObject(table, "player", objects, trade.PartnerId);
            table["own_items"] = FromObjects(trade.GetOwnItems(), id => FromTraded(id, objects));
            table["partner_items"] = FromObjects(trade.GetPartnerItems(), id => FromTraded(id, objects));
            table["accepted"] = trade.HasAccepted;
            table["partner_accepted"] = trade.PartnerHasAccepted;
            return table;
        }

        private static LuaTable FromTraded(uint id, ObjectTable objects)
        {
            if (objects.TryGet(id, out var known))
                return FromObject(known, null);

            var table = new LuaTable();
            table["id"] = id;
            return table;
        }

        public static LuaTable FromFellowship(in GameEventFellowshipFullUpdate fellowship)
        {
            var table = new LuaTable();
            table["name"] = fellowship.Name ?? string.Empty;
            table["leader_id"] = fellowship.LeaderId;
            table["open"] = fellowship.IsOpen;
            table["locked"] = fellowship.IsLocked;
            table["shares_xp"] = fellowship.ShareExperience;
            table["size"] = fellowship.Fellows.Count;

            foreach (var fellow in fellowship.Fellows)
            {
                if (fellow.CharacterId == fellowship.LeaderId)
                    table["leader"] = fellow.Name;
            }

            return table;
        }

        /// <summary>
        /// A member of the fellowship, with how far off they are when the client can see them.
        /// </summary>
        public static LuaTable FromFellow(in Fellow fellow, uint leaderId, float? distance)
        {
            var table = new LuaTable();
            table["id"] = fellow.CharacterId;
            table["name"] = fellow.Name ?? string.Empty;
            table["level"] = fellow.Level;
            table["health"] = fellow.Health;
            table["max_health"] = fellow.MaxHealth;
            table["stamina"] = fellow.Stamina;
            table["max_stamina"] = fellow.MaxStamina;
            table["mana"] = fellow.Mana;
            table["max_mana"] = fellow.MaxMana;
            table["leader"] = fellow.CharacterId == leaderId;

            if (distance is float meters)
                table["distance"] = meters;

            return table;
        }

        /// <summary>
        /// A message that one script of the team sent to another.
        /// </summary>
        public static LuaTable FromTeamMessage(Script sender, JsonElement message, bool isToAll)
        {
            var table = new LuaTable();
            table["from"] = sender.CharacterName;
            table["from_id"] = sender.Client.Session.CharacterId;
            table["script"] = sender.Name;
            table["message"] = ScriptData.ToLua(message);
            table["to_all"] = isToAll;
            return table;
        }

        /// <summary>
        /// One of the team's scripts and its character, as that character's own client knows it.
        /// </summary>
        public static LuaTable FromTeamMember(Script member, bool isMe)
        {
            var client = member.Client;
            var most = client.MaximumVitals;

            var table = new LuaTable();
            table["script"] = member.Name;
            table["me"] = isMe;

            // A script that began at the character list may have no character now.
            if (!member.HasCharacter)
                return table;

            table["name"] = member.CharacterName;
            table["id"] = client.Session.CharacterId;
            SetNumber(table, "level", client.Character.GetInt(PropertyInt.Level));
            SetNumber(table, "health", client.Character.Health?.Current);
            SetNumber(table, "max_health", most.Health);
            SetNumber(table, "stamina", client.Character.Stamina?.Current);
            SetNumber(table, "max_stamina", most.Stamina);
            SetNumber(table, "mana", client.Character.Mana?.Current);
            SetNumber(table, "max_mana", most.Mana);

            if (client.Objects.Player is KnownObject player && player.Position.IsInWorld)
                table["position"] = FromPosition(player.Position);

            return table;
        }

        private static void SetNumber(LuaTable table, string name, double? number)
        {
            if (number is double given)
                table[name] = given;
        }

        public static LuaTable FromFellowshipChange(in FellowshipChange change)
        {
            var table = new LuaTable();
            table["kind"] = fellowshipKinds[(int)change.Kind];
            table["fellowship"] = change.FellowshipName ?? string.Empty;
            table["player_id"] = change.PlayerId;

            if (change.PlayerName != null)
                table["player"] = change.PlayerName;

            return table;
        }

        public static LuaTable FromAllegianceChange(in AllegianceChange change)
        {
            var table = new LuaTable();
            table["kind"] = change.Kind.ToString().ToLowerInvariant();
            table["id"] = change.MemberId;

            if (change.Name != null)
                table["name"] = change.Name;

            return table;
        }

        /// <summary>
        /// An officer from the server's list, where a line is "Bob (Speaker)". A title may have parentheses of its own, and a name can't.
        /// </summary>
        public static LuaTable FromOfficer(string line)
        {
            var bracket = line.IndexOf(" (", StringComparison.Ordinal);
            var isWhole = bracket > 0 && line.EndsWith(')');

            var table = new LuaTable();
            table["name"] = isWhole ? line.Substring(0, bracket) : line;
            table["title"] = isWhole ? line.Substring(bracket + 2, line.Length - bracket - 3) : string.Empty;
            return table;
        }

        /// <summary>
        /// The name of a level of officers from the server's list, where a line is "1. Speaker".
        /// </summary>
        public static string GetOfficerTitle(string line)
        {
            var dot = line.IndexOf(". ", StringComparison.Ordinal);
            return dot < 0 ? line : line.Substring(dot + 2);
        }

        public static LuaTable FromFriend(in FriendData friend)
        {
            var table = new LuaTable();
            table["id"] = friend.Id;
            table["name"] = friend.Name ?? string.Empty;
            table["online"] = friend.IsOnline;
            return table;
        }

        public static LuaTable FromFriendChange(in FriendChange change)
        {
            var table = FromFriend(change.Friend);
            table["kind"] = change.Kind.ToString().ToLowerInvariant();
            return table;
        }

        /// <summary>
        /// Somebody the character has squelched, with the kinds of text by the names that chat events have for them.
        /// </summary>
        public static LuaTable FromSquelched(in SquelchedCharacter squelched)
        {
            var table = new LuaTable();
            table["id"] = squelched.CharacterId;
            table["name"] = squelched.Info.Name ?? string.Empty;
            table["account"] = squelched.Info.IsAccount;
            table["types"] = FromSquelchedTypes(squelched.Info);
            return table;
        }

        public static LuaTable FromSquelchedTypes(in SquelchInfo info)
        {
            var table = new LuaTable();
            var count = 0;

            foreach (var type in Squelches.Types)
            {
                if (Squelches.Has(info, type))
                    table[++count] = type.ToString();
            }

            return table;
        }

        public static LuaTable FromTitle(uint titleId, string name, bool isShown)
        {
            var table = new LuaTable();
            table["id"] = titleId;
            table["name"] = name;
            table["shown"] = isShown;
            return table;
        }

        public static LuaTable FromTitleChange(in TitleChange change)
        {
            var table = FromTitle(change.TitleId, change.Name, change.IsShown);
            table["new"] = change.IsNew;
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

            if (objects.TryGet(id, out var known) && known.Weenie.Name != null)
                table[name] = known.Weenie.Name;
        }

        /// <summary>
        /// The character's allegiance as a script sees it.
        /// </summary>
        /// <param name="patron">The character's patron, or null when it is the monarch.</param>
        /// <param name="vassals">How many have sworn to the character itself.</param>
        public static LuaTable FromAllegiance(in GameEventAllegianceUpdate allegiance, AllegianceData? patron, int vassals)
        {
            var hierarchy = allegiance.Profile.Hierarchy;
            var monarch = hierarchy.Monarch.GetValueOrDefault();

            var table = new LuaTable();
            table["name"] = hierarchy.AllegianceName ?? string.Empty;
            table["size"] = allegiance.Profile.TotalMembers;
            table["monarch"] = monarch.Name ?? string.Empty;
            table["monarch_id"] = monarch.CharacterId;
            table["rank"] = allegiance.Rank;
            table["vassals"] = vassals;
            table["followers"] = allegiance.Profile.TotalVassals;

            if (patron is AllegianceData sworn)
            {
                table["patron"] = sworn.Name ?? string.Empty;
                table["patron_id"] = sworn.CharacterId;
            }

            return table;
        }

        /// <summary>
        /// A member of the character's allegiance as a script sees it.
        /// </summary>
        public static LuaTable FromAllegianceMember(in AllegianceData member, float? distance)
        {
            var table = new LuaTable();
            table["id"] = member.CharacterId;
            table["name"] = member.Name ?? string.Empty;
            table["rank"] = member.Rank;
            table["online"] = (member.Flags & AllegianceIndex.LoggedIn) != 0;
            table["loyalty"] = member.Loyalty;
            table["leadership"] = member.Leadership;
            table["passed_up"] = member.CpTithed;

            if (member.Level is uint level)
                table["level"] = level;

            if (distance is float meters)
                table["distance"] = meters;

            return table;
        }

        /// <summary>
        /// What the server told about an object: its properties by ACE's names for them, its spells, an item's numbers as the retail client shows
        /// them, and a creature's health.
        /// </summary>
        public static LuaTable FromAppraisal(in GameEventIdentifyObjectResponse appraisal)
        {
            var table = new LuaTable();
            table["id"] = appraisal.ObjectId;
            table["success"] = appraisal.Success;

            var properties = new LuaTable();

            foreach (var one in appraisal.Ints ?? [])
                properties[one.Property.ToString()] = one.Value;

            foreach (var one in appraisal.Int64s ?? [])
                properties[one.Property.ToString()] = one.Value;

            foreach (var one in appraisal.Bools ?? [])
                properties[one.Property.ToString()] = one.Value;

            foreach (var one in appraisal.Floats ?? [])
                properties[one.Property.ToString()] = one.Value;

            foreach (var one in appraisal.Strings ?? [])
                properties[one.Property.ToString()] = one.Value;

            foreach (var one in appraisal.DataIds ?? [])
                properties[one.Property.ToString()] = one.Value;

            table["properties"] = properties;

            var item = new AppraisedItem(appraisal);
            table["spells"] = FromNumbers(item.Spells);
            table["enchantments"] = FromNumbers(item.Enchantments);

            SetNumber(table, "max_damage", item.MaxDamage);
            SetNumber(table, "min_damage", item.MinDamage);
            SetNumber(table, "damage_modifier", item.DamageModifier);
            SetNumber(table, "elemental_bonus", item.ElementalBonus);
            SetNumber(table, "speed", item.Speed);
            SetNumber(table, "attack_bonus", item.AttackBonus);
            SetNumber(table, "melee_defense", item.MeleeDefense);
            SetNumber(table, "missile_defense", item.MissileDefense);
            SetNumber(table, "magic_defense", item.MagicDefense);
            SetNumber(table, "mana_conversion", item.ManaConversion);
            SetNumber(table, "spell_damage", item.SpellDamage);
            SetNumber(table, "armor", item.ArmorLevel);
            table["wield_level"] = item.WieldLevel;
            table["wield_skill"] = item.WieldSkill;

            if (item.DamageType != DamageType.Undef)
                table["damage_type"] = string.Join(", ", AppraisedItem.GetNames(item.DamageType));

            if (item.Skill != Skill.None)
                table["skill"] = item.Skill.ToString();

            if (item.Set != EquipmentSet.Invalid)
                table["set"] = item.Set.ToString();

            if (item.Protection is ArmorProfile protection && item.ArmorLevel is double armor)
                table["protection"] = FromProtection(protection, armor);

            if (appraisal.Creature is CreatureProfile creature)
            {
                table["health"] = creature.Health;
                table["max_health"] = creature.MaxHealth;
            }

            return table;
        }

        /// <summary>
        /// What a piece of armor's level comes to against each kind of damage. retail: AppraisalSystem::DamageResistanceToString
        /// </summary>
        private static LuaTable FromProtection(in ArmorProfile protection, double armor)
        {
            var table = new LuaTable();
            table["Slashing"] = Math.Round(armor * protection.Slashing);
            table["Piercing"] = Math.Round(armor * protection.Piercing);
            table["Bludgeoning"] = Math.Round(armor * protection.Bludgeoning);
            table["Fire"] = Math.Round(armor * protection.Fire);
            table["Cold"] = Math.Round(armor * protection.Cold);
            table["Acid"] = Math.Round(armor * protection.Acid);
            table["Electric"] = Math.Round(armor * protection.Lightning);
            table["Nether"] = Math.Round(armor * protection.Nether);
            return table;
        }

        private static LuaTable FromNumbers(IReadOnlyList<uint> numbers)
        {
            var list = new LuaTable(numbers.Count, 0);

            for (var i = 0; i < numbers.Count; i++)
                list[i + 1] = numbers[i];

            return list;
        }
    }
}
