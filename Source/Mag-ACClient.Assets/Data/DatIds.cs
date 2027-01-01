using System;

using ACE.DatLoader;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// The string tables and layouts, which the client takes by enum from the dat files' master map. 0 where it lists none.
    /// retail: DBObj::GetDIDByEnum, in StringInfo::SetStringIDandTableEnum and the UI's layout lookups
    /// </summary>
    public static class DatIds
    {
        private const uint StringTableGroup = 4;
        private const uint LayoutGroup = 5;

        public static uint LanguageInfo => StringTable(1);
        public static uint UiStrings => StringTable(0x10000001);
        public static uint PregameStrings => StringTable(0x10000002);
        public static uint PreferenceStrings => StringTable(0x10000003);
        public static uint OptionsUiStrings => StringTable(0x10000004);
        public static uint OptionsStrings => StringTable(0x10000006);
        public static uint CalendarStrings => StringTable(2);
        public static uint KeyNameStrings => StringTable(4);
        public static uint ModifierNameStrings => StringTable(5);

        public static uint Layout(uint enumId) => DatManager.PortalDat?.GetDidByEnum(enumId, LayoutGroup) ?? 0;

        private static uint StringTable(uint enumId) => DatManager.PortalDat?.GetDidByEnum(enumId, StringTableGroup) ?? 0;
    }
}
