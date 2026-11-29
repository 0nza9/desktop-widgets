using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PhotoFrame
{
    // Thin outline weather icons drawn on a 24x24 canvas.
    static class WeatherIcons
    {
        const string CloudData = "M7,18 H17.5 A3.5,3.5 0 0 0 17.5,11 A5,5 0 0 0 8,9.6 A4.3,4.3 0 0 0 7,18 Z";

        // WMO weather code -> icon kind + label
        public static string Kind(int code, bool day)
        {
            if (code == 0) return day ? "sun" : "moon";
            if (code == 1 || code == 2) return day ? "partly" : "partlynight";
            if (code == 3) return "cloud";
            if (code == 45 || code == 48) return "fog";
            if (code >= 51 && code <= 57) return "drizzle";
            if ((code >= 61 && code <= 67) || (code >= 80 && code <= 82)) return "rain";
            if ((code >= 71 && code <= 77) || code == 85 || code == 86) return "snow";
            if (code >= 95) return "thunder";
            return "cloud";
        }

        public static string Label(int code)
        {
            switch (code)
            {
                case 0: return "Clear sky";
                case 1: return "Mainly clear";
                case 2: return "Partly cloudy";
                case 3: return "Overcast clouds";
                case 45: case 48: return "Fog";
                case 51: case 53: case 55: return "Drizzle";
                case 56: case 57: return "Freezing drizzle";
                case 61: return "Light rain";
                case 63: return "Rain";
                case 65: return "Heavy rain";
                case 66: case 67: return "Freezing rain";
                case 71: return "Light snow";
                case 73: return "Snow";
                case 75: return "Heavy snow";
                case 77: return "Snow grains";
                case 80: case 81: return "Rain showers";
                case 82: return "Violent showers";
                case 85: case 86: return "Snow showers";
                case 95: return "Thunderstorm";
                case 96: case 99: return "Thunderstorm, hail";
                default: return "—";
            }
        }

        public static FrameworkElement Make(string kind, double size, Brush stroke, Brush bg)
        {
            var c = new Canvas { Width = 24, Height = 24 };
            switch (kind)
            {
                case "sun": Sun(c, stroke, 12, 12, 4.2, 1); break;
                case "moon": Moon(c, stroke, 0, 0, 1); break;
                case "partly":
                    Sun(c, stroke, 8.5, 8, 3, 0.75);
                    Cloud(c, stroke, bg, 2.5, 3, 0.85);
                    break;
                case "partlynight":
                    Moon(c, stroke, -3, -3, 0.75);
                    Cloud(c, stroke, bg, 2.5, 3, 0.85);
                    break;
                case "cloud": Cloud(c, stroke, null, 0, 0, 1); break;
                case "fog":
                    Cloud(c, stroke, null, 0, -3, 1);
                    Line(c, stroke, 6, 18.5, 18, 18.5);
                    Line(c, stroke, 8, 21, 16, 21);
                    break;
                case "drizzle":
                    Cloud(c, stroke, null, 0, -3, 1);
                    Line(c, stroke, 9, 18, 9, 19.2); Line(c, stroke, 9, 21, 9, 22.2);
                    Line(c, stroke, 12.5, 19, 12.5, 20.2);
                    Line(c, stroke, 16, 18, 16, 19.2); Line(c, stroke, 16, 21, 16, 22.2);
                    break;
                case "rain":
                    Cloud(c, stroke, null, 0, -3, 1);
                    Line(c, stroke, 9, 17.5, 9, 21); Line(c, stroke, 12.5, 18.5, 12.5, 22); Line(c, stroke, 16, 17.5, 16, 21);
                    break;
                case "snow":
                    Cloud(c, stroke, null, 0, -3, 1);
                    Dot(c, stroke, 9, 18.5); Dot(c, stroke, 12.5, 20.5); Dot(c, stroke, 16, 18.5);
                    Dot(c, stroke, 10.5, 22); Dot(c, stroke, 14.5, 22);
                    break;
                case "thunder":
                    Cloud(c, stroke, null, 0, -3, 1);
                    var bolt = new Path { Data = Geometry.Parse("M13.5,15 L10.5,19 H13.5 L11,22.5"), Stroke = stroke };
                    Style(bolt);
                    c.Children.Add(bolt);
                    break;
            }
            return new Viewbox { Width = size, Height = size, Child = c };
        }

        static void Style(Path p)
        {
            p.StrokeThickness = 1.25;
            p.StrokeLineJoin = PenLineJoin.Round;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
        }

        static void Cloud(Canvas c, Brush stroke, Brush fill, double dx, double dy, double scale)
        {
            var p = new Path { Data = Geometry.Parse(CloudData), Stroke = stroke, Fill = fill };
            Style(p);
            var tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform(scale, scale));
            tg.Children.Add(new TranslateTransform(dx, dy));
            p.RenderTransform = tg;
            c.Children.Add(p);
        }

        static void Sun(Canvas c, Brush stroke, double cx, double cy, double r, double scale)
        {
            var g = new GeometryGroup();
            g.Children.Add(new EllipseGeometry(new Point(cx, cy), r, r));
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4, r1 = r + 2.1 * scale, r2 = r + 4.2 * scale;
                g.Children.Add(new LineGeometry(new Point(cx + Math.Cos(a) * r1, cy + Math.Sin(a) * r1),
                                                new Point(cx + Math.Cos(a) * r2, cy + Math.Sin(a) * r2)));
            }
            var p = new Path { Data = g, Stroke = stroke };
            Style(p);
            c.Children.Add(p);
        }

        static void Moon(Canvas c, Brush stroke, double dx, double dy, double scale)
        {
            var g = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(new Point(11, 12.5), 7, 7),
                new EllipseGeometry(new Point(15.5, 9), 6, 6));
            var p = new Path { Data = g, Stroke = stroke };
            Style(p);
            var tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform(scale, scale, 12, 12));
            tg.Children.Add(new TranslateTransform(dx, dy));
            p.RenderTransform = tg;
            c.Children.Add(p);
        }

        static void Line(Canvas c, Brush stroke, double x1, double y1, double x2, double y2)
        {
            var p = new Path { Data = new LineGeometry(new Point(x1, y1), new Point(x2, y2)), Stroke = stroke };
            Style(p);
            c.Children.Add(p);
        }

        static void Dot(Canvas c, Brush fill, double x, double y)
        {
            var p = new Path { Data = new EllipseGeometry(new Point(x, y), 0.85, 0.85), Fill = fill };
            c.Children.Add(p);
        }
    }
}
