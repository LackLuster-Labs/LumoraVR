// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Lumora.Audio;

public static class AudioDecoders
{
    // decoded whole at or under this, 30 s of 48 kHz stereo which is 11.5 MB of floats, past it the clip streams from
    // its file
    // streamed = 1.1 to 1.8 MB of buffers and 2 to 6 ms decode per second of sound while playing
    // decoded = 0.38 MB per second of sound, free to play, any number of players read it with no start wait -xlinka
    public const int StreamAboveSamples = 48000 * 2 * 30;

    // frame positions are ints, at 48 kHz they run out a bit past 12 hours
    public const double MaxClipSeconds = 12 * 3600;

    // largest file a clip plays from, a cloud save reads an asset whole into one array
    public const long MaxStreamedSourceBytes = int.MaxValue;

    // cap on a source read into memory, decoded whole or streamed with no file to read from
    public const long MaxSourceBytes = 512L * 1024L * 1024L;

    public static bool IsSupportedExtension(string? extension)
        => Identify(extension) != ClipFormat.Unknown;

    public static bool TryDecode(Stream file, string? extensionOrMime, long maxSamples, out AudioClipData? clip, out string? error)
    {
        clip = null;
        error = null;

        if (file == null)
        {
            error = "there was no audio data to decode.";
            return false;
        }

        try
        {
            if (file.CanSeek && file.Length > MaxSourceBytes)
            {
                error = "this file is far too large to load as a clip.";
                return false;
            }

            if (file is MemoryStream memory && memory.TryGetBuffer(out var existing))
            {
                return TryDecode(new ReadOnlyMemory<byte>(existing.Array!, existing.Offset, existing.Count), extensionOrMime, maxSamples, out clip, out error);
            }

            using var copy = file.CanSeek ? new MemoryStream((int)Math.Min(file.Length, int.MaxValue)) : new MemoryStream();
            file.CopyTo(copy);
            var bytes = copy.GetBuffer();
            return TryDecode(new ReadOnlyMemory<byte>(bytes, 0, (int)copy.Length), extensionOrMime, maxSamples, out clip, out error);
        }
        catch (Exception ex)
        {
            error = $"the audio data could not be read: {ex.Message}";
            return false;
        }
    }

    public static bool TryDecode(ReadOnlyMemory<byte> bytes, string? extensionOrMime, long maxSamples, out AudioClipData? clip, out string? error)
    {
        clip = null;
        error = null;

        if (bytes.Length == 0)
        {
            error = "the file is empty.";
            return false;
        }

        if (bytes.Length > MaxSourceBytes)
        {
            error = "this file is far too large to load as a clip.";
            return false;
        }

        int cap = (int)Math.Clamp(maxSamples, 1, Array.MaxLength);

        // content first, hint second. the hint is a URL path ending and content-addressed stores have no extension
        var format = Sniff(bytes.Span, out long start);
        if (format == ClipFormat.Unknown)
            format = Identify(extensionOrMime);

        try
        {
            switch (format)
            {
                case ClipFormat.Wav:
                    return TryDecodeWav(bytes.Span, cap, out clip, out error);
                case ClipFormat.Ogg:
                    {
                        string? vorbis;
                        try
                        {
                            if (TryDecodeOgg(bytes, cap, out clip, out vorbis))
                                return true;
                        }
                        catch (Exception ex)
                        {
                            vorbis = $"the audio could not be decoded: {ex.Message}";
                        }
                        // a grouped file can carry its Opus stream after another one
                        if (TryDecodeLayout(bytes, ClipFormat.Opus, 0, cap, out clip, out _))
                            return true;
                        error = vorbis;
                        return false;
                    }
                case ClipFormat.Mp3:
                    return TryDecodeMp3(bytes, cap, out clip, out error);
                case ClipFormat.Flac:
                case ClipFormat.Aiff:
                case ClipFormat.Mp4:
                case ClipFormat.Adts:
                case ClipFormat.Opus:
                    return TryDecodeLayout(bytes, format, start, cap, out clip, out error);
                default:
                    error = NotAudio;
                    return false;
            }
        }
        catch (Exception ex)
        {
            error = $"the audio could not be decoded: {ex.Message}";
            return false;
        }
    }

