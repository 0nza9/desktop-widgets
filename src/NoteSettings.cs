using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PhotoFrame
{
    public class NoteSettings : SettingsBase
    {
        static readonly string[] BgSwatches = { "#E6141414", "#99141414", "#E62B3A42", "#E65A3E26", "#E66E1E1E", "#F2F2EEE6" };
        static readonly string[] TextSwatches = { "#FFFFFFFF", "#FFF2EEE6", "#FFE8C88A", "#FFB08D57", "#FF141414" };

        NoteWindow N;
        TextBox titleBox, autoLockBox, bgBox, textBox;
        CheckBox helloChk;
        Slider fontSlider, radiusSlider, opacitySlider;

        public NoteSettings(NoteWindow n) : base(n.Cfg, "Locked note – Settings")
        {
            N = n;
            titleBox = LiveTextBox(0);
            AddRow("Title", titleBox);
            AddRow("Text size", SliderRow(9, 28, 1, out fontSlider));

            AddSeparator();
            helloChk = Check("Require Windows Hello (your sign-in PIN) to open");
            AddRow("", helloChk);
            autoLockBox = LiveTextBox(60);
            var ap = new StackPanel { Orientation = Orientation.Horizontal };
            ap.Children.Add(autoLockBox);
            ap.Children.Add(new TextBlock { Text = "  minutes idle (0 = only when Windows locks)", VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray });
            AddRow("Lock again after", ap);
            AddRow("", new TextBlock
            {
                Text = "The note is always stored encrypted with your Windows account. It locks again when you lock Windows (Win+L).",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 11
            });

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
            titleBox.Text = C.NoteTitle;
            fontSlider.Value = C.FontSize;
            helloChk.IsChecked = C.RequireHello;
            autoLockBox.Text = C.AutoLockMin.ToString(CultureInfo.InvariantCulture);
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
            C.NoteTitle = titleBox.Text;
            C.FontSize = fontSlider.Value;
            C.RequireHello = helloChk.IsChecked == true;
            int m;
            if (int.TryParse(autoLockBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out m) && m >= 0) C.AutoLockMin = m;
            if (ValidColor(bgBox.Text)) C.BgColor = bgBox.Text.Trim();
            if (ValidColor(textBox.Text)) C.TextColor = textBox.Text.Trim();
            C.CornerRadius = radiusSlider.Value;
            C.Opacity = opacitySlider.Value;
            ApplyCommon();
            N.ApplyConfig();
        }
    }
}
