// TapaDelay - by revmpt
// Le as configuracoes do OBS (sem abrir live) pra conferir se esta tudo certo,
// e configura o OBS sozinho quando o usuario pede (com copia de seguranca).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace TapaDelay
{
    class ObsStatus
    {
        public bool Found, Running, ServerOk, KeySet, KeyLooksTwitch, KeyintOk, CodecOk = true, Multitrack, CanUndo;
        public string Profile = "", Mode = "", Encoder = "", Server = "", Service = "", Error = "";
        public int KeyintSec;

        public Dictionary<string, object> ToJson()
        {
            return new Dictionary<string, object>
            {
                { "found", Found }, { "running", Running }, { "profile", Profile },
                { "serverOk", ServerOk }, { "server", Server }, { "service", Service }, { "keySet", KeySet }, { "keyLooksTwitch", KeyLooksTwitch },
                { "keyintOk", KeyintOk }, { "keyintSec", KeyintSec }, { "mode", Mode },
                { "encoder", Encoder }, { "codecOk", CodecOk }, { "multitrack", Multitrack },
                { "canUndo", CanUndo }, { "error", Error },
            };
        }
    }

    static class ObsConfig
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        // Pasta do OBS. TAPADELAY_OBS_DIR serve pra testar numa copia (nunca mexe no OBS real).
        static string Root
        {
            get
            {
                string dev = Environment.GetEnvironmentVariable("TAPADELAY_OBS_DIR");
                if (!string.IsNullOrEmpty(dev)) return dev;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");
            }
        }

        static string BackupDir
        {
            get
            {
                // em teste (OBS falso) a copia fica junto do OBS falso, longe das copias de verdade
                string dev = Environment.GetEnvironmentVariable("TAPADELAY_OBS_DIR");
                if (!string.IsNullOrEmpty(dev)) return Path.Combine(dev, "tapadelay-backup");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"TapaDelay\obs-backup");
            }
        }

        public static bool ObsRunning()
        {
            if (Environment.GetEnvironmentVariable("TAPADELAY_OBS_DIR") != null &&
                Environment.GetEnvironmentVariable("TAPADELAY_OBS_RUNNING") == "0") return false;
            try { return Process.GetProcessesByName("obs64").Length > 0 || Process.GetProcessesByName("obs32").Length > 0; }
            catch (Exception) { return false; }
        }

        // ---------- ini simples ----------
        static Dictionary<string, Dictionary<string, string>> ReadIni(string path)
        {
            var ini = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return ini;
            Dictionary<string, string> sec = null;
            foreach (var raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                if (line[0] == '[' && line.EndsWith("]"))
                {
                    string name = line.Substring(1, line.Length - 2);
                    if (!ini.TryGetValue(name, out sec)) { sec = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); ini[name] = sec; }
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq > 0 && sec != null) sec[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return ini;
        }

        static string Get(Dictionary<string, Dictionary<string, string>> ini, string sec, string key)
        {
            Dictionary<string, string> s; string v;
            return ini.TryGetValue(sec, out s) && s.TryGetValue(key, out v) ? v : null;
        }

        /// Pasta do perfil que o OBS esta usando agora.
        static string ProfileDir(out string profileName)
        {
            profileName = "";
            string root = Root;
            if (!Directory.Exists(root)) return null;
            var global = ReadIni(Path.Combine(root, "global.ini"));
            var user = ReadIni(Path.Combine(root, "user.ini"));

            string profiles = Path.Combine(root, @"basic\profiles");
            string loc = Get(global, "Locations", "Profiles");
            if (!string.IsNullOrEmpty(loc))
            {
                string p = Path.Combine(loc.Replace(@"\\", @"\"), @"obs-studio\basic\profiles");
                if (Directory.Exists(p)) profiles = p;
            }
            if (!Directory.Exists(profiles)) return null;

            string dir = Get(user, "Basic", "ProfileDir") ?? Get(global, "Basic", "ProfileDir");
            profileName = Get(user, "Basic", "Profile") ?? Get(global, "Basic", "Profile") ?? dir ?? "";
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(Path.Combine(profiles, dir))) return Path.Combine(profiles, dir);
            var all = Directory.GetDirectories(profiles);
            if (all.Length == 0) return null;
            if (profileName.Length == 0) profileName = Path.GetFileName(all[0]);
            return all[0];
        }

        static Dictionary<string, object> ReadJson(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return Json.DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>;
            }
            catch (Exception) { return null; }
        }

        static bool IsH264(string mode, string enc)
        {
            string e = (enc ?? "").ToLowerInvariant();
            if (e.Length == 0) return true;
            return !(e.Contains("hevc") || e.Contains("h265") || e.Contains("av1"));
        }

        /// Confere a configuracao do OBS. Nao abre live e nao muda nada.
        public static ObsStatus Check(int rtmpPort)
        {
            var st = new ObsStatus();
            try
            {
                st.Running = ObsRunning();
                st.CanUndo = Directory.Exists(BackupDir) && Directory.GetDirectories(BackupDir).Length > 0;
                string name;
                string dir = ProfileDir(out name);
                if (dir == null) return st;
                st.Found = true;
                st.Profile = name;

                var svc = ReadJson(Path.Combine(dir, "service.json"));
                if (svc != null)
                {
                    var set = svc.ContainsKey("settings") ? svc["settings"] as Dictionary<string, object> : null;
                    string type = svc.ContainsKey("type") ? Convert.ToString(svc["type"]) : "";
                    string server = set != null && set.ContainsKey("server") ? Convert.ToString(set["server"]) : "";
                    string key = set != null && set.ContainsKey("key") ? Convert.ToString(set["key"]) : "";
                    st.Server = server;
                    st.Service = set != null && set.ContainsKey("service") ? Convert.ToString(set["service"]) : "";
                    string s = server.Trim().TrimEnd('/').ToLowerInvariant();
                    st.ServerOk = type == "rtmp_custom" &&
                        (s == "rtmp://127.0.0.1:" + rtmpPort + "/live" || s == "rtmp://localhost:" + rtmpPort + "/live");
                    st.KeySet = key.Trim().Length > 0;
                    st.KeyLooksTwitch = key.Trim().StartsWith("live_", StringComparison.Ordinal);
                }

                var basic = ReadIni(Path.Combine(dir, "basic.ini"));
                st.Mode = Get(basic, "Output", "Mode") ?? "Simple";
                st.Multitrack = string.Equals(Get(basic, "Stream1", "EnableMultitrackVideo"), "true", StringComparison.OrdinalIgnoreCase);
                if (st.Mode.Equals("Advanced", StringComparison.OrdinalIgnoreCase))
                {
                    st.Encoder = Get(basic, "AdvOut", "Encoder") ?? "";
                    var enc = ReadJson(Path.Combine(dir, "streamEncoder.json"));
                    object k;
                    if (enc != null && enc.TryGetValue("keyint_sec", out k)) { try { st.KeyintSec = Convert.ToInt32(k); } catch (Exception) { } }
                    st.KeyintOk = st.KeyintSec >= 1 && st.KeyintSec <= 2;
                }
                else
                {
                    // modo Simples: o OBS ja usa quadro-chave de 2 s na transmissao
                    st.Encoder = Get(basic, "SimpleOutput", "StreamEncoder") ?? "";
                    st.KeyintSec = 2;
                    st.KeyintOk = true;
                }
                st.CodecOk = IsH264(st.Mode, st.Encoder);
            }
            catch (Exception ex) { st.Error = ex.Message; }
            return st;
        }

        // ---------- Plugins de multistream (Aitum, Multiple RTMP...) ----------

        /// Chave que esta no servico do OBS (a que o OBS manda pro TapaDelay).
        public static string ObsStreamKey()
        {
            try
            {
                string name;
                string dir = ProfileDir(out name);
                if (dir == null) return "";
                var svc = ReadJson(Path.Combine(dir, "service.json"));
                var set = svc != null && svc.ContainsKey("settings") ? svc["settings"] as Dictionary<string, object> : null;
                return set != null && set.ContainsKey("key") ? Convert.ToString(set["key"]).Trim() : "";
            }
            catch (Exception) { return ""; }
        }

        /// Procura as chaves das plataformas do TapaDelay na configuracao de plugins do OBS.
        /// Se um plugin tem a mesma chave, ele manda pra mesma plataforma direto do OBS:
        /// as duas conexoes se derrubam e a live fica reiniciando.
        /// Nao depende do formato de cada plugin: so procura o texto da chave.
        /// Devolve "id da plataforma" -> nome do plugin. So le arquivos pequenos.
        public static Dictionary<string, string> FindKeyConflicts(Dictionary<string, string> keys)
        {
            var found = new Dictionary<string, string>();
            var want = new List<KeyValuePair<string, string>>();
            foreach (var kv in keys)
                if (kv.Value != null && kv.Value.Trim().Length >= 12) want.Add(new KeyValuePair<string, string>(kv.Key, kv.Value.Trim()));
            if (want.Count == 0) return found;

            var files = new List<string>();
            try
            {
                string root = Root;
                var global = ReadIni(Path.Combine(root, "global.ini"));
                string loc = Get(global, "Locations", "Configuration");
                foreach (var baseDir in new[] { root, string.IsNullOrEmpty(loc) ? null : Path.Combine(loc.Replace(@"\\", @"\"), "obs-studio") })
                {
                    if (baseDir == null) continue;
                    string pc = Path.Combine(baseDir, "plugin_config");
                    if (!Directory.Exists(pc)) continue;
                    foreach (var d in Directory.GetDirectories(pc))
                    {
                        string folder = Path.GetFileName(d).ToLowerInvariant();
                        // so repassa o que o OBS manda pra ele (LiveDelay): com o OBS mandando
                        // pro TapaDelay ele fica parado, entao nao disputa a chave
                        if (folder.Contains("livedelay")) continue;
                        if (folder.StartsWith("obs-") && !folder.Contains("multi")) continue; // plugins do proprio OBS
                        if (!Installed(folder)) continue; // config que sobrou de plugin desinstalado
                        foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) files.Add(f);
                    }
                }
                string name;
                string prof = ProfileDir(out name);
                if (prof != null)
                    foreach (var f in Directory.GetFiles(prof))
                    {
                        string fn = Path.GetFileName(f).ToLowerInvariant();
                        if (fn == "service.json" || fn.EndsWith("encoder.json") || fn == "basic.ini") continue;
                        files.Add(f);
                    }
            }
            catch (Exception) { }

            foreach (var f in files)
            {
                if (found.Count == want.Count) break;
                try
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".json" && ext != ".ini" && ext != ".txt" && ext != "") continue;
                    var fi = new FileInfo(f);
                    if (fi.Length == 0 || fi.Length > 1024 * 1024) continue;
                    string text = File.ReadAllText(f);
                    foreach (var w in want)
                        if (!found.ContainsKey(w.Key) && text.IndexOf(w.Value, StringComparison.Ordinal) >= 0)
                            found[w.Key] = PluginName(f);
                }
                catch (Exception) { }
            }
            return found;
        }

        /// O plugin ainda esta no OBS? (pasta nova de plugins ou a dll antiga)
        static bool Installed(string folder)
        {
            try
            {
                var dirs = new List<string>();
                string dev = Environment.GetEnvironmentVariable("TAPADELAY_OBS_DIR");
                if (!string.IsNullOrEmpty(dev)) dirs.Add(Path.Combine(dev, "plugins"));
                else
                {
                    dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"obs-studio\plugins"));
                    dirs.Add(Path.Combine(Root, "plugins"));
                    string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    dirs.Add(Path.Combine(pf, @"obs-studio\obs-plugins\64bit"));
                }
                foreach (var d in dirs)
                {
                    if (!Directory.Exists(d)) continue;
                    if (Directory.Exists(Path.Combine(d, folder)) || File.Exists(Path.Combine(d, folder + ".dll"))) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        static string PluginName(string file)
        {
            string p = file.Replace('/', '\\').ToLowerInvariant();
            int i = p.IndexOf(@"\plugin_config\", StringComparison.Ordinal);
            string folder = i >= 0 ? p.Substring(i + 15).Split('\\')[0] : Path.GetFileNameWithoutExtension(p);
            if (folder.Contains("aitum") && folder.Contains("multi")) return "Aitum Multistream";
            if (folder.Contains("vertical")) return "Aitum Vertical";
            if (folder.Contains("multi-rtmp") || folder.Contains("multi_rtmp")) return "Multiple RTMP outputs";
            if (folder.Contains("streamelements")) return "StreamElements";
            if (folder.Contains("aitum")) return "Aitum";
            return "o plugin “" + folder + "”";
        }

        /// Configura o OBS pra mandar a live pro TapaDelay. O OBS precisa estar fechado.
        /// Guarda uma copia de tudo que muda, pra dar pra desfazer.
        public static string Configure(int rtmpPort)
        {
            if (ObsRunning()) return "Feche o OBS primeiro (senão ele desfaz a mudança quando fechar).";
            string name;
            string dir = ProfileDir(out name);
            if (dir == null) return "Não achei o OBS neste PC.";

            string backup = Path.Combine(BackupDir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            for (int n = 2; Directory.Exists(backup); n++) backup = Path.Combine(BackupDir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + n);
            Directory.CreateDirectory(backup);
            File.WriteAllText(Path.Combine(backup, "perfil.txt"), dir, Utf8);
            foreach (var f in new[] { "service.json", "streamEncoder.json", "basic.ini" })
            {
                string src = Path.Combine(dir, f);
                if (File.Exists(src)) File.Copy(src, Path.Combine(backup, f), true);
            }

            // 1) servidor do TapaDelay, mantendo a chave que ja estava no OBS
            var svc = ReadJson(Path.Combine(dir, "service.json"));
            string key = "";
            if (svc != null && svc.ContainsKey("settings"))
            {
                var old = svc["settings"] as Dictionary<string, object>;
                if (old != null && old.ContainsKey("key")) key = Convert.ToString(old["key"]);
            }
            var newSvc = new Dictionary<string, object>
            {
                { "type", "rtmp_custom" },
                { "settings", new Dictionary<string, object>
                    {
                        { "server", "rtmp://127.0.0.1:" + rtmpPort + "/live" },
                        { "use_auth", false }, { "bwtest", false }, { "key", key },
                    }
                },
            };
            WriteAtomic(Path.Combine(dir, "service.json"), Json.Serialize(newSvc));

            // 2) quadro-chave de 2 s (so no modo Avancado; no Simples o OBS ja usa 2 s)
            var basicPath = Path.Combine(dir, "basic.ini");
            var basic = ReadIni(basicPath);
            string mode = Get(basic, "Output", "Mode") ?? "Simple";
            if (mode.Equals("Advanced", StringComparison.OrdinalIgnoreCase))
            {
                string encPath = Path.Combine(dir, "streamEncoder.json");
                var enc = ReadJson(encPath) ?? new Dictionary<string, object>();
                int ki = 0;
                object k;
                if (enc.TryGetValue("keyint_sec", out k)) { try { ki = Convert.ToInt32(k); } catch (Exception) { } }
                if (ki < 1 || ki > 2) { enc["keyint_sec"] = 2; WriteAtomic(encPath, Json.Serialize(enc)); }
            }

            // 3) video multifaixa desligado (o TapaDelay recebe uma live so)
            if (string.Equals(Get(basic, "Stream1", "EnableMultitrackVideo"), "true", StringComparison.OrdinalIgnoreCase))
            {
                var lines = File.ReadAllLines(basicPath);
                for (int i = 0; i < lines.Length; i++)
                    if (lines[i].Trim().StartsWith("EnableMultitrackVideo=", StringComparison.OrdinalIgnoreCase)) lines[i] = "EnableMultitrackVideo=false";
                WriteAtomic(basicPath, string.Join("\r\n", lines) + "\r\n");
            }
            return null;
        }

        /// Desfazer: volta o OBS pra como estava antes do ultimo "Configurar o OBS pra mim".
        public static string Undo() { return Restore(false); }

        /// Restaurar: volta o OBS pra como estava antes do TapaDelay mexer pela primeira vez.
        /// So desfaz o que o app mudou (servico, quadro-chave e video multifaixa); o resto que a
        /// pessoa mudou no OBS depois (resolucao, bitrate, audio...) fica como esta.
        public static string Restore(bool original)
        {
            if (ObsRunning()) return "Feche o OBS primeiro.";
            if (!Directory.Exists(BackupDir)) return "O TapaDelay ainda não mexeu no seu OBS.";
            var all = Directory.GetDirectories(BackupDir);
            if (all.Length == 0) return "O TapaDelay ainda não mexeu no seu OBS.";
            Array.Sort(all, StringComparer.Ordinal);
            string pick = original ? all[0] : all[all.Length - 1];
            string dir = File.ReadAllText(Path.Combine(pick, "perfil.txt")).Trim();
            if (!Directory.Exists(dir)) return "O perfil do OBS não existe mais.";

            // servico + chave: volta inteiro
            string bSvc = Path.Combine(pick, "service.json");
            if (File.Exists(bSvc)) WriteAtomic(Path.Combine(dir, "service.json"), File.ReadAllText(bSvc));

            // quadro-chave: so o valor que o app mexeu
            string encPath = Path.Combine(dir, "streamEncoder.json");
            var enc = ReadJson(encPath);
            if (enc != null)
            {
                var oldEnc = ReadJson(Path.Combine(pick, "streamEncoder.json"));
                object k;
                if (oldEnc != null && oldEnc.TryGetValue("keyint_sec", out k)) enc["keyint_sec"] = k;
                else enc.Remove("keyint_sec");
                WriteAtomic(encPath, Json.Serialize(enc));
            }

            // video multifaixa: so essa linha
            string basicPath = Path.Combine(dir, "basic.ini"), bBasic = Path.Combine(pick, "basic.ini");
            if (File.Exists(basicPath) && File.Exists(bBasic))
            {
                string oldVal = Get(ReadIni(bBasic), "Stream1", "EnableMultitrackVideo");
                if (oldVal != null)
                {
                    var lines = File.ReadAllLines(basicPath);
                    bool changed = false;
                    for (int i = 0; i < lines.Length; i++)
                        if (lines[i].Trim().StartsWith("EnableMultitrackVideo=", StringComparison.OrdinalIgnoreCase)) { lines[i] = "EnableMultitrackVideo=" + oldVal; changed = true; }
                    if (changed) WriteAtomic(basicPath, string.Join("\r\n", lines) + "\r\n");
                }
            }

            if (original) foreach (var d in all) Directory.Delete(d, true);
            else Directory.Delete(pick, true);
            return null;
        }
        static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tapadelay.tmp";
            File.WriteAllText(tmp, text, Utf8);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }
}
