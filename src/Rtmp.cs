// TapaDelay - by revmpt
// Conexao RTMP de baixo nivel: handshake, leitura/escrita de chunks e cliente de publicacao.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;

namespace TapaDelay
{
    class RtmpMessage
    {
        public byte Type;
        public uint StreamId;
        public long Timestamp;
        public byte[] Data;
        public int Csid;
    }

    class RtmpConn : IDisposable
    {
        public const byte MsgSetChunkSize = 1, MsgAbort = 2, MsgAck = 3, MsgUserControl = 4,
            MsgWindowAck = 5, MsgPeerBw = 6, MsgAudio = 8, MsgVideo = 9, MsgDataAmf3 = 15,
            MsgCmdAmf3 = 17, MsgData = 18, MsgCmd = 20;

        readonly TcpClient tcp;
        readonly Stream raw;
        readonly BufferedStream input;
        readonly object writeLock = new object();

        int inChunkSize = 128;
        int outChunkSize = 128;
        long bytesIn;
        long lastAckSent;
        long ackWindow = 2500000;
        public long BytesOut;

        class InState
        {
            public long Ts;
            public uint Delta;
            public int Len;
            public byte Type;
            public uint StreamId;
            public byte[] Buf;
            public int Got;
            public bool Ext;
        }

        readonly Dictionary<int, InState> states = new Dictionary<int, InState>();

        public RtmpConn(TcpClient tcp, Stream stream)
        {
            this.tcp = tcp;
            raw = stream;
            input = new BufferedStream(stream, 65536);
        }

        public static RtmpConn Accept(TcpClient tcp)
        {
            tcp.NoDelay = true;
            tcp.ReceiveBufferSize = 1 << 20;
            return new RtmpConn(tcp, tcp.GetStream());
        }

        // ---------- Handshake ----------
        public void ServerHandshake()
        {
            byte[] c0c1 = ReadExact(1537);
            if (c0c1[0] != 3) throw new IOException("Versao RTMP nao suportada");
            var s = new byte[1 + 1536 + 1536];
            s[0] = 3;
            FillRandom(s, 1 + 8, 1536 - 8); // S1: tempo 0, versao 0 (handshake simples)
            Array.Copy(c0c1, 1, s, 1537, 1536); // S2 = eco do C1
            WriteRaw(s);
            ReadExact(1536); // C2
        }

        public void ClientHandshake()
        {
            var c = new byte[1537];
            c[0] = 3;
            FillRandom(c, 1 + 8, 1536 - 8);
            WriteRaw(c);
            byte[] s0s1 = ReadExact(1537);
            if (s0s1[0] != 3) throw new IOException("Servidor respondeu com versao RTMP invalida");
            var c2 = new byte[1536];
            Array.Copy(s0s1, 1, c2, 0, 1536);
            WriteRaw(c2);
            ReadExact(1536); // S2
        }

        static readonly Random rnd = new Random();
        static void FillRandom(byte[] b, int off, int len)
        {
            var t = new byte[len];
            lock (rnd) rnd.NextBytes(t);
            Array.Copy(t, 0, b, off, len);
        }

        void WriteRaw(byte[] b)
        {
            lock (writeLock) { raw.Write(b, 0, b.Length); raw.Flush(); }
        }

        byte[] ReadExact(int n)
        {
            var b = new byte[n];
            ReadInto(b, 0, n);
            return b;
        }

        void ReadInto(byte[] b, int off, int n)
        {
            while (n > 0)
            {
                int r = input.Read(b, off, n);
                if (r <= 0) throw new EndOfStreamException("Conexao encerrada");
                off += r; n -= r; bytesIn += r;
            }
        }

        int ReadByte()
        {
            int r = input.ReadByte();
            if (r < 0) throw new EndOfStreamException("Conexao encerrada");
            bytesIn++;
            return r;
        }

