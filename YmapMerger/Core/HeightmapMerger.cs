using CodeWalker.GameFiles;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;

namespace YmapMerger.Core
{
    public static class HeightmapMerger
    {
        // Merge multiple heightmap.dat files into one.
        // Computes the union bounding box, then takes the highest MaxHeight per cell.
        // Cells with no data from any mod stay zero (game uses vanilla heightmap there).
        public static byte[]? Merge(IEnumerable<string> paths, Action<string> log)
        {
            var files = new List<HeightmapFile>();
            foreach (var p in paths)
            {
                try
                {
                    var hm = new HeightmapFile();
                    hm.Load(File.ReadAllBytes(p), null);
                    if (hm.MaxHeights == null) { log($"  [heightmap] {p}: no height data, skipping"); continue; }
                    files.Add(hm);
                }
                catch (Exception ex) { log($"  [heightmap] {Path.GetFileName(p)}: load failed — {ex.Message}"); }
            }

            if (files.Count == 0) return null;
            if (files.Count == 1) return files[0].Save();

            // Compute union bounding box across all files
            var bbMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var bbMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var f in files)
            {
                bbMin = Vector3.Min(bbMin, f.BBMin);
                bbMax = Vector3.Max(bbMax, f.BBMax);
            }

            // Determine output resolution from the first file (meters per cell)
            var ref0 = files[0];
            float resX = (ref0.BBMax.X - ref0.BBMin.X) / ref0.Width;
            float resZ = (ref0.BBMax.Z - ref0.BBMin.Z) / ref0.Height;
            if (resX <= 0 || resZ <= 0) resX = resZ = 1;

            ushort outW = (ushort)Math.Max(1, (int)Math.Ceiling((bbMax.X - bbMin.X) / resX));
            ushort outH = (ushort)Math.Max(1, (int)Math.Ceiling((bbMax.Z - bbMin.Z) / resZ));

            var maxH = new byte[outW * outH];
            var minH = new byte[outW * outH];

            foreach (var f in files)
            {
                float fResX = (f.BBMax.X - f.BBMin.X) / f.Width;
                float fResZ = (f.BBMax.Z - f.BBMin.Z) / f.Height;
                if (fResX <= 0 || fResZ <= 0) continue;

                for (int y = 0; y < f.Height; y++)
                {
                    for (int x = 0; x < f.Width; x++)
                    {
                        int srcIdx = y * f.Width + x;
                        byte srcMax = f.MaxHeights[srcIdx];
                        byte srcMin = (f.MinHeights != null && f.MinHeights.Length > srcIdx) ? f.MinHeights[srcIdx] : srcMax;
                        if (srcMax == 0 && srcMin == 0) continue;

                        // World centre of source cell
                        float wx = f.BBMin.X + (x + 0.5f) * fResX;
                        float wz = f.BBMin.Z + (y + 0.5f) * fResZ;

                        // Destination cell
                        int dx = (int)((wx - bbMin.X) / resX);
                        int dz = (int)((wz - bbMin.Z) / resZ);
                        if (dx < 0 || dx >= outW || dz < 0 || dz >= outH) continue;

                        int dstIdx = dz * outW + dx;
                        if (srcMax > maxH[dstIdx]) maxH[dstIdx] = srcMax;
                        if (minH[dstIdx] == 0 || srcMin < minH[dstIdx]) minH[dstIdx] = srcMin;
                    }
                }
            }

            log($"  [heightmap] merged {files.Count} files into {outW}×{outH} grid");

            var merged = new HeightmapFile();
            merged.Magic = ref0.Magic;
            merged.VersionMajor = ref0.VersionMajor;
            merged.VersionMinor = ref0.VersionMinor;
            merged.Compressed = ref0.Compressed;
            merged.Endianess = ref0.Endianess;
            merged.Width = outW;
            merged.Height = outH;
            merged.BBMin = bbMin;
            merged.BBMax = bbMax;
            merged.MaxHeights = maxH;
            merged.MinHeights = minH;

            return merged.Save();
        }
    }
}
