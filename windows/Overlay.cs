using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Threading;
using System.Windows.Forms;
using static KiwiRemote.Native;

namespace KiwiRemote
{
    /// <summary>
    /// O "mouse" de quem controla (seta na cor dele, com o nome) e o aviso no topo
    /// "Fulano está controlando seu dispositivo". Os dois deixam os cliques passarem e somem
    /// alguns segundos depois do último comando.
    /// </summary>
    internal static class Overlay
    {
        static Control ui;
        static CursorWindow cursor;
        static BannerWindow banner;
        static Controller who = Controller.Default;
        static int busy;
        static System.Windows.Forms.Timer hideTimer;

        public static Controller Who => who;

        /// <summary>Chame uma vez na thread da interface.</summary>
        public static void Init(Control owner)
        {
            ui = owner;
            hideTimer = new System.Windows.Forms.Timer { Interval = 6000 };
            hideTimer.Tick += (s, e) => { hideTimer.Stop(); if (busy == 0) HideNow(); };
        }

        static void OnUi(Action a)
        {
            var c = ui;
            if (c == null || c.IsDisposed || !c.IsHandleCreated) return;
            if (c.InvokeRequired) { try { c.BeginInvoke(a); } catch { } }
            else a();
        }

        /// <summary>Começo de um comando.</summary>
        public static void Begin(Controller c)
        {
            Interlocked.Increment(ref busy);
            OnUi(() =>
            {
                hideTimer.Stop();
                who = c;
                if (banner == null || banner.IsDisposed) banner = new BannerWindow();
                banner.Render(c);
                if (cursor != null && !cursor.IsDisposed && cursor.Visible) cursor.SetController(c);
            });
        }

        /// <summary>Fim de um comando: tudo some 6 s depois do último.</summary>
        public static void End()
        {
            if (Interlocked.Decrement(ref busy) < 0) Interlocked.Exchange(ref busy, 0);
            OnUi(() => { if (busy == 0) { hideTimer.Stop(); hideTimer.Start(); } });
        }

        /// <summary>Põe a ponta da seta no ponto (coordenadas reais da tela).</summary>
        public static void PointAt(Point p)
        {
            OnUi(() =>
            {
                if (cursor == null || cursor.IsDisposed) cursor = new CursorWindow();
                cursor.SetController(who);
                cursor.MoveTip(p);
            });
        }

        /// <summary>Círculo que se expande onde clicou.</summary>
        public static void Click(Point p)
        {
            OnUi(() =>
            {
                if (cursor == null || cursor.IsDisposed) cursor = new CursorWindow();
                cursor.SetController(who);
                cursor.MoveTip(p);
                cursor.Ripple();
            });
        }

        public static void HideNow()
        {
            OnUi(() =>
            {
                hideTimer?.Stop();
                if (cursor != null && !cursor.IsDisposed) cursor.Hide();
                if (banner != null && !banner.IsDisposed) banner.Hide();
            });
        }

        /// <summary>PARAR TUDO: some na hora.</summary>
        public static void StopAll() { Interlocked.Exchange(ref busy, 0); HideNow(); }
    }

    /// <summary>A seta colorida com a etiqueta do nome.</summary>
    internal sealed class CursorWindow : LayeredWindow
    {
        Controller who = Controller.Default;
        Point tip;
        float ripple = -1;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 16 };
        DateTime rippleStart;

        public CursorWindow() : base(true)
        {
            anim.Tick += (s, e) =>
            {
                ripple = (float)((DateTime.Now - rippleStart).TotalMilliseconds / 450.0);
                if (ripple >= 1) { ripple = -1; anim.Stop(); }
                Draw();
            };
        }

        int Ox => Px(44);   // onde fica a ponta dentro da janela
        int Oy => Px(44);

        public void SetController(Controller c)
        {
            if (c.Equals(who) && Visible) return;
            who = c;
            Draw();
        }

