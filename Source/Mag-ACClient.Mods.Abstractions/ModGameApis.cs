using System;
using System.Collections.Generic;
using System.Numerics;

namespace Mag_ACClient.Mods
{
    public enum ModWorldObjectCategory
    {
        Unknown,
        Self,
        Player,
        Monster,
        Npc,
        Portal,
        MyCorpse,
        OtherCorpse,
        Container,
        Door,
        Vendor,
        Item
    }

    public sealed class ModObjectSnapshot
    {
        public uint Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public uint WeenieClassId { get; init; }
        public ModWorldObjectCategory Category { get; init; }
        public ModObjectClass ObjectClass { get; init; }
        public uint IconId { get; init; }
        public uint IconOverlayId { get; init; }
        public uint IconUnderlayId { get; init; }
        public uint Landcell { get; init; }
        public Vector3 WorldPosition { get; init; }
        public Vector3 LocalPosition { get; init; }
        public Quaternion Orientation { get; init; } = Quaternion.Identity;
        public Vector3 Velocity { get; init; }
        public float HeadingDegrees { get; init; }
        public float ObjectScale { get; init; } = 1f;
        public uint ContainerId { get; init; }
        public uint WielderId { get; init; }
        public uint WieldLocation { get; init; }
        public uint StackSize { get; init; }
        public uint MaxStackSize { get; init; }
        public uint Value { get; init; }
        public int Burden { get; init; }
        public float Workmanship { get; init; }
        public int Material { get; init; }
        public int UsesLeft { get; init; }
        public int MaxUses { get; init; }
        public uint PhysicsState { get; init; }
        public bool HasIdData { get; init; }
        public bool IsAttackable { get; init; }
        public bool IsIndoors => (Landcell & 0xFFFFu) >= 0x0100u;
    }

    public sealed class ModAppraisalData
    {
        public uint ObjectId { get; init; }
        public IReadOnlyDictionary<int, int> IntValues { get; init; } = new Dictionary<int, int>();
        public IReadOnlyDictionary<int, long> Int64Values { get; init; } = new Dictionary<int, long>();
        public IReadOnlyDictionary<int, bool> BoolValues { get; init; } = new Dictionary<int, bool>();
        public IReadOnlyDictionary<int, double> FloatValues { get; init; } = new Dictionary<int, double>();
        public IReadOnlyDictionary<int, string> StringValues { get; init; } = new Dictionary<int, string>();
        public IReadOnlyDictionary<int, uint> DataIdValues { get; init; } = new Dictionary<int, uint>();
        public IReadOnlyList<uint> SpellIds { get; init; } = Array.Empty<uint>();
        public DateTime IdentifiedAtUtc { get; init; }
    }

    public readonly record struct ModVitalSnapshot(uint Current, uint Max, uint Base);
    public readonly record struct ModAttributeSnapshot(int AttributeId, uint Base, uint Effective);
    public readonly record struct ModSkillSnapshot(int SkillId, int TrainingLevel, uint Base, uint Effective);
    /// <param name="StartTimeSeconds">When the spell started, on the client's clock.</param>
    public readonly record struct ModEnchantmentSnapshot(
        uint SpellId,
        ushort Layer,
        double DurationSeconds,
        double StartTimeSeconds,
        double RemainingSeconds,
        uint SpellCategory = 0,
        uint PowerLevel = 0,
        uint CasterId = 0,
        uint StatModType = 0,
        uint StatModKey = 0,
        float StatModValue = 0f);
    public readonly record struct ModFellowMemberSnapshot(uint Id, string Name, uint Level, uint CurrentHealth, uint MaxHealth, uint CurrentStamina, uint MaxStamina, uint CurrentMana, uint MaxMana, bool ShareLoot);
    public readonly record struct ModFellowshipInfo(bool InFellowship, string Name, uint LeaderId, bool ShareExperience, bool EvenShare, bool IsOpen, bool IsLocked, IReadOnlyList<ModFellowMemberSnapshot> Members);
    public readonly record struct ModShortcutSnapshot(uint Index, uint ObjectId, uint SpellId);
    public readonly record struct ModAllegianceSnapshot(uint Rank, uint MonarchId, string MonarchName, uint PatronId, string PatronName);
    public readonly record struct ModVendorItemSnapshot(uint ObjectId, string Name, uint IconId, uint Value, uint StackSize);
    public readonly record struct ModPregameCharacterSnapshot(uint Id, string Name, uint SecondsGreyedOut);

