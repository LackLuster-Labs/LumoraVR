// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Text;

namespace Lumora.Audio;

// AIFF or AIFF-C from its chunk list walked by seeking, COMM = how samples are stored, SSND = where
// all big endian, 8 bit samples are signed too, rate is an 80 bit extended float of all things
internal static class AiffFormat
{
    private const int MaxChannels = 64;
    private const int MaxSampleRate = 768000;

    public static ClipLayout? TryRead(ClipByteReader reader, out string? error)
    {
        try
        {
            return Read(reader, out error);
        }
        catch (Exception ex)
        {
            error = $"this AIFF file could not be read ({ex.Message.TrimEnd('.')}).";
            return null;
        }
    }

    private static AiffLayout? Read(ClipByteReader reader, out string? error)
    {
        error = null;
        long length = reader.Length;
        Span<byte> head = stackalloc byte[12];
        if (reader.ReadAt(0, head) != 12 || !head[..4].SequenceEqual("FORM"u8))
        {
            error = "this is not an AIFF file.";
            return null;
        }
        bool extended = head[8..12].SequenceEqual("AIFC"u8);
        if (!extended && !head[8..12].SequenceEqual("AIFF"u8))
        {
            error = "this is not an AIFF file.";
            return null;
        }
        Span<byte> chunk = stackalloc byte[8];
        Span<byte> ssnd = stackalloc byte[8];
        Span<byte> comm = stackalloc byte[23 + 255];
        int commLength = -1;
        long dataOffset = -1, dataLength = 0;
        // the forms own size isnt trusted, a writer that couldnt seek back leaves it short or empty, so chunks get
        // walked to the files end and the first COMM and SSND count
        long position = 12;
        for (int guard = 0; guard < 100000 && position + 8 <= length; guard++)
        {
            reader.ReadAt(position, chunk);
            long size = BinaryPrimitives.ReadUInt32BigEndian(chunk[4..]);
            long body = position + 8;
            if (size > length - body)
                size = length - body;
            if (chunk[..4].SequenceEqual("COMM"u8) && commLength < 0)
            {
                commLength = reader.ReadAt(body, comm[..(int)Math.Min(size, comm.Length)]);
            }
            else if (chunk[..4].SequenceEqual("SSND"u8) && dataOffset < 0)
            {
                // a size of 0 is a lazy writer that never came back to fill it in, the sound runs to the end
                bool open = size == 0;
                if (open)
                    size = length - body;
                if (size >= 8 && reader.ReadAt(body, ssnd) == 8)
                {
                    long skip = BinaryPrimitives.ReadUInt32BigEndian(ssnd);
                    dataOffset = body + 8 + skip;
                    dataLength = size - 8 - skip;
                }
                if (open)
                    break;
            }
            long advance = 8 + size + (size & 1);
            position += advance;
        }

        if (commLength < 18)
        {
            error = "this AIFF file has no format chunk.";
            return null;
        }
        int channels = BinaryPrimitives.ReadInt16BigEndian(comm);
        long declared = BinaryPrimitives.ReadUInt32BigEndian(comm[2..]);
        int bits = BinaryPrimitives.ReadInt16BigEndian(comm[6..]);
        double rate = Extended(comm.Slice(8, 10));

        var encoding = AiffEncoding.BigInteger;
        int width = 0;
        if (extended && commLength >= 22 && !Compression(comm.Slice(18, 4), bits, ref encoding, ref width, out error, Name(comm[..commLength])))
            return null;

        if (channels <= 0 || channels > MaxChannels)
        {
            error = $"this AIFF file claims {channels} channels, which is not a sound.";
            return null;
        }
        if (!(rate >= 0.5) || rate > MaxSampleRate)
        {
            error = double.IsFinite(rate)
                ? $"this AIFF file claims a sample rate of {rate:0.##} Hz, which is not a sound."
                : "this AIFF file's sample rate can't be read.";
            return null;
        }
        if (width == 0)
        {
            // the width follows from the sample size unless the compression type fixed it
            if (bits < 1 || bits > 32)
            {
                error = $"this AIFF file is {bits} bit, and only 1 to 32 bit PCM can be read.";
                return null;
            }
            width = (bits + 7) / 8;
        }
        if (dataOffset < 0 || dataLength <= 0 || dataOffset >= length)
        {
            error = "this AIFF file has no audio in it.";
            return null;
        }

        long blockAlign = (long)channels * width;
        long available = Math.Min(dataLength, length - dataOffset) / blockAlign;
        long frames = declared > 0 ? Math.Min(declared, available) : available;
        if (frames <= 0)
        {
            error = "this AIFF file has no audio in it.";
            return null;
        }
        return new AiffLayout(channels, (int)Math.Round(rate), frames, dataOffset, encoding, width);
    }

