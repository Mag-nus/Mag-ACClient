using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Lua;
using Microsoft.Extensions.Logging;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client.Messages;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// The functions a script has, beyond Lua's own.
    /// A function that looks for something returns nil when there is none.
    /// One that asks the server for something returns true, or false and why not.
    /// Only a call that is wrong in itself, such as a number where a name belongs, stops the script with an error.
    /// docs/Scripting.md lists them for script writers.
    /// </summary>
    internal sealed class ScriptLibrary
    {
        private static readonly TimeSpan appraisalTimeout = TimeSpan.FromSeconds(10);

        private readonly Script script;
        private readonly GameClient client;
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;

        // What require has loaded, by the name it was asked for.
        private readonly Dictionary<string, LuaValue> modules = new Dictionary<string, LuaValue>(StringComparer.Ordinal);

        public ScriptLibrary(Script script, GameClient client, ILogger logger, TimeProvider timeProvider)
        {
            this.script = script;
            this.client = client;
            this.logger = logger;
            this.timeProvider = timeProvider;
        }

        public void Register(LuaState state)
        {
            var globals = state.Environment;

            // A script reads no files but the ones require finds beside it.
            globals["dofile"] = LuaValue.Nil;
            globals["loadfile"] = LuaValue.Nil;

            globals["print"] = new LuaFunction("print", Print);
            globals["sleep"] = new LuaFunction("sleep", Sleep);
            globals["on"] = new LuaFunction("on", On);
            globals["wait_for"] = new LuaFunction("wait_for", WaitFor);
            globals["logout"] = new LuaFunction("logout", LogOut);
            globals["require"] = new LuaFunction("require", Require);
            globals["appraise"] = new LuaFunction("appraise", Appraise);

            var log = new LuaTable();
            log["debug"] = new LuaFunction("log.debug", (context, _) => Log(context, LogLevel.Debug, "log.debug"));
            log["info"] = new LuaFunction("log.info", (context, _) => Log(context, LogLevel.Information, "log.info"));
            log["warn"] = new LuaFunction("log.warn", (context, _) => Log(context, LogLevel.Warning, "log.warn"));
            log["error"] = new LuaFunction("log.error", (context, _) => Log(context, LogLevel.Error, "log.error"));
            globals["log"] = log;

            var chat = new LuaTable();
            chat["send"] = new LuaFunction("chat.send", ChatSend);
            chat["say"] = new LuaFunction("chat.say", ChatSay);
            chat["emote"] = new LuaFunction("chat.emote", ChatEmote);
            chat["tell"] = new LuaFunction("chat.tell", ChatTell);
            globals["chat"] = chat;

            var character = new LuaTable();
            character["id"] = new LuaFunction("character.id", (context, _) => Done(context.Return(client.Session.CharacterId)));
            character["name"] = new LuaFunction("character.name", CharacterName);
            character["level"] = new LuaFunction("character.level", (context, _) => Done(Return(context, client.Character.GetInt(PropertyInt.Level))));
            character["health"] = new LuaFunction("character.health", (context, _) => Done(Return(context, client.Character.Health?.Current)));
            character["stamina"] = new LuaFunction("character.stamina", (context, _) => Done(Return(context, client.Character.Stamina?.Current)));
            character["mana"] = new LuaFunction("character.mana", (context, _) => Done(Return(context, client.Character.Mana?.Current)));
            character["position"] = new LuaFunction("character.position", CharacterPosition);
            character["attribute"] = new LuaFunction("character.attribute", CharacterAttribute);
            character["skill"] = new LuaFunction("character.skill", CharacterSkill);
            character["knows_spell"] = new LuaFunction("character.knows_spell", CharacterKnowsSpell);
            globals["character"] = character;

            var world = new LuaTable();
            world["objects"] = new LuaFunction("world.objects", WorldObjects);
            world["find"] = new LuaFunction("world.find", WorldFind);
            world["nearest"] = new LuaFunction("world.nearest", WorldNearest);
            world["get"] = new LuaFunction("world.get", WorldGet);
            globals["world"] = world;

            var inventory = new LuaTable();
            inventory["items"] = new LuaFunction("inventory.items", InventoryItems);
            inventory["equipped"] = new LuaFunction("inventory.equipped", InventoryEquipped);
            inventory["find"] = new LuaFunction("inventory.find", InventoryFind);
            inventory["pick_up"] = new LuaFunction("inventory.pick_up", InventoryPickUp);
            inventory["drop"] = new LuaFunction("inventory.drop", InventoryDrop);
            inventory["move"] = new LuaFunction("inventory.move", InventoryMove);
            globals["inventory"] = inventory;
        }

        // ---------------------------------------------------------------- the script itself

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

            await script.WaitOutOfTurnAsync(async token =>
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), timeProvider, token).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);

            return context.Return();
        }

        private ValueTask<int> On(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var eventName = EventName(context, 0, "on");
            var handler = context.HasArgument(1) ? context.GetArgument(1) : LuaValue.Nil;

            if (handler.Type == LuaValueType.Nil)
                script.SetHandler(eventName, null);
            else if (handler.TryRead<LuaFunction>(out var function))
                script.SetHandler(eventName, function);
            else
                throw Bad(context, 1, "on", "a function, or nil to stop hearing of the event");

            return Done(context.Return());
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

        private ValueTask<int> ChatSend(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var result = client.Chat.Submit(Text(context, 0, "chat.send"));

            switch (result.Outcome)
            {
                case ChatInputOutcome.Refused:
                    return Done(context.Return(false, result.Message ?? "refused"));

                case ChatInputOutcome.NotSupported:
                    return Done(context.Return(false, "this client doesn't do that command yet"));

                default:
                    return Done(context.Return(true));
            }
        }

        private ValueTask<int> ChatSay(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            client.Chat.Say(Text(context, 0, "chat.say"));
            return Done(context.Return());
        }

        private ValueTask<int> ChatEmote(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            client.Chat.Emote(Text(context, 0, "chat.emote"));
            return Done(context.Return());
        }

        private ValueTask<int> ChatTell(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var text = Text(context, 1, "chat.tell");
            var target = context.HasArgument(0) ? context.GetArgument(0) : LuaValue.Nil;

            // A name, or someone the script has found.
            if (target.Type == LuaValueType.String)
                client.Chat.Tell(target.Read<string>(), text);
            else
                client.Chat.Tell(ObjectId(context, 0, "chat.tell"), text);

            return Done(context.Return());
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

        private ValueTask<int> CharacterAttribute(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "character.attribute");

            if (!Enum.TryParse<PropertyAttribute>(name, true, out var attribute) || !Enum.IsDefined(attribute) || attribute == PropertyAttribute.Undef)
                throw Bad(context, 0, "character.attribute", "an attribute's name, such as 'Strength'");

            // What the character started with and what it has raised, before any enchantment.
            var known = client.Character.GetAttribute(attribute);
            return Done(Return(context, known == null ? null : known.Value.Initial + known.Value.Ranks));
        }

        private ValueTask<int> CharacterSkill(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var name = Text(context, 0, "character.skill");

            if (!Enum.TryParse<Skill>(name, true, out var skill) || !Enum.IsDefined(skill) || skill == Skill.None)
                throw Bad(context, 0, "character.skill", "a skill's name as ACE spells it, such as 'Healing' or 'MeleeDefense'");

            var known = client.Character.GetSkill(skill);
            if (known == null)
                return Done(context.Return(LuaValue.Nil));

            var table = new LuaTable();
            table["training"] = known.Value.Advancement.ToString().ToLowerInvariant();
            table["ranks"] = known.Value.Ranks;
            table["bonus"] = known.Value.Initial;
            return Done(context.Return(table));
        }

        private ValueTask<int> CharacterKnowsSpell(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            return Done(context.Return(client.Character.KnowsSpell((uint)Number(context, 0, "character.knows_spell"))));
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

            var player = client.Objects.Player;
            float? distance = null;
            if (player != null && player.Position.IsInWorld && known.Position.IsInWorld && known.ContainerId == 0 && known.WielderId == 0 && known.ParentId == 0)
                distance = WorldGeometry.GetDistance(player.Position, known.Position);

            return Done(context.Return(ScriptValues.FromObject(known, distance)));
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

            var exact = fitting.FindAll(entry => string.Equals(entry.Object.Name, name, StringComparison.OrdinalIgnoreCase));
            if (exact.Count > 0 || !partial)
                return exact;

            return fitting.FindAll(entry => entry.Object.Name != null && entry.Object.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        }

        private async ValueTask<int> Appraise(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "appraise");

            try
            {
                var appraisal = await script.WaitOutOfTurnAsync(async token =>
                {
                    // A server may not answer for an object it doesn't know.
                    using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        limit.CancelAfter(appraisalTimeout);
                        return await client.AppraiseAsync(id, limit.Token).ConfigureAwait(false);
                    }
                }).ConfigureAwait(false);

                return context.Return(ScriptValues.FromAppraisal(appraisal));
            }
            catch (OperationCanceledException) when (!script.StopToken.IsCancellationRequested)
            {
                return context.Return(LuaValue.Nil, "the server didn't answer");
            }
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

        private ValueTask<int> InventoryPickUp(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "inventory.pick_up");
            return MoveItem(context, () => client.Inventory.PickUpAsync(id));
        }

        private ValueTask<int> InventoryDrop(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "inventory.drop");
            return MoveItem(context, () => client.Inventory.DropAsync(id));
        }

        private ValueTask<int> InventoryMove(LuaFunctionExecutionContext context, CancellationToken cancellationToken)
        {
            var id = ObjectId(context, 0, "inventory.move");

            // With no container, the character's main pack.
            var container = context.HasArgument(1) && context.GetArgument(1).Type != LuaValueType.Nil ? ObjectId(context, 1, "inventory.move") : client.Session.CharacterId;
            return MoveItem(context, () => client.Inventory.PutInContainerAsync(id, container));
        }

        private async ValueTask<int> MoveItem(LuaFunctionExecutionContext context, Func<Task<InventoryResult>> request)
        {
            var result = await script.WaitOutOfTurnAsync(token => request().WaitAsync(token)).ConfigureAwait(false);

            switch (result.Outcome)
            {
                case InventoryOutcome.Moved:
                    return context.Return(true);

                case InventoryOutcome.Busy:
                    return context.Return(false, "busy: the server hasn't answered the last item request yet");

                default:
                    return context.Return(false, result.Error.ToString());
            }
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
        /// An object as a script names it: by the table one of these functions returned for it, or by its ID.
        /// </summary>
        private static uint ObjectId(LuaFunctionExecutionContext context, int index, string function)
        {
            var value = context.HasArgument(index) ? context.GetArgument(index) : LuaValue.Nil;

            if (value.TryRead<LuaTable>(out var table))
                value = table["id"];

            if (value.Type == LuaValueType.Number && value.TryRead<double>(out var id) && id >= 0 && id <= uint.MaxValue)
                return (uint)id;

            throw Bad(context, index, function, "an object, or an object's ID");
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
