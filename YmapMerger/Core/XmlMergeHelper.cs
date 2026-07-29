using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace YmapMerger.Core
{
    // Shared helpers for XML-round-trip merge (YBN + YDR).
    internal static class XmlMergeHelper
    {
        // SHA-256 of the node's InnerXml — used as a stable identity key across documents.
        public static string HashNode(XmlNode node)
        {
            using var sha = SHA256.Create();
            var bytes = Encoding.UTF8.GetBytes(node.InnerXml);
            return Convert.ToBase64String(sha.ComputeHash(bytes));
        }

        // Strip whitespace runs so shader/bounds XML can be compared across re-serialisations.
        public static string Normalize(string xml) =>
            Regex.Replace(xml.Trim(), @"\s+", " ");
    }
}
