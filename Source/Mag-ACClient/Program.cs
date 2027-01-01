using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;

using Serilog;
using Serilog.Extensions.Logging;
using Serilog.Sinks.SystemConsole.Themes;

using ACE.Common.Logging;
using ACE.DatLoader;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;
using Mag_ACClient.Mods;
using Mag_ACClient.Physics;
using Mag_ACClient.Render;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    internal class Program
    {
        /// <summary>
        /// Terrain spike: Mag-ACClient [--dats folder] [--block A9B4] [--radius 1] [--pos x,y,z] [--yaw r] [--pitch r] [--size WxH] [--fov degrees] [--detail on] [--tex-detail 0..3] [--filter bilinear|trilinear] [--lod on|off] [--verbose on] [--sky-group n --sky-time 0..1 | --light-from camera.json] [--detail on] [--tex-detail 0..3] [--filter bilinear|trilinear] [--lod on|off] [--verbose on] [--sky-group n --sky-time 0..1 | --light-from camera.json] [--screenshot file.png]
        /// A retail camera pose replaces --pos, --yaw and --pitch: [--cell A9B4001F --origin x,y,z --quat w,x,y,z] (cell and landblock-local frame as the client's viewer holds them).
        /// </summary>
        static int Main(string[] args)
        {
            InstallCrashLogging();
            var dats = "Dats";
            var block = 0xA9B4;
            uint? cell = null;
            Vector3? origin = null;
            Vector3? heightAt = null;
            int? skyGroup = null;
            string lightFrom = null;
            string dumpTexture = null;
            var skyTime = 0.5f;
            uint? spawnSetup = null;
            uint? spawnMTable = null;
            uint spawnBasePalette = 0;
            Vector3? spawnPos = null;
            float spawnYaw = 0f;
            float spawnScale = 1f;
            string spawnMotion = null;
            string spawnClothing = null;
            uint? spawnWeapon = null;
            uint? spawnScript = null;
            float spawnTime = 0f;
            var playMode = false;
            var uiMode = false;
            string screenMode = null;
            string host = null;
            var port = 9000;
            string account = null;
            string password = null;
            string passwordFile = null;
            string characterName = null;
            int? characterIndex = null;
            double? screenshotAfterSec = null;
            string screenshotAfterPath = null;
            double? burstAfterSec = null;
            var burstFrameCount = 0;
            string burstOutputDir = null;
            var exitAfterScreenshot = false;
            var radiusSpecified = false;
            string uiScriptPath = null;
            string uiOutDir = null;
            int liveBridgePort = 0;
            bool? headlessWindow = null;
            string dataDir = null;
            string modsDir = null;
            var modsDisabled = false;
            var showIntro = false;
            var enableMods = new List<string>();
            var disableMods = new List<string>();
            var options = new GameWindowOptions();

            if (args.Length > 0 && args[0] == "--help")
            {
                Console.WriteLine("Usage (live): Mag-ACClient --host 127.0.0.1 [--port 9000] --account name (--password pw | --password-file path) [--character name | --character-index 1] [--dats folder] [--language name] [--data-dir folder] [--size WxH] [--radius 8] [--mods on|off] [--mods-dir folder] [--enable-mod name] [--disable-mod name] [--ui-script path] [--ui-out dir] [--headless on|off]");
                Console.WriteLine("Usage (offline): Mag-ACClient [--dats folder] [--language name] [--data-dir folder] [--block A9B4] [--radius 1] [--pos x,y,z] [--yaw r] [--pitch r] [--size WxH] [--fov degrees] [--detail on] [--tex-detail 0..3] [--filter bilinear|trilinear] [--lod on|off] [--verbose on] [--sky-group n --sky-time 0..1 | --light-from camera.json] [--screenshot file.png] [--cell A9B4001F --origin x,y,z --quat w,x,y,z] [--mods on|off] [--mods-dir folder] [--ui-script path] [--ui-out dir] [--headless on|off]");
                return 0;
            }

            for (var i = 0; i < args.Length; )
            {
                if (args[i] == "--no-mods")
                {
                    modsDisabled = true;
                    i++;
                    continue;
                }
                if (args[i] == "--show-intro")
                {
                    showIntro = true;
                    i++;
                    continue;
                }
                if (i + 1 >= args.Length)
                    throw new ArgumentException("Missing value for option " + args[i]);
                var flag = args[i];
                var value = args[i + 1];
                i += 2;
                switch (flag)
                {
                    case "--dats":
                        dats = value;
                        break;
                    case "--block":
                        block = int.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--radius":
                        options.Radius = int.Parse(value);
                        radiusSpecified = true;
                        break;
                    case "--pos":
                        options.CameraPosition = ParseVector(value);
                        break;
                    case "--yaw":
                        options.Yaw = float.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--pitch":
                        options.Pitch = float.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--screenshot":
                        options.ScreenshotPath = value;
                        break;
                    case "--height":
                        // Prints the ground height at landblock-local x,y of --block and exits, for placing a test character.
                        heightAt = ParseVector(value + ",0");
                        break;
                    case "--cell":
                        cell = uint.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--origin":
                        origin = ParseVector(value);
                        break;
                    case "--quat":
                        var wxyz = value.Split(',');
                        options.Orientation = Quaternion.Normalize(new Quaternion(float.Parse(wxyz[1], CultureInfo.InvariantCulture), float.Parse(wxyz[2], CultureInfo.InvariantCulture), float.Parse(wxyz[3], CultureInfo.InvariantCulture), float.Parse(wxyz[0], CultureInfo.InvariantCulture)));
                        break;
                    case "--verbose":
                        options.Verbose = value == "on";
                        break;
                    case "--filter":
                        options.Trilinear = value == "trilinear";
                        break;
                    case "--tex-detail":
                        options.TextureDetail = int.Parse(value);
                        options.HasExplicitTextureDetail = true;
                        break;
                    case "--sky-only":
                options.SkyOnly = new System.Collections.Generic.HashSet<int>(Array.ConvertAll(value.Split(','), int.Parse));
                break;
            case "--weather":
                options.Weather = value == "on";
                break;
            case "--sky-objects":
                options.SkyObjects = value == "on";
                break;
            case "--dump-texture":
                dumpTexture = value;
                break;
            case "--objects":
                options.Objects = value == "on";
                break;
            case "--light-from":
                lightFrom = value;
                break;
            case "--sky-group":
                        skyGroup = int.Parse(value);
                        break;
                    case "--sky-time":
                        skyTime = float.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--lod":
                options.Lod = value == "on";
                break;
            case "--detail":
                        options.LandscapeDetail = value == "on";
                        break;
                    case "--fov":
                        options.FovDegrees = float.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--size":
                        var size = value.Split('x');
                        options.Width = int.Parse(size[0]);
                        options.Height = int.Parse(size[1]);
                        break;
                    case "--spawn-setup":
                        spawnSetup = uint.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--spawn-mtable":
                        spawnMTable = uint.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--spawn-palette":
                        spawnBasePalette = uint.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--spawn-pos":
                        spawnPos = ParseVector(value);
                        break;
                    case "--spawn-yaw":
                        spawnYaw = float.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--spawn-scale":
                        spawnScale = float.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--spawn-motion":
                        spawnMotion = value;
                        break;
                    case "--spawn-clothing":
                        spawnClothing = value;
                        break;
                    case "--spawn-weapon":
                        spawnWeapon = uint.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--spawn-script":
                        spawnScript = uint.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--spawn-time":
                        spawnTime = float.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--play":
                        playMode = value == "on";
                        break;
                    case "--ui":
                        uiMode = value == "on";
                        break;
                    case "--screen":
                        screenMode = value.ToLowerInvariant();
                        break;
                    case "-h":
                    case "--host":
                        host = value;
                        break;
                    case "-p":
                    case "--port":
                        port = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "-a":
                    case "--account":
                        account = value;
                        break;
                    case "-v":
                    case "-P":
                    case "--password":
                        password = value;
                        break;
                    case "--password-file":
                        passwordFile = value;
                        break;
                    case "-c":
                    case "--character":
                        characterName = value;
                        break;
                    case "-i":
                    case "--character-index":
                        characterIndex = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--screenshot-after":
                        var sa = value.Split(',', 2);
                        screenshotAfterSec = double.Parse(sa[0], CultureInfo.InvariantCulture);
                        screenshotAfterPath = sa[1];
                        break;
                    case "--capture-burst":
                        var cb = value.Split(',', 3);
                        burstAfterSec = double.Parse(cb[0], CultureInfo.InvariantCulture);
                        burstFrameCount = int.Parse(cb[1], CultureInfo.InvariantCulture);
                        burstOutputDir = cb[2];
                        break;
                    case "--exit-after-screenshot":
                        exitAfterScreenshot = value == "on";
                        break;
                    case "--ui-script":
                        uiScriptPath = value;
                        break;
                    case "--ui-out":
                        uiOutDir = value;
                        break;
                    case "--live-bridge":
                        liveBridgePort = int.Parse(value, CultureInfo.InvariantCulture);
                        break;
                    case "--headless":
                        headlessWindow = value == "on";
                        break;
                    case "--language":
                        DatManager.Language = value;
                        break;
                    case "--data-dir":
                        dataDir = value;
                        break;
                    case "--mods":
                        modsDisabled = value.Equals("off", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "--mods-dir":
                        modsDir = value;
                        break;
                    case "--enable-mod":
                        foreach (var m in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            enableMods.Add(m);
                        break;
                    case "--disable-mod":
                        foreach (var m in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            disableMods.Add(m);
                        break;
                    default:
                        throw new ArgumentException("Unknown option " + flag);
                }
            }

            options.BlockX = block >> 8;
            options.BlockY = block & 0xFF;

            if (cell != null)
            {
                options.CameraCell = cell.Value;
                options.BlockX = (int)(cell >> 24);
                options.BlockY = (int)(cell >> 16 & 0xFF);
                if (origin != null)
                    options.CameraPosition = new Vector3(options.BlockX * 192f + origin.Value.X, options.BlockY * 192f + origin.Value.Y, origin.Value.Z);
            }

            ClientPaths.Initialize(dataDir);
            if (ClientPaths.UsedReadOnlyFallback)
                Console.Error.WriteLine($"[ClientPaths] App directory '{ClientPaths.AppDirectory}' is not writable; using fallback user data directory '{ClientPaths.UserDataDirectory}'.");
            StartLogging();

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatPatchApplier.OpenDats(dats);
            // retail: CLCache::SetLanguageInternal, which the client does not start without
            if (DatManager.Language != null && DatManager.LanguageDat == null)
            {
                Console.Error.WriteLine($"{DatManager.LanguageFileName} is missing from '{dats}'.");
                return 1;
            }
            var isInteractiveRun = string.IsNullOrEmpty(options.ScreenshotPath) && dumpTexture == null && heightAt == null;
            ModManager.Initialize(modsDir, modsDisabled, enableMods, disableMods, useStartupSentinel: isInteractiveRun);

            if (!string.IsNullOrEmpty(host) || !string.IsNullOrEmpty(account))
            {
                if (string.IsNullOrEmpty(password) && !string.IsNullOrEmpty(passwordFile))
                    password = File.ReadAllText(passwordFile).Trim();
                if (!radiusSpecified)
                    options.Radius = 8;
                if (headlessWindow ?? !string.IsNullOrEmpty(uiScriptPath))
                    options.HeadlessWindow = true;

                LiveSessionController live = null;
                UiAutomationRunner uiRunner = null;
                LiveBridgeServer liveBridge = null;
                if (!string.IsNullOrEmpty(uiScriptPath))
                    uiRunner = new UiAutomationRunner(uiScriptPath, uiOutDir, () => live?.CurrentPhaseName ?? "Connecting", () => live?.GetNetworkStatistics());
                if (liveBridgePort > 0)
                {
                    liveBridge = new LiveBridgeServer(liveBridgePort, () => live?.CurrentPhaseName ?? "Connecting", () => live);
                    liveBridge.Start();
                }

                live = new LiveSessionController(new LiveSessionOptions
                {
                    Host = string.IsNullOrEmpty(host) ? "127.0.0.1" : host,
                    Port = port,
                    Account = account ?? string.Empty,
                    Password = password ?? string.Empty,
                    CharacterName = characterName,
                    CharacterIndex = characterIndex,
                    DatsFolder = dats,
                    ScreenshotAfterSeconds = screenshotAfterSec,
                    ScreenshotAfterPath = screenshotAfterPath,
                    BurstAfterSeconds = burstAfterSec,
                    BurstFrameCount = burstFrameCount,
                    BurstOutputDirectory = burstOutputDir,
                    ExitAfterScreenshot = exitAfterScreenshot,
                    ShowIntro = showIntro,
                    Verbose = options.Verbose,
                    Automation = uiRunner,
                    LiveBridge = liveBridge
                });
                live.Attach(options);
                // Live sessions open on pre-game screens (800x600 Fixed); start SkipWorldRender true so Window.Create allocates exact 800x600 client bounds.
                options.SkipWorldRender = true;
                try
                {
                    new GameWindow(options).Run();
                }
                catch (Exception ex)
                {
                    LogCrash("GameWindow.Run (live)", ex);
                    return 1;
                }
                finally
                {
                    liveBridge?.Dispose();
                    ModManager.Shutdown();
                }
                return uiRunner != null ? uiRunner.ExitCode : 0;
            }
            if (lightFrom != null)
            {
                options.Sky = ReadMeasuredSky(lightFrom);
                var camera = JsonDocument.Parse(File.ReadAllText(lightFrom)).RootElement;
                options.SkyGroup = camera.GetProperty("dayGroup").GetInt32();
                options.SkyTime = camera.GetProperty("timeOfDay").GetSingle();
            }
            else if (skyGroup != null)
            {
                options.SkyGroup = skyGroup;
                options.SkyTime = skyTime;
            }

            if (lightFrom == null && skyGroup != null)
                options.Sky = SkyState.Get(DatManager.PortalDat.RegionDesc, skyGroup.Value, skyTime);

            if (dumpTexture != null)
            {
                var parts = dumpTexture.Split(',');
                var texture = TerrainBuilder.ReadTexture(Convert.ToUInt32(parts[0], 16));
                PngWriter.Save(parts[1], texture.Width, texture.Height, TextureDecoder.ToRgba(texture));
                return 0;
            }

            if (heightAt != null)
            {
                Console.WriteLine(new TerrainBuilder().GetGroundHeight(options.BlockX, options.BlockY, heightAt.Value.X, heightAt.Value.Y).ToString("F3", CultureInfo.InvariantCulture));
                return 0;
            }

            if (spawnSetup != null)
            {
                AppearanceSpec appearance = AppearanceSpec.Empty;
                if (spawnClothing != null)
                {
                    var items = new System.Collections.Generic.List<(uint, uint, double)>();
                    foreach (var entry in spawnClothing.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var parts = entry.Split(':');
                        var cid = uint.Parse(parts[0], NumberStyles.HexNumber);
                        var palTemplate = parts.Length > 1 ? uint.Parse(parts[1], CultureInfo.InvariantCulture) : 0u;
                        var shade = parts.Length > 2 ? double.Parse(parts[2], CultureInfo.InvariantCulture) : 0.0;
                        items.Add((cid, palTemplate, shade));
                    }
                    appearance = AppearanceSpec.FromClothing(spawnSetup.Value, spawnBasePalette, items);
                }

                var character = new AnimatedObject(spawnSetup.Value, spawnMTable, appearance)
                {
                    Scale = spawnScale,
                    Indoor = (options.CameraCell & 0xFFFF) >= 0x0100,
                    WorldOrientation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, spawnYaw * MathF.PI / 180f)
                };

                if (spawnPos != null)
                    character.WorldOrigin = spawnPos.Value;
                else
                {
                    var lx = 96f;
                    var ly = 96f;
                    var z = new TerrainBuilder().GetGroundHeight(options.BlockX, options.BlockY, lx, ly);
                    character.WorldOrigin = new Vector3(options.BlockX * TerrainBuilder.BlockLength + lx, options.BlockY * TerrainBuilder.BlockLength + ly, z);
                }

                if (spawnMotion != null && character.Motion != null)
                {
                    var parts = spawnMotion.Split(',');
                    var stance = Enum.Parse<MotionStance>(parts[0], true);
                    var cmd = parts.Length > 1 ? Enum.Parse<MotionCommand>(parts[1], true) : MotionCommand.Ready;
                    character.Motion.ApplyInterpretedState(stance, cmd);
                }

                if (spawnWeapon != null)
                    character.Children.Add(new AttachedChild(ParentLocation.RightHand, new AnimatedObject(spawnWeapon.Value) { Indoor = character.Indoor }));

                for (var t = 0f; t < spawnTime; t += 0.05f)
                    character.Update(0.05);

                options.AnimatedObjects.Add(character);
                if (spawnScript != null)
                {
                    var runner = new PhysicsScriptRunner();
                    runner.QueueScript(spawnScript.Value);
                    var scriptTime = spawnTime > 0f ? spawnTime : 0.35f;
                    for (var t = 0f; t < scriptTime; t += 0.05f)
                        runner.Update(0.05, character.WorldOrigin, character.WorldOrientation, character.Indoor, character.CellId);
                    options.ScriptRunners.Add((runner, () => character.WorldOrigin, () => character.WorldOrientation, character.Indoor, () => character.CellId));
                }
                if (playMode)
                {
                    var localOrigin = new Vector3(character.WorldOrigin.X - options.BlockX * TerrainBuilder.BlockLength, character.WorldOrigin.Y - options.BlockY * TerrainBuilder.BlockLength, character.WorldOrigin.Z);
                    var startCell = options.CameraCell != 0 ? options.CameraCell : (uint)(options.BlockX << 24 | options.BlockY << 16 | 1);
                    var body = new PhysicsBody();
                    body.Teleport(startCell, localOrigin, character.WorldOrientation, grounded: true);
                    options.PlayerBody = body;
                    options.PlayerVisual = character;
                }
            }

            if (screenMode == "login" || screenMode == "charselect" || screenMode == "disconnected")
            {
                var mode = screenMode switch
                {
                    "charselect" => PregameScreenMode.CharacterSelect,
                    "disconnected" => PregameScreenMode.Disconnected,
                    _ => PregameScreenMode.Login
                };
                var pregame = new PregameController(mode, loadRetailLayouts: true)
                {
                    WorldName = "Dereth",
                    StatusMessage = "Entering Dereth..."
                };
                if (mode == PregameScreenMode.CharacterSelect)
                {
                    pregame.SetCharacters(new[]
                    {
                        new CharacterSlotInfo(0x50000001u, "Asheron", 0),
                        new CharacterSlotInfo(0x50000002u, "Elysa Strathelar", 1),
                        new CharacterSlotInfo(0x50000003u, "Thorsten Cragstone", 2)
                    });
                }
                options.Width = 800;
                options.Height = 600;
                options.SkipWorldRender = true;
                options.Screen = pregame;
            }
            else if (uiMode || screenMode == "hud")
            {
                var hud = new HudController(loadRetailLayouts: true)
                {
                    CharacterName = "Asheron",
                    BurdenPercent = 28,
                    MainPackItemsCapacity = 102,
                    MainPackContainersCapacity = 7,
                    Vitals = new HudVitals(245, 280, 310, 340, 190, 220),
                    TargetName = "Holtburg Guard",
                    TargetHealthFraction = 0.82f,
                    ShowPanelsDock = screenMode == "hud",
                    ShowExaminePanel = screenMode == "hud",
                    CurrentExamineIcon = new ItemIconSpec(0x060010D4u, ItemType: ItemType.MeleeWeapon, Effects: UiEffects.Magical),
                    CurrentExamine = new AppraisalData
                    {
                        Name = "Hollow Katar",
                        Appraisal = new ACE.Networking.Common.Messages.GameEvents.GameEventIdentifyObjectResponse
                        {
                            Success = true,
                            Ints = [new(ACE.Entity.Enum.Properties.PropertyInt.Value, 12450), new(ACE.Entity.Enum.Properties.PropertyInt.ImbuedEffect, (int)ImbuedEffectType.MeleeDefense)],
                            Weapon = new ACE.Networking.Common.Messages.Structures.WeaponProfile(DamageType.Slash | DamageType.Pierce, 20, (Skill)45, 28, 0.45, 1.0, 1.0, 0.0, 1.0, 0)
                        },
                        Object = new ACE.Networking.Common.Messages.Structures.WeenieDescription { ValidLocations = EquipMask.MeleeWeapon }
                    }
                };
                hud.AddChatMessage("Welcome to Dereth!", new UiColor(235, 210, 120, 255));
                hud.AddChatMessage("You are in Holtburg.", UiColor.White);
                hud.SetRadarBlips(new[]
                {
                    new RadarBlip(18f, 24f, new UiColor(255, 171, 0, 255)),
                    new RadarBlip(-30f, 12f, new UiColor(255, 255, 128, 255)),
                    new RadarBlip(5f, -40f, new UiColor(191, 99, 255, 255))
                });
                hud.SetInventoryItems(new[]
                {
                    new HudItemEntry { ObjectId = 2, Name = "Sword", Icon = new ItemIconSpec(0x060010D4u, ItemType: ItemType.MeleeWeapon, Effects: UiEffects.Fire), Selected = true },
                    new HudItemEntry { ObjectId = 3, Name = "Armor", Icon = new ItemIconSpec(0x060010E2u, ItemType: ItemType.Armor, Effects: UiEffects.Magical) },
                    new HudItemEntry { ObjectId = 4, Name = "Pyreals", Icon = new ItemIconSpec(0x0600229Fu, ItemType: ItemType.Money), StackCount = 25000 }
                });
                hud.SetPanelRows(new[] { "Olthoi Helm", "Green Tunic", "Navy Pants", "Health Kit (42)", "Pyreals (12,450)" });
                options.Hud = hud;
            }

            UiAutomationRunner offlineRunner = null;
            LiveBridgeServer offlineBridge = null;
            if (!string.IsNullOrEmpty(uiScriptPath))
            {
                if (headlessWindow ?? true)
                    options.HeadlessWindow = true;
                offlineRunner = new UiAutomationRunner(uiScriptPath, uiOutDir, () => screenMode ?? "Offline");
            }
            if (liveBridgePort > 0)
            {
                offlineBridge = new LiveBridgeServer(liveBridgePort, () => screenMode ?? "Offline");
                offlineBridge.Start();
            }
            ModManager.AttachWindowHooks(options);
            var prevOfflineHostUpdate = options.OnHostUpdate;
            options.OnHostUpdate = (dt, ctx) =>
            {
                ModManager.MarkFirstFrameRendered();
                ModManager.DispatchFrameUpdate(dt, ClientPhase.Pregame, ctx, null, null);
                prevOfflineHostUpdate?.Invoke(dt, ctx);
                offlineRunner?.Update(ctx);
                offlineBridge?.Update(ctx);
            };
            if (offlineRunner == null && offlineBridge == null && headlessWindow == true)
                options.HeadlessWindow = true;

            try
            {
                new GameWindow(options).Run();
            }
            catch (Exception ex)
            {
                LogCrash("GameWindow.Run", ex);
                return 1;
            }
            finally
            {
                offlineBridge?.Dispose();
                ModManager.Shutdown();
            }
            return offlineRunner != null ? offlineRunner.ExitCode : 0;
        }

        private static void StartLogging()
        {
            const string template = "{Timestamp:yyyy-MM-dd HH:mm:ss,fff} {Level:u3} [{SourceContext}] {Message:lj}{NewLine}{Exception}";
            var logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                // the console colours of ACE.Server's serilog.json
                .WriteTo.Console(outputTemplate: template, theme: AnsiConsoleTheme.Sixteen)
                // Shared and unbuffered: sessions share the folder, and the last lines must survive a crash.
                .WriteTo.File(ClientPaths.LogPath, outputTemplate: template, shared: true, fileSizeLimitBytes: 10_000_000, rollOnFileSizeLimit: true, retainedFileCountLimit: 3)
                .CreateLogger();
            LogManager.Factory.AddProvider(new SerilogLoggerProvider(logger, dispose: true));
        }

        private static void InstallCrashLogging()
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex)
                    LogCrash("AppDomain.UnhandledException", ex);
                else
                    LogCrash("AppDomain.UnhandledException", new Exception(e.ExceptionObject?.ToString() ?? "Unknown unhandled object"));
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                LogCrash("TaskScheduler.UnobservedTaskException", e.Exception);
            };
        }

        private static void LogCrash(string source, Exception ex)
        {
            try
            {
                var entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}";
                Console.Error.Write(entry);
                Console.Error.Flush();
                Console.Out.Flush();
                var crashPath = ClientPaths.CrashLogPath;
                var dir = Path.GetDirectoryName(crashPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.AppendAllText(crashPath, entry, Encoding.UTF8);
            }
            catch
            {
            }
        }

        private static Vector3 ParseVector(string value)
        {
            var xyz = value.Split(',');
            return new Vector3(float.Parse(xyz[0], CultureInfo.InvariantCulture), float.Parse(xyz[1], CultureInfo.InvariantCulture), float.Parse(xyz[2], CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The lighting and fog the plugin recorded in a camera file, which is what the retail client drew with.
        /// </summary>
        private static SkyState ReadMeasuredSky(string path)
        {
            var root = JsonDocument.Parse(File.ReadAllText(path)).RootElement;
            var light = root.GetProperty("lighting");
            var fog = root.GetProperty("fog");
            var sun = light.GetProperty("sunVector");
            var fogColor = fog.GetProperty("color");
            var fogEnabled = fog.GetProperty("enabled").GetBoolean();
            return SkyState.FromMeasured(
                light.GetProperty("ambientLevel").GetSingle(),
                Convert.ToUInt32(light.GetProperty("ambientColor").GetString(), 16),
                new Vector3(sun[0].GetSingle(), sun[1].GetSingle(), sun[2].GetSingle()),
                Convert.ToUInt32(light.GetProperty("sunColor").GetString(), 16),
                fog.GetProperty("start").GetSingle(),
                fogEnabled ? fog.GetProperty("end").GetSingle() : 0f,
                new Vector3(fogColor[0].GetSingle(), fogColor[1].GetSingle(), fogColor[2].GetSingle()));
        }
    }
}
