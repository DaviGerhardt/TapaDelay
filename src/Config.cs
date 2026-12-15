// TapaDelay - by revmpt
// Configuracoes salvas em %APPDATA%\TapaDelay\config.json. Chaves de stream ficam
// criptografadas com a protecao do proprio Windows (DPAPI, so abre no seu usuario).
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace TapaDelay
{
    public class PlatformCfg
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Url { get; set; }
        public string KeyEnc { get; set; }
        public bool Enabled { get; set; }
        public bool UseObsKey { get; set; }
    }

    public class Settings
    {
        public int RtmpPort { get; set; }
        public int HttpPort { get; set; }
        public int MaxDelaySec { get; set; }
        public int SelectedDelaySec { get; set; }
        public bool Autostart { get; set; }
        public bool FirstRunDone { get; set; }
        public bool TutorialDone { get; set; }
        public int TutorialStep { get; set; }
        public bool DisableAutoUpdate { get; set; }
        public List<string> Targets { get; set; }
        public Dictionary<string, string> Hotkeys { get; set; }
        public List<PlatformCfg> Platforms { get; set; }

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TapaDelay"); }
        }
        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        public static Settings Defaults()
        {
            var s = new Settings
            {
                RtmpPort = 1935,
                HttpPort = 4777,
                MaxDelaySec = 180,
                SelectedDelaySec = 15,
                Targets = new List<string> { "twitch", "kick", "youtube", "custom" },
                Hotkeys = DefaultHotkeys(),
                Platforms = new List<PlatformCfg>
                {
                    new PlatformCfg { Id = "twitch", Name = "Twitch", Url = "rtmp://live.twitch.tv/app", Enabled = true, UseObsKey = true },
                    new PlatformCfg { Id = "kick", Name = "Kick", Url = "", Enabled = false },
                    new PlatformCfg { Id = "youtube", Name = "YouTube", Url = "rtmp://a.rtmp.youtube.com/live2", Enabled = false },
                    new PlatformCfg { Id = "custom", Name = "Personalizado", Url = "", Enabled = false },
                }
            };
            return s;
        }

        public static readonly int[] Presets = { 15, 30, 45, 60 };

        public static Dictionary<string, string> DefaultHotkeys()
        {
            return new Dictionary<string, string>
            {
                { "add", "Ctrl+Alt+D" },
                { "remove", "Ctrl+Alt+L" },
            };
        }

        public static Settings Load()
        {
            var d = Defaults();
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (s != null)
                    {
                        if (s.RtmpPort <= 0) s.RtmpPort = d.RtmpPort;
                        if (s.HttpPort <= 0) s.HttpPort = d.HttpPort;
                        if (s.MaxDelaySec < 10) s.MaxDelaySec = d.MaxDelaySec;
                        if (s.Targets == null) s.Targets = d.Targets;
                        if (s.Hotkeys == null) s.Hotkeys = d.Hotkeys;
                        // so os atalhos que existem hoje (versoes antigas tinham outros)
                        var hk = DefaultHotkeys();
                        string v;
                        if (s.Hotkeys.TryGetValue("add", out v)) hk["add"] = v;
                        if (s.Hotkeys.TryGetValue("remove", out v)) hk["remove"] = v;
                        else if (s.Hotkeys.TryGetValue("live", out v)) hk["remove"] = v;
                        s.Hotkeys = hk;
                        if (Array.IndexOf(Presets, s.SelectedDelaySec) < 0) s.SelectedDelaySec = 15;
                        if (s.Platforms == null) s.Platforms = d.Platforms;
                        foreach (var p in d.Platforms)
                            if (s.Platforms.Find(x => x.Id == p.Id) == null) s.Platforms.Add(p);
                        return s;
                    }
                }
            }
            catch (Exception) { }
            return d;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), Encoding.UTF8);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception) { }
        }

        static readonly byte[] entropy = Encoding.UTF8.GetBytes("TapaDelay.by.revmpt");

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var b = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(b);
        }

        public static string Unprotect(string enc)
        {
            if (string.IsNullOrEmpty(enc)) return "";
            try
            {
                var b = ProtectedData.Unprotect(Convert.FromBase64String(enc), entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(b);
            }
            catch (Exception) { return ""; }
        }
    }
}
