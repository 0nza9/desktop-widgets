using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace PhotoFrame
{
    // One config file per frame: %APPDATA%\PhotoFrameWidget\<id>.ini
    public class Config
    {
        public string Id;
        public string Kind = "Photo";         // Photo | Weather

        // ---- weather
        public string City = "";
        public string PlaceName = "";
        public double Latitude = double.NaN, Longitude = double.NaN;
        public string TempUnit = "C";         // C | F
        public string WindUnit = "ms";        // ms | kmh | mph
        public int Days = 5;
        public int RefreshMin = 15;
        public string BgColor = "#E6141414";
        public string TextColor = "#FFFFFFFF";

        // ---- note
        public string NoteTitle = "Notes";
        public double FontSize = 13;
        public bool RequireHello = true;      // Windows Hello (PIN / face / fingerprint) to open
        public int AutoLockMin = 5;           // relock after inactivity; 0 = only when Windows locks

        // ---- sticker made by the app (image copy lives in %APPDATA%\PhotoFrameWidget\stickers\<id>)
        public bool StickerManaged = false;
        public bool RemoveBg = true;
        public double BgTolerance = 40;
        public bool RemoveEnclosed = false;

        // ---- photo
        public string Folder = "";
        public bool IncludeSubfolders = false;
        public double Left = 200, Top = 200, Width = 420, Height = 540;
        public int IntervalSec = 60;          // 0 = no slideshow
        public bool Shuffle = true;
        public bool Locked = false;
        public string Shape = "Rounded";      // Rectangle | Rounded | Ellipse
        public double CornerRadius = 4;
        public double BorderSize = 10;
        public string FrameColor = "#FF141414";
        public string Fit = "Fill";           // Fill (crop) | Fit (whole image)
        public bool KeepAspect = false;       // frame follows image proportions
        public double Sharpen = 35;           // 0..100 unsharp mask strength
        public double Rotation = 0;           // degrees, -180..180, clockwise
        public string Layer = "Desktop";      // Desktop | Normal | Topmost
        public bool ShowToolbar = true;       // hover toolbar (everything is also in the right-click menu)
        public int StackLevel = 1;            // among desktop widgets: 0 back, 1 middle, 2 front
        public double Opacity = 1.0;
        public string CurrentImage = "";

        public Config(string id) { Id = id; }

        static string dir;
        public static string DirSource = "";   // how the folder was found (for the startup log)

        // %APPDATA%\PhotoFrameWidget. Right after sign-in Windows can return an empty known-folder path,
        // so fall back to the environment variables instead of silently using a wrong relative path.
        public static string Dir
        {
            get
            {
                if (dir != null) return dir;
                string b = null;
                try { b = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } catch { }
                DirSource = "known folder";
                if (string.IsNullOrEmpty(b)) { b = Environment.GetEnvironmentVariable("APPDATA"); DirSource = "%APPDATA%"; }
                if (string.IsNullOrEmpty(b))
                {
                    string up = Environment.GetEnvironmentVariable("USERPROFILE");
                    if (!string.IsNullOrEmpty(up)) { b = Path.Combine(up, "AppData", "Roaming"); DirSource = "%USERPROFILE%"; }
                }
                if (string.IsNullOrEmpty(b)) { DirSource = "unresolved"; return Path.Combine(Path.GetTempPath(), "PhotoFrameWidget"); }
                dir = Path.Combine(b, "PhotoFrameWidget");
                return dir;
            }
        }

        string FilePath { get { return Path.Combine(Dir, Id + ".ini"); } }

        public static List<string> ListIds()
        {
            var ids = new List<string>();
            if (Directory.Exists(Dir))
                foreach (var f in Directory.GetFiles(Dir, "*.ini"))
                    ids.Add(Path.GetFileNameWithoutExtension(f));
            ids.Sort(StringComparer.OrdinalIgnoreCase);
            return ids;
        }

        public static string NextId()
        {
            int n = 1;
            while (File.Exists(Path.Combine(Dir, "frame" + n + ".ini"))) n++;
            return "frame" + n;
        }

        public static Config Load(string id)
        {
            var c = new Config(id);
            try
            {
                foreach (var line in File.ReadAllLines(c.FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1);
                    if (k == "Id") continue;
                    var fi = typeof(Config).GetField(k, BindingFlags.Public | BindingFlags.Instance);
                    if (fi == null) continue;
                    try
                    {
                        if (fi.FieldType == typeof(string)) fi.SetValue(c, v);
                        else if (fi.FieldType == typeof(double)) fi.SetValue(c, double.Parse(v, CultureInfo.InvariantCulture));
                        else if (fi.FieldType == typeof(int)) fi.SetValue(c, int.Parse(v, CultureInfo.InvariantCulture));
                        else if (fi.FieldType == typeof(bool)) fi.SetValue(c, bool.Parse(v));
                    }
                    catch { }
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var lines = new List<string>();
                foreach (var fi in typeof(Config).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (fi.Name == "Id") continue;
                    object v = fi.GetValue(this);
                    string s = v is double ? ((double)v).ToString("R", CultureInfo.InvariantCulture)
                                           : Convert.ToString(v, CultureInfo.InvariantCulture);
                    lines.Add(fi.Name + "=" + s);
                }
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch { }
        }

        public void Delete()
        {
            try { File.Delete(FilePath); } catch { }
        }
    }
}
