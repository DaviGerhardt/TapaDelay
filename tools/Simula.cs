// TapaDelay - simulador pra testar o app inteiro sem OBS: manda uma live falsa pro
// TapaDelay (127.0.0.1:1935) e recebe a saida num servidor falso em 127.0.0.1:19350.
// Uso: Simula.exe [segundos]
using System;
using System.Threading;

namespace TapaDelay
{
    class NullSink : IIngestSink
    {
        public long Count;
        public bool OnPublishStart(string key) { Console.WriteLine("plataforma falsa: recebendo (chave " + key + ")"); return true; }
        public void OnMedia(byte type, long ts, byte[] data) { Interlocked.Increment(ref Count); }
        public void OnPublishEnd() { Console.WriteLine("plataforma falsa: live encerrada"); }
    }

    static class Simula
    {
        static void Main(string[] args)
        {
            int secs = args.Length > 0 ? int.Parse(args[0]) : 60;
            var sink = new NullSink();
            new IngestServer(19350, sink).Start();
            var pub = RtmpConn.ConnectPublish("rtmp://127.0.0.1:1935/live", "chave-simulada", 5000);
            uint sid = pub.PublishStreamId;
            pub.SetOutChunkSize(4096);
            pub.Send(5, 18, sid, 0, Amf.Encode("@setDataFrame", "onMetaData", Amf.Obj("width", 1920.0, "height", 1080.0, "framerate", 60.0)));
            pub.Send(6, 9, sid, 0, new byte[] { 0x17, 0, 0, 0, 0, 1, 0x64, 0, 0x28 });
            pub.Send(4, 8, sid, 0, new byte[] { 0xAF, 0, 0x12, 0x10 });
            long start = Engine.Now, nextV = 0, nextA = 0; int f = 0;
            var big = new byte[120000]; var small = new byte[18000]; var aud = new byte[380];
            big[0] = 0x17; big[1] = 1; small[0] = 0x27; small[1] = 1; aud[0] = 0xAF; aud[1] = 1;
            Console.WriteLine("mandando live falsa (~10 Mb/s, 60 fps) por " + secs + " s");
            while (Engine.Now - start < secs * 1000L)
            {
                long t = Engine.Now - start;
                if (t >= nextV) { pub.Send(6, 9, sid, t, f % 60 == 0 ? big : small); f++; nextV = f * 1000L / 60; }
                if (t >= nextA) { pub.Send(4, 8, sid, t, aud); nextA += 21; }
                pub.Flush();
                Thread.Sleep(1);
            }
            pub.Dispose();
            Console.WriteLine("fim; pacotes recebidos pela plataforma falsa: " + sink.Count);
            Thread.Sleep(8000);
        }
    }
}
