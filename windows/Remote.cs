using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace KiwiRemote
{
    /// <summary>Mantém o PC conectado à ponte: avisa que está online, recebe comandos e devolve os resultados.</summary>
    internal static class Remote
    {
        public static volatile bool Running;
        public static volatile bool Acting;
        public static volatile bool Online;
        public static volatile string LastError = "";
        /// <summary>Quem mandou o último comando (IA ou pessoa), com nome e cor.</summary>
        public static volatile Controller Who = Controller.Default;
        public static event Action Changed;

        static Thread thread;
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static int generation;

        static void Notify() { try { Changed?.Invoke(); } catch { } }

        public static void Start()
        {
            var c = Config.Current;
            if (!c.Enabled) { c.Enabled = true; c.Save(); }
            if (Running) return;
            Running = true;
            int gen = Interlocked.Increment(ref generation);
            thread = new Thread(() => Loop(gen)) { IsBackground = true, Name = "KiwiRemote-loop" };
            thread.Start();
            Notify();
        }

        /// <summary>Para tudo na hora: desliga o controle, some da lista da IA e descarta comandos pendentes.</summary>
        public static void StopAll()
        {
            var c = Config.Current;
            c.Enabled = false; c.Save();
            Interlocked.Increment(ref generation);
            Running = false; Acting = false; Online = false;
            Overlay.StopAll();
            LiveHost.Stop();
            wake.Set();
            var server = c.Server; var token = c.Token;
            ThreadPool.QueueUserWorkItem(_ => { try { Http.Post(server + "/app/off", new Dictionary<string, object>(), token, 10000); } catch { } });
            Notify();
        }

        /// <summary>Avisa a ponte que um endereço antigo saiu do ar (depois de gerar um novo).</summary>
        public static void Retire(string oldToken)
        {
            var server = Config.Current.Server;
            ThreadPool.QueueUserWorkItem(_ => { try { Http.Post(server + "/app/off", new Dictionary<string, object>(), oldToken, 10000); } catch { } });
            wake.Set();
        }

        public static void Poke() => wake.Set();

        static long Now => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;

        // Últimos comandos feitos (ids) e os últimos resultados, para nunca repetir um comando que a nuvem entregou de novo.
        static readonly HashSet<string> recentIds = new HashSet<string>();
        static readonly Queue<string> recentOrder = new Queue<string>();
        static readonly Dictionary<string, Dictionary<string, object>> recentResults = new Dictionary<string, Dictionary<string, object>>();
        static readonly Queue<string> resultOrder = new Queue<string>();

        static void Remember(string id, Dictionary<string, object> result)
        {
            if (result == null)
            {
                if (recentIds.Add(id)) { recentOrder.Enqueue(id); while (recentOrder.Count > 200) recentIds.Remove(recentOrder.Dequeue()); }
                return;
            }
            if (!recentResults.ContainsKey(id)) resultOrder.Enqueue(id);
            recentResults[id] = result;
            while (resultOrder.Count > 6) recentResults.Remove(resultOrder.Dequeue());
        }

        static readonly object execLock = new object();
        static long lastDirect;

        /// <summary>
        /// Executa um comando uma única vez, venha da nuvem ou da ligação direta. Devolve null se o mesmo comando
        /// já está rodando (a outra cópia responde).
        /// </summary>
        static Dictionary<string, object> Exec(string id, string tool, Dictionary<string, object> args, Controller who)
        {
            lock (execLock)
            {
                Dictionary<string, object> cached;
                if (recentResults.TryGetValue(id, out cached)) return cached;
                if (recentIds.Contains(id)) return null;
                Remember(id, null);
                if (!Acting) { Acting = true; Notify(); }
                if (!who.Equals(Who)) { Who = who; Notify(); }
                Overlay.Begin(who);
                Dictionary<string, object> r;
                try { r = Device.Run(tool, args); }
                catch (Exception e) { r = new Dictionary<string, object> { { "ok", false }, { "text", "Erro: " + e.Message } }; }
                finally { Overlay.End(); }
                Remember(id, r);
                return r;
            }
        }

        /// <summary>Comando que chegou pela ligação direta (tela ao vivo).</summary>
        public static Dictionary<string, object> RunDirect(string id, string tool, Dictionary<string, object> args, Controller who)
        {
            if (!Running) return new Dictionary<string, object> { { "ok", false }, { "text", "Controle desligado." } };
            lastDirect = Now;
            return Exec("live-" + id, tool, args, who);
        }

        /// <summary>A tela ao vivo direta está aberta: mostra quem está vendo/controlando.</summary>
        public static void LiveTouch(Controller who)
        {
            if (who != null && !who.Equals(Who)) { Who = who; Notify(); }
        }

        static void Loop(int gen)
        {
            var results = new List<object>();
            int fails = 0;
            long fastUntil = 0, lastCmd = 0, lastHb = 0;
            while (Running && gen == Volatile.Read(ref generation))
            {
                var c = Config.Current;
                var img = Device.ImageSize;
                var hb = new Dictionary<string, object>
                {
                    { "name", c.Name }, { "platform", "windows" }, { "w", img.Width }, { "h", img.Height },
                    { "links", c.SharedLinks().Select(l => l.Channel).ToArray() }, { "acting", Acting },
                };
                // Nuvem mais leve (opção 1): enquanto alguém controla, pergunta a cada 150 ms e só manda o "estou aqui" a cada 4 s.
                bool fast = c.LiveCloudFast && Now - lastCmd < 15000;
                var body = new Dictionary<string, object>();
                if (!fast || Now - lastHb > 4000) { body["hb"] = hb; lastHb = Now; }
                if (results.Count > 0) body["results"] = results.ToArray();

                Dictionary<string, object> res;
                try
                {
                    res = Http.Post(c.Server + "/app/poll", body, c.Token, 25000);
                }
                catch (Exception e)
                {
                    fails++;
                    Online = false; LastError = "sem conexão (" + e.Message + ")"; Notify();
                    wake.WaitOne(Math.Min(30000, 2000 * fails));
                    continue;
                }
                if (gen != Volatile.Read(ref generation)) break;
                results = new List<object>();
                if (res.ContainsKey("error"))
                {
                    fails++;
                    Online = false; LastError = Json.Str(res, "error"); Notify();
                    wake.WaitOne(Math.Min(30000, 3000 * fails));
                    continue;
                }
                fails = 0;
                if (!Online || LastError != "") { Online = true; LastError = ""; Notify(); }

                foreach (var o in Json.Arr(res.ContainsKey("links_add") ? res["links_add"] : null))
                {
                    var l = Json.Obj(o);
                    c.AddLink(Json.Str(l, "token"), Json.Str(l, "name"), Json.Str(l, "platform"));
                    Notify();
                }

                // A fila na nuvem pode demorar a refletir o que já foi feito: um comando repetido nunca roda de novo.
                var fresh = new List<Dictionary<string, object>>();
                foreach (var o in Json.Arr(res.ContainsKey("commands") ? res["commands"] : null))
                {
                    var cmd = Json.Obj(o);
                    var id = Json.Str(cmd, "id");
                    if (id.Length == 0) continue;
                    Dictionary<string, object> cached;
                    lock (execLock)
                    {
                        if (recentResults.TryGetValue(id, out cached)) results.Add(new Dictionary<string, object> { { "id", id }, { "result", cached } });
                        else if (!recentIds.Contains(id)) fresh.Add(cmd);
                    }
                }
                if (fresh.Count > 0)
                {
                    foreach (var cmd in fresh)
                    {
                        if (!Running || gen != Volatile.Read(ref generation)) break;
                        var id = Json.Str(cmd, "id");
                        var who = Controller.From(cmd.ContainsKey("by") ? cmd["by"] : null);
                        var r = Exec(id, Json.Str(cmd, "tool"), Json.Obj(cmd.ContainsKey("args") ? cmd["args"] : null), who);
                        if (r != null) results.Add(new Dictionary<string, object> { { "id", id }, { "result", r } });
                    }
                    lastCmd = Now; fastUntil = Now + 90000;
                    continue; // entrega os resultados na hora
                }
                if (results.Count > 0) continue;
                if (Acting && Now - lastCmd > 6000 && Now - lastDirect > 6000) { Acting = false; Notify(); }
                fast = c.LiveCloudFast && Now - lastCmd < 15000;
                wake.WaitOne(fast ? 150 : Now < fastUntil ? 700 : 10000);
            }
        }
    }
}
