using CodeWalker.GameFiles;
using System.Collections.Generic;

namespace YmapMerger.Models
{
    public enum FileDiffKind { Added, Removed, Modified }

    // YBN child bound diff entry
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

    // YDR is whole-file: just track whether it changed vs vanilla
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
        // name -> winning source path
        public Dictionary<string, string> Winners { get; } = new(System.StringComparer.OrdinalIgnoreCase);
        public List<(string name, string pathA, string pathB)> Conflicts { get; } = new();
    }
}
