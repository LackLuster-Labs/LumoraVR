// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// a sound tracks first sample entry, the AAC setup from its elementary stream descriptor with ISO/IEC 14496-1
// descriptors and decoder specific info = AudioSpecificConfig, ALAC setup of an 'alac' entry, STREAMINFO of 'fLaC',
// Opus header of 'Opus'
// or why its sound cant be read, with the codec named
internal static class Mp4SoundEntry
{
    private static readonly uint Mp4a = Mp4Box.Tag("mp4a");
    private static readonly uint Alac = Mp4Box.Tag("alac");
    private static readonly uint Flac = Mp4Box.Tag("fLaC");
    private static readonly uint FlacSetup = Mp4Box.Tag("dfLa");
    private static readonly uint Opus = Mp4Box.Tag("Opus");
    private static readonly uint OpusSetup = Mp4Box.Tag("dOps");
    private static readonly uint Enca = Mp4Box.Tag("enca");
    private static readonly uint Esds = Mp4Box.Tag("esds");
    private static readonly uint Wave = Mp4Box.Tag("wave");

    private const int EsDescriptorTag = 3;
    private const int DecoderConfigTag = 4;
    private const int DecoderSpecificTag = 5;
    private const int MaxEsds = 1 << 16;

    private static readonly int[] AdtsRates = { 96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350 };

    // true with one of the setups, false with why not
    public static bool TryRead(ClipByteReader reader, Mp4Box stsd, string name, out AacConfig? aac, out AlacConfig? alac, out FlacStreamInfo? flac,
        out OpusHead? opus, out string? error)
    {
        aac = null;
        alac = null;
        flac = null;
        opus = null;
        error = null;
        if (!stsd.TryReadVersion(reader, out int stsdVersion, out _) || !Mp4Box.TryRead(reader, stsd.Body + 8, stsd.End, out var entry))
        {
            error = $"this {name} file's sound track describes no sound.";
            return false;
        }
        if (entry.Type == Enca)
        {
            error = $"this {name} holds protected sound, which can't be read here.";
            return false;
        }
        if (entry.Type == Alac)
        {
            alac = ReadAlac(reader, stsdVersion, entry, name, out error);
            return alac != null;
        }
        if (entry.Type == Flac)
        {
            flac = ReadFlac(reader, entry, name, out error);
            return flac != null;
        }
        if (entry.Type == Opus)
        {
            opus = ReadOpus(reader, entry, name, out error);
            return opus != null;
        }
        if (entry.Type != Mp4a)
        {
            error = $"this {name} holds {CodecName(entry.Type)} sound, which can't be read here.";
            return false;
        }
        aac = ReadAac(reader, stsdVersion, entry, name, out error);
        return aac != null;
    }

    private static AacConfig? ReadAac(ClipByteReader reader, int stsdVersion, Mp4Box entry, string name, out string? error)
    {
        error = null;

        // the sample entrys own 8 bytes then the sound description, its older second and third versions put 16 and 36
        // more bytes before the boxes because why make it simple
        Span<byte> fields = stackalloc byte[44];
        if (entry.Length < 28 || reader.ReadAt(entry.Body, fields[..28]) != 28)
        {
            error = $"this {name} file's sound track is damaged.";
            return null;
        }
        int version = fields[8] << 8 | fields[9];
        int channels = fields[16] << 8 | fields[17];
        int rate = (int)((uint)(fields[24] << 24 | fields[25] << 16 | fields[26] << 8 | fields[27]) >> 16);
        long boxes = entry.Body + 28;
        if (version == 1 && stsdVersion == 0)
        {
            boxes += 16;
        }
        else if (version == 2)
        {
            boxes += 36;
            if (reader.ReadAt(entry.Body + 28, fields[..16]) == 16)
            {
                double exact = BitConverter.Int64BitsToDouble((long)Be64(fields[4..]));
                rate = exact is > 0 and < 1e7 ? (int)Math.Round(exact) : 0;
                channels = (int)Be32(fields[12..]);
            }
        }

        if (!FindEsds(reader, boxes, entry.End, out var esds))
            return Guess(1, rate, channels, name, out error);

        var bytes = new byte[(int)Math.Min(esds.Length, MaxEsds)];
        if (reader.ReadAt(esds.Body, bytes) != bytes.Length
            || !TryParseEsds(bytes, Math.Min(4, bytes.Length), out int objectType, out int specificStart, out int specificLength))
        {
            error = $"this {name} file's sound setup is damaged.";
            return null;
        }

        switch (objectType)
        {
            case 0x40:
            case 0x66:
            case 0x67:
            case 0x68:
                {
                    if (specificLength == 0)
                        return Guess(objectType == 0x40 ? 1 : objectType - 0x66, rate, channels, name, out error);
                    return AacConfig.TryParse(bytes.AsSpan(specificStart, specificLength), out error);
                }
            case 0x69:
            case 0x6B:
                error = $"this {name} holds MP3 sound, which can't be read here.";
                return null;
            case 0xA5:
                error = $"this {name} holds AC-3 sound, which can't be read here.";
                return null;
            case 0xA6:
                error = $"this {name} holds E-AC-3 sound, which can't be read here.";
                return null;
            case 0xA9:
                error = $"this {name} holds DTS sound, which can't be read here.";
                return null;
            case 0xAD:
                error = $"this {name} holds Opus sound, which can't be read here.";
                return null;
            case 0xDD:
                error = $"this {name} holds Vorbis sound, which can't be read here.";
                return null;
            case 0xE1:
                error = $"this {name} holds QCELP sound, which can't be read here.";
                return null;
            default:
                error = $"this {name} holds sound of an unknown kind (object type 0x{objectType:X2}), which can't be read here.";
                return null;
        }
    }

