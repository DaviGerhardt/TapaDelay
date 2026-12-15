// TapaDelay - by revmpt
// Servidor HTTP minimo (so 127.0.0.1) que serve o painel e a API usada pelo painel/dock.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace TapaDelay
{
    class HttpRequest
    {
        public string Method, Path, Query;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string Body = "";

        public Dictionary<string, object> Json()
        {
            try
            {
                var o = new JavaScriptSerializer().DeserializeObject(Body) as Dictionary<string, object>;
                return o ?? new Dictionary<string, object>();
            }
            catch (Exception) { return new Dictionary<string, object>(); }
        }
    }

    class HttpServer
    {
        readonly int port;
        readonly Func<HttpRequest, object> api;
        readonly Func<object> stateFn;
        TcpListener listener;
        volatile bool running;
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 1 << 24 };

        public HttpServer(int port, Func<HttpRequest, object> api, Func<object> stateFn)
        {
            this.port = port;
            this.api = api;
            this.stateFn = stateFn;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            running = true;
            new Thread(Loop) { IsBackground = true, Name = "http-accept" }.Start();
        }

        public void Stop()
        {
            running = false;
            try { listener.Stop(); } catch (Exception) { }
        }

        void Loop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { if (!running) return; Thread.Sleep(50); continue; }
                new Thread(() => Handle(c)) { IsBackground = true, Name = "http" }.Start();
            }
        }

        static string ReadLine(Stream s)
        {
            var sb = new StringBuilder();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 8192) throw new IOException("linha grande demais");
            }
            return sb.ToString();
        }

        void Handle(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 10000;
                    var s = client.GetStream();
                    string line = ReadLine(s);
                    if (string.IsNullOrEmpty(line)) return;
                    var parts = line.Split(' ');
                    if (parts.Length < 2) return;
                    var req = new HttpRequest { Method = parts[0].ToUpperInvariant() };
                    string target = parts[1];
                    int q = target.IndexOf('?');
                    req.Path = q >= 0 ? target.Substring(0, q) : target;
                    req.Query = q >= 0 ? target.Substring(q + 1) : "";
                    string h;
                    while (!string.IsNullOrEmpty(h = ReadLine(s)))
                    {
                        int c = h.IndexOf(':');
                        if (c > 0) req.Headers[h.Substring(0, c).Trim()] = h.Substring(c + 1).Trim();
                    }
                    string cl;
                    if (req.Headers.TryGetValue("Content-Length", out cl))
                    {
                        int n;
                        if (int.TryParse(cl, out n) && n > 0 && n < (1 << 20))
                        {
                            var buf = new byte[n];
                            int got = 0;
                            while (got < n) { int r = s.Read(buf, got, n - got); if (r <= 0) break; got += r; }
                            req.Body = Encoding.UTF8.GetString(buf, 0, got);
                        }
                    }

                    // Protecao: so aceita pedidos feitos pro proprio 127.0.0.1 (evita sites mal-intencionados)
                    string host;
                    req.Headers.TryGetValue("Host", out host);
                    if (host != "127.0.0.1:" + port && host != "localhost:" + port)
                    {
                        Write(s, 403, "text/plain", Encoding.UTF8.GetBytes("Proibido"));
                        return;
                    }

                    if (req.Path == "/api/events") { Sse(s); return; }

                    if (req.Path.StartsWith("/api/"))
                    {
                        if (req.Method == "POST" && !req.Headers.ContainsKey("X-TapaDelay"))
                        {
                            Write(s, 403, "text/plain", Encoding.UTF8.GetBytes("Proibido"));
                            return;
                        }
                        object res;
                        try { res = api(req); }
                        catch (Exception ex) { res = new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } }; }
                        if (res == null) { Write(s, 404, "text/plain", Encoding.UTF8.GetBytes("Nao encontrado")); return; }
                        Write(s, 200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json.Serialize(res)));
                        return;
                    }

                    ServeStatic(s, req.Path);
                }
                catch (Exception) { }
            }
        }

        void Sse(Stream s)
        {
            var head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-cache\r\nConnection: keep-alive\r\n\r\n";
            var hb = Encoding.ASCII.GetBytes(head);
            s.Write(hb, 0, hb.Length);
            while (running)
            {
                var payload = Encoding.UTF8.GetBytes("data: " + json.Serialize(stateFn()) + "\n\n");
                s.Write(payload, 0, payload.Length);
                s.Flush();
                Thread.Sleep(250);
            }
        }

        static readonly Dictionary<string, string> files = new Dictionary<string, string>
        {
            { "/", "index.html" }, { "/index.html", "index.html" },
            { "/app.css", "app.css" }, { "/app.js", "app.js" },
            { "/icon.png", "icon.png" }, { "/favicon.ico", "icon.png" },
        };

        void ServeStatic(Stream s, string path)
        {
            string name;
            if (!files.TryGetValue(path, out name)) { Write(s, 404, "text/plain", Encoding.UTF8.GetBytes("Nao encontrado")); return; }
            byte[] data = null;
            string dev = Environment.GetEnvironmentVariable("TAPADELAY_WEB");
            if (!string.IsNullOrEmpty(dev) && File.Exists(Path.Combine(dev, name))) data = File.ReadAllBytes(Path.Combine(dev, name));
            if (data == null)
            {
                using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("TapaDelay.web." + name))
                {
                    if (rs == null) { Write(s, 404, "text/plain", Encoding.UTF8.GetBytes("Nao encontrado")); return; }
                    var ms = new MemoryStream();
                    rs.CopyTo(ms);
                    data = ms.ToArray();
                }
            }
            string type = name.EndsWith(".html") ? "text/html; charset=utf-8"
                : name.EndsWith(".css") ? "text/css; charset=utf-8"
                : name.EndsWith(".js") ? "application/javascript; charset=utf-8"
                : "image/png";
            Write(s, 200, type, data);
        }

        static void Write(Stream s, int code, string type, byte[] body)
        {
            string status = code == 200 ? "OK" : code == 403 ? "Forbidden" : "Not Found";
            var head = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                       "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
            var hb = Encoding.ASCII.GetBytes(head);
            s.Write(hb, 0, hb.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }
    }
}