    public sealed class ModSpellInfo
    {
        public uint Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public int School { get; init; }
        public uint IconId { get; init; }
        public uint Category { get; init; }
        public uint Bitfield { get; init; }
        public uint BaseMana { get; init; }
        public uint ManaMod { get; init; }
        public float BaseRangeConstant { get; init; }
        public float BaseRangeMod { get; init; }
        public uint Power { get; init; }
        public double Duration { get; init; }
        public int MetaSpellType { get; init; }
        public uint TargetMask { get; init; }
        public bool IsOffensive { get; init; }
        public bool IsDebuff { get; init; }
        public bool IsFastWindup { get; init; }
        public bool IsIrresistible { get; init; }
        public bool IsUntargetted { get; init; }
        public bool IsFellowship { get; init; }
        public IReadOnlyList<uint> ComponentIds { get; init; } = Array.Empty<uint>();
    }

    public sealed class ModSpellComponentInfo
    {
        public uint Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public uint Category { get; init; }
        public uint IconId { get; init; }
        public uint Type { get; init; }
        public string Words { get; init; } = string.Empty;
    }

    public sealed class ModSkillInfo
    {
        public int Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public uint IconId { get; init; }
        public uint Category { get; init; }
        public int TrainedCost { get; init; }
        public int SpecializedCost { get; init; }
        public uint MinLevel { get; init; }
        public uint FormulaW { get; init; }
        public uint FormulaX { get; init; }
        public uint FormulaY { get; init; }
        public uint FormulaZ { get; init; }
        public int Attribute1Id { get; init; }
        public int Attribute2Id { get; init; }
    }

    public sealed class ModEnvCellInfo
    {
        public uint CellId { get; init; }
        public uint EnvironmentId { get; init; }
        public ushort CellStructure { get; init; }
        public Vector3 Position { get; init; }
        public Quaternion Rotation { get; init; }
        public float ZRotationDegrees { get; init; }
        public bool SeenOutside { get; init; }
        public IReadOnlyList<uint> PortalCellIds { get; init; } = Array.Empty<uint>();
    }

    public readonly record struct ModWallSegment2D(Vector2 A, Vector2 B, bool IsInnerWall, bool IsStepRiser);

    /// <summary>
    /// Top-down 2D dungeon geometry extracted from a portal <c>Environment</c> (<c>0x0Dxxxxxx</c>) <c>CellStruct</c> in cell-local XY meters.
    /// Triangle arrays hold packed <c>(A, B, C)</c> triples.
    /// </summary>
    public sealed class ModEnvCellGeometry
    {
        public uint EnvironmentId { get; init; }
        public ushort CellStructure { get; init; }
        public IReadOnlyList<Vector2> FloorTriangles { get; init; } = Array.Empty<Vector2>();
        public IReadOnlyList<Vector2> RampTriangles { get; init; } = Array.Empty<Vector2>();
        public IReadOnlyList<Vector2> StairTriangles { get; init; } = Array.Empty<Vector2>();
        public IReadOnlyList<ModWallSegment2D> Walls { get; init; } = Array.Empty<ModWallSegment2D>();
        public float MinZ { get; init; }
        public float MaxZ { get; init; }
        public bool HasWalkableSurface => FloorTriangles.Count > 0 || RampTriangles.Count > 0 || StairTriangles.Count > 0;
    }

    public sealed class ModLandblockInfo
    {
        public uint LandblockId { get; init; }
        public uint NumCells { get; init; }
        public bool IsDungeon { get; init; }
        public IReadOnlyList<uint> CellIds { get; init; } = Array.Empty<uint>();
    }

