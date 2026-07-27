using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace YmapMerger.Core
{
    public static class MetaMerger
    {
        // Merge multiple copies of a list-based XML meta file (gta5.meta, water.xml, etc.).
        // For each top-level array node that holds <Item> children, unions all items
        // and deduplicates by <filename> text (or full serialized content as fallback).
        public static string Merge(IEnumerable<string> paths)
        {
            var docs = new List<XmlDocument>();
            foreach (var p in paths)
            {
                var doc = new XmlDocument();
                doc.Load(p);
                docs.Add(doc);
            }
            if (docs.Count == 0) return string.Empty;

            // Use first doc as the base and merge all others into it
            var baseDoc = docs[0];
            var root = baseDoc.DocumentElement!;

            for (int di = 1; di < docs.Count; di++)
            {
                var otherRoot = docs[di].DocumentElement!;
                MergeRoots(baseDoc, root, otherRoot);
            }

            var sb = new StringBuilder();
            var settings = new XmlWriterSettings
            {
                Indent = true,
                IndentChars = "  ",
                Encoding = Encoding.UTF8,
                OmitXmlDeclaration = false,
            };
            using (var writer = XmlWriter.Create(sb, settings))
                baseDoc.Save(writer);

            return sb.ToString();
        }

        private static void MergeRoots(XmlDocument baseDoc, XmlElement baseRoot, XmlElement otherRoot)
        {
            foreach (XmlNode otherChild in otherRoot.ChildNodes)
            {
                if (otherChild is not XmlElement otherElem) continue;

                // Only merge array nodes (nodes whose children are all <Item> elements)
                if (!IsItemArray(otherElem)) continue;

                XmlElement? baseElem = baseRoot[otherElem.Name];
                if (baseElem == null)
                {
                    // Array node didn't exist in base — import it wholesale
                    baseRoot.AppendChild(baseDoc.ImportNode(otherElem, true));
                    continue;
                }

                // Build a set of existing item keys from the base array
                var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (XmlNode bn in baseElem.ChildNodes)
                    if (bn is XmlElement be)
                        existing.Add(ItemKey(be));

                // Append items from the other doc that aren't already present
                foreach (XmlNode on in otherElem.ChildNodes)
                {
                    if (on is not XmlElement oe) continue;
                    string key = ItemKey(oe);
                    if (!existing.Contains(key))
                    {
                        baseElem.AppendChild(baseDoc.ImportNode(oe, true));
                        existing.Add(key);
                    }
                }
            }
        }

        private static bool IsItemArray(XmlElement elem)
        {
            foreach (XmlNode child in elem.ChildNodes)
                if (child is XmlElement e && e.Name == "Item")
                    return true;
            return false;
        }

        // Key used for deduplication: prefer <filename> child text, fall back to full content
        private static string ItemKey(XmlElement item)
        {
            var filename = item["filename"];
            if (filename != null) return filename.InnerText.Trim();
            var name = item["name"];
            if (name != null) return name.InnerText.Trim();
            return item.OuterXml;
        }
    }
}
