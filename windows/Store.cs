using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace KiwiRemote
{
    internal static class Json
    {
        static JavaScriptSerializer New() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };
        public static string Write(object o) => New().Serialize(o);
        public static Dictionary<string, object> Read(string s)
        {
            var o = New().DeserializeObject(s) as Dictionary<string, object>;
            return o ?? new Dictionary<string, object>();
        }
        public static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object> ?? new Dictionary<string, object>();
        public static object[] Arr(object o)
        {
            if (o is object[] a) return a;
            if (o is System.Collections.ArrayList al) return al.ToArray();
            return new object[0];
        }
        public static string Str(Dictionary<string, object> d, string k, string def = "")
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return Convert.ToString(v, CultureInfo.InvariantCulture);
            return def;
        }
        public static double Num(Dictionary<string, object> d, string k, double def = double.NaN)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return def;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return def; }
        }
        public static bool Bool(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return false;
            if (v is bool b) return b;
            return string.Equals(Convert.ToString(v, CultureInfo.InvariantCulture), "true", StringComparison.OrdinalIgnoreCase);
        }
        public static bool Has(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null; }
    }

    internal static class Http
    {
        static Http()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.DefaultConnectionLimit = 8;
        }

        /// <summary>POST com JSON. Devolve o JSON da resposta; em erro HTTP, o objeto tem "error".</summary>
        public static Dictionary<string, object> Post(string url, object body, string bearer = null, int timeoutMs = 20000)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Accept = "application/json, text/event-stream";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "KiwiRemote-Windows/1.0";
            if (bearer != null) req.Headers["Authorization"] = "Bearer " + bearer;
            var bytes = Encoding.UTF8.GetBytes(Json.Write(body));
            req.ContentLength = bytes.Length;
            using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException e) when (e.Response is HttpWebResponse)
            {
                resp = (HttpWebResponse)e.Response;
            }
            using (resp)
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                var text = r.ReadToEnd();
                int code = (int)resp.StatusCode;
                Dictionary<string, object> obj;
                try { obj = Json.Read(text); } catch { obj = new Dictionary<string, object>(); }
                if ((code < 200 || code > 299) && !obj.ContainsKey("error")) obj["error"] = "HTTP " + code;
                return obj;
            }
        }
    }

    public class Link
    {
        public string Token { get; set; }
        public string Name { get; set; }
        public string Platform { get; set; }
        /// <summary>Ponte do outro aparelho, quando não é a mesma deste PC.</summary>
        public string Server { get; set; }
        /// <summary>true: conectado colando o endereço MCP do outro aparelho (só este PC usa, a IA daqui não ganha acesso).</summary>
        public bool Direct { get; set; }
        [ScriptIgnore] public string Channel => Config.ChannelOf(Token ?? "");
    }

    /// <summary>Configurações em %APPDATA%\KiwiRemote\config.json. O código secreto fica protegido pelo Windows (DPAPI).</summary>
    public class Config
    {
        public const string DefaultServer = "https://kiwiremote-relay.vercel.app";
        public string TokenProtected { get; set; }
        public string Server { get; set; }
        public string Name { get; set; }
        public bool Enabled { get; set; }
        public int BubbleX { get; set; } = -1;
        public int BubbleY { get; set; } = -1;
        public bool TipShown { get; set; }
        public List<Link> Links { get; set; } = new List<Link>();

        // Tela ao vivo. 1 e 2 ligadas por padrão; 3 (vídeo pela internet) desligada até a pessoa ligar.
        public const int DefaultLivePort = 47800;
        public const string DefaultStun = "stun.l.google.com:19302, stun.cloudflare.com:3478";
        public static readonly string[] QualityNames = { "Baixa", "Média", "Alta" };
        public static readonly int[] FpsChoices = { 3, 5, 10, 15, 20, 30 };
        public bool LiveCloudFast { get; set; } = true;
        public bool LiveWifi { get; set; } = true;
        public bool LiveInternet { get; set; } = false;
        public int LiveQuality { get; set; } = 1;
        public int LiveFps { get; set; } = 10;
        public int LivePort { get; set; } = DefaultLivePort;
        public string LiveStun { get; set; } = DefaultStun;
        [ScriptIgnore] public int LiveSide => new[] { 540, 720, 1080 }[Math.Max(0, Math.Min(2, LiveQuality))];
        [ScriptIgnore] public int LiveJpeg => new[] { 40, 55, 70 }[Math.Max(0, Math.Min(2, LiveQuality))];

        [ScriptIgnore] public string Token { get; private set; }

        static readonly object Gate = new object();
        static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KiwiRemote");
        static string FilePath => Path.Combine(Dir, "config.json");

        public static Config Current { get; private set; }

        public static void Load()
        {
            Config c = null;
            try
            {
                if (File.Exists(FilePath))
                    c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(FilePath, Encoding.UTF8));
            }
            catch { c = null; }
            if (c == null) c = new Config();
            if (c.Links == null) c.Links = new List<Link>();
            c.Links = c.Links.Where(l => l != null && ValidToken(l.Token)).ToList();
            if (string.IsNullOrWhiteSpace(c.Server) || !c.Server.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) c.Server = DefaultServer;
            c.Server = c.Server.Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(c.Name)) c.Name = Environment.MachineName;
            if (c.LiveQuality < 0 || c.LiveQuality > 2) c.LiveQuality = 1;
            if (!FpsChoices.Contains(c.LiveFps)) c.LiveFps = 10;
            if (c.LivePort < 1024 || c.LivePort > 65535) c.LivePort = DefaultLivePort;
            if (string.IsNullOrWhiteSpace(c.LiveStun)) c.LiveStun = DefaultStun;
            try { if (!string.IsNullOrEmpty(c.TokenProtected)) c.Token = Unprotect(c.TokenProtected); } catch { c.Token = null; }
            Current = c;
            if (!ValidToken(c.Token)) { c.SetToken(NewToken()); }
        }

        public void Save()
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), Encoding.UTF8);
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
        }

        public void SetToken(string t)
        {
            Token = t;
            TokenProtected = Protect(t);
            Save();
        }

        [ScriptIgnore] public string McpUrl => Server + "/mcp/" + Token;

        public List<Link> LinksCopy() { lock (Gate) return Links.ToList(); }

        public void AddLink(string token, string name, string platform, string server = "", bool direct = false)
        {
            if (!ValidToken(token) || token == Token) return;
            server = (server ?? "").Trim().TrimEnd('/');
            if (server.Equals(Server, StringComparison.OrdinalIgnoreCase)) server = "";
            lock (Gate)
            {
                var old = Links.FirstOrDefault(l => l.Token == token);
                if (old != null)
                {
                    old.Name = string.IsNullOrWhiteSpace(name) ? old.Name : name; old.Platform = platform;
                    if (direct) { old.Direct = true; old.Server = server; }
                }
                else Links.Add(new Link { Token = token, Name = string.IsNullOrWhiteSpace(name) ? "aparelho" : name, Platform = platform, Server = server, Direct = direct });
                if (Links.Count > 12) Links.RemoveAt(0);
            }
            Save();
        }

        /// <summary>Ponte onde o aparelho vinculado está.</summary>
        public string ServerOf(Link l) => string.IsNullOrEmpty(l?.Server) ? Server : l.Server;

        /// <summary>Vínculos que valem para a IA deste PC (os por código). Os por endereço ficam só neste PC.</summary>
        public List<Link> SharedLinks() { lock (Gate) return Links.Where(l => !l.Direct).ToList(); }

        static readonly System.Text.RegularExpressions.Regex McpRx =
            new System.Text.RegularExpressions.Regex(@"^(https://[^\s/]+(?:/[^\s]*?)?)/mcp/([A-Za-z0-9_-]{20,128})/?$");

        /// <summary>Lê um endereço MCP do KiwiRemote (https://.../mcp/CODIGO).</summary>
        public static bool ParseMcpUrl(string raw, out string server, out string token)
        {
            server = token = null;
            var m = McpRx.Match((raw ?? "").Trim());
            if (!m.Success) return false;
            server = m.Groups[1].Value.TrimEnd('/');
            token = m.Groups[2].Value;
            return ValidToken(token);
        }

        public void RemoveLink(string token)
        {
            lock (Gate) Links.RemoveAll(l => l.Token == token);
            Save();
        }

        /// <summary>Tira os vínculos por código (ao gerar um endereço novo). Os conectados por endereço continuam.</summary>
        public void ClearLinks()
        {
            lock (Gate) Links.RemoveAll(l => !l.Direct);
            Save();
        }

        public static bool ValidToken(string t) =>
            !string.IsNullOrEmpty(t) && t.Length >= 24 && t.Length <= 80 && t.All(ch => char.IsLetterOrDigit(ch) && ch < 128 || ch == '-' || ch == '_');

        public static string NewToken()
        {
            var b = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static string ChannelOf(string token)
        {
            using (var sha = SHA256.Create())
            {
                var d = sha.ComputeHash(Encoding.UTF8.GetBytes("kiwiremote:" + token));
                var sb = new StringBuilder();
                foreach (var x in d) sb.Append(x.ToString("x2"));
                return sb.ToString().Substring(0, 40);
            }
        }

        static string Protect(string s) =>
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetBytes("KiwiRemote"), DataProtectionScope.CurrentUser));
        static string Unprotect(string s) =>
            Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), Encoding.UTF8.GetBytes("KiwiRemote"), DataProtectionScope.CurrentUser));
    }
}