    public sealed class ModChatMessageEvent
    {
        public string RawText { get; init; } = string.Empty;
        public int Channel { get; init; }
        public bool Eat { get; set; }
        public string ReplacedText { get; set; }
        public ModColor? ReplacedColor { get; set; }
    }

    public sealed class ModChatLinkEvent
    {
        public uint LinkId { get; init; }
        public string Payload { get; init; } = string.Empty;
        public ModKeyModifiers Modifiers { get; init; }
        public bool Eat { get; set; }
    }

    public sealed class ModNetworkMessageEvent
    {
        public uint Opcode { get; init; }
        public uint GameEventId { get; init; }
        public byte[] Payload { get; init; } = Array.Empty<byte>();
    }

    public sealed class ModOutboundActionEvent
    {
        public uint ActionOpcode { get; init; }
        public byte[] Payload { get; init; } = Array.Empty<byte>();
    }

    public sealed class ModChatCommandEvent
    {
        public string Text { get; init; } = string.Empty;
        public bool Eat { get; set; }
    }

    public sealed class ModStatusTextEvent
    {
        public string Text { get; init; } = string.Empty;
        public bool Eat { get; set; }
    }

    public readonly record struct ModTradeItemAddedEvent(uint ItemId, bool IsSelf);
    public readonly record struct ModCombatHitEvent(bool IsAttacker, string OtherName, uint DamageType, uint Damage, float Percent, bool Critical, bool Evaded);
    public readonly record struct ModVitalChangeEvent(int VitalId, uint Current, uint Max);
    public readonly record struct ModExperienceChangeEvent(long TotalExperience, long UnassignedExperience);

    public sealed class ModTextureHandle : IDisposable
    {
        private Action<uint> releaser;

        public ModTextureHandle(uint textureId, int width, int height, Action<uint> releaser)
        {
            TextureId = textureId;
            Width = width;
            Height = height;
            this.releaser = releaser;
        }

        public uint TextureId { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public bool IsValid => TextureId != 0;
        public bool IsDisposed { get; private set; }

        internal void UpdateMeta(uint id, int width, int height)
        {
            TextureId = id;
            Width = width;
            Height = height;
        }

        public void Dispose()
        {
            IsDisposed = true;
            var rel = System.Threading.Interlocked.Exchange(ref releaser, null);
            var id = TextureId;
            TextureId = 0;
            rel?.Invoke(id);
        }
    }

    public sealed class ModRenderTargetHandle : IDisposable
    {
        private Action<uint> releaser;

        public ModRenderTargetHandle(uint textureId, int width, int height, Action<uint> releaser)
        {
            TextureId = textureId;
            Width = width;
            Height = height;
            this.releaser = releaser;
        }

        public uint TextureId { get; private set; }
        public int Width { get; }
        public int Height { get; }
        public bool IsValid => TextureId != 0;

        public void Dispose()
        {
            var rel = System.Threading.Interlocked.Exchange(ref releaser, null);
            var id = TextureId;
            TextureId = 0;
            if (id != 0)
                rel?.Invoke(id);
        }
    }

    /// <summary>
    /// Scissor-clipped 2D drawing surface supporting affine transforms, textures, rotated sprites, lines/shapes, and retail bitmap text.
    /// Shared by offscreen <see cref="ITextureApi.RenderToTarget"/> passes and <c>ModCanvas</c> UI controls.
    /// </summary>
    public interface IModCanvas2D
    {
        ModRect Bounds { get; }
        void PushTransform(float scale, float rotationRadians, Vector2 translation);
        void PushTransform(Matrix3x2 matrix);
        void PopTransform();
        void DrawSolid(ModRect rect, ModColor color);
        void DrawRectOutline(ModRect rect, float thickness, ModColor color);
        void DrawImage(uint textureId, ModRect dest, ModColor tint, Vector4? uv = null);
        void DrawRotatedImage(uint textureId, Vector2 center, float width, float height, float rotationRadians, ModColor tint, Vector4? uv = null);
        void DrawLine(Vector2 a, Vector2 b, float thickness, ModColor color);
        void DrawPolyline(ReadOnlySpan<Vector2> points, float thickness, ModColor color, bool closed = false);
        void DrawTriangle(Vector2 a, Vector2 b, Vector2 c, ModColor color);
        void DrawFilledPolygon(ReadOnlySpan<Vector2> points, ModColor color);
        void DrawCircle(Vector2 center, float radius, ModColor color, bool filled = true, float thickness = 1.5f, int segments = 24);
        void DrawText(string text, int x, int y, ModColor color, bool outlined = true, uint fontId = 0);
        (int Width, int Height) MeasureText(string text, uint fontId = 0);
    }

