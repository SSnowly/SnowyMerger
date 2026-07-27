using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace YmapMerger.Core
{
    public static class Updater
    {
        public const string CurrentVersion = "1.0.5";

        private const string ApiUrl =
            "https://api.github.com/repos/SSnowly/SnowyMerger/releases/latest";

        public static async Task<(bool available, string tag, string downloadUrl)> CheckAsync()
        {
            try
            {
                using var client = new HttpClient();
                client.DefaultRequestHeaders.Add("User-Agent", "SnowyMerger-Updater");
                var json = await client.GetStringAsync(ApiUrl).ConfigureAwait(false);

                // Parse just tag_name and assets[0].browser_download_url from the JSON
                // without pulling in a full JSON library.
                string tag = ExtractJsonString(json, "tag_name");
                string zipUrl = ExtractAssetUrl(json);

                if (string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(zipUrl))
                    return (false, string.Empty, string.Empty);

                bool newer = IsNewer(tag.TrimStart('v'), CurrentVersion);
                return (newer, tag, zipUrl);
            }
            catch
            {
                return (false, string.Empty, string.Empty);
            }
        }

        public static async Task<string> GetReleaseNotesAsync(string tag)
        {
            try
            {
                using var client = new HttpClient();
                client.DefaultRequestHeaders.Add("User-Agent", "SnowyMerger-Updater");
                var json = await client.GetStringAsync(
                    $"https://api.github.com/repos/SSnowly/SnowyMerger/releases/tags/v{tag}")
                    .ConfigureAwait(false);
                return ExtractJsonString(json, "body").Replace("\\r\\n", "\n").Replace("\\n", "\n");
            }
            catch { return string.Empty; }
        }

        public static async Task DownloadAndInstallAsync(string zipUrl, Action<int> progress)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SnowyMergerUpdate");
            string zipPath = Path.Combine(Path.GetTempPath(), "SnowyMergerUpdate.zip");

            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            Directory.CreateDirectory(tempDir);

            // Download
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "SnowyMerger-Updater");
            using var response = await client.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            long total = response.Content.Headers.ContentLength ?? -1;
            using (var src = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var dst = File.Create(zipPath))
            {
                var buf = new byte[81920];
                long read = 0;
                int n;
                while ((n = await src.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf, 0, n).ConfigureAwait(false);
                    read += n;
                    if (total > 0) progress((int)(read * 100 / total));
                }
            }

            progress(100);

            // Extract (overwrite existing files)
            using (var zip = ZipFile.OpenRead(zipPath))
                foreach (var entry in zip.Entries)
                {
                    string dest = Path.Combine(tempDir, entry.FullName);
                    if (entry.Name == string.Empty) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            File.Delete(zipPath);

            // Drop and launch the updater bat
            string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string exeName = Process.GetCurrentProcess().ProcessName + ".exe";
            string batPath = Path.Combine(Path.GetTempPath(), "snowy_update.bat");

            // Find the actual app files — may be in a sub-folder inside the zip
            string sourceDir = FindAppDir(tempDir);

            File.WriteAllText(batPath,
                $"@echo off\r\n" +
                $"timeout /t 2 /nobreak >nul\r\n" +
                $"xcopy /E /Y /I \"{sourceDir}\\*\" \"{appDir}\\\"\r\n" +
                $"start \"\" \"{appDir}\\{exeName}\"\r\n" +
                $"del \"%~f0\"\r\n",
                Encoding.ASCII);

            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{batPath}\"")
            {
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
            });
        }

        private static string FindAppDir(string root)
        {
            // If the zip contained a single sub-folder, use that; otherwise use root.
            var dirs = Directory.GetDirectories(root);
            if (dirs.Length == 1 && Directory.GetFiles(root).Length == 0)
                return dirs[0];
            return root;
        }

        private static bool IsNewer(string remote, string local)
        {
            if (Version.TryParse(remote, out var r) && Version.TryParse(local, out var l))
                return r > l;
            return string.Compare(remote, local, StringComparison.Ordinal) > 0;
        }

        private static string ExtractJsonString(string json, string key)
        {
            string search = $"\"{key}\"";
            int ki = json.IndexOf(search, StringComparison.Ordinal);
            if (ki < 0) return string.Empty;
            int colon = json.IndexOf(':', ki + search.Length);
            if (colon < 0) return string.Empty;
            int q1 = json.IndexOf('"', colon + 1);
            if (q1 < 0) return string.Empty;
            int q2 = json.IndexOf('"', q1 + 1);
            if (q2 < 0) return string.Empty;
            return json.Substring(q1 + 1, q2 - q1 - 1);
        }

        private static string ExtractAssetUrl(string json)
        {
            // Find "browser_download_url" inside the "assets" array
            int assets = json.IndexOf("\"assets\"", StringComparison.Ordinal);
            if (assets < 0) return string.Empty;
            return ExtractJsonString(json.Substring(assets), "browser_download_url");
        }
    }
}
