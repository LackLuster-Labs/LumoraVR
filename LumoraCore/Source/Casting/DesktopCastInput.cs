// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Desktop;
using Lumora.Core.Localization;

namespace Lumora.Core.Casting;

// restore pixels beneath the pointer after grabbing so incremental capture cannot smear it - xlinka
public sealed class DesktopCastInput : IScreenCastInput
{
    private readonly DesktopCapture _capture;
    private int[] _versions = Array.Empty<int>();
    private byte[] _strip = Array.Empty<byte>();
    private byte[] _pointer = Array.Empty<byte>();
    private int _pointerVersion;
    private int _pointerWidth;
    private int _pointerHeight;
    private int _layout = -1;
    private int _width;
    private int _height;
    private int _drawnX = int.MinValue;
    private int _drawnY = int.MinValue;
    private bool _drawnVisible;
    private byte[] _under = Array.Empty<byte>();
    private int _underX, _underY, _underWidth, _underHeight;
    private bool _disposed;

    public DesktopCastInput(DesktopDisplay display)
    {
        Display = display;
        _capture = DesktopCaptures.Hold(display);
    }

    public DesktopDisplay Display { get; }

    public LocaleText Problem => _capture.Problem is { Length: > 0 } problem ? problem : LocaleText.Empty;

    public bool TryGrab(ref byte[] rgba, out int width, out int height, out bool changed)
    {
        width = 0;
        height = 0;
        changed = false;
        if (_disposed || !_capture.HasPicture)
            return false;
        int w = _capture.Width, h = _capture.Height, strips = _capture.StripCount;
        if (w <= 0 || h <= 0 || strips <= 0)
            return false;
        if (_capture.LayoutVersion != _layout || w != _width || h != _height || _versions.Length != strips)
        {
            _layout = _capture.LayoutVersion;
            _width = w;
            _height = h;
            _versions = new int[strips];
            _underWidth = 0;
            changed = true;
        }
        if (rgba.Length != w * h * 4)
        {
            rgba = new byte[w * h * 4];
            Array.Fill(_versions, 0);
            _underWidth = 0;
        }

        // the pointer comes off before the strips land so a strip under it is never copied with it on
        Restore(rgba);
        for (int i = 0; i < strips; i++)
        {
            int version = _versions[i];
            if (!_capture.TryCopy(i, ref version, ref _strip, out int sw, out int sh) || sw != w)
                continue;
            _versions[i] = version;
            int top = i * DesktopCapture.StripHeight;
            int rows = System.Math.Min(sh, h - top);
            if (rows <= 0)
                continue;
            Buffer.BlockCopy(_strip, 0, rgba, top * w * 4, rows * w * 4);
            changed = true;
        }

        int pointerVersion = _pointerVersion;
        if (_capture.TryCopy(IDesktopFrameSource.PointerLayer, ref pointerVersion, ref _pointer, out int pw, out int ph))
        {
            _pointerVersion = pointerVersion;
            _pointerWidth = pw;
            _pointerHeight = ph;
            changed = true;
        }
        bool visible = _capture.PointerVisible && _pointerWidth > 0;
        int px = _capture.PointerX, py = _capture.PointerY;
        if (visible != _drawnVisible || px != _drawnX || py != _drawnY)
            changed = true;
        _drawnVisible = visible;
        _drawnX = px;
        _drawnY = py;
        if (visible)
            DrawPointer(rgba, w, h, px, py);

        width = w;
        height = h;
        return true;
    }

    private void DrawPointer(byte[] rgba, int w, int h, int px, int py)
    {
        int x0 = System.Math.Max(0, px), y0 = System.Math.Max(0, py);
        int x1 = System.Math.Min(w, px + _pointerWidth), y1 = System.Math.Min(h, py + _pointerHeight);
        if (x0 >= x1 || y0 >= y1)
            return;
        _underX = x0;
        _underY = y0;
        _underWidth = x1 - x0;
        _underHeight = y1 - y0;
        int rowBytes = _underWidth * 4;
        if (_under.Length < rowBytes * _underHeight)
            _under = new byte[rowBytes * _underHeight];
        for (int y = y0; y < y1; y++)
        {
            int row = (y * w + x0) * 4;
            Buffer.BlockCopy(rgba, row, _under, (y - y0) * rowBytes, rowBytes);
            int from = ((y - py) * _pointerWidth + (x0 - px)) * 4;
            for (int x = 0; x < _underWidth; x++)
            {
                int s = from + x * 4, d = row + x * 4;
                int a = _pointer[s + 3];
                if (a == 0)
                    continue;
                if (a == 255)
                {
                    rgba[d] = _pointer[s];
                    rgba[d + 1] = _pointer[s + 1];
                    rgba[d + 2] = _pointer[s + 2];
                    continue;
                }
                int keep = 255 - a;
                rgba[d] = (byte)((_pointer[s] * a + rgba[d] * keep) / 255);
                rgba[d + 1] = (byte)((_pointer[s + 1] * a + rgba[d + 1] * keep) / 255);
                rgba[d + 2] = (byte)((_pointer[s + 2] * a + rgba[d + 2] * keep) / 255);
            }
        }
    }

    private void Restore(byte[] rgba)
    {
        if (_underWidth <= 0 || _width <= 0)
            return;
        int rowBytes = _underWidth * 4;
        for (int y = 0; y < _underHeight; y++)
            Buffer.BlockCopy(_under, y * rowBytes, rgba, ((_underY + y) * _width + _underX) * 4, rowBytes);
        _underWidth = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        DesktopCaptures.Release(_capture);
    }
}
