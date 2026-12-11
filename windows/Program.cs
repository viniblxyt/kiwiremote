using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace KiwiRemote
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\KiwiRemote-single", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\KiwiRemote-show"))
            {
                if (!first) { show.Set(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Config.Load();

                var main = new MainForm();
                var h = main.Handle; // cria a janela (atalho Ctrl+Alt+K e bandeja) mesmo escondida
                var waiter = new Thread(() =>
                {
                    while (true)
                    {
                        show.WaitOne();
                        try { main.BeginInvoke((Action)main.ShowMain); } catch { return; }
                    }
                }) { IsBackground = true };
                waiter.Start();

                bool tray = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
                if (Config.Current.Enabled) Remote.Start(); // estava ligado antes: volta ligado, com a bolinha visível
                if (!tray) main.Show();
                Application.Run();
                GC.KeepAlive(mutex);
            }
        }
    }
}
