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
        Size imgSize;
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

            Controls.Add(screen);
            Controls.Add(bar);
            Controls.Add(info);
            Controls.Add(who);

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
            var img = imgSize;
            if (img.Width <= 0 || img.Height <= 0) return null;
            double ratio = Math.Min((double)screen.ClientSize.Width / img.Width, (double)screen.ClientSize.Height / img.Height);
            double ox = (screen.ClientSize.Width - img.Width * ratio) / 2, oy = (screen.ClientSize.Height - img.Height * ratio) / 2;
            double x = (p.X - ox) / ratio, y = (p.Y - oy) / ratio;
            if (x < 0 || y < 0 || x >= img.Width || y >= img.Height) return null;
            return new Point((int)x, (int)y);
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

        void Work()
        {
            var server = Config.Current.ServerOf(target);
            while (!closed)
            {
                Tuple<string, Dictionary<string, object>> job;
                if (queue.TryTake(out job, 1200))
                {
                    job.Item2["screenshot"] = true; // a resposta já traz a tela nova
                    var r = Call(server, job.Item1, job.Item2);
                    if (r.Item1 != null) Ui(() => info.Text = Short(r.Item1));
                    if (r.Item2 != null && queue.Count == 0) { ShowImage(r.Item2); continue; }
                    Thread.Sleep(250);
                }
                if (closed) break;
                if (queue.Count > 0) continue;
                var shot = Call(server, "screenshot", new Dictionary<string, object>());
                if (shot.Item2 != null) ShowImage(shot.Item2);
                else if (shot.Item1 != null) { Ui(() => info.Text = Short(shot.Item1)); Thread.Sleep(3000); }
            }
        }

        void ShowImage(string b64)
        {
            try
            {
                var bytes = Convert.FromBase64String(b64);
                var bmp = new Bitmap(new MemoryStream(bytes));
                Ui(() =>
                {
                    var old = screen.Image;
                    imgSize = bmp.Size;
                    screen.Image = bmp;
                    old?.Dispose();
                    if (info.Text == "Conectando...")
                        info.Text = target.Platform == "android"
                            ? $"{target.Name}: clique para tocar, arraste para deslizar, botão direito para segurar."
                            : $"{target.Name}: clique, arraste, role a roda do mouse; botão direito faz clique direito.";
                });
            }
            catch { }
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
