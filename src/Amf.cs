// TapaDelay - by revmpt
// AMF0: o formato usado pelos comandos do RTMP (connect, publish, onStatus...).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TapaDelay
{
    static class Amf
    {
        public static byte[] Encode(params object[] values)
        {
            var ms = new MemoryStream();
            foreach (var v in values) Write(ms, v);
            return ms.ToArray();
        }

        public static void Write(Stream s, object v)
        {
            if (v == null) { s.WriteByte(5); return; }
            if (v is double || v is int || v is long || v is float || v is uint)
            {
                s.WriteByte(0);
                var b = BitConverter.GetBytes(Convert.ToDouble(v));
                Array.Reverse(b);
                s.Write(b, 0, 8);
                return;
            }
            if (v is bool) { s.WriteByte(1); s.WriteByte((bool)v ? (byte)1 : (byte)0); return; }
            var str = v as string;
            if (str != null)
            {
                var b = Encoding.UTF8.GetBytes(str);
                if (b.Length > 0xFFFF) { s.WriteByte(0x0C); WriteU32(s, (uint)b.Length); }
                else { s.WriteByte(2); WriteU16(s, b.Length); }
                s.Write(b, 0, b.Length);
                return;
            }
            var d = v as IDictionary<string, object>;
            if (d != null)
            {
                s.WriteByte(3);
                foreach (var kv in d) { WriteKey(s, kv.Key); Write(s, kv.Value); }
                WriteU16(s, 0);
                s.WriteByte(9);
                return;
            }
            throw new ArgumentException("Tipo AMF nao suportado: " + v.GetType().Name);
        }

        static void WriteKey(Stream s, string k)
        {
            var b = Encoding.UTF8.GetBytes(k);
            WriteU16(s, b.Length);
            s.Write(b, 0, b.Length);
        }

        static void WriteU16(Stream s, int v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void WriteU32(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }

        public static List<object> Decode(byte[] data, int offset, int length)
        {
            var list = new List<object>();
            int p = offset, end = offset + length;
            try
            {
                while (p < end) list.Add(ReadValue(data, ref p, end));
            }
            catch (Exception) { /* fim truncado: devolve o que deu pra ler */ }
            return list;
        }

        static object ReadValue(byte[] d, ref int p, int end)
        {
            byte t = d[p++];
            switch (t)
            {
                case 0:
                {
                    var b = new byte[8];
                    Array.Copy(d, p, b, 0, 8);
                    Array.Reverse(b);
                    p += 8;
                    return BitConverter.ToDouble(b, 0);
                }
                case 1: return d[p++] != 0;
                case 2: return ReadStr(d, ref p, (d[p++] << 8) | d[p++]);
                case 0x0C:
                {
                    int len = (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3];
                    p += 4;
                    return ReadStr(d, ref p, len);
                }
                case 3: return ReadObject(d, ref p, end);
                case 8: p += 4; return ReadObject(d, ref p, end);
                case 5: case 6: return null;
                case 0x0A:
                {
                    int n = (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3];
                    p += 4;
                    var l = new List<object>();
                    for (int i = 0; i < n; i++) l.Add(ReadValue(d, ref p, end));
                    return l;
                }
                case 0x0B: p += 10; return null; // date
                default: throw new InvalidDataException("AMF desconhecido " + t);
            }
        }

        static string ReadStr(byte[] d, ref int p, int len)
        {
            var s = Encoding.UTF8.GetString(d, p, len);
            p += len;
            return s;
        }

        static Dictionary<string, object> ReadObject(byte[] d, ref int p, int end)
        {
            var o = new Dictionary<string, object>();
            while (p + 3 <= end)
            {
                int klen = (d[p] << 8) | d[p + 1];
                if (klen == 0 && d[p + 2] == 9) { p += 3; break; }
                p += 2;
                string k = ReadStr(d, ref p, klen);
                o[k] = ReadValue(d, ref p, end);
            }
            return o;
        }

        public static Dictionary<string, object> Obj(params object[] kv)
        {
            var o = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) o[(string)kv[i]] = kv[i + 1];
            return o;
        }

        public static string Str(Dictionary<string, object> o, string key)
        {
            object v;
            if (o != null && o.TryGetValue(key, out v) && v != null) return v.ToString();
            return null;
        }
    }
}
