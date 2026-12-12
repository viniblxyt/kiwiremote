using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using static KiwiRemote.Native;

namespace KiwiRemote
{
    /// <summary>Executa no PC os comandos que a IA manda: tela, mouse, teclado, janelas e programas.</summary>
    internal static class Device
    {
        // ---- tela e coordenadas (sempre no espaço da imagem do screenshot) ----
        static Rectangle ScreenRect => Screen.PrimaryScreen.Bounds;
        static double Scale
        {
            get { var r = ScreenRect; return Math.Min(1.0, 1280.0 / Math.Max(r.Width, r.Height)); }
        }
        public static Size ImageSize
        {
            get { var r = ScreenRect; var s = Scale; return new Size((int)Math.Round(r.Width * s), (int)Math.Round(r.Height * s)); }
        }
        static Point ToReal(double x, double y)
        {
            var r = ScreenRect; var s = Scale; var img = ImageSize;
            x = Math.Max(0, Math.Min(img.Width - 1, x));
            y = Math.Max(0, Math.Min(img.Height - 1, y));
            return new Point(r.Left + (int)Math.Round(x / s), r.Top + (int)Math.Round(y / s));
        }
        static Rectangle ToImg(Native.RECT w)
        {
            var r = ScreenRect; var s = Scale;
            int l = (int)Math.Round((w.Left - r.Left) * s), t = (int)Math.Round((w.Top - r.Top) * s);
            int rr = (int)Math.Round((w.Right - r.Left) * s), b = (int)Math.Round((w.Bottom - r.Top) * s);
            return Rectangle.FromLTRB(l, t, rr, b);
        }

        static Rectangle ScreenToImg(Rectangle w) => ToImg(new RECT { Left = w.Left, Top = w.Top, Right = w.Right, Bottom = w.Bottom });
        public static Point ScreenToImgPoint(Point p) { var r = ScreenToImg(new Rectangle(p, new Size(1, 1))); return r.Location; }

        static Dictionary<string, object> Ok(string text) => new Dictionary<string, object> { { "ok", true }, { "text", text } };
        static Dictionary<string, object> Fail(string text) => new Dictionary<string, object> { { "ok", false }, { "text", text } };

        static readonly HashSet<string> BatchTools = new HashSet<string>
            { "tap", "swipe", "scroll", "type_text", "press_key", "open_app", "open_url", "wait", "wait_for", "mouse_move", "clipboard_set" };

        /// <summary>Executa uma ferramenta. Cuida do "batch" e da opção screenshot: true.</summary>
        public static Dictionary<string, object> Run(string tool, Dictionary<string, object> a)
        {
            Dictionary<string, object> r;
            if (tool == "batch") r = Batch(a);
            else r = Step(tool, a);
            if (Json.Bool(a, "screenshot") && tool != "screenshot") r = WithShot(r, a);
            return r;
        }

        static Dictionary<string, object> WithShot(Dictionary<string, object> r, Dictionary<string, object> a)
        {
            try
            {
                Thread.Sleep(450);
                var shot = Screenshot(a);
                r["text"] = Json.Str(r, "text") + "\n" + Json.Str(shot, "text");
                r["image"] = shot["image"];
            }
            catch (Exception e) { r["text"] = Json.Str(r, "text") + "\n(Não consegui tirar o screenshot: " + e.Message + ")"; }
            return r;
        }

        static Dictionary<string, object> Batch(Dictionary<string, object> a)
        {
            var steps = Json.Arr(a.ContainsKey("actions") ? a["actions"] : null);
            if (steps.Length == 0) return Fail("Passe actions: uma lista de passos.");
            if (steps.Length > 20) return Fail("No máximo 20 passos por batch.");
            var sw = Stopwatch.StartNew();
            var log = new List<string>();
            for (int i = 0; i < steps.Length; i++)
            {
                var st = Json.Obj(steps[i]);
                var t = Json.Str(st, "tool");
                if (!BatchTools.Contains(t)) return Fail(string.Join("\n", log.Concat(new[] { $"Passo {i + 1}: \"{t}\" não pode ir num batch." })));
                if (sw.ElapsedMilliseconds > 44000) return Fail(string.Join("\n", log.Concat(new[] { $"Parei antes do passo {i + 1}: o batch passou de 44 s." })));
                var r = Step(t, st);
                bool ok = r.ContainsKey("ok") && r["ok"] is bool b && b;
                log.Add($"{i + 1}. {t}: {Json.Str(r, "text")}");
                if (!ok) { var f = Fail(string.Join("\n", log) + $"\nParei no passo {i + 1}."); return f; }
                if (i < steps.Length - 1) Thread.Sleep(120);
            }
            return Ok($"Fiz os {steps.Length} passos:\n" + string.Join("\n", log));
        }

