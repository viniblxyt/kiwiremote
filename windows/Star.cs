using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;

namespace KiwiRemote
{
    /// <summary>Cores, a estrela e o logo do KiwiRemote (o mesmo desenho do ícone do celular).</summary>
    internal static class Star
    {
        public static readonly Color Yellow = Color.FromArgb(0xFF, 0xC6, 0x1A);
        public static readonly Color Light = Color.FromArgb(0xFF, 0xE4, 0x7A);
        public static readonly Color Deep = Color.FromArgb(0xFF, 0x9F, 0x0A);
        public static readonly Color Navy = Color.FromArgb(0x2B, 0x2B, 0x45);
        public static readonly Color Ink = Color.FromArgb(0x12, 0x12, 0x19);
        public static readonly Color Orange = Color.FromArgb(0xFF, 0x8A, 0x1A);

        // tema escuro do app
        public static readonly Color Bg = Color.FromArgb(0x0F, 0x0F, 0x15);
        public static readonly Color Card = Color.FromArgb(0x1A, 0x1A, 0x24);
        public static readonly Color Card2 = Color.FromArgb(0x26, 0x26, 0x33);
        public static readonly Color Line = Color.FromArgb(0x2C, 0x2C, 0x3A);
        public static readonly Color Text = Color.FromArgb(0xF5, 0xF5, 0xF8);
        public static readonly Color Muted = Color.FromArgb(0x9C, 0x9C, 0xB0);
        public static readonly Color Green = Color.FromArgb(0x3D, 0xDC, 0x84);
        public static readonly Color Red = Color.FromArgb(0xFF, 0x4D, 0x57);
        public static readonly Color Dark = Color.FromArgb(0x16, 0x16, 0x1E);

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

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Estrela com degradê e pontas arredondadas, e as duas ondas de sinal. Quadrado [x,y,s] no espaço 108 do ícone.</summary>
        public static void DrawLogo(Graphics g, float x, float y, float s, bool waves = true, bool glow = true)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = s / 108f;
            Func<float, float> X = v => x + v * k, Y = v => y + v * k;
            if (glow)
            {
                using (var gp = new GraphicsPath())
                {
                    gp.AddEllipse(X(16), Y(24), 68 * k, 68 * k);
                    using (var pb = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(0x59, Yellow), SurroundColors = new[] { Color.FromArgb(0, Yellow) } })
                        g.FillPath(pb, gp);
                }
            }
            using (var star = Path(X(50), Y(58), 25 * k, 25 * k * 0.45f))
            using (var br = new LinearGradientBrush(new PointF(0, Y(32)), new PointF(0, Y(84)), Light, Deep))
            {
                br.InterpolationColors = new ColorBlend { Colors = new[] { Light, Yellow, Deep }, Positions = new[] { 0f, 0.55f, 1f } };
                using (var pen = new Pen(br, 5 * k) { LineJoin = LineJoin.Round }) g.DrawPath(pen, star);
                g.FillPath(br, star);
            }
            if (waves)
            {
                using (var p1 = new Pen(Color.FromArgb(0xE6, Color.White), 4 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(p1, X(64 - 9), Y(42 - 9), 18 * k, 18 * k, -75, 80);
                using (var p2 = new Pen(Color.FromArgb(0x8C, Color.White), 4 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(p2, X(64 - 16), Y(42 - 16), 32 * k, 32 * k, -75, 80);
            }
        }

        /// <summary>O ícone completo: quadrado arredondado azul-escuro com o logo.</summary>
        public static void DrawIcon(Graphics g, RectangleF r)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RoundRect(r, r.Width * 0.24f))
            using (var bg = new LinearGradientBrush(r, Navy, Ink, 45f))
                g.FillPath(bg, path);
            float s = r.Width * 1.32f;
            DrawLogo(g, r.X - (s - r.Width) / 2, r.Y - (s - r.Width) / 2, s);
        }

        /// <summary>Lê "#RRGGBB"; se não der, usa a cor padrão.</summary>
        public static Color ParseColor(string s, Color fallback)
        {
            if (s != null && s.Length == 7 && s[0] == '#')
            {
                int v;
                if (int.TryParse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                    return Color.FromArgb((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
            }
            return fallback;
        }

        /// <summary>Texto escuro ou claro, o que ler melhor sobre a cor.</summary>
        public static Color OnColor(Color c) =>
            (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.6 ? Dark : Color.White;
    }

    /// <summary>Quem está controlando: a IA (nome e cor que ela escolheu) ou uma pessoa por outro aparelho.</summary>
    internal sealed class Controller
    {
        public readonly string Kind, Name;
        public readonly Color Color;
        public static readonly Controller Default = new Controller("ai", "", Star.Yellow);

        public Controller(string kind, string name, Color color) { Kind = kind; Name = name ?? ""; Color = color; }

        public bool IsPerson => Kind == "person";
        public string Banner => Name.Trim().Length == 0 ? (IsPerson ? "Uma pessoa está controlando seu dispositivo" : "A IA está controlando seu dispositivo") : Name + " está controlando seu dispositivo";
        public string Tag => Name.Trim().Length == 0 ? (IsPerson ? "Pessoa" : "IA") : Name;

        public static Controller From(object o)
        {
            var d = Json.Obj(o);
            if (d.Count == 0) return Default;
            string kind = Json.Str(d, "kind") == "person" ? "person" : "ai";
            var name = new string(Json.Str(d, "name").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
            if (name.Length > 30) name = name.Substring(0, 30);
            var fallback = kind == "person" ? Color.FromArgb(0x3D, 0x8B, 0xFF) : Star.Yellow;
            return new Controller(kind, name, Star.ParseColor(Json.Str(d, "color"), fallback));
        }

        public override bool Equals(object obj) => obj is Controller c && c.Kind == Kind && c.Name == Name && c.Color.ToArgb() == Color.ToArgb();
        public override int GetHashCode() => (Kind + Name).GetHashCode() ^ Color.ToArgb();
    }
}
