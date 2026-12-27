using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace NeonTxt
{
    public class PortableConfigOverride
    {
        public string NotesRoot { get; set; }
    }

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
            FontSize = 15.5;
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
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    PortableConfigOverride ov = ser.Deserialize<PortableConfigOverride>(json);
                    if (ov != null && !string.IsNullOrWhiteSpace(ov.NotesRoot))
                    {
                        return ov.NotesRoot.Trim();
                    }
                }
            }
            catch { }
            return null;
        }

        public static string ResolveDefaultNotesRoot()
        {
            string envRoot = Environment.GetEnvironmentVariable("NEONTXT_NOTES_ROOT");
            if (!string.IsNullOrWhiteSpace(envRoot))
            {
                return envRoot.Trim();
            }

            string portable = ReadPortableOverrideRoot();
            if (!string.IsNullOrWhiteSpace(portable))
            {
                return portable;
            }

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

            // Fallback read from NotesRoot\.meta\settings.json on first migration
            if (!File.Exists(path))
            {
                string legacyPath = Path.Combine(defaults.NotesRoot, ".meta", "settings.json");
                if (File.Exists(legacyPath))
                {
                    path = legacyPath;
                }
                else
                {
                    return defaults;
                }
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                AppSettings loaded = ser.Deserialize<AppSettings>(json);
                if (loaded == null) return defaults;

                // Env var or portable neonTxt.config.json takes precedence when explicitly present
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
                else if (string.IsNullOrWhiteSpace(loaded.NotesRoot))
                {
                    loaded.NotesRoot = defaults.NotesRoot;
                }

                if (string.IsNullOrWhiteSpace(loaded.Theme)) loaded.Theme = defaults.Theme;
                if (loaded.FontSize < 11.0 || loaded.FontSize > 32.0) loaded.FontSize = defaults.FontSize;
                if (loaded.FontStyle != "Sans" && loaded.FontStyle != "Mono") loaded.FontStyle = defaults.FontStyle;
                if (loaded.SidebarWidth < 210.0 || loaded.SidebarWidth > 540.0) loaded.SidebarWidth = defaults.SidebarWidth;
                if (loaded.IndexMode != "category" && loaded.IndexMode != "date") loaded.IndexMode = defaults.IndexMode;
                if (string.IsNullOrWhiteSpace(loaded.AiModel)) loaded.AiModel = defaults.AiModel;
                if (loaded.WindowWidth < 620.0) loaded.WindowWidth = defaults.WindowWidth;
                if (loaded.WindowHeight < 420.0) loaded.WindowHeight = defaults.WindowHeight;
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
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(this);
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
