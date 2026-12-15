// TapaDelay - by revmpt
// Uma plataforma de saida (Twitch, Kick, YouTube...). Cada uma tem sua conexao,
// seu cursor no buffer e seu proprio delay.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace TapaDelay
{
    class Destination
    {
        public string Id, Name, Url, Key;
        public bool UseObsKey, Enabled;

        readonly Engine eng;
        public Destination(Engine eng) { this.eng = eng; }

        // estado visivel
        public volatile bool Running;
        public volatile string State = "off";
        public volatile string StateText = "Desligado";
        public long LiveSince;
        public double OutKbps;
        long statBytes, statAt;

        // estado do cursor (mexer so com eng.Lock)
        public long Cursor;
        public long DelayMs;
        public long TargetMs;
        long pendingMs = -1;

        bool needJump = true;
        bool reoffset = true, sendCfg = true, sendMeta = true;
        public bool Drained;


        long outOffset, lastOut = -33, lastV, lastA;

        Thread th;
        volatile RtmpConn conn;
        volatile bool stopReq;
        volatile bool dead;
        volatile string deadMsg;
        readonly ManualResetEvent stopEvent = new ManualResetEvent(false);

        public void ResetForSession()
        {
            Cursor = 0; DelayMs = 0; TargetMs = 0; pendingMs = -1;
            needJump = true; Drained = false;
        }

        public void RequestDelay(long ms)
        {
            TargetMs = ms;
            pendingMs = ms;

        }

        public void Start()
        {
            lock (this)
            {
                if (Running) return;
                stopReq = false;
                stopEvent.Reset();
                Running = true;
                Drained = false;
                th = new Thread(Run) { IsBackground = true, Name = "dest-" + Id };
                th.Start();
            }
        }

        public void Stop()
        {
            stopReq = true;
            stopEvent.Set();
            var c = conn;
            if (c != null) c.Dispose();
        }

        void SetState(string s, string text)
        {
            State = s; StateText = text;
        }

        public void UpdateStats()
        {
            var c = conn;
            long now = Engine.Now;
            long b = c != null ? c.BytesOut : 0;
            if (statAt > 0 && now > statAt && b >= statBytes) OutKbps = (b - statBytes) * 8.0 / (now - statAt);
            else OutKbps = 0;
            statBytes = b; statAt = now;
        }

        void Run()
        {
            int backoff = 2000;
            try
            {
                while (!stopReq)
                {
                    string key = UseObsKey ? eng.ObsKey : Key;
                    if (string.IsNullOrEmpty(Url)) { SetState("error", "Falta o servidor (configure em Plataformas)"); return; }
                    if (string.IsNullOrEmpty(key))
                    {
                        SetState("error", UseObsKey ? "Falta a chave: coloque a chave da Twitch no OBS" : "Falta a chave da stream (configure em Plataformas)");
                        return;
                    }
                    SetState("connecting", "Conectando…");
                    try
                    {
                        var c = RtmpConn.ConnectPublish(Url, key, 10000);
                        conn = c;
                        if (stopReq) break;
                        dead = false;
                        c.StartBackgroundReader(ex => { dead = true; deadMsg = ex.Message; });
                        lock (eng.Lock)
                        {
                            needJump = true; sendCfg = true; sendMeta = true; reoffset = true;
                            lastOut = -33; lastV = 0; lastA = 0;
                        }
                        LiveSince = Engine.Now;
                        SetState("live", "Ao vivo");
                        backoff = 2000;
                        Pump(c);
                        if (Drained)
                        {
                            try
                            {
                                c.SendCommand(0, "FCUnpublish", 6.0, null, key);
                                c.SendCommand(0, "deleteStream", 7.0, null, (double)c.PublishStreamId);
                                Thread.Sleep(300);
                            }
                            catch (Exception) { }
                            SetState("off", "Live encerrada");
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (stopReq) break;
                        if (!eng.SessionActive) { SetState("off", "Desligado"); return; }
                        SetState("error", "Conexão caiu: " + Simplify(ex) + " — tentando de novo");
                        eng.Notify("error", Name + ": conexão caiu (" + Simplify(ex) + "). Reconectando…");
                        stopEvent.WaitOne(backoff);
                        backoff = Math.Min(backoff * 2, 15000);
                    }
                    finally
                    {
                        var c = conn; conn = null;
                        if (c != null) c.Dispose();
                    }
                }
                SetState("off", "Desligado");
            }
            finally
            {
                OutKbps = 0;
                Running = false;
                eng.CheckSessionEnd();
            }
        }

        static string Simplify(Exception ex)
        {
            string m = ex.Message ?? "erro";
            if (ex is System.Net.Sockets.SocketException || ex.InnerException is System.Net.Sockets.SocketException) m = "sem resposta do servidor";
            if (m.Length > 90) m = m.Substring(0, 90) + "…";
            return m;
        }

        void Pump(RtmpConn c)
        {
            var batch = new List<Tag>(512);
            uint sid = c.PublishStreamId;
            while (!stopReq)
            {
                if (dead) throw new IOException(deadMsg ?? "conexão encerrada pelo servidor");
                ConfigSet cfg = null;
                bool finished = false, wantMeta = false;
                batch.Clear();
                lock (eng.Lock)
                {
                    long now = Engine.Now;
                    if (needJump) DoJump(TargetMs > 0 ? Math.Max(DelayMs, 0) : 0, true);
                    if (!needJump && pendingMs >= 0) { DoJump(pendingMs, false); pendingMs = -1; }

                    if (!needJump)
                    {
                        int i = eng.IndexOfSeq(Cursor);
                        if (i < 0 && eng.Count > 0 && Cursor < eng.FirstSeq)
                        {
                            DoJump(0, false); // ficou pra tras demais (rede lenta): pula pro ao vivo
                            i = eng.IndexOfSeq(Cursor);
                        }
                        if (i >= 0)
                        {
                            while (i < eng.Count && batch.Count < 512)
                            {
                                var t = eng.At(i);
                                if (t.Arrival + DelayMs > now) break;
                                batch.Add(t);
                                i++;
                            }
                            if (batch.Count > 0) Cursor = batch[batch.Count - 1].Seq + 1;
                        }
                    }
                    if (batch.Count > 0 && sendCfg) { cfg = batch[0].Cfg; sendCfg = false; }
                    if (batch.Count > 0 && sendMeta) { wantMeta = true; sendMeta = false; }
                    if (!eng.Publishing && Cursor >= eng.NextSeq) finished = true;
                    if (eng.Publishing) Drained = false;
                }

                if (batch.Count == 0)
                {
                    if (finished)
                    {
                        Drained = true;
                        return;
                    }
                    if (!eng.Publishing) SetState("live", "Terminando — o delay está escoando");
                    else if (State == "live" && StateText != "Ao vivo") SetState("live", "Ao vivo");
                    stopEvent.WaitOne(4);
                    continue;
                }

                for (int k = 0; k < batch.Count; k++)
                {
                    var t = batch[k];
                    if (reoffset)
                    {
                        outOffset = (lastOut + 33) - t.Ts;
                        reoffset = false;
                        long cts = Math.Max(0, t.Ts + outOffset);
                        if (wantMeta)
                        {
                            var meta = eng.CurrentConfig.Meta;
                            if (meta != null) c.Send(5, RtmpConn.MsgData, sid, cts, meta);
                            wantMeta = false;
                        }
                        if (cfg != null)
                        {
                            if (cfg.Video != null) c.Send(6, RtmpConn.MsgVideo, sid, cts, cfg.Video);
                            if (cfg.Audio != null) c.Send(4, RtmpConn.MsgAudio, sid, cts, cfg.Audio);
                            cfg = null;
                        }
                    }
                    long o = t.Ts + outOffset;
                    if (o < 0) o = 0;
                    int csid;
                    if (t.Type == RtmpConn.MsgVideo) { if (o < lastV) o = lastV; lastV = o; csid = 6; }
                    else if (t.Type == RtmpConn.MsgAudio) { if (o < lastA) o = lastA; lastA = o; csid = 4; }
                    else { if (o < lastOut) o = lastOut; csid = 5; }
                    if (o > lastOut) lastOut = o;
                    c.Send(csid, t.Type, sid, o, t.Data);
                }
                c.Flush();
            }
        }

        /// Reposiciona o cursor num quadro-chave. Chamar com eng.Lock.
        void DoJump(long ms, bool initial)
        {
            long now = Engine.Now;
            if (ms <= 0)
            {
                int k = eng.KeyframeAtOrBefore(now);
                if (k < 0) { needJump = true; return; } // ainda nao chegou quadro-chave
                var kt = eng.At(k);
                DelayMs = 0;
                TargetMs = 0;
                if (!initial && !needJump && kt.Seq <= Cursor) { needJump = false; return; } // ja esta no trecho mais novo
                Cursor = kt.Seq;
            }
            else
            {
                int k = eng.KeyframeAtOrBefore(now - ms);
                bool shortBuf = false;
                if (k < 0) { k = eng.FirstKeyframe(); shortBuf = true; }
                if (k < 0) { needJump = true; return; }
                var kt = eng.At(k);
                Cursor = kt.Seq;
                DelayMs = Math.Max(0, now - kt.Arrival);
                TargetMs = ms;
                if (shortBuf && DelayMs < ms - 1500)
                    eng.Notify("warn", Name + ": a live só tinha " + (DelayMs / 1000) + " s gravados — o delay ficou em " + (DelayMs / 1000) + " s.");
            }
            needJump = false;
            reoffset = true;
            sendCfg = true;
        }
    }
}
