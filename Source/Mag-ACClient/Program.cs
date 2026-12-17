using System;
using System.Globalization;
using System.Numerics;
using System.Text;

using ACE.DatLoader;

using Mag_ACClient.Render;

namespace Mag_ACClient
{
    internal class Program
    {
        /// <summary>
        /// Terrain spike: Mag-ACClient [--dats folder] [--block A9B4] [--radius 1] [--pos x,y,z] [--yaw r] [--pitch r] [--screenshot file.png]
        /// </summary>
        static void Main(string[] args)
        {
            var dats = "Dats";
            var block = 0xA9B4;
            var options = new TerrainViewerOptions();

            if (args.Length % 2 != 0 || args.Length > 0 && args[0] == "--help")
            {
                Console.WriteLine("Usage: Mag-ACClient [--dats folder] [--block A9B4] [--radius 1] [--pos x,y,z] [--yaw r] [--pitch r] [--screenshot file.png]");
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
                        var xyz = value.Split(',');
                        options.CameraPosition = new Vector3(float.Parse(xyz[0], CultureInfo.InvariantCulture), float.Parse(xyz[1], CultureInfo.InvariantCulture), float.Parse(xyz[2], CultureInfo.InvariantCulture));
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
                    default:
                        throw new ArgumentException("Unknown option " + args[i]);
                }
            }

            options.BlockX = block >> 8;
            options.BlockY = block & 0xFF;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            DatManager.Initialize(dats, true);
            new TerrainViewer(options).Run();
        }
    }
}
