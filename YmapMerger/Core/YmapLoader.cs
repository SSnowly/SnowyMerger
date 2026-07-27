using CodeWalker.GameFiles;
using System;
using System.IO;
using System.Xml;

namespace YmapMerger.Core
{
    public static class YmapLoader
    {
        // RSC7 magic: bytes 52 53 43 37
        private static readonly byte[] RscMagic = { 0x52, 0x53, 0x43, 0x37 };
        // FXAP: FiveM asset protection header
        private static readonly byte[] FxapMagic = { (byte)'F', (byte)'X', (byte)'A', (byte)'P' };

        public static bool IsFxapProtected(string path)
        {
            try
            {
                using var fs = File.OpenRead(path);
                var buf = new byte[4];
                return fs.Read(buf, 0, 4) == 4
                    && buf[0] == FxapMagic[0] && buf[1] == FxapMagic[1]
                    && buf[2] == FxapMagic[2] && buf[3] == FxapMagic[3];
            }
            catch { return false; }
        }

        public static YmapFile Load(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            if (IsRscBinary(data)) return LoadBinary(data);
            if (IsXml(data)) return LoadXml(data, path);
            string hex = BitConverter.ToString(data, 0, Math.Min(16, data.Length));
            throw new InvalidDataException(
                $"Unknown ymap format for '{Path.GetFileName(path)}'. First bytes: {hex}");
        }

        private static bool IsRscBinary(byte[] data)
        {
            if (data.Length < 4) return false;
            return data[0] == RscMagic[0] && data[1] == RscMagic[1]
                && data[2] == RscMagic[2] && data[3] == RscMagic[3];
        }

        private static bool IsXml(byte[] data)
        {
            if (data.Length < 2) return false;
            // skip UTF-8 BOM (EF BB BF)
            int start = (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) ? 3 : 0;
            if (data.Length - start < 1) return false;
            // UTF-16 LE BOM: FF FE
            if (data.Length - start >= 2 && data[start] == 0xFF && data[start + 1] == 0xFE)
                return true;
            return data[start] == '<';
        }

        private static YmapFile LoadBinary(byte[] data)
        {
            var ymap = new YmapFile();
            ymap.Load(data);
            return ymap;
        }

        private static YmapFile LoadXml(byte[] data, string path)
        {
            var doc = new XmlDocument();
            using var ms = new MemoryStream(data);
            doc.Load(ms);
            byte[] rscData = XmlMeta.GetData(doc, MetaFormat.RSC, path);
            var ymap = new YmapFile();
            ymap.Load(rscData);
            return ymap;
        }
    }
}