        // ---------- Leitura ----------
        /// Le a proxima mensagem completa. Mensagens de controle sao tratadas aqui
        /// e tambem devolvidas (quem chama pode ignorar).
        public RtmpMessage ReadMessage()
        {
            var hdr = new byte[11];
            while (true)
            {
                int b0 = ReadByte();
                int fmt = b0 >> 6;
                int csid = b0 & 0x3F;
                if (csid == 0) csid = 64 + ReadByte();
                else if (csid == 1) { int a = ReadByte(); int b = ReadByte(); csid = 64 + a + b * 256; }

                InState st;
                if (!states.TryGetValue(csid, out st)) { st = new InState(); states[csid] = st; }

                bool newMsg = st.Buf == null || st.Got >= st.Len;
                uint tsField = 0;
                if (fmt <= 2)
                {
                    int hl = fmt == 0 ? 11 : (fmt == 1 ? 7 : 3);
                    ReadInto(hdr, 0, hl);
                    tsField = (uint)((hdr[0] << 16) | (hdr[1] << 8) | hdr[2]);
                    if (fmt <= 1)
                    {
                        st.Len = (hdr[3] << 16) | (hdr[4] << 8) | hdr[5];
                        st.Type = hdr[6];
                    }
                    if (fmt == 0) st.StreamId = (uint)(hdr[7] | (hdr[8] << 8) | (hdr[9] << 16) | (hdr[10] << 24));
                    st.Ext = tsField == 0xFFFFFF;
                    if (st.Ext)
                    {
                        var e = ReadExact(4);
                        tsField = (uint)((e[0] << 24) | (e[1] << 16) | (e[2] << 8) | e[3]);
                    }
                    if (fmt == 0) { st.Ts = tsField; st.Delta = tsField; }
                    else { st.Delta = tsField; st.Ts += tsField; }
                    newMsg = true;
                }
                else
                {
                    if (st.Ext) ReadExact(4); // fmt3 repete o timestamp estendido
                    if (newMsg) st.Ts += st.Delta;
                }

                if (newMsg)
                {
                    if (st.Len < 0 || st.Len > 64 * 1024 * 1024) throw new InvalidDataException("Mensagem RTMP invalida");
                    st.Buf = new byte[st.Len];
                    st.Got = 0;
                }

                int take = Math.Min(inChunkSize, st.Len - st.Got);
                ReadInto(st.Buf, st.Got, take);
                st.Got += take;

                MaybeAck();

                if (st.Got < st.Len) continue;

                var msg = new RtmpMessage { Type = st.Type, StreamId = st.StreamId, Timestamp = st.Ts, Data = st.Buf, Csid = csid };
                st.Buf = null;
                HandleControl(msg);
                return msg;
            }
        }

        void HandleControl(RtmpMessage m)
        {
            var d = m.Data;
            switch (m.Type)
            {
                case MsgSetChunkSize:
                    if (d.Length >= 4) inChunkSize = Math.Max(1, ((d[0] & 0x7F) << 24) | (d[1] << 16) | (d[2] << 8) | d[3]);
                    break;
                case MsgWindowAck:
                    if (d.Length >= 4) ackWindow = Math.Max(1024, (uint)((d[0] << 24) | (d[1] << 16) | (d[2] << 8) | d[3]));
                    break;
                case MsgUserControl:
                    if (d.Length >= 6 && d[0] == 0 && d[1] == 6) // ping -> pong
                    {
                        var pong = new byte[6];
                        pong[1] = 7;
                        Array.Copy(d, 2, pong, 2, 4);
                        Send(2, MsgUserControl, 0, 0, pong);
                    }
                    break;
            }
        }

        void MaybeAck()
        {
            if (bytesIn - lastAckSent >= ackWindow)
            {
                lastAckSent = bytesIn;
                Send(2, MsgAck, 0, 0, U32((uint)bytesIn));
            }
        }

        // ---------- Escrita ----------
        public void Send(int csid, byte type, uint streamId, long ts, byte[] data)
        {
            Send(csid, type, streamId, ts, data, 0, data.Length);
        }

