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

        public MainForm()
        {
            Text = "KiwiRemote";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Star.Bg;
            Font = new Font("Segoe UI", 10f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 720);
            MinimumSize = new Size(480, 420);

            var col = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, Padding = new Padding(16),
            };
            Controls.Add(col);
            col.Resize += (s, e) => FitWidth(col);

            // cabeçalho
            var head = new Panel { Height = 64, Margin = new Padding(0, 0, 0, 8) };
            var logo = new Panel { Size = new Size(56, 56), Location = new Point(0, 4) };
            logo.Paint += (s, e) => Star.DrawBadge(e.Graphics, new RectangleF(0, 0, logo.Width - 1, logo.Height - 1), Star.Yellow, 0);
            var title = new Label { Text = "KiwiRemote", Font = new Font("Segoe UI", 18f, FontStyle.Bold), AutoSize = true, Location = new Point(66, 2) };
            var sub = new Label { Text = "Deixe uma IA controlar este PC pelo MCP", ForeColor = Star.Muted, AutoSize = true, Location = new Point(68, 38) };
            head.Controls.AddRange(new Control[] { logo, title, sub });
            col.Controls.Add(head);

            // estado
            var stateCard = Card();
            status.Margin = new Padding(0, 0, 0, 8); status.Font = new Font("Segoe UI", 10.5f);
            bigButton.Height = 52; bigButton.FlatStyle = FlatStyle.Flat; bigButton.FlatAppearance.BorderSize = 0;
            bigButton.Font = new Font("Segoe UI", 12f, FontStyle.Bold); bigButton.ForeColor = Color.White; bigButton.Cursor = Cursors.Hand;
            bigButton.Click += (s, e) => { if (Remote.Running) Remote.StopAll(); else Remote.Start(); };
            var hint = Small("Enquanto estiver ligado, uma bolinha com a estrela fica na tela e brilha em laranja quando a IA age. " +
                             "Para parar: segure a bolinha, use o botão acima, o ícone perto do relógio ou Ctrl+Alt+K.");
            Fill(stateCard, status, bigButton, hint);
            col.Controls.Add(stateCard);

            // endereço MCP
            var addrCard = Card();
            var addrTitle = Bold("Endereço MCP deste PC");
            address.ReadOnly = true; address.BackColor = Color.White; address.Font = new Font("Consolas", 9.5f);
            var addrButtons = Row(
                Btn("Copiar", (s, e) => { Clipboard.SetText(Config.Current.McpUrl); Toast("Endereço copiado. Cole como conector MCP na sua IA."); }),
                showBtn,
                Btn("Gerar endereço novo", (s, e) => Regenerate()));
            showBtn.Text = "Mostrar"; showBtn.AutoSize = true; showBtn.Click += (s, e) => { reveal = !reveal; RefreshUi(); };
            var addrHint = Small("Na sua IA (Claude, ChatGPT e outras), adicione um conector MCP personalizado com este endereço. " +
                                 "Quem tiver o endereço controla este PC: não compartilhe. Se vazar, gere um novo.");
            Fill(addrCard, addrTitle, address, addrButtons, addrHint);
            col.Controls.Add(addrCard);

            // aparelhos vinculados
            var linkCard = Card();
            var linkTitle = Bold("Aparelhos vinculados");
            links.Height = 96; links.IntegralHeight = false;
            links.DoubleClick += (s, e) => ControlSelected();
            var linkButtons = Row(
                Btn("Controlar", (s, e) => ControlSelected()),
                Btn("Desvincular", (s, e) => Unlink()),
                Btn("Mostrar código", (s, e) => CreateCode()),
                Btn("Digitar código", (s, e) => RedeemCode()));
            var linkHint = Small("Vincule o celular (ou outro PC) para controlar um pelo outro, e para a IA deste endereço alcançar os dois. " +
                                 "Toque em \"Mostrar código\" num aparelho e digite o código no outro. Os dois precisam estar ligados.");
            Fill(linkCard, linkTitle, links, linkButtons, linkHint);
            col.Controls.Add(linkCard);

            // ajustes
            var setCard = Card();
            var setTitle = Bold("Ajustes");
            nameBox.Width = 220; serverBox.Width = 300;
            var nameRow = Row(new Label { Text = "Nome:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) }, nameBox,
                Btn("Salvar", (s, e) => { var n = nameBox.Text.Trim(); if (n.Length > 0) { Config.Current.Name = n.Length > 40 ? n.Substring(0, 40) : n; Config.Current.Save(); Remote.Poke(); Toast("Nome salvo."); } }));
            var serverRow = Row(new Label { Text = "Servidor:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) }, serverBox,
                Btn("Salvar", (s, e) => SaveServer()));
            autostart.Text = "Abrir o KiwiRemote quando o Windows iniciar"; autostart.AutoSize = true;
            autostart.Checked = AutostartOn();
            autostart.CheckedChanged += (s, e) => SetAutostart(autostart.Checked);
            var autoRow = Row(autostart);
            Fill(setCard, setTitle, nameRow, serverRow, autoRow);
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
            bubble.StopRequested += () => { Remote.StopAll(); Toast("KiwiRemote parado. A IA não controla mais este PC."); };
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
            var p = new TableLayoutPanel { BackColor = Color.White, Padding = new Padding(14), Margin = new Padding(0, 0, 0, 12), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1 };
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
        static Label Bold(string t) => new Label { Text = t, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6) };
        static Label Small(string t) => new Label { Text = t, ForeColor = Star.Muted, Margin = new Padding(0, 8, 0, 0) };
        static Button Btn(string t, EventHandler click)
        {
            var b = new Button { Text = t, AutoSize = true, Margin = new Padding(0, 4, 6, 0), BackColor = Color.FromArgb(0xF3, 0xF3, 0xF6), FlatStyle = FlatStyle.Flat };
            b.FlatAppearance.BorderColor = Color.FromArgb(0xD8, 0xD8, 0xE0);
            b.Click += click;
            return b;
        }
        static FlowLayoutPanel Row(params Control[] cs)
        {
            var r = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0) };
            r.Controls.AddRange(cs);
            return r;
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
            if (Remote.Running)
            {
                bigButton.Text = "PARAR TUDO";
                bigButton.BackColor = Star.Red;
                trayToggle.Text = "PARAR TUDO";
                if (Remote.Acting) { status.Text = "● A IA está controlando este PC agora."; status.ForeColor = Star.Orange; }
                else if (Remote.Online) { status.Text = "● Ligado e conectado. A IA pode controlar este PC."; status.ForeColor = Star.Green; }
                else { status.Text = "● Ligado, tentando conectar" + (Remote.LastError.Length > 0 ? ": " + Remote.LastError : "..."); status.ForeColor = Star.Muted; }
                if (!bubble.Visible) { bubble.Place(); bubble.Show(); }
                bubble.SetActing(Remote.Acting);
            }
            else
            {
                bigButton.Text = "Ligar o controle remoto";
                bigButton.BackColor = Star.Green;
                trayToggle.Text = "Ligar o controle remoto";
                status.Text = "Desligado. Nada acontece no PC até você ligar.";
                status.ForeColor = Star.Muted;
                if (bubble.Visible) bubble.Hide();
            }
            tray.Text = Remote.Running ? (Remote.Acting ? "KiwiRemote: a IA está agindo" : "KiwiRemote: ligado") : "KiwiRemote: desligado";
            var url = c.McpUrl;
            address.Text = reveal ? url : c.Server + "/mcp/" + new string('•', 16);
            showBtn.Text = reveal ? "Esconder" : "Mostrar";
            var sel = links.SelectedIndex;
            links.Items.Clear();
            foreach (var l in c.LinksCopy()) links.Items.Add(new LinkItem(l));
            if (links.Items.Count == 0) links.Items.Add("(nenhum ainda)");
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
            if (l == null) { MessageBox.Show(this, "Vincule um aparelho primeiro (Mostrar código / Digitar código) e selecione na lista.", "KiwiRemote"); return; }
            new ViewerForm(l).Show();
        }

        void Unlink()
        {
            var l = Selected();
            if (l == null) return;
            if (MessageBox.Show(this, $"Desvincular {l.Name}? Para vincular de novo será preciso outro código.", "KiwiRemote", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Config.Current.RemoveLink(l.Token);
            Remote.Poke();
            RefreshUi();
        }

        void Regenerate()
        {
            if (MessageBox.Show(this, "Gerar um endereço MCP novo? O endereço atual para de funcionar na hora (as IAs que o usam perdem o acesso) e os vínculos com outros aparelhos são desfeitos.",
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
        public static string Ask(IWin32Window owner, string title, string text)
        {
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(380, 140), Font = new Font("Segoe UI", 10f), AutoScaleDimensions = new SizeF(96f, 96f), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var l = new Label { Text = text, Location = new Point(12, 12), Size = new Size(356, 40) };
                var t = new TextBox { Location = new Point(12, 56), Width = 356, Font = new Font("Consolas", 14f), CharacterCasing = CharacterCasing.Upper };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(212, 100), Width = 75 };
                var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Location = new Point(293, 100), Width = 75 };
                f.Controls.AddRange(new Control[] { l, t, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text.Trim() : null;
            }
        }
    }

    internal static class CodeDialog
    {
        public static void Show(IWin32Window owner, string code)
        {
            using (var f = new Form { Text = "Código para vincular", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(380, 200), Font = new Font("Segoe UI", 10f), BackColor = Color.White, AutoScaleDimensions = new SizeF(96f, 96f), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var l = new Label { Text = "No outro aparelho, abra o KiwiRemote, toque em \"Digitar código\" e digite:", Location = new Point(12, 12), Size = new Size(356, 40) };
                var c = new Label { Text = code, Font = new Font("Consolas", 28f, FontStyle.Bold), Location = new Point(12, 56), Size = new Size(356, 56), TextAlign = ContentAlignment.MiddleCenter };
                var h = new Label { Text = "Vale por 10 minutos e só uma vez. Deixe este PC ligado no KiwiRemote até o vínculo aparecer na lista.", ForeColor = Star.Muted, Location = new Point(12, 116), Size = new Size(356, 40) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(293, 162), Width = 75 };
                f.Controls.AddRange(new Control[] { l, c, h, ok });
                f.AcceptButton = ok;
                f.ShowDialog(owner);
            }
        }
    }
}
