using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PhotoFrame
{
    public class WeatherSettings : SettingsBase
    {
        static readonly string[] BgSwatches = { "#E6141414", "#99141414", "#E62B3A42", "#E65A3E26", "#E66E1E1E", "#00000000" };
        static readonly string[] TextSwatches = { "#FFFFFFFF", "#FFF2EEE6", "#FFE8C88A", "#FFB08D57", "#FF141414" };

        WeatherWindow W;
        TextBox cityBox, refreshBox, bgBox, textBox;
        TextBlock placeLabel;
        ComboBox tempCombo, windCombo;
        Slider daysSlider, radiusSlider, opacitySlider;

        public WeatherSettings(WeatherWindow w) : base(w.Cfg, "Weather – Settings")
        {
            W = w;

            cityBox = new TextBox { VerticalContentAlignment = VerticalAlignment.Center };
            cityBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) FindCity(); };
            var find = new Button { Content = "Find", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(6, 0, 0, 0) };
            find.Click += delegate { FindCity(); };
            var cp = new DockPanel();
            DockPanel.SetDock(find, Dock.Right);
            cp.Children.Add(find); cp.Children.Add(cityBox);
            AddRow("City", cp);
            placeLabel = new TextBlock { Foreground = Brushes.Gray, TextTrimming = TextTrimming.CharacterEllipsis };
            AddRow("", placeLabel);

            tempCombo = Combo("Celsius (°C)", "Fahrenheit (°F)");
            AddRow("Temperature", tempCombo);
            windCombo = Combo("m/s", "km/h", "mph");
            AddRow("Wind speed", windCombo);
            AddRow("Forecast days", SliderRow(3, 7, 1, out daysSlider));

            refreshBox = LiveTextBox(70);
            var rp = new StackPanel { Orientation = Orientation.Horizontal };
            rp.Children.Add(refreshBox);
            rp.Children.Add(new TextBlock { Text = "  minutes (min 5)", VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray });
            AddRow("Refresh every", rp);

            AddSeparator();
            AddRow("Background (#AARRGGBB)", ColorRow(out bgBox, BgSwatches));
            AddRow("Text color", ColorRow(out textBox, TextSwatches));
            AddRow("Corner radius", SliderRow(0, 30, 1, out radiusSlider));
            AddRow("Opacity", SliderRow(0.2, 1, 0.05, out opacitySlider));

            AddCommonRows();
            Reload();
        }

        public override void Reload()
        {
            loading = true;
            cityBox.Text = C.City;
            placeLabel.Text = string.IsNullOrEmpty(C.PlaceName) ? "" : "✓ " + C.PlaceName;
            tempCombo.SelectedIndex = C.TempUnit == "F" ? 1 : 0;
            windCombo.SelectedIndex = C.WindUnit == "kmh" ? 1 : C.WindUnit == "mph" ? 2 : 0;
            daysSlider.Value = C.Days;
            refreshBox.Text = C.RefreshMin.ToString(CultureInfo.InvariantCulture);
            bgBox.Text = C.BgColor;
            textBox.Text = C.TextColor;
            radiusSlider.Value = C.CornerRadius;
            opacitySlider.Value = C.Opacity;
            LoadCommon();
            loading = false;
        }

        protected override void Apply()
        {
            if (loading) return;
            C.TempUnit = tempCombo.SelectedIndex == 1 ? "F" : "C";
            C.WindUnit = windCombo.SelectedIndex == 1 ? "kmh" : windCombo.SelectedIndex == 2 ? "mph" : "ms";
            C.Days = (int)daysSlider.Value;
            int m;
            if (int.TryParse(refreshBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out m) && m >= 5) C.RefreshMin = m;
            if (ValidColor(bgBox.Text)) C.BgColor = bgBox.Text.Trim();
            if (ValidColor(textBox.Text)) C.TextColor = textBox.Text.Trim();
            C.CornerRadius = radiusSlider.Value;
            C.Opacity = opacitySlider.Value;
            ApplyCommon();
            W.ApplyConfig();
        }

        void FindCity()
        {
            string city = cityBox.Text.Trim();
            if (city.Length == 0) return;
            placeLabel.Text = "Searching…";
            var t = new Thread(delegate()
            {
                double lat = double.NaN, lon = double.NaN; string place = null; bool ok = false;
                try { ok = WeatherWindow.Geocode(city, out lat, out lon, out place); } catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (!ok) { placeLabel.Text = "✗ Not found (or offline)"; return; }
                    C.City = city; C.Latitude = lat; C.Longitude = lon; C.PlaceName = place;
                    placeLabel.Text = "✓ " + place;
                    W.ApplyConfig();
                }));
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
