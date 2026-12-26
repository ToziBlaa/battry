using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BatterieWidget
{
    /// <summary>Installe toute seule la dernière release publiée sur GitHub.</summary>
    static class Updater
    {
        const string RELEASES = "https://github.com/ToziBlaa/battry/releases";

        public static Version Current
        {
            get { Version v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); }
        }

        static readonly string Downloads = Path.Combine(Path.GetTempPath(), "battry-update");

        /// <summary>Seule la copie installée se met à jour, pas une compilation de travail.</summary>
        static bool Installed()
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\battry\");
            return Application.ExecutablePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
        }

        public static void Check()
        {
            if (!Installed()) return;
            try
            {
                Cleanup();
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2

                Version latest = LatestVersion();
                if (latest == null || latest <= Current || TriedRecently(latest)) return;

                Directory.CreateDirectory(Downloads);
                string file = Path.Combine(Downloads, "battry-setup-" + latest + ".exe");
                using (var client = new WebClient())
                {
                    client.Headers[HttpRequestHeader.UserAgent] = "battry";
                    client.DownloadFile(RELEASES + "/download/v" + latest + "/battry-setup.exe", file);
                }

                // Le fichier reçu doit bien être la version annoncée.
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(file);
                if (new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart) != latest) return;

                Process.Start(new ProcessStartInfo(file, "/update") { UseShellExecute = false });
            }
            catch (Exception) { /* hors ligne ou GitHub indisponible : on réessaiera */ }
        }

        // GitHub redirige /releases/latest vers /releases/tag/vX.Y.Z.
        static Version LatestVersion()
        {
            var request = (HttpWebRequest)WebRequest.Create(RELEASES + "/latest");
            request.Method = "HEAD";
            request.AllowAutoRedirect = false;
            request.UserAgent = "battry";
            request.Timeout = 15000;
            using (WebResponse response = request.GetResponse())
            {
                string location = response.Headers["Location"] ?? "";
                int at = location.LastIndexOf("/tag/v", StringComparison.Ordinal);
                Version v;
                if (at < 0 || !Version.TryParse(location.Substring(at + 6), out v) || v.Build < 0) return null;
                return new Version(v.Major, v.Minor, v.Build);
            }
        }

        // Si une installation échoue, on attend avant de retenter la même version.
        static bool TriedRecently(Version version)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(TaskbarWidget.SETTINGS_KEY))
            {
                long when;
                long.TryParse(key.GetValue("UpdateTime", "0") as string, out when);
                if (version.ToString() == key.GetValue("UpdateVersion") as string &&
                    DateTime.UtcNow.Ticks - when < TimeSpan.FromHours(6).Ticks) return true;
                key.SetValue("UpdateVersion", version.ToString());
                key.SetValue("UpdateTime", DateTime.UtcNow.Ticks.ToString());
                return false;
            }
        }

        static void Cleanup()
        {
            if (!Directory.Exists(Downloads)) return;
            foreach (string file in Directory.GetFiles(Downloads, "battry-setup-*.exe"))
            {
                try { File.Delete(file); }
                catch (Exception) { /* encore en cours d'exécution */ }
            }
        }
    }
}
