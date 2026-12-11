using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KiwiRemote
{
    internal static class Star
    {
        public static readonly Color Yellow = Color.FromArgb(0xFF, 0xC6, 0x1A);
        public static readonly Color Dark = Color.FromArgb(0x1E, 0x1E, 0x24);
        public static readonly Color Orange = Color.FromArgb(0xFF, 0x7A, 0x1A);
        public static readonly Color Bg = Color.FromArgb(0xFF, 0xFB, 0xEA);
        public static readonly Color Green = Color.FromArgb(0x2E, 0x9E, 0x5B);
        public static readonly Color Red = Color.FromArgb(0xD9, 0x3B, 0x3B);
        public static readonly Color Muted = Color.FromArgb(0x6B, 0x6B, 0x78);

        public static GraphicsPath Path(float cx, float cy, float outer, float inner)
        {
            var pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double r = i % 2 == 0 ? outer : inner;
                double a = -Math.PI / 2 + i * Math.PI / 5;
                pts[i] = new PointF(cx + (float)(r * Math.Cos(a)), cy + (float)(r * Math.Sin(a)));
            }
            var p = new GraphicsPath();
            p.AddPolygon(pts);
            return p;
        }

        public static void DrawBadge(Graphics g, RectangleF r, Color ring, float ringWidth)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Dark)) g.FillEllipse(b, r);
            if (ringWidth > 0)
                using (var pen = new Pen(ring, ringWidth)) g.DrawEllipse(pen, r.X + ringWidth / 2, r.Y + ringWidth / 2, r.Width - ringWidth, r.Height - ringWidth);
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2 + r.Height * 0.02f;
            using (var path = Path(cx, cy, r.Width * 0.33f, r.Width * 0.14f))
            using (var b = new SolidBrush(Yellow)) g.FillPath(b, path);
        }
    }
}
