using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace KiwiRemote
{
    // Tela ao vivo por ligação direta (opções 2 e 3): os dois aparelhos trocam pacotes UDP sem passar pela Vercel.
    // No mesmo Wi-Fi usam o endereço da rede local; pela internet usam o endereço público que um servidor STUN
    // (sem conta) informa e "furam" o roteador mandando pacotes dos dois lados ao mesmo tempo.
    // Os endereços são trocados pela ponte com a ferramenta escondida live_connect.
    // Todo pacote vai cifrado (AES-256-CBC) e assinado (HMAC-SHA256) com chaves tiradas do token do aparelho controlado.
    // Pacote: "KR" 1 | IV(16) | cifrado | HMAC(16).  Conteúdo: tipo(1) | sessão(8) | dados.  (Igual ao app Android.)
    internal static class LiveProto
    {
        public const byte HELLO = 1, PUNCH = 2, FRAME = 3, ACK = 4, CMD = 5, RES = 6, BYE = 7;
        public const int CHUNK = 1100;
        static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        public static long Now => Clock.ElapsedMilliseconds;

        public static byte[] RandomBytes(int n) { var b = new byte[n]; lock (Rng) Rng.GetBytes(b); return b; }
        public static string Hex(byte[] b) { var sb = new StringBuilder(); foreach (var x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }
        public static byte[] Unhex(string s)
        {
            if (s == null || s.Length % 2 != 0 || s.Any(ch => "0123456789abcdef".IndexOf(ch) < 0)) return null;
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }
        public static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }
        public static int U16(byte[] b, int o) => (b[o] << 8) | b[o + 1];
        public static int U32(byte[] b, int o) => (U16(b, o) << 16) | U16(b, o + 2);
        public static void Put16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }
        public static void Put32(byte[] b, int o, int v) { Put16(b, o, (int)((uint)v >> 16)); Put16(b, o + 2, v & 0xFFFF); }

        public static IPAddress Plain(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

        /// <summary>1.2.3.4:5 ou [2001:db8::1]:5</summary>
        public static string Fmt(IPAddress a, int port)
        {
            a = Plain(a);
            if (a.AddressFamily == AddressFamily.InterNetworkV6)
            {
                var c = new IPAddress(a.GetAddressBytes()); // sem o %zona
                return "[" + c + "]:" + port;
            }
            return a + ":" + port;
        }

        public static IPEndPoint Parse(string s)
        {
            try
            {
                s = (s ?? "").Trim();
                string host; int port;
                if (s.StartsWith("[")) { int e = s.IndexOf(']'); host = s.Substring(1, e - 1); port = int.Parse(s.Substring(s.LastIndexOf("]:") + 2)); }
                else { int c = s.LastIndexOf(':'); host = s.Substring(0, c); port = int.Parse(s.Substring(c + 1)); }
                IPAddress a;
                if (!IPAddress.TryParse(host, out a)) return null; // só números, nunca nomes
                if (port < 1 || port > 65535) return null;
                if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any) || a.Equals(IPAddress.Broadcast)) return null;
                var bytes = a.GetAddressBytes();
                if (a.AddressFamily == AddressFamily.InterNetwork && bytes[0] >= 224) return null;
                if (a.AddressFamily == AddressFamily.InterNetworkV6 && bytes[0] == 0xFF) return null;
                return new IPEndPoint(a, port);
            }
            catch { return null; }
        }

        /// <summary>Rede local: 10.x, 172.16-31.x, 192.168.x, 100.64/10, 169.254 e IPv6 fc00::/7 ou fe80::/10.</summary>
        public static bool IsLan(IPAddress a)
        {
            a = Plain(a);
            var b = a.GetAddressBytes();
            if (a.AddressFamily == AddressFamily.InterNetwork)
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || (b[0] == 169 && b[1] == 254);
            return (b[0] & 0xFE) == 0xFC || a.IsIPv6LinkLocal;
        }

        /// <summary>Endereços deste PC: IPv4 da rede local e/ou IPv6 públicos.</summary>
        public static List<IPAddress> LocalAddresses(bool lan, bool global6)
        {
            var list = new List<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    foreach (var u in ni.GetIPProperties().UnicastAddresses)
                    {
                        var a = u.Address;
                        if (IPAddress.IsLoopback(a)) continue;
                        if (a.AddressFamily == AddressFamily.InterNetwork && lan && IsLan(a) && a.GetAddressBytes()[0] != 169) list.Add(a);
                        if (a.AddressFamily == AddressFamily.InterNetworkV6 && global6 && !IsLan(a) && !a.IsIPv6LinkLocal && !a.IsIPv6Multicast
                            && (a.GetAddressBytes()[0] & 0xE0) == 0x20) list.Add(a);
                    }
                }
            }
            catch { }
            return list.Distinct().Take(6).ToList();
        }

        public static List<Tuple<string, int>> StunServers(string cfg)
        {
            var list = new List<Tuple<string, int>>();
            foreach (var raw in (cfg ?? "").Split(new[] { ',', ' ', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var s = raw.Trim();
                if (s.StartsWith("stun:")) s = s.Substring(5);
                int c = s.LastIndexOf(':');
                string host = c > 0 ? s.Substring(0, c) : s;
                int port = 3478;
                if (c > 0 && !int.TryParse(s.Substring(c + 1), out port)) continue;
                if (host.Length == 0 || port < 1 || port > 65535) continue;
                list.Add(Tuple.Create(host, port));
                if (list.Count >= 4) break;
            }
            return list;
        }
    }

    /// <summary>Cifra e assinatura dos pacotes, com chaves tiradas do token do aparelho controlado.</summary>
    internal class LiveKeys
    {
        readonly byte[] enc, mac;
        readonly object gate = new object();
        readonly Aes aes;
        readonly HMACSHA256 hmac;

        public LiveKeys(string token)
        {
            using (var sha = SHA256.Create())
            {
                enc = sha.ComputeHash(Encoding.UTF8.GetBytes("kiwiremote-live-enc:" + token));
                mac = sha.ComputeHash(Encoding.UTF8.GetBytes("kiwiremote-live-mac:" + token));
            }
            aes = Aes.Create();
            aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; aes.KeySize = 256; aes.Key = enc;
            hmac = new HMACSHA256(mac);
        }

        public byte[] Seal(byte[] plain)
        {
            var iv = LiveProto.RandomBytes(16);
            lock (gate)
            {
                byte[] ct;
                using (var t = aes.CreateEncryptor(enc, iv)) ct = t.TransformFinalBlock(plain, 0, plain.Length);
                var o = new byte[19 + ct.Length + 16];
                o[0] = (byte)'K'; o[1] = (byte)'R'; o[2] = 1;
                Buffer.BlockCopy(iv, 0, o, 3, 16);
                Buffer.BlockCopy(ct, 0, o, 19, ct.Length);
                var tag = hmac.ComputeHash(o, 0, 19 + ct.Length);
                Buffer.BlockCopy(tag, 0, o, 19 + ct.Length, 16);
                return o;
            }
        }

        public byte[] Open(byte[] b, int len)
        {
            if (len < 51 || b[0] != 'K' || b[1] != 'R' || b[2] != 1) return null;
            int ctLen = len - 35;
            if (ctLen % 16 != 0) return null;
            lock (gate)
            {
                var tag = hmac.ComputeHash(b, 0, len - 16);
                int d = 0; for (int i = 0; i < 16; i++) d |= tag[i] ^ b[len - 16 + i];
                if (d != 0) return null;
                try
                {
                    var iv = new byte[16]; Buffer.BlockCopy(b, 3, iv, 0, 16);
                    using (var t = aes.CreateDecryptor(enc, iv)) return t.TransformFinalBlock(b, 19, ctLen);
                }
                catch { return null; }
            }
        }
    }

    /// <summary>Socket UDP (IPv4 e IPv6 juntos) que recebe numa thread própria e sabe perguntar ao STUN.</summary>
    internal class LiveSocket
    {
        readonly Socket sock;
        readonly LiveKeys keys;
        readonly Action<byte, byte[], byte[], IPEndPoint> onPacket;
        public volatile bool Closed;
        readonly object stunGate = new object();
        byte[] stunTx;
        IPEndPoint stunAnswer;

        public LiveSocket(int port, LiveKeys k, Action<byte, byte[], byte[], IPEndPoint> handler)
        {
            keys = k; onPacket = handler;
            sock = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp);
            sock.DualMode = true;
            try { sock.IOControl(-1744830452, new byte[] { 0, 0, 0, 0 }, null); } catch { } // SIO_UDP_CONNRESET: ignora "porta inalcançável"
            try { sock.Bind(new IPEndPoint(IPAddress.IPv6Any, port)); }
            catch { sock.Bind(new IPEndPoint(IPAddress.IPv6Any, 0)); }
            try { sock.ReceiveBufferSize = 1 << 20; sock.SendBufferSize = 1 << 20; } catch { }
            new Thread(RecvLoop) { IsBackground = true, Name = "KiwiRemote-live-rx" }.Start();
        }

        public int Port => ((IPEndPoint)sock.LocalEndPoint).Port;

        void RecvLoop()
        {
            var buf = new byte[2048];
            while (!Closed)
            {
                try
                {
                    EndPoint ep = new IPEndPoint(IPAddress.IPv6Any, 0);
                    int len = sock.ReceiveFrom(buf, ref ep);
                    var from = (IPEndPoint)ep;
                    from = new IPEndPoint(LiveProto.Plain(from.Address), from.Port);
                    if (len >= 20 && (buf[0] & 0xC0) == 0 && buf[4] == 0x21 && buf[5] == 0x12 && buf[6] == 0xA4 && buf[7] == 0x42) { StunParse(buf, len); continue; }
                    var plain = keys.Open(buf, len);
                    if (plain == null || plain.Length < 9) continue;
                    var sid = new byte[8]; Buffer.BlockCopy(plain, 1, sid, 0, 8);
                    var payload = new byte[plain.Length - 9]; Buffer.BlockCopy(plain, 9, payload, 0, payload.Length);
                    onPacket(plain[0], sid, payload, from);
                }
                catch
                {
                    if (Closed) break;
                }
            }
        }

        public void Send(byte type, byte[] sid, byte[] payload, IPEndPoint to)
        {
            if (Closed || to == null) return;
            try
            {
                var plain = new byte[9 + payload.Length];
                plain[0] = type;
                Buffer.BlockCopy(sid, 0, plain, 1, 8);
                Buffer.BlockCopy(payload, 0, plain, 9, payload.Length);
                var p = keys.Seal(plain);
                sock.SendTo(p, to);
            }
            catch { }
        }

        /// <summary>Pergunta a um servidor STUN o endereço público deste socket (um pacote, sem conta).</summary>
        public IPEndPoint Stun(string cfg)
        {
            foreach (var srv in LiveProto.StunServers(cfg))
            {
                IPAddress addr = null;
                try { addr = Dns.GetHostAddresses(srv.Item1).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); } catch { }
                if (addr == null) continue;
                var tx = LiveProto.RandomBytes(12);
                var req = new byte[20];
                req[1] = 1; req[4] = 0x21; req[5] = 0x12; req[6] = 0xA4; req[7] = 0x42;
                Buffer.BlockCopy(tx, 0, req, 8, 12);
                lock (stunGate) { stunTx = tx; stunAnswer = null; }
                for (int i = 0; i < 3; i++)
                {
                    try { sock.SendTo(req, new IPEndPoint(addr, srv.Item2)); } catch { }
                    lock (stunGate)
                    {
                        if (stunAnswer == null) Monitor.Wait(stunGate, 600);
                        if (stunAnswer != null) { stunTx = null; return stunAnswer; }
                    }
                }
            }
            return null;
        }

        void StunParse(byte[] b, int len)
        {
            var tx = stunTx;
            if (tx == null || b[0] != 0x01 || b[1] != 0x01) return;
            for (int i = 0; i < 12; i++) if (b[8 + i] != tx[i]) return;
            int o = 20;
            IPEndPoint found = null;
            while (o + 4 <= len)
            {
                int type = LiveProto.U16(b, o), l = LiveProto.U16(b, o + 2), v = o + 4;
                if (v + l > len) break;
                if ((type == 0x0020 || type == 0x0001) && l >= 8 && b[v + 1] == 0x01)
                {
                    int port = LiveProto.U16(b, v + 2);
                    var ip = new byte[4]; Buffer.BlockCopy(b, v + 4, ip, 0, 4);
                    if (type == 0x0020)
                    {
                        port ^= 0x2112;
                        var ck = new byte[] { 0x21, 0x12, 0xA4, 0x42 };
                        for (int i = 0; i < 4; i++) ip[i] ^= ck[i];
                    }
                    found = new IPEndPoint(new IPAddress(ip), port);
                    if (type == 0x0020) break;
                }
                o = v + ((l + 3) & ~3);
            }
            if (found != null) lock (stunGate) { stunAnswer = found; Monitor.PulseAll(stunGate); }
        }

        public void Close()
        {
            Closed = true;
            try { sock.Close(); } catch { }
        }
    }

    /// <summary>
    /// Lado do PC controlado: responde ao live_connect, espera o "olá" do outro aparelho e manda a tela em quadros JPEG
    /// cortados em pedaços. Também recebe cliques e teclas pela mesma ligação.
    /// </summary>
    internal static class LiveHost
    {
        class Pending { public long Until; public int Fps, Side, Q; public Controller Who; }
        class Session
        {
            public byte[] Sid; public IPEndPoint Peer; public int Fps, Side, Q; public Controller Who;
            public long LastSeen; public volatile int Acked = -1; public volatile bool Alive = true; public int FrameNo;
        }

        static readonly object Gate = new object();
        static LiveSocket sock;
        static string sockToken = "";
        static int sockPort;
        static readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();
        static volatile Session session;
        static readonly BlockingCollection<Action> cmds = new BlockingCollection<Action>();

        static LiveHost()
        {
            new Thread(() => { foreach (var a in cmds.GetConsumingEnumerable()) { try { a(); } catch { } } }) { IsBackground = true, Name = "KiwiRemote-live-cmd" }.Start();
        }

        static LiveSocket Ensure()
        {
            lock (Gate)
            {
                var c = Config.Current;
                if (sock != null && !sock.Closed && sockToken == c.Token && sockPort == c.LivePort) return sock;
                sock?.Close();
                sock = new LiveSocket(c.LivePort, new LiveKeys(c.Token), OnPacket);
                sockToken = c.Token; sockPort = c.LivePort;
                return sock;
            }
        }

        /// <summary>Desliga tudo (PARAR TUDO).</summary>
        public static void Stop()
        {
            lock (Gate)
            {
                var s = session; if (s != null) s.Alive = false;
                session = null;
                pending.Clear();
                sock?.Close();
                sock = null;
            }
        }

        static Dictionary<string, object> Live(Dictionary<string, object> info) =>
            new Dictionary<string, object> { { "ok", true }, { "text", "LIVE " + Json.Write(info) } };

        /// <summary>Ferramenta escondida live_connect: guarda a sessão, devolve os endereços deste PC e começa a furar o caminho.</summary>
        public static Dictionary<string, object> Connect(Dictionary<string, object> a, Controller who)
        {
            var c = Config.Current;
            bool wifi = c.LiveWifi, internet = c.LiveInternet;
            if (!wifi && !internet) return Live(new Dictionary<string, object> { { "v", 1 }, { "cands", new string[0] }, { "why", "desligado neste aparelho" } });
            var sidHex = Json.Str(a, "sid");
            var sid = LiveProto.Unhex(sidHex);
            if (sid == null || sid.Length != 8) return new Dictionary<string, object> { { "ok", false }, { "text", "sid inválido" } };
            var s = Ensure();
            var peers = Json.Arr(a.ContainsKey("cands") ? a["cands"] : null).Take(8)
                .Select(o => LiveProto.Parse(Convert.ToString(o)))
                .Where(p => p != null && (LiveProto.IsLan(p.Address) ? wifi : internet)).ToList();
            int fps = (int)Clamp(Json.Num(a, "fps", 10), 1, 30);
            lock (Gate)
            {
                long now = LiveProto.Now;
                foreach (var k in pending.Where(kv => kv.Value.Until < now).Select(kv => kv.Key).ToList()) pending.Remove(k);
                pending[sidHex] = new Pending
                {
                    Until = now + 20000, Fps = fps, Side = (int)Clamp(Json.Num(a, "side", 720), 320, 1280), Q = (int)Clamp(Json.Num(a, "q", 55), 20, 90),
                    Who = who ?? Controller.Default,
                };
            }
            var mine = LiveProto.LocalAddresses(wifi, internet).Select(x => LiveProto.Fmt(x, s.Port)).ToList();
            if (internet) { var pub = s.Stun(c.LiveStun); if (pub != null) mine.Add(LiveProto.Fmt(pub.Address, pub.Port)); }
            if (peers.Count > 0)
            {
                new Thread(() =>
                {
                    for (int i = 0; i < 40; i++)
                    {
                        var ses = session;
                        if (s.Closed || (ses != null && LiveProto.Same(ses.Sid, sid))) break;
                        foreach (var p in peers) s.Send(LiveProto.PUNCH, sid, new byte[0], p);
                        Thread.Sleep(200);
                    }
                }) { IsBackground = true, Name = "KiwiRemote-live-punch" }.Start();
            }
            return Live(new Dictionary<string, object> { { "v", 1 }, { "cands", mine.ToArray() }, { "fps", fps } });
        }

        static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : Math.Max(lo, Math.Min(hi, v));

        static void OnPacket(byte type, byte[] sid, byte[] payload, IPEndPoint from)
        {
            if (!Remote.Running) return;
            var s = sock; if (s == null) return;
            var cur = session;
            bool mine = cur != null && LiveProto.Same(cur.Sid, sid);
            switch (type)
            {
                case LiveProto.HELLO:
                    {
                        if (mine) { cur.LastSeen = LiveProto.Now; s.Send(LiveProto.PUNCH, sid, new byte[0], cur.Peer); return; }
                        Pending p;
                        lock (Gate)
                        {
                            var key = LiveProto.Hex(sid);
                            if (!pending.TryGetValue(key, out p)) return;
                            pending.Remove(key);
                        }
                        if (p.Until < LiveProto.Now) return;
                        if (cur != null) cur.Alive = false;
                        var ses = new Session { Sid = sid, Peer = from, Fps = p.Fps, Side = p.Side, Q = p.Q, Who = p.Who, LastSeen = LiveProto.Now };
                        session = ses;
                        s.Send(LiveProto.PUNCH, sid, new byte[0], from);
                        new Thread(() => Stream(ses)) { IsBackground = true, Name = "KiwiRemote-live-tx" }.Start();
                        break;
                    }
                case LiveProto.ACK:
                    if (mine && payload.Length >= 4)
                    {
                        cur.LastSeen = LiveProto.Now;
                        int n = LiveProto.U32(payload, 0);
                        if (n > cur.Acked) cur.Acked = n;
                    }
                    break;
                case LiveProto.CMD:
                    if (mine)
                    {
                        cur.LastSeen = LiveProto.Now;
                        Dictionary<string, object> o;
                        try { o = Json.Read(Encoding.UTF8.GetString(payload)); } catch { return; }
                        var id = Json.Str(o, "id"); var tool = Json.Str(o, "tool");
                        if (id.Length == 0 || id.Length > 40 || tool.Length == 0 || tool == "live_connect") return;
                        var ses = cur;
                        try
                        {
                            cmds.Add(() =>
                            {
                                var r = Remote.RunDirect(id, tool, Json.Obj(o.ContainsKey("args") ? o["args"] : null), ses.Who);
                                if (r == null) return;
                                var text = Json.Str(r, "text");
                                var res = new Dictionary<string, object> { { "id", id }, { "ok", Json.Bool(r, "ok") }, { "text", text.Length > 600 ? text.Substring(0, 600) : text } };
                                s.Send(LiveProto.RES, sid, Encoding.UTF8.GetBytes(Json.Write(res)), ses.Peer);
                            });
                        }
                        catch { }
                    }
                    break;
                case LiveProto.BYE:
                    if (mine) { cur.Alive = false; session = null; }
                    break;
            }
        }

        static void Stream(Session ses)
        {
            long lastSent = 0;
            int interval = 1000 / Math.Max(1, ses.Fps);
            try
            {
                while (ses.Alive && session == ses && Remote.Running)
                {
                    long now = LiveProto.Now;
                    if (now - ses.LastSeen > 6000) break;
                    Remote.LiveTouch(ses.Who);
                    // no máximo 2 quadros sem confirmação: a velocidade se ajusta à rede
                    if (ses.FrameNo - ses.Acked > 2 && now - lastSent < 700) { Thread.Sleep(15); continue; }
                    long wait = interval - (now - lastSent);
                    if (wait > 0) { Thread.Sleep((int)Math.Min(wait, 50)); continue; }
                    int sw, sh;
                    byte[] data;
                    try { data = Device.CaptureJpeg(ses.Side, ses.Q, true, out sw, out sh); }
                    catch { Thread.Sleep(300); continue; }
                    SendFrame(ses, data, sw, sh);
                    lastSent = LiveProto.Now;
                }
            }
            finally
            {
                ses.Alive = false;
                if (session == ses) session = null;
            }
        }

        static void SendFrame(Session ses, byte[] data, int sw, int sh)
        {
            var s = sock; if (s == null) return;
            ses.FrameNo++;
            int n = ses.FrameNo;
            int count = (data.Length + LiveProto.CHUNK - 1) / LiveProto.CHUNK;
            if (count > 65000) return;
            for (int i = 0; i < count; i++)
            {
                int off = i * LiveProto.CHUNK, len = Math.Min(LiveProto.CHUNK, data.Length - off);
                var p = new byte[12 + len];
                LiveProto.Put32(p, 0, n); LiveProto.Put16(p, 4, i); LiveProto.Put16(p, 6, count);
                LiveProto.Put16(p, 8, sw); LiveProto.Put16(p, 10, sh);
                Buffer.BlockCopy(data, off, p, 12, len);
                s.Send(LiveProto.FRAME, ses.Sid, p, ses.Peer);
                if (i % 24 == 23) Thread.Sleep(1);
            }
        }
    }

    /// <summary>
    /// Lado de quem controla: pede a ligação direta pela ponte, recebe os quadros e manda os comandos.
    /// Se não fechar em uns 5 segundos, a tela continua pela nuvem (opção 1).
    /// </summary>
    internal class LiveClient
    {
        readonly string server, token, name;
        readonly Action<byte[], int, int> onFrame;
        public volatile bool Direct;
        public volatile string Route = "";
        public volatile string Why = "";
        long lastFrameAt;
        public long LastFrameAt => Interlocked.Read(ref lastFrameAt);

        LiveSocket sock;
        readonly byte[] sid = LiveProto.RandomBytes(8);
        volatile IPEndPoint peer;
        volatile bool closed;
        int curNo = -1; bool curDone; byte[][] parts = new byte[0][]; int got;
        volatile int lastComplete;
        readonly ConcurrentDictionary<string, Tuple<ManualResetEventSlim, Dictionary<string, object>[]>> results =
            new ConcurrentDictionary<string, Tuple<ManualResetEventSlim, Dictionary<string, object>[]>>();

        public LiveClient(string server, string token, string name, Action<byte[], int, int> onFrame)
        {
            this.server = server; this.token = token; this.name = name; this.onFrame = onFrame;
        }

        void OnPacket(byte type, byte[] s, byte[] payload, IPEndPoint from)
        {
            if (closed || !LiveProto.Same(s, sid)) return;
            if (peer == null && (type == LiveProto.PUNCH || type == LiveProto.FRAME)) peer = from;
            switch (type)
            {
                case LiveProto.FRAME: if (payload.Length > 12) Frame(payload); break;
                case LiveProto.RES:
                    {
                        Dictionary<string, object> o;
                        try { o = Json.Read(Encoding.UTF8.GetString(payload)); } catch { return; }
                        Tuple<ManualResetEventSlim, Dictionary<string, object>[]> slot;
                        if (results.TryGetValue(Json.Str(o, "id"), out slot)) { slot.Item2[0] = o; slot.Item1.Set(); }
                        break;
                    }
                case LiveProto.BYE: Direct = false; Why = "o outro aparelho encerrou"; break;
            }
        }

        void Frame(byte[] p)
        {
            int n = LiveProto.U32(p, 0), i = LiveProto.U16(p, 4), count = LiveProto.U16(p, 6);
            int sw = LiveProto.U16(p, 8), sh = LiveProto.U16(p, 10);
            if (count == 0 || i >= count || count > 4000) return;
            byte[] done;
            lock (this)
            {
                if (n < curNo || (n == curNo && curDone)) return;
                if (n > curNo) { curNo = n; curDone = false; parts = new byte[count][]; got = 0; }
                if (parts.Length != count || parts[i] != null) return;
                var d = new byte[p.Length - 12]; Buffer.BlockCopy(p, 12, d, 0, d.Length);
                parts[i] = d; got++;
                if (got < count) return;
                curDone = true;
                using (var ms = new MemoryStream()) { foreach (var x in parts) ms.Write(x, 0, x.Length); done = ms.ToArray(); }
                parts = new byte[0][];
            }
            lastComplete = n;
            Interlocked.Exchange(ref lastFrameAt, LiveProto.Now);
            SendAck();
            onFrame(done, sw, sh);
        }

        void SendAck()
        {
            var p = peer; if (p == null) return;
            var b = new byte[4]; LiveProto.Put32(b, 0, lastComplete);
            sock?.Send(LiveProto.ACK, sid, b, p);
        }

        /// <summary>Tenta abrir a ligação direta. Bloqueia por alguns segundos.</summary>
        public bool Connect()
        {
            var c = Config.Current;
            bool wifi = c.LiveWifi, internet = c.LiveInternet;
            if (!wifi && !internet) { Why = "ligação direta desligada nas configurações"; return false; }
            var s = new LiveSocket(0, new LiveKeys(token), OnPacket);
            sock = s;
            var mine = LiveProto.LocalAddresses(wifi, internet).Select(x => LiveProto.Fmt(x, s.Port)).ToList();
            if (internet) { var pub = s.Stun(c.LiveStun); if (pub != null) mine.Add(LiveProto.Fmt(pub.Address, pub.Port)); }
            var args = new Dictionary<string, object>
            {
                { "sid", LiveProto.Hex(sid) }, { "cands", mine.ToArray() }, { "fps", c.LiveFps }, { "side", c.LiveSide }, { "q", c.LiveJpeg },
                { "_by", new Dictionary<string, object> { { "name", name } } },
            };
            var r = Mcp.Call(server, token, "live_connect", args);
            if (r.ContainsKey("error"))
            {
                var e = Json.Str(r, "error");
                Why = e.Contains("desconhecida") ? "o outro aparelho precisa do KiwiRemote novo" : (e.Length > 80 ? e.Substring(0, 80) : e);
                Close(); return false;
            }
            var text = Mcp.TextOf(r) ?? "";
            int at = text.IndexOf("LIVE ", StringComparison.Ordinal);
            Dictionary<string, object> info = new Dictionary<string, object>();
            if (at >= 0)
            {
                int end = text.IndexOf('}', at);
                if (end > at) { try { info = Json.Read(text.Substring(at + 5, end - at - 4)); } catch { } }
            }
            var hosts = Json.Arr(info.ContainsKey("cands") ? info["cands"] : null).Select(o => LiveProto.Parse(Convert.ToString(o)))
                .Where(p => p != null && (LiveProto.IsLan(p.Address) ? wifi : internet)).ToList();
            if (hosts.Count == 0)
            {
                Why = Json.Str(info, "why");
                if (Why.Length == 0) Why = "o outro aparelho não passou um endereço que sirva";
                Close(); return false;
            }
            var hello = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { { "name", name } }));
            long start = LiveProto.Now;
            while (peer == null && LiveProto.Now - start < 5000 && !closed)
            {
                foreach (var h in hosts) s.Send(LiveProto.HELLO, sid, hello, h);
                Thread.Sleep(150);
            }
            var pr = peer;
            if (pr == null)
            {
                Why = internet ? "a rede não deixou fechar a ligação direta" : "os dois não estão no mesmo Wi-Fi (ou a rede isola os aparelhos)";
                Close(); return false;
            }
            for (int k = 0; k < 3; k++) s.Send(LiveProto.HELLO, sid, hello, pr);
            Route = LiveProto.IsLan(pr.Address) ? "wifi" : "internet";
            Direct = true;
            Interlocked.Exchange(ref lastFrameAt, LiveProto.Now);
            new Thread(() =>
            {
                while (!closed && Direct)
                {
                    SendAck();
                    if (LiveProto.Now - LastFrameAt > 6000) { Direct = false; Why = "a ligação direta caiu"; }
                    Thread.Sleep(300);
                }
            }) { IsBackground = true, Name = "KiwiRemote-live-keep" }.Start();
            return true;
        }

        /// <summary>Manda uma ação pela ligação direta. null = não chegou (use a nuvem).</summary>
        public Dictionary<string, object> Command(string tool, Dictionary<string, object> args)
        {
            var p = peer; var s = sock;
            if (p == null || s == null || !Direct) return null;
            var id = LiveProto.Hex(LiveProto.RandomBytes(8));
            var slot = Tuple.Create(new ManualResetEventSlim(false), new Dictionary<string, object>[1]);
            results[id] = slot;
            var body = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { { "id", id }, { "tool", tool }, { "args", args } }));
            try
            {
                if (body.Length > 1150) return null;
                long start = LiveProto.Now;
                int step = tool == "type_text" || tool == "open_app" ? 1500 : 400;
                while (LiveProto.Now - start < 4000 && Direct)
                {
                    s.Send(LiveProto.CMD, sid, body, p);
                    if (slot.Item1.Wait(step)) return slot.Item2[0];
                }
                if (slot.Item1.Wait(3000)) return slot.Item2[0];
                return null;
            }
            finally
            {
                Tuple<ManualResetEventSlim, Dictionary<string, object>[]> x;
                results.TryRemove(id, out x);
            }
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            var s = sock; var p = peer;
            if (s != null && p != null) for (int k = 0; k < 2; k++) s.Send(LiveProto.BYE, sid, new byte[0], p);
            Direct = false;
            s?.Close();
        }
    }
}
