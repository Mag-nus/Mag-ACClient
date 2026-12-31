using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the gameplay options say about one window. A value that is null isn't stored, and isn't changed when the window is set.
    /// </summary>
    public readonly record struct GameplayWindow(int? X = null, int? Y = null, int? Width = null, int? Height = null,
        bool? Visible = null, ulong? Filter = null, string Title = null);

    /// <summary>
    /// The gameplay options of a character: the places and looks of the retail client's windows, which the server keeps unread.
    /// What isn't known here is kept as it came.<para />
    /// The type of each property comes from the portal dat in <see cref="DatManager"/>. Without it, or when the block can't be read,
    /// the block stays as it is and nothing can be set.<para />
    /// retail: PlayerModule::InqChatWindowOption, PlayerModule::SetChatWindowOption
    /// </summary>
    public sealed class GameplayOptions
    {
        private const uint FilterProperty = 0x1000007F;
        private const uint InactiveOpacityProperty = 0x10000080;
        private const uint ActiveOpacityProperty = 0x10000081;
        private const uint XProperty = 0x10000086;
        private const uint YProperty = 0x10000087;
        private const uint WidthProperty = 0x10000088;
        private const uint HeightProperty = 0x10000089;
        private const uint VisibleProperty = 0x1000008A;
        private const uint WindowProperty = 0x1000008B;
        private const uint WindowArrayProperty = 0x1000008C;
        private const uint TitleProperty = 0x1000008D;

        private const uint ArchiveVersion = 2;

        // The buckets of the smallest of the retail client's hash tables, which is what is written for every table here
        private const uint BucketCount = 11;

        // The dat ids of the property file that holds what the gameplay options are until the player sets them
        private const uint OptionDefaultsEnum = 22;
        private const uint OptionDefaultsGroup = 2;

        // The windows of the retail layout. The client looks each one up, which adds those that the block doesn't have.
        private const int WindowCount = 17;

        private ReadOnlyMemory<byte> block;
        private uint version = ArchiveVersion;

        // The block is laid out as a struct property is, with the version of the archive format where the property's id would be
        private BaseProperty root = new BaseProperty
        {
            Id = WindowProperty,
            PropertyType = BasePropertyType.Struct,
            ValueStruct = new Dictionary<uint, BaseProperty>()
        };
        private bool changed;

        public bool CanChange { get; private set; }

        public float? InactiveOpacity
        {
            get => Find(root.ValueStruct, InactiveOpacityProperty)?.ValueFloat;
            set => SetOpacity(InactiveOpacityProperty, value);
        }

        public float? ActiveOpacity
        {
            get => Find(root.ValueStruct, ActiveOpacityProperty)?.ValueFloat;
            set => SetOpacity(ActiveOpacityProperty, value);
        }

        /// <summary>
        /// The opacity of an idle chat window until the player sets one, or null without the dat files.
        /// </summary>
        public static float? DefaultInactiveOpacity => Default(InactiveOpacityProperty)?.ValueFloat;

        /// <summary>
        /// The opacity of a chat window in use until the player sets one, or null without the dat files.
        /// </summary>
        public static float? DefaultActiveOpacity => Default(ActiveOpacityProperty)?.ValueFloat;

        /// <summary>
        /// The type of a property as the dat files have it, or null when they don't list it or there are none.
        /// </summary>
        internal static BasePropertyType? PropertyType(uint id)
        {
            return DatManager.PortalDat?.MasterProperty?.m_properties.TryGetValue(id, out var property) == true ? property.m_propertyType : null;
        }

        // retail: UIOption::InqDefaultGameplayOptionProperty
        private static BaseProperty Default(uint id)
        {
            var portal = DatManager.PortalDat;

            if (portal?.GetDidByEnum(OptionDefaultsEnum, OptionDefaultsGroup) is not { } file || file == 0)
                return null;

            return Find(portal.ReadFromDat<DbProperty>(file).PropertyCollection, id);
        }

        /// <param name="block">The block as the server sent it, which is empty for a character that has none.</param>
        public static GameplayOptions Read(ReadOnlyMemory<byte> block)
        {
            var options = new GameplayOptions { block = block, CanChange = DatManager.PortalDat?.MasterProperty != null };

            if (block.IsEmpty || !options.CanChange)
                return options;

            try
            {
                var bytes = block.ToArray();
                options.version = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes, WindowProperty);

                using var reader = new BinaryReader(new MemoryStream(bytes));
                var root = new BaseProperty();
                root.Unpack(reader);
                options.root = root;
            }
            catch (Exception)
            {
                // BaseProperty throws a plain Exception for a property that the dat doesn't list
                options.CanChange = false;
            }

            return options;
        }

        /// <summary>
        /// The block to send to the server: the one that was read, byte for byte, while nothing has been set.
        /// </summary>
        public ReadOnlyMemory<byte> ToBytes()
        {
            if (!changed)
                return block;

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            EnsureWindows(WindowCount);
            SortByBucket(root);
            root.Pack(writer);

            var bytes = stream.ToArray();
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, version);
            return bytes;
        }

        /// <param name="number">The window's number in the retail client's layout, from 1.</param>
        public GameplayWindow GetWindow(int number)
        {
            var windows = Find(root.ValueStruct, WindowArrayProperty)?.ValueArray;

            if (windows == null || number > windows.Count)
                return default;

            var window = windows[number - 1].ValueStruct;
            var title = Find(window, TitleProperty)?.ValueString;

            return new GameplayWindow(
                Find(window, XProperty)?.ValueInt,
                Find(window, YProperty)?.ValueInt,
                Find(window, WidthProperty)?.ValueInt,
                Find(window, HeightProperty)?.ValueInt,
                Find(window, VisibleProperty)?.ValueBool,
                Find(window, FilterProperty)?.ValueBitfield64,
                title?.m_strToken == StringInfo.LiteralToken ? title.Text : null);
        }

        /// <param name="number">The window's number in the retail client's layout, from 1.</param>
        public void SetWindow(int number, GameplayWindow values)
        {
            if (!CanChange)
                return;

            var windows = EnsureWindows(number);
            var window = windows[number - 1].ValueStruct;

            if (values.X is { } x)
                Set(window, XProperty).ValueInt = x;

            if (values.Y is { } y)
                Set(window, YProperty).ValueInt = y;

            if (values.Width is { } width)
                Set(window, WidthProperty).ValueInt = width;

            if (values.Height is { } height)
                Set(window, HeightProperty).ValueInt = height;

            if (values.Visible is { } visible)
                Set(window, VisibleProperty).ValueBool = visible;

            if (values.Filter is { } filter)
                Set(window, FilterProperty).ValueBitfield64 = filter;

            if (values.Title != null)
                Set(window, TitleProperty).ValueString = new StringInfo
                {
                    m_strToken = StringInfo.LiteralToken,
                    Text = values.Title,
                    m_Override = 1,
                    // the retail client writes its empty table of values with a bucket size of 1
                    VariablesBucketSizeIndex = 1,
                    Strings = new List<string> { "", "", "" }
                };
        }

        private List<BaseProperty> EnsureWindows(int count)
        {
            var windows = (Find(root.ValueStruct, WindowArrayProperty) ?? Add(root.ValueStruct, WindowArrayProperty)).ValueArray;

            while (windows.Count < count)
                windows.Add(Create(WindowProperty));

            return windows;
        }

        private void SetOpacity(uint id, float? value)
        {
            if (CanChange && value is { } opacity)
                Set(root.ValueStruct, id).ValueFloat = opacity;
        }

        // retail: add_for_unpacking takes a table's entries in the order of their buckets only, and drops the whole block otherwise
        private static void SortByBucket(BaseProperty property)
        {
            if (property.ValueStruct != null)
            {
                property.ValueStructBucketSizeIndex = 0;
                property.ValueStruct = property.ValueStruct.OrderBy(entry => entry.Key % BucketCount).ToDictionary(entry => entry.Key, entry => entry.Value);
            }

            foreach (var child in property.ValueStruct?.Values ?? property.ValueArray?.AsEnumerable() ?? [])
                SortByBucket(child);
        }

        private static BaseProperty Find(Dictionary<uint, BaseProperty> table, uint id) => table.TryGetValue(id, out var property) ? property : null;

        // The property to give a value to
        private BaseProperty Set(Dictionary<uint, BaseProperty> table, uint id)
        {
            changed = true;
            return Find(table, id) ?? Add(table, id);
        }

        private static BaseProperty Add(Dictionary<uint, BaseProperty> table, uint id)
        {
            // retail: its hash table puts a new entry before the others of its bucket, and SortByBucket keeps them as they are
            var property = Create(id);
            var others = table.ToList();
            table.Clear();
            table.Add(id, property);

            foreach (var (otherId, other) in others)
                table.Add(otherId, other);

            return property;
        }

        private static BaseProperty Create(uint id)
        {
            var type = PropertyType(id).Value;

            return new BaseProperty
            {
                Id = id,
                PropertyType = type,
                ValueArray = type == BasePropertyType.Array ? new List<BaseProperty>() : null,
                ValueStruct = type == BasePropertyType.Struct ? new Dictionary<uint, BaseProperty>() : null
            };
        }
    }
}
