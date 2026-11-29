using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace PhotoFrame
{
    // Shared layout helpers + the rows every widget has (layer, stacking, startup, close).
    // Every change is applied live.
    public abstract class SettingsBase : Window
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "PhotoFrameWidget";
        protected static readonly string[] Swatches = { "#FF141414", "#FFF2EEE6", "#FF5A3E26", "#FFB08D57", "#FF2B3A42", "#FF6E1E1E", "#00000000" };

        protected Config C;
        protected bool loading;
        protected Grid grid;
        ComboBox layerCombo, stackCombo;
        CheckBox startupChk;

        protected SettingsBase(Config c, string title)
        {
            C = c;
            Title = title;
            Width = 460; SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            grid = new Grid { Margin = new Thickness(16) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Content = grid;
        }

        public abstract void Reload();
        protected abstract void Apply();

        // ---------------------------------------------------------------- common rows

        protected void AddCommonRows()
        {
            AddSeparator();
            layerCombo = Combo("On desktop (behind windows)", "Normal window", "Always on top");
            AddRow("Layer", layerCombo);
            stackCombo = Combo("Back (below other widgets)", "Middle", "Front (above other widgets)");
            stackCombo.ToolTip = "Order between widgets that are on the desktop layer. Same level: last clicked is on top.";
            AddRow("Stacking", stackCombo);
            startupChk = Check("Start with Windows"); AddRow("", startupChk);

            var close = new Button { Content = "Close", Padding = new Thickness(18, 4, 18, 4), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), IsDefault = true, IsCancel = true };
            close.Click += delegate { Close(); };
            AddRow("", close);
        }

        protected void LoadCommon()
        {
            layerCombo.SelectedIndex = C.Layer == "Normal" ? 1 : C.Layer == "Topmost" ? 2 : 0;
            stackCombo.SelectedIndex = Math.Max(0, Math.Min(2, C.StackLevel));
            startupChk.IsChecked = GetStartup();
        }

        protected void ApplyCommon()
        {
            C.Layer = layerCombo.SelectedIndex == 1 ? "Normal" : layerCombo.SelectedIndex == 2 ? "Topmost" : "Desktop";
            if (stackCombo.SelectedIndex >= 0) C.StackLevel = stackCombo.SelectedIndex;
            if (startupChk.IsChecked == true != GetStartup()) SetStartup(startupChk.IsChecked == true);
        }

        // ---------------------------------------------------------------- layout helpers

        protected void AddRow(string label, UIElement el)
        {
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (label.Length > 0)
            {
                var t = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 8, 5) };
                Grid.SetRow(t, r);
                grid.Children.Add(t);
            }
            var fe = el as FrameworkElement;
            if (fe != null && fe.Margin == new Thickness(0)) fe.Margin = new Thickness(0, 5, 0, 5);
            Grid.SetRow(el, r); Grid.SetColumn(el, 1);
            grid.Children.Add(el);
        }

        protected void AddSeparator()
        {
            var s = new Separator { Margin = new Thickness(0, 8, 0, 8) };
            int r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(s, r); Grid.SetColumnSpan(s, 2);
            grid.Children.Add(s);
        }

        protected CheckBox Check(string text)
        {
            var c = new CheckBox { Content = text };
            c.Checked += delegate { if (!loading) Apply(); };
            c.Unchecked += delegate { if (!loading) Apply(); };
            return c;
        }

        protected ComboBox Combo(params string[] items)
        {
            var c = new ComboBox();
            foreach (var i in items) c.Items.Add(i);
            c.SelectionChanged += delegate { if (!loading) Apply(); };
            return c;
        }

        protected TextBox LiveTextBox(double width)
        {
            var t = new TextBox { VerticalContentAlignment = VerticalAlignment.Center };
            if (width > 0) { t.Width = width; t.HorizontalAlignment = HorizontalAlignment.Left; }
            t.TextChanged += delegate { if (!loading) Apply(); };
            return t;
        }

        protected DockPanel SliderRow(double min, double max, double step, out Slider slider)
        {
            var s = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 10, IsSnapToTickEnabled = true, TickFrequency = step, VerticalAlignment = VerticalAlignment.Center };
            var val = new TextBlock { Width = 40, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray };
            s.ValueChanged += delegate
            {
                val.Text = step < 1 ? s.Value.ToString("0.00", CultureInfo.InvariantCulture) : s.Value.ToString("0", CultureInfo.InvariantCulture);
                if (!loading) Apply();
            };
            var d = new DockPanel();
            DockPanel.SetDock(val, Dock.Right);
            d.Children.Add(val); d.Children.Add(s);
            slider = s;
            return d;
        }

        // color text box + clickable swatches
        protected StackPanel ColorRow(out TextBox box, string[] swatches)
        {
            var tb = LiveTextBox(90);
            var cp = new StackPanel { Orientation = Orientation.Horizontal };
            cp.Children.Add(tb);
            foreach (var sw in swatches)
            {
                string hex = sw;
                var b = new Border
                {
                    Width = 20, Height = 20, Margin = new Thickness(5, 0, 0, 0), CornerRadius = new CornerRadius(3),
                    BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = hex,
                    Background = hex.StartsWith("#00")
                        ? (Brush)new LinearGradientBrush(Colors.White, Colors.LightGray, 45)
                        : WidgetBase.ParseBrush(hex)
                };
                b.MouseLeftButtonUp += delegate { tb.Text = hex; };
                cp.Children.Add(b);
            }
            box = tb;
            return cp;
        }

        protected static bool ValidColor(string s)
        {
            try { ColorConverter.ConvertFromString(s.Trim()); return true; } catch { return false; }
        }

        // ---------------------------------------------------------------- autostart

        // Windows also keeps an approval record per startup entry (Task Manager > Startup apps).
        // Some builds skip entries that have no record, so we write one ("enabled") together with the Run value.
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        static readonly byte[] Enabled = { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

        static string ExeCommand { get { return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\""; } }

        // null = no record, true = disabled in Task Manager, false = enabled
        static bool? DisabledInTaskManager()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
            {
                var v = k == null ? null : k.GetValue(RunName) as byte[];
                if (v == null || v.Length == 0) return null;
                return (v[0] & 1) == 1;
            }
        }

        static bool GetStartup()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                if (k == null || k.GetValue(RunName) == null) return false;
            return DisabledInTaskManager() != true;
        }

        static void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, ExeCommand);
                else k.DeleteValue(RunName, false);
            }
            using (var a = Registry.CurrentUser.CreateSubKey(ApprovedKey))
            {
                if (on) a.SetValue(RunName, Enabled, RegistryValueKind.Binary);
                else a.DeleteValue(RunName, false);
            }
        }

        // At launch: if "Start with Windows" is on, keep the entry pointing at this exe (it may have been moved)
        // and add the missing approval record. Never overrides a "Disabled" set in Task Manager.
        public static void RepairStartup()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null || k.GetValue(RunName) == null) return;
                    bool? disabled = DisabledInTaskManager();
                    if (disabled == true) return;
                    if (!string.Equals(k.GetValue(RunName) as string, ExeCommand, StringComparison.OrdinalIgnoreCase))
                        k.SetValue(RunName, ExeCommand);
                    if (disabled == null)
                        using (var a = Registry.CurrentUser.CreateSubKey(ApprovedKey))
                            a.SetValue(RunName, Enabled, RegistryValueKind.Binary);
                }
            }
            catch { }
        }
    }
}
