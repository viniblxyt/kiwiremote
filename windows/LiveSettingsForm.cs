using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KiwiRemote
{
    /// <summary>Configurações da tela ao vivo: as três formas de mostrar a tela de outro aparelho, e a qualidade.</summary>
    internal class LiveSettingsForm : Form
    {
        readonly FlowLayoutPanel col = new FlowLayoutPanel();
        readonly ComboBox quality = new ComboBox(), fps = new ComboBox();
        readonly CheckBox cloud = new CheckBox(), wifi = new CheckBox(), internet = new CheckBox();
        readonly TextBox port = new TextBox(), stun = new TextBox();

        static Label Title(string t) => new Label { Text = t, AutoSize = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = Star.Text, Margin = new Padding(0, 14, 0, 2) };
        static Label Note(string t) => new Label { Text = t, AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = Star.Muted, Margin = new Padding(0, 2, 0, 4) };
        static Button Btn(string t, EventHandler click, bool primary = false)
        {
            var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Margin = new Padding(0, 6, 8, 0), Padding = new Padding(8, 2, 8, 2),
                BackColor = primary ? Star.Yellow : Star.Card2, ForeColor = primary ? Star.Ink : Star.Text };
            b.FlatAppearance.BorderColor = primary ? Star.Yellow : Star.Line;
            b.Click += click;
            return b;
        }
        static FlowLayoutPanel Row(params Control[] cs)
        {
            var r = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
            r.Controls.AddRange(cs);
            return r;
        }
        static void Box(Control c) { c.BackColor = Star.Card2; c.ForeColor = Star.Text; if (c is TextBox t) t.BorderStyle = BorderStyle.FixedSingle; }
        static CheckBox Check(CheckBox c, string t) { c.Text = t; c.AutoSize = true; c.ForeColor = Star.Text; c.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold); c.Margin = new Padding(0, 14, 0, 2); return c; }

        public LiveSettingsForm()
        {
            var c = Config.Current;
            Text = "Tela ao vivo · KiwiRemote";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Star.Bg; ForeColor = Star.Text;
            Native.UseDarkTitleBar(this);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(500, 640);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;

            col.Dock = DockStyle.Fill; col.FlowDirection = FlowDirection.TopDown; col.WrapContents = false; col.AutoScroll = true; col.Padding = new Padding(18);
            Controls.Add(col);

            col.Controls.Add(Note("Vale quando você abre a tela de outro aparelho para controlar você mesmo. A IA não muda. " +
                                  "As configurações valem nos dois lados: o aparelho controlado também precisa da opção ligada."));

            col.Controls.Add(Title("Qualidade e velocidade"));
            quality.DropDownStyle = ComboBoxStyle.DropDownList; quality.Items.AddRange(Config.QualityNames.Cast<object>().ToArray()); quality.SelectedIndex = Math.Max(0, Math.Min(2, c.LiveQuality)); Box(quality);
            fps.DropDownStyle = ComboBoxStyle.DropDownList; fps.Items.AddRange(Config.FpsChoices.Select(f => (object)(f + " quadros/s")).ToArray());
            fps.SelectedIndex = Math.Max(0, Array.IndexOf(Config.FpsChoices, c.LiveFps)); Box(fps);
            col.Controls.Add(Row(new Label { Text = "Qualidade:", AutoSize = true, Margin = new Padding(0, 8, 4, 0), ForeColor = Star.Muted }, quality,
                                 new Label { Text = "Máximo:", AutoSize = true, Margin = new Padding(12, 8, 4, 0), ForeColor = Star.Muted }, fps));
            col.Controls.Add(Note("Qualidade menor fica mais rápida. O máximo de quadros vale na ligação direta; num celular sem vídeo fluido o limite é uns 3 por segundo."));

            col.Controls.Add(Check(cloud, "1. Nuvem mais leve"));
            cloud.Checked = c.LiveCloudFast;
            col.Controls.Add(Note("Pela internet, de qualquer lugar: imagem menor e pedidos mais seguidos, uns 1 a 2 quadros por segundo. Usa mais da cota da ponte na Vercel."));

            col.Controls.Add(Check(wifi, "2. Direto no mesmo Wi-Fi"));
            wifi.Checked = c.LiveWifi;
            port.Width = 80; port.Text = c.LivePort.ToString(); Box(port);
            col.Controls.Add(Row(new Label { Text = "Porta:", AutoSize = true, Margin = new Padding(0, 8, 4, 0), ForeColor = Star.Muted }, port));
            col.Controls.Add(Note("Os dois aparelhos se falam direto, sem passar pela nuvem. Na primeira vez o Windows pergunta se libera o KiwiRemote no firewall: libere em redes privadas. " +
                                  "Se não estiverem na mesma rede, volta para a opção 1 sozinho."));

            col.Controls.Add(Check(internet, "3. Vídeo pela internet"));
            internet.Checked = c.LiveInternet;
            stun.Width = 420; stun.Text = c.LiveStun; Box(stun);
            col.Controls.Add(Note("Ligação direta mesmo em redes diferentes, com bem mais quadros. Algumas redes de celular (4G) não deixam fechar; aí volta para a opção 1. " +
                                  "Servidores que descobrem o endereço público (STUN, separados por vírgula). Os padrões são gratuitos e sem conta; dá para colar o seu:"));
            col.Controls.Add(stun);
            col.Controls.Add(Row(Btn("Padrão", (s, e) => stun.Text = Config.DefaultStun)));

            col.Controls.Add(Row(Btn("Salvar", (s, e) => SaveAndClose(), true), Btn("Cancelar", (s, e) => Close())));
        }

        void SaveAndClose()
        {
            int p;
            if (!int.TryParse(port.Text.Trim(), out p) || p < 1024 || p > 65535)
            {
                MessageBox.Show(this, "A porta precisa ser um número entre 1024 e 65535.", "KiwiRemote", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var st = string.Join(", ", LiveProto.StunServers(stun.Text).Select(x => x.Item1 + ":" + x.Item2));
            var c = Config.Current;
            c.LiveQuality = quality.SelectedIndex;
            c.LiveFps = Config.FpsChoices[Math.Max(0, fps.SelectedIndex)];
            c.LiveCloudFast = cloud.Checked;
            c.LiveWifi = wifi.Checked;
            c.LiveInternet = internet.Checked;
            c.LivePort = p;
            c.LiveStun = st.Length > 0 ? st : Config.DefaultStun;
            c.Save();
            if (!c.LiveWifi && !c.LiveInternet) LiveHost.Stop();
            DialogResult = DialogResult.OK;
            Close();
        }

        public static string Summary()
        {
            var c = Config.Current;
            var on = new[] { c.LiveCloudFast ? "nuvem leve" : null, c.LiveWifi ? "Wi-Fi" : null, c.LiveInternet ? "vídeo pela internet" : null }.Where(x => x != null).ToArray();
            return "Tela ao vivo: " + (on.Length == 0 ? "só o modo básico" : string.Join(", ", on)) + $" · qualidade {Config.QualityNames[Math.Max(0, Math.Min(2, c.LiveQuality))].ToLower()}";
        }
    }
}
