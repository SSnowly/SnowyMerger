using CodeWalker.GameFiles;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YmapMerger.Core
{
    public class VanillaExtractor
    {
        public static string? TryFindGtaPath()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Rockstar Games\Grand Theft Auto V");
                var path = key?.GetValue("InstallFolder") as string;
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) return path;
            }
            catch { }

            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\EpicGames\GTA5");
                var path = key?.GetValue("AppDataPath") as string;
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) return path;
            }
            catch { }

            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                var candidate = Path.Combine(drive.RootDirectory.FullName, @"SteamLibrary\steamapps\common\Grand Theft Auto V");
                if (Directory.Exists(candidate)) return candidate;
                candidate = Path.Combine(drive.RootDirectory.FullName, @"Program Files (x86)\Steam\steamapps\common\Grand Theft Auto V");
                if (Directory.Exists(candidate)) return candidate;
            }

            return null;
        }

        private static readonly string[] SupportedExts = { ".ymap", ".ybn", ".ydr" };

        public static ExtractResult Extract(
            string gtaPath,
            IEnumerable<string> neededNameExts,
            string cacheDir,
            Action<string> onStatus,
            Action<string> onError)
        {
            var result = new ExtractResult();
            Directory.CreateDirectory(cacheDir);

            var needed = new HashSet<string>(neededNameExts, StringComparer.OrdinalIgnoreCase);

            // Check if every needed file is already cached; skip GTA RPF scan if so.
            bool allCached = true;
            foreach (var nameExt in needed)
            {
                string ext = Path.GetExtension(nameExt).ToLowerInvariant();
                string subDir = Path.Combine(cacheDir, ext.TrimStart('.'));
                string outPath = Path.Combine(subDir, nameExt);
                if (!File.Exists(outPath)) { allCached = false; break; }
                result.Extracted[nameExt] = outPath;
            }
            if (allCached) return result;
            result.Extracted.Clear();

            onStatus("Loading GTA encryption keys…");
            GTA5Keys.LoadFromPath(gtaPath, false);

            onStatus("Scanning GTA RPF files…");

            var rpfManager = new RpfManager();
            rpfManager.Init(gtaPath, false, onStatus, onError);

            onStatus("Searching for vanilla files…");

            foreach (var kvp in rpfManager.EntryDict)
            {
                string entryPath = kvp.Key;
                string ext = Path.GetExtension(entryPath).ToLowerInvariant();

                if (!Array.Exists(SupportedExts, e => e == ext))
                    continue;

                string entryName = Path.GetFileNameWithoutExtension(entryPath);

                if (!needed.Contains(entryName + ext))
                    continue;

                // Use per-extension sub-folder so names don't collide
                string subDir = Path.Combine(cacheDir, ext.TrimStart('.'));
                Directory.CreateDirectory(subDir);

                string outPath = Path.Combine(subDir, entryName + ext);

                if (File.Exists(outPath))
                {
                    result.Extracted[entryName + ext] = outPath;
                    continue;
                }

                try
                {
                    var entry = kvp.Value as RpfFileEntry;
                    if (entry == null) continue;

                    // ExtractFile returns raw decompressed struct data (no RSC7 header).
                    // We must load via the entry overload so CW builds the object correctly,
                    // then re-save to get a proper RSC7 file we can load later with Load(byte[]).
                    byte[] rawData = entry.File.ExtractFile(entry);
                    if (rawData == null || rawData.Length == 0) continue;

                    byte[] rsc7Bytes = ReserializeToRsc7(entry, rawData, ext);
                    if (rsc7Bytes == null || rsc7Bytes.Length == 0) continue;

                    File.WriteAllBytes(outPath, rsc7Bytes);
                    result.Extracted[entryName + ext] = outPath;
                    onStatus($"Extracted: {entryName}{ext}");
                }
                catch (Exception ex)
                {
                    onError($"Failed to extract {entryPath}: {ex.Message}");
                }
            }

            foreach (var nameExt in needed)
                if (!result.Extracted.ContainsKey(nameExt))
                    result.Missing.Add(nameExt);

            return result;
        }

        private static byte[] ReserializeToRsc7(RpfFileEntry entry, byte[] rawData, string ext)
        {
            switch (ext)
            {
                case ".ymap":
                {
                    var f = new YmapFile();
                    f.Load(rawData, entry);
                    return f.Save();
                }
                case ".ybn":
                {
                    var f = new YbnFile();
                    f.Load(rawData, entry);
                    return f.Save();
                }
                case ".ydr":
                {
                    var f = new YdrFile();
                    f.Load(rawData, entry);
                    return f.Save();
                }
                default:
                    return rawData;
            }
        }
    }

    public class ExtractResult
    {
        public Dictionary<string, string> Extracted { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Missing { get; } = new();

        public string? GetPath(string name, string ext)
        {
            Extracted.TryGetValue(name + ext, out string? path);
            return path;
        }
    }
}
