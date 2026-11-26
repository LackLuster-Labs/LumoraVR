// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using FFmpeg.AutoGen;

namespace Lumora.Core.Casting;

// swscale between packed RGBA and the codec's planes, BT.709 limited range both ways so the far end gets the colours
// the near end had. one per thread, the context isnt shareable -xlinka
internal sealed unsafe class ScreenCastScaler : IDisposable
{
    private SwsContext* _context;
    private int _fromWidth, _fromHeight, _toWidth, _toHeight;
    private AVPixelFormat _from, _to;

    private bool Prepare(int fromWidth, int fromHeight, AVPixelFormat from, int toWidth, int toHeight, AVPixelFormat to)
    {
        if (_context != null && fromWidth == _fromWidth && fromHeight == _fromHeight && toWidth == _toWidth
            && toHeight == _toHeight && from == _from && to == _to)
            return true;
        Free();
        // point is fine for a straight copy or the decoder's way out, but into 4:2:0 it keeps one chroma sample of four
        // and coloured text gets ragged edges, bilinear averages them
        bool same = fromWidth == toWidth && fromHeight == toHeight;
        var flags = same && to == AVPixelFormat.AV_PIX_FMT_RGBA ? SwsFlags.SWS_POINT : SwsFlags.SWS_BILINEAR;
        _context = ffmpeg.sws_getContext(fromWidth, fromHeight, from, toWidth, toHeight, to, (int)flags, null, null, null);
        if (_context == null)
            return false;
        _fromWidth = fromWidth;
        _fromHeight = fromHeight;
        _toWidth = toWidth;
        _toHeight = toHeight;
        _from = from;
        _to = to;
        bool fromRgb = from == AVPixelFormat.AV_PIX_FMT_RGBA;
        bool toRgb = to == AVPixelFormat.AV_PIX_FMT_RGBA;
        if (fromRgb != toRgb)
        {
            var bt709 = Coefficients();
            ffmpeg.sws_setColorspaceDetails(_context, bt709, fromRgb ? 1 : 0, bt709, toRgb ? 1 : 0, 0, 1 << 16, 1 << 16);
        }
        return true;
    }

    private static int_array4 Coefficients()
    {
        int* table = ffmpeg.sws_getCoefficients(ffmpeg.SWS_CS_ITU709);
        var copy = new int_array4();
        for (uint i = 0; i < 4; i++)
            copy[i] = table[i];
        return copy;
    }

    // rgba packed, width * 4 a row, into the frame's planes at the frame's size
    public bool ToFrame(byte* rgba, int width, int height, AVFrame* frame)
    {
        if (!Prepare(width, height, AVPixelFormat.AV_PIX_FMT_RGBA, frame->width, frame->height, (AVPixelFormat)frame->format))
            return false;
        var source = new byte*[] { rgba, null, null, null };
        var sourceStride = new[] { width * 4, 0, 0, 0 };
        var planes = new byte*[] { frame->data[0], frame->data[1], frame->data[2], frame->data[3] };
        var strides = new[] { frame->linesize[0], frame->linesize[1], frame->linesize[2], frame->linesize[3] };
        return ffmpeg.sws_scale(_context, source, sourceStride, 0, height, planes, strides) > 0;
    }

    // the frame's planes into packed rgba at the frame's size
    public bool ToRgba(AVFrame* frame, byte* rgba)
    {
        if (!Prepare(frame->width, frame->height, (AVPixelFormat)frame->format, frame->width, frame->height, AVPixelFormat.AV_PIX_FMT_RGBA))
            return false;
        var source = new byte*[] { frame->data[0], frame->data[1], frame->data[2], frame->data[3] };
        var sourceStride = new[] { frame->linesize[0], frame->linesize[1], frame->linesize[2], frame->linesize[3] };
        var planes = new byte*[] { rgba, null, null, null };
        var strides = new[] { frame->width * 4, 0, 0, 0 };
        return ffmpeg.sws_scale(_context, source, sourceStride, 0, frame->height, planes, strides) > 0;
    }

    // packed rgba resized into packed rgba
    public bool Resize(byte* from, int fromWidth, int fromHeight, byte* to, int toWidth, int toHeight)
    {
        if (!Prepare(fromWidth, fromHeight, AVPixelFormat.AV_PIX_FMT_RGBA, toWidth, toHeight, AVPixelFormat.AV_PIX_FMT_RGBA))
            return false;
        var source = new byte*[] { from, null, null, null };
        var sourceStride = new[] { fromWidth * 4, 0, 0, 0 };
        var planes = new byte*[] { to, null, null, null };
        var strides = new[] { toWidth * 4, 0, 0, 0 };
        return ffmpeg.sws_scale(_context, source, sourceStride, 0, fromHeight, planes, strides) > 0;
    }

    private void Free()
    {
        if (_context != null)
            ffmpeg.sws_freeContext(_context);
        _context = null;
    }

    public void Dispose() => Free();
}