    // format, channels, rate and length from the headers only
    // leaves the stream open, positioned wherever the probe stopped
    public static bool TryProbe(Stream stream, string? extensionOrMime, out ClipProbe? probe, out string? error)
    {
        probe = null;
        error = null;
        try
        {
            if (!stream.CanSeek)
            {
                error = "the audio data cannot be read in place.";
                return false;
            }
            var reader = new ClipByteReader(stream);
            if (reader.Length == 0)
            {
                error = "the file is empty.";
                return false;
            }
            var format = Sniff(reader, out long start);
            if (format == ClipFormat.Unknown)
                format = Identify(extensionOrMime);

            switch (format)
            {
                case ClipFormat.Flac:
                case ClipFormat.Aiff:
                case ClipFormat.Mp4:
                case ClipFormat.Adts:
                case ClipFormat.Opus:
                    {
                        var layout = ReadLayout(format, reader, start, out error);
                        if (layout == null)
                            return false;
                        probe = new ClipProbe(format, layout, stream.Length);
                        return true;
                    }
                case ClipFormat.Wav:
                    {
                        if (!WavLayout.TryRead(reader, out var layout, out error))
                            return false;
                        probe = new ClipProbe(format, layout.Channels, layout.SampleRate, layout.Frames, stream.Length, layout, null);
                        return true;
                    }
                case ClipFormat.Ogg:
                    {
                        var pages = OggPageIndex.Build(reader, out error);
                        if (pages == null)
                        {
                            // a grouped file can carry its Opus stream after another one
                            if (ReadLayout(ClipFormat.Opus, reader, 0, out _) is not { } opus)
                                return false;
                            probe = new ClipProbe(ClipFormat.Opus, opus, stream.Length);
                            error = null;
                            return true;
                        }
                        probe = new ClipProbe(format, pages.Channels, pages.SampleRate, pages.Frames, stream.Length, default, null, pages);
                        return true;
                    }
                case ClipFormat.Mp3:
                    {
                        var index = MpegFrameIndex.Build(reader, out error);
                        if (index == null)
                            return false;
                        if (index.OutputFrames <= 0)
                        {
                            error = "this MP3 decoded to nothing.";
                            return false;
                        }
                        probe = new ClipProbe(format, index.Channels, index.SampleRate, index.OutputFrames, stream.Length, default, index);
                        return true;
                    }
                default:
                    error = NotAudio;
                    return false;
            }
        }
        catch (Exception ex)
        {
            error = $"the audio could not be read: {ex.Message}";
            return false;
        }
    }

    // null if this length may load, else the reason
    public static string? Refusal(ClipProbe probe)
    {
        double seconds = probe.Frames / (double)probe.SampleRate;
        if (seconds > MaxClipSeconds || probe.Frames > int.MaxValue)
            return $"this clip is {seconds / 3600.0:0.#} hours long, past the {MaxClipSeconds / 3600.0:0} hour clip limit.";
        if (probe.SourceBytes > MaxStreamedSourceBytes)
            return $"this file is {probe.SourceBytes / (1024.0 * 1024.0 * 1024.0):0.#} GB, past the {MaxStreamedSourceBytes / (1024.0 * 1024.0 * 1024.0):0} GB clip file limit.";
        return null;
    }