    // the 24 byte config in the entrys own 'alac' box, a full box, or in the older layouts 'wave' box. the entrys
    // rate field isnt trusted, some fucking writers leave out its fixed point shift
    private static AlacConfig? ReadAlac(ClipByteReader reader, int stsdVersion, Mp4Box entry, string name, out string? error)
    {
        Span<byte> fields = stackalloc byte[28];
        if (entry.Length < 28 || reader.ReadAt(entry.Body, fields) != 28)
        {
            error = $"this {name} file's sound track is damaged.";
            return null;
        }
        int version = fields[8] << 8 | fields[9];
        long boxes = entry.Body + 28 + (version == 1 && stsdVersion == 0 ? 16 : version == 2 ? 36 : 0);
        if (!Mp4Box.TryFind(reader, boxes, entry.End, Alac, out var setup)
            && !(Mp4Box.TryFind(reader, boxes, entry.End, Wave, out var wave) && wave.TryFind(reader, Alac, out setup)))
        {
            error = $"this {name} file's ALAC sound has no decoder setup.";
            return null;
        }
        Span<byte> config = stackalloc byte[24];
        long at = setup.Length >= 28 ? setup.Body + 4 : setup.Body;
        if (reader.ReadAt(at, config) != 24)
        {
            error = $"this {name} file's ALAC setup is cut short.";
            return null;
        }
        return AlacConfig.TryParse(config, out error);
    }

    // the 'dfLa' box, a full box holding the streams metadata blocks, STREAMINFO first
    private static FlacStreamInfo? ReadFlac(ClipByteReader reader, Mp4Box entry, string name, out string? error)
    {
        error = null;
        Span<byte> block = stackalloc byte[8 + FlacStreamInfo.Length];
        if (!Mp4Box.TryFind(reader, entry.Body + 28, entry.End, FlacSetup, out var setup) || setup.Length < block.Length
            || reader.ReadAt(setup.Body, block) != block.Length)
        {
            error = $"this {name} file's FLAC sound has no decoder setup.";
            return null;
        }
        int length = block[5] << 16 | block[6] << 8 | block[7];
        if ((block[4] & 0x7F) != 0 || length < FlacStreamInfo.Length || !FlacStreamInfo.TryParse(block[8..], out var info)
            || info.SampleRate <= 0 || info.Channels > 8 || info.Bits < 4 || info.MaxBlock < 16)
        {
            error = $"this {name} file's FLAC setup is damaged.";
            return null;
        }
        return info;
    }

    // the 'dOps' box, the Opus headers fields, big endian
    private static OpusHead? ReadOpus(ClipByteReader reader, Mp4Box entry, string name, out string? error)
    {
        if (!Mp4Box.TryFind(reader, entry.Body + 28, entry.End, OpusSetup, out var setup) || setup.Length < 11 || setup.Length > 1024)
        {
            error = $"this {name} file's Opus sound has no decoder setup.";
            return null;
        }
        var body = new byte[setup.Length];
        if (reader.ReadAt(setup.Body, body) != body.Length)
        {
            error = $"this {name} file's Opus setup is cut short.";
            return null;
        }
        return OpusHead.TryParseBox(body, out error);
    }