        static Dictionary<string, object> Step(string tool, Dictionary<string, object> a)
        {
            try
            {
                switch (tool)
                {
                    case "screenshot": return Screenshot(a);
                    case "live_connect": return LiveHost.Connect(a, Remote.Who);
                    case "get_ui": return Windows();
                    case "device_info": return Info();
                    case "tap": return Tap(a);
                    case "swipe": return Swipe(a);
                    case "scroll": return Scroll(a);
                    case "type_text": return TypeText(a);
                    case "press_key": return PressKey(Json.Str(a, "key"));
                    case "open_app": return OpenApp(Json.Str(a, "name"));
                    case "open_url": return OpenUrl(Json.Str(a, "url"));
                    case "list_apps": return ListApps();
                    case "wait_for": return WaitFor(a);
                    case "clipboard_set": return ClipSet(Json.Str(a, "text"));
                    case "clipboard_get": return ClipGet();
                    case "wait":
                        {
                            double sec = Json.Num(a, "seconds", 1);
                            if (double.IsNaN(sec)) sec = 1;
                            sec = Math.Max(0.5, Math.Min(10, sec));
                            Thread.Sleep((int)(sec * 1000));
                            return Ok($"Esperei {sec:0.#} s.");
                        }
                    case "mouse_move":
                        {
                            var p = XY(a, "x", "y");
                            if (p == null) return Fail("Informe x e y.");
                            Glide(p.Value);
                            return Ok($"Mouse em {Json.Num(a, "x"):0},{Json.Num(a, "y"):0}.");
                        }
                    default: return Fail("Ferramenta desconhecida no Windows: " + tool);
                }
            }
            catch (Exception e)
            {
                return Fail("Erro no PC: " + e.Message);
            }
        }

        static Point? XY(Dictionary<string, object> a, string kx, string ky)
        {
            double x = Json.Num(a, kx), y = Json.Num(a, ky);
            if (double.IsNaN(x) || double.IsNaN(y)) return null;
            return ToReal(x, y);
        }

        // ---- screenshot ----
        public static Dictionary<string, object> Screenshot() => Screenshot(new Dictionary<string, object>());

        /// <summary>max_side (320-1280) e quality (20-90) deixam a imagem menor para a tela ao vivo pela nuvem.</summary>
        public static Dictionary<string, object> Screenshot(Dictionary<string, object> a)
        {
            var img = ImageSize;
            double ms = Json.Num(a, "max_side"), q = Json.Num(a, "quality");
            int side = double.IsNaN(ms) ? 0 : (int)Math.Max(320, Math.Min(1280, ms));
            int quality = double.IsNaN(q) ? 60 : (int)Math.Max(20, Math.Min(90, q));
            int ow, oh;
            var bytes = CaptureJpeg(side, quality, false, out ow, out oh);
            var d = ow != img.Width
                ? Ok($"Tela do PC reduzida ({ow}x{oh}); para tocar use a escala {img.Width}x{img.Height} (multiplique por {(double)img.Width / ow:0.###}).")
                : Ok($"Tela do PC ({img.Width}x{img.Height}). Use estas coordenadas.");
            d["image"] = "data:image/jpeg;base64," + Convert.ToBase64String(bytes);
            return d;
        }

        static readonly ImageCodecInfo JpegCodec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

