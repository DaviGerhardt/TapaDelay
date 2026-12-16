// TapaDelay - by revmpt
// Programa principal: janela, icone na bandeja, API do painel e ligacao entre as partes.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("TapaDelay")]
[assembly: AssemblyProduct("TapaDelay - by revmpt")]
[assembly: AssemblyCompany("revmpt")]
[assembly: AssemblyCopyright("revmpt")]
[assembly: AssemblyVersion("1.1.1.0")]
[assembly: AssemblyFileVersion("1.1.1.0")]

namespace TapaDelay
{
    static class Program
    {
        public const string Version = "1.1.1";

        [STAThread]
        static void Main(string[] args)
        {
            WebViewLibs.Install(); // antes de qualquer coisa que use o WebView2
            Run(args);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Run(string[] args)
        {
            bool created;
            bool updated = Array.IndexOf(args, "--atualizado") >= 0;
            using (var mutex = new Mutex(true, "TapaDelay.by.revmpt.instancia", out created))
            {
                if (!created)
                {
                    // Se a outra instancia ja fechou (ou caiu), assume. Versao nova recem-atualizada espera a antiga fechar.
                    try { created = mutex.WaitOne(updated ? 20000 : 0); }
                    catch (AbandonedMutexException) { created = true; }
                }
                var settings = Settings.Load();
                if (!created)
                {
                    App.AskRunningToShow(settings.HttpPort);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var app = new App(settings, updated || Array.IndexOf(args, "--minimizado") >= 0);
                if (!app.Init()) return;
                Application.Run();
                app.Shutdown();
            }
        }
    }

    class App
    {
        readonly Settings settings;
        readonly bool startHidden;
        readonly Engine engine = new Engine();
        IngestServer ingest;
        HttpServer http;
        Hotkeys hotkeys;
        NotifyIcon tray;
        Icon appIcon;
        MainWindow window;
        System.Windows.Forms.Timer statsTimer;
        SynchronizationContext ui;
        readonly object settingsLock = new object();
        readonly Updater updater = new Updater();
        long lastUpdateCheck;
        bool installing, exiting, trayTipShown;
        Rectangle? lastBounds;
        int obsTick;
        volatile ObsStatus obsStatus = new ObsStatus();

        public App(Settings s, bool hidden)
        {
            settings = s;
            startHidden = hidden;
        }

        bool IsLive { get { return engine.SessionActive || engine.Publishing; } }

        // ---------- plugin de multistream usando a mesma chave ----------
        int scanTick;
        bool lastObsRunning;
        volatile bool scanning;
        volatile Dictionary<string, string> conflicts = new Dictionary<string, string>();
        string conflictSig = "";

        /// Procura, em segundo plano, as chaves das plataformas na config dos plugins do OBS.
        /// Le so arquivos pequenos; roda fora da live, a cada 30 s.
        void ScanConflicts()
        {
            if (scanning) return;
            scanning = true;
            var plats = new List<PlatformCfg>(settings.Platforms);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var keys = new Dictionary<string, string>();
                    string obsKey = null;
                    foreach (var p in plats)
                    {
                        if (!p.Enabled) continue;
                        string k;
                        if (p.UseObsKey) { if (obsKey == null) obsKey = ObsConfig.ObsStreamKey(); k = obsKey; }
                        else k = Settings.Unprotect(p.KeyEnc);
                        if (!string.IsNullOrEmpty(k)) keys[p.Id] = k;
                    }
                    var found = ObsConfig.FindKeyConflicts(keys);
                    conflicts = found;
                    var parts = new List<string>();
                    foreach (var kv in found) parts.Add(kv.Key + "=" + kv.Value);
                    parts.Sort(StringComparer.Ordinal);
                    string sig = string.Join(";", parts.ToArray());
                    if (sig != conflictSig)
                    {
                        conflictSig = sig;
                        foreach (var kv in found)
                        {
                            var p = plats.Find(x => x.Id == kv.Key);
                            string n = p != null ? p.Name : kv.Key;
                            engine.Notify("warn", kv.Value + " está configurado pra mandar pra " + n + " com a mesma chave. Se ele ligar junto, a live da " + n + " fica reiniciando: deixe só o TapaDelay mandar pra " + n + ".");
                        }
                    }
                }
                catch (Exception) { }
                finally { scanning = false; }
            });
        }

