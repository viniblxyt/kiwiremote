using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KiwiRemote
{
    /// <summary>
    /// Bolinha redonda com a estrela amarela, sempre por cima das janelas, visível enquanto o controle está ligado.
    /// Arrastar move. Clique abre o KiwiRemote. Segurar ~1 s para tudo. Fica laranja e pulsando quando a IA está agindo.
    /// </summary>
    internal class Bubble : Form
    {
        readonly Timer anim = new Timer { Interval = 40 };
        readonly Timer hold = new Timer { Interval = 100 };
        double phase;
        bool down, dragged, stoppedByHold;
        Point downScreen, downLoc;
        DateTime downAt;
        public event Action OpenRequested;
        public event Action StopRequested;

        public Bubble()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Star.Dark;
            Text = "KiwiRemote";
            var tip = new ToolTip();
            tip.SetToolTip(this, "KiwiRemote ligado. Clique para abrir, segure para parar tudo.");
            anim.Tick += (s, e) => { phase += 0.12; Invalidate(); };
            hold.Tick += (s, e) =>
            {
                if (down && !dragged && (DateTime.Now - downAt).TotalMilliseconds >= 900)
                {
                    down = false; stoppedByHold = true; hold.Stop();
                    StopRequested?.Invoke();
                }
            };
        }

        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 | 0x08000000 | 0x8; // TOOLWINDOW | NOACTIVATE | TOPMOST
                return cp;
            }
        }

        int Px(int dp) => (int)Math.Round(dp * DeviceDpi / 96.0);

        public void Place()
        {
            int s = Px(56);
            Size = new Size(s, s);
            using (var path = new GraphicsPath()) { path.AddEllipse(0, 0, s, s); Region = new Region(path); }
            var c = Config.Current;
            var wa = Screen.PrimaryScreen.WorkingArea;
            var p = c.BubbleX >= 0 ? new Point(c.BubbleX, c.BubbleY) : new Point(wa.Right - s - Px(24), wa.Top + wa.Height / 3);
            if (!SystemInformation.VirtualScreen.Contains(new Rectangle(p, Size))) p = new Point(wa.Right - s - Px(24), wa.Top + wa.Height / 3);
            Location = p;
        }

        public void SetActing(bool acting)
        {
            if (acting && !anim.Enabled) anim.Start();
            if (!acting && anim.Enabled) { anim.Stop(); phase = 0; }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Star.Dark);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            if (anim.Enabled)
            {
                float k = (float)(0.5 + 0.5 * Math.Sin(phase));
                Color ring = Color.FromArgb((int)(140 + 115 * k), Star.Orange);
                Star.DrawBadge(g, r, ring, Px(4) + Px(2) * k);
            }
            else Star.DrawBadge(g, r, Color.FromArgb(160, Star.Yellow), Px(2));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            down = true; dragged = false; stoppedByHold = false;
            downScreen = Cursor.Position; downLoc = Location; downAt = DateTime.Now;
            hold.Start();
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!down) return;
            var p = Cursor.Position;
            int dx = p.X - downScreen.X, dy = p.Y - downScreen.Y;
            if (!dragged && Math.Abs(dx) + Math.Abs(dy) > Px(5)) dragged = true;
            if (dragged) Location = new Point(downLoc.X + dx, downLoc.Y + dy);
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
                var c = Config.Current;
                c.BubbleX = Location.X; c.BubbleY = Location.Y; c.Save();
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
