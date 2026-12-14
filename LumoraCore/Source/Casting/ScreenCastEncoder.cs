// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using FFmpeg.AutoGen;

namespace Lumora.Core.Casting;

// one H.264 encoder tuned for a picture on the wire as soon as it exists. no B frames, one frame in flight, a VBV
// of about two frames so a frame never runs far over its share, keyframes only when told or on the timer, and an
// intra sweep where the encoder has one
// ENCODE THREAD ONLY, nothing here is thread safe -xlinka
internal sealed unsafe class ScreenCastEncoder : IDisposable
{
    private AVCodecContext* _context;
    private AVFrame* _frame;
    private AVFrame* _upload;
    private AVPacket* _packet;
    private AVBufferRef* _device;
    private AVBufferRef* _frames;
    private long _pts;

    public string Name { get; }
    public int Width { get; }
    public int Height { get; }
    public int FrameRate { get; }
    public int Bitrate { get; private set; }

    // the encoder sweeps intra blocks across the picture instead of sending periodic keyframes, a viewer that lost a
    // frame is whole again within one sweep and needs no new picture
    public bool Refreshes { get; private set; }

    // takes a new bitrate without being reopened, still restarts with a keyframe
    public bool LiveBitrate { get; }

    // software frame to fill before Encode, NV12 or I420
    public AVFrame* Frame => _frame;

    // before filling Frame, the encoder can still be holding on to the last one and writing into it in place
    // corrupts that picture
    public bool MakeWritable() => _frame != null && ffmpeg.av_frame_make_writable(_frame) >= 0;

    private ScreenCastEncoder(string name, int width, int height, int frameRate, bool refresh)
    {
        Name = name;
        Width = width;
        Height = height;
        FrameRate = frameRate;
        Refreshes = refresh;
        LiveBitrate = name is "h264_nvenc" or "h264_qsv";
    }

    // the option that turns the sweep on, for the encoders that have one
    private static string? RefreshOption(string name) => name switch
    {
        "h264_nvenc" => "intra-refresh",
        "h264_qsv" => "int_ref_type",
        "h264_amf" => "intra_refresh_mb",
        _ => null,
    };

    public static ScreenCastEncoder? Open(string name, int width, int height, int frameRate, int bitrate, out string problem)
    {
        problem = string.Empty;
        var codec = ffmpeg.avcodec_find_encoder_by_name(name);
        if (codec == null)
        {
            problem = name + " is not in this build";
            return null;
        }
        // with the sweep first, an encoder or driver that refuses it or leaves the option unread opens again without
        if (RefreshOption(name) != null)
        {
            var sweeping = new ScreenCastEncoder(name, width, height, frameRate, true);
            if (sweeping.Start(codec, bitrate, out problem) && sweeping.Refreshes)
                return sweeping;
            sweeping.Dispose();
        }
        var encoder = new ScreenCastEncoder(name, width, height, frameRate, false);
        if (encoder.Start(codec, bitrate, out problem))
            return encoder;
        encoder.Dispose();
        return null;
    }