    public interface IClientStateApi
    {
        ClientPhase Phase { get; }
        bool IsInWorld { get; }
        string ServerKey { get; }
        string ServerName { get; }
        string AccountName { get; }
        uint CharacterId { get; }
        string CharacterName { get; }
        uint Landcell { get; }
        Vector3 WorldPosition { get; }
        Vector3 LocalPosition { get; }
        double MapNorthSouth { get; }
        double MapEastWest { get; }
        float HeadingDegrees { get; }
        float HeadingRadians { get; }
        bool IsIndoors { get; }
        bool IsInPortalSpace { get; }
        bool IsMoving { get; }
        bool IsOnGround { get; }
        bool IsBusy { get; }
        bool IsAttackInProgress { get; }
        bool IsAttackRepeating { get; }
        bool IsChatInputFocused { get; }
        bool IsWindowFocused { get; }
        (int X, int Y) MousePosition { get; }
        ModKeyModifiers HeldModifiers { get; }
        uint SelectedObjectId { get; }
        float? SelectedTargetHealth { get; }
        float? SelectedTargetItemMana { get; }
        ModRect ViewportRect { get; }
        (int Width, int Height) WindowSize { get; }
        IReadOnlyList<ModPregameCharacterSnapshot> PregameCharacters { get; }
    }

    public interface ICharacterApi
    {
        ModVitalSnapshot Health { get; }
        ModVitalSnapshot Stamina { get; }
        ModVitalSnapshot Mana { get; }
        int Level { get; }
        long TotalExperience { get; }
        long UnassignedExperience { get; }
        long ExperienceToNextLevel { get; }
        int SkillCredits { get; }
        int Deaths { get; }
        int AgeSeconds { get; }
        uint Rank { get; }
        string Race { get; }
        string Gender { get; }
        int Burden { get; }
        int MaxBurden { get; }
        float VitaePercent { get; }
        int CombatMode { get; }
        uint CharacterOptions1 { get; }
        uint CharacterOptions2 { get; }
        ModAttributeSnapshot? GetAttribute(int attributeId);
        ModSkillSnapshot? GetSkill(int skillId);
        IReadOnlyList<ModSkillSnapshot> GetSkills();
        IReadOnlyList<ModEnchantmentSnapshot> GetEnchantments();
        IReadOnlyList<uint> GetKnownSpells();
        IReadOnlyList<uint> GetSpellBar(int barIndex);
        ModFellowshipInfo GetFellowship();
        IReadOnlyList<ModFellowMemberSnapshot> GetFellowshipMembers();
        ModAllegianceSnapshot GetAllegiance();
        IReadOnlyList<ModShortcutSnapshot> GetShortcuts();
        IReadOnlyDictionary<uint, uint> GetDesiredComponents();
        int? GetIntProperty(int propertyId);
        long? GetInt64Property(int propertyId);
        bool? GetBoolProperty(int propertyId);
        double? GetFloatProperty(int propertyId);
        string GetStringProperty(int propertyId);
    }