    // AIFF-C compression types that are plain samples, anything else gets refused by name
    private static bool Compression(ReadOnlySpan<byte> type, int bits, ref AiffEncoding encoding, ref int width, out string? error, string? name)
    {
        error = null;
        string code = FourCc(type);
        switch (code)
        {
            case "NONE":
            case "twos":
                encoding = AiffEncoding.BigInteger;
                return true;
            case "sowt":
                encoding = AiffEncoding.LittleInteger;
                return true;
            case "in24":
            case "in32":
                encoding = AiffEncoding.BigInteger;
                width = code == "in24" ? 3 : 4;
                return true;
            case "42ni":
            case "23ni":
                // in24 and in32 with their bytes the other way round
                encoding = AiffEncoding.LittleInteger;
                width = code == "42ni" ? 3 : 4;
                return true;
            case "fl32":
            case "FL32":
                encoding = AiffEncoding.Float32;
                width = 4;
                return true;
            case "fl64":
            case "FL64":
                encoding = AiffEncoding.Float64;
                width = 8;
                return true;
            case "raw ":
                if (bits != 8)
                {
                    error = $"this AIFF-C file stores {bits} bit unsigned samples, and only 8 bit ones can be read.";
                    return false;
                }
                encoding = AiffEncoding.Unsigned8;
                width = 1;
                return true;
        }
        string what = code switch
        {
            "ulaw" or "ULAW" => "mu-law audio",
            "alaw" or "ALAW" => "A-law audio",
            "ima4" => "IMA ADPCM audio",
            "GSM " => "GSM audio",
            "Qclp" => "QCELP audio",
            _ => $"audio compressed as '{code.TrimEnd()}'" + (name != null ? $" ({name})" : ""),
        };
        error = $"this AIFF-C file holds {what}, which can't be read here; only uncompressed and float AIFF can.";
        return false;
    }

    // the compression type as text, or its bytes when they are not printable
    private static string FourCc(ReadOnlySpan<byte> type)
    {
        foreach (byte b in type)
        {
            if (b < 0x20 || b > 0x7E)
                return $"0x{BinaryPrimitives.ReadUInt32BigEndian(type):X8}";
        }
        return System.Text.Encoding.ASCII.GetString(type);
    }

    // the compression's own name from an AIFF-C COMM, printable and short, null when it has none
    private static string? Name(ReadOnlySpan<byte> comm)
    {
        if (comm.Length <= 22)
            return null;
        int count = Math.Min(comm[22], comm.Length - 23);
        var builder = new StringBuilder();
        foreach (byte b in comm.Slice(23, Math.Max(0, count)))
        {
            if (b >= 0x20 && b <= 0x7E && builder.Length < 40)
                builder.Append((char)b);
        }
        string text = builder.ToString().Trim();
        return text.Length > 0 ? text : null;
    }

    // IEEE 754 80 bit extended = sign, 15 bit exponent biased by 16383, 64 bit mantissa with its integer bit
    private static double Extended(ReadOnlySpan<byte> b)
    {
        int exponent = (b[0] & 0x7F) << 8 | b[1];
        ulong mantissa = BinaryPrimitives.ReadUInt64BigEndian(b[2..10]);
        if (exponent == 0 && mantissa == 0)
            return 0;
        if (exponent == 0x7FFF)
            return double.NaN;
        double value = Math.ScaleB(mantissa, exponent - 16383 - 63);
        return (b[0] & 0x80) != 0 ? -value : value;
    }
}
