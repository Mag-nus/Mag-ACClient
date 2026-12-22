using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Mods.UI;
using Mag_ACClient.UI;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Per-mod scoped facades exposing high-level client state, character, world, inventory, vendor, trade, DAT,
    /// event, network, chat, action, hotkey, UI layout, texture, and 3D world-overlay APIs.
    /// </summary>
    internal sealed class ModGameFacades
    {
        private readonly ModContext ctx;

        public ModGameFacades(ModContext ctx)
        {
            this.ctx = ctx;
            ClientState = new ClientStateFacade();
            Character = new CharacterFacade();
            World = new WorldFacade();
            Inventory = new InventoryFacade();
            Vendor = new VendorFacade();
            Trade = new TradeFacade();
            Dat = new DatFacade();
            Events = new GameEventsFacade(ctx);
            Network = new NetworkFacade(ctx);
            Chat = new ChatFacade(ctx);
            Actions = new ActionFacade();
            Audio = new AudioFacade();
            Hotkeys = new HotkeyFacade(ctx);
            UiLayout = new UiLayoutFacade();
            Textures = new TextureFacade(ctx);
            WorldOverlay = new WorldOverlayFacade(ctx);
            Ui = new ModUiFacade(ctx);
            ModBar = new ModBarFacade(ctx);
        }

        public IClientStateApi ClientState { get; }
        public ICharacterApi Character { get; }
        public IWorldApi World { get; }
        public IInventoryApi Inventory { get; }
        public IVendorApi Vendor { get; }
        public ITradeApi Trade { get; }
        public IDatApi Dat { get; }
        public IGameEventsApi Events { get; }
        public INetworkApi Network { get; }
        public IChatApi Chat { get; }
        public IActionApi Actions { get; }
        public IAudioApi Audio { get; }
        public IHotkeyApi Hotkeys { get; }
        public IUiLayoutApi UiLayout { get; }
        public ITextureApi Textures { get; }
        public IWorldOverlayApi WorldOverlay { get; }
        public IModUiApi Ui { get; }
        public IModBarService ModBar { get; }

        internal static Vector3 ToAbsoluteWorld(WorldPosition pos)
        {
            var bx = (int)(pos.Cell >> 24);
            var by = (int)((pos.Cell >> 16) & 0xFFu);
            var origin = pos.Frame.Origin;
            return new Vector3(bx * 192f + origin.X, by * 192f + origin.Y, origin.Z);
        }

        internal static ModObjectSnapshot ToObjectSnapshot(KnownObject obj, GameClient client)
        {
            if (obj == null)
                return null;

            var pos = obj.Position;
            var worldPos = ToAbsoluteWorld(pos);
            var heading = (float)WorldGeometry.GetHeading(pos);
            var playerId = client?.Objects.PlayerId ?? 0u;
            var playerName = client?.Objects.Player?.Name ?? string.Empty;
            var w = obj.Weenie;

            return new ModObjectSnapshot
            {
                Id = obj.Id,
                Name = obj.Name ?? string.Empty,
                WeenieClassId = w.ClassId,
                Category = ClassifyObject(obj, playerId, playerName),
                ObjectClass = ClassifyObjectClass(obj),
                IconId = w.IconId,
                IconOverlayId = w.IconOverlayId ?? 0u,
                IconUnderlayId = w.IconUnderlayId ?? 0u,
                Landcell = pos.Cell,
                WorldPosition = worldPos,
                LocalPosition = pos.Frame.Origin,
                Orientation = pos.Frame.Orientation,
                Velocity = obj.Velocity,
                HeadingDegrees = heading,
                ObjectScale = obj.Physics.Scale ?? 1f,
                ContainerId = obj.ContainerId,
                WielderId = obj.WielderId,
                WieldLocation = (uint)obj.WieldLocation,
                StackSize = obj.StackSize,
                MaxStackSize = w.MaxStackSize ?? 0u,
                Value = obj.Value,
                Burden = w.Burden ?? 0,
                Workmanship = w.Workmanship ?? 0f,
                Material = w.Material.HasValue ? (int)w.Material.Value : 0,
                UsesLeft = w.Structure ?? 0,
                MaxUses = w.MaxStructure ?? 0,
                PhysicsState = (uint)obj.State,
                HasIdData = ModRuntimeBridge.GetCachedAppraisal(obj.Id) != null,
                IsAttackable = client?.Combat.IsAttackable(obj.Id) ?? false
            };
        }

        internal static ModFellowshipInfo ToFellowshipInfo(FellowshipSnapshot snap)
        {
            var members = snap.Fellows == null || snap.Fellows.Length == 0
                ? (IReadOnlyList<ModFellowMemberSnapshot>)Array.Empty<ModFellowMemberSnapshot>()
                : BuildFellowMembers(snap.Fellows);
            return new ModFellowshipInfo(snap.InFellowship, snap.Name ?? string.Empty, snap.LeaderId, snap.ShareExperience, snap.EvenShare, snap.IsOpen, snap.IsLocked, members);
        }

        private static List<ModFellowMemberSnapshot> BuildFellowMembers(Fellow[] fellows)
        {
            var list = new List<ModFellowMemberSnapshot>(fellows.Length);
            for (var i = 0; i < fellows.Length; i++)
            {
                var m = fellows[i];
                list.Add(new ModFellowMemberSnapshot(m.CharacterId, m.Name ?? string.Empty, m.Level, m.Health, m.MaxHealth, m.Stamina, m.MaxStamina, m.Mana, m.MaxMana, m.ShareLoot != 0));
            }
            return list;
        }

        private static ModObjectClass ClassifyObjectClass(KnownObject obj)
        {
            var baseClass = ObjectClasses.Of(obj);
            switch (baseClass)
            {
                case ObjectClass.Player: return ModObjectClass.Player;
                case ObjectClass.Vendor: return ModObjectClass.Vendor;
                case ObjectClass.Npc: return ModObjectClass.Npc;
                case ObjectClass.Monster: return ModObjectClass.Monster;
                case ObjectClass.Portal: return ModObjectClass.Portal;
                case ObjectClass.Lifestone: return ModObjectClass.Lifestone;
                case ObjectClass.Door: return ModObjectClass.Door;
                case ObjectClass.Corpse: return ModObjectClass.Corpse;
                case ObjectClass.Container: return ModObjectClass.Container;
            }

            var type = obj.Weenie.Type;
            if (type.HasFlag(ItemType.MeleeWeapon)) return ModObjectClass.MeleeWeapon;
            if (type.HasFlag(ItemType.MissileWeapon)) return ModObjectClass.MissileWeapon;
            if (type.HasFlag(ItemType.Caster)) return ModObjectClass.WandStaffOrb;
            if (type.HasFlag(ItemType.Armor)) return ModObjectClass.Armor;
            if (type.HasFlag(ItemType.Clothing)) return ModObjectClass.Clothing;
            if (type.HasFlag(ItemType.Jewelry)) return ModObjectClass.Jewelry;
            if (type.HasFlag(ItemType.SpellComponents)) return ModObjectClass.SpellComponent;
            if (type.HasFlag(ItemType.TinkeringMaterial)) return ModObjectClass.Salvage;
            if (type.HasFlag(ItemType.TinkeringTool) || type.HasFlag(ItemType.CraftCookingBase) || type.HasFlag(ItemType.CraftAlchemyBase) || type.HasFlag(ItemType.CraftFletchingBase)) return ModObjectClass.CraftTool;
            if (type.HasFlag(ItemType.ManaStone)) return ModObjectClass.ManaStone;
            if (type.HasFlag(ItemType.Gem)) return ModObjectClass.Gem;
            if (type.HasFlag(ItemType.Food)) return ModObjectClass.Food;
            if (type.HasFlag(ItemType.Key)) return ModObjectClass.Key;
            if (type.HasFlag(ItemType.Money)) return ModObjectClass.Money;
            if (type.HasFlag(ItemType.PromissoryNote)) return ModObjectClass.TradeNote;
            if (type.HasFlag(ItemType.Writable)) return ModObjectClass.Book;
            if (obj.Weenie.CombatUse == CombatUse.Ammo) return ModObjectClass.Ammo;
            var name = obj.Name ?? string.Empty;
            if (name.StartsWith("Scroll of ", StringComparison.OrdinalIgnoreCase))
                return ModObjectClass.Scroll;
            if (name.Contains("Healing Kit", StringComparison.OrdinalIgnoreCase) || name.Contains("Stamina Kit", StringComparison.OrdinalIgnoreCase))
                return ModObjectClass.HealingKit;
            if (name.Contains("Lockpick", StringComparison.OrdinalIgnoreCase))
                return ModObjectClass.Lockpick;
            return type == ItemType.None ? ModObjectClass.Unknown : ModObjectClass.Item;
        }

        private static ModWorldObjectCategory ClassifyObject(KnownObject obj, uint playerId, string playerName)
        {
            if (obj.Id == playerId && playerId != 0)
                return ModWorldObjectCategory.Self;

            var itemType = obj.Weenie.Type;
            var desc = obj.Weenie.ObjectFlags;

            if (desc.HasFlag(ObjectDescriptionFlag.Player))
                return ModWorldObjectCategory.Player;
            if (desc.HasFlag(ObjectDescriptionFlag.Portal))
                return ModWorldObjectCategory.Portal;
            if (desc.HasFlag(ObjectDescriptionFlag.Vendor))
                return ModWorldObjectCategory.Vendor;
            if (desc.HasFlag(ObjectDescriptionFlag.Corpse))
            {
                if (!string.IsNullOrEmpty(playerName) && (obj.Name ?? string.Empty).Contains(playerName, StringComparison.OrdinalIgnoreCase))
                    return ModWorldObjectCategory.MyCorpse;
                return ModWorldObjectCategory.OtherCorpse;
            }
            if (desc.HasFlag(ObjectDescriptionFlag.Door))
                return ModWorldObjectCategory.Door;
            if (itemType.HasFlag(ItemType.Container) || (obj.Weenie.ItemsCapacity ?? 0) > 0)
                return ModWorldObjectCategory.Container;
            if (itemType.HasFlag(ItemType.Creature))
                return desc.HasFlag(ObjectDescriptionFlag.Attackable) ? ModWorldObjectCategory.Monster : ModWorldObjectCategory.Npc;
            if (itemType != 0)
                return ModWorldObjectCategory.Item;
            return ModWorldObjectCategory.Unknown;
        }

        private sealed class ClientStateFacade : IClientStateApi
        {
            public ClientPhase Phase => ModManager.CurrentPhase;
            public bool IsInWorld => ModManager.CurrentPhase == ClientPhase.InWorld;
            public string ServerKey => ModManager.ActiveServerKey;
            public string ServerName => ModRuntimeBridge.ServerName;
            public string AccountName => ModManager.ActiveAccountKey;
            public uint CharacterId => ModRuntimeBridge.GameClient?.Objects.PlayerId ?? 0u;
            public string CharacterName => ModRuntimeBridge.GameClient?.Objects.Player?.Name ?? ModManager.ActiveCharacterKey;

            private WorldPosition? CurrentPos => ModRuntimeBridge.GameClient?.Motion.Position ?? ModRuntimeBridge.GameClient?.Objects.Player?.Position;

            public uint Landcell => CurrentPos?.Cell ?? 0u;
            public Vector3 WorldPosition => CurrentPos is WorldPosition p ? ToAbsoluteWorld(p) : Vector3.Zero;
            public Vector3 LocalPosition => CurrentPos?.Frame.Origin ?? Vector3.Zero;

            public double MapNorthSouth => CurrentPos is WorldPosition p && WorldGeometry.TryGetMapCoordinates(p, out var ns, out _) ? ns : 0.0;
            public double MapEastWest => CurrentPos is WorldPosition p && WorldGeometry.TryGetMapCoordinates(p, out _, out var ew) ? ew : 0.0;
            public float HeadingDegrees => CurrentPos is WorldPosition p ? (float)WorldGeometry.GetHeading(p) : 0f;
            public float HeadingRadians => HeadingDegrees * (MathF.PI / 180f);
            public bool IsIndoors => CurrentPos is WorldPosition p && WorldGeometry.IsIndoors(p);
            public bool IsInPortalSpace => ModRuntimeBridge.IsInPortalSpace;
            public bool IsMoving => ModRuntimeBridge.GameClient?.Motion.IsMoving ?? false;
            public bool IsOnGround => ModRuntimeBridge.GameClient?.Motion.IsOnGround ?? false;
            public bool IsBusy => (ModRuntimeBridge.GameClient?.ItemUse.IsBusy ?? false) || (ModRuntimeBridge.GameClient?.Combat.IsAttackInProgress ?? false);
            public bool IsAttackInProgress => ModRuntimeBridge.GameClient?.Combat.IsAttackInProgress ?? false;
            public bool IsAttackRepeating => ModRuntimeBridge.GameClient?.Combat.IsRepeating ?? false;
            public bool IsChatInputFocused => (ModRuntimeBridge.Hud?.AnyTextInputFocused ?? false) || ModManager.UiHost.HasTextInputFocus;
            public bool IsWindowFocused => ModRuntimeBridge.WindowContext?.IsWindowFocused ?? true;
            public (int X, int Y) MousePosition => ModRuntimeBridge.WindowContext?.MousePosition ?? (0, 0);
            public ModKeyModifiers HeldModifiers => ModRuntimeBridge.WindowContext?.HeldModifiers ?? ModKeyModifiers.None;
            public uint SelectedObjectId => ModRuntimeBridge.GameClient?.Combat.SelectedId ?? 0u;
            public float? SelectedTargetHealth => ModRuntimeBridge.GameClient?.Combat.SelectedHealth ?? ModRuntimeBridge.Hud?.TargetHealthFraction;
            public float? SelectedTargetItemMana => ModRuntimeBridge.Hud?.TargetItemManaFraction;
            public ModRect ViewportRect => ModRuntimeBridge.WindowContext != null
                ? new ModRect(0, 0, ModRuntimeBridge.WindowContext.ViewportSize.Width, ModRuntimeBridge.WindowContext.ViewportSize.Height)
                : default;
            public (int Width, int Height) WindowSize => ModRuntimeBridge.WindowContext?.ViewportSize ?? (0, 0);
            public IReadOnlyList<ModPregameCharacterSnapshot> PregameCharacters => ModRuntimeBridge.PregameCharacters;
        }

        private sealed class CharacterFacade : ICharacterApi
        {
            private static CharacterState State => ModRuntimeBridge.GameClient?.Character;

            public ModVitalSnapshot Health
            {
                get
                {
                    var st = State;
                    if (st == null)
                        return default;
                    var v = LiveSessionController.ComputeVitals(st);
                    var raw = st.Health;
                    var baseVal = raw.HasValue ? raw.Value.Initial + raw.Value.Ranks : 0u;
                    return new ModVitalSnapshot((uint)Math.Max(0, v.Health), (uint)Math.Max(1, v.MaxHealth), baseVal);
                }
            }

            public ModVitalSnapshot Stamina
            {
                get
                {
                    var st = State;
                    if (st == null)
                        return default;
                    var v = LiveSessionController.ComputeVitals(st);
                    var raw = st.Stamina;
                    var baseVal = raw.HasValue ? raw.Value.Initial + raw.Value.Ranks : 0u;
                    return new ModVitalSnapshot((uint)Math.Max(0, v.Stamina), (uint)Math.Max(1, v.MaxStamina), baseVal);
                }
            }

            public ModVitalSnapshot Mana
            {
                get
                {
                    var st = State;
                    if (st == null)
                        return default;
                    var v = LiveSessionController.ComputeVitals(st);
                    var raw = st.Mana;
                    var baseVal = raw.HasValue ? raw.Value.Initial + raw.Value.Ranks : 0u;
                    return new ModVitalSnapshot((uint)Math.Max(0, v.Mana), (uint)Math.Max(1, v.MaxMana), baseVal);
                }
            }

            public int Level => State?.GetInt(PropertyInt.Level) ?? 0;
            public long TotalExperience => State?.GetInt64(PropertyInt64.TotalExperience) ?? 0L;
            public long UnassignedExperience => State?.GetInt64(PropertyInt64.AvailableExperience) ?? 0L;
            public long ExperienceToNextLevel
            {
                get
                {
                    var xpTable = DatManager.PortalDat?.XpTable;
                    var lvl = Level;
                    if (xpTable == null || lvl < 0 || lvl + 1 >= xpTable.CharacterLevelXPList.Count)
                        return 0L;
                    var needed = (long)xpTable.CharacterLevelXPList[lvl + 1] - TotalExperience;
                    return Math.Max(0L, needed);
                }
            }
            public int SkillCredits => State?.GetInt(PropertyInt.AvailableSkillCredits) ?? 0;
            public int Deaths => State?.GetInt(PropertyInt.NumDeaths) ?? 0;
            public int AgeSeconds => State?.GetInt(PropertyInt.Age) ?? 0;
            public uint Rank => (uint)Math.Max(0, State?.GetInt(PropertyInt.AllegianceRank) ?? 0);
            public string Race => State?.GetString(PropertyString.HeritageGroup) ?? string.Empty;
            public string Gender => State?.GetString(PropertyString.Sex) ?? string.Empty;
            public int Burden => State?.GetInt(PropertyInt.EncumbranceVal) ?? 0;
            public int MaxBurden
            {
                get
                {
                    var st = State;
                    if (st == null)
                        return 0;
                    var str = LiveSessionController.GetEffectiveAttribute(st, PropertyAttribute.Strength, 10);
                    return str * 150;
                }
            }
            public float VitaePercent => State?.Vitae is Enchantment v ? (float)((1.0 - v.StatModValue) * 100.0) : 0f;
            public int CombatMode => (int)(ModRuntimeBridge.GameClient?.Combat.Mode ?? ACE.Entity.Enum.CombatMode.NonCombat);
            public uint CharacterOptions1 => (uint)(State?.Options1 ?? 0);
            public uint CharacterOptions2 => (uint)(State?.Options2 ?? 0);

            public ModAttributeSnapshot? GetAttribute(int attributeId)
            {
                var st = State;
                var a = st?.GetAttribute((PropertyAttribute)attributeId);
                if (!a.HasValue)
                    return null;
                var total = a.Value.Initial + a.Value.Ranks;
                var eff = (uint)LiveSessionController.GetEffectiveAttribute(st, (PropertyAttribute)attributeId, (int)total);
                return new ModAttributeSnapshot(attributeId, total, eff);
            }

            public ModSkillSnapshot? GetSkill(int skillId)
            {
                var st = State;
                var s = st?.GetSkill((Skill)skillId);
                if (!s.HasValue)
                    return null;
                var total = s.Value.Initial + s.Value.Ranks;
                var eff = LiveSessionController.ComputeEffectiveSkill(st, (Skill)skillId, total);
                return new ModSkillSnapshot(skillId, (int)s.Value.Advancement, total, eff);
            }

            public IReadOnlyList<ModSkillSnapshot> GetSkills()
            {
                var st = State;
                var map = st?.GetSkills();
                if (map == null || map.Count == 0)
                    return Array.Empty<ModSkillSnapshot>();

                var list = new List<ModSkillSnapshot>(map.Count);
                foreach (var kv in map)
                {
                    var total = kv.Value.Initial + kv.Value.Ranks;
                    var eff = LiveSessionController.ComputeEffectiveSkill(st, kv.Key, total);
                    list.Add(new ModSkillSnapshot((int)kv.Key, (int)kv.Value.Advancement, total, eff));
                }
                return list;
            }

            public IReadOnlyList<ModEnchantmentSnapshot> GetEnchantments()
            {
                var client = ModRuntimeBridge.GameClient;
                var timed = State?.GetTimedEnchantments();
                if (timed == null || timed.Length == 0)
                    return Array.Empty<ModEnchantmentSnapshot>();

                var now = client?.ElapsedSeconds ?? 0.0;
                var list = new List<ModEnchantmentSnapshot>(timed.Length);
                for (var i = 0; i < timed.Length; i++)
                {
                    var (e, recv) = timed[i];
                    var elapsed = Math.Max(0.0, now - recv);
                    var remaining = e.Duration < 0 ? -1.0 : Math.Max(0.0, e.Duration - e.StartTime - elapsed);
                    list.Add(new ModEnchantmentSnapshot(
                        e.SpellId,
                        e.Layer,
                        e.Duration,
                        e.StartTime,
                        remaining,
                        (uint)e.SpellCategory,
                        e.PowerLevel,
                        e.CasterId,
                        (uint)e.StatModType,
                        e.StatModKey,
                        e.StatModValue));
                }
                return list;
            }

            public IReadOnlyList<uint> GetKnownSpells() => State?.GetSpells() ?? Array.Empty<uint>();
            public IReadOnlyList<uint> GetSpellBar(int barIndex) => State?.GetSpellBar(barIndex) ?? Array.Empty<uint>();

            public ModFellowshipInfo GetFellowship()
            {
                var fell = ModRuntimeBridge.GameClient?.Social.GetFellowship();
                return fell.HasValue ? ToFellowshipInfo(fell.Value) : new ModFellowshipInfo(false, string.Empty, 0, false, false, false, false, Array.Empty<ModFellowMemberSnapshot>());
            }

            public IReadOnlyList<ModFellowMemberSnapshot> GetFellowshipMembers() => GetFellowship().Members;

            public IReadOnlyList<ModShortcutSnapshot> GetShortcuts()
            {
                var shortcuts = State?.GetShortcuts();
                if (shortcuts == null || shortcuts.Length == 0)
                    return Array.Empty<ModShortcutSnapshot>();

                var list = new List<ModShortcutSnapshot>(shortcuts.Length);
                for (var i = 0; i < shortcuts.Length; i++)
                    list.Add(new ModShortcutSnapshot(shortcuts[i].Index, shortcuts[i].ObjectId, shortcuts[i].SpellId));
                return list;
            }

            public IReadOnlyDictionary<uint, uint> GetDesiredComponents() =>
                State?.GetDesiredComponents() ?? (IReadOnlyDictionary<uint, uint>)new Dictionary<uint, uint>();

            public ModAllegianceSnapshot GetAllegiance()
            {
                var social = ModRuntimeBridge.GameClient?.Social;
                if (social == null)
                    return default;

                var a = social.GetAllegiance();
                var monarch = a.Profile?.Hierarchy.Monarch;
                var monarchId = monarch?.CharacterId ?? 0u;
                var monarchName = monarch?.Name ?? string.Empty;
                var patronId = 0u;
                var patronName = string.Empty;
                var pid = ModRuntimeBridge.GameClient?.Objects.PlayerId ?? 0u;
                var records = a.Profile?.Hierarchy.Records;
                if (records != null && pid != 0)
                {
                    for (var i = 0; i < records.Count; i++)
                        if (records[i].Data.CharacterId == pid && records[i].TreeParentId != 0)
                        {
                            patronId = records[i].TreeParentId;
                            social.TryGetAllegianceMemberName(patronId, out patronName);
                            break;
                        }
                }
                return new ModAllegianceSnapshot(a.Rank, monarchId, monarchName, patronId, patronName ?? string.Empty);
            }

            public int? GetIntProperty(int propertyId) => State?.GetInt((PropertyInt)propertyId);
            public long? GetInt64Property(int propertyId) => State?.GetInt64((PropertyInt64)propertyId);
            public bool? GetBoolProperty(int propertyId) => State?.GetBool((PropertyBool)propertyId);
            public double? GetFloatProperty(int propertyId) => State?.GetFloat((PropertyFloat)propertyId);
            public string GetStringProperty(int propertyId) => State?.GetString((PropertyString)propertyId);
        }

        private sealed class WorldFacade : IWorldApi
        {
            public ModObjectSnapshot GetById(uint objectId)
            {
                var client = ModRuntimeBridge.GameClient;
                return client != null && client.Objects.TryGet(objectId, out var obj) ? ToObjectSnapshot(obj, client) : null;
            }

            public IReadOnlyList<ModObjectSnapshot> GetAllObjects()
            {
                var client = ModRuntimeBridge.GameClient;
                if (client == null)
                    return Array.Empty<ModObjectSnapshot>();

                var raw = client.Objects.ToArray();
                var list = new List<ModObjectSnapshot>(raw.Length);
                for (var i = 0; i < raw.Length; i++)
                    list.Add(ToObjectSnapshot(raw[i], client));
                return list;
            }

            public IReadOnlyList<ModObjectSnapshot> GetLandscapeObjects()
            {
                var client = ModRuntimeBridge.GameClient;
                if (client == null)
                    return Array.Empty<ModObjectSnapshot>();

                var raw = client.Objects.ToArray();
                var list = new List<ModObjectSnapshot>();
                for (var i = 0; i < raw.Length; i++)
                {
                    var o = raw[i];
                    if (o.ContainerId == 0 && o.WielderId == 0)
                        list.Add(ToObjectSnapshot(o, client));
                }
                return list;
            }

            public IReadOnlyList<ModObjectSnapshot> FindByName(string nameSubstring)
            {
                if (string.IsNullOrWhiteSpace(nameSubstring))
                    return Array.Empty<ModObjectSnapshot>();

                var all = GetAllObjects();
                var list = new List<ModObjectSnapshot>();
                for (var i = 0; i < all.Count; i++)
                    if (all[i].Name.Contains(nameSubstring, StringComparison.OrdinalIgnoreCase))
                        list.Add(all[i]);
                return list;
            }

            public IReadOnlyList<ModObjectSnapshot> FindByCategory(ModWorldObjectCategory category)
            {
                var all = GetAllObjects();
                var list = new List<ModObjectSnapshot>();
                for (var i = 0; i < all.Count; i++)
                    if (all[i].Category == category)
                        list.Add(all[i]);
                return list;
            }

            public IReadOnlyList<ModObjectSnapshot> FindByObjectClass(ModObjectClass objectClass)
            {
                var all = GetAllObjects();
                var list = new List<ModObjectSnapshot>();
                for (var i = 0; i < all.Count; i++)
                    if (all[i].ObjectClass == objectClass)
                        list.Add(all[i]);
                return list;
            }

            public bool IsAttackable(uint objectId) => ModRuntimeBridge.GameClient?.Combat.IsAttackable(objectId) ?? false;

            public float GetObjectHeight(uint objectId)
            {
                var client = ModRuntimeBridge.GameClient;
                if (client == null || !client.Objects.TryGet(objectId, out var obj))
                    return 0f;

                var scale = obj.Physics.Scale ?? 1f;
                var setupId = obj.Physics.SetupId ?? 0u;
                if (setupId != 0 && DatManager.PortalDat != null)
                {
                    var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(setupId);
                    if (setup != null && setup.CylSpheres != null && setup.CylSpheres.Count > 0)
                    {
                        var maxTop = 0f;
                        for (var i = 0; i < setup.CylSpheres.Count; i++)
                        {
                            var top = setup.CylSpheres[i].Origin.Z + setup.CylSpheres[i].Height;
                            if (top > maxTop)
                                maxTop = top;
                        }
                        if (maxTop > 0f)
                            return maxTop * scale;
                    }
                    if (setup != null && setup.SelectionSphere.Radius > 0f)
                        return setup.SelectionSphere.Radius * 2f * scale;
                }
                return 1.8f * scale;
            }

            public ModAppraisalData GetCachedAppraisal(uint objectId) => ModRuntimeBridge.GetCachedAppraisal(objectId);

            public bool TryGetMapCoordinates(uint landcell, Vector3 localPosition, out double northSouth, out double eastWest) =>
                WorldGeometry.TryGetMapCoordinates(new WorldPosition(landcell, new WorldFrame(localPosition, Quaternion.Identity)), out northSouth, out eastWest);

            public float GetDistance(Vector3 a, Vector3 b) => Vector3.Distance(a, b);

            public float GetBearingDegrees(Vector3 from, Vector3 to)
            {
                var d = to - from;
                var deg = MathF.Atan2(d.X, d.Y) * (180f / MathF.PI);
                return deg < 0f ? deg + 360f : deg;
            }
        }

        private sealed class InventoryFacade : IInventoryApi
        {
            public uint OpenContainerId => ModRuntimeBridge.OpenGroundContainerId;

            public IReadOnlyList<ModObjectSnapshot> GetInventory()
            {
                var client = ModRuntimeBridge.GameClient;
                if (client == null || client.Objects.PlayerId == 0)
                    return Array.Empty<ModObjectSnapshot>();

                var items = client.Objects.GetContents(client.Objects.PlayerId);
                var result = new List<ModObjectSnapshot>(items.Count);
                for (var i = 0; i < items.Count; i++)
                    result.Add(ToObjectSnapshot(items[i], client));
                return result;
            }

            public IReadOnlyList<ModObjectSnapshot> GetContainerItems(uint containerId)
            {
                var client = ModRuntimeBridge.GameClient;
                if (client == null || containerId == 0)
                    return Array.Empty<ModObjectSnapshot>();

                var items = client.Objects.GetContainerItems(containerId);
                var result = new List<ModObjectSnapshot>(items.Count);
                for (var i = 0; i < items.Count; i++)
                    result.Add(ToObjectSnapshot(items[i], client));
                return result;
            }

            public IReadOnlyList<ModObjectSnapshot> GetEquippedItems()
            {
                var client = ModRuntimeBridge.GameClient;
                if (client == null || client.Objects.PlayerId == 0)
                    return Array.Empty<ModObjectSnapshot>();

                var pid = client.Objects.PlayerId;
                var all = client.Objects.ToArray();
                var list = new List<ModObjectSnapshot>();
                for (var i = 0; i < all.Length; i++)
                    if (all[i].WielderId == pid)
                        list.Add(ToObjectSnapshot(all[i], client));
                return list;
            }

            public IReadOnlyList<ModObjectSnapshot> GetOwnedItems()
            {
                var client = ModRuntimeBridge.GameClient;
                if (client == null || client.Objects.PlayerId == 0)
                    return Array.Empty<ModObjectSnapshot>();

                var pid = client.Objects.PlayerId;
                var all = client.Objects.ToArray();
                var ownedContainers = new HashSet<uint> { pid };
                for (var i = 0; i < all.Length; i++)
                    if (all[i].ContainerId == pid || all[i].WielderId == pid)
                        ownedContainers.Add(all[i].Id);

                var list = new List<ModObjectSnapshot>();
                for (var i = 0; i < all.Length; i++)
                {
                    var o = all[i];
                    if (o.WielderId == pid || ownedContainers.Contains(o.ContainerId))
                        list.Add(ToObjectSnapshot(o, client));
                }
                return list;
            }
        }

        private sealed class VendorFacade : IVendorApi
        {
            public bool IsOpen => ModRuntimeBridge.Hud?.Vendor.IsOpen ?? false;
            public uint VendorId => ModRuntimeBridge.Hud?.Vendor.VendorId ?? 0u;
            public string VendorName => ModRuntimeBridge.Hud?.Vendor.VendorName ?? string.Empty;
            public float BuyRate => ModRuntimeBridge.Hud?.Vendor.BuyRate ?? 0f;
            public float SellRate => ModRuntimeBridge.Hud?.Vendor.SellRate ?? 0f;
            public int MinValue => ModRuntimeBridge.Hud?.Vendor.MinValue ?? -1;
            public int MaxValue => ModRuntimeBridge.Hud?.Vendor.MaxValue ?? -1;
            public uint Categories => (uint)(ModRuntimeBridge.Hud?.Vendor.Categories ?? 0);
            public bool DealsMagic => ModRuntimeBridge.Hud?.Vendor.DealsMagic ?? false;

            public IReadOnlyList<ModVendorItemSnapshot> GetItemsForSale()
            {
                var stock = ModRuntimeBridge.Hud?.Vendor.StockItems;
                if (stock == null || stock.Count == 0)
                    return Array.Empty<ModVendorItemSnapshot>();

                var list = new List<ModVendorItemSnapshot>(stock.Count);
                for (var i = 0; i < stock.Count; i++)
                {
                    var s = stock[i];
                    list.Add(new ModVendorItemSnapshot(s.ObjectId, s.Name ?? string.Empty, s.Icon.IconId, (uint)Math.Max(0, s.UnitValue), (uint)Math.Max(1, s.StackSize)));
                }
                return list;
            }
        }

        private sealed class TradeFacade : ITradeApi
        {
            public bool IsOpen => ModRuntimeBridge.GameClient?.Trade.IsOpen ?? false;
            public uint PartnerId => ModRuntimeBridge.GameClient?.Trade.PartnerId ?? 0u;
            public bool SelfAccepted => ModRuntimeBridge.GameClient?.Trade.HasAccepted ?? false;
            public bool PartnerAccepted => ModRuntimeBridge.GameClient?.Trade.PartnerHasAccepted ?? false;
            public IReadOnlyList<uint> GetSelfOfferItemIds() => ModRuntimeBridge.GameClient?.Trade.GetOwnItems() ?? Array.Empty<uint>();
            public IReadOnlyList<uint> GetPartnerOfferItemIds() => ModRuntimeBridge.GameClient?.Trade.GetPartnerItems() ?? Array.Empty<uint>();
        }

        private sealed class DatFacade : IDatApi
        {
            private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint EnvId, ushort CellStruct), ModEnvCellGeometry> geometryCache =
                new System.Collections.Concurrent.ConcurrentDictionary<(uint, ushort), ModEnvCellGeometry>();

            public bool IsInitialized => DatManager.CellDat != null && DatManager.PortalDat != null;

            public bool IsDungeonLandblock(uint landblockOrCellId)
            {
                if (DatManager.CellDat == null)
                    return false;

                var lb = landblockOrCellId & 0xFFFF0000u;
                var info = DatManager.CellDat.ReadFromDat<LandblockInfo>(lb | 0xFFFEu);
                if (info == null || info.Id == 0 || info.NumCells == 0)
                    return false;

                // Pure dungeon landblocks have EnvCells and no outdoor Buildings (outdoor towns with building interiors have Buildings.Count > 0).
                return info.Buildings == null || info.Buildings.Count == 0;
            }

            public ModLandblockInfo GetLandblockInfo(uint landblockOrCellId)
            {
                if (DatManager.CellDat == null)
                    return null;

                var lb = landblockOrCellId & 0xFFFF0000u;
                var info = DatManager.CellDat.ReadFromDat<LandblockInfo>(lb | 0xFFFEu);
                if (info == null || info.Id == 0)
                    return null;

                var cellIds = new List<uint>((int)info.NumCells);
                for (uint i = 0; i < info.NumCells; i++)
                    cellIds.Add(lb | (0x0100u + i));

                return new ModLandblockInfo
                {
                    LandblockId = lb,
                    NumCells = info.NumCells,
                    IsDungeon = IsDungeonLandblock(lb),
                    CellIds = cellIds
                };
            }

            public ModEnvCellInfo GetEnvCell(uint cellId)
            {
                if (DatManager.CellDat == null)
                    return null;

                var cell = DatManager.CellDat.ReadFromDat<EnvCell>(cellId);
                if (cell == null || cell.Id == 0)
                    return null;

                var q = cell.Position.Orientation;
                var zRotRad = MathF.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
                var lb = cellId & 0xFFFF0000u;
                var portals = new List<uint>(cell.CellPortals?.Count ?? 0);
                if (cell.CellPortals != null)
                    for (var i = 0; i < cell.CellPortals.Count; i++)
                    {
                        var other = cell.CellPortals[i].OtherCellId;
                        if (other != 0xFFFF)
                            portals.Add(lb | other);
                    }

                return new ModEnvCellInfo
                {
                    CellId = cell.Id,
                    EnvironmentId = cell.EnvironmentId,
                    CellStructure = cell.CellStructure,
                    Position = cell.Position.Origin,
                    Rotation = q,
                    ZRotationDegrees = zRotRad * (180f / MathF.PI),
                    SeenOutside = cell.SeenOutside,
                    PortalCellIds = portals
                };
            }

            public IReadOnlyList<ModEnvCellInfo> GetDungeonCells(uint landblockOrCellId)
            {
                var info = GetLandblockInfo(landblockOrCellId);
                if (info == null || info.NumCells == 0)
                    return Array.Empty<ModEnvCellInfo>();

                var list = new List<ModEnvCellInfo>((int)info.NumCells);
                for (var i = 0; i < info.CellIds.Count; i++)
                {
                    var cell = GetEnvCell(info.CellIds[i]);
                    if (cell != null)
                        list.Add(cell);
                }
                return list;
            }

            public ModEnvCellGeometry GetEnvCellGeometry(uint environmentId, ushort cellStructure)
            {
                if (environmentId == 0 || DatManager.PortalDat == null)
                    return null;

                return geometryCache.GetOrAdd((environmentId, cellStructure), static key => ExtractEnvCellGeometry(key.EnvId, key.CellStruct));
            }

            private static ModEnvCellGeometry ExtractEnvCellGeometry(uint environmentId, ushort cellStructure)
            {
                var env = DatManager.PortalDat?.ReadFromDat<ACE.DatLoader.FileTypes.Environment>(environmentId);
                if (env == null || !env.Cells.TryGetValue(cellStructure, out var cs))
                    return null;

                var portalSet = new HashSet<ushort>(cs.Portals);
                var floors = new List<Vector2>();
                var ramps = new List<Vector2>();
                var walls = new List<ModWallSegment2D>();
                var distinctFloorZs = new List<float>();
                float minZ = float.MaxValue;
                float maxZ = float.MinValue;

                foreach (var kv in cs.Polygons)
                {
                    if (portalSet.Contains(kv.Key))
                        continue;

                    var poly = kv.Value;
                    if (poly.VertexIds.Count < 3)
                        continue;

                    var v0 = cs.VertexArray.Vertices[(ushort)poly.VertexIds[0]].Origin;
                    var v1 = cs.VertexArray.Vertices[(ushort)poly.VertexIds[1]].Origin;
                    var v2 = cs.VertexArray.Vertices[(ushort)poly.VertexIds[2]].Origin;
                    var n = Vector3.Cross(v1 - v0, v2 - v0);
                    if (n.LengthSquared() < 1e-6f)
                        continue;
                    n = Vector3.Normalize(n);

                    if (n.Z > 0.92f)
                    {
                        float avgZ = 0f;
                        for (var i = 0; i < poly.VertexIds.Count; i++)
                        {
                            var v = cs.VertexArray.Vertices[(ushort)poly.VertexIds[i]].Origin;
                            avgZ += v.Z;
                            if (v.Z < minZ) minZ = v.Z;
                            if (v.Z > maxZ) maxZ = v.Z;
                        }
                        avgZ /= poly.VertexIds.Count;
                        var seenZ = false;
                        for (var i = 0; i < distinctFloorZs.Count; i++)
                            if (MathF.Abs(distinctFloorZs[i] - avgZ) < 0.08f)
                            {
                                seenZ = true;
                                break;
                            }
                        if (!seenZ)
                            distinctFloorZs.Add(avgZ);

                        var p0 = new Vector2(v0.X, v0.Y);
                        for (var i = 1; i + 1 < poly.VertexIds.Count; i++)
                        {
                            var va = cs.VertexArray.Vertices[(ushort)poly.VertexIds[i]].Origin;
                            var vb = cs.VertexArray.Vertices[(ushort)poly.VertexIds[i + 1]].Origin;
                            floors.Add(p0);
                            floors.Add(new Vector2(va.X, va.Y));
                            floors.Add(new Vector2(vb.X, vb.Y));
                        }
                    }
                    else if (n.Z > 0.22f)
                    {
                        var p0 = new Vector2(v0.X, v0.Y);
                        for (var i = 0; i < poly.VertexIds.Count; i++)
                        {
                            var v = cs.VertexArray.Vertices[(ushort)poly.VertexIds[i]].Origin;
                            if (v.Z < minZ) minZ = v.Z;
                            if (v.Z > maxZ) maxZ = v.Z;
                        }
                        for (var i = 1; i + 1 < poly.VertexIds.Count; i++)
                        {
                            var va = cs.VertexArray.Vertices[(ushort)poly.VertexIds[i]].Origin;
                            var vb = cs.VertexArray.Vertices[(ushort)poly.VertexIds[i + 1]].Origin;
                            ramps.Add(p0);
                            ramps.Add(new Vector2(va.X, va.Y));
                            ramps.Add(new Vector2(vb.X, vb.Y));
                        }
                    }
                    else if (MathF.Abs(n.Z) <= 0.22f)
                    {
                        // Project vertical wall polygon onto its two farthest XY endpoints.
                        Vector2 bestA = default, bestB = default;
                        float bestDistSq = 0f;
                        float polyMinZ = float.MaxValue, polyMaxZ = float.MinValue;
                        for (var i = 0; i < poly.VertexIds.Count; i++)
                        {
                            var vi = cs.VertexArray.Vertices[(ushort)poly.VertexIds[i]].Origin;
                            if (vi.Z < polyMinZ) polyMinZ = vi.Z;
                            if (vi.Z > polyMaxZ) polyMaxZ = vi.Z;
                            var pi = new Vector2(vi.X, vi.Y);
                            for (var j = i + 1; j < poly.VertexIds.Count; j++)
                            {
                                var vj = cs.VertexArray.Vertices[(ushort)poly.VertexIds[j]].Origin;
                                var pj = new Vector2(vj.X, vj.Y);
                                var dsq = Vector2.DistanceSquared(pi, pj);
                                if (dsq > bestDistSq)
                                {
                                    bestDistSq = dsq;
                                    bestA = pi;
                                    bestB = pj;
                                }
                            }
                        }

                        if (bestDistSq < 0.01f)
                            continue;

                        var height = polyMaxZ - polyMinZ;
                        var isStepRiser = height > 0.02f && height <= 0.65f;
                        var onPerimeter =
                            (MathF.Abs(bestA.X) >= 4.75f && MathF.Abs(bestB.X) >= 4.75f && MathF.Sign(bestA.X) == MathF.Sign(bestB.X))
                            || (MathF.Abs(bestA.Y) >= 4.75f && MathF.Abs(bestB.Y) >= 4.75f && MathF.Sign(bestA.Y) == MathF.Sign(bestB.Y));
                        var isInnerWall = !onPerimeter && !isStepRiser;

                        // Deduplicate coincident wall segments within the cell.
                        var dup = false;
                        for (var w = 0; w < walls.Count; w++)
                        {
                            var ex = walls[w];
                            if ((Vector2.DistanceSquared(ex.A, bestA) < 0.01f && Vector2.DistanceSquared(ex.B, bestB) < 0.01f)
                                || (Vector2.DistanceSquared(ex.A, bestB) < 0.01f && Vector2.DistanceSquared(ex.B, bestA) < 0.01f))
                            {
                                dup = true;
                                break;
                            }
                        }
                        if (!dup)
                            walls.Add(new ModWallSegment2D(bestA, bestB, isInnerWall, isStepRiser));
                    }
                }

                // Stepped dungeon staircases have >= 3 distinct flat floor Z elevations spanning > 0.5m.
                var isStairCell = distinctFloorZs.Count >= 3 && maxZ > minZ && (maxZ - minZ) > 0.5f;
                return new ModEnvCellGeometry
                {
                    EnvironmentId = environmentId,
                    CellStructure = cellStructure,
                    FloorTriangles = isStairCell ? Array.Empty<Vector2>() : floors,
                    RampTriangles = ramps,
                    StairTriangles = isStairCell ? floors : Array.Empty<Vector2>(),
                    Walls = walls,
                    MinZ = minZ == float.MaxValue ? 0f : minZ,
                    MaxZ = maxZ == float.MinValue ? 0f : maxZ
                };
            }

            public bool TryReadTextureRgba(uint textureDataId, out int width, out int height, out byte[] rgba)
            {
                width = 0;
                height = 0;
                rgba = null;
                if (textureDataId == 0 || DatManager.PortalDat == null)
                    return false;

                try
                {
                    var tex = TerrainBuilder.ReadTexture(textureDataId);
                    if (tex == null || tex.Id == 0)
                        return false;

                    rgba = TextureDecoder.ToRgba(tex, out width, out height);
                    return width > 0 && height > 0 && rgba != null;
                }
                catch
                {
                    return false;
                }
            }

            public bool TryReadPortalFile(uint fileId, out byte[] data) => TryReadRawDatFile(DatManager.PortalDat, fileId, out data);
            public bool TryReadCellFile(uint fileId, out byte[] data) => TryReadRawDatFile(DatManager.CellDat, fileId, out data);

            private static bool TryReadRawDatFile(DatDatabase db, uint fileId, out byte[] data)
            {
                data = null;
                if (db == null || fileId == 0)
                    return false;

                try
                {
                    var reader = db.GetReaderForFile(fileId);
                    if (reader == null || reader.Buffer == null || reader.Buffer.Length == 0)
                        return false;
                    data = reader.Buffer;
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            public string GetSpellName(uint spellId)
            {
                var table = DatManager.PortalDat?.SpellTable;
                return table != null && table.Spells.TryGetValue(spellId, out var spell) ? spell.Name : string.Empty;
            }

            public ModSpellInfo GetSpellInfo(uint spellId)
            {
                var table = DatManager.PortalDat?.SpellTable;
                return table != null && table.Spells.TryGetValue(spellId, out var s) ? ToSpellInfo(spellId, s) : null;
            }

            public IReadOnlyList<ModSpellInfo> GetAllSpells()
            {
                var table = DatManager.PortalDat?.SpellTable;
                if (table == null || table.Spells.Count == 0)
                    return Array.Empty<ModSpellInfo>();

                var list = new List<ModSpellInfo>(table.Spells.Count);
                foreach (var kv in table.Spells)
                    list.Add(ToSpellInfo(kv.Key, kv.Value));
                return list;
            }

            public ModSpellComponentInfo GetSpellComponent(uint componentId)
            {
                var table = DatManager.PortalDat?.SpellComponentsTable;
                if (table == null || !table.SpellComponents.TryGetValue(componentId, out var c))
                    return null;
                return new ModSpellComponentInfo
                {
                    Id = componentId,
                    Name = c.Name ?? string.Empty,
                    Category = c.Category,
                    IconId = c.Icon,
                    Type = c.Type,
                    Words = c.Text ?? string.Empty
                };
            }

            public string GetSkillName(int skillId)
            {
                var table = DatManager.PortalDat?.SkillTable;
                return table != null && table.SkillBaseHash.TryGetValue((uint)skillId, out var skill) ? skill.Name : ((Skill)skillId).ToString();
            }

            public ModSkillInfo GetSkillInfo(int skillId)
            {
                var table = DatManager.PortalDat?.SkillTable;
                if (table == null || !table.SkillBaseHash.TryGetValue((uint)skillId, out var s))
                    return null;
                return new ModSkillInfo
                {
                    Id = skillId,
                    Name = s.Name ?? string.Empty,
                    Description = s.Description ?? string.Empty,
                    IconId = s.IconId,
                    Category = s.Category,
                    TrainedCost = s.TrainedCost,
                    SpecializedCost = s.SpecializedCost,
                    MinLevel = s.MinLevel,
                    FormulaW = s.Formula.W,
                    FormulaX = s.Formula.X,
                    FormulaY = s.Formula.Y,
                    FormulaZ = s.Formula.Z,
                    Attribute1Id = (int)s.Formula.Attr1,
                    Attribute2Id = (int)s.Formula.Attr2
                };
            }

            public string GetMaterialName(int materialId) =>
                Enum.IsDefined(typeof(MaterialType), (uint)materialId) ? ((MaterialType)materialId).ToString() : string.Empty;

            public string GetSpeciesName(int speciesId) =>
                Enum.IsDefined(typeof(CreatureType), speciesId) ? ((CreatureType)speciesId).ToString() : string.Empty;

            private static ModSpellInfo ToSpellInfo(uint spellId, SpellBase s)
            {
                var bf = (SpellFlags)s.Bitfield;
                var offensive = !bf.HasFlag(SpellFlags.Beneficial)
                    && (bf.HasFlag(SpellFlags.Resistable)
                        || bf.HasFlag(SpellFlags.PKSensitive)
                        || bf.HasFlag(SpellFlags.Projectile)
                        || bf.HasFlag(SpellFlags.NonTrackingProjectile)
                        || bf.HasFlag(SpellFlags.DamageOverTime)
                        || s.MetaSpellType is SpellType.Projectile or SpellType.LifeProjectile);
                return new ModSpellInfo
                {
                    Id = spellId,
                    Name = s.Name ?? string.Empty,
                    Description = s.Desc ?? string.Empty,
                    School = (int)s.School,
                    IconId = s.Icon,
                    Category = (uint)s.Category,
                    Bitfield = s.Bitfield,
                    BaseMana = s.BaseMana,
                    ManaMod = s.ManaMod,
                    BaseRangeConstant = s.BaseRangeConstant,
                    BaseRangeMod = s.BaseRangeMod,
                    Power = s.Power,
                    Duration = s.Duration,
                    MetaSpellType = (int)s.MetaSpellType,
                    TargetMask = s.NonComponentTargetType,
                    IsOffensive = offensive,
                    IsDebuff = !bf.HasFlag(SpellFlags.Beneficial) && s.MetaSpellType is SpellType.Enchantment or SpellType.FellowEnchantment,
                    IsFastWindup = bf.HasFlag(SpellFlags.FastCast),
                    IsIrresistible = !bf.HasFlag(SpellFlags.Resistable),
                    IsUntargetted = bf.HasFlag(SpellFlags.SelfTargeted),
                    IsFellowship = bf.HasFlag(SpellFlags.FellowshipSpell) || s.MetaSpellType == SpellType.FellowEnchantment,
                    ComponentIds = s.Formula != null ? new List<uint>(s.Formula) : Array.Empty<uint>()
                };
            }
        }

        private sealed class GameEventsFacade : IGameEventsApi
        {
            private readonly ModContext ctx;
            public GameEventsFacade(ModContext ctx) => this.ctx = ctx;

            private IDisposable Track(IDisposable token) { ctx.TrackDisposable(token); return token; }

            public IDisposable OnLoginComplete(Action handler) => Track(ModRuntimeBridge.AddLoginComplete(ctx.Container, handler));
            public IDisposable OnLogoff(Action handler) => Track(ModRuntimeBridge.AddLogoff(ctx.Container, handler));
            public IDisposable OnPortalModeChanged(Action<bool> handler) => Track(ModRuntimeBridge.AddPortalModeChanged(ctx.Container, handler));
            public IDisposable OnSelectionChanged(Action<uint> handler) => Track(ModRuntimeBridge.AddSelectionChanged(ctx.Container, handler));
            public IDisposable OnObjectCreated(Action<ModObjectSnapshot> handler) => Track(ModRuntimeBridge.AddObjectCreated(ctx.Container, handler));
            public IDisposable OnObjectChanged(Action<ModObjectSnapshot> handler) => Track(ModRuntimeBridge.AddObjectChanged(ctx.Container, handler));
            public IDisposable OnItemMoved(Action<ModObjectSnapshot> handler) => Track(ModRuntimeBridge.AddItemMoved(ctx.Container, handler));
            public IDisposable OnObjectDeleted(Action<uint> handler) => Track(ModRuntimeBridge.AddObjectDeleted(ctx.Container, handler));
            public IDisposable OnObjectIdentified(Action<ModAppraisalData> handler) => Track(ModRuntimeBridge.AddObjectIdentified(ctx.Container, handler));
            public IDisposable OnContainerOpened(Action<uint> handler) => Track(ModRuntimeBridge.AddContainerOpened(ctx.Container, handler));
            public IDisposable OnContainerClosed(Action<uint> handler) => Track(ModRuntimeBridge.AddContainerClosed(ctx.Container, handler));
            public IDisposable OnVendorOpened(Action<uint> handler) => Track(ModRuntimeBridge.AddVendorOpened(ctx.Container, handler));
            public IDisposable OnVendorClosed(Action<uint> handler) => Track(ModRuntimeBridge.AddVendorClosed(ctx.Container, handler));
            public IDisposable OnTradeOpened(Action<uint> handler) => Track(ModRuntimeBridge.AddTradeOpened(ctx.Container, handler));
            public IDisposable OnTradeClosed(Action<uint> handler) => Track(ModRuntimeBridge.AddTradeClosed(ctx.Container, handler));
            public IDisposable OnTradeItemAdded(Action<ModTradeItemAddedEvent> handler) => Track(ModRuntimeBridge.AddTradeItemAdded(ctx.Container, handler));
            public IDisposable OnTradeAccepted(Action<uint> handler) => Track(ModRuntimeBridge.AddTradeAccepted(ctx.Container, handler));
            public IDisposable OnSpellCast(Action<uint, uint> handler) => Track(ModRuntimeBridge.AddSpellCast(ctx.Container, handler));
            public IDisposable OnCombatHit(Action<ModCombatHitEvent> handler) => Track(ModRuntimeBridge.AddCombatHit(ctx.Container, handler));
            public IDisposable OnAttackDone(Action handler) => Track(ModRuntimeBridge.AddAttackDone(ctx.Container, handler));
            public IDisposable OnVitalChanged(Action<ModVitalChangeEvent> handler) => Track(ModRuntimeBridge.AddVitalChanged(ctx.Container, handler));
            public IDisposable OnExperienceChanged(Action<ModExperienceChangeEvent> handler) => Track(ModRuntimeBridge.AddExperienceChanged(ctx.Container, handler));
            public IDisposable OnFellowshipChanged(Action<ModFellowshipInfo> handler) => Track(ModRuntimeBridge.AddFellowshipChanged(ctx.Container, handler));
            public IDisposable OnPlayerDeath(Action<string> handler) => Track(ModRuntimeBridge.AddPlayerDeath(ctx.Container, handler));
            public IDisposable OnViewportResized(Action<int, int> handler) => Track(ModRuntimeBridge.AddViewportResized(ctx.Container, handler));
        }

        private sealed class NetworkFacade : INetworkApi
        {
            private readonly ModContext ctx;
            public NetworkFacade(ModContext ctx) => this.ctx = ctx;

            public IDisposable OnInboundMessage(Action<ModNetworkMessageEvent> handler)
            {
                var token = ModRuntimeBridge.AddInboundMessage(ctx.Container, handler);
                ctx.TrackDisposable(token);
                return token;
            }

            public IDisposable OnGameEvent(uint gameEventId, Action<ModNetworkMessageEvent> handler)
            {
                var token = ModRuntimeBridge.AddGameEvent(ctx.Container, gameEventId, handler);
                ctx.TrackDisposable(token);
                return token;
            }

            public IDisposable OnOutboundAction(Action<ModOutboundActionEvent> handler)
            {
                var token = ModRuntimeBridge.AddOutboundAction(ctx.Container, handler);
                ctx.TrackDisposable(token);
                return token;
            }
        }

        private sealed class ChatFacade : IChatApi
        {
            private readonly ModContext ctx;
            public ChatFacade(ModContext ctx) => this.ctx = ctx;

            public void AddChatText(string text, int channel = 0, ModColor? colorOverride = null)
            {
                UiColor? color = colorOverride.HasValue ? ModCanvas2DAdapter.ToUiColor(colorOverride.Value) : null;
                ModRuntimeBridge.Hud?.AddChatMessage(text, color, (ChatMessageType)channel);
            }

            public void SendChat(ModChatChannel channel, string text, string targetName = null)
            {
                var chat = ModRuntimeBridge.GameClient?.Chat;
                if (chat == null || string.IsNullOrEmpty(text))
                    return;

                switch (channel)
                {
                    case ModChatChannel.Say: chat.Say(text); break;
                    case ModChatChannel.Tell:
                        if (!string.IsNullOrWhiteSpace(targetName))
                            chat.Tell(targetName, text);
                        break;
                    case ModChatChannel.Fellowship: chat.SendToChannel(Channel.Fellow, text); break;
                    case ModChatChannel.Allegiance: chat.SendToRoom(ChatType.Allegiance, text); break;
                    case ModChatChannel.General: chat.SendToRoom(ChatType.General, text); break;
                    case ModChatChannel.Trade: chat.SendToRoom(ChatType.Trade, text); break;
                    case ModChatChannel.Lfg: chat.SendToRoom(ChatType.LFG, text); break;
                    case ModChatChannel.Roleplay: chat.SendToRoom(ChatType.Roleplay, text); break;
                }
            }

            public void InvokeCommand(string text) => ModRuntimeBridge.InvokeCommand(text);

            public IDisposable RegisterCommand(string command, Func<string[], bool> handler) => ctx.RegisterCommand(command, handler);

            public IDisposable OnChatMessageReceiving(Action<ModChatMessageEvent> handler)
            {
                var token = ModRuntimeBridge.AddChatReceiving(ctx.Container, handler);
                ctx.TrackDisposable(token);
                return token;
            }

            public IDisposable OnStatusTextReceiving(Action<ModStatusTextEvent> handler)
            {
                var token = ModRuntimeBridge.AddStatusTextReceiving(ctx.Container, handler);
                ctx.TrackDisposable(token);
                return token;
            }

            public IDisposable OnCommandSending(Action<ModChatCommandEvent> handler)
            {
                var token = ModRuntimeBridge.AddCommandSending(ctx.Container, handler);
                ctx.TrackDisposable(token);
                return token;
            }

            public IDisposable OnChatLinkClicked(Action<ModChatLinkEvent> handler)
            {
                var token = ModRuntimeBridge.AddChatLinkClicked(ctx.Container, handler);
                ctx.TrackDisposable(token);
                return token;
            }
        }

        private sealed class ActionFacade : IActionApi
        {
            private static MotionCommand ToMotionCommand(ModMovementCommand cmd) => cmd switch
            {
                ModMovementCommand.Forward => MotionCommand.WalkForward,
                ModMovementCommand.Backward => MotionCommand.WalkBackwards,
                ModMovementCommand.TurnLeft => MotionCommand.TurnLeft,
                ModMovementCommand.TurnRight => MotionCommand.TurnRight,
                ModMovementCommand.StrafeLeft => MotionCommand.SideStepLeft,
                ModMovementCommand.StrafeRight => MotionCommand.SideStepRight,
                _ => MotionCommand.WalkForward
            };

            public void FaceHeading(float headingDegrees) => ModRuntimeBridge.GameClient?.Motion.TurnTo(headingDegrees);
            public void FaceObject(uint objectId) => ModRuntimeBridge.GameClient?.Motion.Face(objectId);
            public void SetAutorun(bool enabled) => ModRuntimeBridge.SetAutorun(enabled);
            public void StartMovement(ModMovementCommand command) => ModRuntimeBridge.GameClient?.Motion.Start(ToMotionCommand(command));
            public void StopMovement(ModMovementCommand command) => ModRuntimeBridge.GameClient?.Motion.Stop(ToMotionCommand(command));
            public void StopAllMovement() => ModRuntimeBridge.GameClient?.Motion.StopAll();
            public void SetRunMode(bool run) => ModRuntimeBridge.GameClient?.Motion.Run(run);
            public void Jump(float power = 1f) => ModRuntimeBridge.GameClient?.Motion.Jump(Math.Clamp(power, 0f, 1f));
            public void SelectObject(uint objectId) => ModRuntimeBridge.SelectObject(objectId);
            public void RequestIdentify(uint objectId) { _ = ModRuntimeBridge.GameClient?.AppraiseAsync(objectId); }
            public void QueueIdentify(uint objectId) => ModRuntimeBridge.QueueIdentify(objectId);
            public void UseItem(uint objectId) { _ = ModRuntimeBridge.GameClient?.ItemUse.UseAsync(objectId); }
            public void ApplyItem(uint sourceItemId, uint targetObjectId) { _ = ModRuntimeBridge.GameClient?.ItemUse.UseAsync(sourceItemId, targetObjectId); }
            public void MoveItem(uint itemId, uint containerId, uint slot = 0) { _ = ModRuntimeBridge.GameClient?.Inventory.PutInContainerAsync(itemId, containerId, slot); }
            public void SplitStack(uint stackId, uint containerId, uint slot, int amount) { _ = ModRuntimeBridge.GameClient?.Inventory.SplitToContainerAsync(stackId, containerId, slot, amount); }
            public void DropItem(uint itemId) { _ = ModRuntimeBridge.GameClient?.Inventory.DropAsync(itemId); }
            public void EquipItem(uint itemId) { _ = ModRuntimeBridge.GameClient?.Inventory.EquipAsync(itemId); }
            public void UnequipItem(uint itemId) { _ = ModRuntimeBridge.GameClient?.Inventory.UnequipAsync(itemId); }
            public void GiveItem(uint targetId, uint itemId, int amount = 1) { _ = ModRuntimeBridge.GameClient?.Inventory.GiveAsync(targetId, itemId, amount); }
            public void SalvageItems(uint toolId, IReadOnlyList<uint> itemIds) => ModRuntimeBridge.GameClient?.CreateTinkeringTool(toolId, itemIds);
            public void CloseContainer(uint containerId) => ModRuntimeBridge.RequestCloseContainer(containerId);
            public void CastSpell(uint spellId, uint targetId = 0) => ModRuntimeBridge.GameClient?.Combat.CastSpell(spellId, targetId);
            public void SetCombatMode(int combatMode) => ModRuntimeBridge.GameClient?.Combat.SetMode((CombatMode)combatMode);
            public void MeleeAttack(uint targetId, ModAttackHeight height = ModAttackHeight.Medium, float power = 0.5f) { _ = ModRuntimeBridge.GameClient?.Combat.AttackAsync(targetId, (AttackHeight)height, Math.Clamp(power, 0f, 1f)); }
            public void MissileAttack(uint targetId, ModAttackHeight height = ModAttackHeight.Medium, float accuracy = 0.5f) { _ = ModRuntimeBridge.GameClient?.Combat.FireMissileAsync(targetId, (AttackHeight)height, Math.Clamp(accuracy, 0f, 1f)); }
            public void CancelAttack() => ModRuntimeBridge.GameClient?.Combat.CancelAttack();
            public void AddSpellBarEntry(uint spellId, uint slotIndex, uint barIndex) => ModRuntimeBridge.GameClient?.AddSpellFavorite(spellId, slotIndex, barIndex);
            public void RemoveSpellBarEntry(uint spellId, uint barIndex) => ModRuntimeBridge.GameClient?.RemoveSpellFavorite(spellId, barIndex);

            public void VendorBuy(uint vendorId, IReadOnlyList<(uint ObjectId, uint Amount)> items, uint alternateCurrencyId = 0)
            {
                if (items == null || items.Count == 0 || ModRuntimeBridge.GameClient == null)
                    return;

                var profiles = new List<ItemProfile>(items.Count);
                for (var i = 0; i < items.Count; i++)
                    profiles.Add(new ItemProfile { ObjectId = items[i].ObjectId, Amount = (int)items[i].Amount });
                ModRuntimeBridge.GameClient.BuyFromVendor(vendorId, profiles, alternateCurrencyId);
            }

            public void VendorSell(uint vendorId, IReadOnlyList<(uint ObjectId, uint Amount)> items)
            {
                if (items == null || items.Count == 0 || ModRuntimeBridge.GameClient == null)
                    return;

                var profiles = new List<ItemProfile>(items.Count);
                for (var i = 0; i < items.Count; i++)
                    profiles.Add(new ItemProfile { ObjectId = items[i].ObjectId, Amount = (int)items[i].Amount });
                ModRuntimeBridge.GameClient.SellToVendor(vendorId, profiles);
            }

            public void TradeAddItem(uint objectId, uint slot = 0) => ModRuntimeBridge.GameClient?.Trade.AddItem(objectId, slot);
            public void TradeAccept() => ModRuntimeBridge.GameClient?.Trade.Accept();
            public void TradeDecline() => ModRuntimeBridge.GameClient?.Trade.Decline();
            public void TradeReset() => ModRuntimeBridge.GameClient?.Trade.ResetTrade();
            public void TradeClose() => ModRuntimeBridge.GameClient?.Trade.Close();
            public void RaiseAttribute(int attributeId, uint experience) => ModRuntimeBridge.GameClient?.RaiseAttribute((PropertyAttribute)attributeId, experience);
            public void RaiseVital(int vitalId, uint experience) => ModRuntimeBridge.GameClient?.RaiseVital((PropertyAttribute2nd)vitalId, experience);
            public void RaiseSkill(int skillId, uint experience) => ModRuntimeBridge.GameClient?.RaiseSkill((Skill)skillId, experience);
            public void TrainSkill(int skillId, int credits) => ModRuntimeBridge.GameClient?.TrainSkill((Skill)skillId, credits);
            public void SetInscription(uint objectId, string text) => ModRuntimeBridge.GameClient?.SetInscription(objectId, text);
            public void SetDesiredComponentLevel(uint componentClassId, uint amount) => ModRuntimeBridge.GameClient?.SetDesiredComponentLevel(componentClassId, amount);
            public void CreateFellowship(string name, bool shareXp = true) => ModRuntimeBridge.GameClient?.CreateFellowship(name, shareXp);
            public void RecruitFellow(uint playerId) => ModRuntimeBridge.GameClient?.RecruitFellow(playerId);
            public void DismissFellow(uint playerId) => ModRuntimeBridge.GameClient?.DismissFellow(playerId);
            public void QuitFellowship(bool disband = false) => ModRuntimeBridge.GameClient?.QuitFellowship(disband);
            public void SetFellowshipOpen(bool open) => ModRuntimeBridge.GameClient?.SetFellowshipOpen(open);
            public void AssignFellowshipLeader(uint playerId) => ModRuntimeBridge.GameClient?.AssignFellowshipLeader(playerId);
            public void SetCharacterOption(int optionId, bool value) => ModRuntimeBridge.GameClient?.SetCharacterOption((CharacterOption)optionId, value);
            public void Logoff() => ModRuntimeBridge.RequestLogoff();
            public void EnterWorld(uint characterId) => ModRuntimeBridge.RequestEnterWorld(characterId);
            public void TeleToHouse() => ModRuntimeBridge.GameClient?.TeleToHouse();
            public void TeleToMansion() => ModRuntimeBridge.GameClient?.TeleToMansion();
            public void RequestBookData(uint bookId) => ModRuntimeBridge.GameClient?.RequestBookData(bookId);
            public void RequestBookPage(uint bookId, int pageIndex) => ModRuntimeBridge.GameClient?.RequestBookPage(bookId, pageIndex);
            public string GetClipboardText() => ModRuntimeBridge.WindowContext?.GetClipboardText() ?? string.Empty;
            public void SetClipboardText(string text) => ModRuntimeBridge.WindowContext?.SetClipboardText(text);
        }

        private sealed class AudioFacade : IAudioApi
        {
            public void PlayDatSound(uint waveId, float volume = 1f) =>
                ModRuntimeBridge.WindowContext?.PlaySoundWave(waveId, Math.Clamp(volume, 0f, 1f));

            public int PlayDatSoundHandle(uint waveId, float volume = 1f) =>
                ModRuntimeBridge.WindowContext?.PlayUiWaveHandle(waveId, Math.Clamp(volume, 0f, 1f)) ?? -1;

            public int PlayWavFile(string filePath, float volume = 1f)
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || ModRuntimeBridge.WindowContext == null)
                    return -1;

                try
                {
                    var bytes = File.ReadAllBytes(filePath);
                    if (!TryParseWavPcm(bytes, out var fmt, out var channels, out var sampleRate, out var bits, out var pcm))
                        return -1;
                    return ModRuntimeBridge.WindowContext.PlayRawAudio(pcm, fmt, channels, sampleRate, bits, Math.Clamp(volume, 0f, 1f));
                }
                catch
                {
                    return -1;
                }
            }

            public void StopVoice(int voiceHandle)
            {
                if (voiceHandle >= 0)
                    ModRuntimeBridge.WindowContext?.StopAudioVoice(voiceHandle);
            }
        }

        internal static bool TryParseWavPcm(ReadOnlySpan<byte> wav, out ushort formatTag, out ushort channels, out int sampleRate, out ushort bitsPerSample, out byte[] pcmData)
        {
            formatTag = 0;
            channels = 0;
            sampleRate = 0;
            bitsPerSample = 0;
            pcmData = null;

            if (wav.Length < 44
                || wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F'
                || wav[8] != 'W' || wav[9] != 'A' || wav[10] != 'V' || wav[11] != 'E')
                return false;

            var hasFmt = false;
            var pos = 12;
            while (pos + 8 <= wav.Length)
            {
                var id = BinaryPrimitives.ReadUInt32LittleEndian(wav.Slice(pos, 4));
                var size = BinaryPrimitives.ReadInt32LittleEndian(wav.Slice(pos + 4, 4));
                pos += 8;
                if (size < 0 || pos + size > wav.Length)
                    break;

                if (id == 0x20746D66u && size >= 16) // "fmt "
                {
                    formatTag = BinaryPrimitives.ReadUInt16LittleEndian(wav.Slice(pos, 2));
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(wav.Slice(pos + 2, 2));
                    sampleRate = BinaryPrimitives.ReadInt32LittleEndian(wav.Slice(pos + 4, 4));
                    bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wav.Slice(pos + 14, 2));
                    hasFmt = channels > 0 && sampleRate > 0 && bitsPerSample > 0;
                }
                else if (id == 0x61746164u && size > 0) // "data"
                    pcmData = wav.Slice(pos, size).ToArray();

                pos += size + (size & 1);
            }
            return hasFmt && pcmData != null;
        }

        private sealed class HotkeyFacade : IHotkeyApi
        {
            private readonly ModContext ctx;
            public HotkeyFacade(ModContext ctx) => this.ctx = ctx;

            public IDisposable Register(string name, string keyName, ModKeyModifiers modifiers, Action handler, bool allowInPregame = false)
            {
                var token = ModRuntimeBridge.RegisterHotkey(ctx.Container, name, keyName, modifiers, handler, allowInPregame);
                ctx.TrackDisposable(token);
                return token;
            }

            public IReadOnlyList<(string ModId, string Name, string KeyName, ModKeyModifiers Modifiers)> GetRegisteredHotkeys() =>
                ModRuntimeBridge.GetRegisteredHotkeys();
        }

        private sealed class UiLayoutFacade : IUiLayoutApi
        {
            public ModRect GetViewportRect() => ModRuntimeBridge.WindowContext != null
                ? new ModRect(0, 0, ModRuntimeBridge.WindowContext.ViewportSize.Width, ModRuntimeBridge.WindowContext.ViewportSize.Height)
                : default;

            public ModRect? GetRetailElementBounds(uint elementId)
            {
                var el = ModRuntimeBridge.Hud?.FindElement(elementId);
                return el != null ? ModCanvas2DAdapter.ToModRect(el.Bounds) : null;
            }

            public bool IsRetailElementVisible(uint elementId)
            {
                var el = ModRuntimeBridge.Hud?.FindElement(elementId);
                return el != null && el.Visible;
            }

            public void SetWindowTitle(string title) => ModRuntimeBridge.WindowContext?.SetWindowTitle(title);
        }

        private sealed class TextureFacade : ITextureApi
        {
            private readonly ModContext ctx;
            public TextureFacade(ModContext ctx) => this.ctx = ctx;

            public (int Width, int Height) GetDatTextureSize(uint textureDataId) =>
                ModRuntimeBridge.WindowContext?.GetUiTextureSize(textureDataId) ?? (0, 0);

            public ModTextureHandle CreateRgbaTexture(int width, int height, byte[] rgba)
            {
                if (width <= 0 || height <= 0 || rgba == null || rgba.Length < width * height * 4)
                    return new ModTextureHandle(0u, 0, 0, null);

                var wctx = ModRuntimeBridge.WindowContext;
                var id = wctx != null ? wctx.UploadDynamicTexture(0u, width, height, rgba) : 0u;
                ModTextureHandle handle = null;
                handle = new ModTextureHandle(id, width, height, texId =>
                {
                    ModRuntimeBridge.RemovePendingTexture(handle);
                    if (texId != 0)
                        ModRuntimeBridge.WindowContext?.ReleaseDynamicTexture(texId);
                });
                if (id == 0)
                    ModRuntimeBridge.EnqueueOrUpdatePendingTexture(handle, width, height, rgba);
                ctx.TrackDisposable(handle);
                return handle;
            }

            public void UpdateRgbaTexture(ModTextureHandle handle, int width, int height, byte[] rgba)
            {
                if (handle == null || handle.IsDisposed)
                    return;

                var wctx = ModRuntimeBridge.WindowContext;
                if (wctx == null)
                {
                    ModRuntimeBridge.EnqueueOrUpdatePendingTexture(handle, width, height, rgba);
                    return;
                }

                var id = wctx.UploadDynamicTexture(handle.TextureId, width, height, rgba);
                handle.UpdateMeta(id, width, height);
            }

            public bool TryDecodePngRgba(byte[] pngBytes, out int width, out int height, out byte[] rgba) =>
                TextureDecoder.TryDecodeImageRgba(pngBytes, out width, out height, out rgba);

            public ModTextureHandle CreateTextureFromPng(byte[] pngBytes)
            {
                if (!TryDecodePngRgba(pngBytes, out var w, out var h, out var rgba))
                    return null;
                return CreateRgbaTexture(w, h, rgba);
            }

            public ModRenderTargetHandle CreateRenderTarget(int width, int height)
            {
                var wctx = ModRuntimeBridge.WindowContext;
                var id = wctx != null ? wctx.CreateRenderTarget(width, height) : 0u;
                var handle = new ModRenderTargetHandle(id, width, height, texId => ModRuntimeBridge.WindowContext?.ReleaseDynamicTexture(texId));
                ctx.TrackDisposable(handle);
                return handle;
            }

            public void RenderToTarget(ModRenderTargetHandle target, Action<IModCanvas2D> draw, ModColor? clearColor = null)
            {
                var wctx = ModRuntimeBridge.WindowContext;
                if (wctx == null || target == null || !target.IsValid || draw == null)
                    return;

                var list = new UiDrawList();
                var bounds = new UiRect(0, 0, target.Width, target.Height);
                var canvas = new ModCanvas2DAdapter(list, bounds, bounds, fontId => ModRuntimeBridge.ResolveFont(fontId));
                draw(canvas);
                UiColor? clear = clearColor.HasValue ? ModCanvas2DAdapter.ToUiColor(clearColor.Value) : null;
                wctx.RenderToTarget(target.TextureId, list, clear);
            }
        }

        private sealed class WorldOverlayFacade : IWorldOverlayApi
        {
            private readonly ModContext ctx;
            public WorldOverlayFacade(ModContext ctx) => this.ctx = ctx;

            public Vector3 CameraPosition => ModRuntimeBridge.WindowContext?.CameraPosition ?? Vector3.Zero;
            public Matrix4x4 ViewMatrix => ModRuntimeBridge.WindowContext?.ViewMatrix ?? Matrix4x4.Identity;
            public Matrix4x4 ProjectionMatrix => ModRuntimeBridge.WindowContext?.ProjectionMatrix ?? Matrix4x4.Identity;

            public bool TryWorldToScreen(Vector3 worldPosition, out Vector2 screenPosition, out float ndcDepth)
            {
                var wctx = ModRuntimeBridge.WindowContext;
                if (wctx != null)
                    return wctx.TryProjectWorldToScreen(worldPosition, out screenPosition, out ndcDepth);

                screenPosition = default;
                ndcDepth = 0f;
                return false;
            }

            public IDisposable OnRender3D(Action<IWorldOverlayDraw> handler)
            {
                var token = ModRuntimeBridge.AddWorldOverlayRender(ctx.Container, handler);
                ctx.TrackDisposable(token);
                return token;
            }
        }

        private sealed class ModUiFacade : IModUiApi
        {
            private readonly ModContext ctx;
            public ModUiFacade(ModContext ctx) => this.ctx = ctx;

            public IModWindow CreateWindow(ModWindowOptions options)
            {
                var win = ModManager.UiHost.CreateWindow(ctx.Manifest.EffectiveId, options);
                ctx.TrackDisposable(win);
                return win;
            }

            public IModHudOverlay CreateHudOverlay(ModHudOverlayOptions options)
            {
                var ov = ModManager.UiHost.CreateHudOverlay(ctx.Manifest.EffectiveId, options);
                ctx.TrackDisposable(ov);
                return ov;
            }

            public void ShowContextMenu(int screenX, int screenY, IReadOnlyList<ModContextMenuItem> items) =>
                ModManager.UiHost.ShowContextMenu(screenX, screenY, items);

            public IDisposable RegisterSettingsObject(object settingsInstance, Action onChanged = null)
            {
                var token = ModManager.UiHost.RegisterSettingsHost(
                    ctx.Manifest.EffectiveId,
                    ctx.Manifest.DisplayName,
                    () => ModSettingsUiBuilder.Build(settingsInstance, onChanged));
                ctx.TrackDisposable(token);
                return token;
            }

            public IDisposable RegisterCustomSettingsPanel(Func<ModControl> createView)
            {
                var token = ModManager.UiHost.RegisterSettingsHost(ctx.Manifest.EffectiveId, ctx.Manifest.DisplayName, createView);
                ctx.TrackDisposable(token);
                return token;
            }

            public IReadOnlyList<ModSettingsHostInfo> GetRegisteredSettingsHosts() =>
                ModManager.UiHost.GetRegisteredSettingsHosts();

            public void ResetAllWindowPositions() => ModManager.UiHost.ResetAllWindowPositions();
        }

        private sealed class ModBarFacade : IModBarService
        {
            private readonly ModContext ctx;
            public ModBarFacade(ModContext ctx) => this.ctx = ctx;

            public ModBarOrientation Orientation
            {
                get => ModManager.UiHost.BarOrientation;
                set => ModManager.UiHost.BarOrientation = value;
            }

            public ModBarGroupingMode GroupingMode
            {
                get => ModManager.UiHost.BarGrouping;
                set => ModManager.UiHost.BarGrouping = value;
            }

            public float Opacity
            {
                get => ModManager.UiHost.BarOpacity;
                set => ModManager.UiHost.BarOpacity = value;
            }

            public (int X, int Y) BarPosition
            {
                get => ModManager.UiHost.BarPosition;
                set => ModManager.UiHost.BarPosition = value;
            }

            public IModBarEntry RegisterEntry(ModBarEntryOptions options)
            {
                var entry = ModManager.UiHost.RegisterBarEntry(ctx.Manifest.EffectiveId, options);
                ctx.TrackDisposable(entry);
                return entry;
            }

            public IReadOnlyList<IModBarEntry> GetEntries() => ModManager.UiHost.GetBarEntries();
            public void SetEntryPinned(string modId, string entryId, bool pinned) => ModManager.UiHost.SetEntryPinned(modId, entryId, pinned);
            public void ResetBarPosition() => ModManager.UiHost.ResetBarPosition();
        }
    }
}