    public interface IWorldApi
    {
        ModObjectSnapshot GetById(uint objectId);
        IReadOnlyList<ModObjectSnapshot> GetAllObjects();
        IReadOnlyList<ModObjectSnapshot> GetLandscapeObjects();
        IReadOnlyList<ModObjectSnapshot> FindByName(string nameSubstring);
        IReadOnlyList<ModObjectSnapshot> FindByCategory(ModWorldObjectCategory category);
        IReadOnlyList<ModObjectSnapshot> FindByObjectClass(ModObjectClass objectClass);
        bool IsAttackable(uint objectId);
        float GetObjectHeight(uint objectId);
        ModAppraisalData GetCachedAppraisal(uint objectId);
        bool TryGetMapCoordinates(uint landcell, Vector3 localPosition, out double northSouth, out double eastWest);
        float GetDistance(Vector3 a, Vector3 b);
        float GetBearingDegrees(Vector3 from, Vector3 to);
    }

    public interface IInventoryApi
    {
        uint OpenContainerId { get; }
        IReadOnlyList<ModObjectSnapshot> GetInventory();
        IReadOnlyList<ModObjectSnapshot> GetContainerItems(uint containerId);
        IReadOnlyList<ModObjectSnapshot> GetEquippedItems();
        IReadOnlyList<ModObjectSnapshot> GetOwnedItems();
    }

    public interface IVendorApi
    {
        bool IsOpen { get; }
        uint VendorId { get; }
        string VendorName { get; }
        float BuyRate { get; }
        float SellRate { get; }
        int MinValue { get; }
        int MaxValue { get; }
        uint Categories { get; }
        bool DealsMagic { get; }
        IReadOnlyList<ModVendorItemSnapshot> GetItemsForSale();
    }

    public interface ITradeApi
    {
        bool IsOpen { get; }
        uint PartnerId { get; }
        bool SelfAccepted { get; }
        bool PartnerAccepted { get; }
        IReadOnlyList<uint> GetSelfOfferItemIds();
        IReadOnlyList<uint> GetPartnerOfferItemIds();
    }

    /// <summary>
    /// Lock-free read-only access to the client's loaded DAT databases (cell dungeon geometry, portal textures, spell/skill names).
    /// </summary>
    public interface IDatApi
    {
        bool IsInitialized { get; }
        bool IsDungeonLandblock(uint landblockOrCellId);
        ModLandblockInfo GetLandblockInfo(uint landblockOrCellId);
        ModEnvCellInfo GetEnvCell(uint cellId);
        IReadOnlyList<ModEnvCellInfo> GetDungeonCells(uint landblockOrCellId);
        ModEnvCellGeometry GetEnvCellGeometry(uint environmentId, ushort cellStructure);
        bool TryReadTextureRgba(uint textureDataId, out int width, out int height, out byte[] rgba);
        bool TryReadPortalFile(uint fileId, out byte[] data);
        bool TryReadCellFile(uint fileId, out byte[] data);
        string GetSpellName(uint spellId);
        ModSpellInfo GetSpellInfo(uint spellId);
        IReadOnlyList<ModSpellInfo> GetAllSpells();
        ModSpellComponentInfo GetSpellComponent(uint componentId);
        string GetSkillName(int skillId);
        ModSkillInfo GetSkillInfo(int skillId);
        string GetMaterialName(int materialId);
        string GetSpeciesName(int speciesId);
    }

    public interface IGameEventsApi
    {
        IDisposable OnLoginComplete(Action handler);
        IDisposable OnLogoff(Action handler);
        IDisposable OnPortalModeChanged(Action<bool> handler);
        IDisposable OnSelectionChanged(Action<uint> handler);
        IDisposable OnObjectCreated(Action<ModObjectSnapshot> handler);
        IDisposable OnObjectChanged(Action<ModObjectSnapshot> handler);
        IDisposable OnItemMoved(Action<ModObjectSnapshot> handler);
        IDisposable OnObjectDeleted(Action<uint> handler);
        IDisposable OnObjectIdentified(Action<ModAppraisalData> handler);
        IDisposable OnContainerOpened(Action<uint> handler);
        IDisposable OnContainerClosed(Action<uint> handler);
        IDisposable OnVendorOpened(Action<uint> handler);
        IDisposable OnVendorClosed(Action<uint> handler);
        IDisposable OnTradeOpened(Action<uint> handler);
        IDisposable OnTradeClosed(Action<uint> handler);
        IDisposable OnTradeItemAdded(Action<ModTradeItemAddedEvent> handler);
        IDisposable OnTradeAccepted(Action<uint> handler);
        IDisposable OnSpellCast(Action<uint, uint> handler);
        IDisposable OnCombatHit(Action<ModCombatHitEvent> handler);
        IDisposable OnAttackDone(Action handler);
        IDisposable OnVitalChanged(Action<ModVitalChangeEvent> handler);
        IDisposable OnExperienceChanged(Action<ModExperienceChangeEvent> handler);
        IDisposable OnFellowshipChanged(Action<ModFellowshipInfo> handler);
        IDisposable OnPlayerDeath(Action<string> handler);
        IDisposable OnViewportResized(Action<int, int> handler);
    }