    // an AAC entry with no setup of its own, the profile its object type names at the entrys rate and channels
    private static AacConfig? Guess(int profile, int rate, int channels, string name, out string? error)
    {
        int index = Array.IndexOf(AdtsRates, rate);
        if (index < 0 || channels is < 1 or > 8 || channels == 7)
        {
            error = $"this {name} file's AAC sound has no decoder setup.";
            return null;
        }
        return AacConfig.FromAdts(profile, index, channels == 8 ? 7 : channels, out error);
    }

    // inside the entry, or inside the older layout's 'wave' box
    private static bool FindEsds(ClipByteReader reader, long from, long end, out Mp4Box esds)
    {
        if (Mp4Box.TryFind(reader, from, end, Esds, out esds))
            return true;
        return Mp4Box.TryFind(reader, from, end, Wave, out var wave) && wave.TryFind(reader, Esds, out esds);
    }

    // the decoder config's object type and where its decoder specific info lies, from an ES descriptor or a bare
    // decoder config
    private static bool TryParseEsds(byte[] data, int from, out int objectType, out int specificStart, out int specificLength)
    {
        objectType = specificStart = specificLength = 0;
        int at = from;
        if (!TryDescriptor(data, ref at, data.Length, out int tag, out int body, out int end))
            return false;
        if (tag == EsDescriptorTag)
        {
            if (end - body < 3)
                return false;
            int flags = data[body + 2];
            int inner = body + 3;
            if ((flags & 0x80) != 0)
                inner += 2;
            if ((flags & 0x40) != 0)
                inner += 1 + (inner < end ? data[inner] : 0);
            if ((flags & 0x20) != 0)
                inner += 2;
            while (inner < end && TryDescriptor(data, ref inner, end, out tag, out int childBody, out int childEnd))
            {
                if (tag == DecoderConfigTag)
                    return TryDecoderConfig(data, childBody, childEnd, out objectType, out specificStart, out specificLength);
            }
            return false;
        }
        return tag == DecoderConfigTag && TryDecoderConfig(data, body, end, out objectType, out specificStart, out specificLength);
    }

    private static bool TryDecoderConfig(byte[] data, int body, int end, out int objectType, out int specificStart, out int specificLength)
    {
        objectType = specificStart = specificLength = 0;
        if (end - body < 13)
            return false;
        objectType = data[body];
        int inner = body + 13;
        while (inner < end && TryDescriptor(data, ref inner, end, out int tag, out int childBody, out int childEnd))
        {
            if (tag == DecoderSpecificTag)
            {
                specificStart = childBody;
                specificLength = childEnd - childBody;
                break;
            }
        }
        return true;
    }

    // one descriptor at at = a tag, a length in up to four bytes of seven bits each, the body. at moves past it
    private static bool TryDescriptor(byte[] data, ref int at, int limit, out int tag, out int body, out int end)
    {
        tag = body = end = 0;
        if (limit - at < 2)
            return false;
        tag = data[at++];
        int length = 0;
        for (int i = 0; i < 4; i++)
        {
            if (at >= limit)
                return false;
            int b = data[at++];
            length = length << 7 | (b & 0x7F);
            if ((b & 0x80) == 0)
                break;
        }
        body = at;
        end = length > limit - at ? limit : at + length;
        at = end;
        return true;
    }

    private static string CodecName(uint type)
    {
        string fourcc = Mp4Box.Name(type);
        return fourcc switch
        {
            "ac-3" => "AC-3",
            "ec-3" => "E-AC-3",
            "ac-4" => "AC-4",
            ".mp3" or "mp3 " => "MP3",
            "samr" => "AMR",
            "sawb" => "AMR-WB",
            "sevc" => "EVRC",
            "sqcp" or "Qclp" => "QCELP",
            "mha1" or "mha2" or "mhm1" or "mhm2" => "MPEG-H",
            "dtsc" or "dtsh" or "dtsl" or "dtse" or "dtsx" or "dtsy" => "DTS",
            "mlpa" => "TrueHD",
            "iamf" => "IAMF",
            "lpcm" or "sowt" or "twos" or "in24" or "in32" or "fl32" or "fl64" or "raw " or "NONE" or "ipcm" or "fpcm" => "uncompressed",
            "ulaw" => "mu-law",
            "alaw" => "A-law",
            "ima4" => "IMA ADPCM",
            "QDM2" or "QDMC" => "QDM2",
            "agsm" => "GSM",
            "spex" => "Speex",
            _ => $"'{fourcc.TrimEnd()}'",
        };
    }

    private static uint Be32(ReadOnlySpan<byte> b) => (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);

    private static ulong Be64(ReadOnlySpan<byte> b) => (ulong)Be32(b) << 32 | Be32(b[4..]);
}
