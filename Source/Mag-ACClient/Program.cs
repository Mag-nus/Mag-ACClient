using System;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;

using ACE.DatLoader;

using Mag_ACClient.Assets;
using Mag_ACClient.Render;

namespace Mag_ACClient
{
    internal class Program
    {
        /// <summary>
        /// Terrain spike: Mag-ACClient [--dats folder] [--block A9B4] [--radius 1] [--pos x,y,z] [--yaw r] [--pitch r] [--size WxH] [--fov degrees] [--detail on] [--tex-detail 0..3] [--filter bilinear|trilinear] [--lod on|off] [--verbose on] [--sky-group n --sky-time 0..1 | --light-from camera.json] [--detail on] [--tex-detail 0..3] [--filter bilinear|trilinear] [--lod on|off] [--verbose on] [--sky-group n --sky-time 0..1 | --light-from camera.json] [--screenshot file.png]
        /// A retail camera pose replaces --pos, --yaw and --pitch: [--cell A9B4001F --origin x,y,z --quat w,x,y,z] (cell and landblock-local frame as the client's viewer holds them).
        /// </summary>
        static void Main(string[] args)
        {
            var dats = "Dats";
            var block = 0xA9B4;
            uint? cell = null;
            Vector3? origin = null;
            Vector3? heightAt = null;
            int? skyGroup = null;
string lightFrom = null;
string dumpTexture = null;
            var skyTime = 0.5f;
            var options = new TerrainViewerOptions();

            if (args.Length % 2 != 0 || args.Length > 0 && args[0] == "--help")
            {
                Console.WriteLine("Usage: Mag-ACClient [--dats folder] [--block A9B4] [--radius 1] [--pos x,y,z] [--yaw r] [--pitch r] [--size WxH] [--fov degrees] [--detail on] [--tex-detail 0..3] [--filter bilinear|trilinear] [--lod on|off] [--verbose on] [--sky-group n --sky-time 0..1 | --light-from camera.json] [--detail on] [--tex-detail 0..3] [--filter bilinear|trilinear] [--lod on|off] [--verbose on] [--sky-group n --sky-time 0..1 | --light-from camera.json] [--screenshot file.png] [--cell A9B4001F --origin x,y,z --quat w,x,y,z]");
                return;
            }

            for (var i = 0; i < args.Length; i += 2)
            {
                var value = args[i + 1];
                switch (args[i])
                {
                    case "--dats":
                        dats = value;
                        break;
                    case "--block":
                        block = int.Parse(value, NumberStyles.HexNumber);
                        break;
                    case "--radius":
                        options.Radius = int.Parse(value);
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
                    default:
                        throw new ArgumentException("Unknown option " + args[i]);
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

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatManager.Initialize(dats, true);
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
                return;
            }

            if (heightAt != null)
            {
                Console.WriteLine(new TerrainBuilder().GetGroundHeight(options.BlockX, options.BlockY, heightAt.Value.X, heightAt.Value.Y).ToString("F3", CultureInfo.InvariantCulture));
                return;
            }

            new TerrainViewer(options).Run();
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
