using ACE.DatLoader;
using ACE.Networking.Common.Messages.GameMessages;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private readonly DatPatchManager dataPatch;

        private DatPatchManager CreateDatPatchManager(string datsFolder) => new DatPatchManager(datsFolder)
        {
            Progress = (phase, received, total) =>
            {
                pregame?.SetConnectProgress(1f);
                pregame?.SetPatchState(phase, received, total);
            },
            Completed = () => client.Session.Send(new GameMessageDDDEndDDD()),
            DatsChanged = () => clientPhysics?.Reload(DatManager.PortalDat, DatManager.CellDat),
            Failed = reason => ShowDisconnected(currentContext, $"The game data could not be updated: {reason}")
        };
    }
}
