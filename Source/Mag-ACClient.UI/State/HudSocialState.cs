using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public readonly record struct HudFellowEntry(
        uint CharacterId,
        string Name,
        uint Level,
        int XpPercent,
        uint Health,
        uint MaxHealth,
        uint Stamina,
        uint MaxStamina,
        uint Mana,
        uint MaxMana);

    public readonly record struct HudAllegianceMember(
        uint CharacterId,
        string Name,
        string RankTitle,
        ushort Rank,
        uint CpTithed,
        bool IsOnline);

    public readonly record struct HudFriendEntry(uint CharacterId, string Name, bool IsOnline);

    public readonly record struct HudSquelchEntry(uint CharacterId, string Name, bool IsAccount);

    public sealed class HudSocialState
    {
        // Retail EoR 11.6096 gmFriendsUI / gmSquelchUI raised both caps from 50 (0x32) to 100 (0x64).
        public const int MaxFriends = 100;
        public const int MaxSquelches = 100;
        public const int MaxFellows = 9;

        private static readonly int[] EvenSplitXpTable = { 100, 100, 75, 60, 55, 50, 45, 40, 35, 31, 28 };

        private static readonly string[] AluvianMaleTitles = { "Yeoman", "Baronet", "Baron", "Reeve", "Thane", "Ealdor", "Duke", "Aetheling", "King", "High King" };
        private static readonly string[] AluvianFemaleTitles = { "Yeoman", "Baronet", "Baroness", "Reeve", "Thane", "Ealdor", "Duchess", "Aetheling", "Queen", "High Queen" };
        private static readonly string[] GharundimMaleTitles = { "Sayyid", "Shayk", "Maulan", "Mu'allim", "Naquib", "Qadi", "Mushir", "Amir", "Malik", "Sultan" };
        private static readonly string[] GharundimFemaleTitles = { "Sayyida", "Shayka", "Maulana", "Mu'allima", "Naquiba", "Qadiya", "Mushira", "Amira", "Malika", "Sultana" };
        private static readonly string[] ShoMaleTitles = { "Jinin", "Jo-chueh", "Nan-chueh", "Shi-chueh", "Ta-chueh", "Kun-chueh", "Kou", "Taikou", "Ou", "Koutei" };
        private static readonly string[] ShoFemaleTitles = { "Jinin", "Jo-chueh", "Nan-chueh", "Shi-chueh", "Ta-chueh", "Kun-chueh", "Kou", "Taikou", "Jo-ou", "Koutei" };
        private static readonly string[] ViamontianMaleTitles = { "Squire", "Banner", "Baron", "Viscount", "Count", "Marquis", "Duke", "Grand Duke", "King", "High King" };
        private static readonly string[] ViamontianFemaleTitles = { "Dame", "Banner", "Baroness", "Viscountess", "Countess", "Marquise", "Duchess", "Grand Duchess", "Queen", "High Queen" };
        private static readonly string[] ShadowboundMaleTitles = { "Tenebrous", "Shade", "Squire", "Knight", "Void Knight", "Void Lord", "Duke", "Archduke", "Highborn", "King" };
        private static readonly string[] ShadowboundFemaleTitles = { "Tenebrous", "Shade", "Squire", "Knight", "Void Knight", "Void Lady", "Duchess", "Archduchess", "Highborn", "Queen" };
        private static readonly string[] GearKnightTitles = { "Tribunus", "Praefectus", "Optio", "Centurion", "Principes", "Legatus", "Consul", "Dux", "Secondus", "Primus" };
        private static readonly string[] TumerokTitles = { "Xutua", "Tuona", "Ona", "Nuona", "Turea", "Rea", "Nurea", "Kauh", "Sutah", "Tah" };
        private static readonly string[] LugianTitles = { "Laigus", "Raigus", "Amploth", "Arintoth", "Obeloth", "Lithos", "Kantos", "Gigas", "Extas", "Tiatus" };
        private static readonly string[] EmpyreanMaleTitles = { "Ensign", "Corporal", "Lieutenant", "Commander", "Captain", "Commodore", "Admiral", "Warlord", "Ipharsin", "Aulin" };
        private static readonly string[] EmpyreanFemaleTitles = { "Ensign", "Corporal", "Lieutenant", "Commander", "Captain", "Commodore", "Admiral", "Warlord", "Ipharsia", "Aulia" };
        private static readonly string[] UndeadMaleTitles = { "Neophyte", "Acolyte", "Adept", "Esquire", "Squire", "Knight", "Count", "Viscount", "Highness", "Annointed" };
        private static readonly string[] UndeadFemaleTitles = { "Neophyte", "Acolyte", "Adept", "Esquire", "Squire", "Knight", "Countess", "Viscountess", "Highness", "Annointed" };

        public uint SelfId { get; set; }
        public uint WorldTargetId { get; set; }
        public string WorldTargetName { get; set; } = string.Empty;
        public bool IsWorldTargetPlayer { get; set; }

        public bool InFellowship { get; set; }
        public string FellowshipName { get; set; } = string.Empty;
        public uint FellowshipLeaderId { get; set; }
        public bool FellowshipShareXp { get; set; }
        public bool FellowshipEvenShare { get; set; }
        public bool FellowshipIsOpen { get; set; }
        public bool FellowshipIsLocked { get; set; }
        public List<HudFellowEntry> Fellows { get; } = new List<HudFellowEntry>();
        public uint SelectedFellowId { get; set; }
        public string FellowshipNameInput { get; set; } = string.Empty;
        public bool IgnoreFellowshipRequests { get; set; }
        public bool AutoAcceptFellowship { get; set; }
        public bool ShareFellowshipXpOption { get; set; } = true;
        public bool ShareFellowshipLootOption { get; set; }

        public bool HasAllegiance { get; set; }
        public string AllegianceName { get; set; } = string.Empty;
        public uint TotalMembers { get; set; }
        public uint TotalVassals { get; set; }
        public ushort PlayerRank { get; set; }
        public ushort PlayerBuffedRank { get; set; }
        public string PlayerRankTitle { get; set; } = string.Empty;
        public uint PlayerCpTithed { get; set; }
        public HudAllegianceMember? Monarch { get; set; }
        public HudAllegianceMember? Patron { get; set; }
        public List<HudAllegianceMember> Vassals { get; } = new List<HudAllegianceMember>();
        public uint SelectedVassalId { get; set; }
        public bool IgnoreAllegianceRequests { get; set; }
        public bool WorldTargetInAllegiance { get; set; }

        public List<HudFriendEntry> Friends { get; } = new List<HudFriendEntry>();
        public uint SelectedFriendId { get; set; }
        public string FriendNameInput { get; set; } = string.Empty;
        public bool AppearOffline { get; set; }

        public List<HudSquelchEntry> Squelches { get; } = new List<HudSquelchEntry>();
        public int SelectedSquelchIndex { get; set; } = -1;
        public string SquelchNameInput { get; set; } = string.Empty;

        public static int ComputeEvenSplitXpPercent(int fellowCount)
        {
            if (fellowCount <= 0)
                return 0;
            return fellowCount < EvenSplitXpTable.Length ? EvenSplitXpTable[fellowCount] : EvenSplitXpTable[^1];
        }

        public static string ResolveAllegianceRankTitle(HeritageGroup heritage, Gender gender, ushort rank)
        {
            if (rank < 1 || rank > 10)
                return string.Empty;

            var female = gender == Gender.Female;
            var table = heritage switch
            {
                HeritageGroup.Aluvian => female ? AluvianFemaleTitles : AluvianMaleTitles,
                HeritageGroup.Gharundim => female ? GharundimFemaleTitles : GharundimMaleTitles,
                HeritageGroup.Sho => female ? ShoFemaleTitles : ShoMaleTitles,
                HeritageGroup.Viamontian => female ? ViamontianFemaleTitles : ViamontianMaleTitles,
                HeritageGroup.Shadowbound or HeritageGroup.Penumbraen => female ? ShadowboundFemaleTitles : ShadowboundMaleTitles,
                HeritageGroup.Gearknight => GearKnightTitles,
                HeritageGroup.Tumerok => TumerokTitles,
                HeritageGroup.Lugian => LugianTitles,
                HeritageGroup.Empyrean => female ? EmpyreanFemaleTitles : EmpyreanMaleTitles,
                HeritageGroup.Undead => female ? UndeadFemaleTitles : UndeadMaleTitles,
                _ => null
            };
            return table != null ? table[rank - 1] : string.Empty;
        }
    }
}
