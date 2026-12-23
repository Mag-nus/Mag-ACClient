using System;

using ACE.Entity.Enum;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private const string HouseHelpHint = "Please see @help House for more information on how to use this command";

        // retail: ClientCommunicationSystem::DoHouse
        private void HandleHouseCommand(ReadOnlySpan<string> words)
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty;
            var rest = words.Length > 0 ? words[1..] : words;
            switch (sub)
            {
                case "open":
                case "close":
                    client.SetOpenHouseStatus(sub == "open");
                    break;
                case "recall":
                case "re":
                    if (rest.Length > 0)
                        ShowNotice(HouseHelpHint);
                    else
                        client.TeleToHouse();
                    break;
                case "mansion_recall":
                case "alleg_recall":
                case "ma":
                    if (rest.Length > 0)
                        ShowNotice(HouseHelpHint);
                    else
                        client.TeleToMansion();
                    break;
                case "storage":
                    HandleHouseStorageCommand(rest);
                    break;
                case "guest":
                    HandleHouseGuestCommand(rest);
                    break;
                case "boot":
                case "remove":
                    var booted = JoinName(rest);
                    if (booted.Length == 0)
                        ShowNotice(HouseHelpHint);
                    else if (booted.Equals("-all", StringComparison.OrdinalIgnoreCase))
                        client.BootAllHouseGuests();
                    else
                        client.BootHouseGuest(booted);
                    break;
                case "boot_all":
                case "remove_all":
                    client.BootAllHouseGuests();
                    break;
                case "abandon":
                    ConfirmHouseAbandon();
                    break;
                case "available":
                    HandleHouseListCommand(rest);
                    break;
                case "hooks" when rest.Length > 0 && (rest[0].Equals("on", StringComparison.OrdinalIgnoreCase) || rest[0].Equals("off", StringComparison.OrdinalIgnoreCase)):
                    client.SetHouseHooksVisibility(rest[0].Equals("on", StringComparison.OrdinalIgnoreCase));
                    break;
                default:
                    ShowNotice(HouseHelpHint);
                    break;
            }
        }

        // retail: ClientCommunicationSystem::DoHouseGuests
        private void HandleHouseGuestCommand(ReadOnlySpan<string> words)
        {
            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty;
            switch (sub)
            {
                case "add":
                case "remove":
                    var guest = JoinName(words[1..]);
                    if (guest.Length == 0)
                        ShowNotice("Please specify the guest's name.");
                    else if (sub == "add")
                        client.AddHouseGuest(guest);
                    else
                        client.RemoveHouseGuest(guest);
                    break;
                case "remove_all":
                    client.RemoveAllHouseGuests();
                    break;
                case "list":
                case "show":
                    client.RequestHouseGuestList();
                    break;
                case "add_allegiance":
                case "remove_allegiance":
                    client.ModifyAllegianceHouseGuestPermission(sub == "add_allegiance");
                    break;
                default:
                    ShowNotice(HouseHelpHint);
                    break;
            }
        }

        // retail: ClientCommunicationSystem::DoHouseStorage
        private void HandleHouseStorageCommand(ReadOnlySpan<string> words)
        {
            var sub = words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty;
            switch (sub)
            {
                case "add":
                case "remove":
                    var add = sub == "add";
                    var name = JoinName(words[1..]);
                    if (name.Length == 0)
                        ShowNotice(SpecifyName);
                    else if (!name.Equals("-all", StringComparison.OrdinalIgnoreCase))
                        client.ChangeHouseStoragePermission(name, add);
                    else if (add)
                        client.AddAllHouseStoragePermission();
                    else
                        client.RemoveAllHouseStoragePermission();
                    break;
                case "remove_all":
                    client.RemoveAllHouseStoragePermission();
                    break;
                case "list":
                case "show":
                    client.RequestHouseGuestList();
                    break;
                case "add_allegiance":
                case "remove_allegiance":
                    client.ModifyAllegianceHouseStoragePermission(sub == "add_allegiance");
                    break;
                default:
                    ShowNotice(HouseHelpHint);
                    break;
            }
        }

        // retail: HouseAbandonDialogCallback_First
        private void ConfirmHouseAbandon()
        {
            hud?.ShowLocalConfirmation("Do you really want to abandon your house? Any items in the house (on hooks or in storage) will stay with the house, and you will lose access to them.", first =>
            {
                if (!first)
                    return;

                hud.ShowLocalConfirmation("Are you absolutely certain you wish to abandon your house? Click yes only if you are sure!", second =>
                {
                    if (second)
                        client?.AbandonHouse();
                });
            });
        }

        // retail: ClientCommunicationSystem::DoHouseAvailableList
        private void HandleHouseListCommand(ReadOnlySpan<string> words)
        {
            var houseType = (words.Length > 0 ? words[0].ToLowerInvariant() : string.Empty) switch
            {
                "apartment" => HouseType.Apartment,
                "cottage" => HouseType.Cottage,
                "villa" => HouseType.Villa,
                "mansion" => HouseType.Mansion,
                _ => HouseType.Undef
            };
            if (houseType == HouseType.Undef)
                ShowNotice("Please see @help hslist for more information on how to use this command");
            else if (client != null && client.Session.State == ClientSessionState.InWorld)
                client.ListAvailableHouses(houseType);
        }
    }
}
