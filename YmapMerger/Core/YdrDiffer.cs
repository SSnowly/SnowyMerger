using System.IO;
using System.Security.Cryptography;
using YmapMerger.Models;

namespace YmapMerger.Core
{
    // YDR: whole-file diff — if a mod's copy differs from vanilla it gets included; two mods changing the same file = last wins.
    public static class YdrDiffer
    {
        public static YdrDiff Diff(string modPath, string? vanillaPath)
        {
            string name = Path.GetFileNameWithoutExtension(modPath);
            if (vanillaPath == null || !File.Exists(vanillaPath))
                return new YdrDiff(name, true, modPath);

            bool changed = !FilesIdentical(modPath, vanillaPath);
            return new YdrDiff(name, changed, modPath);
        }

        public static YdrMergeResult Merge(
            System.Collections.Generic.List<YdrDiff> diffsA,
            System.Collections.Generic.List<YdrDiff> diffsB)
        {
            var result = new YdrMergeResult();

            foreach (var d in diffsA)
                if (d.ChangedFromVanilla)
                    result.Winners[d.Name] = d.SourcePath;

            foreach (var d in diffsB)
            {
                if (!d.ChangedFromVanilla) continue;
                if (result.Winners.TryGetValue(d.Name, out string? existing))
                {
                    result.Conflicts.Add((d.Name, existing, d.SourcePath));
                    result.Winners[d.Name] = d.SourcePath; // B wins
                }
                else
                {
                    result.Winners[d.Name] = d.SourcePath;
                }
            }

            return result;
        }

        private static bool FilesIdentical(string a, string b)
        {
            using var sha = SHA256.Create();
            return HashFile(sha, a) == HashFile(sha, b);
        }

        private static string HashFile(SHA256 sha, string path)
        {
            using var fs = File.OpenRead(path);
            return System.Convert.ToBase64String(sha.ComputeHash(fs));
        }
    }
}
