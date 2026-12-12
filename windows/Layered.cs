using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using static KiwiRemote.Native;

namespace KiwiRemote
{
    /// <summary>
    /// Janela sem borda, sempre por cima, com transparência por pixel (cantos e sombras suaves).
    /// Com clickThrough os cliques passam direto para o que está embaixo.
    /// </summary>
    internal class LayeredWindow : Form
    {
        readonly bool clickThrough;

        public LayeredWindow(bool clickThrough)
        {
            this.clickThrough = clickThrough;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Text = "KiwiRemote";
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x8; // LAYERED | TOOLWINDOW | NOACTIVATE | TOPMOST
                if (clickThrough) cp.ExStyle |= 0x20;              // TRANSPARENT
                return cp;
            }
        }

        protected int Px(double dp) => (int)Math.Round(dp * DeviceDpi / 96.0);

        /// <summary>Mostra o bitmap (32 bits com alfa) na posição dada da tela.</summary>
        public void Present(Bitmap bmp, Point at, byte opacity = 255)
        {
            if (IsDisposed) return;
            if (!IsHandleCreated) CreateHandle();
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hbmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hbmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = SelectObject(mem, hbmp);
                var size = new SIZE(bmp.Width, bmp.Height);
                var src = new POINT();
                var dst = new POINT { X = at.X, Y = at.Y };
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = opacity, AlphaFormat = 1 };
                UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
                if (!Visible) { Show(); SetWindowPos(Handle, HWND_TOPMOST, at.X, at.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW); }
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(mem, old);
                if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        protected static Bitmap NewCanvas(int w, int h) => new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb);
    }
}
