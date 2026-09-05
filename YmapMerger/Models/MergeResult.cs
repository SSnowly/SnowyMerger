using CodeWalker.GameFiles;
using System.Collections.Generic;

namespace YmapMerger.Models
{
    public class MergeConflict
    {
        public (uint Arch, int Qx, int Qy) EntityHash { get; }
        public CEntityDef FromA { get; }
        public CEntityDef FromB { get; }
        public CEntityDef Resolved { get; set; }

        public MergeConflict((uint Arch, int Qx, int Qy) hash, CEntityDef a, CEntityDef b)
        {
            EntityHash = hash;
            FromA = a;
            FromB = b;
            Resolved = b; // default: B wins
        }
    }

    public class MergeResult
    {
        public List<CEntityDef> Entities { get; } = new();
        public List<MergeConflict> Conflicts { get; } = new();
        public string SourceMapA { get; set; } = "";
        public string SourceMapB { get; set; } = "";
    }
}
