// TapaDelay - by revmpt
// Motor do delay: guarda os pacotes ja codificados do OBS na memoria (sem reencodar)
// e entrega cada plataforma no seu proprio atraso. Entrar no delay = voltar ate um
// quadro-chave (sem congelar). Sair = pular pro quadro-chave mais recente.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace TapaDelay
{
    class ConfigSet
    {
        public byte[] Video, Audio, Meta;
        public ConfigSet Clone() { return new ConfigSet { Video = Video, Audio = Audio, Meta = Meta }; }
    }

    class Tag
    {
        public long Seq;
        public long Ts;        // timestamp de entrada (continuo entre reconexoes do OBS)
        public long Arrival;   // ms do relogio do app em que chegou
        public byte Type;
        public bool Key;
        public bool Config;
        public byte[] Data;
        public ConfigSet Cfg;
    }

    class Notice
    {
        public long Id;
        public string Kind; // info | ok | warn | error
        public string Text;
    }

    class Engine : IIngestSink
    {
        static readonly Stopwatch clock = Stopwatch.StartNew();
        public static long Now { get { return clock.ElapsedMilliseconds; } }

        public readonly object Lock = new object();
        readonly List<Tag> tags = new List<Tag>();
        long nextSeq = 1;
        long totalBytes;
        ConfigSet cfg = new ConfigSet();

        // estado da entrada (OBS)
        public bool Publishing { get; private set; }
        public bool SessionActive { get; private set; } // live em andamento (inclui o "escoamento" final)
        public string ObsKey { get; private set; }
        public long SessionStart { get; private set; }
        public long LastInputAt { get; private set; }
        long lastInTs = -1, inOffset, sessionFirstTs = -1;
        public string VideoCodec = "", AudioCodec = "";
        long bytesInWindow; long windowStart; public double InKbps;
        double fpsCount; public double Fps;

        public const int MaxDelaySec = 60;
        // quanto da live fica guardado: o delay escolhido + uma folga pequena (economiza RAM)
        public volatile int RetainSec = 18;
        int pendingSec;
        List<string> pendingIds;
        public readonly List<Destination> Dests = new List<Destination>();
        public readonly AutoResetEvent DataEvent = new AutoResetEvent(false);

        readonly List<Notice> notices = new List<Notice>();
        long noticeSeq;

        public event Action PublishStarted;

        // ---------- Avisos pro painel ----------
        public void Notify(string kind, string text)
        {
            lock (notices)
            {
                notices.Add(new Notice { Id = ++noticeSeq, Kind = kind, Text = text });
                if (notices.Count > 30) notices.RemoveAt(0);
            }
        }

        public List<Notice> NoticesSince(long id)
        {
            lock (notices) return notices.FindAll(n => n.Id > id);
        }

        public long LastNoticeId { get { lock (notices) return noticeSeq; } }

        // ---------- Entrada ----------
        public bool OnPublishStart(string key)
        {
            List<Destination> toStart = new List<Destination>();
            lock (Lock)
            {
                bool resume = SessionActive; // OBS caiu e voltou durante a live: continua sem cortar
                Publishing = true;
                ObsKey = key;
                sessionFirstTs = -1;
                if (!resume)
                {
                    tags.Clear();
                    totalBytes = 0;
                    cfg = new ConfigSet();
                    lastInTs = -1;
                    SessionActive = true;
                    SessionStart = Now;
                    foreach (var d in Dests) d.ResetForSession();
                }
                LastInputAt = Now;
                windowStart = Now; bytesInWindow = 0;
                foreach (var d in Dests) if (d.Enabled && !d.Running) toStart.Add(d);
            }
            foreach (var d in toStart) d.Start();
            Notify("ok", "OBS conectado. A live está passando pelo TapaDelay.");
            var h = PublishStarted; if (h != null) h();
            return true;
        }

        public void OnPublishEnd()
        {
            lock (Lock)
            {
                Publishing = false;
            }
            DataEvent.Set();
            Notify("info", "O OBS parou de enviar. O que ainda está no delay vai terminar de ir ao ar.");
            CheckSessionEnd(); // se nenhuma plataforma estava no ar, encerra na hora
        }

        public void OnMedia(byte type, long ts, byte[] data)
        {
            var t = new Tag { Type = type, Data = data, Arrival = Now };
            if (type == RtmpConn.MsgVideo) ClassifyVideo(t);
            else if (type == RtmpConn.MsgAudio) ClassifyAudio(t);
            else if (type == RtmpConn.MsgData)
            {
                if (IsMetadata(data))
                {
                    lock (Lock) { cfg = cfg.Clone(); cfg.Meta = data; }
                    return; // metadados vao no inicio de cada conexao
                }
            }

            lock (Lock)
            {
                if (sessionFirstTs < 0)
                {
                    sessionFirstTs = ts;
                    inOffset = lastInTs >= 0 ? (lastInTs + 33 - ts) : -ts;
                }
                long abs = ts + inOffset;
                if (abs < lastInTs - 5000) abs = lastInTs; // salto absurdo pra tras: segura
                t.Ts = abs;
                if (abs > lastInTs) lastInTs = abs;

                if (t.Config)
                {
                    cfg = cfg.Clone();
                    if (type == RtmpConn.MsgVideo) cfg.Video = data; else cfg.Audio = data;
                }
                t.Cfg = cfg;
                t.Seq = nextSeq++;
                tags.Add(t);
                totalBytes += data.Length;
                bytesInWindow += data.Length;
                if (type == RtmpConn.MsgVideo && !t.Config) fpsCount++;
                LastInputAt = t.Arrival;
                long el = t.Arrival - windowStart;
                if (el >= 1000)
                {
                    InKbps = bytesInWindow * 8.0 / el;
                    Fps = fpsCount * 1000.0 / el;
                    bytesInWindow = 0; fpsCount = 0; windowStart = t.Arrival;
                }
                if ((t.Seq & 63) == 0) Evict();
                if (pendingSec > 0 && (t.Seq & 15) == 0 && BufferSecondsLocked() >= pendingSec + 0.3)
                {
                    int s = pendingSec; var ids = pendingIds;
                    pendingSec = 0; pendingIds = null;
                    foreach (var d in Dests) if (Contains(ids, d.Id)) d.RequestDelay(s * 1000);
                    Notify("ok", "Delay de " + s + " s ativado.");
                }
            }
            DataEvent.Set();
        }

        static bool IsMetadata(byte[] d)
        {
            int n = Math.Min(d.Length, 40);
            string s = Encoding.ASCII.GetString(d, 0, n);
            return s.Contains("onMetaData");
        }

        void ClassifyVideo(Tag t)
        {
            var d = t.Data;
            if (d.Length < 2) return;
            byte b0 = d[0];
            if ((b0 & 0x80) != 0)
            {
                // Enhanced RTMP (HEVC / AV1 / multitrack)
                int frameType = (b0 >> 4) & 7;
                int pkt = b0 & 0x0F;
                if (pkt == 0) t.Config = true;
                else t.Key = frameType == 1 && (pkt == 1 || pkt == 3 || pkt == 6);
                if (d.Length >= 5 && VideoCodec.Length == 0) VideoCodec = Encoding.ASCII.GetString(d, 1, 4).ToUpperInvariant();
            }
            else
            {
                int frameType = b0 >> 4;
                int codec = b0 & 0x0F;
                if (codec == 7 || codec == 12)
                {
                    if (d[1] == 0) t.Config = true;
                    else t.Key = frameType == 1 && d[1] == 1;
                    if (VideoCodec.Length == 0) VideoCodec = codec == 7 ? "H.264" : "HEVC";
                }
                else t.Key = frameType == 1;
            }
        }

        void ClassifyAudio(Tag t)
        {
            var d = t.Data;
            if (d.Length < 2) return;
            int fmt = d[0] >> 4;
            if (fmt == 10) { if (d[1] == 0) t.Config = true; if (AudioCodec.Length == 0) AudioCodec = "AAC"; }
            else if (fmt == 9) { if ((d[0] & 0x0F) == 0) t.Config = true; if (AudioCodec.Length == 0) AudioCodec = "Opus/ex"; }
        }

        void Evict()
        {
            long now = Now;
            long cutoff = now - (RetainSec * 1000L + 1000);
            int idx = 0;
            while (idx < tags.Count && tags[idx].Arrival < cutoff) idx++;
            // nunca apaga o que uma plataforma ainda vai enviar
            foreach (var d in Dests)
            {
                if (!d.Running || d.Cursor <= 0) continue;
                int ci = IndexOfSeq(d.Cursor);
                if (ci >= 0 && ci < idx) idx = ci;
            }
            // trava de seguranca: no maximo ~2,5 GB na memoria
            const long cap = 2500L * 1024 * 1024;
            if (totalBytes > cap)
            {
                long over = totalBytes - cap, acc = 0;
                int j = 0;
                while (j < tags.Count - 1 && acc < over) { acc += tags[j].Data.Length; j++; }
                if (j > idx) idx = j;
            }
            // comeca sempre num quadro-chave
            while (idx > 0 && !tags[Math.Min(idx, tags.Count - 1)].Key) idx--;
            if (idx > 0)
            {
                for (int i = 0; i < idx; i++) totalBytes -= tags[i].Data.Length;
                tags.RemoveRange(0, idx);
            }
        }

        // ---------- Busca no buffer (chamar com Lock) ----------
        public long FirstSeq { get { return tags.Count > 0 ? tags[0].Seq : nextSeq; } }
        public long NextSeq { get { return nextSeq; } }

        public int IndexOfSeq(long seq)
        {
            if (tags.Count == 0) return -1;
            long i = seq - tags[0].Seq;
            if (i < 0 || i >= tags.Count) return -1;
            return (int)i;
        }

        public Tag At(int index) { return tags[index]; }
        public int Count { get { return tags.Count; } }

        /// Quadro-chave mais recente que chegou ate 'arrivalLimit'. -1 se nao houver.
        public int KeyframeAtOrBefore(long arrivalLimit)
        {
            for (int i = tags.Count - 1; i >= 0; i--)
            {
                var t = tags[i];
                if (t.Key && t.Arrival <= arrivalLimit) return i;
            }
            return -1;
        }

        public int FirstKeyframe()
        {
            for (int i = 0; i < tags.Count; i++) if (tags[i].Key) return i;
            return -1;
        }

        double BufferSecondsLocked()
        {
            if (tags.Count == 0) return 0;
            int k = FirstKeyframe();
            if (k < 0) return 0;
            return (Now - tags[k].Arrival) / 1000.0;
        }

        public double BufferSeconds { get { lock (Lock) return BufferSecondsLocked(); } }

        public int PendingSec { get { lock (Lock) return pendingSec; } }
        /// Quanto guardar: o maior entre o tempo escolhido, o delay sendo preparado
        /// e o delay que ja esta no ar (+3 s). Escolher um tempo menor nunca corta
        /// a memoria que outro delay ainda precisa.
        public void SetRetain(int selectedSec)
        {
            lock (Lock)
            {
                long need = Math.Max(selectedSec, pendingSec) * 1000L;
                foreach (var d in Dests) need = Math.Max(need, Math.Max((long)d.TargetMs, (long)d.DelayMs));
                RetainSec = (int)((need + 999) / 1000) + 3;
            }
        }

        /// Segundos que faltam pra memoria ter o delay pedido.
        public double PendingReadyIn
        {
            get { lock (Lock) return pendingSec > 0 ? Math.Max(0, pendingSec + 0.3 - BufferSecondsLocked()) : 0; }
        }

        public long BufferBytes { get { lock (Lock) return totalBytes; } }

        public ConfigSet CurrentConfig { get { lock (Lock) return cfg; } }

        /// Chamado quando o escoamento final termina em todas as plataformas.
        public void CheckSessionEnd()
        {
            bool end = false;
            lock (Lock)
            {
                if (!SessionActive || Publishing) return;
                end = true;
                foreach (var d in Dests) if (d.Running && !d.Drained) end = false;
                if (end) SessionActive = false;
            }
            if (end) Notify("info", "Live encerrada em todas as plataformas.");
        }

        /// Encerra agora, descartando o que estava no delay.
        public void EndNow()
        {
            List<Destination> ds;
            lock (Lock)
            {
                ds = new List<Destination>(Dests);
                SessionActive = Publishing; // se o OBS ainda manda, a sessao continua
            }
            foreach (var d in ds) d.Stop();
        }

        // ---------- Comandos do painel / atalhos ----------
        /// Liga (ou troca) o delay. Se a memoria ainda nao tem esse tempo gravado,
        /// espera encher e aplica sozinho - a live nunca congela.
        /// Devolve true se aplicou na hora.
        public bool SetDelay(List<string> ids, int seconds)
        {
            seconds = Math.Max(0, Math.Min(seconds, MaxDelaySec));
            if (seconds == 0) { GoLive(ids); return true; }
            lock (Lock)
            {
                if (RetainSec < seconds + 3) RetainSec = seconds + 3;
                if (Publishing && BufferSecondsLocked() < seconds + 0.3)
                {
                    pendingSec = seconds;
                    pendingIds = ids;
                    return false;
                }
                pendingSec = 0; pendingIds = null;
                foreach (var d in Dests)
                {
                    if (!Contains(ids, d.Id)) continue;
                    d.RequestDelay(seconds * 1000);
                }
            }
            return true;
        }

        public void GoLive(List<string> ids)
        {
            lock (Lock)
            {
                pendingSec = 0; pendingIds = null;
                foreach (var d in Dests) if (Contains(ids, d.Id)) d.RequestDelay(0);
            }
        }

        static bool Contains(List<string> ids, string id)
        {
            foreach (var s in ids) if (s == id) return true;
            return false;
        }
    }
}
