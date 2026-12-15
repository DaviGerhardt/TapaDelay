// TapaDelay - teste automatico do motor de delay com uma live simulada (sem OBS, sem internet).
// Publicador falso -> TapaDelay (motor) -> servidor "plataforma" falso, e confere o resultado.
using System;
using System.Collections.Generic;
using System.Threading;

namespace TapaDelay
{
    class Recv { public long At, Out, Src; public byte Type; public bool Key, Cfg; }

    class Sink : IIngestSink
    {
        public readonly List<Recv> Got = new List<Recv>();
        public volatile bool Started, Ended;
        public string Key;
        public bool OnPublishStart(string key) { Key = key; Started = true; return true; }
        public void OnPublishEnd() { Ended = true; }
        public void OnMedia(byte type, long ts, byte[] d)
        {
            var r = new Recv { At = Engine.Now, Out = ts, Type = type };
            if (type == 9) { r.Cfg = d[1] == 0; r.Key = (d[0] >> 4) == 1 && !r.Cfg; }
            if (type == 8) r.Cfg = d[1] == 0;
            if (!r.Cfg && d.Length >= 13 && type != 18) r.Src = BitConverter.ToInt64(d, 5);
            lock (Got) Got.Add(r);
        }
    }

    static class Teste
    {
        static int fails;
        static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "  [OK]    " : "  [FALHA] ") + what);
            if (!ok) fails++;
        }

        static byte[] Frame(byte b0, byte b1, long src, int pad)
        {
            var d = new byte[13 + pad];
            d[0] = b0; d[1] = b1;
            Array.Copy(BitConverter.GetBytes(src), 0, d, 5, 8);
            return d;
        }

        static int Main()
        {
            var sink = new Sink();
            var plat = new IngestServer(19350, sink); plat.Start();

            var eng = new Engine();

            var dest = new Destination(eng) { Id = "custom", Name = "Teste", Url = "rtmp://127.0.0.1:19350/app", Key = "chave-teste", Enabled = true };
            eng.Dests.Add(dest);
            var ingest = new IngestServer(19351, eng); ingest.Start();

            Console.WriteLine("Publicando live simulada (16 s)...");
            var pub = RtmpConn.ConnectPublish("rtmp://127.0.0.1:19351/live", "chave-obs", 5000);
            uint sid = pub.PublishStreamId;
            pub.SetOutChunkSize(4096);
            pub.Send(5, 18, sid, 0, Amf.Encode("@setDataFrame", "onMetaData", Amf.Obj("width", 1920.0, "height", 1080.0)));
            pub.Send(6, 9, sid, 0, new byte[] { 0x17, 0, 0, 0, 0, 1, 2, 3 });
            pub.Send(4, 8, sid, 0, new byte[] { 0xAF, 0, 0x12, 0x10 });

            long start = Engine.Now;
            int frame = 0; long nextV = 0, nextA = 0;
            bool d1 = false, d2 = false, d3 = false, d4 = false; bool immediate1 = false, immediate2 = true; double bufBefore = 0;
            long tDelay = 0, tLive = 0, tDelay2 = 0; var ids = new List<string> { "custom" }; eng.RetainSec = 5;
            while (true)
            {
                long t = Engine.Now - start;
                if (t >= 16000) break;
                if (!d1 && t >= 4000) { d1 = true; tDelay = t; immediate1 = eng.SetDelay(ids, 3); }
                if (!d2 && t >= 8000) { d2 = true; tLive = t; eng.GoLive(ids); }
                if (!d4 && t >= 8900) { d4 = true; bufBefore = eng.BufferSeconds; }
                if (!d3 && t >= 9000) { d3 = true; tDelay2 = t; immediate2 = eng.SetDelay(ids, 8); }
                if (t >= nextV)
                {
                    bool key = frame % 30 == 0;
                    pub.Send(6, 9, sid, t, Frame((byte)(key ? 0x17 : 0x27), 1, t, key ? 30000 : 4000));
                    frame++; nextV += 33;
                }
                if (t >= nextA) { pub.Send(4, 8, sid, t, Frame(0xAF, 1, t, 300)); nextA += 21; }
                pub.Flush();
                Thread.Sleep(2);
            }
            pub.Dispose();
            Console.WriteLine("Publicador parou. Esperando o delay escoar...");
            long waitStart = Engine.Now;
            while (!sink.Ended && Engine.Now - waitStart < 10000) Thread.Sleep(50);

            List<Recv> got;
            lock (sink.Got) got = new List<Recv>(sink.Got);
            var vids = got.FindAll(r => r.Type == 9 && !r.Cfg);
            Console.WriteLine("Recebidos: " + got.Count + " pacotes, " + vids.Count + " quadros de video");

            Check(sink.Key == "chave-teste", "a plataforma recebeu a chave certa");
            Check(vids.Count > 300, "chegaram quadros de video suficientes");

            // timestamps de saida sempre pra frente e sem buracos
            bool mono = true; long maxGapTs = 0;
            for (int i = 1; i < vids.Count; i++)
            {
                if (vids[i].Out < vids[i - 1].Out) mono = false;
                maxGapTs = Math.Max(maxGapTs, vids[i].Out - vids[i - 1].Out);
            }
            Check(mono, "timestamps de saida nunca voltam");
            Check(maxGapTs <= 100, "timestamps continuos (maior salto: " + maxGapTs + " ms)");

            // nada congela: intervalo de chegada na plataforma
            long maxGapAt = 0;
            for (int i = 1; i < vids.Count; i++)
                if (vids[i].At - start < 15500) maxGapAt = Math.Max(maxGapAt, vids[i].At - vids[i - 1].At);
            Check(maxGapAt < 400, "a live nao congelou em nenhum momento (maior pausa: " + maxGapAt + " ms)");

            Func<long, long, double> lagAt = (from, to) =>
            {
                var l = vids.FindAll(r => r.At - start >= from && r.At - start < to);
                if (l.Count == 0) return -1;
                double s = 0; foreach (var r in l) s += (r.At - start) - r.Src;
                return s / l.Count;
            };
            double lag0 = lagAt(1500, 3800), lag1 = lagAt(tDelay + 600, tLive - 100), lag2 = lagAt(tLive + 600, 8850), lag3 = lagAt(11500, 15800);
            Console.WriteLine(string.Format("  atraso medido: inicio {0:0} ms | apos 3s {1:0} ms | apos voltar {2:0} ms | apos 8s {3:0} ms | memoria antes: {4:0.0} s", lag0, lag1, lag2, lag3, bufBefore));
            Check(lag0 >= 0 && lag0 < 1200, "comeca ao vivo (sem delay)");
            Check(lag1 >= 3000 && lag1 < 4300, "delay de 3 s aplicado sem congelar");
            Check(lag2 >= 0 && lag2 < 1200, "tirou o delay (voltou ao vivo)");
            Check(immediate1, "delay de 3 s entrou na hora (memoria ja tinha)");
            Check(bufBefore > 0 && bufBefore < 8.6, "a memoria guarda so o necessario pro delay escolhido (" + bufBefore.ToString("0.0") + " s)");
            Check(!immediate2, "delay de 8 s esperou a memoria encher em vez de travar");
            Check(lag3 >= 8000 && lag3 < 9300, "delay de 8 s entrou sozinho quando a memoria encheu");

            // rebobinou: o conteudo repetiu (src voltou pra tras) logo depois do pedido
            bool rewound = false;
            for (int i = 1; i < vids.Count; i++)
                if (vids[i].At - start > tDelay && vids[i].At - start < tDelay + 800 && vids[i].Src < vids[i - 1].Src - 2000) { rewound = vids[i].Key; break; }
            Check(rewound, "entrar no delay voltou no tempo ate um quadro-chave");

            // configuracao do codec reenviada antes de cada salto
            int cfgs = got.FindAll(r => r.Type == 9 && r.Cfg).Count;
            Check(cfgs >= 4, "dados do codec reenviados a cada troca (" + cfgs + "x)");

            // escoamento: o fim da live tambem chegou
            long lastSrc = vids.Count > 0 ? vids[vids.Count - 1].Src : 0;
            Check(lastSrc > 15000, "o final da live foi entregue antes de encerrar (ultimo quadro em " + lastSrc + " ms)");
            Check(sink.Ended, "a plataforma recebeu o encerramento");

            plat.Stop(); ingest.Stop();
            Console.WriteLine(fails == 0 ? "\nTUDO CERTO" : "\n" + fails + " FALHA(S)");
            return fails == 0 ? 0 : 1;
        }
    }
}