        public bool Init()
        {
            ui = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ui);
            engine.RetainSec = settings.SelectedDelaySec + 3;
            ApplyPlatforms();

            try
            {
                ingest = new IngestServer(settings.RtmpPort, engine);
                ingest.Start();
            }
            catch (Exception)
            {
                MessageBox.Show("A porta " + settings.RtmpPort + " já está sendo usada por outro programa.\n\n" +
                    "Feche o outro programa (ou outro servidor RTMP) e abra o TapaDelay de novo.",
                    "TapaDelay", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try
            {
                http = new HttpServer(settings.HttpPort, HandleApi, BuildState);
                http.Start();
            }
            catch (Exception)
            {
                MessageBox.Show("A porta do painel (" + settings.HttpPort + ") já está em uso.", "TapaDelay",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ingest.Stop();
                return false;
            }

            hotkeys = new Hotkeys();
            hotkeys.Pressed += OnHotkey;
            hotkeys.Apply(settings.Hotkeys);

            try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { appIcon = SystemIcons.Application; }
            BuildTray();

            statsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            statsTimer.Tick += delegate
            {
                foreach (var d in engine.Dests) d.UpdateStats();
                // confere o OBS de tempos em tempos (le arquivos pequenos, nao abre live)
                if (++obsTick % 2 == 0)
                {
                    obsStatus = ObsConfig.Check(settings.RtmpPort);
                    // plugin de multistream com a mesma chave: so confere quando o OBS abre ou
                    // fecha (e quando ele salva a config dos plugins), nunca em live
                    bool run = obsStatus.Running;
                    if (run != lastObsRunning) { lastObsRunning = run; if (!IsLive) ScanConflicts(); }
                }
                if (++scanTick == 5 && !IsLive) ScanConflicts(); // uma vez, logo depois de abrir
                // atualizacao pronta: instala sozinha quando nao estiver em live
                if (updater.Status == "ready" && !settings.DisableAutoUpdate && !IsLive) InstallUpdate();
                // procura versao nova a cada 6 horas
                if (!settings.DisableAutoUpdate && Engine.Now - lastUpdateCheck > 6 * 3600 * 1000L) { lastUpdateCheck = Engine.Now; updater.CheckAsync(); }
            };
            statsTimer.Start();

            Updater.CleanupLeftovers();
            updater.Ready += delegate
            {
                engine.Notify("ok", "Versão " + updater.Latest + " do TapaDelay baixada." +
                    (engine.SessionActive ? " Ela instala sozinha quando a live acabar." : ""));
            };
            lastUpdateCheck = Engine.Now - 6 * 3600 * 1000L + 15000;
            obsStatus = ObsConfig.Check(settings.RtmpPort); // primeira busca 15 s depois de abrir

            if (!settings.FirstRunDone)
            {
                settings.FirstRunDone = true;
                SaveSettings();
                ShowWindow();
            }
            else if (!startHidden) ShowWindow();
            return true;
        }

        public void Shutdown()
        {
            try { statsTimer.Stop(); } catch (Exception) { }
            foreach (var d in engine.Dests) d.Stop();
            try { ingest.Stop(); } catch (Exception) { }
            try { http.Stop(); } catch (Exception) { }
            try { hotkeys.Dispose(); } catch (Exception) { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
        }

        // ---------- Janela ----------
        string PanelUrl { get { return "http://127.0.0.1:" + settings.HttpPort + "/"; } }

        void ShowWindow()
        {
            if (exiting) return;
            if (window != null && !window.IsDisposed) { window.BringUp(); return; }
            try
            {
                window = new MainWindow(PanelUrl, appIcon, () => IsLive, ExitApp, HideToTray, lastBounds);
                window.Show();
            }
            catch (Exception)
            {
                // sem WebView2 no PC: abre no Edge como janela de app
                window = null;
                OpenInEdge(PanelUrl);
            }
        }

        /// Minimizou: some da barra de tarefas e libera a memoria da janela. A live continua normal.
        void HideToTray()
        {
            if (window == null || window.IsDisposed || exiting) return;
            lastBounds = window.RestoreBounds;
            var w = window;
            window = null;
            w.ForceClose();
            w.Dispose();
            if (!trayTipShown && tray != null)
            {
                trayTipShown = true;
                tray.ShowBalloonTip(3000, "TapaDelay", "Continua funcionando aqui. Clique no ícone pra abrir de novo.", ToolTipIcon.None);
            }
            GC.Collect();
        }

        static void OpenInEdge(string url)
        {
            string[] candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
            };
            foreach (var exe in candidates)
            {
                if (!File.Exists(exe)) continue;
                try
                {
                    Process.Start(new ProcessStartInfo(exe, "--app=\"" + url + "\" --window-size=1040,720") { UseShellExecute = true });
                    return;
                }
                catch (Exception) { }
            }
            try { Process.Start(url); } catch (Exception) { }
        }

        /// Outra copia foi aberta: pede pra que ja esta rodando mostrar a janela.
        public static void AskRunningToShow(int port)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/api/open-panel");
                req.Method = "POST";
                req.Headers["X-TapaDelay"] = "1";
                req.ContentType = "application/json";
                req.ContentLength = 2;
                req.Timeout = 3000;
                using (var s = req.GetRequestStream()) s.Write(new byte[] { (byte)'{', (byte)'}' }, 0, 2);
                req.GetResponse().Close();
            }
            catch (Exception) { }
        }

