using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using static KiwiRemote.Native;

namespace KiwiRemote
{
    /// <summary>
    /// Bolinha de vidro com a estrela amarela, sempre por cima das janelas, visível enquanto o controle está ligado.
    /// Arrastar move (e encosta na borda). Clique abre o KiwiRemote. Segurar ~1 s para tudo.
    /// Enquanto alguém controla, um anel gira em volta na cor de quem está controlando.
    /// </summary>
    internal class Bubble : LayeredWindow
    {
        readonly Timer anim = new Timer { Interval = 33 };
        readonly Timer hold = new Timer { Interval = 100 };
        double phase;
        bool acting;
        Color ring = Star.Yellow;
        bool down, dragged, stoppedByHold;
        Point downScreen, downLoc, pos;
        DateTime downAt;
        public event Action OpenRequested;
        public event Action StopRequested;

        public Bubble() : base(false)
        {
            anim.Tick += (s, e) => { phase += 0.09; Draw(); };
            hold.Tick += (s, e) =>
            {
                if (down && !dragged && (DateTime.Now - downAt).TotalMilliseconds >= 900)
                {
                    down = false; stoppedByHold = true; hold.Stop(); Capture = false;
                    StopRequested?.Invoke();
                }
            };
        }

        int Full => Px(76);   // com espaço para o brilho e a sombra
        int Pad => Px(8);

        public void Place()
        {
            var c = Config.Current;
            var wa = Screen.PrimaryScreen.WorkingArea;
            var def = new Point(wa.Right - Full - Px(16), wa.Top + wa.Height / 3);
            var p = c.BubbleX >= 0 ? new Point(c.BubbleX, c.BubbleY) : def;
            if (!SystemInformation.VirtualScreen.Contains(new Rectangle(p, new Size(Full, Full)))) p = def;
            pos = p;
            Draw();
        }

        public void SetActing(bool on, Color color)
        {
            bool changed = on != acting || color.ToArgb() != ring.ToArgb();
            acting = on; ring = color;
            if (on && !anim.Enabled) anim.Start();
            if (!on && anim.Enabled) { anim.Stop(); phase = 0; }
            if (changed && Visible) Draw();
        }

        void Draw()
        {
            if (IsDisposed) return;
            int S = Full, pad = Pad;
            float d = S - 2 * pad;
            using (var bmp = NewCanvas(S, S))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(pad, pad, d, d);
                // sombra
                for (int i = 5; i >= 1; i--)
                    using (var b = new SolidBrush(Color.FromArgb(10, 0, 0, 0))) g.FillEllipse(b, r.X - i, r.Y - i + Px(2), r.Width + 2 * i, r.Height + 2 * i);
                // brilho na cor de quem controla
                if (acting)
                {
                    float k = (float)(0.5 + 0.5 * Math.Sin(phase * 2));
                    for (int i = 6; i >= 1; i--)
                        using (var b = new SolidBrush(Color.FromArgb((int)(12 + 10 * k), ring))) g.FillEllipse(b, r.X - i, r.Y - i, r.Width + 2 * i, r.Height + 2 * i);
                }
                // vidro escuro
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(r);
                    using (var b = new LinearGradientBrush(r, Color.FromArgb(240, 0x2E, 0x2E, 0x48), Color.FromArgb(240, 0x12, 0x12, 0x19), 90f)) g.FillPath(b, path);
                    // reflexo de vidro no topo
                    var top = new RectangleF(r.X + d * 0.14f, r.Y + d * 0.05f, d * 0.72f, d * 0.42f);
                    using (var tp = new GraphicsPath())
                    {
                        tp.AddEllipse(top);
                        using (var b = new LinearGradientBrush(top, Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f)) g.FillPath(b, tp);
                    }
                    using (var p = new Pen(Color.FromArgb(70, 255, 255, 255), Math.Max(1f, Px(1)))) g.DrawEllipse(p, r);
                }
                // estrela do logo
                float ls = d * 0.92f;
                Star.DrawLogo(g, r.X + (d - ls) / 2, r.Y + (d - ls) / 2 + d * 0.02f, ls, false, true);
                // anel que gira enquanto alguém controla
                if (acting)
                {
                    float w = Px(3.5);
                    var rr = new RectangleF(r.X + w / 2, r.Y + w / 2, d - w, d - w);
                    using (var p = new Pen(Color.FromArgb(70, ring), w)) g.DrawEllipse(p, rr);
                    using (var p = new Pen(ring, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawArc(p, rr, (float)(phase * 180 / Math.PI * 2.4) % 360, 110);
                }
                Present(bmp, pos);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            down = true; dragged = false; stoppedByHold = false;
            downScreen = Cursor.Position; downLoc = pos; downAt = DateTime.Now;
            hold.Start();
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!down) return;
            var p = Cursor.Position;
            int dx = p.X - downScreen.X, dy = p.Y - downScreen.Y;
            if (!dragged && Math.Abs(dx) + Math.Abs(dy) > Px(5)) dragged = true;
            if (dragged)
            {
                pos = new Point(downLoc.X + dx, downLoc.Y + dy);
                SetWindowPos(Handle, HWND_TOPMOST, pos.X, pos.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            hold.Stop();
            Capture = false;
            if (stoppedByHold) { stoppedByHold = false; return; }
            if (!down) return;
            down = false;
            if (dragged)
            {
                // encosta na borda mais perto
                var wa = Screen.FromPoint(new Point(pos.X + Full / 2, pos.Y + Full / 2)).WorkingArea;
                int x = (pos.X + Full / 2 < wa.Left + wa.Width / 2) ? wa.Left + Px(4) : wa.Right - Full - Px(4);
                int y = Math.Max(wa.Top, Math.Min(pos.Y, wa.Bottom - Full));
                pos = new Point(x, y);
                SetWindowPos(Handle, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
                var c = Config.Current;
                c.BubbleX = x; c.BubbleY = y; c.Save();
            }
            else OpenRequested?.Invoke();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { anim.Dispose(); hold.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