        public void Send(int csid, byte type, uint streamId, long tsLong, byte[] data, int off, int len)
        {
            uint ts = (uint)(tsLong & 0xFFFFFFFF);
            bool ext = ts >= 0xFFFFFF;
            int chunks = Math.Max(1, (len + outChunkSize - 1) / outChunkSize);
            var buf = new byte[12 + (ext ? 4 : 0) + len + (chunks - 1) * (1 + (ext ? 4 : 0))];
            int p = 0;
            buf[p++] = (byte)(csid & 0x3F);
            uint tf = ext ? 0xFFFFFF : ts;
            buf[p++] = (byte)(tf >> 16); buf[p++] = (byte)(tf >> 8); buf[p++] = (byte)tf;
            buf[p++] = (byte)(len >> 16); buf[p++] = (byte)(len >> 8); buf[p++] = (byte)len;
            buf[p++] = type;
            buf[p++] = (byte)streamId; buf[p++] = (byte)(streamId >> 8); buf[p++] = (byte)(streamId >> 16); buf[p++] = (byte)(streamId >> 24);
            if (ext) { buf[p++] = (byte)(ts >> 24); buf[p++] = (byte)(ts >> 16); buf[p++] = (byte)(ts >> 8); buf[p++] = (byte)ts; }
            int sent = 0;
            while (true)
            {
                int n = Math.Min(outChunkSize, len - sent);
                Buffer.BlockCopy(data, off + sent, buf, p, n);
                p += n; sent += n;
                if (sent >= len) break;
                buf[p++] = (byte)(0xC0 | (csid & 0x3F));
                if (ext) { buf[p++] = (byte)(ts >> 24); buf[p++] = (byte)(ts >> 16); buf[p++] = (byte)(ts >> 8); buf[p++] = (byte)ts; }
            }
            lock (writeLock)
            {
                raw.Write(buf, 0, p);
                BytesOut += p;
            }
        }

        public void Flush() { lock (writeLock) raw.Flush(); }

        public void SetOutChunkSize(int size)
        {
            Send(2, MsgSetChunkSize, 0, 0, U32((uint)size));
            outChunkSize = size;
        }

        public void SendCommand(uint streamId, params object[] values)
        {
            Send(3, MsgCmd, streamId, 0, Amf.Encode(values));
            Flush();
        }

        public static byte[] U32(uint v)
        {
            return new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        }

        public void Dispose()
        {
            try { raw.Close(); } catch (Exception) { }
            try { tcp.Close(); } catch (Exception) { }
        }

        // ---------- Cliente (publicar numa plataforma) ----------
        public uint PublishStreamId;

        /// Conecta e publica. url = rtmp(s)://host[:porta]/app[/...]  key = chave da stream.
        public static RtmpConn ConnectPublish(string url, string key, int timeoutMs)
        {
            Uri u;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out u)) throw new IOException("Endereco do servidor invalido");
            string scheme = u.Scheme.ToLowerInvariant();
            bool tls = scheme == "rtmps";
            if (scheme != "rtmp" && !tls) throw new IOException("O servidor precisa comecar com rtmp:// ou rtmps://");
            int port = u.IsDefaultPort || u.Port <= 0 ? (tls ? 443 : 1935) : u.Port;
            string app = u.AbsolutePath.Trim('/');
            if (u.Query.Length > 0) app += u.Query;
            string tcUrl = url.Trim().TrimEnd('/');