        /// Fecha o app de verdade (a janela ja confirmou se estava em live).
        void ExitApp()
        {
            if (exiting) return;
            exiting = true;
            if (window != null && !window.IsDisposed) window.ForceClose();
            Application.Exit();
        }

        void InstallUpdate()
        {
            if (installing || IsLive) return;
            installing = true;
            if (updater.Install())
            {
                if (tray != null) tray.ShowBalloonTip(2000, "TapaDelay", "Atualizando para a versão " + updater.Latest + "…", ToolTipIcon.None);
                ExitApp();
            }
            else installing = false;
        }

        // ---------- Bandeja ----------
        void BuildTray()
        {
            tray = new NotifyIcon { Icon = appIcon, Text = "TapaDelay — by revmpt", Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Abrir o TapaDelay", null, delegate { ShowWindow(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Sair", null, delegate
            {
                if (IsLive) { ShowWindow(); if (window != null) window.AskConfirmClose(); }
                else ExitApp();
            });
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        }

        string ObsServer { get { return "rtmp://127.0.0.1:" + settings.RtmpPort + "/live"; } }
        string DockUrl { get { return "http://127.0.0.1:" + settings.HttpPort + "/?dock"; } }

        // ---------- Configuracoes ----------
        void ApplyPlatforms()
        {
            var toStart = new List<Destination>();
            var toStop = new List<Destination>();
            lock (engine.Lock)
            {
                foreach (var p in settings.Platforms)
                {
                    var d = engine.Dests.Find(x => x.Id == p.Id);
                    if (d == null) { d = new Destination(engine) { Id = p.Id }; engine.Dests.Add(d); }
                    d.Name = p.Name;
                    d.Url = (p.Url ?? "").Trim();
                    d.Key = Settings.Unprotect(p.KeyEnc);
                    d.UseObsKey = p.UseObsKey;
                    d.Enabled = p.Enabled;
                    // ligou/desligou a plataforma no meio da live: entra/sai do ar na hora
                    if (engine.Publishing && d.Enabled && !d.Running) toStart.Add(d);
                    if (!d.Enabled && d.Running) toStop.Add(d);
                }
            }
            foreach (var d in toStart) d.Start();
            foreach (var d in toStop) d.Stop();
        }

        void SaveSettings() { lock (settingsLock) settings.Save(); }

