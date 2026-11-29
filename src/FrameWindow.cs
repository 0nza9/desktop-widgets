using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PhotoFrame
{
    class DecodeResult
    {
        public BitmapSource Bitmap;
        public double Aspect;      // display width / height (after EXIF rotation)
        public bool Exact;         // bitmap is already at final device-pixel size: draw 1:1
        public int TargetW, TargetH;
    }

    public class FrameWindow : WidgetBase
    {
        static readonly string[] Exts = { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic" };
        static readonly string[] ColorPresets = { "#FF141414", "#FFF2EEE6", "#FF5A3E26", "#FFB08D57", "#FF2B3A42", "#00000000" };
        static readonly Random Rng = new Random();

        Grid frameHost, imageHost;
        Image imgA, imgB;
        bool aFront = true;
        TextBlock placeholder;
        DispatcherTimer slideTimer, redecodeTimer, rescanTimer;
        List<string> files = new List<string>();
        int index = -1, loadSeq = 0;
        string currentPath, scannedKey, renderKey;
        DecodeResult current;
        FileSystemWatcher watcher;

        public FrameWindow(Config cfg) : base(cfg)
        {
            Title = "Photo Frame";
            slideTimer = MakeTimer(60000, delegate { Step(1); });
            redecodeTimer = MakeTimer(450, delegate { redecodeTimer.Stop(); MaybeRedecode(); });
            rescanTimer = MakeTimer(1500, delegate { rescanTimer.Stop(); RescanFolder(true); });
            Build();
            ApplyConfig();
        }

        protected override SettingsBase CreateSettings() { return new SettingsWindow(this); }

        protected override void OnWidgetClosing() { if (watcher != null) watcher.Dispose(); }

        protected override void OnBodyDoubleClick() { OpenCurrent(); }

        // the image file changed on disk (e.g. sticker re-processed): show the new version
        public void ReloadImage()
        {
            if (currentPath != null) LoadImage(currentPath, false);
            else RescanFolder(false);
        }

        // ---------------------------------------------------------------- UI

        void Build()
        {
            frameHost = new Grid();
            imageHost = new Grid();
            imgA = new Image(); imgB = new Image { Opacity = 0 };
            RenderOptions.SetBitmapScalingMode(imgA, BitmapScalingMode.HighQuality);
            RenderOptions.SetBitmapScalingMode(imgB, BitmapScalingMode.HighQuality);
            placeholder = new TextBlock
            {
                Text = "No images found\nRight-click › Settings",
                Foreground = Brushes.Gray, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10), Visibility = Visibility.Collapsed
            };
            Panel.SetZIndex(placeholder, 5);
            imageHost.Children.Add(imgA);
            imageHost.Children.Add(imgB);
            imageHost.Children.Add(placeholder);
            frameHost.Children.Add(imageHost);

            frameHost.SizeChanged += delegate
            {
                UpdateGeometry();
                // while resizing, let WPF scale the old bitmap; a pixel-exact one follows shortly
                imgA.Stretch = FitStretch; imgB.Stretch = FitStretch;
                redecodeTimer.Stop(); redecodeTimer.Start();
            };
            frameHost.MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    // Ctrl + wheel: rotate in 5 degree steps
                    if (Cfg.Locked) return;
                    double r = Math.Round(Cfg.Rotation / 5) * 5 + (e.Delta > 0 ? -5 : 5);
                    Cfg.Rotation = NormalizeAngle(r);
                    ApplyConfig();
                    ReloadSettings();
                }
                else Step(e.Delta > 0 ? -1 : 1);
            };

            AddToolButton("", "Cycle frame color", CycleColor);
            AddToolButton("", "Next image (or scroll wheel)", delegate { Step(1); });
            SetBody(frameHost);
        }

        protected override void AddMenuItems(ContextMenu m)
        {
            AddItem(m, "Next image", delegate { Step(1); });
            AddItem(m, "Previous image", delegate { Step(-1); });
            m.Items.Add(new Separator());
            AddItem(m, "Open image", OpenCurrent);
            AddItem(m, "Show in Explorer", ShowInExplorer);
            m.Items.Add(new Separator());
        }

        // ---------------------------------------------------------------- config

        public override void ApplyConfig()
        {
            frameHost.Background = ParseBrush(Cfg.FrameColor);
            imageHost.Margin = new Thickness(Math.Max(0, Cfg.BorderSize));
            string rk = Cfg.Fit + "|" + Cfg.Sharpen + "|" + NormalizeAngle(Cfg.Rotation);
            bool renderChanged = renderKey != null && rk != renderKey;
            renderKey = rk;
            Opacity = Math.Max(0.15, Math.Min(1, Cfg.Opacity));
            UpdateGeometry();
            UpdateLock();
            ApplyLayer();

            slideTimer.Stop();
            if (Cfg.IntervalSec > 0)
            {
                slideTimer.Interval = TimeSpan.FromSeconds(Math.Max(2, Cfg.IntervalSec));
                slideTimer.Start();
            }

            string key = (Cfg.Folder ?? "") + "|" + Cfg.IncludeSubfolders + "|" + Cfg.Shuffle;
            if (key != scannedKey) { scannedKey = key; RescanFolder(true); }
            else if (renderChanged && currentPath != null) LoadImage(currentPath, false);

            if (Cfg.KeepAspect) FitToAspect();
            SaveSoon();
        }

        void UpdateGeometry()
        {
            double w = frameHost.ActualWidth, h = frameHost.ActualHeight;
            if (w <= 0 || h <= 0) return;
            double b = Math.Max(0, Cfg.BorderSize);
            frameHost.Clip = MakeGeometry(new Rect(0, 0, w, h), Cfg.CornerRadius);
            imageHost.Clip = MakeGeometry(new Rect(0, 0, Math.Max(0, w - 2 * b), Math.Max(0, h - 2 * b)), Math.Max(0, Cfg.CornerRadius - b));
        }

        Geometry MakeGeometry(Rect r, double radius)
        {
            if (Cfg.Shape == "Ellipse") return new EllipseGeometry(r);
            if (Cfg.Shape == "Rectangle") radius = 0;
            return new RectangleGeometry(r, radius, radius);
        }

        void CycleColor()
        {
            int i = Array.IndexOf(ColorPresets, Cfg.FrameColor.ToUpperInvariant());
            Cfg.FrameColor = ColorPresets[(i + 1) % ColorPresets.Length];
            ApplyConfig();
            ReloadSettings();
        }

        void FitToAspect()
        {
            double a = EffectiveAspect;
            if (a <= 0) return;
            double b = Math.Max(0, Cfg.BorderSize);
            double imgW = Width - TB - 2 * b;
            if (imgW <= 0) return;
            Height = Math.Max(MinHeight, imgW / a + 2 * b);
        }

        protected override bool AdjustSizing(ref Native.RECT r, int edge, double s)
        {
            double a = EffectiveAspect;
            if (!Cfg.KeepAspect || a <= 0) return false;
            double tb = TB * s, b = Math.Max(0, Cfg.BorderSize) * s;
            if (edge == 3 || edge == 6)
                r.Right = r.Left + (int)Math.Round((r.Bottom - r.Top - 2 * b) * a + 2 * b + tb);
            else
            {
                int nh = (int)Math.Round((r.Right - r.Left - tb - 2 * b) / a + 2 * b);
                if (edge == 4 || edge == 5) r.Top = r.Bottom - nh; else r.Bottom = r.Top + nh;
            }
            return true;
        }

        // ---------------------------------------------------------------- images

        void RescanFolder(bool keepCurrent)
        {
            string folder = Cfg.Folder;
            var list = new List<string>();
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            {
                try
                {
                    var opt = Cfg.IncludeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                    foreach (var f in Directory.EnumerateFiles(folder, "*", opt))
                        if (Array.IndexOf(Exts, Path.GetExtension(f).ToLowerInvariant()) >= 0) list.Add(f);
                }
                catch { }
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            if (Cfg.Shuffle)
                for (int i = list.Count - 1; i > 0; i--) { int j = Rng.Next(i + 1); var t = list[i]; list[i] = list[j]; list[j] = t; }
            files = list;
            SetupWatcher(folder);

            if (files.Count == 0)
            {
                index = -1; currentPath = null; current = null;
                imgA.Source = null; imgB.Source = null;
                placeholder.Visibility = Visibility.Visible;
                return;
            }
            placeholder.Visibility = Visibility.Collapsed;
            string want = keepCurrent && currentPath != null ? currentPath : Cfg.CurrentImage;
            int k = string.IsNullOrEmpty(want) ? -1 : files.FindIndex(f => string.Equals(f, want, StringComparison.OrdinalIgnoreCase));
            index = k < 0 ? 0 : k;
            if (!string.Equals(files[index], currentPath, StringComparison.OrdinalIgnoreCase))
                LoadImage(files[index], currentPath != null);
        }

        void SetupWatcher(string folder)
        {
            if (watcher != null && watcher.Path == folder && watcher.IncludeSubdirectories == Cfg.IncludeSubfolders) return;
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            try
            {
                watcher = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = Cfg.IncludeSubfolders,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                };
                FileSystemEventHandler onChange = delegate
                {
                    Dispatcher.BeginInvoke(new Action(delegate { rescanTimer.Stop(); rescanTimer.Start(); }));
                };
                watcher.Created += onChange;
                watcher.Deleted += onChange;
                watcher.Renamed += delegate(object s, RenamedEventArgs e) { onChange(s, e); };
                watcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        void Step(int delta)
        {
            if (files.Count == 0) return;
            index = ((index + delta) % files.Count + files.Count) % files.Count;
            LoadImage(files[index], true);
            if (Cfg.IntervalSec > 0) { slideTimer.Stop(); slideTimer.Start(); }
        }

        Stretch FitStretch { get { return Cfg.Fit == "Fit" ? Stretch.Uniform : Stretch.UniformToFill; } }

        double DpiScale { get { return VisualTreeHelper.GetDpi(this).DpiScaleX; } }

        // exact device-pixel size of the picture area
        void TargetPixelSize(out int tw, out int th)
        {
            double s = DpiScale;
            double b = Math.Max(0, Cfg.BorderSize);
            double w = imageHost.ActualWidth > 0 ? imageHost.ActualWidth : Width - TB - 2 * b;
            double h = imageHost.ActualHeight > 0 ? imageHost.ActualHeight : Height - 2 * b;
            tw = Math.Max(16, (int)Math.Round(w * s));
            th = Math.Max(16, (int)Math.Round(h * s));
        }

        void LoadImage(string path, bool fade)
        {
            int seq = ++loadSeq;
            int tw, th;
            TargetPixelSize(out tw, out th);
            bool fill = Cfg.Fit != "Fit";
            double s = DpiScale;
            double sharpen = Math.Max(0, Math.Min(100, Cfg.Sharpen)) / 100.0;
            double angle = NormalizeAngle(Cfg.Rotation);
            // STA thread: needed to render the rotated bitmap off the UI thread
            var worker = new Thread(delegate()
            {
                DecodeResult res = null;
                try { res = Decode(path, tw, th, fill, s, sharpen, angle); } catch { }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (seq != loadSeq) return;
                    if (res == null)
                    {
                        // unreadable file: drop it and move on
                        files.Remove(path);
                        if (files.Count == 0) { RescanFolder(false); return; }
                        index = Math.Max(0, index) % files.Count;
                        LoadImage(files[index], fade);
                        return;
                    }
                    currentPath = path; current = res;
                    Cfg.CurrentImage = path;
                    ShowBitmap(res, fade);
                    if (Cfg.KeepAspect) FitToAspect();
                    SaveSoon();
                }));
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.IsBackground = true;
            worker.Start();
        }

        public static double NormalizeAngle(double a)
        {
            a = a % 360;
            if (a > 180) a -= 360;
            if (a <= -180) a += 360;
            return Math.Abs(a) < 0.01 ? 0 : a;
        }

        // width/height of the image's bounding box once rotated
        static double RotatedAspect(double a, double deg)
        {
            double r = deg * Math.PI / 180, c = Math.Abs(Math.Cos(r)), s = Math.Abs(Math.Sin(r));
            return (a * c + s) / (a * s + c);
        }

        double EffectiveAspect
        {
            get { return current == null || current.Aspect <= 0 ? 0 : RotatedAspect(current.Aspect, NormalizeAngle(Cfg.Rotation)); }
        }

        static DecodeResult Decode(string path, int tw, int th, bool fill, double dpiScale, double sharpen, double angle)
        {
            byte[] data = File.ReadAllBytes(path);
            int pw, ph, rot = 0;
            using (var ms = new MemoryStream(data))
            {
                var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var fr = dec.Frames[0];
                pw = fr.PixelWidth; ph = fr.PixelHeight;
                try
                {
                    var md = fr.Metadata as BitmapMetadata;
                    if (md != null && md.ContainsQuery("System.Photo.Orientation"))
                    {
                        int o = Convert.ToInt32(md.GetQuery("System.Photo.Orientation"));
                        rot = o == 6 ? 90 : o == 3 ? 180 : o == 8 ? 270 : 0;
                    }
                }
                catch { }
            }
            bool swap = rot == 90 || rot == 270;
            double dw = swap ? ph : pw, dh = swap ? pw : ph;
            var result = new DecodeResult { Aspect = dw / dh, TargetW = tw, TargetH = th };
            double sc = fill ? Math.Max(tw / dw, th / dh) : Math.Min(tw / dw, th / dh);

            // rotated: scale so the rotated image fits (or covers) the picture area
            double ca = 1, sa = 0;
            int cw = tw, ch = th;
            if (angle != 0)
            {
                double rad = angle * Math.PI / 180;
                ca = Math.Abs(Math.Cos(rad)); sa = Math.Abs(Math.Sin(rad));
                double bw = dw * ca + dh * sa, bh = dw * sa + dh * ca;
                if (fill) sc = Math.Max((tw * ca + th * sa) / dw, (tw * sa + th * ca) / dh);
                else
                {
                    sc = Math.Min(tw / bw, th / bh);
                    cw = Math.Max(1, (int)Math.Round(bw * sc));
                    ch = Math.Max(1, (int)Math.Round(bh * sc));
                }
            }

            var bi = new BitmapImage();
            using (var ms = new MemoryStream(data))
            {
                bi.BeginInit();
                bi.StreamSource = ms;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                if (sc < 1)
                {
                    // one single resample, straight to the final pixel size
                    bi.DecodePixelWidth = Math.Max(1, (int)Math.Round(pw * sc));
                    bi.DecodePixelHeight = Math.Max(1, (int)Math.Round(ph * sc));
                }
                bi.EndInit();
            }
            bi.Freeze();
            BitmapSource bmp = bi;
            if (rot != 0) { var t = new TransformedBitmap(bi, new RotateTransform(rot)); t.Freeze(); bmp = t; }

            if (angle != 0)
            {
                // draw the rotated image onto a transparent canvas of the exact final size
                var dv = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                double iw = dw * sc, ih = dh * sc;
                using (var dc = dv.RenderOpen())
                {
                    dc.PushTransform(new TranslateTransform(cw / 2.0, ch / 2.0));
                    dc.PushTransform(new RotateTransform(angle));
                    dc.DrawImage(bmp, new Rect(-iw / 2, -ih / 2, iw, ih));
                    dc.Pop(); dc.Pop();
                }
                var rtb = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                bmp = rtb;
            }
            else
            {
                if (sc >= 1)
                {
                    // image smaller than the frame: let WPF upscale it
                    result.Bitmap = bmp;
                    return result;
                }
                if (fill)
                {
                    int kw = Math.Min(tw, bmp.PixelWidth), kh = Math.Min(th, bmp.PixelHeight);
                    var crop = new CroppedBitmap(bmp, new Int32Rect((bmp.PixelWidth - kw) / 2, (bmp.PixelHeight - kh) / 2, kw, kh));
                    crop.Freeze();
                    bmp = crop;
                }
            }

            var conv = new FormatConvertedBitmap(bmp, PixelFormats.Pbgra32, null, 0);
            int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            conv.CopyPixels(px, stride, 0);
            if (sharpen > 0) UnsharpMask(px, w, h, sharpen * 1.5);

            // DPI = screen DPI, so 1 bitmap pixel = 1 screen pixel with Stretch.None
            var final = BitmapSource.Create(w, h, 96 * dpiScale, 96 * dpiScale, PixelFormats.Pbgra32, null, px, stride);
            final.Freeze();
            result.Bitmap = final;
            result.Exact = true;
            return result;
        }

        // 3x3 gaussian unsharp mask on premultiplied BGRA
        static void UnsharpMask(byte[] px, int w, int h, double amount)
        {
            if (w < 3 || h < 3) return;
            int stride = w * 4;
            var src = (byte[])px.Clone();
            for (int y = 0; y < h; y++)
            {
                int y0 = Math.Max(0, y - 1), y2 = Math.Min(h - 1, y + 1);
                for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - 1), x2 = Math.Min(w - 1, x + 1);
                    int i = y * stride + x * 4;
                    int a = src[i + 3];
                    for (int c = 0; c < 3; c++)
                    {
                        int blur = (src[y0 * stride + x0 * 4 + c] + 2 * src[y0 * stride + x * 4 + c] + src[y0 * stride + x2 * 4 + c]
                                  + 2 * src[y * stride + x0 * 4 + c] + 4 * src[i + c] + 2 * src[y * stride + x2 * 4 + c]
                                  + src[y2 * stride + x0 * 4 + c] + 2 * src[y2 * stride + x * 4 + c] + src[y2 * stride + x2 * 4 + c]) >> 4;
                        int v = (int)Math.Round(src[i + c] + amount * (src[i + c] - blur));
                        px[i + c] = (byte)(v < 0 ? 0 : v > a ? a : v);
                    }
                }
            }
        }

        void MaybeRedecode()
        {
            if (current == null || currentPath == null) return;
            int tw, th;
            TargetPixelSize(out tw, out th);
            if (tw != current.TargetW || th != current.TargetH) LoadImage(currentPath, false);
            else ApplyStretch(aFront ? imgA : imgB, current);
        }

        void ApplyStretch(Image img, DecodeResult res)
        {
            img.Stretch = res.Exact ? Stretch.None : FitStretch;
        }

        void ShowBitmap(DecodeResult res, bool fade)
        {
            BitmapSource bmp = res.Bitmap;
            Image front = aFront ? imgA : imgB, back = aFront ? imgB : imgA;
            if (!fade || front.Source == null)
            {
                front.BeginAnimation(OpacityProperty, null);
                back.BeginAnimation(OpacityProperty, null);
                ApplyStretch(front, res);
                front.Source = bmp; front.Opacity = 1;
                back.Source = null; back.Opacity = 0;
                return;
            }
            // new image fades in on top of the old one, then the old one is released
            front.BeginAnimation(OpacityProperty, null);
            front.Opacity = 1;
            Panel.SetZIndex(front, 0);
            Panel.SetZIndex(back, 1);
            ApplyStretch(back, res);
            back.Source = bmp;
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700));
            Image old = front;
            anim.Completed += delegate { if (Panel.GetZIndex(old) == 0) { old.Source = null; } };
            back.BeginAnimation(OpacityProperty, anim);
            aFront = !aFront;
        }

        void OpenCurrent()
        {
            if (currentPath == null) return;
            try { Process.Start(new ProcessStartInfo(currentPath) { UseShellExecute = true }); } catch { }
        }

        void ShowInExplorer()
        {
            if (currentPath == null) return;
            try { Process.Start("explorer.exe", "/select,\"" + currentPath + "\""); } catch { }
        }

    }
}
