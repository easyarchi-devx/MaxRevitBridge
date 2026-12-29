using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MaxRevitBridge
{
    public class LayerInfo
    {
        public string Layer;
        public int R, G, B, Transparency;
    }

    /// <summary>Reads the .mrmanifest text file written by MaxToRevit.ms.</summary>
    public class ModelManifest
    {
        public string Name = "";
        public string Category = "Furniture";
        public string DxfPath = "";
        public string ManifestPath = "";
        public long TrisBefore, TrisAfter;
        public double SizeX, SizeY, SizeZ;
        public List<LayerInfo> Layers = new List<LayerInfo>();

        /// <summary>layer name -> Revit project material chosen by the user (kept while the window stays open).</summary>
        public Dictionary<string, string> MaterialOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Dictionary<string, string>> SavedOverrides =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        public static ModelManifest Load(string path)
        {
            var m = new ModelManifest();
            m.ManifestPath = path;
            Dictionary<string, string> saved;
            if (SavedOverrides.TryGetValue(path, out saved)) m.MaterialOverrides = saved;
            else SavedOverrides[path] = m.MaterialOverrides;
            m.DxfPath = Path.ChangeExtension(path, ".dxf");
            m.Name = Path.GetFileNameWithoutExtension(path);

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();

                switch (key)
                {
                    case "name": if (val.Length > 0) m.Name = val; break;
                    case "category": if (val.Length > 0) m.Category = val; break;
                    case "tris_before": long.TryParse(val, out m.TrisBefore); break;
                    case "tris_after": long.TryParse(val, out m.TrisAfter); break;
                    case "size_mm":
                        string[] s = val.Split(',');
                        if (s.Length == 3)
                        {
                            double.TryParse(s[0], NumberStyles.Float, CultureInfo.InvariantCulture, out m.SizeX);
                            double.TryParse(s[1], NumberStyles.Float, CultureInfo.InvariantCulture, out m.SizeY);
                            double.TryParse(s[2], NumberStyles.Float, CultureInfo.InvariantCulture, out m.SizeZ);
                        }
                        break;
                    case "layer":
                        string[] p = val.Split('|');
                        if (p.Length == 5)
                        {
                            var li = new LayerInfo { Layer = p[0] };
                            int.TryParse(p[1], out li.R);
                            int.TryParse(p[2], out li.G);
                            int.TryParse(p[3], out li.B);
                            int.TryParse(p[4], out li.Transparency);
                            m.Layers.Add(li);
                        }
                        break;
                }
            }
            return m;
        }

        public static List<ModelManifest> LoadFolder(string dir)
        {
            var list = new List<ModelManifest>();
            if (!Directory.Exists(dir)) return list;
            foreach (string f in Directory.GetFiles(dir, "*.mrmanifest"))
            {
                try
                {
                    ModelManifest m = Load(f);
                    if (File.Exists(m.DxfPath)) list.Add(m);
                }
                catch { /* skip unreadable manifest */ }
            }
            return list;
        }

        public static string SafeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            s = s.Trim();
            return s.Length == 0 ? "Model" : s;
        }
    }
}
