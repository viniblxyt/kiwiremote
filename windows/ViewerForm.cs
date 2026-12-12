using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace KiwiRemote
{
    /// <summary>Mostra a tela de um aparelho vinculado e deixa controlar com o mouse e o teclado deste PC.</summary>
    internal class ViewerForm : Form
    {
        readonly Link target;
        readonly PictureBox screen = new PictureBox();
        readonly Label info = new Label();
        readonly TextBox input = new TextBox();
        readonly BlockingCollection<Tuple<string, Dictionary<string, object>>> queue = new BlockingCollection<Tuple<string, Dictionary<string, object>>>();
        volatile bool closed;
        Size imgSize;          // tamanho do bitmap mostrado
        Size stdSize;          // tamanho das coordenadas que o outro aparelho entende
        readonly Label modeLbl = new Label();
        volatile LiveClient client;
        long nextDirectTry;
        volatile string mode = "";
        int frames, fps;
        readonly System.Windows.Forms.Timer fpsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        Point downAt; DateTime downTime; MouseButtons downButton;
        bool rightMode;

        static Button Chip(string t)
        {
            var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Star.Card2, ForeColor = Star.Text, Cursor = Cursors.Hand, Margin = new Padding(3) };
            b.FlatAppearance.BorderColor = Star.Line;
            b.FlatAppearance.MouseOverBackColor = Star.Line;
            return b;
        }

        public ViewerForm(Link l)
        {
            target = l;
            Text = "Controlando " + l.Name + " · KiwiRemote";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Star.Bg;
            ForeColor = Star.Text;
            Native.UseDarkTitleBar(this);
            ClientSize = l.Platform == "android" ? new Size(420, 860) : new Size(1100, 720);
            StartPosition = FormStartPosition.CenterScreen;

            screen.Dock = DockStyle.Fill;
            screen.SizeMode = PictureBoxSizeMode.Zoom;
            screen.BackColor = Star.Ink;
            screen.Cursor = Cursors.Hand;
            screen.MouseDown += (s, e) => { downAt = e.Location; downTime = DateTime.Now; downButton = e.Button; };
            screen.MouseUp += OnUp;
            screen.MouseWheel += (s, e) =>
            {
                var p = ToImg(e.Location); if (p == null) return;
                Send("scroll", new Dictionary<string, object> { { "direction", e.Delta > 0 ? "up" : "down" }, { "amount", 2 }, { "x", p.Value.X }, { "y", p.Value.Y } });
            };
            screen.MouseEnter += (s, e) => screen.Focus();

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, BackColor = Star.Bg, Padding = new Padding(6), WrapContents = true };
            var keys = l.Platform == "android"
                ? new[] { "Voltar:back", "Início:home", "Apps abertos:recents", "Notificações:notifications" }
                : new[] { "Enter:enter", "Esc:esc", "Win:win", "Alt+Tab:alt+tab", "Copiar:ctrl+c", "Colar:ctrl+v" };
            foreach (var k in keys)
            {
                var parts = k.Split(':');
                var b = Chip(parts[0]);
                var key = parts[1];
                b.Click += (s, e) => Send("press_key", new Dictionary<string, object> { { "key", key } });
                bar.Controls.Add(b);
            }
            if (l.Platform != "android")
            {
                var rightBtn = Chip("Clique direito: não");
                rightBtn.Click += (s, e) => { rightMode = !rightMode; rightBtn.Text = rightMode ? "Clique direito: SIM" : "Clique direito: não"; rightBtn.BackColor = rightMode ? Star.Yellow : Star.Card2; rightBtn.ForeColor = rightMode ? Star.Ink : Star.Text; };
                bar.Controls.Add(rightBtn);
            }
            var gear = Chip("⚙ Tela ao vivo");
            gear.Click += (s, e) =>
            {
                using (var f = new LiveSettingsForm()) f.ShowDialog(this);
                nextDirectTry = 0; // tenta de novo com as configurações novas
                var cl = client; if (cl != null && !Config.Current.LiveWifi && !Config.Current.LiveInternet) cl.Close();
            };
            bar.Controls.Add(gear);
            input.Width = 220; input.BackColor = Star.Card2; input.ForeColor = Star.Text; input.BorderStyle = BorderStyle.FixedSingle; input.Margin = new Padding(3, 6, 3, 3);
            input.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SendText(true); }
            };
            var send = Chip("Digitar");
            send.Click += (s, e) => SendText(false);
            bar.Controls.Add(input); bar.Controls.Add(send);

            info.Dock = DockStyle.Top; info.Height = 30; info.ForeColor = Star.Text; info.BackColor = Star.Card;
            info.TextAlign = ContentAlignment.MiddleLeft; info.Padding = new Padding(8, 0, 0, 0);
            info.Text = "Conectando...";
            var who = new Label { Dock = DockStyle.Top, Height = 24, ForeColor = Star.Muted, BackColor = Star.Card, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0),
                Text = $"Lá aparece: \"{Config.Current.Name} está controlando seu dispositivo\"" };

            modeLbl.Dock = DockStyle.Top; modeLbl.Height = 22; modeLbl.ForeColor = Star.Muted; modeLbl.BackColor = Star.Card;
            modeLbl.TextAlign = ContentAlignment.MiddleLeft; modeLbl.Padding = new Padding(8, 0, 0, 0);

            Controls.Add(screen);
            Controls.Add(bar);
            Controls.Add(info);
            Controls.Add(modeLbl);
            Controls.Add(who);

            fpsTimer.Tick += (s, e) => { fps = frames; frames = 0; modeLbl.Text = mode + (mode.Length > 0 ? $" · {fps} quadros/s" : ""); };
            fpsTimer.Start();

            var worker = new Thread(Work) { IsBackground = true, Name = "KiwiRemote-viewer" };
            worker.Start();
        }

        void SendText(bool enter)
        {
            var t = input.Text;
            if (t.Length == 0 && !enter) return;
            input.Clear();
            if (t.Length == 0) { Send("press_key", new Dictionary<string, object> { { "key", "enter" } }); return; }
            Send("type_text", new Dictionary<string, object> { { "text", t }, { "enter", enter } });
        }

        void Send(string tool, Dictionary<string, object> args)
        {
            if (closed) return;
            try { queue.Add(Tuple.Create(tool, args)); } catch (InvalidOperationException) { }
        }

        Point? ToImg(Point p)
        {
            var img = imgSize; var std = stdSize;
            if (img.Width <= 0 || img.Height <= 0) return null;
            if (std.Width <= 0 || std.Height <= 0) std = img;
            double ratio = Math.Min((double)screen.ClientSize.Width / img.Width, (double)screen.ClientSize.Height / img.Height);
            double ox = (screen.ClientSize.Width - img.Width * ratio) / 2, oy = (screen.ClientSize.Height - img.Height * ratio) / 2;
            double x = (p.X - ox) / ratio, y = (p.Y - oy) / ratio;
            if (x < 0 || y < 0 || x >= img.Width || y >= img.Height) return null;
            // a imagem pode vir menor (tela ao vivo); os toques vão no tamanho padrão do outro aparelho
            return new Point((int)(x * std.Width / img.Width), (int)(y * std.Height / img.Height));
        }

        void OnUp(object sender, MouseEventArgs e)
        {
            var a = ToImg(downAt); var b = ToImg(e.Location);
            if (a == null || b == null) return;
            int dist = Math.Abs(a.Value.X - b.Value.X) + Math.Abs(a.Value.Y - b.Value.Y);
            double ms = (DateTime.Now - downTime).TotalMilliseconds;
            bool android = target.Platform == "android";
            if (dist < 8)
            {
                var args = new Dictionary<string, object> { { "x", a.Value.X }, { "y", a.Value.Y } };
                if (downButton == MouseButtons.Right || (rightMode && !android)) { if (android) args["long_press"] = true; else args["button"] = "right"; }
                else if (ms > 600 && android) args["long_press"] = true;
                Send("tap", args);
            }
            else
            {
                Send("swipe", new Dictionary<string, object>
                {
                    { "x1", a.Value.X }, { "y1", a.Value.Y }, { "x2", b.Value.X }, { "y2", b.Value.Y },
                    { "duration_ms", (int)Math.Max(120, Math.Min(2000, ms)) },
                });
            }
        }

        static readonly System.Text.RegularExpressions.Regex ScaleRx = new System.Text.RegularExpressions.Regex(@"escala (\d+)x(\d+)");

        void SetMode(string m) { mode = m; Ui(() => modeLbl.Text = m); }

        /// <summary>Pede a tela pela nuvem; com a opção 1 ligada, pede uma imagem menor.</summary>
        void CloudArgs(Dictionary<string, object> a)
        {
            var c = Config.Current;
            if (!c.LiveCloudFast) return;
            a["max_side"] = c.LiveSide;
            a["quality"] = c.LiveJpeg;
        }

        void Work()
        {
            var server = Config.Current.ServerOf(target);
            while (!closed)
            {
                var c = Config.Current;
                // Ligação direta (opções 2 e 3): tenta ao abrir e de novo a cada 30 s se cair ou não fechar.
                var cl = client;
                if (cl != null && !cl.Direct)
                {
                    SetMode("Pela nuvem (" + cl.Why + ")");
                    cl.Close(); client = null; cl = null; nextDirectTry = LiveProto.Now + 30000;
                }
                if (cl == null && (c.LiveWifi || c.LiveInternet) && LiveProto.Now >= nextDirectTry)
                {
                    SetMode("Procurando ligação direta...");
                    var nc = new LiveClient(server, target.Token, c.Name, OnFrame);
                    bool ok = false;
                    try { ok = nc.Connect(); } catch (Exception e) { nc.Why = e.Message; }
                    if (closed) { nc.Close(); break; }
                    if (ok) { client = nc; SetMode(nc.Route == "wifi" ? "Direto pelo Wi-Fi" : "Direto pela internet"); continue; }
                    nc.Close();
                    nextDirectTry = LiveProto.Now + 30000;
                    SetMode((c.LiveCloudFast ? "Pela nuvem leve" : "Pela nuvem") + " (" + nc.Why + ")");
                }
                else if (cl == null && !c.LiveWifi && !c.LiveInternet && !mode.StartsWith("Pela nuvem"))
                    SetMode(c.LiveCloudFast ? "Pela nuvem leve" : "Pela nuvem");

                Tuple<string, Dictionary<string, object>> job;
                if (cl != null)
                {
                    // a tela chega sozinha; aqui só vão os cliques e teclas
                    if (!queue.TryTake(out job, 200)) continue;
                    var r = cl.Command(job.Item1, job.Item2);
                    if (r != null) { var t = Json.Str(r, "text"); Ui(() => info.Text = Short(t)); continue; }
                    // não chegou pela ligação direta: manda pela nuvem
                    var rr = Call(server, job.Item1, job.Item2);
                    if (rr.Item1 != null) Ui(() => info.Text = Short(rr.Item1));
                    continue;
                }

                bool fast = c.LiveCloudFast;
                if (queue.TryTake(out job, fast ? 60 : 1200))
                {
                    job.Item2["screenshot"] = true; // a resposta já traz a tela nova
                    CloudArgs(job.Item2);
                    var r = Call(server, job.Item1, job.Item2);
                    if (r.Item1 != null) Ui(() => info.Text = Short(r.Item1));
                    if (r.Item2 != null && queue.Count == 0) { ShowImage(r.Item2, r.Item1); continue; }
                    Thread.Sleep(fast ? 60 : 250);
                }
                if (closed) break;
                if (queue.Count > 0) continue;
                var args = new Dictionary<string, object>();
                CloudArgs(args);
                var shot = Call(server, "screenshot", args);
                if (shot.Item2 != null) ShowImage(shot.Item2, shot.Item1);
                else if (shot.Item1 != null) { Ui(() => info.Text = Short(shot.Item1)); Thread.Sleep(3000); }
            }
        }

        void OnFrame(byte[] jpeg, int sw, int sh)
        {
            try
            {
                var bmp = new Bitmap(new MemoryStream(jpeg));
                ShowFrame(bmp, sw > 0 && sh > 0 ? new Size(sw, sh) : bmp.Size);
            }
            catch { }
        }

        void ShowImage(string b64, string text)
        {
            try
            {
                var bytes = Convert.FromBase64String(b64);
                var bmp = new Bitmap(new MemoryStream(bytes));
                var m = ScaleRx.Match(text ?? "");
                ShowFrame(bmp, m.Success ? new Size(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : bmp.Size);
            }
            catch { }
        }

        void ShowFrame(Bitmap bmp, Size std)
        {
            if (closed || IsDisposed) { bmp.Dispose(); return; }
            Ui(() =>
            {
                var old = screen.Image;
                imgSize = bmp.Size;
                stdSize = std;
                screen.Image = bmp;
                old?.Dispose();
                frames++;
                if (info.Text == "Conectando...")
                    info.Text = target.Platform == "android"
                        ? $"{target.Name}: clique para tocar, arraste para deslizar, botão direito para segurar."
                        : $"{target.Name}: clique, arraste, role a roda do mouse; botão direito faz clique direito.";
            });
        }

        static string Short(string s) { s = s.Replace("\n", " "); return s.Length > 160 ? s.Substring(0, 160) + "…" : s; }

        /// <summary>Chama a ferramenta no endereço do outro aparelho, dizendo quem está controlando. Devolve (texto, imagem base64).</summary>
        Tuple<string, string> Call(string server, string tool, Dictionary<string, object> args)
        {
            args["_by"] = new Dictionary<string, object> { { "name", Config.Current.Name } };
            var r = Mcp.Call(server, target.Token, tool, args);
            if (r.ContainsKey("error")) return Tuple.Create(Json.Str(r, "error"), (string)null);
            return Tuple.Create(Mcp.TextOf(r), Mcp.ImageOf(r));
        }

        void Ui(Action a)
        {
            if (closed || IsDisposed) return;
            try { BeginInvoke(a); } catch { }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closed = true;
            queue.CompleteAdding();
            fpsTimer.Stop();
            var cl = client; client = null;
            if (cl != null) ThreadPool.QueueUserWorkItem(_ => cl.Close());
            base.OnFormClosed(e);
        }
    }

    /// <summary>Chamadas MCP (JSON-RPC) para o endereço de outro aparelho.</summary>
    internal static class Mcp
    {
        /// <summary>Devolve o "result" da chamada, ou um objeto com "error".</summary>
        public static Dictionary<string, object> Call(string server, string token, string tool, Dictionary<string, object> args)
        {
            try
            {
                var req = new Dictionary<string, object>
                {
                    { "jsonrpc", "2.0" }, { "id", Environment.TickCount }, { "method", "tools/call" },
                    { "params", new Dictionary<string, object> { { "name", tool }, { "arguments", args } } },
                };
                var res = Http.Post(server + "/mcp/" + token, req, null, 60000);
                if (res.ContainsKey("error"))
                {
                    var err = res["error"] as Dictionary<string, object>;
                    return new Dictionary<string, object> { { "error", err != null ? Json.Str(err, "message") : Json.Str(res, "error") } };
                }
                var result = Json.Obj(res.ContainsKey("result") ? res["result"] : null);
                if (Json.Bool(result, "isError")) return new Dictionary<string, object> { { "error", TextOf(result) } };
                return result;
            }
            catch (Exception e)
            {
                return new Dictionary<string, object> { { "error", "sem conexão (" + e.Message + ")" } };
            }
        }

        public static string TextOf(Dictionary<string, object> result)
        {
            string text = null;
            foreach (var o in Json.Arr(result.ContainsKey("content") ? result["content"] : null))
            {
                var c = Json.Obj(o);
                if (Json.Str(c, "type") == "text") text = (text == null ? "" : text + " ") + Json.Str(c, "text");
            }
            return text;
        }

        public static string ImageOf(Dictionary<string, object> result)
        {
            foreach (var o in Json.Arr(result.ContainsKey("content") ? result["content"] : null))
            {
                var c = Json.Obj(o);
                if (Json.Str(c, "type") == "image") return Json.Str(c, "data");
            }
            return null;
        }
    }
}
