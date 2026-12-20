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
    /// <summary>
    /// Retail gmSecureTradeUI (layout 0x2100000D) state and button-state machine.
    /// </summary>
    public sealed class SecureTradeState
    {
        public string PartnerName { get; set; } = "...";
        public List<HudItemEntry> PartnerItems { get; } = new List<HudItemEntry>();
        public List<HudItemEntry> SelfItems { get; } = new List<HudItemEntry>();
        public bool SelfAccepted { get; set; }
        public bool PartnerAccepted { get; set; }
        public bool Visible { get; set; }

        public uint TradeButtonState =>
            SelfItems.Count + PartnerItems.Count == 0
                ? UiElement.StateDisabled
                : SelfAccepted ? UiElement.StateSelected : UiElement.StateNormal;

        public uint PartnerIndicatorState => PartnerAccepted ? UiElement.StateSelected : UiElement.StateDisabled;

        public void AddSelfItem(HudItemEntry item)
        {
            if (item == null)
                return;

            SelfItems.Add(item);
            SelfAccepted = false;
            PartnerAccepted = false;
        }

        public void AddPartnerItem(HudItemEntry item)
        {
            if (item == null)
                return;

            PartnerItems.Add(item);
            SelfAccepted = false;
            PartnerAccepted = false;
        }

        public void Reset()
        {
            PartnerItems.Clear();
            SelfItems.Clear();
            SelfAccepted = false;
            PartnerAccepted = false;
        }
    }
}