    // short clips decode whole, long ones stream from the file
    // takes the stream, reopen gives each player of a streamed clip its own stream
    public static bool TryLoad(Stream stream, string? extensionOrMime, Func<Task<Stream?>> reopen, out AudioClipData? clip, out string? error)
    {
        clip = null;
        error = null;
        using (stream)
        {
            if (!stream.CanSeek)
            {
                // a source that cannot seek is read once into memory, and every reader gets a view of that
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                if (copy.Length > MaxSourceBytes)
                {
                    error = "this file is far too large to load as a clip.";
                    return false;
                }
                var bytes = copy.ToArray();
                return TryLoad(new MemoryStream(bytes, writable: false), extensionOrMime,
                    () => Task.FromResult<Stream?>(new MemoryStream(bytes, writable: false)), out clip, out error);
            }

            if (!TryProbe(stream, extensionOrMime, out var probe, out string? probeError) || probe == null)
            {
                // the probe can't frame it but a short clip may still decode whole
                if (stream.Length <= MaxSourceBytes && ReadAll(stream) is { } whole
                    && TryDecode(new ReadOnlyMemory<byte>(whole), extensionOrMime, StreamAboveSamples, out clip, out error))
                    return true;
                error = probeError ?? error;
                return false;
            }

            if (Refusal(probe) is { } refusal)
            {
                error = refusal;
                return false;
            }

            if (probe.Frames * probe.Channels <= StreamAboveSamples && stream.Length <= MaxSourceBytes && ReadAll(stream) is { } bytes2)
            {
                // declared length can be shorter than the real one ffs so the whole decode gets 2x headroom
                return TryDecode(new ReadOnlyMemory<byte>(bytes2), extensionOrMime, StreamAboveSamples * 2L, out clip, out error);
            }

            clip = new AudioClipData(probe.Streamed(reopen));
            return true;
        }
    }

    private static byte[]? ReadAll(Stream stream)
    {
        stream.Position = 0;
        var bytes = new byte[stream.Length];
        int got = 0;
        while (got < bytes.Length)
        {
            int read = stream.Read(bytes, got, bytes.Length - got);
            if (read <= 0)
                break;
            got += read;
        }
        return got == bytes.Length ? bytes : null;
    }

    // FORMAT

    private static ClipFormat Identify(string? extensionOrMime)
    {
        if (string.IsNullOrWhiteSpace(extensionOrMime))
            return ClipFormat.Unknown;

        string hint = extensionOrMime.Trim().ToLowerInvariant();

        int semicolon = hint.IndexOf(';');
        if (semicolon >= 0)
            hint = hint.Substring(0, semicolon);

        int slash = hint.IndexOf('/');
        if (slash >= 0)
            hint = hint.Substring(slash + 1);

        // also handles a whole filename or a mime subtype with a dot in it
        int dot = hint.LastIndexOf('.');
        if (dot >= 0)
            hint = hint.Substring(dot + 1);

        hint = hint.Trim();

        // mp4 left out on purpose, a file named that is a video first and the sniff catches it anyway
        return hint switch
        {
            "wav" or "wave" or "x-wav" or "x-pn-wav" or "vnd.wave" => ClipFormat.Wav,
            "ogg" or "oga" or "vorbis" or "x-vorbis" => ClipFormat.Ogg,
            "mp3" or "mpeg" or "mpeg3" or "mpga" or "x-mpeg" => ClipFormat.Mp3,
            "flac" or "x-flac" => ClipFormat.Flac,
            "aif" or "aiff" or "aifc" or "x-aiff" => ClipFormat.Aiff,
            "m4a" or "m4b" or "x-m4a" => ClipFormat.Mp4,
            "aac" or "aacp" or "x-aac" => ClipFormat.Adts,
            "opus" => ClipFormat.Opus,
            _ => ClipFormat.Unknown,
        };
    }

    private const string NotAudio = "this is not a sound file that can be read here (WAV, AIFF, FLAC, Ogg Vorbis, Opus, MP3, AAC or M4A).";

