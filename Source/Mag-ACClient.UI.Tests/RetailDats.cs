using System;
using System.IO;
using System.Text;

using ACE.DatLoader;

namespace Mag_ACClient.UI.Tests
{
    /// <summary>
    /// The End of Retail dats that the tests read their layouts, strings and art from, in a Dats folder in or above the test program's (as the repository's junction is).
    /// </summary>
    internal static class RetailDats
    {
        /// <summary>
        /// Loads the dats once. False when there are none, and the test is then inconclusive.
        /// </summary>
        internal static bool TryLoad()
        {
            if (DatManager.PortalDat != null && DatManager.LanguageDat != null)
                return true;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var dats = Path.Combine(dir.FullName, "Dats");
                if (File.Exists(Path.Combine(dats, "client_portal.dat")) && File.Exists(Path.Combine(dats, "client_local_English.dat")))
                {
                    DatManager.Initialize(dats, true);
                    return DatManager.PortalDat != null && DatManager.LanguageDat != null;
                }
            }

            return false;
        }
    }
}
