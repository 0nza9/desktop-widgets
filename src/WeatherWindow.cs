using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace PhotoFrame
{
    // Current conditions + daily forecast from Open-Meteo (free, no API key).
    public class WeatherWindow : WidgetBase
    {
        Grid bodyGrid;
        Border panel;
        ContentControl iconHost;
        TextBlock tempText, windText, cityText, descText, statusText;
        UniformGrid forecastGrid;
        DispatcherTimer refreshTimer, retryTimer;
        Dictionary<string, object> data;
        string fetchKey;
        int fetchSeq;
        double contentAspect;

        public WeatherWindow(Config cfg) : base(cfg)
        {
            Title = "Weather";
            MinWidth = TB + 120; MinHeight = 50;
            refreshTimer = MakeTimer(15 * 60000, delegate { Refresh(); });
            retryTimer = MakeTimer(2 * 60000, delegate { retryTimer.Stop(); Refresh(); });
            Build();
            data = LoadCache();
            ApplyConfig();
        }

        protected override SettingsBase CreateSettings() { return new WeatherSettings(this); }

        protected override void OnBodyDoubleClick() { Refresh(); }

        protected override void AddMenuItems(ContextMenu m)
        {
            AddItem(m, "Refresh now", Refresh);
            m.Items.Add(new Separator());
        }

        // ---------------------------------------------------------------- UI

        void Build()
        {
            var font = new FontFamily("Segoe UI");
            panel = new Border { Padding = new Thickness(16, 12, 16, 8) };
            TextElement.SetFontFamily(panel, font);
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // top row: icon | temp + wind | city + description
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            iconHost = new ContentControl { Width = 50, Height = 50, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) };
            top.Children.Add(iconHost);
            var tempCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tempText = new TextBlock { Text = "--°", FontSize = 30, FontWeight = FontWeights.Light, Margin = new Thickness(0, -6, 0, -2) };
            windText = new TextBlock { Text = "Wind: --", FontSize = 9, Opacity = 0.8 };
            tempCol.Children.Add(tempText);
            tempCol.Children.Add(windText);
            top.Children.Add(tempCol);
            var placeCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            cityText = new TextBlock { Text = Cfg.City, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };
            descText = new TextBlock { Text = "", FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };
            placeCol.Children.Add(cityText);
            placeCol.Children.Add(descText);
            top.Children.Add(placeCol);
            Grid.SetRow(top, 0);
            g.Children.Add(top);

            forecastGrid = new UniformGrid { Rows = 1 };
            Grid.SetRow(forecastGrid, 1);
            g.Children.Add(forecastGrid);

            var foot = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var credit = new TextBlock { Text = "Powered by Open-Meteo", FontSize = 7.5, Opacity = 0.55 };
            DockPanel.SetDock(credit, Dock.Right);
            statusText = new TextBlock { FontSize = 7.5, Opacity = 0.55 };
            foot.Children.Add(credit);
            foot.Children.Add(statusText);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);

            panel.Child = g;
            panel.SizeChanged += delegate
            {
                if (panel.ActualHeight <= 0) return;
                double a = panel.ActualWidth / panel.ActualHeight;
                if (Math.Abs(a - contentAspect) > 0.001) { contentAspect = a; FitToAspect(); }
            };

            // the whole panel scales with the window
            var vb = new Viewbox { Stretch = Stretch.Uniform, Child = panel };
            bodyGrid = new Grid();
            bodyGrid.Children.Add(vb);

            AddToolButton("", "Refresh now", Refresh);
            SetBody(bodyGrid);
        }

        void FitToAspect()
        {
            if (contentAspect <= 0) return;
            double w = Width - TB;
            if (w > 0) Height = Math.Max(MinHeight, w / contentAspect);
        }

        protected override bool AdjustSizing(ref Native.RECT r, int edge, double s)
        {
            if (contentAspect <= 0) return false;
            double tb = TB * s;
            if (edge == 3 || edge == 6)
                r.Right = r.Left + (int)Math.Round((r.Bottom - r.Top) * contentAspect + tb);
            else
            {
                int nh = (int)Math.Round((r.Right - r.Left - tb) / contentAspect);
                if (edge == 4 || edge == 5) r.Top = r.Bottom - nh; else r.Bottom = r.Top + nh;
            }
            return true;
        }

        // ---------------------------------------------------------------- config

        public override void ApplyConfig()
        {
            panel.Background = ParseBrush(Cfg.BgColor);
            panel.CornerRadius = new CornerRadius(Math.Max(0, Cfg.CornerRadius));
            TextElement.SetForeground(panel, ParseBrush(Cfg.TextColor));
            Cfg.Days = Math.Max(3, Math.Min(7, Cfg.Days));
            panel.Width = Math.Max(300, Cfg.Days * 52 + 32);
            Opacity = Math.Max(0.15, Math.Min(1, Cfg.Opacity));
            UpdateLock();
            ApplyLayer();

            refreshTimer.Stop();
            refreshTimer.Interval = TimeSpan.FromMinutes(Math.Max(5, Cfg.RefreshMin));
            refreshTimer.Start();

            string key = Cfg.City + "|" + Cfg.Latitude + "|" + Cfg.Longitude + "|" + Cfg.TempUnit + "|" + Cfg.WindUnit + "|" + Cfg.Days;
            Render();
            if (key != fetchKey) { fetchKey = key; Refresh(); }
            SaveSoon();
        }

        // ---------------------------------------------------------------- data

        public void Refresh()
        {
            int seq = ++fetchSeq;
            string city = Cfg.City;
            double lat = Cfg.Latitude, lon = Cfg.Longitude;
            string url = null;
            string tu = Cfg.TempUnit == "F" ? "fahrenheit" : "celsius";
            string wu = Cfg.WindUnit == "kmh" ? "kmh" : Cfg.WindUnit == "mph" ? "mph" : "ms";
            int days = Cfg.Days;
            if (string.IsNullOrWhiteSpace(city) && (double.IsNaN(lat) || double.IsNaN(lon)))
            {
                statusText.Text = "Right-click › Settings to choose a city";
                return;
            }
            statusText.Text = "Updating…";

            var t = new Thread(delegate()
            {
                string place = null, json = null, error = null;
                try
                {
                    if (double.IsNaN(lat) || double.IsNaN(lon))
                    {
                        if (!Geocode(city, out lat, out lon, out place)) throw new Exception("City not found");
                    }
                    url = string.Format(CultureInfo.InvariantCulture,
                        "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}" +
                        "&current=temperature_2m,weather_code,wind_speed_10m,is_day" +
                        "&daily=weather_code,temperature_2m_max,temperature_2m_min" +
                        "&timezone=auto&forecast_days={2}&temperature_unit={3}&wind_speed_unit={4}",
                        lat, lon, days, tu, wu);
                    json = Download(url);
                }
                catch (Exception ex) { error = ex.Message; }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (seq != fetchSeq) return;
                    if (json == null)
                    {
                        statusText.Text = error == "City not found" ? "City not found" : "Offline · retrying";
                        retryTimer.Stop(); retryTimer.Start();
                        return;
                    }
                    if (place != null)
                    {
                        Cfg.Latitude = lat; Cfg.Longitude = lon; Cfg.PlaceName = place;
                        fetchKey = Cfg.City + "|" + Cfg.Latitude + "|" + Cfg.Longitude + "|" + Cfg.TempUnit + "|" + Cfg.WindUnit + "|" + Cfg.Days;
                        ReloadSettings();
                    }
                    try
                    {
                        data = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
                        SaveCache(json);
                        statusText.Text = "Updated " + DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
                    }
                    catch { statusText.Text = "Bad response"; }
                    Render();
                    SaveSoon();
                }));
            });
            t.IsBackground = true;
            t.Start();
        }

        public static bool Geocode(string city, out double lat, out double lon, out string place)
        {
            lat = lon = double.NaN; place = null;
            if (string.IsNullOrWhiteSpace(city)) return false;
            string json = Download("https://geocoding-api.open-meteo.com/v1/search?count=1&language=en&format=json&name=" + Uri.EscapeDataString(city.Trim()));
            var d = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
            object res;
            if (!d.TryGetValue("results", out res)) return false;
            var arr = res as object[];
            if (arr == null || arr.Length == 0) return false;
            var r = (Dictionary<string, object>)arr[0];
            lat = Convert.ToDouble(r["latitude"], CultureInfo.InvariantCulture);
            lon = Convert.ToDouble(r["longitude"], CultureInfo.InvariantCulture);
            place = Convert.ToString(r["name"]);
            object country;
            if (r.TryGetValue("country", out country) && country != null) place += ", " + country;
            return true;
        }

        static string Download(string url)
        {
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers[HttpRequestHeader.UserAgent] = "DesktopWidget/1.0";
                return wc.DownloadString(url);
            }
        }

        string CachePath { get { return Path.Combine(Config.Dir, Cfg.Id + ".weather.json"); } }

        void SaveCache(string json)
        {
            try { File.WriteAllText(CachePath, json, Encoding.UTF8); } catch { }
        }

        Dictionary<string, object> LoadCache()
        {
            try
            {
                if (File.Exists(CachePath))
                    return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(CachePath, Encoding.UTF8));
            }
            catch { }
            return null;
        }

        // ---------------------------------------------------------------- render

        static double Num(object o) { return o == null ? double.NaN : Convert.ToDouble(o, CultureInfo.InvariantCulture); }

        static string Deg(double v) { return double.IsNaN(v) ? "--°" : Math.Round(v).ToString(CultureInfo.InvariantCulture) + "°"; }

        void Render()
        {
            Brush fg = ParseBrush(Cfg.TextColor), bg = ParseBrush(Cfg.BgColor);
            string name = !string.IsNullOrEmpty(Cfg.PlaceName) ? Cfg.PlaceName.Split(',')[0]
                        : !string.IsNullOrWhiteSpace(Cfg.City) ? Cfg.City : "No city set";
            cityText.Text = name;
            forecastGrid.Children.Clear();

            Dictionary<string, object> cur = null, daily = null;
            if (data != null)
            {
                object o;
                if (data.TryGetValue("current", out o)) cur = o as Dictionary<string, object>;
                if (data.TryGetValue("daily", out o)) daily = o as Dictionary<string, object>;
            }

            if (cur != null)
            {
                int code = (int)Num(cur["weather_code"]);
                bool day = !cur.ContainsKey("is_day") || Num(cur["is_day"]) > 0;
                iconHost.Content = WeatherIcons.Make(WeatherIcons.Kind(code, day), 50, fg, bg);
                tempText.Text = Deg(Num(cur["temperature_2m"]));
                string unit = Cfg.WindUnit == "kmh" ? "km/h" : Cfg.WindUnit == "mph" ? "mph" : "m/s";
                windText.Text = "Wind: " + Math.Round(Num(cur["wind_speed_10m"])).ToString(CultureInfo.InvariantCulture) + " " + unit;
                descText.Text = WeatherIcons.Label(code);
            }
            else
            {
                iconHost.Content = WeatherIcons.Make("cloud", 50, fg, bg);
                tempText.Text = "--°"; windText.Text = "Wind: --"; descText.Text = "";
            }

            if (daily == null) return;
            var times = daily["time"] as object[];
            var codes = daily["weather_code"] as object[];
            var maxs = daily["temperature_2m_max"] as object[];
            var mins = daily["temperature_2m_min"] as object[];
            if (times == null || codes == null || maxs == null || mins == null) return;
            int n = Math.Min(Cfg.Days, times.Length);
            forecastGrid.Columns = n;
            for (int i = 0; i < n; i++)
            {
                DateTime dt;
                string label = i == 0 ? "Today"
                    : DateTime.TryParseExact(Convert.ToString(times[i]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)
                        ? dt.ToString("ddd", CultureInfo.InvariantCulture) : "";
                var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                col.Children.Add(new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) });
                var ic = WeatherIcons.Make(WeatherIcons.Kind((int)Num(codes[i]), true), 30, fg, bg);
                ic.HorizontalAlignment = HorizontalAlignment.Center;
                ic.Margin = new Thickness(0, 0, 0, 4);
                col.Children.Add(ic);
                col.Children.Add(new TextBlock { Text = Deg(Num(maxs[i])), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
                col.Children.Add(new TextBlock { Text = Deg(Num(mins[i])), FontSize = 13, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center });
                forecastGrid.Children.Add(col);
            }
        }
    }
}