    // format from the first bytes, start = past any ID3 tag. some FLAC and raw AAC files carry one too for some
    // fucking reason, not just MP3
    private static ClipFormat Sniff(ClipByteReader reader, out long start)
    {
        Span<byte> head = stackalloc byte[HeadBytes];
        int got = reader.ReadAt(0, head);
        var format = SniffHead(head[..got]);
        start = 0;
        if (format != ClipFormat.Mp3)
            return format;
        // some taggers leave several tags one after another
        long at = 0;
        for (int tags = 0; tags < MaxTags && Id3Length(head[..got]) is > 0 and var tag; tags++)
        {
            at += tag;
            got = reader.ReadAt(at, head);
            if (PastTag(head[..got]) is var past and not ClipFormat.Unknown)
            {
                start = at;
                return past;
            }
        }
        return format;
    }

    private static ClipFormat Sniff(ReadOnlySpan<byte> data, out long start)
    {
        var format = SniffHead(data[..Math.Min(data.Length, HeadBytes)]);
        start = 0;
        if (format != ClipFormat.Mp3)
            return format;
        long at = 0;
        for (int tags = 0; tags < MaxTags && at < data.Length && Id3Length(data[(int)at..]) is > 0 and var tag; tags++)
        {
            at += tag;
            if (at < data.Length && PastTag(data[(int)at..]) is var past and not ClipFormat.Unknown)
            {
                start = at;
                return past;
            }
        }
        return format;
    }

    private const int HeadBytes = 64;
    private const int MaxTags = 4;

    private static ClipFormat SniffHead(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 12 && Is(data, 0, "RIFF") && Is(data, 8, "WAVE"))
            return ClipFormat.Wav;

        if (data.Length >= 12 && Is(data, 0, "FORM") && (Is(data, 8, "AIFF") || Is(data, 8, "AIFC")))
            return ClipFormat.Aiff;

        if (data.Length >= 4 && Is(data, 0, "fLaC"))
            return ClipFormat.Flac;

        // first packet of the first page is OpusHead for Opus, anything else goes to the Vorbis reader to sort out
        if (data.Length >= 4 && Is(data, 0, "OggS"))
            return data.Length >= 27 && 27 + data[26] + 8 <= data.Length && Is(data, 27 + data[26], "OpusHead") ? ClipFormat.Opus : ClipFormat.Ogg;

        if (data.Length >= 8 && IsMp4Box(data))
            return ClipFormat.Mp4;

        if (data.Length >= 3 && Is(data, 0, "ID3"))
            return ClipFormat.Mp3;

        if (IsAdts(data))
            return ClipFormat.Adts;

        // bare MPEG frame = 11 set sync bits, version and layer left to the decoder
        if (data.Length >= 2 && data[0] == 0xFF && (data[1] & 0xE0) == 0xE0)
            return ClipFormat.Mp3;

