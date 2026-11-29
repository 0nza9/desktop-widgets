using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace PhotoFrame
{
    // Everything every desktop widget shares: borderless transparent window, drag, edge resize,
    // hover toolbar, lock, desktop layer + stacking, persistence.
    public abstract class WidgetBase : Window
    {
        public const double TB = 30;   // toolbar column width (DIPs)
        public static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        protected static readonly Brush HoverBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
        protected static readonly Brush BarBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0x1C, 0x1C, 0x1C)));
        protected static readonly Brush LockOnBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xC9, 0x4C)));

        public Config Cfg;
        public long Touch;                       // last-clicked order, for stacking within a level
        public IntPtr Hwnd { get { return hwnd; } }
        protected IntPtr hwnd;
        protected bool removed;
        protected SettingsBase settings;
        protected FrameworkElement body;          // main area: drag + edge resize
        protected StackPanel toolStack;

        Grid root;
        Border toolbar, grip;
        TextBlock lockGlyph;
        MenuItem lockItem, toolbarItem;
        DispatcherTimer saveTimer, hideTimer;

        protected WidgetBase(Config cfg)
        {
            Cfg = cfg;
            Title = "Desktop Widget";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = TB + 60; MinHeight = 60;
            UseLayoutRounding = true;

            var wa = SystemParameters.WorkArea;
            bool offscreen = cfg.Left + cfg.Width < SystemParameters.VirtualScreenLeft + 40
                          || cfg.Left > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 40
                          || cfg.Top < SystemParameters.VirtualScreenTop - 20
                          || cfg.Top > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40;
            if (offscreen) { cfg.Left = wa.Left + (wa.Width - cfg.Width) / 2; cfg.Top = wa.Top + (wa.Height - cfg.Height) / 2; }
            Left = cfg.Left; Top = cfg.Top; Width = cfg.Width; Height = cfg.Height;

            saveTimer = MakeTimer(800, delegate { saveTimer.Stop(); SaveNow(); });
            hideTimer = MakeTimer(450, delegate { hideTimer.Stop(); if (!IsMouseOver) SetToolbarVisible(false); });

            root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TB) });

            toolStack = new StackPanel();
            toolStack.Children.Add(MakeButton("", "Remove this widget", delegate { Manager.Remove(this, true); }));
            toolStack.Children.Add(MakeButton("", "Settings", OpenSettings));
            var lockBtn = MakeButton("", "Lock position & size", ToggleLock);
            lockGlyph = (TextBlock)lockBtn.Child;
            toolStack.Children.Add(lockBtn);
            toolbar = new Border
            {
                Child = toolStack, Background = BarBrush, CornerRadius = new CornerRadius(0, 4, 4, 0),
                VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
                Visibility = Visibility.Hidden
            };
            Grid.SetColumn(toolbar, 1);
            root.Children.Add(toolbar);

            grip = new Border
            {
                Width = 24, Height = 24, Background = BarBrush, CornerRadius = new CornerRadius(0, 4, 4, 0),
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left,
                Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize", Visibility = Visibility.Hidden,
                Child = new TextBlock
                {
                    Text = "", FontFamily = IconFont, FontSize = 12, Foreground = Brushes.Gainsboro,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            grip.MouseLeftButtonDown += GripMouseDown;
            Grid.SetColumn(grip, 1);
            root.Children.Add(grip);

            SourceInitialized += OnSourceInitialized;
            LocationChanged += delegate { SaveSoon(); };
            SizeChanged += delegate { SaveSoon(); };
            MouseEnter += delegate { hideTimer.Stop(); SetToolbarVisible(true); };
            MouseLeave += delegate { hideTimer.Stop(); hideTimer.Start(); };
            PreviewMouseDown += delegate { Touch = ++Manager.TouchCounter; Manager.ScheduleRestack(); };

            // drop image files on any widget -> new sticker(s) right there
            AllowDrop = true;
            PreviewDragOver += delegate(object s, DragEventArgs e)
            {
                e.Effects = DroppedImages(e.Data).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            PreviewDrop += delegate(object s, DragEventArgs e)
            {
                var files = DroppedImages(e.Data);
                if (files.Length == 0) return;
                e.Handled = true;
                Point p = e.GetPosition(this);
                Manager.NewStickers(files, new Point(Left + p.X, Top + p.Y));
            };
            Closing += delegate { if (!removed) SaveNow(); OnWidgetClosing(); };
        }

        // Derived class calls this once with its main content.
        protected void SetBody(FrameworkElement b)
        {
            body = b;
            Grid.SetColumn(b, 0);
            root.Children.Insert(0, b);
            b.MouseLeftButtonDown += BodyMouseDown;
            b.ContextMenu = BuildMenu();
            Content = root;
        }

        public abstract void ApplyConfig();
        protected abstract SettingsBase CreateSettings();
        protected virtual void AddMenuItems(ContextMenu m) { }
        protected virtual void OnBodyDoubleClick() { }
        protected virtual void OnWidgetClosing() { }
        // return true if the rect was adjusted (keep proportions while resizing)
        protected virtual bool AdjustSizing(ref Native.RECT r, int edge, double dpi) { return false; }

        // ---------------------------------------------------------------- toolbar / menu

        protected Border AddToolButton(string glyph, string tip, Action click)
        {
            var b = MakeButton(glyph, tip, click);
            toolStack.Children.Add(b);
            return b;
        }

        Border MakeButton(string glyph, string tip, Action click)
        {
            var t = new TextBlock
            {
                Text = glyph, FontFamily = IconFont, FontSize = 13, Foreground = Brushes.Gainsboro,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            var b = new Border { Width = TB - 2, Height = 26, Background = Brushes.Transparent, Child = t, ToolTip = tip, Cursor = Cursors.Hand };
            b.MouseEnter += delegate { b.Background = HoverBrush; };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; click(); };
            return b;
        }

        ContextMenu BuildMenu()
        {
            var m = new ContextMenu();
            AddMenuItems(m);
            AddItem(m, "Settings…", OpenSettings);
            lockItem = AddItem(m, "Lock", ToggleLock);
            toolbarItem = new MenuItem { Header = "Show toolbar on hover", IsCheckable = true };
            toolbarItem.Click += delegate { SetShowToolbar(toolbarItem.IsChecked); };
            m.Items.Add(toolbarItem);
            m.Items.Add(new Separator());
            AddItem(m, "New photo frame", delegate { Manager.NewWidget("Photo"); });
            AddItem(m, "New weather widget", delegate { Manager.NewWidget("Weather"); });
            AddItem(m, "New locked note", delegate { Manager.NewWidget("Note"); });
            AddItem(m, "New sticker from file…", delegate { Manager.NewStickerFromDialog(); });
            AddItem(m, "New sticker from clipboard", delegate { Manager.NewStickerFromClipboard(); });
            AddItem(m, "Remove this widget", delegate { Manager.Remove(this, true); });
            m.Items.Add(new Separator());
            AddItem(m, "Exit all widgets", Manager.ExitAll);
            m.Opened += delegate
            {
                lockItem.Header = Cfg.Locked ? "Unlock" : "Lock";
                toolbarItem.IsChecked = Cfg.ShowToolbar;
            };
            return m;
        }

        public static MenuItem AddItem(ContextMenu m, string header, Action a)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += delegate { a(); };
            m.Items.Add(mi);
            return mi;
        }

        void SetToolbarVisible(bool on)
        {
            on = on && Cfg.ShowToolbar;
            toolbar.Visibility = on ? Visibility.Visible : Visibility.Hidden;
            grip.Visibility = on && !Cfg.Locked ? Visibility.Visible : Visibility.Hidden;
        }

        // also used by the tray ("all widgets")
        public void SetShowToolbar(bool show)
        {
            Cfg.ShowToolbar = show;
            SetToolbarVisible(show && IsMouseOver);
            ReloadSettings();
            SaveSoon();
        }

        protected void UpdateLock()
        {
            lockGlyph.Text = Cfg.Locked ? "" : "";
            lockGlyph.Foreground = Cfg.Locked ? LockOnBrush : Brushes.Gainsboro;
            if (body != null) body.Cursor = Cfg.Locked ? Cursors.Arrow : Cursors.SizeAll;
            if (toolbar.Visibility == Visibility.Visible) SetToolbarVisible(true);
        }

        void ToggleLock() { Cfg.Locked = !Cfg.Locked; UpdateLock(); SaveSoon(); }

        // a widget can refuse (e.g. a locked note)
        public virtual bool AllowSettingsAndRemove() { return true; }

        public void OpenSettings()
        {
            if (!AllowSettingsAndRemove()) return;
            if (settings == null)
            {
                settings = CreateSettings();
                settings.Closed += delegate { settings = null; };
                settings.Show();
            }
            settings.Activate();
        }

        protected void ReloadSettings() { if (settings != null) settings.Reload(); }

        // ---------------------------------------------------------------- layer / persistence

        protected void ApplyLayer()
        {
            if (hwnd == IntPtr.Zero) return;
            if (Cfg.Layer == "Topmost")
            {
                Native.SetWindowLongPtr(hwnd, Native.GWL_HWNDPARENT, IntPtr.Zero);
                Topmost = true;
                return;
            }
            Topmost = false;
            if (Cfg.Layer == "Desktop")
            {
                // Owned by the desktop window: survives Win+D and stays behind normal windows.
                Native.SetWindowLongPtr(hwnd, Native.GWL_HWNDPARENT, Native.FindWindow("Progman", null));
                Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                Manager.ScheduleRestack();
            }
            else Native.SetWindowLongPtr(hwnd, Native.GWL_HWNDPARENT, IntPtr.Zero);
        }

        public void SaveSoon() { saveTimer.Stop(); saveTimer.Start(); }

        public void SaveNow()
        {
            if (removed) return;
            if (WindowState == WindowState.Normal)
            {
                Cfg.Left = Left; Cfg.Top = Top; Cfg.Width = Width; Cfg.Height = Height;
            }
            Cfg.Save();
        }

        public void CloseRemoved() { removed = true; if (settings != null) settings.Close(); Close(); }
        public void CloseQuiet() { if (settings != null) settings.Close(); Close(); }

        // ---------------------------------------------------------------- native hooks

        void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(WndProc);
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex = (ex | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW;   // hide from Alt+Tab
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
            ApplyLayer();
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_NCHITTEST && !Cfg.Locked && body != null)
            {
                long lp = lParam.ToInt64();
                int x = (short)(lp & 0xFFFF), y = (short)((lp >> 16) & 0xFFFF);
                Point p;
                try { p = body.PointFromScreen(new Point(x, y)); } catch { return IntPtr.Zero; }
                double fw = body.ActualWidth, fh = body.ActualHeight, g = 8;
                if (p.X >= 0 && p.X <= fw && p.Y >= 0 && p.Y <= fh)
                {
                    bool L = p.X < g, R = p.X > fw - g, T = p.Y < g, B = p.Y > fh - g;
                    int code = 0;
                    if (T && L) code = 13; else if (T && R) code = 14;
                    else if (B && L) code = 16; else if (B && R) code = 17;
                    else if (L) code = 10; else if (R) code = 11;
                    else if (T) code = 12; else if (B) code = 15;
                    if (code != 0) { handled = true; return new IntPtr(code); }
                }
            }
            else if (msg == Native.WM_SIZING)
            {
                var r = (Native.RECT)Marshal.PtrToStructure(lParam, typeof(Native.RECT));
                if (AdjustSizing(ref r, wParam.ToInt32(), VisualTreeHelper.GetDpi(this).DpiScaleX))
                {
                    Marshal.StructureToPtr(r, lParam, false);
                    handled = true;
                    return new IntPtr(1);
                }
            }
            else if (msg == Native.WM_WINDOWPOSCHANGING && Cfg.Layer == "Desktop")
            {
                var wp = (Native.WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(Native.WINDOWPOS));
                // keep behind normal windows; then re-apply the order between widgets
                if ((wp.flags & Native.SWP_NOZORDER) == 0 && !Manager.Restacking)
                {
                    wp.hwndInsertAfter = Native.HWND_BOTTOM;
                    Marshal.StructureToPtr(wp, lParam, false);
                    Manager.ScheduleRestack();
                }
            }
            return IntPtr.Zero;
        }

        void BodyMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) { OnBodyDoubleClick(); return; }
            if (!Cfg.Locked) { try { DragMove(); } catch { } }
        }

        void GripMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (Cfg.Locked) return;
            e.Handled = true;
            Native.ReleaseCapture();
            Native.SendMessage(hwnd, Native.WM_NCLBUTTONDOWN, new IntPtr(Native.HTBOTTOMRIGHT), IntPtr.Zero);
        }

        // ---------------------------------------------------------------- helpers

        static string[] DroppedImages(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return new string[0];
            var files = data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return new string[0];
            return Array.FindAll(files, StickerMaker.IsImageFile);
        }

        protected static DispatcherTimer MakeTimer(int ms, EventHandler tick)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += tick;
            return t;
        }

        protected static Brush Frozen(SolidColorBrush b) { b.Freeze(); return b; }

        // Thin rounded vertical scrollbar: no arrows, no track, thumb in the text colour,
        // faint at rest and brighter on hover/drag. Clicking above/below the thumb pages.
        static Style minimalScrollBar;
        public static Style MinimalScrollBar
        {
            get
            {
                if (minimalScrollBar == null)
                    minimalScrollBar = (Style)System.Windows.Markup.XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Track x:Name='PART_Track' IsDirectionReversed='True' Focusable='False'>
          <Track.DecreaseRepeatButton>
            <RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False'>
              <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
            </RepeatButton>
          </Track.DecreaseRepeatButton>
          <Track.Thumb>
            <Thumb>
              <Thumb.Template>
                <ControlTemplate TargetType='Thumb'>
                  <Border x:Name='bar' Width='3' CornerRadius='1.5' HorizontalAlignment='Center' Margin='0,2'
                          Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=TextBoxBase}}' Opacity='0.35'/>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'>
                      <Setter TargetName='bar' Property='Opacity' Value='0.6'/>
                      <Setter TargetName='bar' Property='Width' Value='5'/>
                      <Setter TargetName='bar' Property='CornerRadius' Value='2.5'/>
                    </Trigger>
                    <Trigger Property='IsDragging' Value='True'>
                      <Setter TargetName='bar' Property='Opacity' Value='0.8'/>
                      <Setter TargetName='bar' Property='Width' Value='5'/>
                      <Setter TargetName='bar' Property='CornerRadius' Value='2.5'/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Thumb.Template>
            </Thumb>
          </Track.Thumb>
          <Track.IncreaseRepeatButton>
            <RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False'>
              <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
            </RepeatButton>
          </Track.IncreaseRepeatButton>
        </Track>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");
                return minimalScrollBar;
            }
        }

        public static Brush ParseBrush(string s)
        {
            try { return Frozen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(s))); }
            catch { return Frozen(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14))); }
        }
    }
}
