using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using DalamudPlugins.Shared.Textures;
using SkinStudio.Core;

namespace SkinStudio.Tests;

public static class Builders
{
    public static byte[] Mdl(Vector3[] pos, Vector3[] nrm, Vector2[] uv, ushort[] idx, string material, bool extraLods = false, Vector2[]? uv2 = null)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x01000006u); w.Write(0u); w.Write(0u);
        w.Write((ushort)1); w.Write((ushort)1);
        var offsetsAt = ms.Position;
        for (var i = 0; i < 12; i++) w.Write(0u);
        w.Write((byte)1); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        if (ms.Position != 0x44) throw new Exception("header size");
        void El(byte stream, byte off, byte type, byte usage, byte ui) { w.Write(stream); w.Write(off); w.Write(type); w.Write(usage); w.Write(ui); w.Write(new byte[3]); }
        El(0, 0, 2, 0, 0);
        El(1, 0, 14, 3, 0);
        El(1, 8, (byte)(uv2 != null ? 14 : 13), 4, 0);
        El(0xFF, 0, 0, 0, 0);
        for (var i = 4; i < 17; i++) El(0, 0, 0, 0, 0);
        var str = Encoding.UTF8.GetBytes("atr_dummy\0" + material + "\0");
        var padded = new byte[(str.Length + 3) / 4 * 4];
        str.CopyTo(padded, 0);
        w.Write((ushort)2); w.Write((ushort)0); w.Write((uint)padded.Length); w.Write(padded);
        var mh = ms.Position;
        w.Write(1f);
        w.Write((ushort)1); w.Write((ushort)1); w.Write((ushort)1); w.Write((ushort)1);
        w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0);
        w.Write((byte)1); w.Write((byte)0);
        w.Write((ushort)1);
        w.Write((byte)0);
        w.Write((byte)(extraLods ? 0x10 : 0));
        w.Write(0f); w.Write(0f);
        w.Write((ushort)0); w.Write((ushort)0);
        w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0);
        w.Write(new byte[6]);
        if (ms.Position - mh != 56) throw new Exception("model header size");
        w.Write(new byte[32]);
        for (var l = 0; l < 3; l++) { w.Write((ushort)0); w.Write((ushort)(l == 0 ? 1 : 0)); w.Write(new byte[56]); }
        if (extraLods) w.Write(new byte[120]);
        w.Write((ushort)pos.Length); w.Write((ushort)0); w.Write((uint)idx.Length);
        w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)0);
        w.Write(0u);
        w.Write(0u); w.Write((uint)(pos.Length * 12)); w.Write(0u);
        w.Write((byte)12); w.Write((byte)(uv2 != null ? 16 : 12)); w.Write((byte)0); w.Write((byte)2);
        w.Write(0u);
        w.Write(0u); w.Write((uint)idx.Length); w.Write(1u); w.Write((ushort)0); w.Write((ushort)0);
        w.Write((uint)"atr_dummy\0".Length);
        var vtx = ms.Position;
        foreach (var p in pos) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        for (var i = 0; i < pos.Length; i++)
        {
            w.Write((Half)nrm[i].X); w.Write((Half)nrm[i].Y); w.Write((Half)nrm[i].Z); w.Write((Half)0);
            w.Write((Half)uv[i].X); w.Write((Half)uv[i].Y);
            if (uv2 != null) { w.Write((Half)uv2[i].X); w.Write((Half)uv2[i].Y); }
        }
        var ib = ms.Position;
        foreach (var i in idx) w.Write(i);
        var bytes = ms.ToArray();
        BitConverter.GetBytes((uint)vtx).CopyTo(bytes, offsetsAt);
        BitConverter.GetBytes((uint)ib).CopyTo(bytes, offsetsAt + 12);
        return bytes;
    }

    public static byte[] SkinnedMdl(Vector3[] pos, Vector3[] nrm, Vector2[] uv, ushort[] idx, string material, string[] bones,
                                    byte[] blendIndices, byte[] blendWeights, int version = 6, bool eight = false, (string Attribute, int Count)[]? pieces = null)
    {
        var inf = eight ? 8 : 4;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((uint)(0x01000000 | version)); w.Write(0u); w.Write(0u);
        w.Write((ushort)1); w.Write((ushort)1);
        var offsetsAt = ms.Position;
        for (var i = 0; i < 12; i++) w.Write(0u);
        w.Write((byte)1); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        void El(byte stream, byte off, byte type, byte usage, byte ui) { w.Write(stream); w.Write(off); w.Write(type); w.Write(usage); w.Write(ui); w.Write(new byte[3]); }
        El(0, 0, 2, 0, 0);
        El(0, 12, (byte)(eight ? 17 : 8), 1, 0);
        El(0, (byte)(12 + inf), (byte)(eight ? 17 : 5), 2, 0);
        El(1, 0, 14, 3, 0);
        El(1, 8, 13, 4, 0);
        El(0xFF, 0, 0, 0, 0);
        for (var i = 6; i < 17; i++) El(0, 0, 0, 0, 0);
        pieces ??= new[] { ("atr_dummy", idx.Length) };
        var attributes = string.Concat(pieces.Select(p => p.Attribute + "\0"));
        var names = attributes + material + "\0";
        var boneOffsets = new List<uint>();
        foreach (var b in bones) { boneOffsets.Add((uint)Encoding.UTF8.GetByteCount(names)); names += b + "\0"; }
        var str = Encoding.UTF8.GetBytes(names);
        var padded = new byte[(str.Length + 3) / 4 * 4];
        str.CopyTo(padded, 0);
        w.Write((ushort)(1 + pieces.Length + bones.Length)); w.Write((ushort)0); w.Write((uint)padded.Length); w.Write(padded);
        w.Write(1f);
        w.Write((ushort)1); w.Write((ushort)pieces.Length); w.Write((ushort)pieces.Length); w.Write((ushort)1);
        w.Write((ushort)bones.Length); w.Write((ushort)1); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0);
        w.Write((byte)1); w.Write((byte)0);
        w.Write((ushort)1);
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write(0f); w.Write(0f);
        w.Write((ushort)0); w.Write((ushort)0);
        w.Write((byte)0); w.Write((byte)0); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0);
        w.Write(new byte[6]);
        w.Write(new byte[32]);
        for (var l = 0; l < 3; l++) { w.Write((ushort)0); w.Write((ushort)(l == 0 ? 1 : 0)); w.Write(new byte[56]); }
        var stride0 = 12 + inf * 2;
        w.Write((ushort)pos.Length); w.Write((ushort)0); w.Write((uint)idx.Length);
        w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)pieces.Length); w.Write((ushort)0);
        w.Write(0u);
        w.Write(0u); w.Write((uint)(pos.Length * stride0)); w.Write(0u);
        w.Write((byte)stride0); w.Write((byte)12); w.Write((byte)0); w.Write((byte)2);
        for (int i = 0, at = 0; i < pieces.Length; at += pieces[i++].Attribute.Length + 1) w.Write((uint)at);
        for (int i = 0, at = 0; i < pieces.Length; at += pieces[i++].Count)
        { w.Write((uint)at); w.Write((uint)pieces[i].Count); w.Write(1u << i); w.Write((ushort)0); w.Write((ushort)0); }
        w.Write((uint)attributes.Length);
        foreach (var o in boneOffsets) w.Write(o);
        if (version == 5)
        {
            for (var i = 0; i < 64; i++) w.Write((ushort)(i < bones.Length ? i : 0));
            w.Write((byte)bones.Length); w.Write(new byte[3]);
        }
        else
        {
            w.Write((ushort)1); w.Write((ushort)bones.Length);
            for (var i = 0; i < bones.Length; i++) w.Write((ushort)i);
            if (bones.Length % 2 == 1) w.Write((ushort)0);
        }
        var vtx = ms.Position;
        for (var v = 0; v < pos.Length; v++)
        {
            w.Write(pos[v].X); w.Write(pos[v].Y); w.Write(pos[v].Z);
            w.Write(blendWeights, v * inf, inf);
            w.Write(blendIndices, v * inf, inf);
        }
        for (var i = 0; i < pos.Length; i++)
        {
            w.Write((Half)nrm[i].X); w.Write((Half)nrm[i].Y); w.Write((Half)nrm[i].Z); w.Write((Half)0);
            w.Write((Half)uv[i].X); w.Write((Half)uv[i].Y);
        }
        var ib = ms.Position;
        foreach (var i in idx) w.Write(i);
        var bytes = ms.ToArray();
        BitConverter.GetBytes((uint)vtx).CopyTo(bytes, offsetsAt);
        BitConverter.GetBytes((uint)ib).CopyTo(bytes, offsetsAt + 12);
        return bytes;
    }

    public static byte[] Mtrl(string shader, params (string Path, uint Sampler, bool Dx11)[] textures) => Mtrl(shader, new byte[8], textures);

    public static byte[] Mtrl(string shader, byte[] dataSet, params (string Path, uint Sampler, bool Dx11)[] textures)
    {
        var strings = new MemoryStream();
        var offsets = new List<int>();
        foreach (var t in textures) { offsets.Add((int)strings.Length); strings.Write(Encoding.UTF8.GetBytes(t.Path + "\0")); }
        var shaderOffset = (int)strings.Length;
        strings.Write(Encoding.UTF8.GetBytes(shader + "\0"));
        while (strings.Length % 4 != 0) strings.WriteByte(0);
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x01030000u); w.Write((ushort)0); w.Write((ushort)dataSet.Length); w.Write((ushort)strings.Length); w.Write((ushort)shaderOffset);
        w.Write((byte)textures.Length); w.Write((byte)1); w.Write((byte)0); w.Write((byte)4);
        for (var i = 0; i < textures.Length; i++) { w.Write((ushort)offsets[i]); w.Write((ushort)(textures[i].Dx11 ? 0x8000 : 0)); }
        w.Write(0u);
        w.Write(strings.ToArray());
        w.Write(new byte[4]);
        w.Write(dataSet);
        var samplers = textures.Length;
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)1); w.Write((ushort)samplers); w.Write((ushort)0); w.Write((ushort)0);
        w.Write(1u); w.Write(2u);
        w.Write(3u); w.Write((ushort)0); w.Write((ushort)4);
        for (var i = 0; i < samplers; i++) { w.Write(textures[i].Sampler); w.Write(0u); w.Write((byte)i); w.Write(new byte[3]); }
        return ms.ToArray();
    }

    public static RgbaImage Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = a; }
        return new RgbaImage { Width = w, Height = h, Pixels = px };
    }

    public static byte[] Px(RgbaImage img, int x, int y)
    {
        var o = (y * img.Width + x) * 4;
        return new[] { img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3] };
    }

    public static BakeSurface Quad(float uOffset = 0, float vOffset = 0) => new()
    {
        Positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, -1, 0), new Vector3(0, -1, 0) },
        Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
        Uvs = new[] { new Vector2(0 + uOffset, 0 + vOffset), new Vector2(1 + uOffset, 0 + vOffset), new Vector2(1 + uOffset, 1 + vOffset), new Vector2(0 + uOffset, 1 + vOffset) },
        Indices = new[] { 0, 1, 2, 0, 2, 3 },
    };
}