        return ClipFormat.Unknown;
    }

    private static ClipFormat PastTag(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 4 && Is(data, 0, "fLaC"))
            return ClipFormat.Flac;
        return IsAdts(data) ? ClipFormat.Adts : ClipFormat.Unknown;
    }

    // twelve sync bits then layer 00, which an MPEG audio frame never has
    private static bool IsAdts(ReadOnlySpan<byte> data)
        => data.Length >= 2 && data[0] == 0xFF && (data[1] & 0xF6) == 0xF0;

    private static bool IsMp4Box(ReadOnlySpan<byte> data)
        => Is(data, 4, "ftyp") || Is(data, 4, "moov") || Is(data, 4, "mdat") || Is(data, 4, "wide") || Is(data, 4, "free") || Is(data, 4, "skip");

    // bytes of a leading ID3v2 tag incl its footer, 0 if none
    private static long Id3Length(ReadOnlySpan<byte> data)
    {
        if (data.Length < 10 || !Is(data, 0, "ID3") || ((data[6] | data[7] | data[8] | data[9]) & 0x80) != 0)
            return 0;
        long size = data[6] << 21 | data[7] << 14 | data[8] << 7 | data[9];
        return 10 + size + ((data[5] & 0x10) != 0 ? 10 : 0);
    }

    private static ClipLayout? ReadLayout(ClipFormat format, ClipByteReader reader, long start, out string? error)
    {
        var layout = format switch
        {
            ClipFormat.Flac => FlacFormat.TryRead(reader, start, out error),
            ClipFormat.Aiff => AiffFormat.TryRead(reader, out error),
            ClipFormat.Mp4 => Mp4Format.TryRead(reader, out error),
            ClipFormat.Adts => AdtsFormat.TryRead(reader, start, out error),
            ClipFormat.Opus => OpusFormat.TryRead(reader, out error),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
        if (layout == null)
            return null;
        if (layout.Frames <= 0 || layout.Channels <= 0 || layout.SampleRate <= 0)
        {
            error = $"this {layout.FormatName} file decoded to nothing.";
            return null;
        }
        return layout;
    }

    // short clip in one of the other formats, decoded whole by the same decoder that streams long ones
    private static bool TryDecodeLayout(ReadOnlyMemory<byte> bytes, ClipFormat format, long start, int maxSamples, out AudioClipData? clip,
        out string? error)
    {
        clip = null;
        var stream = AsStream(bytes);
        var layout = ReadLayout(format, new ClipByteReader(stream), start, out error);
        if (layout == null)
            return false;
        int channels = layout.Channels;
        long total = layout.Frames * channels;
        if (total > maxSamples)
        {
            error = PastHeld(total, channels, layout.SampleRate, maxSamples);
            return false;
        }
        var samples = new float[total];
        long got = 0;
        using (var decoder = layout.CreateDecoder(stream))
        {
            while (got < layout.Frames)
            {
                int read = decoder.Read(samples.AsSpan((int)(got * channels), (int)Math.Min(1L << 16, layout.Frames - got) * channels));
                if (read <= 0)
                    break;
                got += read;
            }
        }
        if (got == 0)
        {
            error = $"this {layout.FormatName} file decoded to nothing.";
            return false;
        }
        clip = new AudioClipData(got == layout.Frames ? samples : samples[..(int)(got * channels)], channels, layout.SampleRate, layout.ChannelMask);
        return true;
    }

    private static bool Is(ReadOnlySpan<byte> data, int offset, string tag)
    {
        if (offset + tag.Length > data.Length)
            return false;
        for (int i = 0; i < tag.Length; i++)
        {
            if (data[offset + i] != (byte)tag[i])
                return false;
        }
        return true;
    }

    // WAV
    // chunk list not a fixed header. LIST, fact, bext can all come before data so assume offset 44 and you play
    // fucking metadata as sound -xlinka

    private const ushort WaveFormatPcm = 1;
    private const ushort WaveFormatFloat = 3;
    private const ushort WaveFormatExtensible = 0xFFFE;

    // bits and float from the fmt chunk, no decode
    // false for anything but a PCM or float WAV this decoder reads
    public static bool TryGetWavFormat(ReadOnlySpan<byte> data, out int bitsPerSample, out bool isFloat)
    {
        bitsPerSample = 0;
        isFloat = false;
        if (!TryReadWavLayout(data, out var formatTag, out int channels, out _, out int sampleRate, out int bits, out _, out int dataLength))
            return false;
        if (channels <= 0 || channels > 64 || sampleRate <= 0 || sampleRate > 768000 || dataLength <= 0)
            return false;
        if (formatTag == WaveFormatFloat && bits == 32)
        {
            bitsPerSample = 32;
            isFloat = true;
            return true;
        }
        if (formatTag == WaveFormatPcm && bits is 8 or 16 or 24 or 32)
        {
            bitsPerSample = bits;
            return true;
        }
        return false;
    }

    // false if not RIFF WAVE or no fmt chunk, missing data chunk = negative dataOffset
    private static bool TryReadWavLayout(ReadOnlySpan<byte> data, out ushort formatTag, out int channels, out uint channelMask,
        out int sampleRate, out int bits, out int dataOffset, out int dataLength)
    {
        formatTag = 0;
        channels = 0;
        channelMask = 0;
        sampleRate = 0;
        bits = 0;
        dataOffset = -1;
        dataLength = 0;
        if (data.Length < 12 || !Is(data, 0, "RIFF") || !Is(data, 8, "WAVE"))
            return false;

        bool haveFormat = false;
        int position = 12;
        while (position + 8 <= data.Length)
        {
            long size = ReadUInt32(data, position + 4);
            int body = position + 8;
            // streamed or truncated writers leave a bollocks size past EOF, often 0xFFFFFFFF, so clamp to whats actually there
            if (size > data.Length - body)
                size = data.Length - body;

            if (Is(data, position, "fmt ") && size >= 16)
            {
                formatTag = ReadUInt16(data, body);
                channels = ReadUInt16(data, body + 2);
                sampleRate = (int)ReadUInt32(data, body + 4);
                bits = ReadUInt16(data, body + 14);
                haveFormat = true;

                // EXTENSIBLE buries the real tag in the first two bytes of the subformat GUID, channel mask right before it
                if (formatTag == WaveFormatExtensible && size >= 40)
                {
                    channelMask = ReadUInt32(data, body + 20);
                    formatTag = ReadUInt16(data, body + 24);
                }
            }
            else if (Is(data, position, "data"))
            {
                dataOffset = body;
                dataLength = (int)size;
            }

            // chunks are word aligned, pad byte not counted in size
            long advance = 8 + size + (size & 1);
            if (advance <= 0)
                break;
            position += (int)advance;
        }
        return haveFormat;
    }

    private static bool TryDecodeWav(ReadOnlySpan<byte> data, int maxSamples, out AudioClipData? clip, out string? error)
    {
        clip = null;
        error = null;

        if (data.Length < 12 || !Is(data, 0, "RIFF") || !Is(data, 8, "WAVE"))
        {
            error = "this is not a WAV file.";
            return false;
        }

        bool haveFormat = TryReadWavLayout(data, out ushort formatTag, out int channels, out uint channelMask, out int sampleRate, out int bits,
            out int dataOffset, out int dataLength);

        if (!haveFormat)
        {
            error = "this WAV has no format chunk.";
            return false;
        }
        if (dataOffset < 0 || dataLength <= 0)
        {
            error = "this WAV has no audio in it.";
            return false;
        }
        if (channels <= 0 || channels > 64)
        {
            error = $"this WAV claims {channels} channels, which is not a sound.";
            return false;
        }
        if (sampleRate <= 0 || sampleRate > 768000)
        {
            error = $"this WAV claims a sample rate of {sampleRate} Hz, which is not a sound.";
            return false;
        }

        bool isFloat = formatTag == WaveFormatFloat;
        if (formatTag != WaveFormatPcm && !isFloat)
        {
            error = $"this WAV holds compressed audio (format 0x{formatTag:X4}); only plain PCM and float WAV files can be read.";
            return false;
        }
        if (isFloat && bits != 32)
        {
            error = $"this WAV is {bits} bit float, and only 32 bit float is supported.";
            return false;
        }
        if (!isFloat && bits != 8 && bits != 16 && bits != 24 && bits != 32)
        {
            error = $"this WAV is {bits} bit, and only 8, 16, 24 and 32 bit PCM can be read.";
            return false;
        }

        int bytesPerSample = bits / 8;
        int total = dataLength / bytesPerSample;
        total -= total % channels;
        if (total <= 0)
        {
            error = "this WAV has no audio in it.";
            return false;
        }
        if (total > maxSamples)
        {
            error = PastHeld(total, channels, sampleRate, maxSamples);
            return false;
        }

        var samples = new float[total];
        var body2 = data.Slice(dataOffset, total * bytesPerSample);

        if (isFloat)
        {
            for (int i = 0; i < total; i++)
                samples[i] = BitConverter.Int32BitsToSingle((int)ReadUInt32(body2, i * 4));
        }
        else
        {
            switch (bits)
            {
                case 8:
                    // 8 bit WAV is unsigned, silence at 128
                    for (int i = 0; i < total; i++)
                        samples[i] = (body2[i] - 128) * (1f / 128f);
                    break;
                case 16:
                    for (int i = 0; i < total; i++)
                        samples[i] = (short)ReadUInt16(body2, i * 2) * (1f / 32768f);
                    break;
                case 24:
                    for (int i = 0; i < total; i++)
                    {
                        int at = i * 3;
                        int value = body2[at] | (body2[at + 1] << 8) | (body2[at + 2] << 16);
                        if ((value & 0x800000) != 0)
                            value |= unchecked((int)0xFF000000);
                        samples[i] = value * (1f / 8388608f);
                    }
                    break;
                default:
                    for (int i = 0; i < total; i++)
                        samples[i] = (int)ReadUInt32(body2, i * 4) * (1f / 2147483648f);
                    break;
            }
        }

        clip = new AudioClipData(samples, channels, sampleRate, channelMask);
        return true;
    }

    // OGG VORBIS

    private static bool TryDecodeOgg(ReadOnlyMemory<byte> bytes, int maxSamples, out AudioClipData? clip, out string? error)
    {
        clip = null;
        error = null;

        using var stream = AsStream(bytes);
        using var reader = new NVorbis.VorbisReader(stream, false);

        int channels = reader.Channels;
        int sampleRate = reader.SampleRate;
        if (channels <= 0 || sampleRate <= 0)
        {
            error = "this Ogg file has no audio stream in it.";
            return false;
        }

        long declared = reader.TotalSamples;
        if (declared > 0 && declared * channels > maxSamples)
        {
            error = PastHeld(declared * channels, channels, sampleRate, maxSamples);
            return false;
        }

        var accumulator = new SampleAccumulator(declared > 0 ? (int)Math.Min(declared * channels, maxSamples) : 0, maxSamples);

        // read count must be whole frames or the reader refuses it
        int span = 16384 - (16384 % channels);
        var buffer = new float[span];
        int read;
        while ((read = reader.ReadSamples(buffer, 0, span)) > 0)
        {
            if (!accumulator.Add(buffer, read))
            {
                error = PastHeld((long)maxSamples + 1, channels, sampleRate, maxSamples);
                return false;
            }
        }

        if (accumulator.Count < channels)
        {
            error = "this Ogg file decoded to nothing.";
            return false;
        }

        var decoded = accumulator.ToArray(channels);
        VorbisChannelOrder.ToUsual(decoded, channels);
        clip = new AudioClipData(decoded, channels, sampleRate);
        return true;
    }

    // MP3

    // decode frame by frame off the clips own index, same as a long clip plays
    // the whole-file decoder drops a fucking frame every time its reservoir ring wraps on a frame end, every 2048
    // frames at 192 kbps, every 512 at 40 kbps 32 kHz
    // free format has no index so only that still goes through the whole-file decoder
    private static bool TryDecodeMp3(ReadOnlyMemory<byte> bytes, int maxSamples, out AudioClipData? clip, out string? error)
    {
        clip = null;
        error = null;

        var stream = AsStream(bytes);
        var index = MpegFrameIndex.Build(new ClipByteReader(stream), out _);
        if (index == null)
            return TryDecodeMp3Whole(bytes, maxSamples, out clip, out error);

        long total = index.OutputFrames * index.Channels;
        if (index.OutputFrames <= 0)
        {
            error = "this MP3 decoded to nothing.";
            return false;
        }
        if (total > maxSamples)
        {
            error = PastHeld(total, index.Channels, index.SampleRate, maxSamples);
            return false;
        }
        var samples = new float[total];
        long got = 0;
        using (var decoder = new MpegClipDecoder(stream, index))
        {
            while (got < index.OutputFrames)
            {
                int read = decoder.Read(samples.AsSpan((int)(got * index.Channels)));
                if (read <= 0)
                    break;
                got += read;
            }
        }
        clip = new AudioClipData(got == index.OutputFrames ? samples : samples[..(int)(got * index.Channels)], index.Channels, index.SampleRate);
        return true;
    }

    private static bool TryDecodeMp3Whole(ReadOnlyMemory<byte> bytes, int maxSamples, out AudioClipData? clip, out string? error)
    {
        clip = null;
        error = null;

        using var stream = AsStream(bytes);
        using var file = new NLayer.MpegFile(stream);

        int channels = file.Channels;
        int sampleRate = file.SampleRate;
        if (channels <= 0 || sampleRate <= 0)
        {
            error = "this MP3 has no audio stream in it.";
            return false;
        }

        double seconds = file.Duration.TotalSeconds;
        if (seconds > 0.0 && seconds * sampleRate * channels > maxSamples)
        {
            error = PastHeld((long)(seconds * sampleRate * channels), channels, sampleRate, maxSamples);
            return false;
        }

        var accumulator = new SampleAccumulator(seconds > 0.0
            ? (int)Math.Min(seconds * sampleRate * channels, maxSamples)
            : 0, maxSamples);

        int span = 16384 - (16384 % channels);
        var buffer = new float[span];
        int read;
        while ((read = file.ReadSamples(buffer, 0, span)) > 0)
        {
            if (!accumulator.Add(buffer, read))
            {
                error = PastHeld((long)maxSamples + 1, channels, sampleRate, maxSamples);
                return false;
            }
        }

        if (accumulator.Count < channels)
        {
            error = "this MP3 decoded to nothing.";
            return false;
        }

        clip = new AudioClipData(accumulator.ToArray(channels), channels, sampleRate);
        return true;
    }

    // HELPERS

    private static string PastHeld(long samples, int channels, int sampleRate, long maxSamples)
        => $"this clip is {Minutes(samples, channels, sampleRate):0.#} minutes long, past the {Minutes(maxSamples, channels, sampleRate):0.#} minutes a clip can hold decoded.";

    private static MemoryStream AsStream(ReadOnlyMemory<byte> bytes)
        => MemoryMarshal.TryGetArray(bytes, out var segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(bytes.ToArray(), writable: false);

    private static double Minutes(long samples, int channels, int sampleRate)
        => samples / (double)channels / sampleRate / 60.0;

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset)
        => (ushort)(data[offset] | (data[offset + 1] << 8));

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset)
        => (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));

    private sealed class SampleAccumulator
    {
        private readonly int _max;
        private float[] _buffer;
        private int _count;

        public SampleAccumulator(int capacity, int max)
        {
            _max = max;
            _buffer = new float[Math.Clamp(capacity, Math.Min(8192, max), max)];
        }

        public int Count => _count;

        public bool Add(float[] source, int count)
        {
            if (count <= 0)
                return true;
            if ((long)_count + count > _max)
                return false;

            if (_count + count > _buffer.Length)
            {
                int size = _buffer.Length;
                while (size < _count + count)
                {
                    long doubled = (long)size * 2;
                    size = doubled >= _max ? _max : (int)doubled;
                }
                Array.Resize(ref _buffer, size);
            }

            Array.Copy(source, 0, _buffer, _count, count);
            _count += count;
            return true;
        }

        public float[] ToArray(int channels)
        {
            int trimmed = _count - (_count % channels);
            if (trimmed == _buffer.Length)
                return _buffer;
            var result = new float[trimmed];
            Array.Copy(_buffer, result, trimmed);
            return result;
        }
    }
}
