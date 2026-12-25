using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;

using Lua;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// The scripts that one program runs, for what they share: values, claims, and messages to each other.
    /// It is all in memory, and goes with the program. The server hears nothing of it.
    /// Characters on different servers can't meet, so each server's scripts are a team of their own.
    /// </summary>
    public sealed class ScriptTeam
    {
        /// <summary>
        /// The scripts on one server.
        /// </summary>
        private sealed class Side
        {
            public readonly List<Script> Members = new List<Script>();
            public readonly Dictionary<string, JsonElement> Values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            public readonly Dictionary<string, Script> Claims = new Dictionary<string, Script>(StringComparer.Ordinal);
        }

        private readonly Lock gate = new Lock();
        private readonly Dictionary<string, Side> sides = new Dictionary<string, Side>(StringComparer.Ordinal);

        internal void Join(Script script)
        {
            lock (gate)
                SideOf(script).Members.Add(script);
        }

        /// <summary>
        /// Takes a script that is over out of the team. What it claimed is free again, and the values it set stay.
        /// </summary>
        internal void Leave(Script script)
        {
            lock (gate)
            {
                var side = SideOf(script);
                side.Members.Remove(script);

                foreach (var (name, holder) in side.Claims)
                {
                    if (holder == script)
                        side.Claims.Remove(name);
                }
            }
        }

        /// <summary>
        /// The scripts on a script's server, itself among them, by their characters' names.
        /// </summary>
        internal List<Script> GetMembers(Script script)
        {
            List<Script> members;

            lock (gate)
                members = new List<Script>(SideOf(script).Members);

            members.Sort((one, other) => string.Compare(one.CharacterName, other.CharacterName, StringComparison.OrdinalIgnoreCase));
            return members;
        }

        internal JsonElement? Get(Script script, string name)
        {
            lock (gate)
                return SideOf(script).Values.TryGetValue(name, out var value) ? value : null;
        }

        /// <param name="value">The value, or null to forget it.</param>
        internal void Set(Script script, string name, JsonElement? value)
        {
            lock (gate)
            {
                if (value is JsonElement given)
                    SideOf(script).Values[name] = given;
                else
                    SideOf(script).Values.Remove(name);
            }
        }

        /// <summary>
        /// Adds to a number, which is 0 if it hasn't been set, with no other script's change in between.
        /// Returns what it is now, or null if it is something else than a number, or would be past what a number can be.
        /// </summary>
        internal double? Add(Script script, string name, double amount)
        {
            lock (gate)
            {
                var values = SideOf(script).Values;
                var sum = amount;

                if (values.TryGetValue(name, out var value))
                {
                    if (value.ValueKind != JsonValueKind.Number)
                        return null;

                    sum += value.GetDouble();
                }

                if (!ScriptData.TryTake(new LuaValue(sum), out var data, out _))
                    return null;

                values[name] = data;
                return sum;
            }
        }

        /// <summary>
        /// Claims something, by any name the scripts have agreed on, unless another script has it.
        /// Returns the script that has it now.
        /// </summary>
        internal Script Claim(Script script, string name)
        {
            lock (gate)
            {
                var claims = SideOf(script).Claims;

                // A script that is over holds nothing. One of its functions may still be on its way out.
                if (!claims.TryGetValue(name, out var holder) && script.Status == ScriptStatus.Running)
                    claims.Add(name, holder = script);

                return holder ?? script;
            }
        }

        /// <returns>Whether the script had it.</returns>
        internal bool Release(Script script, string name)
        {
            lock (gate)
            {
                var claims = SideOf(script).Claims;
                return claims.TryGetValue(name, out var holder) && holder == script && claims.Remove(name);
            }
        }

        private Side SideOf(Script script)
        {
            if (!sides.TryGetValue(script.ServerName, out var side))
                sides.Add(script.ServerName, side = new Side());

            return side;
        }
    }
}