    private bool Start(AVCodec* codec, int bitrate, out string problem)
    {
        problem = string.Empty;
        bool vaapi = Name == "h264_vaapi";
        var software = Name == "libopenh264" ? AVPixelFormat.AV_PIX_FMT_YUV420P : AVPixelFormat.AV_PIX_FMT_NV12;

        _context = ffmpeg.avcodec_alloc_context3(codec);
        if (_context == null)
        {
            problem = "no codec context";
            return false;
        }
        var c = _context;
        c->width = Width;
        c->height = Height;
        c->time_base = new AVRational { num = 1, den = FrameRate };
        c->framerate = new AVRational { num = FrameRate, den = 1 };
        c->pix_fmt = vaapi ? AVPixelFormat.AV_PIX_FMT_VAAPI : software;
        c->max_b_frames = 0;
        // nvenc takes its sweep length from the gop, the others keep a keyframe every ten seconds as a last resort
        c->gop_size = Refreshes && Name == "h264_nvenc" ? FrameRate : FrameRate * 10;
        c->colorspace = AVColorSpace.AVCOL_SPC_BT709;
        c->color_primaries = AVColorPrimaries.AVCOL_PRI_BT709;
        c->color_trc = AVColorTransferCharacteristic.AVCOL_TRC_BT709;
        c->color_range = AVColorRange.AVCOL_RANGE_MPEG;
        c->flags |= ffmpeg.AV_CODEC_FLAG_LOW_DELAY;
        if (Name == "libopenh264")
            c->thread_count = System.Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        ApplyRate(bitrate);

        if (vaapi && !StartVaapi(software, out problem))
            return false;

        AVDictionary* options = null;
        try
        {
            SetOptions(&options);
            int result = ffmpeg.avcodec_open2(_context, codec, &options);
            if (result < 0)
            {
                problem = ScreenCastCodecs.Describe(result);
                return false;
            }
            // an option the encoder did not take is left in the dictionary
            if (Refreshes && ffmpeg.av_dict_get(options, RefreshOption(Name), null, 0) != null)
                Refreshes = false;
        }
        finally
        {
            ffmpeg.av_dict_free(&options);
        }

        _frame = ffmpeg.av_frame_alloc();
        _frame->width = Width;
        _frame->height = Height;
        _frame->format = (int)software;
        _frame->colorspace = AVColorSpace.AVCOL_SPC_BT709;
        _frame->color_range = AVColorRange.AVCOL_RANGE_MPEG;
        if (ffmpeg.av_frame_get_buffer(_frame, 32) < 0)
        {
            problem = "no frame buffer";
            return false;
        }
        if (vaapi)
            _upload = ffmpeg.av_frame_alloc();
        _packet = ffmpeg.av_packet_alloc();
        return true;
    }

    private void SetOptions(AVDictionary** options)
    {
        switch (Name)
        {
            case "h264_nvenc":
                Set(options, "preset", "p4");
                Set(options, "tune", "ull");
                Set(options, "rc", "cbr");
                Set(options, "zerolatency", "1");
                Set(options, "delay", "0");
                Set(options, "forced-idr", "1");
                if (Refreshes)
                    Set(options, "intra-refresh", "1");
                Set(options, "no-scenecut", "1");
                break;
            case "h264_amf":
                Set(options, "usage", "ultralowlatency");
                Set(options, "rc", "cbr");
                Set(options, "quality", "speed");
                Set(options, "forced_idr", "1");
                // macroblocks a frame so one sweep takes a second
                if (Refreshes)
                    Set(options, "intra_refresh_mb", (((Width + 15) / 16 * ((Height + 15) / 16) + FrameRate - 1) / FrameRate).ToString());
                break;
            case "h264_qsv":
                Set(options, "preset", "veryfast");
                Set(options, "async_depth", "1");
                Set(options, "look_ahead", "0");
                Set(options, "forced_idr", "1");
                if (Refreshes)
                {
                    Set(options, "int_ref_type", "vertical");
                    Set(options, "int_ref_cycle_size", FrameRate.ToString());
                    Set(options, "recovery_point_sei", "1");
                }
                break;
            case "h264_mf":
                Set(options, "scenario", "display_remoting");
                Set(options, "rate_control", "cbr");
                Set(options, "hw_encoding", "1");
                break;
            case "h264_vaapi":
                Set(options, "rc_mode", "CBR");
                Set(options, "async_depth", "1");
                break;
            case "h264_videotoolbox":
                Set(options, "realtime", "1");
                Set(options, "allow_sw", "1");
                break;
            case "libopenh264":
                Set(options, "rc_mode", "bitrate");
                Set(options, "allow_skip_frames", "1");
                Set(options, "profile", "constrained_baseline");
                break;
        }
    }

    private static void Set(AVDictionary** options, string key, string value) => ffmpeg.av_dict_set(options, key, value, 0);

