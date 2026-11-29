using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PhotoFrame
{
    // Turns any image into a sticker PNG: removes a plain (solid-color) background,
    // softens and de-fringes the edges, trims empty margins.
    public static class StickerMaker
    {
        const int MaxSide = 2000;           // stickers don't need more; keeps processing fast
        public const string OriginalDir = "_original";

        public static string StickersRoot { get { return Path.Combine(Config.Dir, "stickers"); } }

        public static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

        public static bool IsImageFile(string path)
        {
            return File.Exists(path) && Array.IndexOf(ImageExts, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        public static string OutputPath(string stickerDir) { return Path.Combine(stickerDir, "sticker.png"); }

        public static bool IsManagedFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return false;
            string root = Path.GetFullPath(StickersRoot).TrimEnd('\\') + "\\";
            return Path.GetFullPath(folder).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        public static string OriginalPath(string stickerDir)
        {
            string d = Path.Combine(stickerDir, OriginalDir);
            if (!Directory.Exists(d)) return null;
            foreach (var f in Directory.GetFiles(d)) return f;
            return null;
        }

        // Runs on a background STA thread; done(status) is called on the dispatcher.
        public static void ProcessAsync(string originalPath, string outPng, bool removeBg, double tol, bool enclosed,
                                        Dispatcher d, Action<string> done)
        {
            var t = new Thread(delegate()
            {
                string status;
                try { status = Process(LoadFile(originalPath), outPng, removeBg, tol, enclosed); }
                catch (Exception ex) { status = "Error: " + ex.Message; }
                d.BeginInvoke(new Action(delegate { done(status); }));
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        public static BitmapSource LoadFile(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            using (var ms = new MemoryStream(data))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.StreamSource = ms;
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }

        public static void SavePng(BitmapSource bmp, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            string tmp = path + ".tmp";
            using (var fs = File.Create(tmp)) enc.Save(fs);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        // Returns a short status for the UI.
        public static string Process(BitmapSource src, string outPng, bool removeBg, double tol, bool enclosed)
        {
            double scale = Math.Min(1.0, (double)MaxSide / Math.Max(src.PixelWidth, src.PixelHeight));
            if (scale < 1)
            {
                var tb = new TransformedBitmap(src, new ScaleTransform(scale, scale));
                tb.Freeze();
                src = tb;
            }
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            conv.CopyPixels(px, stride, 0);

            // some clipboard bitmaps come with an all-zero alpha channel: treat them as opaque
            bool anyAlpha = false;
            for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { anyAlpha = true; break; }
            if (!anyAlpha) for (int i = 3; i < px.Length; i += 4) px[i] = 255;

            // border statistics
            var border = new List<int>();
            for (int x = 0; x < w; x++) { border.Add(x); border.Add((h - 1) * w + x); }
            for (int y = 1; y < h - 1; y++) { border.Add(y * w); border.Add(y * w + w - 1); }
            int transparentBorder = 0;
            foreach (int i in border) if (px[i * 4 + 3] < 250) transparentBorder++;
            bool alreadyTransparent = transparentBorder > border.Count / 10;

            string status;
            bool trim = alreadyTransparent;
            if (alreadyTransparent) status = "Already transparent – kept as is";
            else if (!removeBg) status = "Background kept";
            else
            {
                // background color = per-channel median of the border
                byte bb = Median(px, border, 0), bg = Median(px, border, 1), br = Median(px, border, 2);
                int similar = 0;
                foreach (int i in border) if (Dist(px, i, bb, bg, br) < tol) similar++;
                if (similar < border.Count * 0.5)
                    status = "Background too varied for automatic removal – try Paint › Remove background, then drop the result here";
                else
                {
                    RemoveBackground(px, w, h, border, bb, bg, br, tol, enclosed);
                    status = "Background removed";
                    trim = true;
                }
            }

            BitmapSource result;
            if (trim) result = Trim(px, w, h);
            else result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
            result.Freeze();
            Directory.CreateDirectory(Path.GetDirectoryName(outPng));
            SavePng(result, outPng);
            return status;
        }

        static byte Median(byte[] px, List<int> idx, int c)
        {
            var hist = new int[256];
            foreach (int i in idx) hist[px[i * 4 + c]]++;
            int half = idx.Count / 2, acc = 0;
            for (int v = 0; v < 256; v++) { acc += hist[v]; if (acc > half) return (byte)v; }
            return 255;
        }

        static double Dist(byte[] px, int i, byte b, byte g, byte r)
        {
            int o = i * 4;
            int db = px[o] - b, dg = px[o + 1] - g, dr = px[o + 2] - r;
            return Math.Sqrt(db * db + dg * dg + dr * dr);
        }

        static void RemoveBackground(byte[] px, int w, int h, List<int> border, byte bb, byte bg, byte br, double tol, bool enclosed)
        {
            int n = w * h;
            var isBg = new bool[n];
            var queue = new int[n];
            int head = 0, tail = 0;

            // flood fill from every border pixel that looks like the background
            foreach (int i in border)
                if (!isBg[i] && Dist(px, i, bb, bg, br) < tol) { isBg[i] = true; queue[tail++] = i; }
            Flood(px, w, h, isBg, queue, ref head, ref tail, bb, bg, br, tol);

            // optionally: enclosed pockets of background color (e.g. between a guitar's neck and body)
            if (enclosed)
            {
                double strict = tol * 0.6;
                int minArea = Math.Max(40, n / 4000);
                var seen = new bool[n];
                var region = new List<int>();
                for (int i = 0; i < n; i++)
                {
                    if (isBg[i] || seen[i] || Dist(px, i, bb, bg, br) >= strict) continue;
                    region.Clear();
                    head = tail = 0;
                    seen[i] = true; queue[tail++] = i;
                    while (head < tail)
                    {
                        int p = queue[head++];
                        region.Add(p);
                        int x = p % w, y = p / w;
                        if (x > 0) Try(px, seen, queue, ref tail, p - 1, bb, bg, br, strict);
                        if (x < w - 1) Try(px, seen, queue, ref tail, p + 1, bb, bg, br, strict);
                        if (y > 0) Try(px, seen, queue, ref tail, p - w, bb, bg, br, strict);
                        if (y < h - 1) Try(px, seen, queue, ref tail, p + w, bb, bg, br, strict);
                    }
                    if (region.Count >= minArea) foreach (int p in region) isBg[p] = true;
                }
            }

            // soft, de-fringed edge (2px band next to the background):
            // estimate the pixel's true color F from the most "solid" nearby subject pixel, then
            // coverage a = how far the pixel goes from the background towards F, and un-mix the background out
            var band = Dilate(isBg, w, h);
            band = Dilate(band, w, h);
            var src = (byte[])px.Clone();
            var newA = new byte[n];
            for (int i = 0; i < n; i++) newA[i] = isBg[i] ? (byte)0 : px[i * 4 + 3];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (isBg[i] || !band[i]) continue;
                    // F = subject pixel furthest from the background colour within 7x7
                    int f = i; double fd = -1;
                    for (int dy = -3; dy <= 3; dy++)
                        for (int dx = -3; dx <= 3; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                            int j = yy * w + xx;
                            if (isBg[j]) continue;
                            double dj = Dist(src, j, bb, bg, br);
                            if (dj > fd) { fd = dj; f = j; }
                        }
                    int o = i * 4, fo = f * 4;
                    double fb = src[fo] - bb, fg = src[fo + 1] - bg, fr = src[fo + 2] - br;
                    double len2 = fb * fb + fg * fg + fr * fr;
                    double a = 1;
                    if (len2 > 1)
                    {
                        double cb = src[o] - bb, cg = src[o + 1] - bg, cr = src[o + 2] - br;
                        a = (cb * fb + cg * fg + cr * fr) / len2;
                        a = a < 0 ? 0 : a > 1 ? 1 : a;
                    }
                    if (a < 0.06) { newA[i] = 0; continue; }
                    px[o] = Unmix(src[o], bb, a);
                    px[o + 1] = Unmix(src[o + 1], bg, a);
                    px[o + 2] = Unmix(src[o + 2], br, a);
                    newA[i] = (byte)Math.Round(src[o + 3] * a);
                }
            }
            for (int i = 0; i < n; i++)
            {
                px[i * 4 + 3] = newA[i];
                if (newA[i] == 0) { px[i * 4] = 0; px[i * 4 + 1] = 0; px[i * 4 + 2] = 0; }
            }
        }

        static void Flood(byte[] px, int w, int h, bool[] isBg, int[] queue, ref int head, ref int tail,
                          byte bb, byte bg, byte br, double tol)
        {
            while (head < tail)
            {
                int p = queue[head++];
                int x = p % w, y = p / w;
                if (x > 0) Try(px, isBg, queue, ref tail, p - 1, bb, bg, br, tol);
                if (x < w - 1) Try(px, isBg, queue, ref tail, p + 1, bb, bg, br, tol);
                if (y > 0) Try(px, isBg, queue, ref tail, p - w, bb, bg, br, tol);
                if (y < h - 1) Try(px, isBg, queue, ref tail, p + w, bb, bg, br, tol);
            }
        }

        static void Try(byte[] px, bool[] mark, int[] queue, ref int tail, int i, byte bb, byte bg, byte br, double tol)
        {
            if (mark[i] || Dist(px, i, bb, bg, br) >= tol) return;
            mark[i] = true;
            queue[tail++] = i;
        }

        // pixels that are background or touch it (3x3)
        static bool[] Dilate(bool[] m, int w, int h)
        {
            var r = new bool[m.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool v = false;
                    for (int dy = -1; dy <= 1 && !v; dy++)
                        for (int dx = -1; dx <= 1 && !v; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx >= 0 && yy >= 0 && xx < w && yy < h && m[yy * w + xx]) v = true;
                        }
                    r[y * w + x] = v;
                }
            return r;
        }

        static byte Unmix(byte c, byte bgc, double a)
        {
            double v = (c - (1 - a) * bgc) / a;
            return (byte)(v < 0 ? 0 : v > 255 ? 255 : Math.Round(v));
        }

        // crop to the visible pixels (+2px margin)
        static BitmapSource Trim(byte[] px, int w, int h)
        {
            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (px[(y * w + x) * 4 + 3] > 8)
                    {
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
            int stride = w * 4;
            if (maxX < 0) return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
            minX = Math.Max(0, minX - 2); minY = Math.Max(0, minY - 2);
            maxX = Math.Min(w - 1, maxX + 2); maxY = Math.Min(h - 1, maxY + 2);
            int cw = maxX - minX + 1, ch = maxY - minY + 1, cs = cw * 4;
            var outPx = new byte[cs * ch];
            for (int y = 0; y < ch; y++)
                Buffer.BlockCopy(px, (minY + y) * stride + minX * 4, outPx, y * cs, cs);
            return BitmapSource.Create(cw, ch, 96, 96, PixelFormats.Bgra32, null, outPx, cs);
        }
    }
}