    public interface INetworkApi
    {
        IDisposable OnInboundMessage(Action<ModNetworkMessageEvent> handler);
        IDisposable OnGameEvent(uint gameEventId, Action<ModNetworkMessageEvent> handler);
        /// <summary>
        /// Raised on the thread that sends the action, which for those the client sends of its own accord is the receiving thread:
        /// a handler that touches the HUD must hand the work to the UI thread.
        /// </summary>
        IDisposable OnOutboundAction(Action<ModOutboundActionEvent> handler);
    }

    public interface IChatApi
    {
        void AddChatText(string text, int channel = 0, ModColor? colorOverride = null);
        void SendChat(ModChatChannel channel, string text, string targetName = null);
        void InvokeCommand(string text);
        IDisposable RegisterCommand(string command, Func<string[], bool> handler);
        IDisposable OnChatMessageReceiving(Action<ModChatMessageEvent> handler);
        IDisposable OnStatusTextReceiving(Action<ModStatusTextEvent> handler);
        IDisposable OnCommandSending(Action<ModChatCommandEvent> handler);
        IDisposable OnChatLinkClicked(Action<ModChatLinkEvent> handler);
    }

    public interface IActionApi
    {
        void FaceHeading(float headingDegrees);
        void FaceObject(uint objectId);
        void SetAutorun(bool enabled);
        void StartMovement(ModMovementCommand command);
        void StopMovement(ModMovementCommand command);
        void StopAllMovement();
        void SetRunMode(bool run);
        void Jump(float power = 1f);
        void SelectObject(uint objectId);
        void RequestIdentify(uint objectId);
        void QueueIdentify(uint objectId);
        void UseItem(uint objectId);
        void ApplyItem(uint sourceItemId, uint targetObjectId);
        void MoveItem(uint itemId, uint containerId, uint slot = 0);
        void SplitStack(uint stackId, uint containerId, uint slot, int amount);
        void DropItem(uint itemId);
        void EquipItem(uint itemId);
        void UnequipItem(uint itemId);
        void GiveItem(uint targetId, uint itemId, int amount = 1);
        void SalvageItems(uint toolId, IReadOnlyList<uint> itemIds);
        void CloseContainer(uint containerId);
        void CastSpell(uint spellId, uint targetId = 0);
        void SetCombatMode(int combatMode);
        void MeleeAttack(uint targetId, ModAttackHeight height = ModAttackHeight.Medium, float power = 0.5f);
        void MissileAttack(uint targetId, ModAttackHeight height = ModAttackHeight.Medium, float accuracy = 0.5f);
        void CancelAttack();
        void AddSpellBarEntry(uint spellId, uint slotIndex, uint barIndex);
        void RemoveSpellBarEntry(uint spellId, uint barIndex);
        void VendorBuy(uint vendorId, IReadOnlyList<(uint ObjectId, uint Amount)> items, uint alternateCurrencyId = 0);
        void VendorSell(uint vendorId, IReadOnlyList<(uint ObjectId, uint Amount)> items);
        void TradeAddItem(uint objectId);
        void TradeAccept();
        void TradeDecline();
        void TradeReset();
        void TradeClose();
        /// <summary>Raises by points, at the cost the game sets.</summary>
        void RaiseAttribute(int attributeId, int points = 1);
        void RaiseVital(int vitalId, int points = 1);
        void RaiseSkill(int skillId, int points = 1);
        void TrainSkill(int skillId);
        void SetInscription(uint objectId, string text);
        void SetDesiredComponentLevel(uint componentClassId, uint amount);
        void CreateFellowship(string name, bool shareXp = true);
        void RecruitFellow(uint playerId);
        void DismissFellow(uint playerId);
        void QuitFellowship(bool disband = false);
        void SetFellowshipOpen(bool open);
        void AssignFellowshipLeader(uint playerId);
        void SetCharacterOption(int optionId, bool value);
        void Logoff();
        void EnterWorld(uint characterId);
        void TeleToHouse();
        void TeleToMansion();
        void RequestBookData(uint bookId);
        void RequestBookPage(uint bookId, int pageIndex);
        string GetClipboardText();
        void SetClipboardText(string text);
    }