    // vaapi only takes frames in its own surfaces, the converted NV12 frame is uploaded per frame
    private bool StartVaapi(AVPixelFormat software, out string problem)
    {
        problem = string.Empty;
        AVBufferRef* device = null;
        int result = ffmpeg.av_hwdevice_ctx_create(&device, AVHWDeviceType.AV_HWDEVICE_TYPE_VAAPI, null, null, 0);
        if (result < 0)
        {
            problem = "no vaapi device: " + ScreenCastCodecs.Describe(result);
            return false;
        }
        _device = device;
        _frames = ffmpeg.av_hwframe_ctx_alloc(_device);
        if (_frames == null)
        {
            problem = "no vaapi frames";
            return false;
        }
        var frames = (AVHWFramesContext*)_frames->data;
        frames->format = AVPixelFormat.AV_PIX_FMT_VAAPI;
        frames->sw_format = software;
        frames->width = Width;
        frames->height = Height;
        frames->initial_pool_size = 4;
        result = ffmpeg.av_hwframe_ctx_init(_frames);
        if (result < 0)
        {
            problem = "vaapi frames refused: " + ScreenCastCodecs.Describe(result);
            return false;
        }
        _context->hw_frames_ctx = ffmpeg.av_buffer_ref(_frames);
        return true;
    }

    private void ApplyRate(int bitrate)
    {
        Bitrate = System.Math.Max(ScreenCastPreset.FloorBitrate, bitrate);
        _context->bit_rate = Bitrate;
        _context->rc_max_rate = Bitrate;
        _context->rc_buffer_size = (int)System.Math.Min(int.MaxValue, (long)Bitrate * 2 / System.Math.Max(1, FrameRate));
    }

    // only for LiveBitrate encoders, they pick it up on the next frame and make it a keyframe
    public void SetBitrate(int bitrate)
    {
        if (_context != null && LiveBitrate)
            ApplyRate(bitrate);
    }

    // encodes Frame and appends every packet it gives back into output from offset 0, returns the byte count, 0 when
    // the encoder held the frame, -1 when it broke
    public int Encode(bool keyframe, ref byte[] output, out bool isKeyframe)
    {
        isKeyframe = false;
        if (_context == null)
            return -1;
        var send = _frame;
        _frame->pts = _pts++;
        _frame->pict_type = keyframe ? AVPictureType.AV_PICTURE_TYPE_I : AVPictureType.AV_PICTURE_TYPE_NONE;
        if (_upload != null)
        {
            ffmpeg.av_frame_unref(_upload);
            if (ffmpeg.av_hwframe_get_buffer(_frames, _upload, 0) < 0 || ffmpeg.av_hwframe_transfer_data(_upload, _frame, 0) < 0)
                return -1;
            _upload->pts = _frame->pts;
            _upload->pict_type = _frame->pict_type;
            send = _upload;
        }
        int result = ffmpeg.avcodec_send_frame(_context, send);
        if (result < 0)
            return -1;
        int length = 0;
        while (true)
        {
            result = ffmpeg.avcodec_receive_packet(_context, _packet);
            if (result < 0)
                break;
            int size = _packet->size;
            if (output.Length < length + size)
                Array.Resize(ref output, System.Math.Max(length + size, output.Length * 2));
            new ReadOnlySpan<byte>(_packet->data, size).CopyTo(output.AsSpan(length));
            length += size;
            if ((_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0)
                isKeyframe = true;
            ffmpeg.av_packet_unref(_packet);
        }
        // EAGAIN means more input wanted, anything else apart from drained is a broken encoder
        return result == ffmpeg.AVERROR(ffmpeg.EAGAIN) || result == ffmpeg.AVERROR_EOF ? length : (length > 0 ? length : -1);
    }

    public void Dispose()
    {
        if (_packet != null)
        {
            var packet = _packet;
            ffmpeg.av_packet_free(&packet);
            _packet = null;
        }
        if (_frame != null)
        {
            var frame = _frame;
            ffmpeg.av_frame_free(&frame);
            _frame = null;
        }
        if (_upload != null)
        {
            var upload = _upload;
            ffmpeg.av_frame_free(&upload);
            _upload = null;
        }
        if (_context != null)
        {
            var context = _context;
            ffmpeg.avcodec_free_context(&context);
            _context = null;
        }
        if (_frames != null)
        {
            var frames = _frames;
            ffmpeg.av_buffer_unref(&frames);
            _frames = null;
        }
        if (_device != null)
        {
            var device = _device;
            ffmpeg.av_buffer_unref(&device);
            _device = null;
        }
    }
}
