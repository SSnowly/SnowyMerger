using CodeWalker.GameFiles;
using System.Collections.Generic;

namespace YmapMerger.Models
{
    public enum FileDiffKind { Added, Removed, Modified }

    public class BoundChildDiff
    {
        public FileDiffKind Kind { get; }
        public Bounds Child { get; }
        public ulong ChildHash { get; }

        public BoundChildDiff(FileDiffKind kind, Bounds child, ulong hash)
        {
            Kind = kind;
            Child = child;
            ChildHash = hash;
        }
    }

    public class YdrDiff
    {
        public string Name { get; }
        public bool ChangedFromVanilla { get; }
        public string SourcePath { get; }

        public YdrDiff(string name, bool changed, string sourcePath)
        {
            Name = name;
            ChangedFromVanilla = changed;
            SourcePath = sourcePath;
        }
    }

    public class YbnMergeResult
    {
        public List<Bounds> Children { get; } = new();
        public List<(ulong hash, Bounds fromA, Bounds fromB)> Conflicts { get; } = new();
    }

    public class YdrMergeResult
    {
        public Dictionary<string, string> Winners { get; } = new(System.StringComparer.OrdinalIgnoreCase);
        public List<(string name, string pathA, string pathB)> Conflicts { get; } = new();
        // Model-level merged drawables (preferred over Winners when present)
        public Dictionary<string, byte[]> Merged { get; } = new(System.StringComparer.OrdinalIgnoreCase);
    }

    public class MetaFileMergeResult
    {
        // filename (e.g. "gta5.meta") -> merged XML string
        public Dictionary<string, string> Merged { get; } = new(System.StringComparer.OrdinalIgnoreCase);
        public List<(string name, int count)> Conflicts { get; } = new();
    }

    public class YmtMergeResult
    {
        // stem name -> merged RSC7 bytes
        public Dictionary<string, byte[]> Merged { get; } = new(System.StringComparer.OrdinalIgnoreCase);
        public List<string> Conflicts { get; } = new();
    }

    public class HeightmapMergeResult
    {
        public byte[]? MergedData { get; set; }
        public List<string> ConflictingPaths { get; } = new();
    }
}