        /// <summary>
        /// Captura a tela em JPEG. side = lado maior (0 = tamanho padrão de 1280). Devolve na saída o tamanho padrão
        /// das coordenadas (stdW/stdH) quando forStream; senão o tamanho da imagem gerada.
        /// </summary>
        public static byte[] CaptureJpeg(int side, int quality, bool forStream, out int outW, out int outH)
        {
            var r = ScreenRect; var img = ImageSize;
            int w = img.Width, h = img.Height;
            if (side > 0 && Math.Max(w, h) > side)
            {
                double k = (double)side / Math.Max(w, h);
                w = Math.Max(1, (int)Math.Round(w * k)); h = Math.Max(1, (int)Math.Round(h * k));
            }
            using (var full = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(full))
                {
                    g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size, CopyPixelOperation.SourceCopy | CopyPixelOperation.CaptureBlt);
                    DrawCursor(g, r);
                }
                using (var small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = forStream ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = forStream ? PixelOffsetMode.HighSpeed : PixelOffsetMode.HighQuality;
                        g.DrawImage(full, new Rectangle(0, 0, w, h));
                    }
                    var ps = new EncoderParameters(1);
                    ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                    using (var mem = new MemoryStream())
                    {
                        small.Save(mem, JpegCodec, ps);
                        if (forStream) { outW = img.Width; outH = img.Height; } else { outW = w; outH = h; }
                        return mem.ToArray();
                    }
                }
            }
        }

        static void DrawCursor(Graphics g, Rectangle r)
        {
            try
            {
                var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
                if (!GetCursorInfo(ref ci) || ci.flags != 1 || ci.hCursor == IntPtr.Zero) return;
                var hdc = g.GetHdc();
                try { DrawIconEx(hdc, ci.ptScreenPos.X - r.Left, ci.ptScreenPos.Y - r.Top, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3); }
                finally { g.ReleaseHdc(hdc); }
            }
            catch { }
        }

        // ---- janelas abertas (get_ui no Windows) ----
        static Dictionary<string, object> Windows()
        {
            var fg = GetForegroundWindow();
            var lines = new List<string>();
            var myPid = (uint)Process.GetCurrentProcess().Id;
            EnumWindows((h, l) =>
            {
                if (lines.Count >= 60 || !IsWindowVisible(h)) return true;
                if (GetWindow(h, 4) != IntPtr.Zero) return true; // GW_OWNER: janelas secundárias
                int ex = GetWindowLong(h, -20);
                if ((ex & 0x80) != 0) return true; // WS_EX_TOOLWINDOW
                int cloaked;
                if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                int len = GetWindowTextLength(h);
                if (len <= 0) return true;
                uint pid; GetWindowThreadProcessId(h, out pid);
                if (pid == myPid) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(h, sb, sb.Capacity);
                RECT wr; GetWindowRect(h, out wr);
                string proc = "";
                try { proc = Process.GetProcessById((int)pid).ProcessName; } catch { }
                string state = IsIconic(h) ? "minimizada" : $"bounds {Fmt(ToImg(wr))}";
                lines.Add($"{(h == fg ? "* [em foco] " : "- ")}\"{sb}\" ({proc}) {state}");
                return true;
            }, IntPtr.Zero);
            var img = ImageSize;
            return Ok($"Janelas abertas no PC (tela {img.Width}x{img.Height}, coordenadas do screenshot; só o monitor principal é visto):\n" +
                      (lines.Count == 0 ? "(nenhuma)" : string.Join("\n", lines)) +
                      "\nPara trazer uma janela para frente, clique nela na barra de tarefas ou use alt+tab." +
                      Uia.Describe(ScreenToImg));
        }
        static string Fmt(Rectangle b) => $"[{b.Left},{b.Top},{b.Right},{b.Bottom}]";

        // ---- mouse ----
        static void Send(params INPUT[] inputs)
        {
            if (inputs.Length == 0) return;
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
        }
        static INPUT Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) =>
            new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = unchecked((uint)data), dwFlags = flags } } };

        static void MoveTo(Point p)
        {
            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN), vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = Math.Max(2, GetSystemMetrics(SM_CXVIRTUALSCREEN)), vh = Math.Max(2, GetSystemMetrics(SM_CYVIRTUALSCREEN));
            int ax = (int)Math.Round((p.X - vx) * 65535.0 / (vw - 1));
            int ay = (int)Math.Round((p.Y - vy) * 65535.0 / (vh - 1));
            Send(Mouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, ax, ay));
        }

        /// <summary>Leva o mouse até o ponto num movimento suave e mostra o cursor colorido de quem controla.</summary>
        static void Glide(Point p)
        {
            var from = Cursor.Position;
            double dist = Math.Sqrt(Math.Pow(p.X - from.X, 2) + Math.Pow(p.Y - from.Y, 2));
            int steps = dist < 6 ? 1 : 14;
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                t = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
                var q = new Point((int)Math.Round(from.X + (p.X - from.X) * t), (int)Math.Round(from.Y + (p.Y - from.Y) * t));
                MoveTo(q);
                Overlay.PointAt(q);
                if (steps > 1) Thread.Sleep(14);
            }
            Thread.Sleep(30);
        }

        static void Button(string b, bool down)
        {
            uint f;
            switch (b)
            {
                case "right": f = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP; break;
                case "middle": f = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP; break;
                default: f = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP; break;
            }
            Send(Mouse(f));
        }

        static Dictionary<string, object> Tap(Dictionary<string, object> a)
        {
            Point? p;
            string spot;
            if (Json.Has(a, "text") && !Json.Has(a, "x"))
            {
                var hit = Uia.Find(Json.Str(a, "text"));
                if (hit == null) return Fail($"Não achei \"{Json.Str(a, "text")}\" na janela em foco. Tire um screenshot e clique por x,y.");
                p = hit.Value.Center; spot = $"\"{hit.Value.Name}\"";
            }
            else
            {
                p = XY(a, "x", "y");
                if (p == null) return Fail("Informe x e y (coordenadas do screenshot).");
                spot = $"{Json.Num(a, "x"):0},{Json.Num(a, "y"):0}";
            }
            var btn = Json.Str(a, "button", "left").ToLowerInvariant();
            Glide(p.Value);
            Overlay.Click(p.Value);
            if (Json.Bool(a, "long_press"))
            {
                Button(btn, true); Thread.Sleep(800); Button(btn, false);
            }
            else
            {
                int times = Json.Bool(a, "double") ? 2 : 1;
                for (int i = 0; i < times; i++) { Button(btn, true); Thread.Sleep(30); Button(btn, false); Thread.Sleep(60); }
            }
            return Ok($"Clique ({btn}{(Json.Bool(a, "double") ? ", duplo" : "")}) em {spot}.");
        }

        static Dictionary<string, object> Swipe(Dictionary<string, object> a)
        {
            var p1 = XY(a, "x1", "y1"); var p2 = XY(a, "x2", "y2");
            if (p1 == null || p2 == null) return Fail("Informe x1, y1, x2 e y2.");
            double dur = Json.Num(a, "duration_ms", 350);
            if (double.IsNaN(dur)) dur = 350;
            dur = Math.Max(50, Math.Min(5000, dur));
            int steps = Math.Max(5, (int)(dur / 15));
            Glide(p1.Value);
            Button("left", true);
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                var q = new Point((int)(p1.Value.X + (p2.Value.X - p1.Value.X) * t), (int)(p1.Value.Y + (p2.Value.Y - p1.Value.Y) * t));
                MoveTo(q);
                Overlay.PointAt(q);
                Thread.Sleep((int)(dur / steps));
            }
            Button("left", false);
            return Ok("Arrastei de " + $"{Json.Num(a, "x1"):0},{Json.Num(a, "y1"):0} até {Json.Num(a, "x2"):0},{Json.Num(a, "y2"):0}.");
        }

        static Dictionary<string, object> Scroll(Dictionary<string, object> a)
        {
            var dir = Json.Str(a, "direction", "down").ToLowerInvariant();
            double amt = Json.Num(a, "amount", 3);
            if (double.IsNaN(amt)) amt = 3;
            int n = Math.Max(1, Math.Min(10, (int)amt));
            var img = ImageSize;
            var p = XY(a, "x", "y") ?? ToReal(img.Width / 2.0, img.Height / 2.0);
            Glide(p);
            for (int i = 0; i < n; i++)
            {
                switch (dir)
                {
                    case "up": Send(Mouse(MOUSEEVENTF_WHEEL, data: 120)); break;
                    case "left": Send(Mouse(MOUSEEVENTF_HWHEEL, data: -120)); break;
                    case "right": Send(Mouse(MOUSEEVENTF_HWHEEL, data: 120)); break;
                    default: Send(Mouse(MOUSEEVENTF_WHEEL, data: -120)); break;
                }
                Thread.Sleep(40);
            }
            return Ok($"Rolei para {dir} ({n}x).");
        }

        // ---- teclado ----
        static readonly HashSet<ushort> Extended = new HashSet<ushort> { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0x2C, 0xA3, 0xA5 };
        static INPUT Key(ushort vk, bool up)
        {
            uint f = up ? KEYEVENTF_KEYUP : 0;
            if (Extended.Contains(vk)) f |= KEYEVENTF_EXTENDEDKEY;
            return new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = f } } };
        }
        static INPUT Uni(char c, bool up) =>
            new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = c, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0) } } };

        static readonly Dictionary<string, ushort> Names = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            {"enter",0x0D},{"return",0x0D},{"esc",0x1B},{"escape",0x1B},{"tab",0x09},{"backspace",0x08},{"delete",0x2E},{"del",0x2E},
            {"insert",0x2D},{"space",0x20},{"spacebar",0x20},{"up",0x26},{"down",0x28},{"left",0x25},{"right",0x27},{"home",0x24},{"end",0x23},
            {"pageup",0x21},{"pgup",0x21},{"pagedown",0x22},{"pgdn",0x22},{"win",0x5B},{"windows",0x5B},{"super",0x5B},{"meta",0x5B},{"cmd",0x5B},
            {"ctrl",0x11},{"control",0x11},{"alt",0x12},{"shift",0x10},{"capslock",0x14},{"printscreen",0x2C},{"prtsc",0x2C},{"menu",0x5D},{"apps",0x5D},
            {"volumeup",0xAF},{"volumedown",0xAE},{"mute",0xAD},{"volumemute",0xAD},{"playpause",0xB3},{"nexttrack",0xB0},{"prevtrack",0xB1},
            {"plus",0xBB},{"minus",0xBD},{"comma",0xBC},{"period",0xBE},
        };

        static ushort? Vk(string name)
        {
            ushort v;
            if (Names.TryGetValue(name, out v)) return v;
            if (name.Length >= 2 && (name[0] == 'f' || name[0] == 'F'))
            {
                int n;
                if (int.TryParse(name.Substring(1), out n) && n >= 1 && n <= 24) return (ushort)(0x70 + n - 1);
            }
            if (name.Length == 1)
            {
                char c = char.ToUpperInvariant(name[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return c;
                short s = VkKeyScan(name[0]);
                if (s != -1) return (ushort)(s & 0xFF);
            }
            return null;
        }

        static readonly HashSet<ushort> Modifiers = new HashSet<ushort> { 0x11, 0x12, 0x10, 0x5B };

        public static Dictionary<string, object> PressKey(string key)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0) return Fail("Informe a tecla, por exemplo enter ou ctrl+c.");
            var parts = key == "+" ? new[] { "plus" } : key.Split('+').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            var vks = new List<ushort>();
            foreach (var p in parts)
            {
                var v = Vk(p);
                if (v == null)
                {
                    if (p.Equals("back", StringComparison.OrdinalIgnoreCase)) v = 0x08;
                    else return Fail($"Tecla desconhecida no Windows: \"{p}\". Exemplos: enter, esc, tab, win, ctrl+c, alt+tab, f5, up.");
                }
                vks.Add(v.Value);
            }
            var mods = vks.Where(v => Modifiers.Contains(v)).ToList();
            var keys = vks.Where(v => !Modifiers.Contains(v)).ToList();
            if (keys.Count == 0) { keys = mods.Skip(mods.Count - 1).ToList(); mods = mods.Take(mods.Count - 1).ToList(); }
            var seq = new List<INPUT>();
            foreach (var m in mods) seq.Add(Key(m, false));
            foreach (var k in keys) { seq.Add(Key(k, false)); seq.Add(Key(k, true)); }
            for (int i = mods.Count - 1; i >= 0; i--) seq.Add(Key(mods[i], true));
            if (mods.Count > 0)
            {
                // modificadores precisam de um respiro para alguns apps perceberem a combinação
                Send(mods.Select(m => Key(m, false)).ToArray());
                Thread.Sleep(30);
                foreach (var k in keys) { Send(Key(k, false)); Thread.Sleep(20); Send(Key(k, true)); }
                Thread.Sleep(30);
                Send(Enumerable.Range(0, mods.Count).Select(i => Key(mods[mods.Count - 1 - i], true)).ToArray());
            }
            else Send(seq.ToArray());
            return Ok($"Apertei {key}.");
        }

        static Dictionary<string, object> TypeText(Dictionary<string, object> a)
        {
            var text = Json.Str(a, "text");
            Overlay.PointAt(Cursor.Position);
            if (Json.Bool(a, "replace")) { PressKey("ctrl+a"); Thread.Sleep(50); }
            var batch = new List<INPUT>();
            Action flush = () => { if (batch.Count > 0) { Send(batch.ToArray()); batch.Clear(); Thread.Sleep(5); } };
            foreach (var ch in text.Replace("\r\n", "\n"))
            {
                if (ch == '\n') { flush(); Send(Key(0x0D, false), Key(0x0D, true)); continue; }
                if (ch == '\t') { flush(); Send(Key(0x09, false), Key(0x09, true)); continue; }
                batch.Add(Uni(ch, false)); batch.Add(Uni(ch, true));
                if (batch.Count >= 40) flush();
            }
            flush();
            if (Json.Bool(a, "enter")) { Thread.Sleep(40); Send(Key(0x0D, false), Key(0x0D, true)); }
            return Ok($"Digitei {text.Length} caractere(s){(Json.Bool(a, "enter") ? " e apertei Enter" : "")}.");
        }

        // ---- programas ----
        static List<string> Shortcuts()
        {
            var dirs = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            };
            var list = new List<string>();
            foreach (var d in dirs)
            {
                try
                {
                    if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) continue;
                    foreach (var f in Directory.EnumerateFiles(d, "*.*", SearchOption.AllDirectories))
                    {
                        var ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".lnk" || ext == ".url" || ext == ".appref-ms") list.Add(f);
                    }
                }
                catch { }
            }
            return list.Where(f => !Path.GetFileNameWithoutExtension(f).ToLowerInvariant().Contains("uninstall") &&
                                   !Path.GetFileNameWithoutExtension(f).ToLowerInvariant().Contains("desinstalar")).ToList();
        }

        static bool Launch(string what)
        {
            try
            {
                Process.Start(new ProcessStartInfo(what) { UseShellExecute = true, ErrorDialog = false });
                return true;
            }
            catch { return false; }
        }

        static Dictionary<string, object> OpenApp(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return Fail("Informe o programa, arquivo ou endereço.");
            var lower = name.ToLowerInvariant();
            var sc = Shortcuts();
            Func<string, string> nm = f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
            var exact = sc.FirstOrDefault(f => nm(f) == lower);
            if (exact != null && Launch(exact)) return Ok($"Abri {Path.GetFileNameWithoutExtension(exact)}.");
            if (Launch(name)) return Ok($"Abri {name}.");
            var near = sc.FirstOrDefault(f => nm(f).StartsWith(lower)) ?? sc.FirstOrDefault(f => nm(f).Contains(lower));
            if (near != null && Launch(near)) return Ok($"Abri {Path.GetFileNameWithoutExtension(near)}.");
            return Fail($"Não achei \"{name}\". Use list_apps para ver os atalhos do menu Iniciar, ou passe o caminho do programa.");
        }

        static Dictionary<string, object> ListApps()
        {
            var names = Shortcuts().Select(f => Path.GetFileNameWithoutExtension(f)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Take(400).ToList();
            return Ok($"Atalhos do menu Iniciar ({names.Count}), use o nome em open_app:\n" + string.Join("\n", names));
        }

        // ---- informações, endereços, área de transferência, esperar ----
        static string ForegroundTitle()
        {
            var h = GetForegroundWindow();
            int len = GetWindowTextLength(h);
            if (len <= 0) return "";
            var sb = new StringBuilder(len + 1);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        static Dictionary<string, object> Info()
        {
            var r = ScreenRect; var img = ImageSize;
            string os = Environment.OSVersion.VersionString;
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    var name = k?.GetValue("ProductName") as string;
                    var build = k?.GetValue("CurrentBuild") as string;
                    if (!string.IsNullOrEmpty(name))
                    {
                        int b; if (int.TryParse(build, out b) && b >= 22000) name = name.Replace("Windows 10", "Windows 11");
                        os = name + (string.IsNullOrEmpty(build) ? "" : $" (build {build})");
                    }
                }
            }
            catch { }
            var ps = SystemInformation.PowerStatus;
            string battery = (ps.BatteryChargeStatus & BatteryChargeStatus.NoSystemBattery) != 0 || ps.BatteryLifePercent > 1.0f
                ? "sem bateria (na tomada)"
                : $"{Math.Round(ps.BatteryLifePercent * 100)}%{(ps.PowerLineStatus == PowerLineStatus.Online ? ", carregando" : "")}";
            var fg = ForegroundTitle();
            var text = string.Join("\n", new[]
            {
                $"Nome: {Config.Current.Name}",
                "Plataforma: windows",
                $"Sistema: {os}",
                $"Tela: {r.Width}x{r.Height} (monitores: {Screen.AllScreens.Length}, só o principal é visto)",
                $"Screenshot: {img.Width}x{img.Height} (use estas coordenadas)",
                $"Janela em foco: {(fg.Length > 0 ? fg : "(nenhuma)")}",
                $"Bateria: {battery}",
                $"KiwiRemote: {Application.ProductVersion}",
            });
            return Ok(text);
        }

        static Dictionary<string, object> OpenUrl(string url)
        {
            url = (url ?? "").Trim();
            if (url.Length == 0) return Fail("Informe o endereço (https://...).");
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return Fail("Endereço inválido: use https://...");
            var scheme = u.Scheme.ToLowerInvariant();
            if (scheme != "http" && scheme != "https" && scheme != "mailto")
                return Fail($"No PC só abro endereços http, https ou mailto (recebi \"{scheme}:\").");
            return Launch(u.AbsoluteUri) ? Ok($"Abri {u.AbsoluteUri} no navegador.") : Fail("Não consegui abrir o endereço.");
        }

        static T OnSta<T>(Func<T> f)
        {
            T result = default(T); Exception err = null;
            var t = new Thread(() => { try { result = f(); } catch (Exception e) { err = e; } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            if (!t.Join(5000)) throw new Exception("a área de transferência não respondeu");
            if (err != null) throw err;
            return result;
        }

        static Dictionary<string, object> ClipSet(string text)
        {
            if (string.IsNullOrEmpty(text)) return Fail("Informe o texto.");
            OnSta(() =>
            {
                for (int i = 0; i < 5; i++)
                {
                    try { Clipboard.SetText(text); return true; }
                    catch (ExternalException) { Thread.Sleep(80); }
                }
                Clipboard.SetText(text);
                return true;
            });
            return Ok($"Copiei {text.Length} caractere(s). Cole com ctrl+v.");
        }

        static Dictionary<string, object> ClipGet()
        {
            var t = OnSta(() => Clipboard.ContainsText() ? Clipboard.GetText() : "");
            if (t.Length == 0) return Ok("A área de transferência está vazia (ou não tem texto).");
            if (t.Length > 20000) t = t.Substring(0, 20000) + "\n(cortei: tinha mais)";
            return Ok("Na área de transferência:\n" + t);
        }

        static List<string> WindowTitles()
        {
            var list = new List<string>();
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h)) return true;
                int len = GetWindowTextLength(h);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(h, sb, sb.Capacity);
                list.Add(sb.ToString());
                return list.Count < 200;
            }, IntPtr.Zero);
            return list;
        }

        static Dictionary<string, object> WaitFor(Dictionary<string, object> a)
        {
            var text = Json.Str(a, "text").Trim();
            if (text.Length == 0) return Fail("Informe o texto a esperar.");
            bool gone = Json.Bool(a, "gone");
            double to = Json.Num(a, "timeout", 10);
            if (double.IsNaN(to)) to = 10;
            to = Math.Max(1, Math.Min(25, to));
            var sw = Stopwatch.StartNew();
            while (true)
            {
                bool seen = WindowTitles().Any(t => t.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) || Uia.Find(text, 900) != null;
                if (seen != gone)
                    return Ok(gone ? $"\"{text}\" sumiu da tela ({sw.Elapsed.TotalSeconds:0.0} s)." : $"\"{text}\" apareceu ({sw.Elapsed.TotalSeconds:0.0} s).");
                if (sw.Elapsed.TotalSeconds >= to)
                    return Fail(gone ? $"\"{text}\" continua na tela depois de {to:0} s." : $"\"{text}\" não apareceu em {to:0} s (procurei nos títulos das janelas e na janela em foco).");
                Thread.Sleep(400);
            }
        }
    }
}
