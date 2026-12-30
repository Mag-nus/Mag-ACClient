using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;
using ACE.DatLoader;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Client;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Movement;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    // The session around the world: login, character selection and creation, entering and leaving, and what is reset in between.
    public sealed partial class LiveSessionController
    {

        private void TeardownWorldState(GameWindowContext ctx)
        {
            client?.Motion.HandleLogOff();
            ctx.SetPortalTransition(false, null, 0f);
            ctx.ResetWorld();
            bridge.Clear();
            pendingEffects.Clear();
            pendingBarrierHits.Clear();
            ResetCharacterState(ctx);
            datRecords.Reset();
            if (hud != null)
            {
                ModRuntimeBridge.NotifyLogoff();
                ModRuntimeBridge.BindSession(null, null, null, null, null, null);
                CloseHud();
            }
        }

        private void CloseHud()
        {
            if (hud != null)
            {
                WritePreferences();
                if (hud.Journal.Dirty)
                    hud.Journal.SaveToFile();
                hud.WriteMissingKeymap();
            }
            hud = null;
        }

        // Everything kept about one character's time in the world, so that none of it reaches the next one.
        private void ResetCharacterState(GameWindowContext ctx)
        {
            teleportAnim.Reset();
            latestAnnouncement = string.Empty;
            entryPortalCompleted = false;
            logoffFadeStarted = false;
            logoffFadeStartAt = 0.0;
            inPortalSpace = false;
            IsArriving = false;
            portalWorldWaitSeconds = 0.0;
            maxPortalWorldWaitSeconds = 0.0;
            earlyStreamStarted = false;
            earlySkySynced = false;
            portalFrameTimesMs.Clear();
            physicsSnapshots.Clear();
            openedCorpses.Clear();
            ResetHostInputTracking();
            autoRunActive = false;
            appraisalTask = null;
            appraisalTargetId = 0;
            playerBodyInitialized = false;
            attachedPlayerVisual = null;
            selectedTargetId = 0;
            previousSelectedTargetId = 0;
            lastQueriedHealthTargetId = 0;
            lastQueriedManaTargetId = 0;
            lastSelectionRangeCheck = 0.0;
            lastSpeakTargetCheck = 0.0;
            openGroundContainerId = 0;
            activeGroundContainerId = 0;
            seenGroundContainerId = 0;
            lastTradeVersion = -1;
            pendingVendorSellVendorId = 0;
            pendingVendorSellItemId = 0;
            pendingSplitStagings.Clear();
            inventorySyncDirty = false;
            lastAttackerName = null;
            lastAttackerId = 0;
            lastAttackerTime = -100.0;
            vitaeInitialized = false;
            lastSyncedCombatMode = CombatMode.NonCombat;
            while (pendingFeedback.TryDequeue(out _))
                ;
            pendingFailures.Clear();
            lastCharacterVersion = -1;
            lastVitalsCharVersion = -1;
            lastSyncedObjectCount = -1;
            lastSocialState = default;
            lastSocialCharacterVersion = -1;
            lastSocialTargetId = 0;
            lastContractVersion = -1;
            lastSalvageResultVersion = client?.Character.SalvageResultVersion ?? 0;
            lastHouseProfileVersion = client?.Housing.ProfileVersion ?? 0;
            houseTransactionPending = false;
            bookRange?.HasLeft(0);
            slumlordRange?.HasLeft(0);
            vendorRange?.HasLeft(0);
            bookRange = slumlordRange = vendorRange = null;
            lastBarberVersion = client?.Character.BarberVersion ?? 0;
            lastEncumbranceTier = -1;
            wasInFellowship = false;
            StopScript();
            knownFellowNames.Clear();
            lastContractSyncTime = -10.0;
            lastPingRequestTime = -1.0;
            measuredPingRttMs = null;
            lastMapSyncTime = -10.0;
            lastPushedStance = MotionStance.NonCombat;
            lastPushedStamina = -1;
            ctx?.StopAmbientAudio();
            lastEnchantSyncTime = -10.0;
            lastServerPacketTime = 0.0;
            lastTransportDatagramsReceived = 0;
            linkSamples.Clear();
            nextLinkSampleTime = 0.0;
            lastSkyDayGroup = -1;
            lastSkyPhase = -1f;
            lastPersistentAtDay = false;
            lastWeatherEnabled = true;
            lastDistanceFogDisabled = false;
            teleportOccurredPending = false;
            wasSessionTeleporting = false;
            localDayOverride = null;
        }

        private void OnClosing()
        {
            WritePreferences();
            hud?.WriteMissingKeymap();
            shutdownCts.Cancel();
            StopScript();
            dataPatch.Reset();

            LogOffClient();
        }

        // retail: gmEpilogueUI closes the connection at once, with no log off request to wait for
        private void LogOffClient()
        {
            var old = client;
            client = null;
            if (old == null)
                return;

            try
            {
                // retail: CPlayerSystem::LogOffCharacter sends the held options first
                if (old.Session.State == ClientSessionState.InWorld)
                    old.Settings.SaveChanged();
                old.Session.Connection.LogOff();
                old.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
            }
            catch
            {
                // Ignore transport teardown errors on exit.
            }
        }
    }
}