            TcpClient tcp;
            Stream s;
            try { s = Open(u.Host, port, tls, true, timeoutMs, out tcp); }
            catch (Exception ex)
            {
                // Windows 10 nao tem TLS 1.3 e as vezes recusa o pedido inteiro: tenta so com TLS 1.2
                if (!tls || ex is TimeoutException || ex is SocketException || ex.InnerException is SocketException) throw;
                s = Open(u.Host, port, true, false, timeoutMs, out tcp);
            }
            var c = new RtmpConn(tcp, s);
            try
            {
                c.ClientHandshake();
                c.SetOutChunkSize(4096);
                c.SendCommand(0, "connect", 1.0, Amf.Obj(
                    "app", app,
                    "type", "nonprivate",
                    "flashVer", "FMLE/3.0 (compatible; FMSc/1.0)",
                    "swfUrl", tcUrl,
                    "tcUrl", tcUrl));
                c.WaitResult(1.0, "connect");
                c.SendCommand(0, "releaseStream", 2.0, null, key);
                c.SendCommand(0, "FCPublish", 3.0, null, key);
                c.SendCommand(0, "createStream", 4.0, null);
                var res = c.WaitResult(4.0, "createStream");
                uint sid = 1;
                if (res.Count > 3 && res[3] is double) sid = (uint)(double)res[3];
                c.PublishStreamId = sid;
                c.Send(8, MsgCmd, sid, 0, Amf.Encode("publish", 5.0, null, key, "live"));
                c.Flush();
                c.WaitPublishStart();
                tcp.ReceiveTimeout = 0;
                return c;
            }
            catch
            {
                c.Dispose();
                throw;
            }
        }

        static Stream Open(string host, int port, bool tls, bool tls13, int timeoutMs, out TcpClient tcp)
        {
            tcp = new TcpClient();
            tcp.NoDelay = true;
            tcp.SendBufferSize = 4 << 20;
            var ar = tcp.BeginConnect(host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) { tcp.Close(); throw new TimeoutException("Tempo esgotado ao conectar em " + host); }
            tcp.EndConnect(ar);
            tcp.SendTimeout = 20000;
            tcp.ReceiveTimeout = timeoutMs;
            Stream s = tcp.GetStream();
            if (!tls) return s;
            try
            {
                var ssl = new SslStream(s, false);
                var proto = tls13 ? SslProtocols.Tls12 | (SslProtocols)12288 /* TLS 1.3 */ : SslProtocols.Tls12;
                ssl.AuthenticateAsClient(host, null, proto, true);
                return ssl;
            }
            catch { tcp.Close(); throw; }
        }

        List<object> WaitResult(double txn, string what)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                var m = ReadMessage();
                if (m.Type != MsgCmd) continue;
                var v = Amf.Decode(m.Data, 0, m.Data.Length);
                if (v.Count < 2) continue;
                string name = v[0] as string;
                double t = v[1] is double ? (double)v[1] : -1;
                if (name == "_error" && t == txn) throw new IOException("O servidor recusou (" + what + "): " + Describe(v));
                if (name == "_result" && t == txn) return v;
                if (name == "onStatus") CheckStatus(v);
            }
            throw new IOException("O servidor nao respondeu (" + what + ")");
        }

        void WaitPublishStart()
        {
            var deadline = DateTime.UtcNow.AddSeconds(8);
            tcp.ReceiveTimeout = 8000;
            try
            {
                while (DateTime.UtcNow < deadline)
                {
                    var m = ReadMessage();
                    if (m.Type != MsgCmd) continue;
                    var v = Amf.Decode(m.Data, 0, m.Data.Length);
                    if (v.Count > 0 && (v[0] as string) == "onStatus")
                    {
                        if (CheckStatus(v)) return;
                    }
                    else if (v.Count > 0 && (v[0] as string) == "_error")
                        throw new IOException("O servidor recusou a publicacao: " + Describe(v));
                }
            }
            catch (IOException ex)
            {
                // Alguns servidores nao mandam onStatus; se foi so silencio, seguimos.
                if (ex.InnerException is SocketException) return;
                throw;
            }
        }

        static bool CheckStatus(List<object> v)
        {
            var info = v.Count > 3 ? v[3] as Dictionary<string, object> : null;
            string code = Amf.Str(info, "code") ?? "";
            if (code == "NetStream.Publish.Start") return true;
            if (code.Contains("Failed") || code.Contains("Rejected") || code.Contains("BadName") || code.Contains("Error") || code.Contains("Denied"))
                throw new IOException("O servidor recusou: " + code + " " + (Amf.Str(info, "description") ?? ""));
            return false;
        }

        static string Describe(List<object> v)
        {
            foreach (var o in v)
            {
                var d = o as Dictionary<string, object>;
                if (d != null) return (Amf.Str(d, "code") ?? "") + " " + (Amf.Str(d, "description") ?? "");
            }
            return "sem detalhes";
        }

        /// Mantem lendo o que o servidor manda (acks, pings) numa thread propria.
        public void StartBackgroundReader(Action<Exception> onClosed)
        {
            var t = new Thread(() =>
            {
                try { while (true) ReadMessage(); }
                catch (Exception ex) { if (onClosed != null) onClosed(ex); }
            });
            t.IsBackground = true;
            t.Name = "rtmp-reader";
            t.Start();
        }
    }
}
