using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NeonTxt
{
    public class AppSettings
    {
        public string NotesRoot { get; set; }
        public string Theme { get; set; }
        public double FontSize { get; set; }
        public string FontStyle { get; set; } // "Sans" or "Mono"
        public bool WordWrap { get; set; }
        public bool SidebarVisible { get; set; }
        public double SidebarWidth { get; set; }
        public string IndexMode { get; set; } // "category" or "date"
        public string AiModel { get; set; }
        public bool AutoAdoptDesktopNewTxt { get; set; }
        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }

        public AppSettings()
        {
            NotesRoot = ResolveDefaultNotesRoot();
            Theme = "Dark";
            FontSize = 15.0;
            FontStyle = "Sans";
            WordWrap = true;
            SidebarVisible = true;
            SidebarWidth = 282.0;
            IndexMode = "category";
            AiModel = "gemini-4-hydrogen-medium";
            AutoAdoptDesktopNewTxt = false;
            WindowWidth = 1120.0;
            WindowHeight = 740.0;
        }

        public static string ReadPortableOverrideRoot()
        {
            try
            {
                string portableCfg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "neonTxt.config.json");
                if (File.Exists(portableCfg))
                {
                    string json = File.ReadAllText(portableCfg, Encoding.UTF8);
                    Dictionary<string, object> obj = MiniJson.ParseObject(json);
                    string nr = MiniJson.GetString(obj, "NotesRoot", null);
                    if (!string.IsNullOrWhiteSpace(nr)) return nr.Trim();
                }
            }
            catch { }
            return null;
        }

        public static string ResolveDefaultNotesRoot()
        {
            string envRoot = Environment.GetEnvironmentVariable("NEONTXT_NOTES_ROOT");
            if (!string.IsNullOrWhiteSpace(envRoot)) return envRoot.Trim();

            string portable = ReadPortableOverrideRoot();
            if (!string.IsNullOrWhiteSpace(portable)) return portable;

            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(docs, "neonTxt");
        }

        public static string GetSettingsPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "neonTxt", "settings.json");
        }

        public static AppSettings Load()
        {
            AppSettings defaults = new AppSettings();
            string path = GetSettingsPath();

            if (!File.Exists(path))
            {
                string legacyPath = Path.Combine(defaults.NotesRoot, ".meta", "settings.json");
                if (File.Exists(legacyPath)) path = legacyPath;
                else return defaults;
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                Dictionary<string, object> map = MiniJson.ParseObject(json);
                if (map == null) return defaults;

                AppSettings loaded = new AppSettings();
                string envRoot = Environment.GetEnvironmentVariable("NEONTXT_NOTES_ROOT");
                string portableRoot = ReadPortableOverrideRoot();
                if (!string.IsNullOrWhiteSpace(envRoot))
                {
                    loaded.NotesRoot = envRoot.Trim();
                }
                else if (!string.IsNullOrWhiteSpace(portableRoot))
                {
                    loaded.NotesRoot = portableRoot;
                }
                else
                {
                    string savedRoot = MiniJson.GetString(map, "NotesRoot", defaults.NotesRoot);
                    loaded.NotesRoot = string.IsNullOrWhiteSpace(savedRoot) ? defaults.NotesRoot : savedRoot.Trim();
                }

                loaded.Theme = MiniJson.GetString(map, "Theme", defaults.Theme);
                if (loaded.Theme != "Dark" && loaded.Theme != "Light") loaded.Theme = defaults.Theme;

                double fs = Math.Round(MiniJson.GetDouble(map, "FontSize", defaults.FontSize));
                loaded.FontSize = (fs >= 11.0 && fs <= 32.0) ? fs : defaults.FontSize;

                loaded.FontStyle = MiniJson.GetString(map, "FontStyle", defaults.FontStyle);
                if (loaded.FontStyle != "Sans" && loaded.FontStyle != "Mono") loaded.FontStyle = defaults.FontStyle;

                loaded.WordWrap = MiniJson.GetBool(map, "WordWrap", defaults.WordWrap);
                loaded.SidebarVisible = MiniJson.GetBool(map, "SidebarVisible", defaults.SidebarVisible);

                double sw = MiniJson.GetDouble(map, "SidebarWidth", defaults.SidebarWidth);
                loaded.SidebarWidth = (sw >= 210.0 && sw <= 540.0) ? sw : defaults.SidebarWidth;

                loaded.IndexMode = MiniJson.GetString(map, "IndexMode", defaults.IndexMode);
                if (loaded.IndexMode != "category" && loaded.IndexMode != "date") loaded.IndexMode = defaults.IndexMode;

                string model = MiniJson.GetString(map, "AiModel", defaults.AiModel);
                loaded.AiModel = string.IsNullOrWhiteSpace(model) ? defaults.AiModel : model;

                loaded.AutoAdoptDesktopNewTxt = MiniJson.GetBool(map, "AutoAdoptDesktopNewTxt", defaults.AutoAdoptDesktopNewTxt);

                double ww = MiniJson.GetDouble(map, "WindowWidth", defaults.WindowWidth);
                double wh = MiniJson.GetDouble(map, "WindowHeight", defaults.WindowHeight);
                loaded.WindowWidth = ww >= 620.0 ? ww : defaults.WindowWidth;
                loaded.WindowHeight = wh >= 420.0 ? wh : defaults.WindowHeight;

                return loaded;
            }
            catch
            {
                return defaults;
            }
        }

        public void Save()
        {
            try
            {
                string path = GetSettingsPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var map = new Dictionary<string, object>(12)
                {
                    { "NotesRoot", NotesRoot },
                    { "Theme", Theme },
                    { "FontSize", FontSize },
                    { "FontStyle", FontStyle },
                    { "WordWrap", WordWrap },
                    { "SidebarVisible", SidebarVisible },
                    { "SidebarWidth", SidebarWidth },
                    { "IndexMode", IndexMode },
                    { "AiModel", AiModel },
                    { "AutoAdoptDesktopNewTxt", AutoAdoptDesktopNewTxt },
                    { "WindowWidth", WindowWidth },
                    { "WindowHeight", WindowHeight }
                };
                File.WriteAllText(path, MiniJson.Serialize(map), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
