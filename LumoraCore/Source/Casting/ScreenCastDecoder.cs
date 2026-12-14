// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using FFmpeg.AutoGen;

namespace Lumora.Core.Casting;

// FFmpeg's own H.264 decoder in low delay mode, a picture out for every frame in. slice threads only, frame threads
// hold a picture back per thread. DECODE WORKER ONLY -xlinka
internal sealed unsafe class ScreenCastDecoder : IDisposable
{
    private AVCodecContext* _context;
    private AVFrame* _frame;
    private AVPacket* _packet;
    private readonly ScreenCastScaler _scaler = new();

    public static ScreenCastDecoder? Open(out string problem)
    {
        problem = string.Empty;
        var codec = ffmpeg.avcodec_find_decoder(AVCodecID.AV_CODEC_ID_H264);
        if (codec == null)
        {
            problem = "no h264 decoder in this build";
            return null;
        }
        var decoder = new ScreenCastDecoder();
        var c = ffmpeg.avcodec_alloc_context3(codec);
        decoder._context = c;
        if (c == null)
        {
            problem = "no codec context";
            return null;
        }
        c->flags |= ffmpeg.AV_CODEC_FLAG_LOW_DELAY;
        c->flags2 |= ffmpeg.AV_CODEC_FLAG2_FAST;
        c->thread_type = ffmpeg.FF_THREAD_SLICE;
        c->thread_count = System.Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
        int result = ffmpeg.avcodec_open2(c, codec, null);
        if (result < 0)
        {
            problem = ScreenCastCodecs.Describe(result);
            decoder.Dispose();
            return null;
        }
        decoder._frame = ffmpeg.av_frame_alloc();
        decoder._packet = ffmpeg.av_packet_alloc();
        return decoder;
    }

    // one access unit in, the picture it gives straight into picture. 1 = a new picture, 0 = none yet, -1 = the
    // decoder refused it and the chain is broken till the next keyframe
    public int Decode(byte[] data, int length, ScreenCastPicture picture)
    {
        if (_context == null || length <= 0)
            return -1;
        int result;
        fixed (byte* bytes = data)
        {
            _packet->data = bytes;
            _packet->size = length;
            result = ffmpeg.avcodec_send_packet(_context, _packet);
            _packet->data = null;
            _packet->size = 0;
        }
        if (result < 0 && result != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            return -1;
        int shown = 0;
        while (true)
        {
            result = ffmpeg.avcodec_receive_frame(_context, _frame);
            if (result < 0)
                break;
            bool corrupt = (_frame->flags & ffmpeg.AV_FRAME_FLAG_CORRUPT) != 0 || (_frame->decode_error_flags != 0);
            int width = _frame->width, height = _frame->height;
            if (!corrupt && width > 0 && height > 0)
            {
                var target = picture.Borrow(width, height);
                bool converted;
                fixed (byte* rgba = target)
                    converted = _scaler.ToRgba(_frame, rgba);
                if (converted)
                {
                    picture.Publish(target, width, height);
                    shown = 1;
                }
            }
            else if (corrupt)
            {
                shown = -1;
            }
            ffmpeg.av_frame_unref(_frame);
        }
        return shown;
    }

    public void Dispose()
    {
        _scaler.Dispose();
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
        if (_context != null)
        {
            var context = _context;
            ffmpeg.avcodec_free_context(&context);
            _context = null;
        }
    }
}
