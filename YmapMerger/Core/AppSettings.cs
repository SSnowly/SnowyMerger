using System;
using System.Collections.Generic;
using System.IO;

namespace YmapMerger.Core
{
    public class AppSettings
    {
        private static readonly string SettingsPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "settings.cfg");

        public string GtaPath { get; set; } = "";
        public string MapsFolder { get; set; } = "";
        public string OutputFolder { get; set; } = "";
        public string LastSeenVersion { get; set; } = "";

        public static AppSettings Load()
        {
            var s = new AppSettings();
            if (!File.Exists(SettingsPath)) return s;

            foreach (var line in File.ReadAllLines(SettingsPath))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "GtaPath":          s.GtaPath = val; break;
                    case "MapsFolder":       s.MapsFolder = val; break;
                    case "OutputFolder":     s.OutputFolder = val; break;
                    case "LastSeenVersion":  s.LastSeenVersion = val; break;
                }
            }
            return s;
        }

        public void Save()
        {
            File.WriteAllLines(SettingsPath, new[]
            {
                $"GtaPath={GtaPath}",
                $"MapsFolder={MapsFolder}",
                $"OutputFolder={OutputFolder}",
                $"LastSeenVersion={LastSeenVersion}",
            });
        }
    }
}
