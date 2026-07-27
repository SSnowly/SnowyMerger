using CodeWalker.GameFiles;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YmapMerger.Core
{
    public static class YmtScenarioMerger
    {
        // Distance within which two scenario points are considered duplicates (world units)
        private const float DedupRadius = 0.1f;

        public static bool IsScenarioYmt(string path)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                if (!IsRsc7(bytes)) return false;
                var ymt = Load(bytes);
                return ymt?.ContentType == YmtFileContentType.ScenarioPointRegion;
            }
            catch { return false; }
        }

        // Merge all copies of the same scenario .ymt file into one RSC7 byte array.
        // Strategy: union of all MCScenarioPoints by position (within DedupRadius).
        public static byte[]? Merge(IEnumerable<string> paths, Action<string> log)
        {
            var ymts = new List<YmtFile>();
            foreach (var p in paths)
            {
                try
                {
                    var ymt = Load(File.ReadAllBytes(p));
                    if (ymt?.ContentType == YmtFileContentType.ScenarioPointRegion &&
                        ymt.ScenarioRegion?.Region?.Points != null)
                        ymts.Add(ymt);
                    else
                        log($"  [ymt] {Path.GetFileName(p)}: not a scenario region, skipping");
                }
                catch (Exception ex) { log($"  [ymt] {Path.GetFileName(p)}: load failed — {ex.Message}"); }
            }

            if (ymts.Count == 0) return null;
            if (ymts.Count == 1) return ymts[0].ScenarioRegion!.Save();

            var baseYmt = ymts[0];
            var baseRegion = baseYmt.CScenarioPointRegion!;
            var baseContainer = baseRegion.Points!;

            // Build a spatial set of existing positions for dedup
            var existing = new List<Vector3>();
            if (baseContainer.MyPoints != null)
                foreach (var pt in baseContainer.MyPoints)
                    existing.Add(pt.Position);

            int added = 0;
            for (int i = 1; i < ymts.Count; i++)
            {
                var srcPoints = ymts[i].CScenarioPointRegion?.Points?.MyPoints;
                if (srcPoints == null) continue;
                foreach (var srcPt in srcPoints)
                {
                    if (!IsDuplicate(srcPt.Position, existing))
                    {
                        var copy = new MCScenarioPoint(baseRegion, srcPt);
                        baseContainer.AddMyPoint(copy);
                        existing.Add(srcPt.Position);
                        added++;
                    }
                }
            }
            log($"  [ymt] merged {ymts.Count} files, added {added} extra scenario point(s)");

            return baseYmt.ScenarioRegion!.Save();
        }

        private static bool IsDuplicate(Vector3 pos, List<Vector3> existing)
        {
            foreach (var e in existing)
                if (Vector3.Distance(pos, e) < DedupRadius)
                    return true;
            return false;
        }

        private static YmtFile Load(byte[] data)
        {
            var ymt = new YmtFile();
            ymt.Load(data);
            return ymt;
        }

        private static bool IsRsc7(byte[] data) =>
            data.Length >= 4 &&
            data[0] == 0x52 && data[1] == 0x53 && data[2] == 0x43 && data[3] == 0x37;
    }
}
