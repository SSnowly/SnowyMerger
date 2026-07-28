using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace YmapMerger.Core
{
    public static class Updater
    {
        public const string CurrentVersion = "1.1.0";

        private const string ApiBase = "https://api.github.com/repos/SSnowly/SnowyMerger";

        public static async Task<(bool available, string tag, string downloadUrl)> CheckAsync()
        {
            try
            {
                var json = await GetAsync($"{ApiBase}/releases/latest").ConfigureAwait(false);
                string tag = ExtractString(json, "tag_name");
                string zipUrl = ExtractAssetUrl(json);
                if (string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(zipUrl))
                    return (false, string.Empty, string.Empty);
                bool newer = IsNewer(tag.TrimStart('v'), CurrentVersion);
                return (newer, tag, zipUrl);
            }
            catch { return (false, string.Empty, string.Empty); }
        }

        public static async Task<string> GetChangelogHtmlAsync(string fromVersion, string toVersion)
        {
            try
            {
                // fromVersion empty = fresh install, nothing to show
                if (string.IsNullOrEmpty(fromVersion)) return string.Empty;

                var json = await GetAsync(
                    $"{ApiBase}/compare/v{fromVersion}...v{toVersion}").ConfigureAwait(false);

                var commits = ExtractCommitMessages(json);
                if (commits.Count == 0) return string.Empty;

                return BuildHtml(toVersion, commits);
            }
            catch { return string.Empty; }
        }

        public static async Task DownloadAndInstallAsync(string zipUrl, Action<int> progress)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "SnowyMergerUpdate");
            string zipPath = Path.Combine(Path.GetTempPath(), "SnowyMergerUpdate.zip");

            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            Directory.CreateDirectory(tempDir);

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

            using (var zip = ZipFile.OpenRead(zipPath))
                foreach (var entry in zip.Entries)
                {
                    string dest = Path.Combine(tempDir, entry.FullName);
                    if (entry.Name == string.Empty) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            File.Delete(zipPath);

            string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string exeName = Process.GetCurrentProcess().ProcessName + ".exe";
            string batPath = Path.Combine(Path.GetTempPath(), "snowy_update.bat");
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

        private static async Task<string> GetAsync(string url)
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "SnowyMerger-Updater");
            return await client.GetStringAsync(url).ConfigureAwait(false);
        }

        private static List<string> ExtractCommitMessages(string json)
        {
            var results = new List<string>();
            int commitsStart = json.IndexOf("\"commits\":", StringComparison.Ordinal);
            if (commitsStart < 0) return results;

            int pos = commitsStart;
            while (true)
            {
                // Find "message": within the commits block
                int mi = json.IndexOf("\"message\":", pos, StringComparison.Ordinal);
                if (mi < 0) break;
                pos = mi + 10;

                int q1 = json.IndexOf('"', pos);
                if (q1 < 0) break;
                pos = q1 + 1;

                // Read until unescaped closing quote
                var sb = new StringBuilder();
                while (pos < json.Length)
                {
                    char c = json[pos++];
                    if (c == '\\' && pos < json.Length)
                    {
                        char esc = json[pos++];
                        switch (esc)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 'r': break;
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            default: sb.Append(esc); break;
                        }
                    }
                    else if (c == '"') break;
                    else sb.Append(c);
                }

                string subject = sb.ToString().Split('\n')[0].Trim();
                if (!string.IsNullOrWhiteSpace(subject))
                    results.Add(subject);
            }
            return results;
        }

        private static string BuildHtml(string version, List<string> commits)
        {
            var sb = new StringBuilder();
            sb.Append(@"<html><head><meta http-equiv='X-UA-Compatible' content='IE=11'>
<style>
* { box-sizing: border-box; margin: 0; padding: 0; }
body { background: #12121a; color: #e1e1e6; font-family: 'Segoe UI', sans-serif;
       font-size: 13px; padding: 16px; line-height: 1.6; }
h2 { font-size: 15px; font-weight: 600; color: #ffffff; margin-bottom: 14px; }
ul { padding-left: 18px; }
li { margin: 6px 0; color: #c8c8d0; }
</style></head><body>");
            sb.Append($"<h2>What's New in v{version}</h2><ul>");
            foreach (var c in commits)
                sb.Append($"<li>{WebUtility.HtmlEncode(c)}</li>");
            sb.Append("</ul></body></html>");
            return sb.ToString();
        }

        private static string FindAppDir(string root)
        {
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

        private static string ExtractString(string json, string key)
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
            int assets = json.IndexOf("\"assets\"", StringComparison.Ordinal);
            if (assets < 0) return string.Empty;
            return ExtractString(json.Substring(assets), "browser_download_url");
        }
    }
}
