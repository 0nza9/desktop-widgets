using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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
            var ids = Config.ListIds();
            if (ids.Count == 0) NewWidget("Photo");
            else foreach (var id in ids) Open(Config.Load(id));

            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("New photo frame", null, delegate { NewWidget("Photo"); });
            menu.Items.Add("New weather widget", null, delegate { NewWidget("Weather"); });
            menu.Items.Add("New locked note", null, delegate { NewWidget("Note"); });
            menu.Items.Add("Gather widgets to screen center", null, delegate { Gather(); });
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { ExitAll(); });
            Tray = new WF.NotifyIcon { Icon = MakeIcon(), Text = "Desktop widgets", ContextMenuStrip = menu, Visible = true };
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
            string msg = note != null
                ? "Remove this note widget?\nThe note text will be permanently deleted."
                : "Remove this widget?\n(Your images are not touched.)";
            if (ask && MessageBox.Show(msg, "Desktop widgets",
                    MessageBoxButton.YesNo, note != null ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            Frames.Remove(f);
            if (note != null) note.DeleteNoteFile();
            f.Cfg.Delete();
            f.CloseRemoved();
            if (Frames.Count == 0) ExitAll();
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
