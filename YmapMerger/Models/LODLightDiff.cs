using CodeWalker.GameFiles;

namespace YmapMerger.Models
{
    public enum LODLightDiffKind { Added, Removed, Modified }

    public struct LODLightEntry
    {
        public uint Hash;
        public MetaVECTOR3 Direction;
        public float Falloff;
        public float FalloffExponent;
        public uint TimeAndStateFlags;
        public byte ConeInnerAngle;
        public byte ConeOuterAngleOrCapExt;
        public byte CoronaIntensity;
    }

    public class LODLightDiff
    {
        public LODLightDiffKind Kind { get; }
        public uint Hash { get; }
        public LODLightEntry Entry { get; }

        public LODLightDiff(LODLightDiffKind kind, uint hash, LODLightEntry entry)
        {
            Kind = kind;
            Hash = hash;
            Entry = entry;
        }
    }

    public struct DistantLODLightEntry
    {
        public MetaVECTOR3 Position;
        public uint Colour;
    }

    public class DistantLODLightDiff
    {
        public LODLightDiffKind Kind { get; }
        public (int, int, int) Key { get; }
        public DistantLODLightEntry Entry { get; }

        public DistantLODLightDiff(LODLightDiffKind kind, (int, int, int) key, DistantLODLightEntry entry)
        {
            Kind = kind;
            Key = key;
            Entry = entry;
        }
    }
}
