using ACE.DatLoader;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Render;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private readonly DatPatchManager dataPatch;
        private readonly DatRecordDownloader datRecords = new DatRecordDownloader();
        private bool awaitedServerPlace;

        // The server's place for the character, asked about in portal space as the body is not moved into land the dat lacks.
        private uint ServerCell => client.Objects.Player?.Position.Cell ?? 0u;

        // The patch at login reopens the dats, so this is repeated after it.
        private void DownloadCellRecords()
        {
            if (DatManager.CellDat != null)
                DatManager.CellDat.RequestRecord = datRecords.Request;
        }

        // Whether portal space waits for the world.
        // The wait lasts one frame past the last record, for the body to be put at the server's place.
        // retail: CellManager::ChangePosition, which blocks on the cells of the place gone to
        private bool AwaitsWorld(GameWindowContext ctx)
        {
            var cell = ServerCell;
            var awaits = cell != 0 && DatManager.CellDat.AwaitsLandblock(cell);
            var awaited = awaitedServerPlace;
            awaitedServerPlace = awaits;

            return awaits || awaited || ctx.HasPendingWorldLoad;
        }

        // retail: the bar is up while portal space waits for records
        private void UpdateDownloadBar(GameWindowContext ctx)
        {
            var cell = ServerCell;
            datRecords.CountProgress(cell, cell != 0 && ctx.InPortalSpace);
            hud.SetDownloadPowerBar(datRecords.Received, datRecords.Total);
        }

        private DatPatchManager CreateDatPatchManager(string datsFolder) => new DatPatchManager(datsFolder)
        {
            Progress = (phase, received, total) =>
            {
                pregame?.SetConnectProgress(1f);
                pregame?.SetPatchState(phase, received, total);
            },
            Completed = () => client.Session.Send(new GameMessageDDDEndDDD()),
            DatsChanged = () =>
            {
                clientPhysics?.Reload(DatManager.PortalDat, DatManager.CellDat);
                DownloadCellRecords();
            },
            Failed = reason => ShowDisconnected(currentContext, $"The game data could not be updated: {reason}")
        };
    }
}