        public void MoveTip(Point p)
        {
            tip = p;
            if (!Visible) { Draw(); return; }
            SetWindowPos(Handle, HWND_TOPMOST, p.X - Ox, p.Y - Oy, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }

        public void Ripple() { rippleStart = DateTime.Now; ripple = 0; anim.Start(); Draw(); }

        void Draw()
        {
            using (var f = new Font("Segoe UI Semibold", 9f, FontStyle.Bold))
            {
                var tag = who.Tag;
                Size ts;
                using (var tmp = NewCanvas(1, 1)) using (var tg = Graphics.FromImage(tmp)) ts = Size.Ceiling(tg.MeasureString(tag, f));
                int w = Ox + Px(24) + ts.Width + Px(20), h = Oy + Px(48);
                using (var bmp = NewCanvas(w, h))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    var col = who.Color;
                    if (ripple >= 0)
                    {
                        float r = Px(8) + Px(28) * ripple;
                        int a = (int)(220 * (1 - ripple));
                        using (var b = new SolidBrush(Color.FromArgb(a / 3, col))) g.FillEllipse(b, Ox - r, Oy - r, 2 * r, 2 * r);
                        using (var p = new Pen(Color.FromArgb(a, col), Px(3))) g.DrawEllipse(p, Ox - r, Oy - r, 2 * r, 2 * r);
                    }
                    // seta clássica com a ponta em (Ox,Oy)
                    float k = 1.35f * DeviceDpi / 96f;
                    var pts = new[] { new PointF(0, 0), new PointF(0, 19), new PointF(4.6f, 14.8f), new PointF(7.8f, 22), new PointF(11, 20.6f), new PointF(7.9f, 13.6f), new PointF(14, 13.6f) };
                    using (var path = new GraphicsPath())
                    {
                        path.AddPolygon(Array.ConvertAll(pts, q => new PointF(Ox + q.X * k, Oy + q.Y * k)));
                        using (var sh = (GraphicsPath)path.Clone())
                        {
                            using (var m = new Matrix()) { m.Translate(1.2f * k, 1.6f * k); sh.Transform(m); }
                            using (var b = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillPath(b, sh);
                        }
                        using (var b = new SolidBrush(col)) g.FillPath(b, path);
                        using (var p = new Pen(Color.White, 1.5f * k / 1.35f) { LineJoin = LineJoin.Round }) g.DrawPath(p, path);
                    }
                    // etiqueta com o nome
                    var rr = new RectangleF(Ox + Px(20), Oy + Px(26), ts.Width + Px(12), ts.Height + Px(4));
                    using (var path = Star.RoundRect(rr, rr.Height / 2))
                    using (var b = new SolidBrush(col)) g.FillPath(b, path);
                    using (var tb = new SolidBrush(Star.OnColor(col))) g.DrawString(tag, f, tb, rr.X + Px(6), rr.Y + Px(2));
                    Present(bmp, new Point(tip.X - Ox, tip.Y - Oy));
                }
            }
        }

        protected override void Dispose(bool disposing) { if (disposing) anim.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>A faixa no topo da tela principal.</summary>
    internal sealed class BannerWindow : LayeredWindow
    {
        public BannerWindow() : base(true) { }

        public void Render(Controller c)
        {
            using (var f = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold))
            {
                var text = c.Banner;
                Size ts;
                using (var tmp = NewCanvas(1, 1)) using (var tg = Graphics.FromImage(tmp)) ts = Size.Ceiling(tg.MeasureString(text, f));
                int h = Math.Max(Px(36), ts.Height + Px(14)), w = ts.Width + Px(52);
                int pad = Px(10);
                using (var bmp = NewCanvas(w + pad * 2, h + pad * 2))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    var r = new RectangleF(pad, pad, w, h);
                    // sombra suave
                    for (int i = 4; i >= 1; i--)
                        using (var sp = Star.RoundRect(new RectangleF(r.X - i, r.Y - i + 2, r.Width + 2 * i, r.Height + 2 * i), h / 2f + i))
                        using (var sb = new SolidBrush(Color.FromArgb(14, 0, 0, 0))) g.FillPath(sb, sp);
                    using (var path = Star.RoundRect(r, h / 2f))
                    {
                        using (var b = new SolidBrush(Color.FromArgb(236, 22, 22, 30))) g.FillPath(b, path);
                        using (var p = new Pen(c.Color, Px(2))) g.DrawPath(p, path);
                    }
                    float cx = r.X + Px(20), cy = r.Y + h / 2f;
                    using (var b = new SolidBrush(Color.FromArgb(70, c.Color))) g.FillEllipse(b, cx - Px(9), cy - Px(9), Px(18), Px(18));
                    using (var b = new SolidBrush(c.Color)) g.FillEllipse(b, cx - Px(5), cy - Px(5), Px(10), Px(10));
                    using (var tb = new SolidBrush(Color.White)) g.DrawString(text, f, tb, r.X + Px(36), cy - ts.Height / 2f);
                    var wa = Screen.PrimaryScreen.WorkingArea;
                    Present(bmp, new Point(wa.Left + (wa.Width - bmp.Width) / 2, wa.Top + Px(4)));
                }
            }
        }
    }
}
