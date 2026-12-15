using DalamudPlugins.Shared.Textures;
using System;
using System.Linq;
using ModCurator.Fixes;
using static ModCurator.Tests.Assert;

namespace ModCurator.Tests;

/// <summary>Texture decoding with hand-built blocks (uncompressed, BC1–BC5, BC7).</summary>
public static class TexReaderTests
{
    public static void Run()
    {
        byte[] Tex(uint fmt, int w, int h, byte[] data) { var hd = new byte[80]; BitConverter.GetBytes(fmt).CopyTo(hd, 4); BitConverter.GetBytes((ushort)w).CopyTo(hd, 8); BitConverter.GetBytes((ushort)h).CopyTo(hd, 10); hd[14] = 1; BitConverter.GetBytes(80u).CopyTo(hd, 28); return hd.Concat(data).ToArray(); }

        // Bit writer (LSB first), as BC7 stores bits.
        byte[] Pack(params (int Value, int Bits)[] fields)
        {
            var b = new byte[16]; var pos = 0;
            foreach (var (v, n) in fields) { for (var i = 0; i < n; i++) { if ((v >> i & 1) != 0) b[pos >> 3] |= (byte)(1 << (pos & 7)); pos++; } }
            return b;
        }

        // BC7 mode 6: 1 subset, 7-bit RGBA endpoints + 1 p-bit each, 4-bit indices (anchor pixel 0 has 3 bits).
        // Endpoints: e0 = (10,20,30,40)<<1|p0=0 → 20,40,60,80 ; e1 = (100,110,120,127)<<1|p1=1 → 201,221,241,255
        {
            var fields = new System.Collections.Generic.List<(int, int)> { (1 << 6, 7) };
            fields.AddRange(new[] { (10, 7), (100, 7), (20, 7), (110, 7), (30, 7), (120, 7), (40, 7), (127, 7), (0, 1), (1, 1) });
            // indices: pixel0 = 0 (3 bits), pixel i = i (4 bits)
            fields.Add((0, 3));
            for (var i = 1; i < 16; i++) fields.Add((i, 4));
            var img = TexReader.Read(Tex(0x6432, 4, 4, Pack(fields.ToArray())));
            int[] f = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };
            int[] e0 = { 20, 40, 60, 80 }, e1 = { 201, 221, 241, 255 };
            var ok = true;
            for (var p = 0; p < 16; p++)
                for (var c = 0; c < 4; c++)
                {
                    var exp = (e0[c] * (64 - f[p]) + e1[c] * f[p] + 32) >> 6;
                    if (img.Pixels[p * 4 + c] != exp) { ok = false; Console.WriteLine($"  px{p} c{c} got {img.Pixels[p * 4 + c]} exp {exp}"); }
                }
            Check(ok, "BC7 mode 6 (layout, p-bits, 4-bit indices, anchor)");
        }
        // BC7 mode 5: rotation 1 (swap A and R), 7-bit colour, 8-bit alpha, 2+2-bit indices.
        {
            var fields = new System.Collections.Generic.List<(int, int)> { (1 << 5, 6), (1, 2) };
            fields.AddRange(new[] { (0, 7), (127, 7), (64, 7), (64, 7), (0, 7), (0, 7), (255, 8), (0, 8) });
            fields.Add((0, 1)); for (var i = 1; i < 16; i++) fields.Add((i % 4, 2));     // colour indices
            fields.Add((1, 1)); for (var i = 1; i < 16; i++) fields.Add((3, 2));         // alpha indices: px0 1, rest 3
            var img = TexReader.Read(Tex(0x6432, 4, 4, Pack(fields.ToArray())));
            int[] w2 = { 0, 21, 43, 64 };
            var ok = true;
            for (var p = 0; p < 16; p++)
            {
                var ci = p == 0 ? 0 : p % 4; var ai = p == 0 ? 1 : 3;
                var r = (0 * (64 - w2[ci]) + 255 * w2[ci] + 32) >> 6;
                var g = (Expand(64) * (64 - w2[ci]) + Expand(64) * w2[ci] + 32) >> 6;
                var a = (255 * (64 - w2[ai]) + 0 * w2[ai] + 32) >> 6;
                // rotation 1: swap A and R
                int[] exp = { a, g, 0, r };
                for (var c = 0; c < 4; c++) if (img.Pixels[p * 4 + c] != exp[c]) { ok = false; Console.WriteLine($"  px{p} c{c} got {img.Pixels[p * 4 + c]} exp {exp[c]}"); }
            }
            Check(ok, "BC7 mode 5 (rotation, separate alpha indices)");
            static int Expand(int v) { v = v << 1 & 0xFF; return v | v >> 7; }
        }
        // BC7 mode 1: 2 subsets, partition 0 (columns 2-3 subset 1, anchor 15), shared p-bits.
        {
            var fields = new System.Collections.Generic.List<(int, int)> { (1 << 1, 2), (0, 6) };
            // R: s0e0 s0e1 s1e0 s1e1 ; G ; B (6 bits)
            fields.AddRange(new[] { (0, 6), (0, 6), (63, 6), (63, 6), (0, 6), (0, 6), (0, 6), (0, 6), (0, 6), (0, 6), (63, 6), (63, 6) });
            fields.Add((1, 1)); fields.Add((1, 1)); // shared p-bits
            for (var i = 0; i < 16; i++) fields.Add((0, i == 0 || i == 15 ? 2 : 3));
            var img = TexReader.Read(Tex(0x6432, 4, 4, Pack(fields.ToArray())));
            var ok = true;
            for (var p = 0; p < 16; p++)
            {
                var s1 = (p % 4) >= 2;
                var expR = s1 ? 255 : (1 << 1 | 0) is var x ? ((x << 1) | (x >> 6)) : 0;
                var px = img.Pixels.AsSpan(p * 4, 4).ToArray();
                if (s1 ? px[0] != 255 || px[2] != 255 : px[0] > 3 || px[2] > 3) { ok = false; Console.WriteLine($"  px{p} {string.Join(",", px)}"); }
            }
            Check(ok, "BC7 mode 1 (two subsets with partition table)");
        }
        // BC3 alpha + BC1 colour
        {
            var blk = new byte[16];
            blk[0] = 255; blk[1] = 0; // a0 > a1: 8 levels
            ulong idx = 0; for (var i = 0; i < 16; i++) idx |= (ulong)(i % 8) << (3 * i);
            for (var i = 0; i < 6; i++) blk[2 + i] = (byte)(idx >> (8 * i));
            BitConverter.GetBytes((ushort)0xF800).CopyTo(blk, 8); BitConverter.GetBytes((ushort)0x001F).CopyTo(blk, 10); // red, blue
            BitConverter.GetBytes(0xE4E4E4E4u).CopyTo(blk, 12); // indices 0,1,2,3 per row
            var img = TexReader.Read(Tex(0x3431, 4, 4, blk));
            int[] alphas = { 255, 0, 219, 182, 146, 109, 73, 36 };
            var ok = Enumerable.Range(0, 16).All(i => Math.Abs(img.Pixels[i * 4 + 3] - alphas[i % 8]) <= 1);
            ok &= img.Pixels[0] == 255 && img.Pixels[2] == 0 && img.Pixels[4] == 0 && img.Pixels[6] == 255 && Math.Abs(img.Pixels[8] - 170) <= 1;
            Check(ok, "BC3 (interpolated alpha, 4-colour BC1 block)");
        }
        // Uncompressed B8G8R8A8 and odd sizes
        {
            var data = new byte[3 * 2 * 4]; for (var i = 0; i < 6; i++) { data[i * 4] = 1; data[i * 4 + 1] = 2; data[i * 4 + 2] = 3; data[i * 4 + 3] = 4; }
            var img = TexReader.Read(Tex(0x1450, 3, 2, data));
            Check(img.Width == 3 && img.Pixels.Take(4).SequenceEqual(new byte[] { 3, 2, 1, 4 }), "B8G8R8A8 → RGBA");
            var bc = TexReader.Read(Tex(0x6432, 6, 6, new byte[16 * 4]));
            Check(bc.Width == 6 && bc.Pixels.Length == 6 * 6 * 4, "BC7 with a size that is not a multiple of 4");
        }
        try { TexReader.Read(Tex(0x2460, 4, 4, new byte[128])); Check(false, "unsupported format throws"); }
        catch (NotSupportedException e) { Check(e.Message.Contains("0x2460"), "unsupported format gives a clear message: " + e.Message); }
    }
}
