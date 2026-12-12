using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KiwiRemote
{
    internal class MainForm : Form
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Bubble bubble = new Bubble();
        readonly Label status = new Label();
        readonly Button bigButton = new Button();
        readonly TextBox address = new TextBox();
        readonly Button showBtn = new Button();
        readonly ListBox links = new ListBox();
        readonly TextBox nameBox = new TextBox();
        readonly TextBox serverBox = new TextBox();
        readonly CheckBox autostart = new CheckBox();
        readonly ToolStripMenuItem trayToggle = new ToolStripMenuItem();
        bool reveal, exiting;
        const int HotkeyId = 0x4B52;
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        readonly Label stateTitle = new Label();
        readonly Panel stateDot = new Panel();
        readonly Panel whoPill = new Panel();

        public MainForm()
        {
            Text = "KiwiRemote";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Star.Bg;
            ForeColor = Star.Text;
            Font = new Font("Segoe UI", 10f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 760);
            MinimumSize = new Size(480, 420);
            Overlay.Init(this);
            Native.UseDarkTitleBar(this);

            var col = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, Padding = new Padding(16), BackColor = Star.Bg,
            };
            Controls.Add(col);
            col.Resize += (s, e) => FitWidth(col);

            // cabeçalho
            var head = new Panel { Height = 68, Margin = new Padding(0, 0, 0, 10) };
            var logo = new Panel { Size = new Size(60, 60), Location = new Point(0, 4) };
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(logo, true);
            logo.Paint += (s, e) => { e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; Star.DrawIcon(e.Graphics, new RectangleF(0, 0, logo.Width - 1, logo.Height - 1)); };
            var title = new Label { Text = "KiwiRemote", Font = new Font("Segoe UI", 19f, FontStyle.Bold), AutoSize = true, Location = new Point(72, 2), ForeColor = Star.Text };
            var sub = new Label { Text = "Controle este PC por IA (MCP) ou por outro aparelho seu", ForeColor = Star.Muted, AutoSize = true, Location = new Point(74, 40) };
            head.Controls.AddRange(new Control[] { logo, title, sub });
            col.Controls.Add(head);

            // estado
            var stateCard = Card();
            var stateRow = new Panel { Height = 30, Margin = new Padding(0, 0, 0, 6) };
            stateDot.Size = new Size(14, 14); stateDot.Location = new Point(0, 8);
            stateDot.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.Clear(Star.Card);
                using (var b = new SolidBrush(stateDot.ForeColor)) e.Graphics.FillEllipse(b, 1, 1, stateDot.Width - 3, stateDot.Height - 3);
            };
            stateTitle.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold); stateTitle.AutoSize = true; stateTitle.Location = new Point(22, 2); stateTitle.ForeColor = Star.Text;
            stateRow.Controls.AddRange(new Control[] { stateDot, stateTitle });
            status.Margin = new Padding(0, 0, 0, 8); status.ForeColor = Star.Muted;
            whoPill.Height = 34; whoPill.Margin = new Padding(0, 0, 0, 10); whoPill.Visible = false;
            whoPill.Paint += (s, e) => PaintPill(e.Graphics, whoPill.ClientRectangle, Remote.Who);
            bigButton.Height = 54; bigButton.FlatStyle = FlatStyle.Flat; bigButton.FlatAppearance.BorderSize = 0;
            bigButton.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold); bigButton.ForeColor = Color.White; bigButton.Cursor = Cursors.Hand;
            bigButton.Click += (s, e) => { if (Remote.Running) Remote.StopAll(); else Remote.Start(); };
            var hint = Small("Enquanto estiver ligado, a bolinha da estrela fica na tela. Quando alguém controla, aparecem um cursor colorido com o nome e um aviso no topo. " +
                             "Para parar: segure a bolinha, use o botão acima, o ícone perto do relógio ou Ctrl+Alt+K.");
            Fill(stateCard, stateRow, status, whoPill, bigButton, hint);
            col.Controls.Add(stateCard);

            // endereço MCP
            var addrCard = Card();
            var addrTitle = Bold("Endereço MCP deste PC");
            address.ReadOnly = true; address.BackColor = Star.Card2; address.ForeColor = Star.Text; address.BorderStyle = BorderStyle.FixedSingle; address.Font = new Font("Consolas", 10f);
            var addrButtons = Row(
                Btn("Copiar", (s, e) => { Clipboard.SetText(Config.Current.McpUrl); Toast("Endereço copiado. Cole como conector MCP na sua IA."); }, true),
                showBtn,
                Btn("Gerar novo", (s, e) => Regenerate()));
            Style(showBtn, false); showBtn.Text = "Mostrar"; showBtn.Click += (s, e) => { reveal = !reveal; RefreshUi(); };
            var addrHint = Small("Na sua IA (Claude, ChatGPT e outras), adicione um conector MCP personalizado com este endereço. " +
                                 "Quem tiver o endereço controla este PC: não compartilhe. Se vazar, gere um novo.");
            Fill(addrCard, addrTitle, address, addrButtons, addrHint);
            col.Controls.Add(addrCard);

            // outros aparelhos
            var linkCard = Card();
            var linkTitle = Bold("Seus outros aparelhos");
            links.Height = 132; links.IntegralHeight = false; links.BorderStyle = BorderStyle.None;
            links.BackColor = Star.Card2; links.ForeColor = Star.Text;
            links.DrawMode = DrawMode.OwnerDrawFixed; links.ItemHeight = 44;
            links.DrawItem += DrawLink;
            links.DoubleClick += (s, e) => ControlSelected();
            var linkButtons = Row(
                Btn("Controlar", (s, e) => ControlSelected(), true),
                Btn("Remover", (s, e) => Unlink()),
                Btn("Mostrar código", (s, e) => CreateCode()),
                Btn("Digitar código", (s, e) => RedeemCode()),
                Btn("Conectar por endereço", (s, e) => ConnectAddress()));
            var linkHint = Small("Por código: vincula dois aparelhos seus, e a IA deste endereço alcança os dois. " +
                                 "Por endereço: cole o endereço MCP de outro aparelho para controlar ele daqui, você mesmo, sem IA. " +
                                 "Lá aparece \"" + Config.Current.Name + " está controlando seu dispositivo\".");
            Fill(linkCard, linkTitle, links, linkButtons, linkHint);
            col.Controls.Add(linkCard);

            // ajustes
            var setCard = Card();
            var setTitle = Bold("Ajustes");
            nameBox.Width = 220; serverBox.Width = 300;
            foreach (var tb in new[] { nameBox, serverBox }) { tb.BackColor = Star.Card2; tb.ForeColor = Star.Text; tb.BorderStyle = BorderStyle.FixedSingle; }
            var nameRow = Row(new Label { Text = "Nome:", AutoSize = true, Margin = new Padding(0, 8, 4, 0), ForeColor = Star.Muted }, nameBox,
                Btn("Salvar", (s, e) => { var n = nameBox.Text.Trim(); if (n.Length > 0) { Config.Current.Name = n.Length > 40 ? n.Substring(0, 40) : n; Config.Current.Save(); Remote.Poke(); Toast("Nome salvo."); } }));
            var serverRow = Row(new Label { Text = "Servidor:", AutoSize = true, Margin = new Padding(0, 8, 4, 0), ForeColor = Star.Muted }, serverBox,
                Btn("Salvar", (s, e) => SaveServer()));
            autostart.Text = "Abrir o KiwiRemote quando o Windows iniciar"; autostart.AutoSize = true; autostart.ForeColor = Star.Text;
            autostart.Checked = AutostartOn();
            autostart.CheckedChanged += (s, e) => SetAutostart(autostart.Checked);
            var autoRow = Row(autostart);
            var liveSummary = Small(LiveSettingsForm.Summary());
            var liveRow = Row(Btn("Configurar tela ao vivo", (s, e) =>
            {
                using (var f = new LiveSettingsForm()) f.ShowDialog(this);
                liveSummary.Text = LiveSettingsForm.Summary();
            }));
            var ver = Small("Versão " + Application.ProductVersion);
            Fill(setCard, setTitle, nameRow, serverRow, autoRow, liveSummary, liveRow, ver);
            col.Controls.Add(setCard);

            FitWidth(col);

            // bandeja
            tray.Icon = Icon;
            tray.Text = "KiwiRemote";
            tray.Visible = true;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir KiwiRemote", null, (s, e) => ShowMain());
            trayToggle.Click += (s, e) => { if (Remote.Running) Remote.StopAll(); else Remote.Start(); };
            menu.Items.Add(trayToggle);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Sair", null, (s, e) => ExitApp());
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => ShowMain();

            bubble.OpenRequested += ShowMain;
            bubble.StopRequested += () => { Remote.StopAll(); Toast("KiwiRemote parado. Ninguém controla mais este PC."); };
            Remote.Changed += () => { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)RefreshUi); };

            nameBox.Text = Config.Current.Name;
            serverBox.Text = Config.Current.Server;
        }

        // ---- montagem ----
        static void FitWidth(FlowLayoutPanel col)
        {
            int w = Math.Max(300, col.ClientSize.Width - col.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
            foreach (Control c in col.Controls) { c.MinimumSize = new Size(w, 0); c.MaximumSize = new Size(w, 0); c.Width = w; }
        }

        static TableLayoutPanel Card()
        {
            var p = new RoundCard { BackColor = Star.Card, ForeColor = Star.Text, Padding = new Padding(16), Margin = new Padding(0, 0, 0, 12), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
            p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            return p;
        }
        static void Fill(TableLayoutPanel card, params Control[] cs)
        {
            foreach (var c in cs)
            {
                if (c is Label l) { l.AutoSize = true; l.MaximumSize = new Size(470, 0); l.Anchor = AnchorStyles.Left | AnchorStyles.Top; }
                else c.Dock = DockStyle.Fill;
                card.Controls.Add(c);
            }
        }
        static Label Bold(string t) => new Label { Text = t, Font = new Font("Segoe UI", 11.5f, FontStyle.Bold), ForeColor = Star.Text, Margin = new Padding(0, 0, 0, 8) };
        static Label Small(string t) => new Label { Text = t, ForeColor = Star.Muted, Margin = new Padding(0, 10, 0, 0) };
        static void Style(Button b, bool primary)
        {
            b.AutoSize = true; b.FlatStyle = FlatStyle.Flat; b.Cursor = Cursors.Hand;
            b.Margin = new Padding(0, 6, 8, 0); b.Padding = new Padding(8, 2, 8, 2);
            b.BackColor = primary ? Star.Yellow : Star.Card2;
            b.ForeColor = primary ? Star.Ink : Star.Text;
            b.FlatAppearance.BorderColor = primary ? Star.Yellow : Star.Line;
            b.FlatAppearance.MouseOverBackColor = primary ? Star.Light : Star.Line;
            if (primary) b.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        }
        static Button Btn(string t, EventHandler click, bool primary = false)
        {
            var b = new Button { Text = t };
            Style(b, primary);
            b.Click += click;
            return b;
        }
        static FlowLayoutPanel Row(params Control[] cs)
        {
            var r = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0) };
            r.Controls.AddRange(cs);
            return r;
        }

        /// <summary>Etiqueta "Fulano está controlando" com a cor de quem controla.</summary>
        static void PaintPill(Graphics g, Rectangle area, Controller who)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Star.Card);
            var text = who.Banner;
            using (var f = new Font("Segoe UI Semibold", 10f, FontStyle.Bold))
            {
                var ts = g.MeasureString(text, f);
                var r = new RectangleF(0, 1, Math.Min(area.Width - 2, ts.Width + 40), area.Height - 3);
                using (var path = Star.RoundRect(r, r.Height / 2))
                {
                    using (var b = new SolidBrush(Color.FromArgb(46, who.Color))) g.FillPath(b, path);
                    using (var p = new Pen(who.Color, 1.5f)) g.DrawPath(p, path);
                }
                using (var b = new SolidBrush(who.Color)) g.FillEllipse(b, r.X + 12, r.Y + r.Height / 2 - 5, 10, 10);
                using (var b = new SolidBrush(Star.Text)) g.DrawString(text, f, b, r.X + 28, r.Y + (r.Height - ts.Height) / 2);
            }
        }

        void DrawLink(object sender, DrawItemEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? Star.Line : Star.Card2)) g.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= links.Items.Count) return;
            var it = links.Items[e.Index];
            if (!(it is LinkItem li))
            {
                TextRenderer.DrawText(g, it.ToString(), Font, new Rectangle(e.Bounds.X + 12, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height), Star.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                return;
            }
            var l = li.L;
            bool phone = l.Platform == "android";
            var ic = new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 10, 24, 24);
            using (var b = new SolidBrush(Star.Bg)) g.FillEllipse(b, ic);
            using (var f = new Font("Segoe UI Symbol", 10f))
                TextRenderer.DrawText(g, phone ? "📱" : "💻", f, ic, Star.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (var f = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold))
                TextRenderer.DrawText(g, l.Name, f, new Point(e.Bounds.X + 44, e.Bounds.Y + 4), Star.Text);
            var how = (l.Direct ? "Conectado por endereço" : "Vinculado por código") + " · " + (phone ? "celular" : l.Platform == "windows" ? "PC" : "aparelho");
            using (var f = new Font("Segoe UI", 9f))
                TextRenderer.DrawText(g, how, f, new Point(e.Bounds.X + 44, e.Bounds.Y + 23), l.Direct ? Color.FromArgb(0x7F, 0xB2, 0xFF) : Star.Muted);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!Native.RegisterHotKey(Handle, HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 'K'))
                Native.RegisterHotKey(Handle, HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT, 'K');
            RefreshUi();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                if (Remote.Running) { Remote.StopAll(); Toast("KiwiRemote parado (Ctrl+Alt+K)."); }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                var c = Config.Current;
                if (!c.TipShown)
                {
                    c.TipShown = true; c.Save();
                    tray.ShowBalloonTip(4000, "KiwiRemote continua aberto", "Ele fica perto do relógio. Para fechar de vez, clique com o botão direito no ícone e escolha Sair.", ToolTipIcon.Info);
                }
                return;
            }
            base.OnFormClosing(e);
        }

        public void ShowMain()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        void ExitApp()
        {
            exiting = true;
            try { Native.UnregisterHotKey(Handle, HotkeyId); } catch { }
            // Sair também desliga o controle, para a IA não achar que o PC continua disponível.
            if (Remote.Running)
            {
                var c = Config.Current;
                Remote.StopAll();
                c.Enabled = true; c.Save(); // volta ligado da próxima vez que abrir, como estava
                Thread.Sleep(300);
            }
            tray.Visible = false;
            bubble.Close();
            Application.Exit();
        }

        void Toast(string text)
        {
            try { tray.ShowBalloonTip(3000, "KiwiRemote", text, ToolTipIcon.None); } catch { }
        }

        public void RefreshUi()
        {
            var c = Config.Current;
            var who = Remote.Who;
            if (Remote.Running)
            {
                bigButton.Text = "PARAR TUDO";
                bigButton.BackColor = Star.Red;
                trayToggle.Text = "PARAR TUDO";
                if (Remote.Acting)
                {
                    stateTitle.Text = who.IsPerson ? "Alguém está controlando agora" : "A IA está controlando agora";
                    stateDot.ForeColor = who.Color;
                    status.Text = "Os comandos aparecem na tela com o cursor colorido.";
                }
                else if (Remote.Online) { stateTitle.Text = "Ligado e conectado"; stateDot.ForeColor = Star.Green; status.Text = "A IA (ou seu outro aparelho) pode controlar este PC."; }
                else { stateTitle.Text = "Ligado, conectando…"; stateDot.ForeColor = Star.Yellow; status.Text = Remote.LastError.Length > 0 ? Remote.LastError : "Procurando a ponte na internet."; }
                whoPill.Visible = Remote.Acting;
                if (!bubble.Visible) bubble.Place();
                bubble.SetActing(Remote.Acting, who.Color);
            }
            else
            {
                bigButton.Text = "Ligar o controle remoto";
                bigButton.BackColor = Color.FromArgb(0x23, 0x9B, 0x5A);
                trayToggle.Text = "Ligar o controle remoto";
                stateTitle.Text = "Desligado";
                stateDot.ForeColor = Star.Muted;
                status.Text = "Nada acontece no PC até você ligar.";
                whoPill.Visible = false;
                if (bubble.Visible) bubble.Hide();
                Overlay.StopAll();
            }
            stateDot.Invalidate(); whoPill.Invalidate();
            var tip = Remote.Running ? (Remote.Acting ? "KiwiRemote: " + who.Banner : "KiwiRemote: ligado") : "KiwiRemote: desligado";
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            var url = c.McpUrl;
            address.Text = reveal ? url : c.Server + "/mcp/" + new string('•', 16);
            showBtn.Text = reveal ? "Esconder" : "Mostrar";
            var sel = links.SelectedIndex;
            links.Items.Clear();
            foreach (var l in c.LinksCopy()) links.Items.Add(new LinkItem(l));
            if (links.Items.Count == 0) links.Items.Add("Nenhum ainda. Use um código ou cole um endereço.");
            else if (sel >= 0 && sel < links.Items.Count) links.SelectedIndex = sel;
        }

        class LinkItem
        {
            public readonly Link L;
            public LinkItem(Link l) { L = l; }
            public override string ToString() => $"{L.Name} ({(L.Platform == "android" ? "celular" : L.Platform == "windows" ? "PC" : L.Platform)})";
        }

        Link Selected()
        {
            var it = links.SelectedItem as LinkItem;
            if (it == null && links.Items.Count == 1) it = links.Items[0] as LinkItem;
            return it?.L;
        }

        void ControlSelected()
        {
            var l = Selected();
            if (l == null) { MessageBox.Show(this, "Vincule um aparelho (por código ou colando o endereço) e selecione na lista.", "KiwiRemote"); return; }
            new ViewerForm(l).Show();
        }

        void Unlink()
        {
            var l = Selected();
            if (l == null) return;
            var q = l.Direct ? $"Remover {l.Name} da lista? Para conectar de novo será preciso colar o endereço outra vez." : $"Desvincular {l.Name}? Para vincular de novo será preciso outro código.";
            if (MessageBox.Show(this, q, "KiwiRemote", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Config.Current.RemoveLink(l.Token);
            Remote.Poke();
            RefreshUi();
        }

        void Regenerate()
        {
            if (MessageBox.Show(this, "Gerar um endereço MCP novo? O endereço atual para de funcionar na hora (as IAs e aparelhos que o usam perdem o acesso) e os vínculos por código são desfeitos.",
                    "KiwiRemote", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            var c = Config.Current;
            var old = c.Token;
            c.SetToken(Config.NewToken());
            c.ClearLinks();
            Remote.Retire(old);
            reveal = false;
            RefreshUi();
            Toast("Endereço novo gerado. Copie e cole de novo na sua IA.");
        }

        void SaveServer()
        {
            var s = serverBox.Text.Trim().TrimEnd('/');
            if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, "O servidor precisa começar com https://", "KiwiRemote"); return; }
            Config.Current.Server = s; Config.Current.Save();
            Remote.Poke(); RefreshUi(); Toast("Servidor salvo.");
        }

        void CreateCode()
        {
            var c = Config.Current;
            RunAsync(() => Http.Post(c.Server + "/app/pair", new Dictionary<string, object> { { "action", "create" }, { "name", c.Name }, { "platform", "windows" } }, c.Token),
                res =>
                {
                    if (res.ContainsKey("error")) { MessageBox.Show(this, "Não consegui gerar o código: " + Json.Str(res, "error"), "KiwiRemote"); return; }
                    if (!Remote.Running) Remote.Start();
                    CodeDialog.Show(this, Json.Str(res, "code"));
                });
        }

        void RedeemCode()
        {
            var code = Prompt.Ask(this, "Digitar código", "Digite o código que aparece no outro aparelho (ex.: ABCD-2345):");
            if (string.IsNullOrWhiteSpace(code)) return;
            var c = Config.Current;
            RunAsync(() => Http.Post(c.Server + "/app/pair", new Dictionary<string, object> { { "action", "redeem" }, { "code", code }, { "name", c.Name }, { "platform", "windows" } }, c.Token),
                res =>
                {
                    if (res.ContainsKey("error")) { MessageBox.Show(this, Json.Str(res, "error"), "KiwiRemote"); return; }
                    c.AddLink(Json.Str(res, "token"), Json.Str(res, "name"), Json.Str(res, "platform"));
                    if (!Remote.Running) Remote.Start(); else Remote.Poke();
                    RefreshUi();
                    MessageBox.Show(this, $"Pronto! {Json.Str(res, "name")} está vinculado. Selecione na lista e toque em Controlar.", "KiwiRemote");
                });
        }

        void ConnectAddress()
        {
            string pre = "";
            try { var clip = Clipboard.GetText(); string s0, t0; if (Config.ParseMcpUrl(clip, out s0, out t0)) pre = clip.Trim(); } catch { }
            var raw = Prompt.Ask(this, "Conectar por endereço",
                "Cole o endereço MCP do outro aparelho (KiwiRemote > Endereço MCP > Copiar).\n" +
                "Só use o endereço de um aparelho seu, ou de alguém que deixou. Lá vai aparecer \"" + Config.Current.Name + " está controlando seu dispositivo\".",
                false, pre);
            if (string.IsNullOrWhiteSpace(raw)) return;
            string server, token;
            if (!Config.ParseMcpUrl(raw, out server, out token)) { MessageBox.Show(this, "Endereço inválido. Ele começa com https:// e termina em /mcp/ e um código longo.", "KiwiRemote"); return; }
            var c = Config.Current;
            if (token == c.Token) { MessageBox.Show(this, "Esse é o endereço deste próprio PC.", "KiwiRemote"); return; }
            RunAsync(() =>
            {
                var r = Mcp.Call(server, token, "list_devices", new Dictionary<string, object>());
                if (r.ContainsKey("error")) return r;
                string name = "Aparelho", platform = "";
                var sc = Json.Obj(r.ContainsKey("structuredContent") ? r["structuredContent"] : null);
                var self = Json.Arr(sc.ContainsKey("devices") ? sc["devices"] : null).Select(Json.Obj).FirstOrDefault(d => Json.Bool(d, "self"));
                if (self != null) { name = Json.Str(self, "name", name); platform = Json.Str(self, "platform"); }
                else
                {
                    var m = System.Text.RegularExpressions.Regex.Match(Mcp.TextOf(r), @"- (.+?) \(id \w+, (\w+)");
                    if (m.Success) { name = m.Groups[1].Value; platform = m.Groups[2].Value; }
                }
                if (platform == "desconhecido") platform = "";
                return new Dictionary<string, object> { { "name", name }, { "platform", platform } };
            }, res =>
            {
                if (res.ContainsKey("error")) { MessageBox.Show(this, "Não consegui conectar: " + Json.Str(res, "error"), "KiwiRemote"); return; }
                c.AddLink(token, Json.Str(res, "name"), Json.Str(res, "platform"), server, true);
                RefreshUi();
                MessageBox.Show(this, $"Pronto: {Json.Str(res, "name")} está na lista. Selecione e clique em Controlar.", "KiwiRemote");
            });
        }

        void RunAsync(Func<Dictionary<string, object>> work, Action<Dictionary<string, object>> done)
        {
            UseWaitCursor = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Dictionary<string, object> r;
                try { r = work(); } catch (Exception e) { r = new Dictionary<string, object> { { "error", "sem conexão (" + e.Message + ")" } }; }
                try { BeginInvoke((Action)(() => { UseWaitCursor = false; done(r); })); } catch { }
            });
        }

        static bool AutostartOn()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("KiwiRemote") != null; } catch { return false; }
        }
        static void SetAutostart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue("KiwiRemote", "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue("KiwiRemote", false);
                }
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tray.Dispose(); bubble.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal static class Prompt
    {
        public static string Ask(IWin32Window owner, string title, string text, bool code = true, string initial = "")
        {
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(440, code ? 150 : 190), Font = new Font("Segoe UI", 10f), BackColor = Star.Card, ForeColor = Star.Text, AutoScaleDimensions = new SizeF(96f, 96f), AutoScaleMode = AutoScaleMode.Dpi })
            {
                Native.UseDarkTitleBar(f);
                int th = code ? 40 : 80;
                var l = new Label { Text = text, Location = new Point(14, 12), Size = new Size(412, th) };
                var t = new TextBox { Location = new Point(14, 16 + th), Width = 412, Font = code ? new Font("Consolas", 14f) : new Font("Consolas", 10f), BackColor = Star.Card2, ForeColor = Star.Text, BorderStyle = BorderStyle.FixedSingle, Text = initial ?? "" };
                if (code) t.CharacterCasing = CharacterCasing.Upper;
                int by = 16 + th + (code ? 46 : 38);
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(258, by), Width = 80, FlatStyle = FlatStyle.Flat, BackColor = Star.Yellow, ForeColor = Star.Ink };
                ok.FlatAppearance.BorderColor = Star.Yellow;
                var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Location = new Point(346, by), Width = 80, FlatStyle = FlatStyle.Flat, BackColor = Star.Card2, ForeColor = Star.Text };
                cancel.FlatAppearance.BorderColor = Star.Line;
                f.Controls.AddRange(new Control[] { l, t, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text.Trim() : null;
            }
        }
    }

    /// <summary>Cartão escuro com cantos arredondados.</summary>
    internal class RoundCard : TableLayoutPanel
    {
        public RoundCard() { DoubleBuffered = true; ResizeRedraw = true; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Star.Bg);
            using (var path = Star.RoundRect(new RectangleF(0, 0, Width - 1, Height - 1), 14))
            {
                using (var b = new SolidBrush(BackColor)) g.FillPath(b, path);
                using (var p = new Pen(Star.Line)) g.DrawPath(p, path);
            }
        }
    }

    internal static class CodeDialog
    {
        public static void Show(IWin32Window owner, string code)
        {
            using (var f = new Form { Text = "Código para vincular", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(380, 200), Font = new Font("Segoe UI", 10f), BackColor = Star.Card, ForeColor = Star.Text, AutoScaleDimensions = new SizeF(96f, 96f), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var l = new Label { Text = "No outro aparelho, abra o KiwiRemote, toque em \"Digitar código\" e digite:", Location = new Point(12, 12), Size = new Size(356, 40) };
                Native.UseDarkTitleBar(f);
                var c = new Label { Text = code, ForeColor = Star.Yellow, Font = new Font("Consolas", 28f, FontStyle.Bold), Location = new Point(12, 56), Size = new Size(356, 56), TextAlign = ContentAlignment.MiddleCenter };
                var h = new Label { Text = "Vale por 10 minutos e só uma vez. Deixe este PC ligado no KiwiRemote até o vínculo aparecer na lista.", ForeColor = Star.Muted, Location = new Point(12, 116), Size = new Size(356, 40) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(293, 162), Width = 75, FlatStyle = FlatStyle.Flat, BackColor = Star.Yellow, ForeColor = Star.Ink };
                f.Controls.AddRange(new Control[] { l, c, h, ok });
                f.AcceptButton = ok;
                f.ShowDialog(owner);
            }
        }
    }
}
