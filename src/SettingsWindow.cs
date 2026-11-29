using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PhotoFrame
{
    // Photo frame / sticker settings.
    public class SettingsWindow : SettingsBase
    {
        FrameWindow F;
        TextBox folderBox, intervalBox, colorBox;
        CheckBox subChk, shuffleChk, aspectChk;
        ComboBox fitCombo, shapeCombo;
        Slider radiusSlider, borderSlider, opacitySlider, sharpSlider, rotSlider;

        public SettingsWindow(FrameWindow f) : base(f.Cfg, "Photo Frame – Settings")
        {
            F = f;

            folderBox = new TextBox { VerticalContentAlignment = VerticalAlignment.Center };
            folderBox.LostFocus += delegate { Apply(); };
            folderBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) Apply(); };
            var browse = new Button { Content = "Browse…", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
            browse.Click += delegate { Browse(); };
            var fp = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            fp.Children.Add(browse); fp.Children.Add(folderBox);
            AddRow("Image folder", fp);

            subChk = Check("Include subfolders"); AddRow("", subChk);

            intervalBox = LiveTextBox(70);
            var ip = new StackPanel { Orientation = Orientation.Horizontal };
            ip.Children.Add(intervalBox);
            ip.Children.Add(new TextBlock { Text = "  seconds (0 = never)", VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray });
            AddRow("Change image every", ip);

            shuffleChk = Check("Shuffle order"); AddRow("", shuffleChk);

            AddSeparator();

            fitCombo = Combo("Fill frame (crop)", "Fit whole image");
            AddRow("Image fit", fitCombo);
            aspectChk = Check("Frame follows image proportions"); AddRow("", aspectChk);
            AddRow("Sharpness", SliderRow(0, 100, 5, out sharpSlider));
            var rotRow = SliderRow(-180, 180, 1, out rotSlider);
            var rotReset = new Button { Content = "0°", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Reset rotation (tip: Ctrl + scroll on the widget)" };
            rotReset.Click += delegate { rotSlider.Value = 0; };
            DockPanel.SetDock(rotReset, Dock.Right);
            rotRow.Children.Insert(0, rotReset);
            AddRow("Rotation (degrees)", rotRow);

            shapeCombo = Combo("Rectangle", "Rounded", "Ellipse");
            AddRow("Shape", shapeCombo);
            AddRow("Corner radius", SliderRow(0, 200, 1, out radiusSlider));
            AddRow("Border thickness", SliderRow(0, 60, 1, out borderSlider));
            AddRow("Frame color (#AARRGGBB)", ColorRow(out colorBox, Swatches));
            AddRow("Opacity", SliderRow(0.2, 1, 0.05, out opacitySlider));

            AddCommonRows();
            Reload();
        }

        public override void Reload()
        {
            loading = true;
            folderBox.Text = C.Folder;
            subChk.IsChecked = C.IncludeSubfolders;
            intervalBox.Text = C.IntervalSec.ToString(CultureInfo.InvariantCulture);
            shuffleChk.IsChecked = C.Shuffle;
            fitCombo.SelectedIndex = C.Fit == "Fit" ? 1 : 0;
            aspectChk.IsChecked = C.KeepAspect;
            sharpSlider.Value = C.Sharpen;
            rotSlider.Value = C.Rotation;
            shapeCombo.SelectedIndex = C.Shape == "Rectangle" ? 0 : C.Shape == "Ellipse" ? 2 : 1;
            radiusSlider.Value = C.CornerRadius;
            borderSlider.Value = C.BorderSize;
            colorBox.Text = C.FrameColor;
            opacitySlider.Value = C.Opacity;
            LoadCommon();
            loading = false;
        }

        protected override void Apply()
        {
            if (loading) return;
            C.Folder = folderBox.Text.Trim().Trim('"');
            C.IncludeSubfolders = subChk.IsChecked == true;
            int iv;
            if (int.TryParse(intervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv) && iv >= 0) C.IntervalSec = iv;
            C.Shuffle = shuffleChk.IsChecked == true;
            C.Fit = fitCombo.SelectedIndex == 1 ? "Fit" : "Fill";
            C.KeepAspect = aspectChk.IsChecked == true;
            C.Sharpen = sharpSlider.Value;
            C.Rotation = rotSlider.Value;
            C.Shape = shapeCombo.SelectedIndex == 0 ? "Rectangle" : shapeCombo.SelectedIndex == 2 ? "Ellipse" : "Rounded";
            C.CornerRadius = radiusSlider.Value;
            C.BorderSize = borderSlider.Value;
            if (ValidColor(colorBox.Text)) C.FrameColor = colorBox.Text.Trim();
            C.Opacity = opacitySlider.Value;
            ApplyCommon();
            F.ApplyConfig();
        }

        void Browse()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Choose the folder with your images";
                dlg.SelectedPath = C.Folder;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    folderBox.Text = dlg.SelectedPath;
                    Apply();
                }
            }
        }
    }
}