    public interface IAudioApi
    {
        void PlayDatSound(uint waveId, float volume = 1f);
        int PlayDatSoundHandle(uint waveId, float volume = 1f);
        int PlayWavFile(string filePath, float volume = 1f);
        void StopVoice(int voiceHandle);
    }

    public interface IHotkeyApi
    {
        IDisposable Register(string name, string keyName, ModKeyModifiers modifiers, Action handler, bool allowInPregame = false);
        IReadOnlyList<(string ModId, string Name, string KeyName, ModKeyModifiers Modifiers)> GetRegisteredHotkeys();
    }

    public interface IUiLayoutApi
    {
        ModRect GetViewportRect();
        ModRect? GetRetailElementBounds(uint elementId);
        bool IsRetailElementVisible(uint elementId);
        void SetWindowTitle(string title);
    }

    public interface ITextureApi
    {
        (int Width, int Height) GetDatTextureSize(uint textureDataId);
        ModTextureHandle CreateRgbaTexture(int width, int height, byte[] rgba);
        void UpdateRgbaTexture(ModTextureHandle handle, int width, int height, byte[] rgba);
        bool TryDecodePngRgba(byte[] pngBytes, out int width, out int height, out byte[] rgba);
        ModTextureHandle CreateTextureFromPng(byte[] pngBytes);
        ModRenderTargetHandle CreateRenderTarget(int width, int height);
        void RenderToTarget(ModRenderTargetHandle target, Action<IModCanvas2D> draw, ModColor? clearColor = null);
    }

    public interface IWorldOverlayDraw
    {
        void DrawLine3D(Vector3 worldA, Vector3 worldB, ModColor color, bool depthTest = true);
        void DrawRing3D(Vector3 worldCenter, float radius, ModColor color, int segments = 24, bool depthTest = true);
        void DrawBox3D(Vector3 worldCenter, Vector3 halfExtents, ModColor color, bool depthTest = true);
        void DrawSphere3D(Vector3 worldCenter, float radius, ModColor color, int segments = 16, bool depthTest = true);
        void DrawArrow3D(Vector3 worldFrom, Vector3 worldTo, ModColor color, float headSize = 0.35f, bool depthTest = true);
        void DrawCylinder3D(Vector3 worldBaseCenter, float radius, float height, ModColor color, int segments = 16, bool depthTest = true);
        void DrawTriangle3D(Vector3 a, Vector3 b, Vector3 c, ModColor color, bool depthTest = true);
        void DrawBillboardText3D(Vector3 worldPos, string text, ModColor color, bool outlined = true);
        void DrawBillboardIcon3D(Vector3 worldPos, uint textureId, int width, int height, ModColor tint);
        void DrawBillboardIcon3D(Vector3 worldPos, ModTextureHandle texture, int width, int height, ModColor tint);
    }

    public interface IWorldOverlayApi
    {
        Vector3 CameraPosition { get; }
        Matrix4x4 ViewMatrix { get; }
        Matrix4x4 ProjectionMatrix { get; }
        bool TryWorldToScreen(Vector3 worldPosition, out Vector2 screenPosition, out float ndcDepth);
        IDisposable OnRender3D(Action<IWorldOverlayDraw> handler);
    }
}
