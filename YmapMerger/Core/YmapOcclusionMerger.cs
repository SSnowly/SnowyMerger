using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;

namespace YmapMerger.Core
{
    public static class YmapOcclusionMerger
    {
        public static byte[]? Merge(
            string baseName,
            List<YmapFile> modYmaps,
            YmapFile? vanilla,
            Action<string> log)
        {
            if (modYmaps.Count == 0) return null;

            // Template: vanilla when available, otherwise first mod.
            var template = vanilla ?? modYmaps[0];

            // Seed the merged sets from vanilla (or first mod when no vanilla).
            var seenBoxes   = new HashSet<(short, short, short, short, short, short, short, short)>();
            var mergedBoxes = new List<YmapBoxOccluder>();
            var seenModels   = new HashSet<string>();
            var mergedModels = new List<YmapOccludeModel>();

            void AddBoxes(YmapBoxOccluder[]? boxes)
            {
                if (boxes == null) return;
                foreach (var box in boxes)
                {
                    var b   = box._Box;
                    var key = (b.iCenterX, b.iCenterY, b.iCenterZ, b.iCosZ,
                               b.iLength,  b.iWidth,   b.iHeight,  b.iSinZ);
                    if (seenBoxes.Add(key))
                        mergedBoxes.Add(box);
                }
            }

            void AddModels(YmapOccludeModel[]? models)
            {
                if (models == null) return;
                foreach (var model in models)
                {
                    string key = model.Data != null
                        ? Convert.ToHexString(model.Data)
                        : string.Empty;
                    if (seenModels.Add(key))
                        mergedModels.Add(model);
                }
            }

            // Seed from vanilla baseline first.
            if (vanilla != null)
            {
                AddBoxes(vanilla.BoxOccluders);
                AddModels(vanilla.OccludeModels);
            }

            int baseBoxes  = mergedBoxes.Count;
            int baseModels = mergedModels.Count;

            // Union in every mod's occluders.
            foreach (var ymap in modYmaps)
            {
                AddBoxes(ymap.BoxOccluders);
                AddModels(ymap.OccludeModels);
            }

            log($"  [{baseName}] occluders — boxes: {mergedBoxes.Count} (+{mergedBoxes.Count - baseBoxes})  " +
                $"models: {mergedModels.Count} (+{mergedModels.Count - baseModels})");

            // Build the merged ymap from the template.
            var merged = template;
            merged.Name = baseName + ".ymap";
            merged.BoxOccluders  = mergedBoxes.Count  > 0 ? mergedBoxes.ToArray()  : null;
            merged.OccludeModels = mergedModels.Count > 0 ? mergedModels.ToArray() : null;
            merged.BuildBoxOccluders();

            return merged.Save();
        }
    }
}
