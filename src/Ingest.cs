// TapaDelay - by revmpt
// Servidor RTMP local: recebe a live do OBS em rtmp://127.0.0.1:1935/live
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace TapaDelay
{
    interface IIngestSink
    {
        bool OnPublishStart(string key);
        void OnMedia(byte type, long ts, byte[] data);
        void OnPublishEnd();
    }

    class IngestServer
    {
        readonly int port;
        readonly IIngestSink sink;
        TcpListener listener;
        volatile bool running;
        int active; // 1 se ja existe um OBS publicando

        public IngestServer(int port, IIngestSink sink)
        {
            this.port = port;
            this.sink = sink;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            running = true;
            var t = new Thread(AcceptLoop) { IsBackground = true, Name = "ingest-accept" };
            t.Start();
        }

        public void Stop()
        {
            running = false;
            try { listener.Stop(); } catch (Exception) { }
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { if (!running) return; Thread.Sleep(100); continue; }
                var t = new Thread(() => Handle(c)) { IsBackground = true, Name = "ingest-client" };
                t.Start();
            }
        }

        void Handle(TcpClient client)
        {
            bool publishing = false;
            using (var c = RtmpConn.Accept(client))
            {
                try
                {
                    c.ServerHandshake();
                    while (true)
                    {
                        var m = c.ReadMessage();
                        switch (m.Type)
                        {
                            case RtmpConn.MsgCmd:
                            case RtmpConn.MsgCmdAmf3:
                            {
                                int off = m.Type == RtmpConn.MsgCmdAmf3 ? 1 : 0;
                                var v = Amf.Decode(m.Data, off, m.Data.Length - off);
                                if (v.Count == 0) break;
                                string name = v[0] as string;
                                double txn = v.Count > 1 && v[1] is double ? (double)v[1] : 0;
                                if (name == "connect")
                                {
                                    c.Send(2, RtmpConn.MsgWindowAck, 0, 0, RtmpConn.U32(5000000));
                                    c.Send(2, RtmpConn.MsgPeerBw, 0, 0, new byte[] { 0, 0x4C, 0x4B, 0x40, 2 });
                                    c.SetOutChunkSize(4096);
                                    c.SendCommand(0, "_result", txn,
                                        Amf.Obj("fmsVer", "FMS/3,0,1,123", "capabilities", 31.0),
                                        Amf.Obj("level", "status", "code", "NetConnection.Connect.Success",
                                                "description", "Conectado ao TapaDelay.", "objectEncoding", 0.0));
                                }
                                else if (name == "createStream")
                                {
                                    c.SendCommand(0, "_result", txn, null, 1.0);
                                }
                                else if (name == "FCPublish")
                                {
                                    c.SendCommand(0, "onFCPublish", 0.0, null, Amf.Obj("code", "NetStream.Publish.Start", "description", "ok"));
                                }
                                else if (name == "publish")
                                {
                                    string key = v.Count > 3 ? (v[3] as string) ?? "" : "";
                                    if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
                                    {
                                        c.SendCommand(1, "onStatus", 0.0, null, Amf.Obj("level", "error",
                                            "code", "NetStream.Publish.BadName", "description", "Ja existe uma live chegando no TapaDelay."));
                                        return;
                                    }
                                    publishing = true;
                                    if (!sink.OnPublishStart(key))
                                    {
                                        c.SendCommand(1, "onStatus", 0.0, null, Amf.Obj("level", "error",
                                            "code", "NetStream.Publish.Rejected", "description", "Recusado pelo TapaDelay."));
                                        return;
                                    }
                                    c.SendCommand(1, "onStatus", 0.0, null, Amf.Obj("level", "status",
                                        "code", "NetStream.Publish.Start", "description", "Publicando no TapaDelay."));
                                }
                                else if (name == "FCUnpublish" || name == "deleteStream" || name == "closeStream")
                                {
                                    if (publishing) return;
                                }
                                break;
                            }
                            case RtmpConn.MsgAudio:
                            case RtmpConn.MsgVideo:
                            case RtmpConn.MsgData:
                                if (publishing && m.Data.Length > 0) sink.OnMedia(m.Type, m.Timestamp, m.Data);
                                break;
                        }
                    }
                }
                catch (Exception) { /* OBS desconectou */ }
                finally
                {
                    if (publishing)
                    {
                        sink.OnPublishEnd();
                        Interlocked.Exchange(ref active, 0);
                    }
                }
            }
        }
    }
}
