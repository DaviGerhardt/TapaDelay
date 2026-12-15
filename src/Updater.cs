// TapaDelay - by revmpt
// Atualizacao automatica: procura a versao mais nova nos Releases do GitHub, baixa,
// confere (tamanho + SHA-256 informado pelo GitHub) e troca o .exe quando nao estiver em live.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TapaDelay
{
    class Updater
    {
        // Repositorio onde as versoes sao publicadas (usuario/repositorio no GitHub)
        public const string Repo = "DaviGerhardt/TapaDelay";
        const string AssetName = "TapaDelay.exe";

        public volatile string Status = "idle"; // idle | checking | uptodate | none | downloading | ready | error
        public volatile string Latest = "";
        public volatile string Message = "";
        string readyPath;
        int busy;
        public event Action Ready;

        static string ExePath { get { return Application.ExecutablePath; } }

        public static void CleanupLeftovers()
        {
            try { if (File.Exists(ExePath + ".old")) File.Delete(ExePath + ".old"); } catch (Exception) { }
        }

        public void CheckAsync()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Check(); }
                catch (Exception ex) { Status = "error"; Message = Short(ex); }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }

        static string Short(Exception ex)
        {
            var we = ex as WebException;
            if (we != null && we.Response == null) return "sem internet ou GitHub fora do ar";
            string m = ex.Message ?? "erro";
            return m.Length > 80 ? m.Substring(0, 80) + "…" : m;
        }

        static HttpWebRequest Req(string url)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "TapaDelay-atualizador/" + Program.Version;
            r.Timeout = 20000;
            r.ReadWriteTimeout = 30000;
            r.AllowAutoRedirect = true;
            return r;
        }

        void Check()
        {
            if (Status == "ready" && File.Exists(readyPath)) return;
            Status = "checking";
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = Req("https://api.github.com/repos/" + Repo + "/releases/latest");
            req.Accept = "application/vnd.github+json";
            string json;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream())) json = sr.ReadToEnd();
            }
            catch (WebException we)
            {
                var hr = we.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.NotFound) { Status = "none"; return; }
                throw;
            }

            var o = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (o == null) throw new IOException("resposta estranha do GitHub");
            string tag = (Amf.Str(o, "tag_name") ?? "").Trim().TrimStart('v', 'V');
            if (!IsNewer(tag, Program.Version)) { Status = "uptodate"; Latest = tag; return; }

            string url = null, digest = null;
            long size = -1;
            object assets;
            if (o.TryGetValue("assets", out assets) && assets is object[])
            {
                foreach (var a in (object[])assets)
                {
                    var ad = a as Dictionary<string, object>;
                    if (ad == null || !string.Equals(Amf.Str(ad, "name"), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                    url = Amf.Str(ad, "browser_download_url");
                    digest = Amf.Str(ad, "digest");
                    long.TryParse(Amf.Str(ad, "size") ?? "-1", out size);
                }
            }
            if (url == null || !url.StartsWith("https://github.com/" + Repo + "/", StringComparison.OrdinalIgnoreCase))
                throw new IOException("a versão " + tag + " não tem o TapaDelay.exe");

            Status = "downloading";
            Latest = tag;
            string tmp = ExePath + ".new";
            using (var resp = Req(url).GetResponse())
            using (var rs = resp.GetResponseStream())
            using (var fs = File.Create(tmp)) rs.CopyTo(fs);

            var bytes = File.ReadAllBytes(tmp);
            bool ok = bytes.Length > 1024 && bytes[0] == 'M' && bytes[1] == 'Z';
            if (ok && size > 0) ok = bytes.Length == size;
            if (ok && !string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                using (var sha = SHA256.Create())
                {
                    string h = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                    ok = h == digest.Substring(7).ToLowerInvariant();
                }
            }
            if (!ok)
            {
                try { File.Delete(tmp); } catch (Exception) { }
                throw new IOException("o arquivo baixado veio corrompido; tento de novo mais tarde");
            }
            readyPath = tmp;
            Status = "ready";
            var h2 = Ready;
            if (h2 != null) h2();
        }

        public static bool IsNewer(string remote, string local)
        {
            Version r, l;
            if (!Version.TryParse(remote, out r) || !Version.TryParse(local, out l)) return false;
            return r > l;
        }

        /// Troca o .exe e abre a versao nova. Quem chama deve fechar o app logo depois.
        public bool Install()
        {
            if (Status != "ready" || readyPath == null || !File.Exists(readyPath)) return false;
            string exe = ExePath, old = exe + ".old";
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);           // o Windows deixa renomear o .exe que esta rodando
                try { File.Move(readyPath, exe); }
                catch { File.Move(old, exe); throw; }
                // UseShellExecute = true: a versao nova nao herda as portas abertas desta
                Process.Start(new ProcessStartInfo(exe, "--atualizado") { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                Status = "error";
                Message = "não consegui trocar o arquivo (" + Short(ex) + "). Baixe a versão nova no GitHub.";
                return false;
            }
        }
    }
}
