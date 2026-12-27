using System;
using System.Collections.Generic;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.GameActions;

namespace Mag_ACClient.Core
{
    // What the retail client's panels and commands ask for. The server's answer is shown as it arrives, and not waited for.
    public sealed partial class Housing
    {
        /// <summary>
        /// Purchases a dwelling through its slumlord using the supplied payment items (0x021C).
        /// retail: House_BuyHouse
        /// </summary>
        public void Buy(uint slumlordId, IReadOnlyList<uint> items)
        {
            if (slumlordId != 0)
                session.SendAction(new GameActionBuyHouse(slumlordId, items ?? Array.Empty<uint>()));
        }

        /// <summary>
        /// Pays rent on a dwelling through its slumlord using the supplied payment items (0x0221).
        /// retail: House_RentHouse
        /// </summary>
        public void PayRent(uint slumlordId, IReadOnlyList<uint> items)
        {
            if (slumlordId != 0 && items != null && items.Count > 0)
                session.SendAction(new GameActionRentHouse(slumlordId, items));
        }

        /// <summary>
        /// Requests the player's current dwelling data (0x021E).
        /// retail: House_QueryHouse
        /// </summary>
        public void Query() => session.SendAction(new GameActionHouseQuery());

        /// <summary>
        /// Abandons the player's owned dwelling (0x021F).
        /// retail: House_AbandonHouse
        /// </summary>
        public void Abandon() => session.SendAction(new GameActionAbandonHouse());

        /// <summary>
        /// Queries a slumlord for its house profile and payment requirements (0x0258).
        /// retail: House_QueryLord
        /// </summary>
        public void QuerySign(uint slumlordId)
        {
            if (slumlordId != 0)
                session.SendAction(new GameActionQueryLord(slumlordId));
        }

        /// <summary>
        /// Teleports the character to their owned house (0x0262).
        /// retail: House_TeleToHouse
        /// </summary>
        public void GoHome() => session.SendAction(new GameActionTeleToHouse());

        /// <summary>
        /// Teleports the character to their allegiance mansion (0x0278).
        /// retail: House_TeleToMansion
        /// </summary>
        public void GoToMansion() => session.SendAction(new GameActionTeleToMansion());

        /// <summary>
        /// Sets whether the player's house is open to all visitors (0x0247).
        /// retail: House_SetOpenHouseStatus
        /// </summary>
        public void SetOpen(bool open) => session.SendAction(new GameActionSetOpenHouseStatus(open));

        /// <summary>
        /// Boots a guest from the player's house (0x024C).
        /// retail: House_BootSpecificHouseGuest
        /// </summary>
        public void BootGuest(string playerName)
        {
            if (!string.IsNullOrWhiteSpace(playerName))
                session.SendAction(new GameActionBootSpecificHouseGuest(playerName));
        }

        /// <summary>
        /// Boots every visitor from the player's house (0x025F).
        /// retail: House_BootEveryone
        /// </summary>
        public void BootEveryone() => session.SendAction(new GameActionBootEveryone());

        /// <summary>
        /// Toggles visibility of house hooks (0x0266).
        /// retail: House_SetHooksVisibility
        /// </summary>
        public void ShowHooks(bool visible) => session.SendAction(new GameActionSetHooksVisibility(visible));

        /// <summary>
        /// Grants a character permanent guest access to the player's house (0x0245).
        /// retail: House_AddPermanentGuest
        /// </summary>
        public void AddGuest(string guestName)
        {
            if (!string.IsNullOrWhiteSpace(guestName))
                session.SendAction(new GameActionAddPermanentGuest(guestName));
        }

        /// <summary>
        /// Revokes a character's permanent guest access to the player's house (0x0246).
        /// retail: House_RemovePermanentGuest
        /// </summary>
        public void RemoveGuest(string guestName)
        {
            if (!string.IsNullOrWhiteSpace(guestName))
                session.SendAction(new GameActionRemovePermanentGuest(guestName));
        }

        /// <summary>
        /// Revokes permanent guest access for all guests on the player's house (0x024A).
        /// retail: House_RemoveAllPermanentGuests
        /// </summary>
        public void RemoveAllGuests() => session.SendAction(new GameActionRemoveAllPermanentGuests());

        /// <summary>
        /// Grants or revokes house storage access for a guest (0x0248).
        /// retail: House_ChangeStoragePermission
        /// </summary>
        public void SetStorage(string guestName, bool allowed)
        {
            if (!string.IsNullOrWhiteSpace(guestName))
                session.SendAction(new GameActionChangeStoragePermission(guestName, allowed));
        }

        /// <summary>
        /// Grants house storage access to all current house guests (0x0263).
        /// retail: House_AddAllStoragePermission
        /// </summary>
        public void AddAllStorage() => session.SendAction(new GameActionAddAllStoragePermission());

        /// <summary>
        /// Revokes house storage access from all guests (0x0264).
        /// retail: House_RemoveAllStoragePermission
        /// </summary>
        public void RemoveAllStorage() => session.SendAction(new GameActionRemoveAllStoragePermission());

        /// <summary>
        /// Grants or revokes allegiance-wide guest access to the player's house (0x0250).
        /// retail: House_ModifyAllegianceGuestPermission
        /// </summary>
        public void SetAllegiance(bool add) => session.SendAction(new GameActionModifyAllegianceGuestPermission(add));

        /// <summary>
        /// Grants or revokes allegiance-wide storage access to the player's house (0x0251).
        /// retail: House_ModifyAllegianceStoragePermission
        /// </summary>
        public void SetAllegianceStorage(bool add) => session.SendAction(new GameActionModifyAllegianceStoragePermission(add));

        /// <summary>
        /// Requests the full guest list of the player's house (0x0254).
        /// retail: House_RequestFullGuestList
        /// </summary>
        public void RequestGuestList() => session.SendAction(new GameActionRequestFullGuestList());

        /// <summary>
        /// Lists available houses of the requested dwelling type (0x0270).
        /// retail: House_ListAvailableHouses
        /// </summary>
        public void ListAvailable(HouseType type) => session.SendAction(new GameActionListAvailableHouses(type));
    }
}
