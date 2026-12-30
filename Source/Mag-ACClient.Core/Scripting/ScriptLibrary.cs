using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Lua;
using Lua.Standard;
using Microsoft.Extensions.Logging;

using ACE.DatLoader.Entity;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.LootProfiles;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Routes;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// The functions a script has, beyond Lua's own.
    /// A function that looks for something returns nil when there is none.
    /// One that asks the server for something returns true, or false and why not.
    /// Only a call that is wrong in itself, such as a number where a name belongs, stops the script with an error.
    /// site/scripting/ lists them for script writers.
    /// </summary>
    internal sealed class ScriptLibrary
    {
        /// <summary>
        /// What the character is asked to do, for what stands in its way.
        /// </summary>
        private enum ActionKind
        {
            /// <summary>
            /// To move an item, buy or sell. The server takes one such request at a time.
            /// </summary>
            ItemRequest,

            /// <summary>
            /// To use something, which the retail client doesn't while an item request is out either.
            /// </summary>
            Use,

            /// <summary>
            /// To attack, cast or recall itself.
            /// </summary>
            Other,
        }

        private static readonly TimeSpan appraisalTimeout = TimeSpan.FromSeconds(10);
        private const string NotAnswered = "the server didn't answer";
        private const string NotKnown = "the client doesn't know that object";
        private const string NoCharacter = "no character is in the world";
        private const string OneCharacter = "the script was started for the character that is in the world, not at the character list";

        // How long a character that the server doesn't let in is asked for again, and how often. A server has a character in the world for some time
        // after its connection was lost.
        private const double DefaultLogInTimeout = 120;
        private static readonly TimeSpan logInRetry = TimeSpan.FromSeconds(5);

        // How long an attack may go on with no blow reported before the script takes it to be over, unless the script says.
        private const double DefaultAttackTimeout = 20;

        // How many attacks of a chase in a row may end without a blow: the creature may walk off just as the server begins one.
        private const int MostVainAttacks = 3;

        // A server ends a cancelled attack with the shot or the blow that is under way: on ACE that takes up to about two seconds.
        private static readonly TimeSpan attackEndTimeout = TimeSpan.FromSeconds(3);

        // What a character that is at something says to a request for something else: the server's error by its name, and the retail client's words.
        private const string TooBusy = nameof(WeenieError.YoureTooBusy);
        private const string OneItemAtATime = "You can only move or use one item at a time";

        // How often a fight that waits for the character to be free looks.
        private static readonly TimeSpan busyCheck = TimeSpan.FromSeconds(0.1);

        // How long the server has to answer a use before the script stops waiting, unless the script says.
        private const double DefaultUseTimeout = 10;

        // The same for a cast, which in the retail captures took up to 14 s, and for what the server may first walk the character over to: someone
        // to give to, an item to take, a container.
        private const double DefaultCastTimeout = 30;
        private const double DefaultGiveTimeout = 30;
        private const double DefaultPickUpTimeout = 30;
        private const double DefaultContainerTimeout = 30;

        // Taking a thing takes the character a second or two, and a corpse can have a hundred.
        private const double DefaultTakeAllTimeout = 300;

        // The way back to a corpse, and what there is to do at it.
        private const double DefaultRecoverTimeout = 900;
        private const double DefaultPermitTimeout = 10;

        // With the way over to a book, and as many as a hundred pages.
        private const double DefaultReadTimeout = 60;
        private const double DefaultRestTimeout = 600;

        // Every key in the packs may have to be tried, and then a lockpick again and again. An outfit is moved one item at a time.
        private const double DefaultUnlockTimeout = 60;
        private const double DefaultWearTimeout = 120;

        // The server asks after 1.1 s in the retail captures, and is done 0.2 s after the player has said yes.
        private const double DefaultCraftTimeout = 20;

        // A craft that fails uses up what it takes, and can destroy the item. So a script has to say when less than this will do.
        private const int DefaultCraftChance = 100;
        private const double DefaultShopTimeout = 30;

        // The server answered a salvaging within 0.1 s in the retail captures, and ACE doesn't when it takes none of the things.
        private const double DefaultSalvageTimeout = 10;
        private const double DefaultTradeTimeout = 30;

        // Whoever is invited to a fellowship has 30 s to answer on ACE, and the server says so when they haven't.
        private const double DefaultRecruitTimeout = 45;

        // The same for whoever is offered allegiance, after the way over to them.
        private const double DefaultSwearTimeout = 60;

        // How near the character comes to an object it goes to, how near it keeps to one it follows, and how long the way to one may take,
        // unless the script says.
        private const double DefaultGoToDistance = 2;
        private const double DefaultFollowDistance = 3;
        private const double DefaultGoToTimeout = 60;
        private const double DefaultGoToPlaceTimeout = 600;

        // How long a portal, with the way to it, and a recall may take. The recalls in the retail captures took up to 18 s to begin, and a character
        // that begins to teleport is there 7 s later.
        private const double DefaultPortalTimeout = 90;
        private const double DefaultRecallTimeout = 45;
        private const double DefaultJourneyTimeout = 3600;

        private static readonly Dictionary<string, RecallPlace> recallPlaces = new Dictionary<string, RecallPlace>(StringComparer.OrdinalIgnoreCase)
        {
            { "lifestone", RecallPlace.Lifestone },
            { "marketplace", RecallPlace.Marketplace },
            { "house", RecallPlace.House },
            { "mansion", RecallPlace.Mansion },
            { "hometown", RecallPlace.Hometown },
            { "pk_arena", RecallPlace.PkArena },
            { "pkl_arena", RecallPlace.PkLiteArena },
        };

        private readonly Script script;
        private readonly GameClient client;
        private readonly ScriptTeam team;
        private readonly SavedValues saved;
        private readonly ScriptFiles files;
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;

        // How many things the script has the character at, and how many of those are item requests.
        // They are counted from when they are asked for, which the client itself does only once they are sent.
        private int actions;
        private int itemRequests;

        // Lua's own string.rep.
        private LuaFunction repeatString;

        // What require has loaded, by the name it was asked for.
        private readonly Dictionary<string, LuaValue> modules = new Dictionary<string, LuaValue>(StringComparer.Ordinal);

        // How likely the spell that magic.best picks has to be to come off, unless the script says. One in five that fizzles still beats the level
        // below.
        private const double DefaultCastChance = 0.8;

        // The rules for loot, in the order they are tried, or the loot profile that took their place. Both are null while the script has set none.
        private List<LootRule> lootRules;
        private LootProfile lootProfile;

        public ScriptLibrary(Script script, GameClient client, ScriptTeam team, SavedValues saved, ScriptFiles files, ILogger logger, TimeProvider timeProvider)
        {
            this.script = script;
            this.client = client;
            this.team = team;
            this.saved = saved;
            this.files = files;
            this.logger = logger;
            this.timeProvider = timeProvider;
        }

        public void Register(LuaState state)
        {
            var globals = state.Environment;

            // Lua's own functions would read any file there is. A script has file and require.
            globals["dofile"] = LuaValue.Nil;
            globals["loadfile"] = LuaValue.Nil;

            var strings = globals["string"].Read<LuaTable>();
            repeatString = strings["rep"].Read<LuaFunction>();
            strings["rep"] = new LuaFunction("string.rep", StringRep);

            globals["print"] = new LuaFunction("print", Print);
            globals["sleep"] = new LuaFunction("sleep", Sleep);
            globals["on"] = new LuaFunction("on", On);
            globals["wait_for"] = new LuaFunction("wait_for", WaitFor);
            globals["logout"] = new LuaFunction("logout", LogOut);
            globals["now"] = new LuaFunction("now", (context, _) => Done(context.Return(script.Elapsed.TotalSeconds)));
            globals["every"] = new LuaFunction("every", Every);
            globals["command_delay"] = new LuaFunction("command_delay", CommandDelay);
            globals["require"] = new LuaFunction("require", Require);
            globals["appraise"] = World("appraise", Appraise);
            globals["use"] = World("use", Use);
            globals["unlock"] = World("unlock", Unlock);
            globals["craft"] = World("craft", Craft);
            globals["rest"] = World("rest", Rest);
            globals["cast"] = World("cast", Cast);
            globals["cast_wand"] = World("cast_wand", CastWand);
            globals["give"] = World("give", Give);
            globals["spell_info"] = new LuaFunction("spell_info", SpellInfo);

            var log = new LuaTable();
            log["debug"] = new LuaFunction("log.debug", (context, _) => Log(context, LogLevel.Debug, "log.debug"));
            log["info"] = new LuaFunction("log.info", (context, _) => Log(context, LogLevel.Information, "log.info"));
            log["warn"] = new LuaFunction("log.warn", (context, _) => Log(context, LogLevel.Warning, "log.warn"));
            log["error"] = new LuaFunction("log.error", (context, _) => Log(context, LogLevel.Error, "log.error"));
            globals["log"] = log;

            var chat = new LuaTable();
            chat["send"] = World("chat.send", ChatSend);
            chat["say"] = World("chat.say", ChatSay);
            chat["emote"] = World("chat.emote", ChatEmote);
            chat["tell"] = World("chat.tell", ChatTell);
            globals["chat"] = chat;

            var character = new LuaTable();
            character["id"] = World("character.id", (context, _) => Done(context.Return(client.Session.CharacterId)));
            character["name"] = World("character.name", CharacterName);
            character["level"] = World("character.level", (context, _) => Done(Return(context, client.Character.GetInt(PropertyInt.Level))));
            character["health"] = World("character.health", (context, _) => Done(Return(context, client.Character.Health?.Current)));
            character["stamina"] = World("character.stamina", (context, _) => Done(Return(context, client.Character.Stamina?.Current)));
            character["mana"] = World("character.mana", (context, _) => Done(Return(context, client.Character.Mana?.Current)));
            character["max_health"] = World("character.max_health", (context, _) => Done(Return(context, client.MaximumVitals.Health)));
            character["max_stamina"] = World("character.max_stamina", (context, _) => Done(Return(context, client.MaximumVitals.Stamina)));
            character["max_mana"] = World("character.max_mana", (context, _) => Done(Return(context, client.MaximumVitals.Mana)));
            character["enchantments"] = World("character.enchantments", CharacterEnchantments);
            character["time_left"] = World("character.time_left", CharacterTimeLeft);
            character["position"] = World("character.position", CharacterPosition);
            character["posture"] = World("character.posture", (context, _) => Done(context.Return(client.Motion.Posture is MotionCommand posture ? Describe(posture) : LuaValue.Nil)));
            character["in_portal_space"] = World("character.in_portal_space", (context, _) => Done(context.Return(client.Session.IsTeleporting)));
            character["experience"] = World("character.experience", CharacterExperience);
            character["skill_credits"] = World("character.skill_credits", (context, _) => Done(context.Return(client.Advancement.SkillCredits)));
            character["attribute"] = World("character.attribute", CharacterAttribute);
            character["skill"] = World("character.skill", CharacterSkill);
            character["skills"] = World("character.skills", CharacterSkills);
            character["raise_cost"] = World("character.raise_cost", CharacterRaiseCost);
            character["raise"] = World("character.raise", CharacterRaise);
            character["train"] = World("character.train", CharacterTrain);
            character["knows_spell"] = World("character.knows_spell", CharacterKnowsSpell);
            character["spells"] = World("character.spells", CharacterSpells);
            character["option"] = World("character.option", CharacterOption);
            character["options"] = World("character.options", CharacterOptions);
            character["property"] = World("character.property", CharacterProperty);
            character["properties"] = World("character.properties", CharacterProperties);
            character["burden"] = World("character.burden", CharacterBurden);
            character["vitae"] = World("character.vitae", (context, _) => Done(context.Return(client.Character.Vitae is Enchantment vitae ? Math.Round(1 - vitae.StatModValue, 4) : 0)));
            globals["character"] = character;

            var world = new LuaTable();
            world["objects"] = World("world.objects", WorldObjects);
            world["find"] = World("world.find", WorldFind);
            world["nearest"] = World("world.nearest", WorldNearest);
            world["get"] = World("world.get", WorldGet);
            world["position"] = World("world.position", WorldPlace);
            world["select"] = World("world.select", WorldSelect);
            world["selected"] = World("world.selected", (context, _) => Done(context.Return(client.Combat.SelectedId is not 0 and var id ? ScriptValues.FromObject(id, client.Objects) : LuaValue.Nil)));
            globals["world"] = world;

            var inventory = new LuaTable();
            inventory["items"] = World("inventory.items", InventoryItems);
            inventory["equipped"] = World("inventory.equipped", InventoryEquipped);
            inventory["find"] = World("inventory.find", InventoryFind);
            inventory["pick_up"] = World("inventory.pick_up", InventoryPickUp);
            inventory["drop"] = World("inventory.drop", InventoryDrop);
            inventory["move"] = World("inventory.move", InventoryMove);
            inventory["split"] = World("inventory.split", InventorySplit);
            inventory["merge"] = World("inventory.merge", InventoryMerge);
            inventory["salvage"] = World("inventory.salvage", InventorySalvage);
            inventory["equip"] = World("inventory.equip", InventoryEquip);
            inventory["dequip"] = World("inventory.dequip", InventoryDequip);
            inventory["outfit"] = World("inventory.outfit", InventoryOutfit);
            inventory["wear"] = World("inventory.wear", InventoryWear);
            globals["inventory"] = inventory;

            var container = new LuaTable();
            container["open"] = World("container.open", ContainerOpen);
            container["current"] = World("container.current", ContainerCurrent);
            container["items"] = World("container.items", ContainerItems);
            container["take"] = World("container.take", ContainerTake);
            container["take_all"] = World("container.take_all", ContainerTakeAll);
            container["close"] = World("container.close", ContainerClose);
            globals["container"] = container;

            var corpse = new LuaTable();
            corpse["deaths"] = World("corpse.deaths", CorpseDeaths);
            corpse["last_outside"] = World("corpse.last_outside", CorpseLastOutside);
            corpse["recover"] = World("corpse.recover", CorpseRecover);
            corpse["permit"] = World("corpse.permit", (context, _) => CorpsePermission(context, "corpse.permit", client.Corpses.PermitAsync));
            corpse["revoke"] = World("corpse.revoke", (context, _) => CorpsePermission(context, "corpse.revoke", client.Corpses.RevokeAsync));
            globals["corpse"] = corpse;

            var book = new LuaTable();
            book["read"] = World("book.read", BookRead);
            globals["book"] = book;

            var contract = new LuaTable();
            contract["list"] = World("contract.list", (context, _) => Done(context.Return(ScriptValues.FromObjects(client.Contracts.GetAll(), ScriptValues.FromContract))));
            contract["abandon"] = World("contract.abandon", ContractAbandon);
            globals["contract"] = contract;

            var quest = new LuaTable();
            quest["list"] = World("quest.list", QuestList);
            globals["quest"] = quest;

            var house = new LuaTable();
            house["info"] = World("house.info", (context, _) => Done(context.Return(client.Housing.Own is HouseData own ? ScriptValues.FromHouse(own, timeProvider.GetUtcNow()) : LuaValue.Nil)));
            house["sign"] = World("house.sign", HouseSign);
            house["containers"] = World("house.containers", (context, _) => Done(context.Return(ScriptValues.FromObjects(client.Housing.FindOwnContainers(), entry => ScriptValues.FromObject(entry.Object, entry.Distance)))));
            house["pay_rent"] = World("house.pay_rent", HousePayRent);
            house["guests"] = World("house.guests", HouseGuests);
            house["add_guest"] = World("house.add_guest", (context, _) => HouseGuest(context, "house.add_guest", true));
            house["remove_guest"] = World("house.remove_guest", (context, _) => HouseGuest(context, "house.remove_guest", false));
            house["add_allegiance"] = World("house.add_allegiance", (context, _) => HouseAllegiance(context, "house.add_allegiance", true));
            house["remove_allegiance"] = World("house.remove_allegiance", (context, _) => HouseAllegiance(context, "house.remove_allegiance", false));
            house["set_open"] = World("house.set_open", (context, _) => HouseSwitch(context, "house.set_open", client.Housing.SetOpenAsync));
            house["show_hooks"] = World("house.show_hooks", (context, _) => HouseSwitch(context, "house.show_hooks", client.Housing.ShowHooksAsync));
            globals["house"] = house;

            var magic = new LuaTable();
            magic["best"] = World("magic.best", MagicBest);
            magic["chance"] = World("magic.chance", (context, _) => MagicNumber(context, "magic.chance", client.Spellcasting.GetChance));
            magic["range"] = World("magic.range", (context, _) => MagicNumber(context, "magic.range", client.Spellcasting.GetRange));
            magic["time_left"] = World("magic.time_left", MagicTimeLeft);
            magic["components"] = World("magic.components", MagicComponents);
            magic["needs"] = World("magic.needs", MagicNeeds);
            globals["magic"] = magic;

            var loot = new LuaTable();
            loot["rules"] = new LuaFunction("loot.rules", LootRules);
            loot["load"] = new LuaFunction("loot.load", LootLoad);
            loot["check"] = World("loot.check", LootCheck);
            globals["loot"] = loot;

            var vendor = new LuaTable();
            vendor["open"] = World("vendor.open", VendorOpen);
            vendor["current"] = World("vendor.current", VendorCurrent);
            vendor["items"] = World("vendor.items", VendorItems);
            vendor["price"] = World("vendor.price", VendorPrice);
            vendor["buy"] = World("vendor.buy", VendorBuy);
            vendor["sell"] = World("vendor.sell", VendorSell);
            vendor["close"] = World("vendor.close", VendorClose);
            globals["vendor"] = vendor;

            var combat = new LuaTable();
            combat["mode"] = World("combat.mode", CombatModeFunction);
            combat["attack"] = World("combat.attack", CombatAttack);
            combat["peace_when_idle"] = World("combat.peace_when_idle", CombatPeaceWhenIdle);
            combat["cancel"] = World("combat.cancel", CombatCancel);
            combat["health"] = World("combat.health", CombatHealth);
            combat["kills"] = World("combat.kills", (context, _) => Done(context.Return(client.Combat.Kills)));
            globals["combat"] = combat;

            var movement = new LuaTable();
            movement["available"] = World("movement.available", (context, _) => Done(context.Return(client.Motion.IsAvailable)));
            movement["start"] = World("movement.start", MovementStart);
            movement["stop"] = World("movement.stop", MovementStop);
            movement["run"] = World("movement.run", MovementRun);
            movement["turn_to"] = World("movement.turn_to", MovementTurnTo);
            movement["jump"] = World("movement.jump", MovementJump);
            movement["face"] = World("movement.face", MovementFace);
            movement["go_to"] = World("movement.go_to", MovementGoTo);
            movement["follow"] = World("movement.follow", MovementFollow);
            movement["following"] = World("movement.following", (context, _) => Done(context.Return(client.Motion.IsFollowing)));
            movement["moving"] = World("movement.moving", (context, _) => Done(context.Return(client.Motion.IsMoving)));
            movement["on_ground"] = World("movement.on_ground", (context, _) => Done(context.Return(client.Motion.IsOnGround)));
            globals["movement"] = movement;

            var travel = new LuaTable();
            travel["portal"] = World("travel.portal", TravelPortal);
            travel["recall"] = World("travel.recall", TravelRecall);
            travel["to"] = World("travel.to", TravelTo);
            travel["route"] = World("travel.route", TravelRoute);
            travel["recalls"] = World("travel.recalls", TravelRecalls);
            travel["places"] = World("travel.places", TravelPlaces);
            globals["travel"] = travel;

            var trade = new LuaTable();
            trade["open"] = World("trade.open", TradeOpen);
            trade["current"] = World("trade.current", TradeCurrent);
            trade["add"] = World("trade.add", TradeAdd);
            trade["accept"] = World("trade.accept", TradeAccept);
            trade["decline"] = World("trade.decline", (context, _) => TradeRequest(context, "trade.decline", client.Trade.DeclineAsync));
            trade["reset"] = World("trade.reset", (context, _) => TradeRequest(context, "trade.reset", client.Trade.ClearAsync));
            trade["close"] = World("trade.close", (context, _) => TradeRequest(context, "trade.close", client.Trade.CloseAsync));
            globals["trade"] = trade;

            var fellowship = new LuaTable();
            fellowship["current"] = World("fellowship.current", FellowshipCurrent);
            fellowship["members"] = World("fellowship.members", FellowshipMembers);
            fellowship["create"] = World("fellowship.create", FellowshipCreate);
            fellowship["recruit"] = World("fellowship.recruit", FellowshipRecruit);
            fellowship["dismiss"] = World("fellowship.dismiss", (context, _) => FellowRequest(context, "fellowship.dismiss", client.Fellowship.DismissAsync));
            fellowship["set_leader"] = World("fellowship.set_leader", (context, _) => FellowRequest(context, "fellowship.set_leader", client.Fellowship.SetLeaderAsync));
            fellowship["set_open"] = World("fellowship.set_open", (context, _) => FellowshipSwitch(context, "fellowship.set_open", client.Fellowship.SetOpenAsync));
            fellowship["watch"] = World("fellowship.watch", (context, _) => FellowshipSwitch(context, "fellowship.watch", client.Fellowship.WatchAsync));
            fellowship["quit"] = World("fellowship.quit", (context, _) => FellowshipRequest(context, "fellowship.quit", client.Fellowship.QuitAsync));
            fellowship["disband"] = World("fellowship.disband", (context, _) => FellowshipRequest(context, "fellowship.disband", client.Fellowship.DisbandAsync));
            globals["fellowship"] = fellowship;

            var allegiance = new LuaTable();
            allegiance["current"] = World("allegiance.current", AllegianceCurrent);
            allegiance["members"] = World("allegiance.members", AllegianceMembers);
            allegiance["refresh"] = World("allegiance.refresh", (context, _) => AllegianceRequest(context, "allegiance.refresh", client.Allegiance.RefreshAsync));
            allegiance["swear"] = World("allegiance.swear", AllegianceSwear);
            allegiance["break_patron"] = World("allegiance.break_patron", (context, _) => AllegianceRequest(context, "allegiance.break_patron", client.Allegiance.BreakFromPatronAsync));
            allegiance["break_vassal"] = World("allegiance.break_vassal", AllegianceBreakVassal);
            allegiance["set_name"] = World("allegiance.set_name", (context, _) => PlayerRequest(context, "allegiance.set_name", client.AllegianceCommands.SetNameAsync));
            allegiance["motd"] = World("allegiance.motd", (context, _) => AllegianceAsked(context, "allegiance.motd", client.AllegianceCommands.GetMotdAsync,
                answer => answer.Result, answer => context.Return(answer.Text, answer.SetBy)));
            allegiance["set_motd"] = World("allegiance.set_motd", (context, _) => PlayerRequest(context, "allegiance.set_motd", client.AllegianceCommands.SetMotdAsync));
            allegiance["clear"] = World("allegiance.clear", AllegianceClear);
            allegiance["officers"] = World("allegiance.officers",
                (context, _) => AllegianceListed(context, "allegiance.officers", client.AllegianceCommands.GetOfficersAsync, line => ScriptValues.FromOfficer(line)));
            allegiance["set_officer"] = World("allegiance.set_officer", AllegianceSetOfficer);
            allegiance["remove_officer"] = World("allegiance.remove_officer",
                (context, _) => PlayerRequest(context, "allegiance.remove_officer", client.AllegianceCommands.RemoveOfficerAsync));
            allegiance["officer_titles"] = World("allegiance.officer_titles",
                (context, _) => AllegianceListed(context, "allegiance.officer_titles", client.AllegianceCommands.GetOfficerTitlesAsync, line => ScriptValues.GetOfficerTitle(line)));
            allegiance["set_officer_title"] = World("allegiance.set_officer_title", AllegianceSetOfficerTitle);
            allegiance["locked"] = World("allegiance.locked", (context, _) => AllegianceAsked(context, "allegiance.locked", client.AllegianceCommands.IsLockedAsync,
                answer => answer.Result, answer => context.Return(answer.IsLocked)));
            allegiance["lock"] = World("allegiance.lock", (context, _) => AllegianceRequest(context, "allegiance.lock", token => client.AllegianceCommands.SetLockedAsync(true, token)));
            allegiance["unlock"] = World("allegiance.unlock", (context, _) => AllegianceRequest(context, "allegiance.unlock", token => client.AllegianceCommands.SetLockedAsync(false, token)));
            allegiance["approved"] = World("allegiance.approved", (context, _) => AllegianceListed(context, "allegiance.approved", client.AllegianceCommands.GetApprovedAsync, line => line));
            allegiance["approve"] = World("allegiance.approve", (context, _) => PlayerRequest(context, "allegiance.approve", client.AllegianceCommands.ApproveAsync));
            allegiance["bans"] = World("allegiance.bans", (context, _) => AllegianceListed(context, "allegiance.bans", client.AllegianceCommands.GetBansAsync, line => line));
            allegiance["ban"] = World("allegiance.ban", (context, _) => PlayerRequest(context, "allegiance.ban", client.AllegianceCommands.BanAsync));
            allegiance["unban"] = World("allegiance.unban", (context, _) => PlayerRequest(context, "allegiance.unban", client.AllegianceCommands.UnbanAsync));
            allegiance["boot"] = World("allegiance.boot", AllegianceBoot);
            allegiance["chat_kick"] = World("allegiance.chat_kick", AllegianceChatKick);
            allegiance["chat_gag"] = World("allegiance.chat_gag",
                (context, _) => PlayerRequest(context, "allegiance.chat_gag", (name, token) => client.AllegianceCommands.SetGaggedAsync(name, true, token)));
            allegiance["chat_ungag"] = World("allegiance.chat_ungag",
                (context, _) => PlayerRequest(context, "allegiance.chat_ungag", (name, token) => client.AllegianceCommands.SetGaggedAsync(name, false, token)));
            globals["allegiance"] = allegiance;

            var friend = new LuaTable();
            friend["list"] = World("friend.list", (context, _) => Done(context.Return(ScriptValues.FromObjects(client.Friends.All, one => ScriptValues.FromFriend(one)))));
            friend["add"] = World("friend.add", (context, _) => PlayerRequest(context, "friend.add", client.Friends.AddAsync));
            friend["remove"] = World("friend.remove", (context, _) => PlayerRequest(context, "friend.remove", client.Friends.RemoveAsync));
            friend["clear"] = World("friend.clear", FriendClear);
            globals["friend"] = friend;

            var squelch = new LuaTable();
            squelch["list"] = World("squelch.list",
                (context, _) => Done(context.Return(ScriptValues.FromObjects(client.Squelches.Characters, one => ScriptValues.FromSquelched(one)))));
            squelch["add"] = World("squelch.add", (context, _) => SquelchPlayer(context, "squelch.add", true));
            squelch["remove"] = World("squelch.remove", (context, _) => SquelchPlayer(context, "squelch.remove", false));
            squelch["hidden"] = World("squelch.hidden", (context, _) => Done(context.Return(ScriptValues.FromSquelchedTypes(client.Squelches.Everyone))));
            squelch["hide"] = World("squelch.hide", (context, _) => SquelchType(context, "squelch.hide", true));
            squelch["show"] = World("squelch.show", (context, _) => SquelchType(context, "squelch.show", false));
            globals["squelch"] = squelch;

            var title = new LuaTable();
            title["list"] = World("title.list", TitleList);
            title["show"] = World("title.show", TitleShow);
            globals["title"] = title;

            var account = new LuaTable();
            account["name"] = new LuaFunction("account.name", (context, _) => Done(context.Return(client.Session.AccountName ?? string.Empty)));
            account["characters"] = new LuaFunction("account.characters", AccountCharacters);
            account["character"] = new LuaFunction("account.character", AccountCharacter);
            account["log_in"] = new LuaFunction("account.log_in", AccountLogIn);
            account["log_out"] = new LuaFunction("account.log_out", AccountLogOut);
            globals["account"] = account;

            var server = new LuaTable();
            server["name"] = new LuaFunction("server.name", (context, _) => Done(context.Return(client.Session.Server?.Name is string name ? name : LuaValue.Nil)));
            server["players"] = new LuaFunction("server.players", (context, _) => Done(ReturnCount(context, client.Session.Server?.Connections)));
            server["max_players"] = new LuaFunction("server.max_players", (context, _) => Done(ReturnCount(context, client.Session.Server?.MaxConnections)));
            globals["server"] = server;

            var file = new LuaTable();
            file["read"] = new LuaFunction("file.read", FileRead);
            file["lines"] = new LuaFunction("file.lines", FileLines);
            file["write"] = new LuaFunction("file.write", (context, _) => FileChange(context, "file.write", ScriptFiles.Write));
            file["append"] = new LuaFunction("file.append", (context, _) => FileChange(context, "file.append", ScriptFiles.Append));
            file["delete"] = new LuaFunction("file.delete", FileDelete);
            file["exists"] = new LuaFunction("file.exists", (context, _) => Done(context.Return(File.Exists(FilePath(context, 0, "file.exists")))));
            file["list"] = new LuaFunction("file.list", FileList);
            globals["file"] = file;

            // Of Lua's os only the clock: the rest runs programs, ends the client and reads what is no script's business.
            var clock = new LuaTable();
            state.OpenOperatingSystemLibrary();

            foreach (var name in new[] { "clock", "date", "difftime", "time" })
                clock[name] = globals["os"].Read<LuaTable>()[name];

            globals["os"] = clock;
            state.LoadedModules["os"] = clock;

            var kept = new LuaTable();
            kept["get"] = new LuaFunction("saved.get", SavedGet);
            kept["set"] = new LuaFunction("saved.set", SavedSet);
            kept["all"] = new LuaFunction("saved.all", SavedAll);
            RefuseAssignment(kept, "saved");
            globals["saved"] = kept;

            var shared = new LuaTable();
            shared["get"] = new LuaFunction("team.get", TeamGet);
            shared["set"] = new LuaFunction("team.set", TeamSet);
            shared["add"] = new LuaFunction("team.add", TeamAdd);
            shared["claim"] = new LuaFunction("team.claim", TeamClaim);
            shared["release"] = new LuaFunction("team.release", TeamRelease);
            shared["say"] = new LuaFunction("team.say", TeamSay);
            shared["tell"] = new LuaFunction("team.tell", TeamTell);
            shared["members"] = new LuaFunction("team.members", TeamMembers);
            RefuseAssignment(shared, "team");
            globals["team"] = shared;
        }

        /// <summary>
        /// A function that is about the character or the world around it.
        /// In a script that began at the character list there may be no character in the world, or it may leave while the function waits:
        /// the script is then given nil and why, and goes on.
        /// </summary>
        private LuaFunction World(string name, Func<LuaFunctionExecutionContext, CancellationToken, ValueTask<int>> function)
        {
            if (!script.IsForAccount)
                return new LuaFunction(name, function);

            return new LuaFunction(name, async (context, cancellationToken) =>
            {
                if (!script.HasCharacter)
                    return context.Return(LuaValue.Nil, NoCharacter);

                try
                {
                    return await function(context, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e) when ((e is OperationCanceledException || e is InvalidOperationException) && !script.HasCharacter && !script.StopToken.IsCancellationRequested)
                {
                    return context.Return(LuaValue.Nil, NoCharacter);
                }
            });
        }

        /// <summary>
        /// Has saved.kills = 5 fail, and say what to write. It would look as if it had saved something.
        /// </summary>
        private static void RefuseAssignment(LuaTable table, string name)
        {
            var metatable = new LuaTable();
            metatable["__newindex"] = new LuaFunction($"{name}.set", (context, _) =>
                throw new LuaRuntimeException(context.State, $"'{name}' keeps nothing that is assigned to it: write {name}.set(\"{context.GetArgument(1)}\", value)", 1));

            table.Metatable = metatable;
        }

        // ---------------------------------------------------------------- the script itself

        /// <summary>
        /// Lua's string.rep, which could otherwise fill the memory with one call. It refuses in Lua's own words.
        /// </summary>
        private async ValueTask<int> StringRep(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (context.HasArgument(1) && context.GetArgument(0).TryRead<string>(out var text) && context.GetArgument(1).TryRead<double>(out var times))
            {
                var separator = context.HasArgument(2) && context.GetArgument(2).TryRead<string>(out var given) ? given.Length : 0;

                // A character takes two bytes.
                if ((text.Length + separator) * times * 2 > script.Limits.MaxMemory)
                    throw new LuaRuntimeException(context.State, "resulting string too large", 1);
            }

            return context.Return(await context.State.CallAsync(repeatString, context.Arguments.ToArray(), cancellationToken).ConfigureAwait(false));
        }

        private ValueTask<int> Print(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            logger.LogInformation("{Text}", Join(context));
            return Done(context.Return());
        }

        private ValueTask<int> Log(LuaFunctionExecutionContext context, LogLevel level, string function)
        {
            logger.Log(level, "{Text}", Join(context));
            return Done(context.Return());
        }

        private async ValueTask<int> Sleep(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var seconds = Number(context, 0, "sleep");
            if (!(seconds >= 0) || seconds > TimeSpan.MaxValue.TotalSeconds / 2)
                throw Bad(context, 0, "sleep", "a number of seconds, 0 or more");

            await script.WaitAnywhereAsync(async token =>
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), timeProvider, token).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);

            return context.Return();
        }

        /// <summary>
        /// on(event, function) has the function called at each event of a kind, beside any others the script has for it, and returns a function
        /// that stops that. on(event, nil) stops all of them.
        /// </summary>
        private ValueTask<int> On(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var eventName = EventName(context, 0, "on");
            var handler = context.HasArgument(1) ? context.GetArgument(1) : LuaValue.Nil;

            if (handler.Type == LuaValueType.Nil)
            {
                script.RemoveHandlers(eventName);
                return Done(context.Return());
            }

            if (!handler.TryRead<LuaFunction>(out var function))
                throw Bad(context, 1, "on", "a function, or nil to stop hearing of the event");

            return Done(context.Return(Stopper(script.AddHandler(eventName, function))));
        }

        private async ValueTask<int> WaitFor(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var eventName = EventName(context, 0, "wait_for");
            TimeSpan? timeout = null;

            if (context.HasArgument(1) && context.GetArgument(1).Type != LuaValueType.Nil)
            {
                var seconds = Number(context, 1, "wait_for");
                if (!(seconds >= 0) || seconds > TimeSpan.MaxValue.TotalSeconds / 2)
                    throw Bad(context, 1, "wait_for", "a number of seconds, 0 or more");

                timeout = TimeSpan.FromSeconds(seconds);
            }

            var arrived = await script.WaitForEventAsync(eventName, timeout).ConfigureAwait(false);
            return arrived == null ? context.Return(LuaValue.Nil) : context.Return(arrived);
        }

        private ValueTask<int> LogOut(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            script.LogOut();
            return Done(context.Return());
        }

        /// <summary>
        /// every(seconds, function): calls the function again and again, and returns a function that stops it.
        /// </summary>
        private ValueTask<int> Every(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var seconds = Number(context, 0, "every");
            if (!(seconds > 0) || seconds > TimeSpan.MaxValue.TotalSeconds / 2)
                throw Bad(context, 0, "every", "a number of seconds, more than 0");

            if (!context.HasArgument(1) || !context.GetArgument(1).TryRead<LuaFunction>(out var function))
                throw Bad(context, 1, "every", "a function");

            return Done(context.Return(Stopper(script.StartTimer(TimeSpan.FromSeconds(seconds), function))));
        }

        /// <summary>
        /// What a script calls to stop something it began.
        /// </summary>
        private static LuaFunction Stopper(Action stop)
        {
            return new LuaFunction("stop", (context, _) =>
            {
                stop();
                return Done(context.Return());
            });
        }

        /// <summary>
        /// command_delay(seconds) sets the least time between two things the script sends the server, and command_delay() returns it.
        /// </summary>
        private ValueTask<int> CommandDelay(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (context.HasArgument(0) && context.GetArgument(0).Type != LuaValueType.Nil)
            {
                var seconds = Number(context, 0, "command_delay");
                if (!(seconds >= 0) || seconds > 3600)
                    throw Bad(context, 0, "command_delay", "a number of seconds, from 0 to 3600");

                script.CommandDelay = TimeSpan.FromSeconds(seconds);
            }

            return Done(context.Return(script.CommandDelay.TotalSeconds));
        }

        /// <summary>
        /// Runs another Lua file once and returns what it returned, as Lua's own require does.
        /// The file is looked for beside the script: "common" is common.lua there, and "lib.common" is common.lua in its lib folder.
        /// </summary>
        private async ValueTask<int> Require(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "require");

            if (modules.TryGetValue(name, out var loaded))
                return context.Return(loaded);

            foreach (var character in name)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character != '_' && character != '-' && character != '.')
                    throw Bad(context, 0, "require", "a module's name, of letters, digits, '_' and '-', with '.' between folders");
            }

            if (name.Length == 0 || name.StartsWith('.') || name.EndsWith('.') || name.Contains("..", StringComparison.Ordinal))
                throw Bad(context, 0, "require", "a module's name, of letters, digits, '_' and '-', with '.' between folders");

            var relative = name.Replace('.', Path.DirectorySeparatorChar) + ".lua";
            var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(script.Path)), relative);

            string source;
            try
            {
                source = File.ReadAllText(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                throw new LuaRuntimeException(context.State, $"module '{name}' not found: {e.Message}", 1);
            }

            var chunk = context.State.Load(source, "@" + relative.Replace(Path.DirectorySeparatorChar, '/'), null);
            var results = await context.State.CallAsync(chunk, new LuaValue[] { name }, cancellationToken).ConfigureAwait(false);

            // As in Lua: a module that returns nothing counts as true.
            loaded = results.Length > 0 && results[0].Type != LuaValueType.Nil ? results[0] : true;
            modules[name] = loaded;
            return context.Return(loaded);
        }

        // ---------------------------------------------------------------- chat

        private async ValueTask<int> ChatSend(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var line = Text(context, 0, "chat.send");
            await script.PaceAsync().ConfigureAwait(false);

            var result = client.Chat.Submit(line);

            switch (result.Outcome)
            {
                case ChatInputOutcome.Refused:
                    return context.Return(false, result.Message ?? "refused");

                case ChatInputOutcome.NotSupported:
                    return context.Return(false, "this client doesn't do that command yet");

                default:
                    return context.Return(true);
            }
        }

        private async ValueTask<int> ChatSay(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var text = Text(context, 0, "chat.say");
            await script.PaceAsync().ConfigureAwait(false);

            client.Chat.Say(text);
            return context.Return();
        }

        private async ValueTask<int> ChatEmote(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var text = Text(context, 0, "chat.emote");
            await script.PaceAsync().ConfigureAwait(false);

            client.Chat.Emote(text);
            return context.Return();
        }

        private async ValueTask<int> ChatTell(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var text = Text(context, 1, "chat.tell");
            var target = context.HasArgument(0) ? context.GetArgument(0) : LuaValue.Nil;

            // A name, or someone the script has found.
            var name = target.Type == LuaValueType.String ? target.Read<string>() : null;
            var id = name == null ? ObjectId(context, 0, "chat.tell") : 0;

            await script.PaceAsync().ConfigureAwait(false);

            if (name != null)
                client.Chat.Tell(name, text);
            else
                client.Chat.Tell(id, text);

            return context.Return();
        }

        // ---------------------------------------------------------------- the character

        private ValueTask<int> CharacterName(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = client.Objects.Player?.Name;
            return Done(name == null ? context.Return(LuaValue.Nil) : context.Return(name));
        }

        private ValueTask<int> CharacterPosition(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var player = client.Objects.Player;

            if (player == null || !player.Position.IsInWorld)
                return Done(context.Return(LuaValue.Nil));

            return Done(context.Return(ScriptValues.FromPosition(player.Position)));
        }

        /// <summary>
        /// character.experience(): what the character has earned, what of it is left to spend, and how much more the next level takes.
        /// </summary>
        private ValueTask<int> CharacterExperience(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var table = new LuaTable();
            table["total"] = client.Character.GetInt64(PropertyInt64.TotalExperience) ?? 0;
            table["unspent"] = client.Advancement.UnspentExperience;

            if (client.Advancement.ExperienceToNextLevel is long left)
                table["to_next_level"] = left;

            return Done(context.Return(table));
        }

        /// <summary>
        /// character.attribute(name): what the character started with and has raised, and as a second value what the enchantments make of it.
        /// </summary>
        private ValueTask<int> CharacterAttribute(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!Stat.TryParse(Text(context, 0, "character.attribute"), out var stat) || stat.Attribute == PropertyAttribute.Undef)
                throw Bad(context, 0, "character.attribute", "an attribute's name, such as 'Strength'");

            return Done(client.Advancement.GetValue(stat) is (int value, int current) ? context.Return(value, current) : context.Return(LuaValue.Nil));
        }

        private ValueTask<int> CharacterSkill(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var skill = SkillName(context, 0, "character.skill");

            return Done(context.Return(client.Character.GetSkill(skill) is SkillState state ? ScriptValues.FromSkill(state with { Skill = skill }, client) : LuaValue.Nil));
        }

        /// <summary>
        /// character.skills() lists every skill the character has, by name. The dat files leave out the ones the game no longer has.
        /// </summary>
        private ValueTask<int> CharacterSkills(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var skills = client.Character.GetSkills().Where(pair => client.Advancement.IsInGame(pair.Key)).Select(pair => pair.Value with { Skill = pair.Key });

            return Done(context.Return(ScriptValues.FromObjects(skills.OrderBy(skill => skill.Skill.ToString(), StringComparer.Ordinal).ToList(),
                skill => ScriptValues.FromSkill(skill, client))));
        }

        /// <summary>
        /// character.raise_cost(name, points): the experience it takes to raise an attribute, a vital or a skill, by one point unless told otherwise.
        /// </summary>
        private ValueTask<int> CharacterRaiseCost(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var stat = StatName(context, 0, "character.raise_cost");
            var points = Points(context, 1, "character.raise_cost");

            if (client.Advancement.GetCost(stat, points) is long cost)
                return Done(context.Return(cost));

            return Done(context.Return(LuaValue.Nil, client.Advancement.WhyNotRaised(stat, points)));
        }

        /// <summary>
        /// character.raise(name, points, { timeout = 10 }) spends experience on an attribute, a vital or a skill, and waits for the server to do it.
        /// </summary>
        private async ValueTask<int> CharacterRaise(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var stat = StatName(context, 0, "character.raise");
            var points = Points(context, 1, "character.raise");
            var timeout = Timeout(context, 2, "character.raise", DefaultUseTimeout);

            return await ReturnUseAsync(context, timeout, token => client.Advancement.RaiseAsync(stat, points, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// character.train(skill, { timeout = 10 }) spends skill credits on a skill, and waits for the server to do it.
        /// </summary>
        private async ValueTask<int> CharacterTrain(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var skill = SkillName(context, 0, "character.train");
            var timeout = Timeout(context, 1, "character.train", DefaultUseTimeout);

            return await ReturnUseAsync(context, timeout, token => client.Advancement.TrainAsync(skill, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// What experience can be spent on, by the name a script gives it.
        /// </summary>
        private static Stat StatName(LuaFunctionExecutionContext context, int index, string function)
        {
            if (!Stat.TryParse(Text(context, index, function), out var stat))
                throw Bad(context, index, function, "the name of an attribute, a vital or a skill, such as 'Strength', 'Health' or 'MeleeDefense'");

            return stat;
        }

        private static Skill SkillName(LuaFunctionExecutionContext context, int index, string function)
        {
            if (!Stat.TryParse(Text(context, index, function), out var stat) || stat.Skill == Skill.None)
                throw Bad(context, index, function, "a skill's name as ACE spells it, such as 'Healing' or 'MeleeDefense'");

            return stat.Skill;
        }

        /// <summary>
        /// By how many points to raise something: one, unless the script says.
        /// </summary>
        private static int Points(LuaFunctionExecutionContext context, int index, string function)
        {
            if (!context.HasArgument(index) || context.GetArgument(index).Type == LuaValueType.Nil)
                return 1;

            return WholeNumber(context.GetArgument(index)) ?? throw Bad(context, index, function, "how many points, a whole number from 1");
        }

        private ValueTask<int> CharacterKnowsSpell(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(TryGetSpell(context, 0, "character.knows_spell", out var spellId, out _) && client.Character.KnowsSpell(spellId)));
        }

        /// <summary>
        /// character.spells() lists the spells the character knows, by name.
        /// </summary>
        private ValueTask<int> CharacterSpells(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var spells = client.Character.GetSpells().Select(id => (Id: id, Spell: FindSpell(id)));

            return Done(context.Return(ScriptValues.FromObjects(spells.OrderBy(one => one.Spell?.Name, StringComparer.Ordinal).ThenBy(one => one.Id).ToList(),
                one => ScriptValues.FromSpell(one.Id, one.Spell))));
        }

        /// <summary>
        /// spell_info(spell): what the dat files have about a spell, by its name or number, whether the character knows it or not.
        /// </summary>
        private ValueTask<int> SpellInfo(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetSpell(context, 0, "spell_info", out var spellId, out var problem))
                return Done(context.Return(LuaValue.Nil, problem));

            if (client.Spellcasting.Spells == null)
                return Done(context.Return(LuaValue.Nil, "the spells are in the dat files"));

            var spell = FindSpell(spellId);
            return Done(spell == null ? context.Return(LuaValue.Nil, $"no spell has the number {spellId}") : context.Return(ScriptValues.FromSpell(spellId, spell)));
        }

        /// <summary>
        /// A spell from the dat files, or null.
        /// </summary>
        private SpellBase FindSpell(uint spellId)
        {
            return client.Spellcasting.Spells != null && client.Spellcasting.Spells.TryGet(spellId, out var spell) ? spell : null;
        }

        /// <summary>
        /// character.enchantments() lists the enchantments that do something to the character now.
        /// </summary>
        private ValueTask<int> CharacterEnchantments(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(client.Character.GetEnchantmentsInEffect(), one => ScriptValues.FromEnchantment(one, client))));
        }

        /// <summary>
        /// character.time_left(spell): for how many more seconds the character has what the spell does, from the spell itself or from one of its kind
        /// that is as strong or stronger. It is 0 when the character doesn't have it, and math.huge when it doesn't end.
        /// </summary>
        private ValueTask<int> CharacterTimeLeft(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetSpell(context, 0, "character.time_left", out var spellId, out var problem))
                return Done(context.Return(LuaValue.Nil, problem));

            var spells = client.Spellcasting.Spells;
            if (spells == null && context.GetArgument(0).Type == LuaValueType.String)
                return Done(context.Return(LuaValue.Nil, "a spell's name needs the dat files"));

            return Done(context.Return(client.Spellcasting.GetTimeLeft(spellId, client.Session.CharacterId)));
        }

        /// <summary>
        /// magic.best(spell, options): the strongest spell of a kind that the character knows, has the mana and the components for and is good enough
        /// to cast, or nil and why there is none. The kind is named by any of its spells, or by a spell's name without its level.
        /// The options may say how likely it has to be to come off, and how much mana it may cost.
        /// </summary>
        private ValueTask<int> MagicBest(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var options = Options(context, 1, "magic.best");
            var chance = DefaultCastChance;

            if (options != null && options["chance"].Type != LuaValueType.Nil && (!options["chance"].TryRead(out chance) || !(chance >= 0 && chance <= 1)))
                throw Bad(context, 1, "magic.best", "chance as a number from 0 to 1");

            double? mana = null;
            if (options != null && options["mana"].Type != LuaValueType.Nil)
                mana = options["mana"].TryRead<double>(out var most) ? most : throw Bad(context, 1, "magic.best", "mana as a number");

            if (!TryGetSpell(context, 0, "magic.best", out var spellId, out var problem, isKind: true))
                return Done(context.Return(LuaValue.Nil, problem));

            var best = client.Spellcasting.FindBest(spellId, chance, mana, out problem);
            return Done(best == 0 ? context.Return(LuaValue.Nil, problem) : context.Return(ScriptValues.FromSpell(best, FindSpell(best))));
        }

        /// <summary>
        /// magic.chance(spell) and magic.range(spell): a number that depends on how good the character is, or nil and why.
        /// </summary>
        private ValueTask<int> MagicNumber(LuaFunctionExecutionContext context, string function, Func<uint, double?> get)
        {
            if (!TryGetSpell(context, 0, function, out var spellId, out var problem))
                return Done(context.Return(LuaValue.Nil, problem));

            if (get(spellId) is double number)
                return Done(context.Return(number));

            return Done(context.Return(LuaValue.Nil, client.Spellcasting.Spells == null ? "the spells are in the dat files" : $"no spell has the number {spellId}"));
        }

        /// <summary>
        /// magic.time_left(spell, target): for how many more seconds the target has what the spell does, as far as the character has cast it there.
        /// Without a target it is the character itself. A name without a level is for a spell of any level.
        /// </summary>
        private ValueTask<int> MagicTimeLeft(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetSpell(context, 0, "magic.time_left", out var spellId, out var problem, isKind: true))
                return Done(context.Return(LuaValue.Nil, problem));

            if (client.Spellcasting.Spells == null)
                return Done(context.Return(LuaValue.Nil, "the spells are in the dat files"));

            var targetId = client.Session.CharacterId;
            if (context.HasArgument(1) && context.GetArgument(1).Type != LuaValueType.Nil
                && !TryGetItem(context, 1, "magic.time_left", ThingsToUse, "nothing carried or nearby", out targetId, out problem))
                return Done(context.Return(LuaValue.Nil, problem));

            return Done(context.Return(client.Spellcasting.GetTimeLeft(spellId, targetId)));
        }

        /// <summary>
        /// magic.components(name): how many the character has of a spell component. Without a name, it lists all that the character has.
        /// </summary>
        private ValueTask<int> MagicComponents(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = context.HasArgument(0) && context.GetArgument(0).Type != LuaValueType.Nil ? Text(context, 0, "magic.components") : null;

            if (client.Spellcasting.Spells == null)
                return Done(context.Return(LuaValue.Nil, "the spells are in the dat files"));

            var names = client.Spellcasting.Spells.ComponentNames;
            var carried = client.Spellcasting.CountComponents();

            if (name == null)
            {
                return Done(context.Return(ScriptValues.FromObjects(carried.OrderBy(one => names[one.Key], StringComparer.Ordinal).ToList(), one =>
                {
                    var table = new LuaTable();
                    table["name"] = names[one.Key];
                    table["count"] = one.Value;
                    return table;
                })));
            }

            var meant = names.Where(one => ObjectSearch.FitsPattern(one.Value, name)).ToList();

            return Done(meant.Count == 0
                ? context.Return(LuaValue.Nil, $"no spell component is called '{name}'")
                : context.Return(meant.Sum(one => carried.GetValueOrDefault(one.Key))));
        }

        /// <summary>
        /// magic.needs(spell) lists the components that one cast of a spell takes, with how many the character has of each.
        /// </summary>
        private ValueTask<int> MagicNeeds(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetSpell(context, 0, "magic.needs", out var spellId, out var problem))
                return Done(context.Return(LuaValue.Nil, problem));

            if (client.Spellcasting.Spells == null)
                return Done(context.Return(LuaValue.Nil, "the spells are in the dat files"));

            return Done(context.Return(ScriptValues.FromObjects(client.Spellcasting.GetComponents(spellId), ScriptValues.FromComponent)));
        }

        /// <summary>
        /// character.option(name) returns whether an option is on, and character.option(name, value) turns it on or off.
        /// </summary>
        private async ValueTask<int> CharacterOption(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!CharacterOptionNames.TryParse(Text(context, 0, "character.option"), out var first, out var second))
                throw Bad(context, 0, "character.option", "an option's name as /config takes it, such as 'AutoRepeatAttack'");

            if (!context.HasArgument(1) || context.GetArgument(1).Type == LuaValueType.Nil)
                return context.Return(first != 0 ? client.Character.HasOption(first) : client.Character.HasOption(second));

            if (!context.GetArgument(1).TryRead<bool>(out var on))
                throw Bad(context, 1, "character.option", "true or false");

            await script.PaceAsync().ConfigureAwait(false);

            if (first != 0 ? client.Settings.Set(first, on) : client.Settings.Set(second, on))
                return context.Return(true);

            return context.Return(false, "the server hasn't described the character yet");
        }

        private ValueTask<int> CharacterOptions(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var table = new LuaTable();

            foreach (var name in CharacterOptionNames.All)
            {
                CharacterOptionNames.TryParse(name, out var first, out var second);
                table[name] = first != 0 ? client.Character.HasOption(first) : client.Character.HasOption(second);
            }

            return Done(context.Return(table));
        }

        /// <summary>
        /// character.property(name): one of the character's properties, by ACE's name for it, or nil when it doesn't have it.
        /// </summary>
        private ValueTask<int> CharacterProperty(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var value = client.Character.GetProperty(Text(context, 0, "character.property"), out var isProperty);

            return isProperty ? Done(context.Return(ScriptValues.FromProperty(value))) : throw Bad(context, 0, "character.property", "a property's name as ACE spells it, such as 'NumDeaths'");
        }

        /// <summary>
        /// character.properties(): all that the server has told of the character, by ACE's names.
        /// </summary>
        private ValueTask<int> CharacterProperties(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var table = new LuaTable();

            foreach (var (name, value) in client.Character.GetProperties())
                table[name] = ScriptValues.FromProperty(value);

            return Done(context.Return(table));
        }

        /// <summary>
        /// character.burden(): how much the character carries, and how much it can before it slows down.
        /// </summary>
        private ValueTask<int> CharacterBurden(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var capacity = EnchantmentRules.GetCarryingCapacity(client.Character, client.Character.GetEnchantments());
            return Done(context.Return(client.Character.GetInt(PropertyInt.EncumbranceVal) ?? 0, capacity));
        }

        // ---------------------------------------------------------------- the account

        private ValueTask<int> AccountCharacters(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var shown = CharacterChoice.InRetailOrder(client.Session.Characters.GetValueOrDefault().Characters);
            var list = new LuaTable(shown.Count, 0);

            for (var place = 0; place < shown.Count; place++)
                list[place + 1] = ScriptValues.FromCharacter(shown[place], place);

            return Done(context.Return(list));
        }

        private ValueTask<int> AccountCharacter(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(script.HasCharacter && client.CurrentCharacter is CharacterIdentity one ? context.Return(ScriptValues.FromCharacter(one)) : context.Return(LuaValue.Nil));
        }

        /// <summary>
        /// account.log_in(character, { timeout = 120 }) has one of the account's characters enter the world, after the one that is in it has left.
        /// While the server still has the character from before, or is busy, it asks again until the time is up.
        /// </summary>
        private async ValueTask<int> AccountLogIn(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "account.log_in", DefaultLogInTimeout);
            var began = script.Elapsed;
            var who = OrNil(context, 0);
            var name = who.Type == LuaValueType.String ? who.Read<string>() : null;
            var id = name == null ? ObjectId(who) ?? throw Bad(context, 0, "account.log_in", "a character's name, or one of account.characters()") : 0;

            if (!script.IsForAccount)
                return context.Return(false, OneCharacter);

            CharacterIdentity? found = null;

            foreach (var one in client.Session.Characters.GetValueOrDefault().Characters)
            {
                if (name == null ? one.Id == id : string.Equals(one.Name.TrimStart('+'), name.TrimStart('+'), StringComparison.OrdinalIgnoreCase))
                    found = one;
            }

            if (found is not CharacterIdentity character)
                return context.Return(false, name == null ? "the account has no such character" : $"the account has no character named '{name}'");

            if (character.SecondsGreyedOut != 0)
                return context.Return(false, $"{character.Name} is waiting to be deleted");

            while (true)
            {
                if (script.HasCharacter && client.Session.CharacterId == character.Id)
                    return context.Return(true);

                if (await LeaveWorldAsync().ConfigureAwait(false) is string problem)
                    return context.Return(false, problem);

                try
                {
                    // It isn't called off when the script is stopped: the server has been asked, and lets the character in.
                    await script.WaitAnywhereAsync(async token =>
                    {
                        await Unhurried(client.EnterWorldAsync(character.Id)).WaitAsync(token).ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);

                    return context.Return(true);
                }
                catch (LoginRejectedException e) when (e.MayPass && script.Elapsed - began + logInRetry < timeout)
                {
                    logger.LogInformation("{Character} can't enter the world yet: {Reason}", character.Name, e.Message);
                }
                catch (Exception e) when (e is LoginRejectedException || e is TimeoutException || e is ClientConnectionException || e is InvalidOperationException)
                {
                    return context.Return(false, e.Message);
                }

                await script.WaitAnywhereAsync(async token =>
                {
                    await Task.Delay(logInRetry, timeProvider, token).ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// account.log_out() takes the character out of the world, back to the list of characters, and the script goes on.
        /// </summary>
        private async ValueTask<int> AccountLogOut(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!script.IsForAccount)
                return context.Return(false, OneCharacter);

            return await LeaveWorldAsync().ConfigureAwait(false) is string problem ? context.Return(false, problem) : context.Return(true);
        }

        /// <summary>
        /// Has the character leave the world, if one is in it. Returns why it is still there, or null.
        /// </summary>
        private async ValueTask<string> LeaveWorldAsync()
        {
            if (client.Session.State == ClientSessionState.CharacterSelect)
                return null;

            if (client.Session.State != ClientSessionState.InWorld)
                return "a character is on its way into the world or out of it";

            try
            {
                await script.WaitAnywhereAsync(async token =>
                {
                    await Unhurried(client.LeaveWorldAsync()).WaitAsync(token).ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);

                return null;
            }
            catch (Exception e) when (e is TimeoutException || e is ClientConnectionException || e is LoginRejectedException || e is InvalidOperationException)
            {
                return e.Message;
            }
        }

        /// <summary>
        /// Something that goes on whether or not anybody waits for it to the end. How it fails then is nobody's concern.
        /// </summary>
        private static Task Unhurried(Task task)
        {
            _ = task.ContinueWith(failed => failed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }

        /// <summary>
        /// One of the server's counts, which are below 0 when it doesn't tell.
        /// </summary>
        private static int ReturnCount(LuaFunctionExecutionContext context, long? count)
        {
            return Return(context, count >= 0 ? count : null);
        }

        // ---------------------------------------------------------------- files

        /// <summary>
        /// Where the file is that the script names.
        /// </summary>
        private string FilePath(LuaFunctionExecutionContext context, int index, string function)
        {
            if (files.TryGetPath(Text(context, index, function), out var path))
                return path;

            throw Bad(context, index, function, "a file's name inside the files folder, such as 'notes.txt' or 'lists/mules.txt',");
        }

        private ValueTask<int> FileRead(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(TryReadFile(context, "file.read", out var text, out var problem) ? context.Return(text) : context.Return(LuaValue.Nil, problem));
        }

        private ValueTask<int> FileLines(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryReadFile(context, "file.lines", out var text, out var problem))
                return Done(context.Return(LuaValue.Nil, problem));

            var list = new LuaTable();

            using (var reader = new StringReader(text))
            {
                for (var count = 1; reader.ReadLine() is string line; count++)
                    list[count] = line;
            }

            return Done(context.Return(list));
        }

        private bool TryReadFile(LuaFunctionExecutionContext context, string function, out string text, out string problem)
        {
            var path = FilePath(context, 0, function);
            text = null;
            problem = null;

            try
            {
                text = ScriptFiles.Read(path);
                return true;
            }
            catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException)
            {
                problem = $"there is no file '{Text(context, 0, function)}'";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                problem = e.Message;
            }

            return false;
        }

        private ValueTask<int> FileChange(LuaFunctionExecutionContext context, string function, Action<string, string> change)
        {
            var path = FilePath(context, 0, function);
            var text = Text(context, 1, function);

            try
            {
                change(path, text);
                return Done(context.Return(true));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return Done(context.Return(false, e.Message));
            }
        }

        private ValueTask<int> FileDelete(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var path = FilePath(context, 0, "file.delete");

            try
            {
                return Done(ScriptFiles.Delete(path) ? context.Return(true) : context.Return(false, $"there is no file '{Text(context, 0, "file.delete")}'"));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return Done(context.Return(false, e.Message));
            }
        }

        /// <summary>
        /// file.list(folder) lists the files in a folder, or in the folder of all files, by the names the other functions take.
        /// </summary>
        private ValueTask<int> FileList(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var isInside = OrNil(context, 0).Type != LuaValueType.Nil;
            var path = isInside ? FilePath(context, 0, "file.list") : null;
            var list = new LuaTable();

            foreach (var name in files.List(isInside ? Text(context, 0, "file.list") : null, path))
                list[list.ArrayLength + 1] = name;

            return Done(context.Return(list));
        }

        // ---------------------------------------------------------------- the world

        private ValueTask<int> WorldObjects(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var found = Nearby(context, 0, "world.objects", null);
            return Done(context.Return(ScriptValues.FromObjects(found, entry => ScriptValues.FromObject(entry.Object, entry.Distance))));
        }

        private ValueTask<int> WorldFind(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var found = Nearby(context, 1, "world.find", Text(context, 0, "world.find"));
            return Done(found.Count == 0 ? context.Return(LuaValue.Nil) : context.Return(ScriptValues.FromObject(found[0].Object, found[0].Distance)));
        }

        private ValueTask<int> WorldNearest(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var kind = Kind(context, Text(context, 0, "world.nearest"), 0, "world.nearest");

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
            {
                if (ObjectClasses.Of(entry.Object) == kind)
                    return Done(context.Return(ScriptValues.FromObject(entry.Object, entry.Distance)));
            }

            return Done(context.Return(LuaValue.Nil));
        }

        private ValueTask<int> WorldGet(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!client.Objects.TryGet(ObjectId(context, 0, "world.get"), out var known))
                return Done(context.Return(LuaValue.Nil));

            var hasPlace = known.ContainerId == 0 && known.WielderId == 0 && known.ParentId == 0;
            return Done(context.Return(ScriptValues.FromObject(known, hasPlace ? client.Objects.GetDistance(known) : null)));
        }

        /// <summary>
        /// world.position(object): where something in the world is, or nil for what the client doesn't know or somebody has.
        /// </summary>
        private ValueTask<int> WorldPlace(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var isThere = client.Objects.TryGet(ObjectId(context, 0, "world.position"), out var known) && known.IsInWorld && known.Position.IsInWorld;

            return Done(context.Return(isThere ? ScriptValues.FromPosition(known.Position) : LuaValue.Nil));
        }

        /// <summary>
        /// world.select(object) selects something, as a player does by clicking on it, and world.select(nil) selects nothing.
        /// </summary>
        private async ValueTask<int> WorldSelect(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = OrNil(context, 0).Type == LuaValueType.Nil ? 0 : ObjectId(context, 0, "world.select");

            if (id != 0 && !client.Objects.Contains(id))
                return context.Return(false, NotKnown);

            if (id != client.Combat.SelectedId)
            {
                await script.PaceAsync().ConfigureAwait(false);
                client.Combat.Select(id);
            }

            return context.Return(true);
        }

        /// <summary>
        /// What is around the character that fits the name and the options, nearest first.
        /// With a name, the objects called exactly that come alone.
        /// Those that only have the name in theirs come if there are none of the first and the options allow it.
        /// </summary>
        private List<(KnownObject Object, float? Distance)> Nearby(LuaFunctionExecutionContext context, int optionsIndex, string function, string name)
        {
            var options = Options(context, optionsIndex, function);
            ObjectClass? kind = null;
            double? within = null;
            var partial = false;

            if (options != null)
            {
                partial = options["partial"].ToBoolean();

                if (options["kind"].Type != LuaValueType.Nil)
                {
                    if (!options["kind"].TryRead<string>(out var kindName))
                        throw Bad(context, optionsIndex, function, "kind as a word, such as 'npc'");

                    kind = Kind(context, kindName, optionsIndex, function);
                }

                if (options["within"].Type != LuaValueType.Nil)
                {
                    if (!options["within"].TryRead<double>(out var meters))
                        throw Bad(context, optionsIndex, function, "within as a number of meters");

                    within = meters;
                }
            }

            var fitting = new List<(KnownObject Object, float? Distance)>();

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
            {
                if (kind != null && ObjectClasses.Of(entry.Object) != kind)
                    continue;

                if (within != null && !(entry.Distance <= within))
                    continue;

                fitting.Add(entry);
            }

            if (name == null)
                return fitting;

            var exact = fitting.FindAll(entry => ObjectSearch.IsNamed(entry.Object, name));
            if (exact.Count > 0)
                return exact;

            return fitting.FindAll(entry => ObjectSearch.IsNamedLike(entry.Object, name, partial));
        }

        private async ValueTask<int> Appraise(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return await AskForAppraisalAsync(ObjectId(context, 0, "appraise")).ConfigureAwait(false) is GameEventIdentifyObjectResponse appraisal
                ? context.Return(ScriptValues.FromAppraisal(appraisal))
                : context.Return(LuaValue.Nil, NotAnswered);
        }

        /// <summary>
        /// What the server tells about an object, or null if it doesn't answer.
        /// </summary>
        private async ValueTask<GameEventIdentifyObjectResponse?> AskForAppraisalAsync(uint id)
        {
            await script.PaceAsync().ConfigureAwait(false);

            try
            {
                return await script.WaitOutOfTurnAsync(async token =>
                {
                    // A server may not answer for an object it doesn't know.
                    using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        limit.CancelAfter(appraisalTimeout);
                        return await client.AppraiseAsync(id, limit.Token).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return null;
            }
        }

        /// <summary>
        /// use(object) uses something, as the retail client does when its player double-clicks it, and use(object, target) uses one thing on
        /// another: use(kit, character.id()).
        /// By name, each is the first such thing the character carries, or else the nearest such thing.
        /// It returns whether the server did it, and if not why: the server's error, or what the retail client says when it won't ask.
        /// </summary>
        private async ValueTask<int> Use(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetItem(context, 0, "use", ThingsToUse, "nothing carried or nearby", out var id, out var problem))
                return context.Return(false, problem);

            var hasTarget = context.HasArgument(1) && context.GetArgument(1).Type != LuaValueType.Nil;
            var targetId = 0u;

            if (hasTarget && !TryGetItem(context, 1, "use", ThingsToUse, "nothing carried or nearby", out targetId, out problem))
                return context.Return(false, problem);

            var timeout = Timeout(context, 2, "use", DefaultUseTimeout);

            return await ReturnActionAsync(context, timeout, token => hasTarget ? client.ItemUse.UseAsync(id, targetId, token) : client.ItemUse.UseAsync(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// craft(tool, target, options) uses one thing on another to make or change something, and waits until it is known what came of it.
        /// When the server says that it may fail, it goes on only from the chance the options ask for, in percent: 100 without one.
        /// It returns whether it came off, what the server said of it or why it didn't, and the chance if the server gave one.
        /// </summary>
        private async ValueTask<int> Craft(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var options = Options(context, 2, "craft");
            var timeout = Timeout(context, 2, "craft", DefaultCraftTimeout);
            var chance = (double)DefaultCraftChance;

            if (options != null && options["chance"].Type != LuaValueType.Nil && (!options["chance"].TryRead(out chance) || !(chance >= 0 && chance <= 100)))
                throw Bad(context, 2, "craft", "chance as a number from 0 to 100");

            if (!TryGetItem(context, 0, "craft", ThingsToUse, "nothing carried or nearby", out var toolId, out var problem)
                || !TryGetItem(context, 1, "craft", ThingsToUse, "nothing carried or nearby", out var targetId, out problem))
                return context.Return(false, problem);

            return await DoAsync(context, ActionKind.Use, async () =>
            {
                try
                {
                    var result = await WaitAtMostAsync(timeout, token => client.Crafting.CraftAsync(toolId, targetId, (int)Math.Ceiling(chance), token)).ConfigureAwait(false);
                    var said = result.Succeeded ? result.Text : result.Answer.Message ?? Describe(result.Answer.Error);

                    return result.Chance is int given ? context.Return(result.Succeeded, said, given) : context.Return(result.Succeeded, said);
                }
                catch (OperationCanceledException) when (!script.IsCutShort)
                {
                    return context.Return(false, "timed out");
                }
            }).ConfigureAwait(false);
        }

        /// <summary>
        /// unlock(object, options) unlocks a door or a chest with a key or a lockpick from the packs, and waits until it is unlocked.
        /// By name, it is the nearest such door or chest. One that isn't locked is as good.
        /// </summary>
        private async ValueTask<int> Unlock(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var options = Options(context, 1, "unlock");
            var timeout = Timeout(context, 1, "unlock", DefaultUnlockTimeout);
            var tries = Locks.UsualTries;
            var toolId = 0u;

            if (options != null && options["tries"].Type != LuaValueType.Nil)
                tries = WholeNumber(options["tries"]) ?? throw Bad(context, 1, "unlock", "tries as a whole number from 1");

            if (options != null && options["with"].Type != LuaValueType.Nil)
            {
                if (options["with"].TryRead<string>(out var name))
                {
                    if (ObjectSearch.Find(ObjectSearch.GetPacked(client.Objects), name, partial: false) is not KnownObject tool)
                        return context.Return(false, $"nothing in the pack is called '{name}'");

                    toolId = tool.Id;
                }
                else
                    toolId = ObjectId(options["with"]) ?? throw Bad(context, 1, "unlock", "with as a key or a lockpick, or its name");
            }

            if (!TryGetItem(context, 0, "unlock", NearbyDoorsAndChests, "no door or chest nearby", out var id, out var problem))
                return context.Return(false, problem);

            // It may take many uses, with time for something else between them.
            if (WhyNotNow(ActionKind.Use) is string refusal)
                return await RefuseAsync(context, refusal).ConfigureAwait(false);

            return await ReturnUseAsync(context, timeout, token => client.Locks.UnlockAsync(id, toolId, tries, token)).ConfigureAwait(false);
        }

        private List<KnownObject> NearbyDoorsAndChests()
        {
            var found = new List<KnownObject>();

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
            {
                if (Locks.CanBeLocked(entry.Object))
                    found.Add(entry.Object);
            }

            return found;
        }

        /// <summary>
        /// cast(spell, target, options) casts a spell the character knows, by its name or its number, and waits until the character is done with it.
        /// The target is looked for as use looks for one. A spell that takes no target, or only the caster, is cast whatever is given.
        /// It returns whether the character got the spell off, and if not why. For one that came off it also returns what the server has said it did.
        /// </summary>
        private async ValueTask<int> Cast(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 2, "cast", DefaultCastTimeout);

            if (!TryGetSpell(context, 0, "cast", out var spellId, out var problem))
                return context.Return(false, problem);

            var targetId = 0u;
            if (context.HasArgument(1) && context.GetArgument(1).Type != LuaValueType.Nil
                && !TryGetItem(context, 1, "cast", ThingsToUse, "nothing carried or nearby", out targetId, out problem))
                return context.Return(false, problem);

            if (WhyNotNow(ActionKind.Other) is string busy)
                return await RefuseAsync(context, busy).ConfigureAwait(false);

            if (await TakeUpWeaponAsync().ConfigureAwait(false) is string refusal)
                return context.Return(false, refusal);

            await SelectCreatureAsync(targetId).ConfigureAwait(false);
            return await ReturnCastAsync(context, timeout, token => client.Spellcasting.CastAsync(spellId, targetId, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// cast_wand(target, options) casts the spell that is in the wand, orb or staff the character holds, and waits until it is done with it.
        /// Without a target it is cast on the character itself, if it can be.
        /// It returns what cast does.
        /// </summary>
        private async ValueTask<int> CastWand(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "cast_wand", DefaultCastTimeout);
            var targetId = 0u;

            if (context.HasArgument(0) && context.GetArgument(0).Type != LuaValueType.Nil
                && !TryGetItem(context, 0, "cast_wand", ThingsToUse, "nothing carried or nearby", out targetId, out var problem))
                return context.Return(false, problem);

            if (WhyNotNow(ActionKind.Other) is string busy)
                return await RefuseAsync(context, busy).ConfigureAwait(false);

            if (await TakeUpWeaponAsync().ConfigureAwait(false) is string refusal)
                return context.Return(false, refusal);

            await SelectCreatureAsync(targetId).ConfigureAwait(false);
            return await ReturnCastAsync(context, timeout, token => client.Spellcasting.CastHeldAsync(targetId, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// Selects a creature that is about to be cast on, as a player does: the server then says how its health goes.
        /// </summary>
        private async ValueTask SelectCreatureAsync(uint targetId)
        {
            if (targetId == client.Session.CharacterId || client.Combat.SelectedId == targetId || !client.Objects.TryGet(targetId, out var target)
                || target.Weenie.Type != ItemType.Creature)
                return;

            await script.PaceAsync().ConfigureAwait(false);
            client.Combat.Select(targetId);
        }

        /// <summary>
        /// A spell as a script names it: by the table that a function returned for it, by its number, or by its name, in which a * stands for any run
        /// of characters.
        /// </summary>
        /// <param name="isKind">Whether the name may lack the level, and then stands for all the spells of the kind.</param>
        private bool TryGetSpell(LuaFunctionExecutionContext context, int index, string function, out uint spellId, out string problem, bool isKind = false)
        {
            var value = context.HasArgument(index) ? context.GetArgument(index) : LuaValue.Nil;
            problem = null;

            if (value.TryRead<LuaTable>(out var table))
                value = table["spell"];

            if (value.Type == LuaValueType.Number && value.TryRead<double>(out var number) && number >= 0 && number <= uint.MaxValue)
            {
                spellId = (uint)number;
                return true;
            }

            if (value.Type != LuaValueType.String)
                throw Bad(context, index, function, "a spell's name or number");

            // Without the dat files the client has no names, and casts nothing, whichever spell it is: Spellcasting says so.
            var name = value.Read<string>();
            var spells = client.Spellcasting.Spells;
            var known = client.Character.GetSpells();
            spellId = spells == null ? 0 : isKind ? spells.FindKind(name, known) : spells.Find(name, known);

            if (spellId == 0 && spells != null)
                problem = $"no spell is called '{name}'";

            return problem == null;
        }

        /// <summary>
        /// Why the character can't begin something else just now, or null.
        /// What it does first stands, whichever piece of the script or key of the player's it came from, and nothing is sent for the second.
        /// The retail client itself refuses only item requests, by what this says of them. It sends the rest, and shows the server's "You're too busy!".
        /// But by then the character has stopped, and what it was doing may be over.
        /// retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest, ClientMagicSystem::CastSpell, ClientCombatSystem::ExecuteAttack
        /// </summary>
        private string WhyNotNow(ActionKind kind)
        {
            var isForItem = kind != ActionKind.Other;

            if (isForItem && (itemRequests > 0 || client.Inventory.IsRequestPending))
                return OneItemAtATime;

            if (isForItem && client.Combat.IsAttackCharging)
                return "You cannot move or use an item while attacking";

            return actions > 0 || client.ItemUse.IsBusy || client.Inventory.IsBusy || client.Combat.IsAttackCharging ? TooBusy : null;
        }

        /// <summary>
        /// Refuses a request, at the pace of one that is sent: a script may ask again and again.
        /// </summary>
        private async ValueTask<int> RefuseAsync(LuaFunctionExecutionContext context, string refusal)
        {
            await script.PaceAsync().ConfigureAwait(false);
            return context.Return(false, refusal);
        }

        /// <summary>
        /// Has the character do something in its turn, and returns what comes of it, or false and why the character can't just now.
        /// </summary>
        private async ValueTask<int> DoAsync(LuaFunctionExecutionContext context, ActionKind kind, Func<ValueTask<int>> action)
        {
            await script.PaceAsync().ConfigureAwait(false);

            if (WhyNotNow(kind) is string refusal)
                return context.Return(false, refusal);

            // The script's other pieces only run once this waits, so they find it counted.
            var isItemRequest = kind == ActionKind.ItemRequest;
            actions++;
            itemRequests += isItemRequest ? 1 : 0;

            try
            {
                return await action().ConfigureAwait(false);
            }
            finally
            {
                actions--;
                itemRequests -= isItemRequest ? 1 : 0;
            }
        }

        /// <summary>
        /// Has the character do something that is answered as a use is, unless it is busy, and returns true, or false and why.
        /// </summary>
        private ValueTask<int> ReturnActionAsync(LuaFunctionExecutionContext context, TimeSpan timeout, Func<CancellationToken, Task<UseResult>> request,
            ActionKind kind = ActionKind.Use)
        {
            return DoAsync(context, kind, () => AnswerAsync(context, timeout, request));
        }

        /// <summary>
        /// Sends a request in its turn, waits for the server's answer, and returns true, or false and why.
        /// </summary>
        private async ValueTask<int> ReturnUseAsync(LuaFunctionExecutionContext context, TimeSpan timeout, Func<CancellationToken, Task<UseResult>> request)
        {
            await script.PaceAsync().ConfigureAwait(false);
            return await AnswerAsync(context, timeout, request).ConfigureAwait(false);
        }

        private async ValueTask<int> AnswerAsync(LuaFunctionExecutionContext context, TimeSpan timeout, Func<CancellationToken, Task<UseResult>> request)
        {
            try
            {
                var result = await WaitAtMostAsync(timeout, request).ConfigureAwait(false);

                if (result.Succeeded)
                    return context.Return(true);

                return context.Return(false, result.Message ?? Describe(result.Error));
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(false, "timed out");
            }
        }

        /// <summary>
        /// Casts in its turn, waits for the server's answer, and returns true and what the spell did, if the server has said, or false and why.
        /// </summary>
        private ValueTask<int> ReturnCastAsync(LuaFunctionExecutionContext context, TimeSpan timeout, Func<CancellationToken, Task<CastResult>> request)
        {
            return DoAsync(context, ActionKind.Other, async () =>
            {
                try
                {
                    var result = await WaitAtMostAsync(timeout, request).ConfigureAwait(false);

                    if (!result.Succeeded)
                        return context.Return(false, result.Answer.Message ?? Describe(result.Answer.Error));

                    return result.Outcome == CastOutcome.Unknown ? context.Return(true) : context.Return(true, result.Outcome.ToString().ToLowerInvariant());
                }
                catch (OperationCanceledException) when (!script.IsCutShort)
                {
                    return context.Return(false, "timed out");
                }
            });
        }

        /// <summary>
        /// Waits for the server's answer to a request, but not for ever.
        /// A server may never answer, and a script that waited for it would do nothing more.
        /// </summary>
        /// <exception cref="OperationCanceledException">The time is up, or the script is being stopped.</exception>
        private ValueTask<T> WaitAtMostAsync<T>(TimeSpan timeout, Func<CancellationToken, Task<T>> request)
        {
            return script.WaitOutOfTurnAsync(async token =>
            {
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    limit.CancelAfter(timeout);
                    return await request(limit.Token).ConfigureAwait(false);
                }
            });
        }

        /// <summary>
        /// ACE's name for an error of the server's. Some of the numbers are only named among the errors that come with text.
        /// </summary>
        private static string Describe(WeenieError error)
        {
            if (error == WeenieError.None)
                return "the server refused, and gave no reason";

            return Enum.IsDefined(error) ? error.ToString() : ((WeenieErrorWithString)error).ToString();
        }

        /// <summary>
        /// What a name given to use is looked for among: what the character carries, then what is around it, nearest first.
        /// </summary>
        private List<KnownObject> ThingsToUse()
        {
            var things = ObjectSearch.GetCarried(client.Objects);

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
                things.Add(entry.Object);

            return things;
        }

        // ---------------------------------------------------------------- what the character carries

        private ValueTask<int> InventoryItems(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(ObjectSearch.GetPacked(client.Objects), known => ScriptValues.FromObject(known, null))));
        }

        private ValueTask<int> InventoryEquipped(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(ObjectSearch.GetWielded(client.Objects), known => ScriptValues.FromObject(known, null))));
        }

        private ValueTask<int> InventoryFind(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "inventory.find");
            var options = Options(context, 1, "inventory.find");
            var found = ObjectSearch.Find(ObjectSearch.GetCarried(client.Objects), name, options != null && options["partial"].ToBoolean());

            return Done(found == null ? context.Return(LuaValue.Nil) : context.Return(ScriptValues.FromObject(found, null)));
        }

        private async ValueTask<int> InventoryPickUp(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "inventory.pick_up", DefaultPickUpTimeout);

            // By name, it is the nearest such item lying about.
            if (!TryGetItem(context, 0, "inventory.pick_up", NearbyItems, "nothing nearby", out var id, out var problem))
                return context.Return(false, problem);

            return await ReturnMoveAsync(context, timeout, () => client.Inventory.PickUpAsync(id)).ConfigureAwait(false);
        }

        /// <summary>
        /// inventory.drop(item, options) drops something the character carries, or as many of a stack as the options say.
        /// </summary>
        private async ValueTask<int> InventoryDrop(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "inventory.drop", DefaultPickUpTimeout);
            var amount = Amount(context, 1, "inventory.drop");

            if (!TryGetItem(context, 0, "inventory.drop", () => ObjectSearch.GetCarried(client.Objects), "nothing carried", out var id, out var problem))
                return context.Return(false, problem);

            return await ReturnMoveAsync(context, timeout, () => client.Inventory.DropAsync(id, amount)).ConfigureAwait(false);
        }

        private async ValueTask<int> InventoryMove(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetItem(context, 0, "inventory.move", () => ObjectSearch.GetCarried(client.Objects), "nothing carried", out var id, out var problem) ||
                !TryGetPack(context, 1, "inventory.move", out var pack, out problem))
                return context.Return(false, problem);

            // With no container, the character's main pack.
            var container = pack ?? client.Session.CharacterId;

            return await ReturnMoveAsync(context, TimeSpan.FromSeconds(DefaultPickUpTimeout), () => client.Inventory.MoveAsync(id, container)).ConfigureAwait(false);
        }

        /// <summary>
        /// inventory.split(item, amount, container) takes so many of a stack for a new one, and returns the new one.
        /// With no container the new stack goes where there is room.
        /// </summary>
        private async ValueTask<int> InventorySplit(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!context.HasArgument(1) || WholeNumber(context.GetArgument(1)) is not int amount)
                throw Bad(context, 1, "inventory.split", "how many to take, a whole number from 1");

            if (!TryGetItem(context, 0, "inventory.split", () => ObjectSearch.GetCarried(client.Objects), "nothing carried", out var id, out var problem) ||
                !TryGetPack(context, 2, "inventory.split", out var pack, out problem))
                return context.Return(false, problem);

            var stackId = 0u;
            var count = await ReturnMoveAsync(context, TimeSpan.FromSeconds(DefaultPickUpTimeout), async () =>
            {
                var split = await client.Inventory.SplitAsync(id, amount, pack).ConfigureAwait(false);
                stackId = split.StackId;
                return split.Result;
            }).ConfigureAwait(false);

            return client.Objects.TryGet(stackId, out var stack) ? context.Return(ScriptValues.FromObject(stack, null)) : count;
        }

        /// <summary>
        /// inventory.merge(item, stack, options) puts a stack, or as many of it as the options say, on another of its kind.
        /// By name, the second is the first such stack that isn't the one to be moved.
        /// </summary>
        private async ValueTask<int> InventoryMerge(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 2, "inventory.merge", DefaultPickUpTimeout);
            var amount = Amount(context, 2, "inventory.merge");

            if (!TryGetItem(context, 0, "inventory.merge", () => ObjectSearch.GetCarried(client.Objects), "nothing carried", out var id, out var problem))
                return context.Return(false, problem);

            if (!TryGetItem(context, 1, "inventory.merge", () => ObjectSearch.GetCarried(client.Objects).FindAll(other => other.Id != id), "nothing else carried",
                out var stackId, out problem))
                return context.Return(false, problem);

            return await ReturnMoveAsync(context, timeout, () => client.Inventory.MergeAsync(id, stackId, amount)).ConfigureAwait(false);
        }

        /// <summary>
        /// inventory.salvage(items, options) breaks an item, or each of a list of items, down into salvage, and returns what that made.
        /// </summary>
        private async ValueTask<int> InventorySalvage(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "inventory.salvage", DefaultSalvageTimeout);

            if (!TryGetItems(context, "inventory.salvage", out var ids, out var problem))
                return context.Return(false, problem);

            IReadOnlyList<GameEventSalvageOperationsResult> reports = null;
            var count = await ReturnActionAsync(context, timeout, async token =>
            {
                var outcome = await client.Salvaging.SalvageAsync(ids, token).ConfigureAwait(false);
                if (outcome.Result.Succeeded)
                    reports = outcome.Reports;

                return outcome.Result;
            }).ConfigureAwait(false);

            return reports == null ? count : context.Return(true, ScriptValues.FromSalvage(reports));
        }

        /// <summary>
        /// A pack the character carries, as an argument that can be left out: it is null then.
        /// </summary>
        private bool TryGetPack(LuaFunctionExecutionContext context, int index, string function, out uint? pack, out string problem)
        {
            pack = null;
            problem = null;

            if (!context.HasArgument(index) || context.GetArgument(index).Type == LuaValueType.Nil)
                return true;

            if (!TryGetItem(context, index, function, PacksToFill, "neither a pack nor the open container", out var id, out problem))
                return false;

            pack = id;
            return true;
        }

        /// <summary>
        /// The first argument as things the character carries: one, by name too, or a list of them.
        /// </summary>
        private bool TryGetItems(LuaFunctionExecutionContext context, string function, out List<uint> ids, out string problem)
        {
            ids = new List<uint>();
            problem = null;

            if (context.HasArgument(0) && context.GetArgument(0).TryRead<LuaTable>(out var list) && list["id"].Type == LuaValueType.Nil)
            {
                for (var i = 1; list[i].Type != LuaValueType.Nil; i++)
                    ids.Add(ObjectId(list[i]) ?? throw Bad(context, 0, function, "an item, or a list of items"));

                return true;
            }

            if (!TryGetItem(context, 0, function, () => ObjectSearch.GetCarried(client.Objects), "nothing the character carries", out var id, out problem))
                return false;

            ids.Add(id);
            return true;
        }

        /// <summary>
        /// give(item, target, options) gives something the character carries to a creature or a player.
        /// It gives all of a stack unless the options say how many.
        /// By name, the target is the nearest such creature or player.
        /// </summary>
        private async ValueTask<int> Give(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 2, "give", DefaultGiveTimeout);
            var amount = Amount(context, 2, "give");

            if (!TryGetItem(context, 0, "give", () => ObjectSearch.GetCarried(client.Objects), "nothing carried", out var id, out var problem))
                return context.Return(false, problem);

            if (!TryGetItem(context, 1, "give", NearbyCreatures, "nobody nearby", out var targetId, out problem))
                return context.Return(false, problem);

            return await ReturnMoveAsync(context, timeout, () => client.Inventory.GiveAsync(id, targetId, amount)).ConfigureAwait(false);
        }

        /// <summary>
        /// inventory.equip(item, options): wears or wields something from the pack, as the retail client does when its player uses it.
        /// By name, it is the first such thing in the pack that isn't already on, which is how Mag-Tools' equip picks.
        /// The options may say in which hand to hold a weapon. One that is in the other hand is named by its table or its ID.
        /// </summary>
        private async ValueTask<int> InventoryEquip(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var options = Options(context, 1, "inventory.equip");
            var inLeftHand = options == null ? null : InLeftHand(options["hand"], () => Bad(context, 1, "inventory.equip", "hand as \"left\" or \"right\""));

            if (!TryGetItem(context, 0, "inventory.equip", () => ObjectSearch.GetPacked(client.Objects), "nothing in the pack", out var id, out var problem))
                return context.Return(false, problem);

            return await DoAsync(context, ActionKind.ItemRequest, async () =>
                Return(context, await script.WaitOutOfTurnAsync(token => client.Inventory.EquipAsync(id, inLeftHand).WaitAsync(token)).ConfigureAwait(false))).ConfigureAwait(false);
        }

        /// <summary>
        /// Whether a script asks for the left hand or the right one, or null when it doesn't say.
        /// </summary>
        private static bool? InLeftHand(LuaValue hand, Func<Exception> wrong)
        {
            if (hand.Type == LuaValueType.Nil)
                return null;

            if (hand.TryRead<string>(out var name) && (name == "left" || name == "right"))
                return name == "left";

            throw wrong();
        }

        /// <summary>
        /// inventory.outfit() lists what the character wears and wields, to keep and to give to inventory.wear.
        /// </summary>
        // ---------------------------------------------------------------- books and quests

        private async ValueTask<int> BookRead(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "book.read", DefaultReadTimeout);

            if (!TryGetItem(context, 0, "book.read", ThingsToUse, "nothing carried or nearby", out var id, out var problem))
                return context.Return(LuaValue.Nil, problem);

            await script.PaceAsync().ConfigureAwait(false);

            if (WhyNotNow(ActionKind.Use) is string refusal)
                return context.Return(LuaValue.Nil, refusal);

            try
            {
                var (answer, book) = await WaitAtMostAsync(timeout, token => client.Books.ReadAsync(id, token)).ConfigureAwait(false);

                return book != null ? context.Return(ScriptValues.FromBook(book)) : context.Return(LuaValue.Nil, answer.Message ?? Describe(answer.Error));
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(LuaValue.Nil, "timed out");
            }
        }

        private async ValueTask<int> ContractAbandon(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "contract.abandon", DefaultUseTimeout);
            uint id;

            if (context.HasArgument(0) && context.GetArgument(0).Type == LuaValueType.String)
            {
                // What was done for the wrong one would be lost, so a name has to fit just one.
                var name = context.GetArgument(0).Read<string>();
                var fitting = client.Contracts.GetAll().FindAll(contract => contract.Contract != null && ObjectSearch.FitsPattern(contract.Contract.ContractName, name));

                if (fitting.Count != 1)
                    return context.Return(false, fitting.Count == 0 ? $"no contract is called '{name}'" : $"{fitting.Count} contracts are called '{name}'");

                id = fitting[0].Id;
            }
            else
            {
                id = ObjectId(context, 0, "contract.abandon");
            }

            return await ReturnUseAsync(context, timeout, token => client.Contracts.AbandonAsync(id, token)).ConfigureAwait(false);
        }

        private async ValueTask<int> QuestList(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 0, "quest.list", DefaultUseTimeout);

            await script.PaceAsync().ConfigureAwait(false);

            try
            {
                var (answer, quests) = await WaitAtMostAsync(timeout, token => client.Quests.ListAsync(token)).ConfigureAwait(false);

                return quests != null
                    ? context.Return(ScriptValues.FromObjects(quests, quest => ScriptValues.FromQuest(quest, timeProvider.GetUtcNow())))
                    : context.Return(LuaValue.Nil, answer.Message);
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(LuaValue.Nil, "timed out");
            }
        }

        // ---------------------------------------------------------------- the character's house

        private async ValueTask<int> HouseSign(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "house.sign", DefaultContainerTimeout);

            if (!TryGetSign(context, "house.sign", out var id, out var problem))
                return context.Return(LuaValue.Nil, problem);

            await script.PaceAsync().ConfigureAwait(false);

            if (WhyNotNow(ActionKind.Use) is string refusal)
                return context.Return(LuaValue.Nil, refusal);

            try
            {
                var (answer, profile) = await WaitAtMostAsync(timeout, token => client.Housing.ReadSignAsync(id, token)).ConfigureAwait(false);

                return profile is HouseProfile house ? context.Return(ScriptValues.FromHouseSign(id, house)) : context.Return(LuaValue.Nil, answer.Message ?? Describe(answer.Error));
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(LuaValue.Nil, "timed out");
            }
        }

        private async ValueTask<int> HousePayRent(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "house.pay_rent", DefaultContainerTimeout);
            var forOthers = Options(context, 1, "house.pay_rent")?["others"].ToBoolean() ?? false;

            if (!TryGetSign(context, "house.pay_rent", out var id, out var problem))
                return context.Return(false, problem);

            return await ReturnUseAsync(context, timeout, token => client.Housing.PayRentAsync(id, forOthers, token)).ConfigureAwait(false);
        }

        private async ValueTask<int> HouseGuests(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 0, "house.guests", DefaultUseTimeout);

            await script.PaceAsync().ConfigureAwait(false);

            try
            {
                var (answer, access) = await WaitAtMostAsync(timeout, token => client.Housing.GetAccessAsync(token)).ConfigureAwait(false);

                return access is HouseAccess list ? context.Return(ScriptValues.FromHouseAccess(list)) : context.Return(LuaValue.Nil, answer.Message ?? Describe(answer.Error));
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(LuaValue.Nil, "timed out");
            }
        }

        private async ValueTask<int> HouseGuest(LuaFunctionExecutionContext context, string function, bool isAllowed)
        {
            var name = context.HasArgument(0) && context.GetArgument(0).TryRead<LuaTable>(out var player) ? player["name"].ToString() : Text(context, 0, function);
            var timeout = Timeout(context, 1, function, DefaultUseTimeout);
            var storage = Options(context, 1, function)?["storage"] ?? LuaValue.Nil;

            // To lose the chests alone, a guest is added without them.
            return await ReturnUseAsync(context, timeout, async token =>
            {
                var result = await client.Housing.SetGuestAsync(name, isAllowed, token).ConfigureAwait(false);

                return result.Succeeded && isAllowed && storage.Type != LuaValueType.Nil
                    ? await client.Housing.SetStorageAsync(name, storage.ToBoolean(), token).ConfigureAwait(false)
                    : result;
            }).ConfigureAwait(false);
        }

        private async ValueTask<int> HouseAllegiance(LuaFunctionExecutionContext context, string function, bool isAllowed)
        {
            var timeout = Timeout(context, 0, function, DefaultUseTimeout);
            var storage = Options(context, 0, function)?["storage"] ?? LuaValue.Nil;

            return await ReturnUseAsync(context, timeout, async token =>
            {
                var result = await client.Housing.SetAllegianceAsync(isAllowed, token).ConfigureAwait(false);

                return result.Succeeded && isAllowed && storage.Type != LuaValueType.Nil
                    ? await client.Housing.SetAllegianceStorageAsync(storage.ToBoolean(), token).ConfigureAwait(false)
                    : result;
            }).ConfigureAwait(false);
        }

        private async ValueTask<int> HouseSwitch(LuaFunctionExecutionContext context, string function, Func<bool, CancellationToken, Task<UseResult>> request)
        {
            if (!context.HasArgument(0) || !context.GetArgument(0).TryRead<bool>(out var isOn))
                throw Bad(context, 0, function, "true or false");

            var timeout = Timeout(context, 1, function, DefaultUseTimeout);

            return await ReturnUseAsync(context, timeout, token => request(isOn, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// The sign of a house that a script names, or with none that of the character's own.
        /// </summary>
        private bool TryGetSign(LuaFunctionExecutionContext context, string function, out uint id, out string problem)
        {
            if (context.HasArgument(0) && context.GetArgument(0).Type != LuaValueType.Nil)
                return TryGetItem(context, 0, function, ThingsToUse, "nothing nearby", out id, out problem);

            id = client.Housing.FindOwnSign()?.Id ?? 0;
            problem = id == 0 ? "the sign of the character's own house isn't near" : null;
            return id != 0;
        }

        // ---------------------------------------------------------------- the character's own corpses

        private ValueTask<int> CorpseDeaths(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(client.Corpses.Deaths,
                death => ScriptValues.FromDeath(death, timeProvider.GetElapsedTime(death.Timestamp), client.Objects))));
        }

        private ValueTask<int> CorpseLastOutside(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(client.Corpses.LastOutside is WorldPosition place ? ScriptValues.FromPosition(place) : LuaValue.Nil));
        }

        /// <summary>
        /// corpse.recover(options): goes back to the last corpse, takes everything and puts on again what the character wore.
        /// </summary>
        private async ValueTask<int> CorpseRecover(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var options = Options(context, 0, "corpse.recover");
            var timeout = Timeout(context, 0, "corpse.recover", DefaultRecoverTimeout);
            var finding = Finding(context, options, "corpse.recover", 0);
            var unlocks = false;

            if (options != null && options["unlock"].Type != LuaValueType.Nil && !options["unlock"].TryRead(out unlocks))
                throw Bad(context, 0, "corpse.recover", "unlock as true or false");

            return await ReturnRecoveryAsync(context, timeout, token => client.Corpses.RecoverAsync(timeout, finding, unlocks, token)).ConfigureAwait(false);
        }

        private async ValueTask<int> CorpsePermission(LuaFunctionExecutionContext context, string function, Func<string, CancellationToken, Task<UseResult>> request)
        {
            var name = context.HasArgument(0) && context.GetArgument(0).TryRead<LuaTable>(out var player) ? player["name"].ToString() : Text(context, 0, function);
            var timeout = Timeout(context, 1, function, DefaultPermitTimeout);

            return await ReturnUseAsync(context, timeout, token => request(name, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// Returns true and how many things were taken, or false, why, and how many were.
        /// </summary>
        private async ValueTask<int> ReturnRecoveryAsync(LuaFunctionExecutionContext context, TimeSpan timeout, Func<CancellationToken, Task<RecoveryResult>> request)
        {
            await script.PaceAsync().ConfigureAwait(false);

            try
            {
                var result = await WaitAtMostAsync(timeout, request).ConfigureAwait(false);

                return result.Succeeded ? context.Return(true, result.Taken) : context.Return(false, result.Problem, result.Taken);
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(false, "timed out");
            }
        }

        private ValueTask<int> InventoryOutfit(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(client.Inventory.GetOutfit(), item => ScriptValues.FromOutfitItem(item, client.Objects))));
        }

        /// <summary>
        /// inventory.wear(outfit, options) changes into an outfit: a list as inventory.outfit gives it, or of names, IDs or items.
        /// What isn't in the list comes off. It returns true when all of it is on, and else false and what is wrong with each thing that isn't.
        /// </summary>
        private async ValueTask<int> InventoryWear(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!context.HasArgument(0) || !context.GetArgument(0).TryRead<LuaTable>(out var list) || list["id"].Type != LuaValueType.Nil)
                throw Bad(context, 0, "inventory.wear", "a list of what to wear");

            var timeout = Timeout(context, 1, "inventory.wear", DefaultWearTimeout);
            var outfit = new List<OutfitItem>();
            var problems = new List<string>();
            var names = new Dictionary<uint, string>();

            for (var i = 1; list[i].Type != LuaValueType.Nil; i++)
            {
                var entry = list[i];
                var number = i;
                Exception Wrong() => Bad(context, 0, "inventory.wear", $"a list of items, their names or their IDs, and number {number} isn't one,");

                var inLeftHand = false;
                var name = entry.TryRead<string>(out var text) ? text : null;

                if (entry.TryRead<LuaTable>(out var table))
                {
                    inLeftHand = InLeftHand(table["hand"], Wrong) ?? false;
                    name = table["name"].TryRead<string>(out text) ? text : null;
                }

                var id = ObjectId(entry);

                // What is on already comes first, so that of two things with one name the one in the pack isn't put on in its place.
                // The same thing isn't found twice: a name that is there twice is for two of them.
                if (id == null && name != null)
                {
                    var carried = ObjectSearch.GetWielded(client.Objects);
                    carried.AddRange(ObjectSearch.GetPacked(client.Objects));
                    carried.RemoveAll(item => names.ContainsKey(item.Id));

                    id = ObjectSearch.Find(carried, name, partial: false)?.Id;
                    if (id == null)
                    {
                        problems.Add($"{name}: the character carries nothing of that name");
                        continue;
                    }
                }

                if (id == null)
                    throw Wrong();

                names[id.Value] = client.Objects.TryGet(id.Value, out var known) ? known.Weenie.Name : name ?? $"0x{id.Value:X8}";
                outfit.Add(new OutfitItem(id.Value, inLeftHand));
            }

            await script.PaceAsync().ConfigureAwait(false);

            try
            {
                foreach (var (id, result) in await WaitAtMostAsync(timeout, token => client.Inventory.WearAsync(outfit, token)).ConfigureAwait(false))
                {
                    var name = names.TryGetValue(id, out var given) ? given : client.Objects.TryGet(id, out var known) ? known.Weenie.Name : $"0x{id:X8}";
                    problems.Add($"{name}: {result.Message ?? Describe(result.Error)}");
                }
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                problems.Add("timed out");
            }

            return problems.Count == 0 ? context.Return(true) : context.Return(false, string.Join("; ", problems));
        }

        /// <summary>
        /// inventory.dequip(item): takes off something worn or wielded, into the main pack.
        /// </summary>
        private async ValueTask<int> InventoryDequip(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetItem(context, 0, "inventory.dequip", () => ObjectSearch.GetWielded(client.Objects), "nothing worn", out var id, out var problem))
                return context.Return(false, problem);

            return await DoAsync(context, ActionKind.ItemRequest, async () =>
                Return(context, await script.WaitOutOfTurnAsync(token => client.Inventory.UnequipAsync(id).WaitAsync(token)).ConfigureAwait(false))).ConfigureAwait(false);
        }

        /// <summary>
        /// Asks in its turn for an item to be moved, waits for the server's answer, and returns true, or false and why.
        /// </summary>
        private ValueTask<int> ReturnMoveAsync(LuaFunctionExecutionContext context, TimeSpan timeout, Func<Task<EquipResult>> request)
        {
            return DoAsync(context, ActionKind.ItemRequest, async () =>
            {
                try
                {
                    return Return(context, await WaitAtMostAsync(timeout, token => request().WaitAsync(token)).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (!script.IsCutShort)
                {
                    return context.Return(false, "timed out");
                }
            });
        }

        private static int Return(LuaFunctionExecutionContext context, EquipResult result)
        {
            switch (result.Outcome)
            {
                case InventoryOutcome.Moved:
                    return context.Return(true);

                case InventoryOutcome.Busy:
                    return context.Return(false, OneItemAtATime);

                case InventoryOutcome.Declined:
                    return context.Return(false, result.Message);

                default:
                    return context.Return(false, Describe(result.Error));
            }
        }

        // ---------------------------------------------------------------- a corpse or a chest

        /// <summary>
        /// container.open(object, options) opens a corpse or a chest, and waits until what is in it is known.
        /// By name, it is the nearest such container.
        /// </summary>
        private async ValueTask<int> ContainerOpen(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "container.open", DefaultContainerTimeout);

            if (!TryGetItem(context, 0, "container.open", NearbyContainers, "no container nearby", out var id, out var problem))
                return context.Return(false, problem);

            return await ReturnActionAsync(context, timeout, token => client.Container.OpenAsync(id, token)).ConfigureAwait(false);
        }

        private ValueTask<int> ContainerCurrent(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!client.Objects.TryGet(client.Container.OpenId, out var open))
                return Done(context.Return(LuaValue.Nil));

            return Done(context.Return(ScriptValues.FromObject(open, client.Objects.GetDistance(open))));
        }

        private ValueTask<int> ContainerItems(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(client.Container.GetItems(), known => ScriptValues.FromObject(known, null))));
        }

        /// <summary>
        /// container.take(item, options) takes something out of the container that is open, into the character's packs.
        /// </summary>
        private async ValueTask<int> ContainerTake(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "container.take", DefaultPickUpTimeout);

            if (!TryGetItem(context, 0, "container.take", client.Container.GetItems, "nothing in the open container", out var id, out var problem))
                return context.Return(false, client.Container.OpenId == 0 ? "no container is open" : problem);

            if (!client.Container.GetItems().Exists(item => item.Id == id))
                return context.Return(false, client.Container.OpenId == 0 ? "no container is open" : "that isn't in the open container");

            return await ReturnMoveAsync(context, timeout, () => client.Inventory.PickUpAsync(id)).ConfigureAwait(false);
        }

        /// <summary>
        /// container.close(options) closes the container that is open. With none open there is nothing to do, and that is as good.
        /// </summary>
        /// <summary>
        /// container.take_all(options): takes everything out of the open container, and returns how many things it took after whether it was all.
        /// </summary>
        private async ValueTask<int> ContainerTakeAll(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 0, "container.take_all", DefaultTakeAllTimeout);

            return await ReturnRecoveryAsync(context, timeout, token => client.Container.TakeAllAsync(token)).ConfigureAwait(false);
        }

        private async ValueTask<int> ContainerClose(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 0, "container.close", DefaultContainerTimeout);

            if (client.Container.OpenId == 0)
                return context.Return(true);

            return await ReturnActionAsync(context, timeout, token => client.Container.CloseAsync(token)).ConfigureAwait(false);
        }

        /// <summary>
        /// The containers around the character, nearest first.
        /// </summary>
        private List<KnownObject> PacksToFill()
        {
            var packs = ObjectSearch.GetCarried(client.Objects);

            if (client.Objects.TryGet(client.Container.OpenId, out var open))
                packs.Add(open);

            return packs;
        }

        private List<KnownObject> NearbyContainers()
        {
            var containers = new List<KnownObject>();

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
            {
                if (entry.Object.IsContainer && entry.Object.Weenie.Type != ItemType.Creature)
                    containers.Add(entry.Object);
            }

            return containers;
        }

        // ---------------------------------------------------------------- loot

        /// <summary>
        /// loot.rules(list) sets the rules that loot.check goes by. The first one that an item fits decides.
        /// </summary>
        private ValueTask<int> LootRules(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!context.HasArgument(0) || !context.GetArgument(0).TryRead<LuaTable>(out var list))
                throw Bad(context, 0, "loot.rules", "a list of rules");

            var rules = new List<LootRule>();

            foreach (var (key, _) in list)
            {
                if (key.Type != LuaValueType.Number)
                    throw Bad(context, 0, "loot.rules", "a list of rules, each in { } of its own,");
            }

            for (var i = 1; list[i].Type != LuaValueType.Nil; i++)
            {
                if (!list[i].TryRead<LuaTable>(out var rule))
                    throw Bad(context, 0, "loot.rules", "a list of rules, each in { } of its own,");

                try
                {
                    rules.Add(LootRule.Read(rule, client.Spellcasting.Spells));
                }
                catch (FormatException ex)
                {
                    throw new LuaRuntimeException(context.State, $"rule {i} of 'loot.rules': {ex.Message}", 1);
                }
            }

            lootRules = rules;
            lootProfile = null;
            return Done(context.Return());
        }

        /// <summary>
        /// loot.load(file) has loot.check go by a loot profile of Virindi Tank's, a .utl file in the files folder.
        /// What in it does nothing in this client is told in the log.
        /// </summary>
        private ValueTask<int> LootLoad(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var path = FilePath(context, 0, "loot.load");
            var name = Text(context, 0, "loot.load");

            try
            {
                var profile = LootProfileCache.Load(path);

                foreach (var problem in profile.Problems)
                    logger.LogWarning("{File}: {Problem}", name, problem);

                if (client.Spellcasting.Spells == null && profile.CountRulesForDats() is > 0 and var count)
                    logger.LogWarning("{File}: {Count} of its rules ask for a spell's name, a skill or a color. That takes the dat files, so nothing fits them.", name, count);

                lootProfile = profile;
                lootRules = null;
                return Done(context.Return(true));
            }
            catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException)
            {
                return Done(context.Return(false, $"there is no file '{name}'"));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException)
            {
                return Done(context.Return(false, e.Message));
            }
        }

        /// <summary>
        /// loot.check(item) returns what the rules say to do with an item and the number of the rule, or "leave" when none fits.
        /// A loot profile's rules have names, and the rule's is the third value.
        /// It has the item examined only when a rule can't be decided without.
        /// </summary>
        private async ValueTask<int> LootCheck(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "loot.check");

            if (lootRules == null && lootProfile == null)
                throw new LuaRuntimeException(context.State, "loot.check needs rules: set them with loot.rules or loot.load first", 1);

            if (!client.Objects.TryGet(id, out var item))
                return context.Return(LuaValue.Nil, NotKnown);

            if (lootProfile != null)
                return await CheckByProfileAsync(context, item).ConfigureAwait(false);

            var rules = lootRules;

            AppraisedItem appraisal = null;

            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];

                if (!rule.FitsUnexamined(item) || rule.UpTo is int most && CountCarried(item) >= most)
                    continue;

                if (rule.NeedsAppraisal)
                {
                    if (appraisal == null)
                    {
                        if (await AskForAppraisalAsync(id).ConfigureAwait(false) is not GameEventIdentifyObjectResponse answer)
                            return context.Return(LuaValue.Nil, NotAnswered);

                        appraisal = new AppraisedItem(answer);
                    }

                    if (!rule.FitsExamined(item, appraisal))
                        continue;
                }

                return context.Return(rule.Action, i + 1);
            }

            return context.Return(LootRule.Leave);
        }

        private async ValueTask<int> CheckByProfileAsync(LuaFunctionExecutionContext context, KnownObject item)
        {
            var profile = lootProfile;
            var found = profile.Find(new ProfiledItem(item, null, client));

            if (found == null)
            {
                if (await AskForAppraisalAsync(item.Id).ConfigureAwait(false) is not GameEventIdentifyObjectResponse answer)
                    return context.Return(LuaValue.Nil, NotAnswered);

                found = profile.Find(new ProfiledItem(item, new AppraisedItem(answer), client));
            }

            if (found is not >= 0)
                return context.Return(LootRule.Leave);

            var rule = profile.Rules[found.Value];
            string action;

            switch (rule.Action)
            {
                case LootProfileAction.NoLoot:
                    action = LootRule.Leave;
                    break;

                // Virindi Tank leaves the thing when there are enough, and tries no further rule.
                case LootProfileAction.KeepUpTo:
                    action = CountCarried(item) < rule.UpTo ? "keep" : LootRule.Leave;
                    break;

                default:
                    action = Enum.IsDefined(rule.Action) ? rule.Action.ToString().ToLowerInvariant() : LootRule.Leave;
                    break;
            }

            return context.Return(action, found.Value + 1, rule.Name);
        }

        /// <summary>
        /// How many of a thing the character has besides that one, by its name. One that doesn't stack counts as one.
        /// </summary>
        private long CountCarried(KnownObject item)
        {
            var count = 0L;

            foreach (var carried in ObjectSearch.GetCarried(client.Objects))
            {
                if (carried.Id != item.Id && ObjectSearch.IsNamed(carried, item.Weenie.Name))
                    count += Math.Max(1, carried.StackSize);
            }

            return count;
        }

        // ---------------------------------------------------------------- a vendor's shop

        /// <summary>
        /// vendor.open(object, options) opens a vendor's shop, and waits until what it sells is known.
        /// By name, it is the nearest such vendor.
        /// </summary>
        private async ValueTask<int> VendorOpen(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "vendor.open", DefaultShopTimeout);

            if (!TryGetItem(context, 0, "vendor.open", () => NearbyOf(ObjectClass.Vendor), "no vendor nearby", out var id, out var problem))
                return context.Return(false, problem);

            return await ReturnActionAsync(context, timeout, token => client.Shop.OpenAsync(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// vendor.current() is the vendor whose shop is open, with what the character can spend there, or nil.
        /// </summary>
        private ValueTask<int> VendorCurrent(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (client.Shop.Profile is not VendorProfile profile || !client.Objects.TryGet(client.Shop.VendorId, out var open))
                return Done(context.Return(LuaValue.Nil));

            var table = ScriptValues.FromObject(open, client.Objects.GetDistance(open));
            table["money"] = client.Shop.Money;

            if (profile.CurrencyClassId != 0)
            {
                table["currency"] = profile.CurrencyName ?? string.Empty;
                table["currency_wcid"] = profile.CurrencyClassId;
            }

            return Done(context.Return(table));
        }

        private ValueTask<int> VendorItems(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(client.Shop.Items, ScriptValues.FromShopItem)));
        }

        /// <summary>
        /// vendor.price(item) is what the vendor would pay for something the character carries, or nil and why it wouldn't buy it.
        /// </summary>
        private ValueTask<int> VendorPrice(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!TryGetItem(context, 0, "vendor.price", () => ObjectSearch.GetCarried(client.Objects), "nothing the character carries", out var id, out var problem))
                return Done(context.Return(LuaValue.Nil, problem));

            if (!client.Objects.TryGet(id, out var item))
                return Done(context.Return(LuaValue.Nil, "The client doesn't know of that object."));

            var payment = client.Shop.GetPayment(item, out problem);
            return Done(problem == null ? context.Return(payment) : context.Return(LuaValue.Nil, problem));
        }

        /// <summary>
        /// vendor.buy(item, options) buys something from the vendor whose shop is open: one of it, or the options' amount.
        /// </summary>
        private async ValueTask<int> VendorBuy(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "vendor.buy", DefaultShopTimeout);
            var amount = Amount(context, 1, "vendor.buy") ?? 1;

            if (!TryGetItem(context, 0, "vendor.buy", ShopObjects, "nothing in the shop", out var id, out var problem))
                return context.Return(false, client.Shop.VendorId == 0 ? "No shop is open" : problem);

            return await ReturnActionAsync(context, timeout, token => client.Shop.BuyAsync(new[] { new ItemProfile(amount, id) }, token), ActionKind.ItemRequest).ConfigureAwait(false);
        }

        /// <summary>
        /// vendor.sell(item, options) sells something the character carries to the vendor whose shop is open, or each thing in a list in one sale.
        /// </summary>
        private async ValueTask<int> VendorSell(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "vendor.sell", DefaultShopTimeout);
            var amount = Amount(context, 1, "vendor.sell");

            if (!TryGetItems(context, "vendor.sell", out var ids, out var problem))
                return context.Return(false, problem);

            if (amount is int part)
            {
                if (ids.Count != 1)
                    throw Bad(context, 0, "vendor.sell", "one item, for an amount of it");

                return await ReturnActionAsync(context, timeout, token => client.Shop.SellPartAsync(ids[0], part, token), ActionKind.ItemRequest).ConfigureAwait(false);
            }

            return await ReturnActionAsync(context, timeout, token => client.Shop.SellAsync(ids, token), ActionKind.ItemRequest).ConfigureAwait(false);
        }

        private ValueTask<int> VendorClose(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            client.Shop.Close();
            return Done(context.Return(true));
        }

        private List<KnownObject> ShopObjects()
        {
            var things = new List<KnownObject>();

            foreach (var item in client.Shop.Items)
                things.Add(item.Object);

            return things;
        }

        /// <summary>
        /// The things of a kind around the character, nearest first.
        /// </summary>
        private List<KnownObject> NearbyOf(ObjectClass kind)
        {
            var things = new List<KnownObject>();

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
            {
                if (ObjectClasses.Of(entry.Object) == kind)
                    things.Add(entry.Object);
            }

            return things;
        }

        // ---------------------------------------------------------------- moving about

        /// <summary>
        /// movement.start(direction) sets the character off, and it goes on until movement.stop.
        /// </summary>
        private async ValueTask<int> MovementStart(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var command = Direction(context, "movement.start");

            await script.PaceAsync().ConfigureAwait(false);
            return ReturnMoved(context, client.Motion.Start(command));
        }

        /// <summary>
        /// movement.stop(direction) ends one movement, and movement.stop() all of them.
        /// </summary>
        private async ValueTask<int> MovementStop(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var isOne = context.HasArgument(0) && context.GetArgument(0).Type != LuaValueType.Nil;
            var command = isOne ? Direction(context, "movement.stop") : default;

            await script.PaceAsync().ConfigureAwait(false);
            return ReturnMoved(context, isOne ? client.Motion.Stop(command) : client.Motion.StopAll());
        }

        /// <summary>
        /// movement.run(true) has the character run where it would walk, and movement.run(false) the other way about.
        /// </summary>
        private async ValueTask<int> MovementRun(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!context.HasArgument(0) || !context.GetArgument(0).TryRead<bool>(out var runs))
                throw Bad(context, 0, "movement.run", "true or false");

            await script.PaceAsync().ConfigureAwait(false);
            return ReturnMoved(context, client.Motion.Run(runs));
        }

        private async ValueTask<int> MovementTurnTo(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var heading = Number(context, 0, "movement.turn_to");
            if (!double.IsFinite(heading))
                throw Bad(context, 0, "movement.turn_to", "degrees from north");

            await script.PaceAsync().ConfigureAwait(false);
            return ReturnMoved(context, client.Motion.TurnTo((float)heading));
        }

        private async ValueTask<int> MovementJump(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var power = context.HasArgument(0) && context.GetArgument(0).Type != LuaValueType.Nil ? Number(context, 0, "movement.jump") : 1;
            if (!(power >= 0 && power <= 1))
                throw Bad(context, 0, "movement.jump", "a power from 0 to 1");

            await script.PaceAsync().ConfigureAwait(false);

            if (!client.Motion.IsAvailable)
                return ReturnMoved(context, false);

            return client.Motion.Jump((float)power) ? context.Return(true) : context.Return(false, "the character can't jump now");
        }

        /// <summary>
        /// rest(posture) has the character sit down, crouch, lie down or stand up.
        /// rest(options) has it lie down until it has recovered, and get up then, or when it is attacked.
        /// </summary>
        private async ValueTask<int> Rest(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (context.HasArgument(0) && context.GetArgument(0).Type == LuaValueType.String)
            {
                if (!TryGetPosture(context.GetArgument(0), out var wanted))
                    throw Bad(context, 0, "rest", "'sit', 'crouch', 'lie' or 'stand'");

                await script.PaceAsync().ConfigureAwait(false);

                if (client.Motion.Posture == null)
                    return ReturnMoved(context, false);

                return ReturnUnless(context, await script.WaitOutOfTurnAsync(token => client.Resting.TakePostureAsync(wanted, token)).ConfigureAwait(false));
            }

            var options = Options(context, 0, "rest");
            var timeout = Timeout(context, 0, "rest", DefaultRestTimeout);
            var health = PartOf(context, options, "health");
            var stamina = PartOf(context, options, "stamina");
            var mana = PartOf(context, options, "mana");
            var posture = MotionCommand.Sleeping;

            if (options != null && options["posture"].Type != LuaValueType.Nil && (!TryGetPosture(options["posture"], out posture) || posture == MotionCommand.Ready))
                throw Bad(context, 0, "rest", "posture as 'sit', 'crouch' or 'lie'");

            // These are what resting is for.
            if (health == null && stamina == null && mana == null)
                health = stamina = 1;

            await script.PaceAsync().ConfigureAwait(false);

            if (client.Motion.Posture == null)
                return ReturnMoved(context, false);

            return ReturnUnless(context, await script.WaitOutOfTurnAsync(token =>
                client.Resting.RestAsync(health ?? 0, stamina ?? 0, mana ?? 0, posture, timeout, token)).ConfigureAwait(false));
        }

        private static double? PartOf(LuaFunctionExecutionContext context, LuaTable options, string vital)
        {
            if (options == null || options[vital].Type == LuaValueType.Nil)
                return null;

            if (options[vital].TryRead<double>(out var part) && part > 0 && part <= 1)
                return part;

            throw Bad(context, 0, "rest", vital + " as a number from 0 to 1");
        }

        private static bool TryGetPosture(LuaValue value, out MotionCommand posture)
        {
            posture = MotionCommand.Ready;

            if (!value.TryRead<string>(out var name))
                return false;

            switch (name.ToLowerInvariant())
            {
                case "stand":
                    return true;

                case "crouch":
                    posture = MotionCommand.Crouch;
                    return true;

                case "sit":
                    posture = MotionCommand.Sitting;
                    return true;

                case "lie":
                    posture = MotionCommand.Sleeping;
                    return true;

                default:
                    return false;
            }
        }

        private static string Describe(MotionCommand posture)
        {
            switch (posture)
            {
                case MotionCommand.Crouch:
                    return "crouch";

                case MotionCommand.Sitting:
                    return "sit";

                case MotionCommand.Sleeping:
                    return "lie";

                default:
                    return "stand";
            }
        }

        /// <summary>
        /// Returns true, or false and why not.
        /// </summary>
        private static int ReturnUnless(LuaFunctionExecutionContext context, string refusal)
        {
            return refusal == null ? context.Return(true) : context.Return(false, refusal);
        }

        /// <summary>
        /// movement.face(object) turns the character to an object, and returns at once.
        /// </summary>
        private async ValueTask<int> MovementFace(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "movement.face");

            await script.PaceAsync().ConfigureAwait(false);
            return Return(context, client.Motion.Face(id));
        }

        /// <summary>
        /// movement.go_to(object, options) takes the character to an object or a place, and waits until it is there or can't get there.
        /// A place is a position as character.position() gives it, or the map's coordinates: a table with north and east, or "42.1N, 33.5E".
        /// </summary>
        private async ValueTask<int> MovementGoTo(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var isPlace = TryGetPlace(context, 0, "movement.go_to", out var place, out var isHeightKnown);
            var id = isPlace ? 0 : ObjectId(context, 0, "movement.go_to");
            var options = Options(context, 1, "movement.go_to");
            var within = Within(context, options, "movement.go_to", DefaultGoToDistance);
            var finding = Finding(context, options, "movement.go_to");
            var timeout = isPlace ? DefaultGoToPlaceTimeout : DefaultGoToTimeout;

            if (options != null && options["timeout"].Type != LuaValueType.Nil && (!options["timeout"].TryRead(out timeout) || !(timeout > 0 && timeout <= 86400)))
                throw Bad(context, 1, "movement.go_to", "timeout as a number of seconds");

            var unlocks = false;
            if (options != null && options["unlock"].Type != LuaValueType.Nil && !options["unlock"].TryRead(out unlocks))
                throw Bad(context, 1, "movement.go_to", "unlock as true or false");

            await script.PaceAsync().ConfigureAwait(false);

            return Return(context, await script.WaitOutOfTurnAsync(token => isPlace
                ? client.Motion.GoToPlaceAsync(place, isHeightKnown, within, TimeSpan.FromSeconds(timeout), finding, token, unlocks)
                : client.Motion.GoToAsync(id, within, TimeSpan.FromSeconds(timeout), finding, token, unlocks)).ConfigureAwait(false));
        }

        /// <summary>
        /// Reads a place, or returns false for what may be an object.
        /// </summary>
        /// <param name="isHeightKnown">Whether it says how high it is. The map's coordinates don't.</param>
        private static bool TryGetPlace(LuaFunctionExecutionContext context, int index, string function, out WorldPosition place, out bool isHeightKnown)
        {
            place = default;
            isHeightKnown = false;

            var value = context.HasArgument(index) ? context.GetArgument(index) : LuaValue.Nil;
            double north;
            double east;

            if (value.TryRead<LuaTable>(out var table))
            {
                if (table["cell"].TryRead<double>(out var cell) && table["x"].TryRead<double>(out var x) && table["y"].TryRead<double>(out var y)
                    && table["z"].TryRead<double>(out var z) && cell >= 1 && cell <= uint.MaxValue && double.IsFinite(x + y + z))
                {
                    place = new WorldPosition((uint)cell, new Vector3((float)x, (float)y, (float)z), Quaternion.Identity);
                    isHeightKnown = true;
                    return true;
                }

                if (!table["north"].TryRead(out north) || !table["east"].TryRead(out east))
                    return false;
            }
            else if (value.Type != LuaValueType.String)
                return false;
            else if (!WorldGeometry.TryParseMapCoordinates(value.Read<string>(), out north, out east))
                throw Bad(context, index, function, "an object, a position, or coordinates such as '42.1N, 33.5E'");

            // Off the map it stays a place in no landblock, which can't be walked to.
            WorldGeometry.TryGetPlace(north, east, out place);
            return true;
        }

        /// <summary>
        /// movement.follow(object, options) has the character follow an object from now on, and returns at once.
        /// </summary>
        private async ValueTask<int> MovementFollow(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "movement.follow");
            var options = Options(context, 1, "movement.follow");
            var within = Within(context, options, "movement.follow", DefaultFollowDistance);
            var finding = Finding(context, options, "movement.follow");

            await script.PaceAsync().ConfigureAwait(false);
            return Return(context, client.Motion.Follow(id, within, finding));
        }

        /// <summary>
        /// The "within" of a table of options: how near an object the character is to come, in meters.
        /// </summary>
        private static float Within(LuaFunctionExecutionContext context, LuaTable options, string function, double otherwise)
        {
            var within = otherwise;

            if (options != null && options["within"].Type != LuaValueType.Nil && (!options["within"].TryRead(out within) || !(within >= 0 && within <= 1000)))
                throw Bad(context, 1, function, "within as a number of meters");

            return (float)within;
        }

        /// <summary>
        /// The "path" of a table of options: how a way around what is in between is looked for.
        /// </summary>
        /// <param name="index">Which of the function's arguments the options are.</param>
        private static PathFinding Finding(LuaFunctionExecutionContext context, LuaTable options, string function, int index = 1)
        {
            if (options == null || options["path"].Type == LuaValueType.Nil)
                return PathFinding.Walk;

            if (options["path"].TryRead<string>(out var name))
            {
                switch (name)
                {
                    case "walk":
                        return PathFinding.Walk;

                    case "sweep":
                        return PathFinding.Sweep;

                    case "straight":
                        return PathFinding.Straight;
                }
            }

            throw Bad(context, index, function, "path as \"walk\", \"sweep\" or \"straight\"");
        }

        private int Return(LuaFunctionExecutionContext context, PursuitOutcome outcome)
        {
            switch (outcome)
            {
                case PursuitOutcome.Done:
                    return context.Return(true);

                case PursuitOutcome.NoCharacter:
                    return ReturnMoved(context, false);

                default:
                    return context.Return(false, PursuitWording.Describe(outcome));
            }
        }

        private int ReturnMoved(LuaFunctionExecutionContext context, bool moved)
        {
            if (moved)
                return context.Return(true);

            return context.Return(false, client.Motion.IsAvailable ? "the character isn't in the world" : "the client has no dat files, so the character can't move");
        }

        private static MotionCommand Direction(LuaFunctionExecutionContext context, string function)
        {
            switch (Text(context, 0, function).ToLowerInvariant())
            {
                case "forward":
                    return MotionCommand.WalkForward;

                case "backward":
                    return MotionCommand.WalkBackwards;

                case "turn_left":
                    return MotionCommand.TurnLeft;

                case "turn_right":
                    return MotionCommand.TurnRight;

                case "step_left":
                    return MotionCommand.SideStepLeft;

                case "step_right":
                    return MotionCommand.SideStepRight;

                default:
                    throw Bad(context, 0, function, "'forward', 'backward', 'turn_left', 'turn_right', 'step_left' or 'step_right'");
            }
        }

        // ---------------------------------------------------------------- fighting

        /// <summary>
        /// combat.mode() returns the character's combat mode, and combat.mode(name) changes it: "peace", "melee", "missile" or "magic".
        /// </summary>
        private async ValueTask<int> CombatModeFunction(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (!context.HasArgument(0) || context.GetArgument(0).Type == LuaValueType.Nil)
                return context.Return(Describe(client.Combat.Mode));

            CombatMode wanted;
            switch (Text(context, 0, "combat.mode").ToLowerInvariant())
            {
                case "peace":
                    wanted = CombatMode.NonCombat;
                    break;

                case "melee":
                    wanted = CombatMode.Melee;
                    break;

                case "missile":
                    wanted = CombatMode.Missile;
                    break;

                case "magic":
                    wanted = CombatMode.Magic;
                    break;

                default:
                    throw Bad(context, 0, "combat.mode", "'peace', 'melee', 'missile' or 'magic'");
            }

            client.IdlePeace.Forget();

            if (client.Combat.Mode == wanted)
                return context.Return(true);

            await script.PaceAsync().ConfigureAwait(false);

            var refusal = await script.WaitOutOfTurnAsync(token => client.Combat.SetModeAsync(wanted, token)).ConfigureAwait(false);
            return ReturnUnless(context, refusal);
        }

        /// <summary>
        /// combat.peace_when_idle(seconds) has the character go into peace mode when it hasn't fought for that long, and
        /// combat.peace_when_idle(false) ends that. The next attack or spell takes the weapon up again.
        /// </summary>
        private ValueTask<int> CombatPeaceWhenIdle(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            if (context.HasArgument(0) && context.GetArgument(0).TryRead<bool>(out var isOn) && !isOn)
            {
                client.IdlePeace.After = null;
                return Done(context.Return(true));
            }

            if (!context.HasArgument(0) || !context.GetArgument(0).TryRead<double>(out var seconds) || !(seconds >= 1 && seconds <= 86400))
                throw Bad(context, 0, "combat.peace_when_idle", "a number of seconds, 1 or more, or false");

            client.IdlePeace.After = TimeSpan.FromSeconds(seconds);
            return Done(context.Return(true));
        }

        /// <summary>
        /// Draws the weapon again that was put away because nothing went on. Returns null, or why that can't be.
        /// </summary>
        private async ValueTask<string> TakeUpWeaponAsync()
        {
            return await script.WaitOutOfTurnAsync(client.IdlePeace.TakeUpAsync).ConfigureAwait(false);
        }

        /// <summary>
        /// combat.attack(target, options) attacks a creature, in melee or missile mode, and waits until the attack is over.
        /// It returns whether a blow was struck, the server's last word, how many blows the server reported on, landed or evaded, and how many
        /// missiles hit something else.
        /// In melee the character stays where it is, unless the options have it chase: then it goes to the creature first, and again when that moves
        /// off, until one of the two is dead.
        /// The timeout is how long the attack may go on with no blow reported: a fight that is going on is left to go on.
        /// </summary>
        private async ValueTask<int> CombatAttack(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "combat.attack");
            var options = Options(context, 1, "combat.attack");
            var height = AttackHeight.Medium;
            var power = 0.5;
            var timeout = DefaultAttackTimeout;
            var chases = false;

            if (options != null)
            {
                if (options["height"].Type != LuaValueType.Nil)
                {
                    if (!options["height"].TryRead<string>(out var name) || !Enum.TryParse(name, true, out height) || !Enum.IsDefined(height))
                        throw Bad(context, 1, "combat.attack", "height as 'high', 'medium' or 'low'");
                }

                // The same bar has either name, by the mode the character is in.
                foreach (var bar in new[] { "power", "accuracy" })
                {
                    if (options[bar].Type != LuaValueType.Nil && (!options[bar].TryRead(out power) || !(power >= 0 && power <= 1)))
                        throw Bad(context, 1, "combat.attack", bar + " as a number from 0 to 1");
                }

                if (options["timeout"].Type != LuaValueType.Nil && (!options["timeout"].TryRead(out timeout) || !(timeout > 0 && timeout <= 86400)))
                    throw Bad(context, 1, "combat.attack", "timeout as a number of seconds");

                if (options["chase"].Type != LuaValueType.Nil && !options["chase"].TryRead(out chases))
                    throw Bad(context, 1, "combat.attack", "chase as true or false");
            }

            if (WhyNotNow(ActionKind.Other) is string busy)
            {
                await script.PaceAsync().ConfigureAwait(false);
                return context.Return([false, busy, 0, 0]);
            }

            if (await TakeUpWeaponAsync().ConfigureAwait(false) is string refusal)
                return context.Return([false, refusal, 0, 0]);

            // As a player selects a creature before attacking it: the server then says how its health goes.
            if (client.Combat.SelectedId != id)
            {
                await script.PaceAsync().ConfigureAwait(false);
                client.Combat.Select(id);
            }

            var blows = 0;
            var misses = 0;
            var vain = 0;
            var isFirst = true;

            while (true)
            {
                if (chases && client.Combat.Mode == CombatMode.Melee && client.Combat.IsOutOfReach(id))
                {
                    var outcome = await script.WaitOutOfTurnAsync(token =>
                        client.Motion.GoToAsync(id, (float)DefaultGoToDistance, TimeSpan.FromSeconds(timeout), cancellationToken: token)).ConfigureAwait(false);

                    if (outcome != PursuitOutcome.Done)
                        return context.Return([blows > 0, PursuitWording.Describe(outcome), blows, misses]);
                }

                await script.PaceAsync().ConfigureAwait(false);

                // A fight that is going on isn't given up for a stone or a potion that another piece of the script uses between two blows.
                while (!isFirst && WhyNotNow(ActionKind.Other) != null)
                    await script.WaitOutOfTurnAsync(async token =>
                    {
                        await Task.Delay(busyCheck, timeProvider, token).ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);

                if (WhyNotNow(ActionKind.Other) is string busyNow)
                    return context.Return([false, busyNow, 0, 0]);

                isFirst = false;

                var (result, why) = await AttackOnceAsync(id, height, (float)power, chases, timeout).ConfigureAwait(false);
                blows += result.Blows;
                misses += result.Misses;

                vain = result.Blows > 0 ? 0 : vain + 1;

                // ACE ends the attack when the creature is out of reach or behind something at the end of a swing, by its own measure.
                // So whatever the client makes of the distance, the character goes on, unless the attack was called off or nothing comes of it.
                var goesOn = chases && why == null && result.Outcome == AttackOutcome.Done && !result.IsCancelled && vain < MostVainAttacks
                    && client.Combat.Mode == CombatMode.Melee && client.Combat.RepeatsAttacks && client.Combat.SelectedHealth != 0
                    && client.Objects.TryGet(id, out _);

                if (!goesOn)
                    return context.Return([blows > 0, why ?? result.Message ?? result.Error.ToString(), blows, misses]);
            }
        }

        /// <summary>
        /// Attacks, and waits until the attack is over, or has gone on for the timeout with no blow. Returns what came of it, and why it was stopped
        /// if it was.
        /// </summary>
        private async ValueTask<(AttackResult Result, string Why)> AttackOnceAsync(uint id, AttackHeight height, float power, bool chases, double timeout)
        {
            var attack = client.Combat.AttackAsync(id, height, power, chases);
            var blows = 0;

            try
            {
                while (true)
                {
                    try
                    {
                        var result = await script.WaitOutOfTurnAsync(token => attack.WaitAsync(TimeSpan.FromSeconds(timeout), timeProvider, token)).ConfigureAwait(false);

                        return (result, result.Outcome == AttackOutcome.Busy ? TooBusy : null);
                    }
                    catch (TimeoutException)
                    {
                        // Blows since the last look mean the fight is going on. None mean the server isn't going to answer.
                        var soFar = client.Combat.BlowsSoFar;
                        if (soFar > blows)
                        {
                            blows = soFar;
                            continue;
                        }

                        return (await StopAttackAsync(attack).ConfigureAwait(false), "timed out");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The script is being stopped: its attack isn't left going.
                client.Combat.CancelAttack();
                client.Combat.AbandonAttack();
                throw;
            }
        }

        /// <summary>
        /// Tells the server to stop an attack, as a player who has had enough does, and gives it a moment to say that it has.
        /// Its answer would otherwise be taken for the end of the next attack.
        /// </summary>
        private async ValueTask<AttackResult> StopAttackAsync(Task<AttackResult> attack)
        {
            client.Combat.CancelAttack();

            try
            {
                return await script.WaitOutOfTurnAsync(token => attack.WaitAsync(attackEndTimeout, timeProvider, token)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                client.Combat.AbandonAttack();
                return await attack.ConfigureAwait(false);
            }
        }

        /// <summary>
        /// combat.health() returns how much of its health the creature last attacked has left, from 0 to 1, or nil if the server hasn't said.
        /// </summary>
        private ValueTask<int> CombatHealth(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var health = client.Combat.SelectedHealth;
            return Done(health == null ? context.Return(LuaValue.Nil) : context.Return(health.Value));
        }

        private ValueTask<int> CombatCancel(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            client.Combat.CancelAttack();
            return Done(context.Return());
        }

        private static string Describe(CombatMode mode)
        {
            switch (mode)
            {
                case CombatMode.Melee:
                    return "melee";

                case CombatMode.Missile:
                    return "missile";

                case CombatMode.Magic:
                    return "magic";

                default:
                    return "peace";
            }
        }

        private List<KnownObject> NearbyItems()
        {
            var items = new List<KnownObject>();

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
            {
                if (ObjectClasses.IsItem(entry.Object))
                    items.Add(entry.Object);
            }

            return items;
        }

        private List<KnownObject> NearbyCreatures()
        {
            var creatures = new List<KnownObject>();

            foreach (var entry in ObjectSearch.GetNearby(client.Objects))
            {
                if (entry.Object.Weenie.Type == ItemType.Creature)
                    creatures.Add(entry.Object);
            }

            return creatures;
        }

        /// <summary>
        /// An item as a script names it: by the table a function returned for it, by its ID, or by its name among the things it could be.
        /// A name is matched as <see cref="ObjectSearch"/> matches names, and a * in it makes it a pattern.
        /// Returns false, and what to tell the script, when a name fits nothing.
        /// </summary>
        private static bool TryGetItem(LuaFunctionExecutionContext context, int index, string function, Func<List<KnownObject>> among, string noneSuch,
            out uint id, out string problem)
        {
            problem = null;

            if (!context.HasArgument(index) || context.GetArgument(index).Type != LuaValueType.String)
            {
                id = ObjectId(context, index, function);
                return true;
            }

            var name = context.GetArgument(index).Read<string>();
            var found = ObjectSearch.Find(among(), name, partial: false);

            id = found?.Id ?? 0;
            if (found == null)
                problem = $"{noneSuch} is called '{name}'";

            return found != null;
        }

        // ---------------------------------------------------------------- traveling

        /// <summary>
        /// travel.portal(object, options) takes the character to a portal and through it, and waits until it has arrived.
        /// By name, it is the nearest such portal.
        /// </summary>
        private async ValueTask<int> TravelPortal(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "travel.portal", DefaultPortalTimeout);

            if (!TryGetItem(context, 0, "travel.portal", () => NearbyOf(ObjectClass.Portal), "no portal nearby", out var id, out var problem))
                return context.Return(false, problem);

            // It may be a long way to it, with time for something else.
            if (WhyNotNow(ActionKind.Use) is string refusal)
                return await RefuseAsync(context, refusal).ConfigureAwait(false);

            return await ReturnUseAsync(context, timeout, token => client.Travel.GoThroughAsync(id, timeout, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// travel.recall(name, options) recalls the character, and waits until it has arrived. The name is one of the retail client's places, or that of
        /// a spell the character knows or an item it carries.
        /// </summary>
        private async ValueTask<int> TravelRecall(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "travel.recall", DefaultRecallTimeout);

            var name = Text(context, 0, "travel.recall");

            if (recallPlaces.TryGetValue(name, out var place))
                return await ReturnActionAsync(context, timeout, token => client.Travel.RecallAsync(place, token), ActionKind.Other).ConfigureAwait(false);

            var recall = client.Recalls.GetAll().Find(one => one.Place == null && ObjectSearch.FitsPattern(one.Name, name));
            if (recall == null)
                return context.Return(false, $"the character has no recall called '{name}', and it is none of {string.Join(", ", recallPlaces.Keys)}");

            return await ReturnActionAsync(context, timeout, token => client.Recalls.UseAsync(recall, token), ActionKind.Other).ConfigureAwait(false);
        }

        /// <summary>
        /// travel.recalls() lists the ways the character has to recall itself, and where each leads when that is known.
        /// </summary>
        private ValueTask<int> TravelRecalls(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(ScriptValues.FromObjects(client.Recalls.GetAll(), ScriptValues.FromRecall)));
        }

        /// <summary>
        /// travel.to(place, options) takes the character to a place anywhere in the world, through portals and by recalls, and waits until it is
        /// there.
        /// </summary>
        private async ValueTask<int> TravelTo(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "travel.to", DefaultJourneyTimeout);
            var options = GetRouteOptions(context, "travel.to");

            if (!TryGetGoal(context, "travel.to", out var goal, out var problem))
                return context.Return(false, problem);

            return await ReturnUseAsync(context, timeout, token => client.Navigator.GoAsync(goal, options, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// travel.route(place, options) returns the steps of the way that travel.to would take, or nil and why there is none.
        /// </summary>
        private async ValueTask<int> TravelRoute(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "travel.route", DefaultContainerTimeout);
            var options = GetRouteOptions(context, "travel.route");

            if (!TryGetGoal(context, "travel.route", out var goal, out var problem))
                return context.Return(LuaValue.Nil, problem);

            try
            {
                var (answer, route) = await WaitAtMostAsync(timeout, token => client.Navigator.PlanAsync(goal, options, token)).ConfigureAwait(false);

                return route != null ? context.Return(ScriptValues.FromRoute(route)) : context.Return(LuaValue.Nil, answer.Message);
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(LuaValue.Nil, "timed out");
            }
        }

        /// <summary>
        /// travel.places() returns the names of the towns and other places that travel.to knows besides the portals'.
        /// </summary>
        private ValueTask<int> TravelPlaces(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var names = new LuaTable();

            foreach (var name in RouteGoal.PlaceNames)
                names[names.ArrayLength + 1] = name;

            return Done(context.Return(names));
        }

        /// <summary>
        /// Where a journey is to go: a town, what a portal of that name leads to, the map's coordinates or a position.
        /// </summary>
        private static bool TryGetGoal(LuaFunctionExecutionContext context, string function, out RouteGoal goal, out string problem)
        {
            goal = null;
            problem = null;

            var isText = context.HasArgument(0) && context.GetArgument(0).Type == LuaValueType.String;

            if (isText && !WorldGeometry.TryParseMapCoordinates(context.GetArgument(0).Read<string>(), out _, out _))
            {
                var name = context.GetArgument(0).Read<string>();

                if (!RouteGoal.TryFind(name, out goal))
                    problem = $"no place called '{name}'";

                return goal != null;
            }

            if (!TryGetPlace(context, 0, function, out var place, out var isHeightKnown))
                throw Bad(context, 0, function, "the name of a place, coordinates such as '42.1N, 33.5E' or a position");

            if (!place.IsInWorld)
            {
                problem = "that isn't on the map";
                return false;
            }

            goal = RouteGoal.At(place, isHeightKnown);
            return true;
        }

        private static RouteOptions GetRouteOptions(LuaFunctionExecutionContext context, string function)
        {
            var options = Options(context, 1, function);
            var usual = new RouteOptions();
            var usesRecalls = usual.UsesRecalls;
            var usesQuestPortals = usual.UsesQuestPortals;
            var usesItemsUp = usual.UsesItemsUp;

            if (options != null && options["recalls"].Type != LuaValueType.Nil && !options["recalls"].TryRead(out usesRecalls))
                throw Bad(context, 1, function, "recalls as true or false");

            if (options != null && options["quest_portals"].Type != LuaValueType.Nil && !options["quest_portals"].TryRead(out usesQuestPortals))
                throw Bad(context, 1, function, "quest_portals as true or false");

            if (options != null && options["gems"].Type != LuaValueType.Nil && !options["gems"].TryRead(out usesItemsUp))
                throw Bad(context, 1, function, "gems as true or false");

            return new RouteOptions
            {
                Within = Within(context, options, function, usual.Within),
                UsesRecalls = usesRecalls,
                UsesItemsUp = usesItemsUp,
                UsesQuestPortals = usesQuestPortals,
            };
        }

        // ---------------------------------------------------------------- trading

        /// <summary>
        /// trade.open(player, options) opens a trade with another player, and waits until it is open. By name, it is the nearest such player.
        /// </summary>
        private async ValueTask<int> TradeOpen(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "trade.open", DefaultTradeTimeout);

            if (!TryGetItem(context, 0, "trade.open", () => NearbyOf(ObjectClass.Player), "no player nearby", out var id, out var problem))
                return context.Return(false, problem);

            // A script is told at once, with no server round trip.
            return await ReturnActionAsync(context, timeout, token => client.Trade.WhyNotTradedTo(id) is { } refusal
                ? Task.FromResult(UseResult.Declined(refusal))
                : client.ItemUse.OpenTradeAsync(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// trade.current() is the trade that is open: with whom, what each side offers and who has accepted. It is nil when none is.
        /// </summary>
        private ValueTask<int> TradeCurrent(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(client.Trade.IsOpen ? context.Return(ScriptValues.FromTrade(client.Trade, client.Objects)) : context.Return(LuaValue.Nil));
        }

        /// <summary>
        /// trade.add(item, options) offers something the character carries, and waits for the server's answer.
        /// </summary>
        private async ValueTask<int> TradeAdd(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "trade.add", DefaultUseTimeout);

            // What is offered already is passed over, so that a script can offer one thing after another of the same name.
            if (!TryGetItem(context, 0, "trade.add", NotOffered, "nothing the character carries, and doesn't offer yet,", out var id, out var problem))
                return context.Return(false, client.Trade.IsOpen ? problem : "no trade is open");

            return await ReturnUseAsync(context, timeout, token => client.Trade.OfferAsync(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// trade.accept() accepts the trade that is open, as the Accept button of the retail client's trade window does.
        /// </summary>
        private async ValueTask<int> TradeAccept(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            await script.PaceAsync().ConfigureAwait(false);

            var refusal = client.Trade.Accept();
            return ReturnUnless(context, refusal);
        }

        /// <summary>
        /// trade.decline(options), trade.reset(options), trade.close(options).
        /// </summary>
        private ValueTask<int> TradeRequest(LuaFunctionExecutionContext context, string function, Func<CancellationToken, Task<UseResult>> request)
        {
            return ReturnUseAsync(context, Timeout(context, 0, function, DefaultUseTimeout), request);
        }

        private List<KnownObject> NotOffered()
        {
            var offered = client.Trade.GetOwnItems();
            return ObjectSearch.GetCarried(client.Objects).FindAll(item => Array.IndexOf(offered, item.Id) < 0);
        }

        // ---------------------------------------------------------------- the fellowship

        /// <summary>
        /// fellowship.current() is the fellowship the character is in: its name, its leader and whether it is open. It is nil when it is in none.
        /// </summary>
        private ValueTask<int> FellowshipCurrent(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(client.Fellowship.Current is GameEventFellowshipFullUpdate now ? context.Return(ScriptValues.FromFellowship(now)) : context.Return(LuaValue.Nil));
        }

        /// <summary>
        /// fellowship.members() lists the members, the character among them, in order of name. The list is empty when it is in no fellowship.
        /// </summary>
        private ValueTask<int> FellowshipMembers(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var fellows = Fellows(out var leaderId);
            fellows.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            return Done(context.Return(ScriptValues.FromObjects(fellows, fellow =>
                ScriptValues.FromFellow(fellow, leaderId, client.Objects.TryGet(fellow.CharacterId, out var known) ? client.Objects.GetDistance(known) : null))));
        }

        /// <summary>
        /// fellowship.create(name, options) begins a fellowship that the character leads.
        /// </summary>
        private async ValueTask<int> FellowshipCreate(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "fellowship.create");
            var timeout = Timeout(context, 1, "fellowship.create", DefaultUseTimeout);

            return await ReturnUseAsync(context, timeout, token => client.Fellowship.CreateAsync(name, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// fellowship.recruit(player, options) invites a player, and waits until they have joined or said no. By name, it is the nearest such player.
        /// </summary>
        private async ValueTask<int> FellowshipRecruit(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "fellowship.recruit", DefaultRecruitTimeout);

            if (!TryGetItem(context, 0, "fellowship.recruit", () => NearbyOf(ObjectClass.Player), "no player nearby", out var id, out var problem))
                return context.Return(false, problem);

            return await ReturnUseAsync(context, timeout, token => client.Fellowship.RecruitAsync(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// fellowship.dismiss(member, options), fellowship.set_leader(member, options). A member may be anywhere in the world.
        /// </summary>
        private async ValueTask<int> FellowRequest(LuaFunctionExecutionContext context, string function, Func<uint, CancellationToken, Task<UseResult>> request)
        {
            var timeout = Timeout(context, 1, function, DefaultUseTimeout);
            uint id;

            if (context.HasArgument(0) && context.GetArgument(0).Type == LuaValueType.String)
            {
                var name = context.GetArgument(0).Read<string>();
                var fellow = Fellows(out _).Find(one => ObjectSearch.FitsPattern(one.Name, name));

                if (fellow.CharacterId == 0)
                    return context.Return(false, $"nobody in the fellowship is called '{name}'");

                id = fellow.CharacterId;
            }
            else
            {
                id = ObjectId(context, 0, function);
            }

            return await ReturnUseAsync(context, timeout, token => request(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// fellowship.set_open(open, options), fellowship.watch(on, options).
        /// </summary>
        private ValueTask<int> FellowshipSwitch(LuaFunctionExecutionContext context, string function, Func<bool, CancellationToken, Task<UseResult>> request)
        {
            if (!context.HasArgument(0) || !context.GetArgument(0).TryRead<bool>(out var on))
                throw Bad(context, 0, function, "true or false");

            return ReturnUseAsync(context, Timeout(context, 1, function, DefaultUseTimeout), token => request(on, token));
        }

        /// <summary>
        /// fellowship.quit(options), fellowship.disband(options).
        /// </summary>
        private ValueTask<int> FellowshipRequest(LuaFunctionExecutionContext context, string function, Func<CancellationToken, Task<UseResult>> request)
        {
            return ReturnUseAsync(context, Timeout(context, 0, function, DefaultUseTimeout), request);
        }

        private List<Fellow> Fellows(out uint leaderId)
        {
            var now = client.Fellowship.Current;
            leaderId = now?.LeaderId ?? 0;
            return now == null ? new List<Fellow>() : new List<Fellow>(now.Value.Fellows);
        }

        // ---------------------------------------------------------------- the allegiance

        /// <summary>
        /// allegiance.current() is the allegiance the character is in: its name, its size, its monarch, and the character's patron and rank.
        /// It is nil when it is in none.
        /// </summary>
        private ValueTask<int> AllegianceCurrent(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(client.Allegiance.Current is GameEventAllegianceUpdate now
                ? context.Return(ScriptValues.FromAllegiance(now, client.Allegiance.Patron, client.Allegiance.Vassals.Count)) : context.Return(LuaValue.Nil));
        }

        /// <summary>
        /// allegiance.members() lists those the server tells of: the monarch, the patron and the character, and then its vassals in order of name.
        /// The list is empty when it is in no allegiance.
        /// </summary>
        private ValueTask<int> AllegianceMembers(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var monarchId = client.Allegiance.Current?.Profile.Hierarchy.Monarch?.CharacterId;
            var patronId = client.Allegiance.Patron?.CharacterId;
            var vassals = client.Allegiance.Vassals;

            bool IsVassal(AllegianceData member)
            {
                return vassals.Any(vassal => vassal.CharacterId == member.CharacterId);
            }

            var members = client.Allegiance.Members.Where(member => !IsVassal(member)).ToList();
            members.AddRange(vassals.OrderBy(vassal => vassal.Name, StringComparer.OrdinalIgnoreCase));

            return Done(context.Return(ScriptValues.FromObjects(members, member =>
            {
                var table = ScriptValues.FromAllegianceMember(member, client.Objects.TryGet(member.CharacterId, out var known) ? client.Objects.GetDistance(known) : null);
                table["monarch"] = member.CharacterId == monarchId;
                table["patron"] = member.CharacterId == patronId;
                table["vassal"] = IsVassal(member);
                return table;
            })));
        }

        /// <summary>
        /// allegiance.swear(player, options) offers a player the character's allegiance, and waits until they have taken it or said no.
        /// By name, it is the nearest such player.
        /// </summary>
        private async ValueTask<int> AllegianceSwear(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "allegiance.swear", DefaultSwearTimeout);

            if (!TryGetItem(context, 0, "allegiance.swear", () => NearbyOf(ObjectClass.Player), "no player nearby", out var id, out var problem))
                return context.Return(false, problem);

            return await ReturnUseAsync(context, timeout, token => client.Allegiance.SwearAsync(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// allegiance.break_vassal(vassal, options) sends a vassal away, who may be anywhere, in the world or not.
        /// </summary>
        private async ValueTask<int> AllegianceBreakVassal(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "allegiance.break_vassal", DefaultUseTimeout);
            uint id;

            if (context.HasArgument(0) && context.GetArgument(0).Type == LuaValueType.String)
            {
                // Sending the wrong one away can't be undone without them, so a name has to fit just one.
                var name = context.GetArgument(0).Read<string>();
                var fitting = client.Allegiance.Vassals.Where(vassal => ObjectSearch.FitsPattern(vassal.Name, name)).ToList();

                if (fitting.Count != 1)
                    return context.Return(false, fitting.Count == 0 ? $"no vassal is called '{name}'" : $"{fitting.Count} vassals are called '{name}'");

                id = fitting[0].CharacterId;
            }
            else
            {
                id = ObjectId(context, 0, "allegiance.break_vassal");
            }

            return await ReturnUseAsync(context, timeout, token => client.Allegiance.BreakFromVassalAsync(id, token)).ConfigureAwait(false);
        }

        /// <summary>
        /// allegiance.refresh(options), allegiance.break_patron(options).
        /// </summary>
        private ValueTask<int> AllegianceRequest(LuaFunctionExecutionContext context, string function, Func<CancellationToken, Task<UseResult>> request)
        {
            return ReturnUseAsync(context, Timeout(context, 0, function, DefaultUseTimeout), request);
        }

        /// <summary>
        /// allegiance.clear(what, options) takes away the allegiance's name, its message of the day, its officers, their titles or the list of approved
        /// vassals: "name", "motd", "officers", "officer_titles" or "approved".
        /// </summary>
        private ValueTask<int> AllegianceClear(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            Func<CancellationToken, Task<UseResult>> request = Text(context, 0, "allegiance.clear").ToLowerInvariant() switch
            {
                "name" => client.AllegianceCommands.ClearNameAsync,
                "motd" => client.AllegianceCommands.ClearMotdAsync,
                "officers" => client.AllegianceCommands.ClearOfficersAsync,
                "officer_titles" => client.AllegianceCommands.ClearOfficerTitlesAsync,
                "approved" => client.AllegianceCommands.ClearApprovedAsync,
                _ => throw Bad(context, 0, "allegiance.clear", "'name', 'motd', 'officers', 'officer_titles' or 'approved'"),
            };

            return ReturnUseAsync(context, Timeout(context, 1, "allegiance.clear", DefaultUseTimeout), request);
        }

        /// <summary>
        /// allegiance.set_officer(name, level, options) makes a member an officer, of level 1, 2 or 3.
        /// </summary>
        private ValueTask<int> AllegianceSetOfficer(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "allegiance.set_officer");
            var level = OfficerLevel(context, 1, "allegiance.set_officer");

            return ReturnUseAsync(context, Timeout(context, 2, "allegiance.set_officer", DefaultUseTimeout),
                token => client.AllegianceCommands.SetOfficerAsync(name, level, token));
        }

        /// <summary>
        /// allegiance.set_officer_title(level, title, options) names a level of officers.
        /// </summary>
        private ValueTask<int> AllegianceSetOfficerTitle(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var level = OfficerLevel(context, 0, "allegiance.set_officer_title");
            var title = Text(context, 1, "allegiance.set_officer_title");

            return ReturnUseAsync(context, Timeout(context, 2, "allegiance.set_officer_title", DefaultUseTimeout),
                token => client.AllegianceCommands.SetOfficerTitleAsync(level, title, token));
        }

        private static uint OfficerLevel(LuaFunctionExecutionContext context, int index, string function)
        {
            if (context.HasArgument(index) && WholeNumber(context.GetArgument(index)) is int level
                && level >= AllegianceCommands.LowestOfficer && level <= AllegianceCommands.HighestOfficer)
                return (uint)level;

            throw Bad(context, index, function, "an officer's level, 1, 2 or 3");
        }

        /// <summary>
        /// allegiance.boot(name, options) puts a member out of the allegiance, and with account = true all characters of the member's account.
        /// </summary>
        private ValueTask<int> AllegianceBoot(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "allegiance.boot");
            var wholeAccount = Options(context, 1, "allegiance.boot") is LuaTable options && options["account"].ToBoolean();

            return ReturnUseAsync(context, Timeout(context, 1, "allegiance.boot", DefaultUseTimeout),
                token => client.AllegianceCommands.BootAsync(name, wholeAccount, token));
        }

        /// <summary>
        /// allegiance.chat_kick(name, reason, options) puts a member out of the allegiance's chat for a time.
        /// </summary>
        private ValueTask<int> AllegianceChatKick(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "allegiance.chat_kick");
            var reason = context.HasArgument(1) && context.GetArgument(1).Type != LuaValueType.Nil ? Text(context, 1, "allegiance.chat_kick") : null;

            return ReturnUseAsync(context, Timeout(context, 2, "allegiance.chat_kick", DefaultUseTimeout),
                token => client.AllegianceCommands.KickFromChatAsync(name, reason, token));
        }

        /// <summary>
        /// Asks for a list, and returns it, or nil and why the server didn't give it.
        /// </summary>
        private ValueTask<int> AllegianceListed(LuaFunctionExecutionContext context, string function, Func<CancellationToken, Task<AllegianceList>> request,
            Func<string, LuaValue> convert)
        {
            return AllegianceAsked(context, function, request, answer => answer.Result, answer =>
            {
                var table = new LuaTable();

                for (var i = 0; i < answer.Lines.Count; i++)
                    table[i + 1] = convert(answer.Lines[i]);

                return context.Return(table);
            });
        }

        /// <summary>
        /// Asks the server something about the allegiance, and returns the answer, or nil and why there is none.
        /// </summary>
        private async ValueTask<int> AllegianceAsked<T>(LuaFunctionExecutionContext context, string function, Func<CancellationToken, Task<T>> request,
            Func<T, UseResult> getResult, Func<T, int> returnAnswer)
        {
            var timeout = Timeout(context, 0, function, DefaultUseTimeout);
            await script.PaceAsync().ConfigureAwait(false);

            try
            {
                var answer = await WaitAtMostAsync(timeout, request).ConfigureAwait(false);
                var result = getResult(answer);

                return result.Succeeded ? returnAnswer(answer) : context.Return(LuaValue.Nil, result.Message ?? Describe(result.Error));
            }
            catch (OperationCanceledException) when (!script.IsCutShort)
            {
                return context.Return(LuaValue.Nil, "timed out");
            }
        }

        // ---------------------------------------------------------------- friends, squelches and titles

        /// <summary>
        /// Asks for something that takes a player's name, or one other text, and options.
        /// </summary>
        private ValueTask<int> PlayerRequest(LuaFunctionExecutionContext context, string function, Func<string, CancellationToken, Task<UseResult>> request)
        {
            var name = Text(context, 0, function);
            return ReturnUseAsync(context, Timeout(context, 1, function, DefaultUseTimeout), token => request(name, token));
        }

        /// <summary>
        /// friend.clear() takes everyone off the friends list.
        /// </summary>
        private async ValueTask<int> FriendClear(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            await script.PaceAsync().ConfigureAwait(false);
            client.Friends.Clear();
            return context.Return(true);
        }

        /// <summary>
        /// squelch.add(name, options) keeps the character from hearing a player, and squelch.remove(name, options) ends that.
        /// With type = "Speech" it is only for that kind of text, and with account = true for every character of the player's account.
        /// </summary>
        private ValueTask<int> SquelchPlayer(LuaFunctionExecutionContext context, string function, bool isSquelched)
        {
            var name = Text(context, 0, function);
            var options = Options(context, 1, function);
            var timeout = Timeout(context, 1, function, DefaultUseTimeout);
            var type = options == null || options["type"].Type == LuaValueType.Nil ? ChatMessageType.AllChannels
                : SquelchedType(options["type"]) ?? throw Bad(context, 1, function, SquelchedTypes("type as one of "));

            if (options == null || !options["account"].ToBoolean())
                return ReturnUseAsync(context, timeout, token => client.Squelches.SetCharacterAsync(name, type, isSquelched, token));

            if (type != ChatMessageType.AllChannels)
                throw Bad(context, 1, function, "account or type and not both: an account is squelched for every type");

            return ReturnUseAsync(context, timeout, token => client.Squelches.SetAccountAsync(name, isSquelched, token));
        }

        /// <summary>
        /// squelch.hide(type, options) leaves out a kind of text whoever it is from, and squelch.show(type, options) ends that.
        /// </summary>
        private ValueTask<int> SquelchType(LuaFunctionExecutionContext context, string function, bool isHidden)
        {
            var type = (context.HasArgument(0) ? SquelchedType(context.GetArgument(0)) : null) ?? throw Bad(context, 0, function, SquelchedTypes("one of "));
            return ReturnUseAsync(context, Timeout(context, 1, function, DefaultUseTimeout), token => client.Squelches.SetEveryoneAsync(type, isHidden, token));
        }

        /// <summary>
        /// A kind of text by ACE's name for it, which chat events have, or by the retail client's: "CombatEnemy" or "combat_enemy".
        /// </summary>
        private static ChatMessageType? SquelchedType(LuaValue value)
        {
            if (!value.TryRead<string>(out var name))
                return null;

            name = name.Replace("_", string.Empty);

            foreach (var type in Squelches.Types)
            {
                if (string.Equals(type.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    return type;
            }

            return null;
        }

        private static string SquelchedTypes(string before)
        {
            return $"{before}'{string.Join("', '", Squelches.Types)}'";
        }

        /// <summary>
        /// title.list() lists the character's titles in order of name, each with whether it is the one shown.
        /// </summary>
        private ValueTask<int> TitleList(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var shown = client.Titles.Shown;
            var titles = client.Titles.All.Select(id => (Id: id, Name: client.Titles.GetName(id)))
                .OrderBy(title => title.Name, StringComparer.OrdinalIgnoreCase).ToList();

            return Done(context.Return(ScriptValues.FromObjects(titles, title => ScriptValues.FromTitle(title.Id, title.Name, title.Id == shown))));
        }

        /// <summary>
        /// title.show(title, options) shows one of the character's titles, by its name or its number.
        /// </summary>
        private async ValueTask<int> TitleShow(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var timeout = Timeout(context, 1, "title.show", DefaultUseTimeout);
            uint id;

            if (context.HasArgument(0) && WholeNumber(context.GetArgument(0)) is int number)
            {
                id = (uint)number;
            }
            else
            {
                var name = Text(context, 0, "title.show");
                var fitting = client.Titles.All.Where(one => ObjectSearch.FitsPattern(client.Titles.GetName(one), name)).ToList();

                if (fitting.Count == 0)
                    return context.Return(false, $"the character has no title '{name}'");

                id = fitting[0];
            }

            return await ReturnUseAsync(context, timeout, token => client.Titles.ShowAsync(id, token)).ConfigureAwait(false);
        }

        // ---------------------------------------------------------------- what outlasts the script, and what the program's scripts share

        /// <summary>
        /// saved.get(name, default): what a script of this character saved under the name, or the default.
        /// </summary>
        private ValueTask<int> SavedGet(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "saved.get");
            return Done(context.Return(ReadSaved(context).TryGetValue(name, out var value) ? ScriptData.ToLua(value) : OrNil(context, 1)));
        }

        /// <summary>
        /// saved.set(name, value): saves a value, or with nil forgets it. Returns true, or false and why it couldn't be written.
        /// </summary>
        private ValueTask<int> SavedSet(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "saved.set");
            var value = Data(context, 1, "saved.set");

            // A file that can't be read has to end the script here too, before it is written over.
            ReadSaved(context);

            try
            {
                saved.Set(name, value);
                return Done(context.Return(true));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Few scripts look at what this returns.
                logger.LogWarning("{Name} wasn't saved: {Reason}", name, e.Message);
                return Done(context.Return(false, e.Message));
            }
        }

        private ValueTask<int> SavedAll(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var all = new LuaTable();

            foreach (var (name, value) in ReadSaved(context))
                all[name] = ScriptData.ToLua(value);

            return Done(context.Return(all));
        }

        private IReadOnlyDictionary<string, JsonElement> ReadSaved(LuaFunctionExecutionContext context)
        {
            try
            {
                return saved.All;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new LuaRuntimeException(context.State, $"the saved values in '{saved.Path}' can't be read: {e.Message}", 1);
            }
        }

        private ValueTask<int> TeamGet(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(team.Get(script, Text(context, 0, "team.get")) is JsonElement value ? ScriptData.ToLua(value) : OrNil(context, 1)));
        }

        private ValueTask<int> TeamSet(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            team.Set(script, Text(context, 0, "team.set"), Data(context, 1, "team.set"));
            return Done(context.Return());
        }

        /// <summary>
        /// team.add(name, amount): adds to a number, 1 if not given, and returns what it is now.
        /// </summary>
        private ValueTask<int> TeamAdd(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "team.add");
            var amount = OrNil(context, 1).Type == LuaValueType.Nil ? 1 : Number(context, 1, "team.add");

            if (team.Add(script, name, amount) is double sum)
                return Done(context.Return(sum));

            throw new LuaRuntimeException(context.State, $"'{name}' isn't a number that can be added to", 1);
        }

        /// <summary>
        /// team.claim(what): true if it is this script's from now on, or false and the name of the character whose script has it.
        /// </summary>
        private ValueTask<int> TeamClaim(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var holder = team.Claim(script, ClaimName(context, "team.claim"));
            return Done(holder == script ? context.Return(true) : context.Return(false, holder.CharacterName));
        }

        private ValueTask<int> TeamRelease(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(team.Release(script, ClaimName(context, "team.release"))));
        }

        /// <summary>
        /// team.say(message): sends it to every other script of the team, and returns how many there are.
        /// </summary>
        private ValueTask<int> TeamSay(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var message = Message(context, 0, "team.say");
            var others = 0;

            foreach (var member in team.GetMembers(script))
            {
                if (member != script && member.OnTeamMessage(script, message, isToAll: true))
                    others++;
            }

            return Done(context.Return(others));
        }

        /// <summary>
        /// team.tell(name, message): sends it to the script of one character. Returns true, or false when there is none.
        /// </summary>
        private ValueTask<int> TeamTell(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "team.tell").Trim().TrimStart('+');
            var message = Message(context, 1, "team.tell");
            var member = team.GetMembers(script).Find(one => string.Equals(one.CharacterName, name, StringComparison.OrdinalIgnoreCase));

            if (member != null && member.OnTeamMessage(script, message, isToAll: false))
                return Done(context.Return(true));

            return Done(context.Return(false, $"no script runs here for a character called '{name}'"));
        }

        private ValueTask<int> TeamMembers(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var members = new LuaTable();
            var index = 0;

            foreach (var member in team.GetMembers(script))
                members[++index] = ScriptValues.FromTeamMember(member, member == script);

            return Done(context.Return(members));
        }

        /// <summary>
        /// What a script claims: any name, or an object, by its ID.
        /// </summary>
        private static string ClaimName(LuaFunctionExecutionContext context, string function)
        {
            if (OrNil(context, 0).Type != LuaValueType.Table)
                return Text(context, 0, function);

            return ObjectId(context, 0, function).ToString(CultureInfo.InvariantCulture);
        }

        private static JsonElement Message(LuaFunctionExecutionContext context, int index, string function)
        {
            return Data(context, index, function) ?? throw Bad(context, index, function, "a message: text, a number, true, false or a table");
        }

        /// <summary>
        /// A copy of a value, to keep or to give to another script, or null for nil.
        /// </summary>
        private static JsonElement? Data(LuaFunctionExecutionContext context, int index, string function)
        {
            var value = OrNil(context, index);

            if (value.Type == LuaValueType.Nil)
                return null;

            if (ScriptData.TryTake(value, out var data, out var problem))
                return data;

            throw new LuaRuntimeException(context.State, $"bad argument #{index + 1} to '{function}' (text, a number, true, false or a table of those expected, got {problem})", 1);
        }

        private static LuaValue OrNil(LuaFunctionExecutionContext context, int index)
        {
            return context.HasArgument(index) ? context.GetArgument(index) : LuaValue.Nil;
        }

        // ---------------------------------------------------------------- reading what the script passed

        private static ValueTask<int> Done(int count)
        {
            return new ValueTask<int>(count);
        }

        private static int Return(LuaFunctionExecutionContext context, long? number)
        {
            return number == null ? context.Return(LuaValue.Nil) : context.Return(number.Value);
        }

        private static string Join(LuaFunctionExecutionContext context)
        {
            var parts = new string[context.ArgumentCount];

            for (var i = 0; i < parts.Length; i++)
                parts[i] = context.GetArgument(i).ToString();

            return string.Join("\t", parts);
        }

        /// <summary>
        /// The error for an argument that is wrong, which names the script's line.
        /// </summary>
        private static LuaRuntimeException Bad(LuaFunctionExecutionContext context, int index, string function, string expected)
        {
            var got = context.HasArgument(index) ? context.GetArgument(index).TypeToString() : "nothing";
            return new LuaRuntimeException(context.State, $"bad argument #{index + 1} to '{function}' ({expected} expected, got {got})", 1);
        }

        private static string Text(LuaFunctionExecutionContext context, int index, string function)
        {
            var value = context.HasArgument(index) ? context.GetArgument(index) : LuaValue.Nil;

            // As Lua's own functions do, a number is taken for the text that writes it.
            if (value.Type == LuaValueType.String || value.Type == LuaValueType.Number)
                return value.ToString();

            throw Bad(context, index, function, "text");
        }

        private static double Number(LuaFunctionExecutionContext context, int index, string function)
        {
            if (context.HasArgument(index) && context.GetArgument(index).TryRead<double>(out var number))
                return number;

            throw Bad(context, index, function, "a number");
        }

        private static LuaTable Options(LuaFunctionExecutionContext context, int index, string function)
        {
            if (!context.HasArgument(index) || context.GetArgument(index).Type == LuaValueType.Nil)
                return null;

            if (context.GetArgument(index).TryRead<LuaTable>(out var options))
                return options;

            throw Bad(context, index, function, "a table of options");
        }

        /// <summary>
        /// How long to wait for the server: the options' timeout, in seconds, or the usual time without one.
        /// </summary>
        private static TimeSpan Timeout(LuaFunctionExecutionContext context, int index, string function, double usual)
        {
            var options = Options(context, index, function);
            var seconds = usual;

            if (options != null && options["timeout"].Type != LuaValueType.Nil && (!options["timeout"].TryRead(out seconds) || !(seconds > 0 && seconds <= 86400)))
                throw Bad(context, index, function, "timeout as a number of seconds");

            return TimeSpan.FromSeconds(seconds);
        }

        /// <summary>
        /// The "amount" of a table of options: how many of something, or null without one.
        /// </summary>
        private static int? Amount(LuaFunctionExecutionContext context, int index, string function)
        {
            var options = Options(context, index, function);

            if (options == null || options["amount"].Type == LuaValueType.Nil)
                return null;

            return WholeNumber(options["amount"]) ?? throw Bad(context, index, function, "amount as a whole number from 1");
        }

        /// <summary>
        /// A whole number from 1, or null for anything else.
        /// </summary>
        private static int? WholeNumber(LuaValue value)
        {
            return value.TryRead<double>(out var number) && number >= 1 && number <= int.MaxValue && number == Math.Floor(number) ? (int)number : null;
        }

        /// <summary>
        /// An object as a script names it: by the table one of these functions returned for it, or by its ID.
        /// </summary>
        private static uint ObjectId(LuaFunctionExecutionContext context, int index, string function)
        {
            var value = context.HasArgument(index) ? context.GetArgument(index) : LuaValue.Nil;

            return ObjectId(value) ?? throw Bad(context, index, function, "an object, or an object's ID");
        }

        private static uint? ObjectId(LuaValue value)
        {
            if (value.TryRead<LuaTable>(out var table))
                value = table["id"];

            return value.Type == LuaValueType.Number && value.TryRead<double>(out var id) && id >= 0 && id <= uint.MaxValue ? (uint)id : null;
        }

        private static string EventName(LuaFunctionExecutionContext context, int index, string function)
        {
            var name = Text(context, index, function);

            if (Array.IndexOf(Script.EventNames, name) < 0)
                throw Bad(context, index, function, $"an event's name, one of '{string.Join("', '", Script.EventNames)}'; '{name}' isn't, and");

            return name;
        }

        private static ObjectClass Kind(LuaFunctionExecutionContext context, string name, int index, string function)
        {
            if (ObjectClasses.TryParse(name, out var kind))
                return kind;

            throw Bad(context, index, function, $"a kind of object, such as 'npc' or 'portal'; '{name}' isn't one, and");
        }
    }
}