        void SetAutostart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (on) k.SetValue("TapaDelay", "\"" + Application.ExecutablePath + "\" --minimizado");
                    else k.DeleteValue("TapaDelay", false);
                }
            }
            catch (Exception) { }
        }

        // ---------- Acoes ----------
        List<string> AllDests()
        {
            var list = new List<string>();
            foreach (var d in engine.Dests) list.Add(d.Id);
            return list;
        }

        void AddDelay(bool fromHotkey)
        {
            int s = settings.SelectedDelaySec;
            bool now = engine.SetDelay(AllDests(), s);
            if (!now) engine.Notify("info", "Preparando o delay de " + s + " s… entra sozinho em alguns segundos, sem travar a live.");
            else if (fromHotkey) engine.Notify("ok", "Delay de " + s + " s ativado.");
        }

        void RemoveDelay(bool fromHotkey)
        {
            engine.GoLive(AllDests());
            if (fromHotkey) engine.Notify("ok", "Delay removido — ao vivo.");
        }

        void OnHotkey(string action)
        {
            if (action == "add") AddDelay(true);
            else if (action == "remove") RemoveDelay(true);
        }

        static int Int(Dictionary<string, object> o, string k, int def)
        {
            object v;
            if (o.TryGetValue(k, out v) && v != null)
            {
                try { return Convert.ToInt32(v); } catch (Exception) { }
            }
            return def;
        }

        static bool? Bool(Dictionary<string, object> o, string k)
        {
            object v;
            if (o.TryGetValue(k, out v) && v is bool) return (bool)v;
            return null;
        }

        static string Str(Dictionary<string, object> o, string k)
        {
            object v;
            if (o.TryGetValue(k, out v) && v != null) return v.ToString();
            return null;
        }

        object Ok() { return new Dictionary<string, object> { { "ok", true } }; }
        object Err(string msg) { return new Dictionary<string, object> { { "ok", false }, { "error", msg } }; }

        object HandleApi(HttpRequest r)
        {
            if (r.Method == "GET" && r.Path == "/api/state") return BuildState();
            if (r.Method != "POST") return null;
            var b = r.Json();
            switch (r.Path)
            {
                case "/api/select":
                {
                    int s = Int(b, "seconds", 15);
                    if (Array.IndexOf(Settings.Presets, s) < 0) return Err("Tempo inválido.");
                    settings.SelectedDelaySec = s;
                    // a memoria passa a guardar so o necessario pra esse tempo
                    engine.SetRetain(s);
                    SaveSettings();
                    return Ok();
                }
                case "/api/add": AddDelay(false); return Ok();
                case "/api/remove": RemoveDelay(false); return Ok();
                case "/api/platform":
                {
                    string id = Str(b, "id");
                    var p = settings.Platforms.Find(x => x.Id == id);
                    if (p == null) return null;
                    string url = Str(b, "url");
                    if (url != null)
                    {
                        url = url.Trim();
                        if (url.Length > 0 && !url.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("rtmps://", StringComparison.OrdinalIgnoreCase))
                            return Err("O servidor precisa começar com rtmp:// ou rtmps://");
                        p.Url = url;
                    }
                    string key = Str(b, "key");
                    if (!string.IsNullOrEmpty(key)) p.KeyEnc = Settings.Protect(key.Trim());
                    if (Bool(b, "clearKey") == true) p.KeyEnc = "";
                    var en = Bool(b, "enabled"); if (en.HasValue) p.Enabled = en.Value;
                    var ok = Bool(b, "useObsKey"); if (ok.HasValue) p.UseObsKey = ok.Value;
                    string name = Str(b, "name"); if (!string.IsNullOrEmpty(name) && p.Id == "custom") p.Name = name.Trim();
                    SaveSettings();
                    ApplyPlatforms();
                    if (!IsLive) ScanConflicts(); // chave nova: confere se algum plugin ja usa
                    return Ok();
                }
                case "/api/settings":
                {
                    var aup = Bool(b, "autoUpdate");
                    if (aup.HasValue) settings.DisableAutoUpdate = !aup.Value;
                    var au = Bool(b, "autostart");
                    if (au.HasValue) { settings.Autostart = au.Value; SetAutostart(au.Value); }
                    int rp = Int(b, "rtmpPort", settings.RtmpPort), hp = Int(b, "httpPort", settings.HttpPort);
                    bool restart = false;
                    if (rp >= 1024 && rp <= 65535 && rp != settings.RtmpPort) { settings.RtmpPort = rp; restart = true; }
                    if (hp >= 1024 && hp <= 65535 && hp != settings.HttpPort) { settings.HttpPort = hp; restart = true; }
                    SaveSettings();
                    return new Dictionary<string, object> { { "ok", true }, { "restart", restart } };
                }
                case "/api/hotkeys":
                {
                    foreach (var kv in b)
                        if (settings.Hotkeys.ContainsKey(kv.Key)) settings.Hotkeys[kv.Key] = kv.Value == null ? "" : kv.Value.ToString();
                    if (Bool(b, "reset") == true) settings.Hotkeys = Settings.DefaultHotkeys();
                    SaveSettings();
                    ui.Send(delegate { hotkeys.Apply(settings.Hotkeys); }, null);
                    return Ok();
                }
                case "/api/open-panel": ui.Post(delegate { ShowWindow(); }, null); return Ok();
                case "/api/update/check": updater.CheckAsync(); return Ok();
                case "/api/update/apply":
                    if (IsLive) return Err("Termine a live antes de atualizar.");
                    if (updater.Status != "ready") return Err("Nenhuma atualização baixada ainda.");
                    ui.Post(delegate { InstallUpdate(); }, null);
                    return Ok();
                case "/api/obs/configure":
                {
                    if (IsLive) return Err("Termine a live antes de mexer no OBS.");
                    string err;
                    try { err = ObsConfig.Configure(settings.RtmpPort); }
                    catch (Exception ex) { err = "Não deu pra configurar o OBS: " + ex.Message; }
                    obsStatus = ObsConfig.Check(settings.RtmpPort);
                    if (err != null) return Err(err);
                    engine.Notify("ok", "OBS configurado! Se a chave da Twitch já estava no OBS, ela foi mantida.");
                    return Ok();
                }
                case "/api/obs/undo":
                {
                    string err;
                    try { err = ObsConfig.Undo(); }
                    catch (Exception ex) { err = "Não deu pra desfazer: " + ex.Message; }
                    obsStatus = ObsConfig.Check(settings.RtmpPort);
                    if (err != null) return Err(err);
                    engine.Notify("ok", "O OBS voltou a ficar como estava antes.");
                    return Ok();
                }
                case "/api/obs/restore":
                {
                    if (IsLive) return Err("Termine a live primeiro.");
                    string err;
                    try { err = ObsConfig.Restore(true); }
                    catch (Exception ex) { err = "Não deu pra restaurar: " + ex.Message; }
                    obsStatus = ObsConfig.Check(settings.RtmpPort);
                    if (err != null) return Err(err);
                    engine.Notify("ok", "Pronto! O OBS voltou a ficar como era antes do TapaDelay.");
                    return Ok();
                }
                case "/api/tutorial":
                {
                    int step = Int(b, "step", -1);
                    if (step >= 0) settings.TutorialStep = step;
                    var dn = Bool(b, "done"); if (dn.HasValue) settings.TutorialDone = dn.Value;
                    // fim do tutorial: confere os plugins na hora e avisa de novo se tiver conflito
                    if (dn == true && !IsLive) { conflictSig = ""; ScanConflicts(); }
                    if (Bool(b, "reset") == true) { settings.TutorialDone = false; settings.TutorialStep = 0; }
                    SaveSettings();
                    return Ok();
                }
                case "/api/quit": // confirmado no painel ("Fechar mesmo assim")
                    ui.Post(delegate { ExitApp(); }, null);
                    return Ok();
            }
            return null;
        }

        bool TwitchUsesObsKey()
        {
            var p = settings.Platforms.Find(x => x.Id == "twitch");
            return p != null && p.Enabled && p.UseObsKey;
        }

        object BuildState()
        {
            var st = new Dictionary<string, object>();
            st["v"] = Program.Version;
            string inState = engine.Publishing ? "live" : (engine.SessionActive ? "draining" : "waiting");
            double up = engine.SessionActive ? (Engine.Now - engine.SessionStart) / 1000.0 : 0;
            bool stale = engine.Publishing && Engine.Now - engine.LastInputAt > 3000;
            st["input"] = new Dictionary<string, object>
            {
                { "state", inState }, { "stale", stale },
                { "kbps", engine.Publishing ? Math.Round(engine.InKbps) : 0 },
                { "fps", Math.Round(engine.Fps) },
                { "video", engine.VideoCodec },
                { "uptime", Math.Round(up) },
            };
            int pend = engine.PendingSec;
            st["pending"] = new Dictionary<string, object>
            {
                { "sec", pend }, { "readyIn", Math.Round(engine.PendingReadyIn, 1) },
            };
            st["obsServer"] = ObsServer;
            st["dockUrl"] = DockUrl;
            st["selected"] = settings.SelectedDelaySec;
            st["presets"] = Settings.Presets;
            st["autostart"] = settings.Autostart;
            st["rtmpPort"] = settings.RtmpPort;
            st["httpPort"] = settings.HttpPort;
            st["hotkeys"] = settings.Hotkeys;
            st["hotkeyErrors"] = hotkeys != null ? new Dictionary<string, string>(hotkeys.Errors) : new Dictionary<string, string>();
            st["update"] = new Dictionary<string, object>
            {
                { "status", updater.Status }, { "latest", updater.Latest }, { "message", updater.Message },
                { "auto", !settings.DisableAutoUpdate },
            };

            var dests = new List<object>();
            var cf = conflicts;
            lock (engine.Lock)
            {
                foreach (var d in engine.Dests)
                {
                    var p = settings.Platforms.Find(x => x.Id == d.Id);
                    dests.Add(new Dictionary<string, object>
                    {
                        { "id", d.Id }, { "name", d.Name }, { "enabled", d.Enabled }, { "running", d.Running },
                        { "state", d.State }, { "text", d.StateText },
                        { "delay", Math.Round(d.DelayMs / 1000.0, 1) }, { "target", d.TargetMs / 1000 },
                        { "kbps", Math.Round(d.OutKbps) }, { "url", d.Url ?? "" },
                        { "keySet", p != null && !string.IsNullOrEmpty(p.KeyEnc) }, { "useObsKey", d.UseObsKey },
                        { "liveFor", d.State == "live" ? Math.Round((Engine.Now - d.LiveSince) / 1000.0) : 0 },
                        { "conflict", cf.ContainsKey(d.Id) ? cf[d.Id] : "" }, { "hint", d.Hint },
                    });
                }
            }
            st["dests"] = dests;
            var notes = new List<object>();
            long since = Math.Max(0, engine.LastNoticeId - 8);
            foreach (var n in engine.NoticesSince(since))
                notes.Add(new Dictionary<string, object> { { "id", n.Id }, { "kind", n.Kind }, { "text", n.Text } });
            st["notices"] = notes;
            var obs = obsStatus.ToJson();
            var tw = settings.Platforms.Find(x => x.Id == "twitch");
            bool twAppKey = tw != null && tw.Enabled && !tw.UseObsKey;
            obs["keyInApp"] = twAppKey;
            // chave no app: o OBS nao precisa de chave; chave no OBS: tem que parecer da Twitch
            obs["keyOk"] = twAppKey ? !string.IsNullOrEmpty(tw.KeyEnc) : (obsStatus.KeySet && (obsStatus.KeyLooksTwitch || !TwitchUsesObsKey()));
            st["obs"] = obs;
            st["tutorial"] = new Dictionary<string, object> { { "done", settings.TutorialDone }, { "step", settings.TutorialStep } };
            return st;
        }
    }
}
