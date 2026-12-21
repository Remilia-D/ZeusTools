// Lecture/reecriture minimale des .pak de Zeus pour agrandir la mappemonde.
// Portage partiel de zeus_mapper (MIT) : compression PKWare DCL et structure des cartes "MAPS".
// zeus_mapper - Copyright (c) 2026 zawapl (Jakub Zawadzki) - licence MIT, texte complet dans LICENSE-zeus_mapper.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ZeusTweaker
{
    // ---------------------------------------------------------------- PKWare DCL
    internal static class SaveDclDecoder
    {
        static readonly byte[] OffBits = { 2,4,4,5,5,5,5,6,6,6,6,6,6,6,6,6,6,6,6,6,6,6,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,7,8,8,8,8,8,8,8,8,8,8,8,8,8,8,8,8 };
        static readonly byte[] OffCode = { 0x03,0x0D,0x05,0x19,0x09,0x11,0x01,0x3E,0x1E,0x2E,0x0E,0x36,0x16,0x26,0x06,0x3A,0x1A,0x2A,0x0A,0x32,0x12,0x22,
            0x42,0x02,0x7C,0x3C,0x5C,0x1C,0x6C,0x2C,0x4C,0x0C,0x74,0x34,0x54,0x14,0x64,0x24,0x44,0x04,0x78,0x38,0x58,0x18,
            0x68,0x28,0x48,0x08,0xF0,0x70,0xB0,0x30,0xD0,0x50,0x90,0x10,0xE0,0x60,0xA0,0x20,0xC0,0x40,0x80,0x00 };
        static readonly byte[] LenBits = { 3,2,3,3,4,4,4,5,5,5,5,6,6,6,7,7 };
        static readonly ushort[] LenBase = { 0x00,0x01,0x02,0x03,0x04,0x05,0x06,0x07,0x08,0x0A,0x0E,0x16,0x26,0x46,0x86,0x106 };
        static readonly byte[] LenCode = { 0x05,0x03,0x01,0x06,0x0A,0x02,0x0C,0x14,0x04,0x18,0x08,0x30,0x10,0x20,0x40,0x00 };
        static readonly byte[] LenExtra = { 0,0,0,0,0,0,0,0,1,2,3,4,5,6,7,8 };
        const int EOF_INDEX = 773, CODEWORDS = 774;

        // ---- explode (portage direct de zeus_mapper)
        class BitReader
        {
            byte[] d; int pos; public ushort Cur; int avail;
            public BitReader(byte[] data, int start, byte first) { d = data; pos = start; Cur = first; avail = 0; }
            public bool Use(int n)
            {
                if (avail >= n) { avail -= n; Cur >>= n; return true; }
                Cur >>= avail;
                if (pos >= d.Length) return false;
                Cur |= (ushort)(d[pos++] << 8);
                Cur >>= (n - avail);
                avail += 8 - n;
                return true;
            }
        }

        static byte[] Jump(byte[] bits, byte[] codes)
        {
            byte[] j = new byte[256];
            for (int i = bits.Length - 1; i >= 0; i--)
            {
                int code = codes[i];
                do { j[code] = (byte)i; code += 1 << bits[i]; } while (code < 0x100);
            }
            return j;
        }

        internal static byte[] Explode(byte[] c, int expected)
        {
            if (c.Length <= 4) throw new InvalidDataException("explode: trop court");
            if (c[0] != 0) throw new InvalidDataException("explode: mode ASCII non gere");
            int ws = c[1];
            if (ws < 4 || ws > 6) throw new InvalidDataException("explode: fenetre invalide");
            ushort mask = (ushort)(0xFFFF >> (16 - ws));
            byte[] lj = Jump(LenBits, LenCode), oj = Jump(OffBits, OffCode);
            BitReader r = new BitReader(c, 3, c[2]);
            List<byte> o = new List<byte>(65536);
            while (true)
            {
                int token;
                if ((r.Cur & 1) != 0)
                {
                    if (!r.Use(1)) throw new InvalidDataException("explode: flux tronque");
                    int idx = lj[r.Cur & 0xFF];
                    if (!r.Use(LenBits[idx])) throw new InvalidDataException("explode: flux tronque");
                    int eb = LenExtra[idx];
                    if (eb != 0)
                    {
                        int ev = r.Cur & ((1 << eb) - 1);
                        bool ok = r.Use(eb);
                        if (!ok && idx + ev != 270) throw new InvalidDataException("explode: flux tronque");
                        idx = LenBase[idx] + ev;
                    }
                    token = idx + 256;
                }
                else
                {
                    if (!r.Use(1)) throw new InvalidDataException("explode: flux tronque");
                    token = r.Cur & 0xFF;
                    if (!r.Use(8)) throw new InvalidDataException("explode: flux tronque");
                }
                if (token == EOF_INDEX) break;
                if (token < 256) { if(o.Count >= expected) throw new InvalidDataException("存档解压超出声明长度。"); o.Add((byte)token); continue; }
                int len = token - 254;
                int oi = oj[r.Cur & 0xFF];
                if (!r.Use(OffBits[oi])) throw new InvalidDataException("explode: flux tronque");
                int off;
                if (len == 2) { off = (r.Cur & 3) | (oi << 2); if (!r.Use(2)) throw new InvalidDataException("explode: flux tronque"); }
                else { off = (r.Cur & mask) | (oi << ws); if (!r.Use(ws)) throw new InvalidDataException("explode: flux tronque"); }
                off += 1;
                if (off > o.Count) throw new InvalidDataException("explode: decalage hors donnees");
                if(len > expected-o.Count) throw new InvalidDataException("存档解压超出声明长度。");
                for (int k = 0; k < len; k++) o.Add(o[o.Count - off]);
            }
            if(o.Count != expected) throw new InvalidDataException("存档解压长度与声明不符。");
            return o.ToArray();
        }

    }
}
