// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;

namespace Lumora.Core.Casting;

// Reed-Solomon over GF(256), Cauchy matrix, any k of k + m pieces recover a block.
// piece i goes in block i % blocks so a burst of losses is spread across blocks - xlinka
internal static class ScreenCastParity
{
    // data pieces in one block, the cauchy rows and columns share 256 values so a block and its parity stay under it
    public const int MaxData = 48;
    public const int MaxRows = 32;
    public const int MaxBlocks = (ScreenCastWire.MaxPieces + MaxData - 1) / MaxData;

    // a block failing is a keyframe round trip, aim under this per block
    private const double Target = 0.005;

    private static readonly byte[] Exp = new byte[512];
    private static readonly byte[] Log = new byte[256];
    private static readonly byte[] Mul = new byte[256 * 256];

    static ScreenCastParity()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            Exp[i] = (byte)x;
            Log[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0)
                x ^= 0x11D;
        }
        for (int i = 255; i < 512; i++)
            Exp[i] = Exp[i - 255];
        for (int a = 1; a < 256; a++)
        {
            for (int b = 1; b < 256; b++)
                Mul[a * 256 + b] = Exp[Log[a] + Log[b]];
        }
    }

    public static int Blocks(int count) => System.Math.Max(1, (count + MaxData - 1) / MaxData);

    // pieces in a block, the ones with index % blocks == block
    public static int BlockSize(int count, int blocks, int block) => block >= count ? 0 : (count - block + blocks - 1) / blocks;

    private static byte Multiply(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];

    private static byte Inverse(byte a) => Exp[255 - Log[a]];

    // rows from 0, data positions from 128, never equal so the sum is never zero
    private static byte Coefficient(int row, int position) => Inverse((byte)(row ^ (128 + position)));

    // into ^= c * from
    private static void MultiplyAdd(Span<byte> into, ReadOnlySpan<byte> from, byte c)
    {
        if (c == 0)
            return;
        int i = 0;
        if (c == 1)
        {
            int width = Vector<byte>.Count;
            for (; i + width <= from.Length; i += width)
                (new Vector<byte>(into.Slice(i)) ^ new Vector<byte>(from.Slice(i))).CopyTo(into.Slice(i));
            for (; i < from.Length; i++)
                into[i] ^= from[i];
            return;
        }
        var row = Mul.AsSpan(c * 256, 256);
        for (; i < from.Length; i++)
            into[i] ^= row[from[i]];
    }

    // parity rows a block of k needs so a loss rate gets through it short of the target, at least one
    public static int Rows(int k, double loss)
    {
        if (k <= 0)
            return 0;
        double p = System.Math.Clamp(loss, 0.001, 0.4);
        int cap = System.Math.Min(MaxRows, System.Math.Max(2, k));
        for (int m = 1; m < cap; m++)
        {
            if (Tail(k + m, m, p) <= Target)
                return m;
        }
        return cap;
    }

    // chance more than m of n go missing
    private static double Tail(int n, int m, double p)
    {
        double term = System.Math.Pow(1 - p, n);
        double sum = term;
        for (int i = 1; i <= m; i++)
        {
            term *= (double)(n - i + 1) / i * p / (1 - p);
            sum += term;
        }
        return System.Math.Max(0, 1 - sum);
    }

    // one parity row of a block. frame = the encoded picture, pieces of size piece bytes, the last one shorter and
    // counted as zero padded
    public static void Encode(ReadOnlySpan<byte> frame, int count, int blocks, int block, int row, int piece, Span<byte> into)
    {
        into.Slice(0, piece).Clear();
        int k = BlockSize(count, blocks, block);
        for (int j = 0; j < k; j++)
        {
            int index = j * blocks + block;
            int offset = index * piece;
            int length = System.Math.Min(piece, frame.Length - offset);
            if (length > 0)
                MultiplyAdd(into, frame.Slice(offset, length), Coefficient(row, j));
        }
    }

    // rebuild pieces in place at index * piece bytes; missing pieces and final padding must be zeroed
    // have marks received pieces and rows identifies parity rows; return false when parity rows are insufficient - xlinka
    public static bool Rebuild(Span<byte> frame, int count, int blocks, int block, int piece, ReadOnlySpan<bool> have,
        ReadOnlySpan<int> rows, ReadOnlySpan<int> parityOffsets, ReadOnlySpan<byte> parity, byte[] scratch)
    {
        int k = BlockSize(count, blocks, block);
        Span<int> missing = stackalloc int[MaxData];
        int e = 0;
        for (int j = 0; j < k; j++)
        {
            if (!have[j * blocks + block])
                missing[e++] = j;
        }
        if (e == 0)
            return true;
        if (rows.Length < e || e > MaxRows)
            return false;

        // syndromes: each chosen parity row less what the pieces that came contribute
        if (scratch.Length < e * piece)
            return false;
        for (int t = 0; t < e; t++)
        {
            var s = scratch.AsSpan(t * piece, piece);
            parity.Slice(parityOffsets[t], piece).CopyTo(s);
            for (int j = 0; j < k; j++)
            {
                if (!have[j * blocks + block])
                    continue;
                int offset = (j * blocks + block) * piece;
                MultiplyAdd(s, frame.Slice(offset, piece), Coefficient(rows[t], j));
            }
        }

        // the cauchy submatrix of the chosen rows and the missing columns, always invertible
        Span<byte> m = stackalloc byte[MaxRows * MaxRows];
        Span<byte> inv = stackalloc byte[MaxRows * MaxRows];
        for (int t = 0; t < e; t++)
        {
            for (int u = 0; u < e; u++)
            {
                m[t * e + u] = Coefficient(rows[t], missing[u]);
                inv[t * e + u] = (byte)(t == u ? 1 : 0);
            }
        }
        for (int col = 0; col < e; col++)
        {
            int pivot = col;
            while (pivot < e && m[pivot * e + col] == 0)
                pivot++;
            if (pivot == e)
                return false;
            if (pivot != col)
            {
                for (int u = 0; u < e; u++)
                {
                    (m[col * e + u], m[pivot * e + u]) = (m[pivot * e + u], m[col * e + u]);
                    (inv[col * e + u], inv[pivot * e + u]) = (inv[pivot * e + u], inv[col * e + u]);
                }
            }
            byte scale = Inverse(m[col * e + col]);
            for (int u = 0; u < e; u++)
            {
                m[col * e + u] = Multiply(m[col * e + u], scale);
                inv[col * e + u] = Multiply(inv[col * e + u], scale);
            }
            for (int t = 0; t < e; t++)
            {
                byte f = m[t * e + col];
                if (t == col || f == 0)
                    continue;
                for (int u = 0; u < e; u++)
                {
                    m[t * e + u] ^= Multiply(f, m[col * e + u]);
                    inv[t * e + u] ^= Multiply(f, inv[col * e + u]);
                }
            }
        }

        for (int u = 0; u < e; u++)
        {
            var target = frame.Slice((missing[u] * blocks + block) * piece, piece);
            target.Clear();
            for (int t = 0; t < e; t++)
                MultiplyAdd(target, scratch.AsSpan(t * piece, piece), inv[u * e + t]);
        }
        return true;
    }
}
