using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PhotoFrame
{
    // Notes locked behind Windows Hello; stored encrypted with the user's Windows key (DPAPI).
    public class NoteWindow : WidgetBase
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DesktopWidget.Note.v1");

        Border panel;
        TextBlock titleText, stateGlyph, lockedMsg;
        TextBox editor;
        FrameworkElement lockedView;
        DispatcherTimer saveTimer, idleTimer;
        bool unlocked, verifying, dirty;
        DateTime lastActivity = DateTime.Now;
        SessionSwitchEventHandler sessionHandler;

        public NoteWindow(Config cfg) : base(cfg)
        {
            Title = "Notes";
            MinWidth = TB + 120; MinHeight = 90;
            saveTimer = MakeTimer(800, delegate { saveTimer.Stop(); SaveNote(); });
            idleTimer = MakeTimer(20000, delegate { CheckIdle(); });
            Build();

            sessionHandler = delegate(object s, SessionSwitchEventArgs e)
            {
                if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.ConsoleDisconnect
                    || e.Reason == SessionSwitchReason.RemoteDisconnect || e.Reason == SessionSwitchReason.SessionLogoff)
                    Dispatcher.BeginInvoke(new Action(Relock));
            };
            SystemEvents.SessionSwitch += sessionHandler;

            ApplyConfig();
            if (!Cfg.RequireHello) ShowUnlocked();
            else ShowLocked("Locked");
            idleTimer.Start();
        }

        protected override SettingsBase CreateSettings() { return new NoteSettings(this); }

        protected override void OnWidgetClosing()
        {
            SaveNote();
            SystemEvents.SessionSwitch -= sessionHandler;
        }

        protected override void OnBodyDoubleClick() { if (!unlocked) Unlock(); }

        // settings and removal need the note unlocked first (otherwise the lock could be switched off)
        public override bool AllowSettingsAndRemove()
        {
            if (unlocked || !Cfg.RequireHello) return true;
            Unlock();
            return false;
        }

        protected override void AddMenuItems(ContextMenu m)
        {
            AddItem(m, "Unlock…", Unlock);
            AddItem(m, "Lock note now", Relock);
            m.Items.Add(new Separator());
        }

        // ---------------------------------------------------------------- UI

        void Build()
        {
            panel = new Border { Padding = new Thickness(14, 8, 14, 12) };
            TextElement.SetFontFamily(panel, new FontFamily("Segoe UI"));
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Background = Brushes.Transparent };
            stateGlyph = new TextBlock { FontFamily = IconFont, FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(stateGlyph, Dock.Right);
            titleText = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            header.Children.Add(stateGlyph);
            header.Children.Add(titleText);
            Grid.SetRow(header, 0);
            g.Children.Add(header);

            var content = new Grid();
            editor = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed,
                FontFamily = new FontFamily("Segoe UI")
            };
            editor.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), MinimalScrollBar);
            editor.TextChanged += delegate
            {
                if (!unlocked) return;
                dirty = true; lastActivity = DateTime.Now;
                saveTimer.Stop(); saveTimer.Start();
            };
            editor.PreviewKeyDown += delegate { lastActivity = DateTime.Now; };
            content.Children.Add(editor);

            // locked state: centered lock + unlock button
            var lv = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            lv.Children.Add(new TextBlock { Text = "", FontFamily = IconFont, FontSize = 30, Opacity = 0.85, HorizontalAlignment = HorizontalAlignment.Center });
            lockedMsg = new TextBlock { FontSize = 11, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
            lv.Children.Add(lockedMsg);
            var btnText = new TextBlock { Text = "Unlock with Windows Hello", FontSize = 11.5 };
            var btn = new Border
            {
                Child = btnText, Padding = new Thickness(12, 5, 12, 6), CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1), Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF))
            };
            btn.MouseEnter += delegate { btn.Background = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF)); };
            btn.MouseLeave += delegate { btn.Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)); };
            btn.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Unlock(); };
            lv.Children.Add(btn);
            lockedView = lv;
            content.Children.Add(lv);

            Grid.SetRow(content, 1);
            g.Children.Add(content);
            panel.Child = g;

            PreviewMouseDown += delegate { lastActivity = DateTime.Now; };
            AddToolButton("", "Lock note now", Relock);
            SetBody(panel);
        }

        // ---------------------------------------------------------------- config

        public override void ApplyConfig()
        {
            Brush fg = ParseBrush(Cfg.TextColor);
            panel.Background = ParseBrush(Cfg.BgColor);
            panel.CornerRadius = new CornerRadius(Math.Max(0, Cfg.CornerRadius));
            TextElement.SetForeground(panel, fg);
            editor.Foreground = fg;
            editor.CaretBrush = fg;
            editor.SelectionBrush = fg;
            editor.FontSize = Math.Max(8, Math.Min(40, Cfg.FontSize));
            titleText.Text = string.IsNullOrWhiteSpace(Cfg.NoteTitle) ? "Notes" : Cfg.NoteTitle;
            Opacity = Math.Max(0.15, Math.Min(1, Cfg.Opacity));
            UpdateLock();
            ApplyLayer();
            if (!Cfg.RequireHello && !unlocked && lockedView != null) ShowUnlocked();
            SaveSoon();
        }

        // ---------------------------------------------------------------- lock / unlock

        void Unlock()
        {
            if (unlocked || verifying) return;
            if (!Cfg.RequireHello) { ShowUnlocked(); return; }
            verifying = true;
            lockedMsg.Text = "Waiting for Windows Hello…";
            Hello.Verify(hwnd, "Unlock “" + titleText.Text + "”", Dispatcher, delegate(bool ok, string msg)
            {
                verifying = false;
                if (ok) ShowUnlocked();
                else ShowLocked(msg);
            });
        }

        public void Relock()
        {
            if (!Cfg.RequireHello) return;
            if (unlocked) SaveNote();
            ShowLocked("Locked");
        }

        void ShowLocked(string msg)
        {
            unlocked = false;
            saveTimer.Stop();
            editor.Clear();                     // the text is not kept on screen while locked
            editor.Visibility = Visibility.Collapsed;
            lockedView.Visibility = Visibility.Visible;
            lockedMsg.Text = msg;
            stateGlyph.Text = "";
            stateGlyph.ToolTip = "Locked";
        }

        void ShowUnlocked()
        {
            string text;
            if (!LoadNote(out text))
            {
                ShowLocked("Could not decrypt the note file");
                return;
            }
            editor.Text = text;
            dirty = false;
            unlocked = true;                    // after setting Text, so loading doesn't trigger a save
            lastActivity = DateTime.Now;
            lockedView.Visibility = Visibility.Collapsed;
            editor.Visibility = Visibility.Visible;
            stateGlyph.Text = Cfg.RequireHello ? "" : "";
            stateGlyph.ToolTip = "Unlocked – locks again when Windows locks"
                + (Cfg.AutoLockMin > 0 ? " or after " + Cfg.AutoLockMin + " min idle" : "");
            Activate();
            editor.Focus();
            editor.CaretIndex = editor.Text.Length;
        }

        void CheckIdle()
        {
            if (!unlocked || !Cfg.RequireHello || Cfg.AutoLockMin <= 0) return;
            if (editor.IsKeyboardFocusWithin && (DateTime.Now - lastActivity).TotalMinutes < Cfg.AutoLockMin) return;
            if ((DateTime.Now - lastActivity).TotalMinutes >= Cfg.AutoLockMin) Relock();
        }

        // ---------------------------------------------------------------- storage (DPAPI, current user)

        string NotePath { get { return Path.Combine(Config.Dir, Cfg.Id + ".note.dat"); } }

        bool LoadNote(out string text)
        {
            text = "";
            try
            {
                if (!File.Exists(NotePath)) return true;
                byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(NotePath), Entropy, DataProtectionScope.CurrentUser);
                text = Encoding.UTF8.GetString(plain);
                Array.Clear(plain, 0, plain.Length);
                return true;
            }
            catch { return false; }
        }

        void SaveNote()
        {
            if (!unlocked || !dirty) return;
            try
            {
                Directory.CreateDirectory(Config.Dir);
                byte[] plain = Encoding.UTF8.GetBytes(editor.Text);
                byte[] enc = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
                Array.Clear(plain, 0, plain.Length);
                string tmp = NotePath + ".tmp";
                File.WriteAllBytes(tmp, enc);
                if (File.Exists(NotePath)) File.Replace(tmp, NotePath, null);
                else File.Move(tmp, NotePath);
                dirty = false;
            }
            catch { }
        }

        public void DeleteNoteFile()
        {
            try { File.Delete(NotePath); } catch { }
        }
    }
}
