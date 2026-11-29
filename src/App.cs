using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Windows.Threading;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using WF = System.Windows.Forms;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace PhotoFrame
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "PhotoFrameWidget_SingleInstance", out created))
            {
                if (!created) return;   // already running: use the tray icon / right-click > New ...
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Startup += delegate { Manager.Start(app); };
                app.Run();
            }
        }
    }

    static class Manager
    {
        static System.Windows.Application App;
        static readonly List<WidgetBase> Frames = new List<WidgetBase>();
        static WF.NotifyIcon Tray;
        public static bool Restacking;
        public static long TouchCounter;
        static bool restackPending;

        public static void ScheduleRestack()
        {
            if (restackPending || App == null) return;
            restackPending = true;
            App.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Restack));
        }

        // Desktop-layer widgets, bottom of the z-order, ordered by level then by last click.
        static void Restack()
        {
            restackPending = false;
            var order = Frames.Where(f => f.Cfg.Layer == "Desktop" && f.Hwnd != IntPtr.Zero)
                              .OrderByDescending(f => f.Cfg.StackLevel)
                              .ThenByDescending(f => f.Touch)
                              .ToList();
            Restacking = true;
            try
            {
                // each one is sent to the bottom in turn: the first (top-most) ends up above the rest
                foreach (var f in order)
                    Native.SetWindowPos(f.Hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            finally { Restacking = false; }
        }

        public static void Start(System.Windows.Application app)
        {
            App = app;
            Startup.Repair();
            var ids = Config.ListIds();
            LogStartup(ids.Count + " [" + string.Join(",", ids.ToArray()) + "] user=" + Environment.UserName
                + " session=" + System.Diagnostics.Process.GetCurrentProcess().SessionId);
            if (ids.Count == 0) NewWidget("Photo");
            else foreach (var id in ids) Open(Config.Load(id));

            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("New photo frame", null, delegate { NewWidget("Photo"); });
            menu.Items.Add("New weather widget", null, delegate { NewWidget("Weather"); });
            menu.Items.Add("New locked note", null, delegate { NewWidget("Note"); });
            menu.Items.Add("New sticker from file…", null, delegate { NewStickerFromDialog(); });
            menu.Items.Add("New sticker from clipboard", null, delegate { NewStickerFromClipboard(); });
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Gather widgets to screen center", null, delegate { Gather(); });
            menu.Items.Add("Show hover toolbars on all widgets", null, delegate { foreach (var f in Frames) f.SetShowToolbar(true); });
            menu.Items.Add("Hide hover toolbars on all widgets", null, delegate { foreach (var f in Frames) f.SetShowToolbar(false); });
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { ExitAll(); });
            Tray = new WF.NotifyIcon { Icon = MakeIcon(), Text = "Desktop widgets", ContextMenuStrip = menu, Visible = true };
        }

        // one line per launch in %APPDATA%\PhotoFrameWidget\startup.log (kept small)
        static void LogStartup(string widgetCount)
        {
            try
            {
                string known = "";
                try { known = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } catch { }
                string line = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm:ss}  widgets={1}  dir={2} (via {3})  knownFolder=\"{4}\"  cwd={5}",
                    DateTime.Now, widgetCount, Config.Dir, Config.DirSource, known, Environment.CurrentDirectory);
                Directory.CreateDirectory(Config.Dir);
                string log = Path.Combine(Config.Dir, "startup.log");
                var lines = new List<string>();
                if (File.Exists(log)) lines.AddRange(File.ReadAllLines(log));
                lines.Add(line);
                if (lines.Count > 30) lines.RemoveRange(0, lines.Count - 30);
                File.WriteAllLines(log, lines.ToArray());
            }
            catch { }
        }

        public static void NewWidget(string kind)
        {
            var c = new Config(Config.NextId());
            c.Kind = kind;
            if (kind == "Weather")
            {
                c.Width = 360; c.Height = 230;
            }
            else if (kind == "Note")
            {
                c.Width = 320; c.Height = 300; c.CornerRadius = 6;
            }
            else c.Folder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var wa = SystemParameters.WorkArea;
            c.Left = wa.Left + (wa.Width - c.Width) / 2 + Frames.Count * 30;
            c.Top = wa.Top + (wa.Height - c.Height) / 2 + Frames.Count * 30;
            c.Save();
            Open(c);
        }

        static void Open(Config c)
        {
            WidgetBase f = c.Kind == "Weather" ? (WidgetBase)new WeatherWindow(c)
                         : c.Kind == "Note" ? (WidgetBase)new NoteWindow(c)
                         : new FrameWindow(c);
            Frames.Add(f);
            f.Show();
        }

        public static void Remove(WidgetBase f, bool ask)
        {
            if (!f.AllowSettingsAndRemove()) return;
            var note = f as NoteWindow;
            bool managedSticker = f.Cfg.StickerManaged && StickerMaker.IsManagedFolder(f.Cfg.Folder);
            string msg = note != null
                ? "Remove this note widget?\nThe note text will be permanently deleted."
                : managedSticker ? "Remove this sticker?\n(The original image file you used is not touched.)"
                : "Remove this widget?\n(Your images are not touched.)";
            if (ask && MessageBox.Show(msg, "Desktop widgets",
                    MessageBoxButton.YesNo, note != null ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            Frames.Remove(f);
            if (note != null) note.DeleteNoteFile();
            f.Cfg.Delete();
            f.CloseRemoved();
            // the sticker's own copy (made by the app) goes away with it
            if (managedSticker) { try { Directory.Delete(f.Cfg.Folder, true); } catch { } }
            if (Frames.Count == 0) ExitAll();
        }

        // ---------------------------------------------------------------- stickers

        public static void NewStickerFromDialog()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose images to turn into stickers",
                Filter = "Images|*.png;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.webp",
                Multiselect = true
            };
            if (dlg.ShowDialog() == true) NewStickers(dlg.FileNames, null);
        }

        public static void NewStickerFromClipboard()
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    var files = new List<string>();
                    foreach (string s in Clipboard.GetFileDropList()) if (StickerMaker.IsImageFile(s)) files.Add(s);
                    if (files.Count > 0) { NewStickers(files.ToArray(), null); return; }
                }
                BitmapSource bmp = null;
                var data = Clipboard.GetDataObject();
                if (data != null && data.GetDataPresent("PNG"))      // browsers put a PNG here: keeps transparency
                {
                    var ms = data.GetData("PNG") as MemoryStream;
                    if (ms != null) bmp = BitmapFrame.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                }
                if (bmp == null && Clipboard.ContainsImage()) bmp = Clipboard.GetImage();
                if (bmp == null) { Notify("No image in the clipboard", "Copy an image first (e.g. right-click › Copy image in a browser)."); return; }
                bmp.Freeze();

                Config c = NewStickerConfig();
                string orig = Path.Combine(c.Folder, StickerMaker.OriginalDir, "source.png");
                Directory.CreateDirectory(Path.GetDirectoryName(orig));
                StickerMaker.SavePng(bmp, orig);
                BuildSticker(c, null, 0);
            }
            catch (Exception ex) { Notify("Could not read the clipboard", ex.Message); }
        }

        public static void NewStickers(string[] files, System.Windows.Point? center)
        {
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    Config c = NewStickerConfig();
                    string orig = Path.Combine(c.Folder, StickerMaker.OriginalDir, "source" + Path.GetExtension(files[i]).ToLowerInvariant());
                    Directory.CreateDirectory(Path.GetDirectoryName(orig));
                    File.Copy(files[i], orig, true);
                    BuildSticker(c, center, i);
                }
                catch (Exception ex) { Notify("Could not make a sticker", Path.GetFileName(files[i]) + ": " + ex.Message); }
            }
        }

        // reserves an id + folder and applies the sticker look
        static Config NewStickerConfig()
        {
            var c = new Config(Config.NextId());
            c.Kind = "Photo";
            c.StickerManaged = true;
            c.Folder = Path.Combine(StickerMaker.StickersRoot, c.Id);
            ApplyStickerLook(c);
            c.IntervalSec = 0; c.Shuffle = false;
            c.Save();
            return c;
        }

        public static void ApplyStickerLook(Config c)
        {
            c.FrameColor = "#00000000"; c.BorderSize = 0; c.Shape = "Rectangle"; c.CornerRadius = 0;
            c.Fit = "Fit"; c.KeepAspect = true; c.Sharpen = 0; c.StackLevel = 2;
        }

        static void BuildSticker(Config c, System.Windows.Point? center, int offset)
        {
            string orig = StickerMaker.OriginalPath(c.Folder), outPng = StickerMaker.OutputPath(c.Folder);
            StickerMaker.ProcessAsync(orig, outPng, c.RemoveBg, c.BgTolerance, c.RemoveEnclosed, App.Dispatcher, delegate(string status)
            {
                if (!File.Exists(outPng)) { Notify("Could not make a sticker", status); c.Delete(); return; }
                int pw = 300, ph = 300;
                try
                {
                    using (var fs = File.OpenRead(outPng))
                    {
                        var fr = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                        pw = fr.PixelWidth; ph = fr.PixelHeight;
                    }
                }
                catch { }
                double w = Math.Min(320, Math.Max(60, pw));
                c.Width = w + WidgetBase.TB;
                c.Height = w * ph / Math.Max(1, pw);
                var wa = SystemParameters.WorkArea;
                var ctr = center.HasValue ? center.Value : new System.Windows.Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2);
                c.Left = ctr.X - w / 2 + offset * 30;
                c.Top = ctr.Y - c.Height / 2 + offset * 30;
                c.CurrentImage = outPng;
                c.Save();
                Open(c);
                if (!status.StartsWith("Background removed") && !status.StartsWith("Already")) Notify("Sticker created", status);
            });
        }

        public static void Notify(string title, string text)
        {
            if (Tray != null) Tray.ShowBalloonTip(6000, title, text, WF.ToolTipIcon.Info);
        }

        static void Gather()
        {
            var wa = SystemParameters.WorkArea;
            int i = 0;
            foreach (var f in Frames)
            {
                f.Left = wa.Left + (wa.Width - f.Width) / 2 + i * 30;
                f.Top = wa.Top + (wa.Height - f.Height) / 2 + i * 30;
                i++;
            }
        }

        public static void ExitAll()
        {
            foreach (var f in Frames.ToArray()) { f.SaveNow(); f.CloseQuiet(); }
            if (Tray != null) { Tray.Visible = false; Tray.Dispose(); Tray = null; }
            App.Shutdown();
        }

        // little framed-picture icon drawn at runtime
        static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(System.Drawing.Color.Transparent);
                    using (var dark = new SolidBrush(System.Drawing.Color.FromArgb(255, 24, 24, 24)))
                        g.FillRectangle(dark, 4, 1, 24, 30);
                    using (var art = new LinearGradientBrush(new Rectangle(8, 5, 16, 22),
                               System.Drawing.Color.FromArgb(255, 220, 90, 60), System.Drawing.Color.FromArgb(255, 240, 190, 80), 60f))
                        g.FillRectangle(art, 8, 5, 16, 22);
                }
                IntPtr h = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }
    }
}
