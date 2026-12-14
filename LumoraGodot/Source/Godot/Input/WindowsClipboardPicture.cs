// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Photos;

namespace Lumora.Source.Godot.Input;

// PNG keeps alpha for browsers and chat apps, the two DIBs are for older stuff. an animated GIF also goes first as a
// file drop
// cos a file is the only form that pastes animated, ffs. under Wine all of it reaches the linux clipboard too -xlinka
public sealed class WindowsClipboardPicture : IClipboardImage
{
    private const uint CF_DIB = 8;
    private const uint CF_HDROP = 15;
    private const uint CF_DIBV5 = 17;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint BI_RGB = 0;
    private const uint BI_BITFIELDS = 3;
    private const uint LCS_sRGB = 0x73524742;
    private const uint LCS_GM_IMAGES = 4;
    private const uint DROPEFFECT_COPY = 1;
    private const int PixelsPerMeter = 2835;
    private const int OpenTries = 12;

    public static readonly LocaleText Busy = "Pictures.Clipboard.Busy".AsLocale("Another program has the clipboard open. Try again in a moment.");
    public static readonly LocaleText Refused = "Pictures.Clipboard.Refused".AsLocale("Windows wouldn't put it on the clipboard.");

    private readonly IntPtr _owner;

    // clipboard owner window, zero leaves it to the calling thread
    public WindowsClipboardPicture(IntPtr owner) => _owner = owner;

    public string? Unavailable => null;

    public bool Copy(ClipboardPicture picture, out string? problem)
    {
        // packed before the clipboard opens cos every other program waits while its open
        var formats = new List<(uint Format, byte[] Data)>();
        if (picture.AnimatedFile is { } file)
        {
            formats.Add((CF_HDROP, DropList(file)));
            formats.Add((RegisterClipboardFormat("FileNameW"), Wide(file)));
            formats.Add((RegisterClipboardFormat("Preferred DropEffect"), BitConverter.GetBytes(DROPEFFECT_COPY)));
        }
        formats.Add((RegisterClipboardFormat("PNG"), picture.Png));
        formats.Add((CF_DIBV5, DibV5(picture)));
        formats.Add((CF_DIB, Dib(picture)));
        return Put(formats, out problem);
    }

    private bool Put(List<(uint Format, byte[] Data)> formats, out string? problem)
    {
        if (!Open())
        {
            problem = Busy.Resolve();
            return false;
        }
        try
        {
            if (!EmptyClipboard())
            {
                problem = Refused.Resolve();
                return false;
            }
            foreach (var (format, data) in formats)
            {
                if (format != 0 && Set(format, data))
                    continue;
                // a half-written set pastes as something nobody copied, so empty it
                EmptyClipboard();
                problem = Refused.Resolve();
                return false;
            }
            problem = null;
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private bool Open()
    {
        for (int i = 0; i < OpenTries; i++)
        {
            if (OpenClipboard(_owner))
                return true;
            Thread.Sleep(15);
        }
        return false;
    }

    private static bool Set(uint format, byte[] data)
    {
        var handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)System.Math.Max(1, data.Length));
        if (handle == IntPtr.Zero)
            return false;
        var at = GlobalLock(handle);
        if (at == IntPtr.Zero)
        {
            GlobalFree(handle);
            return false;
        }
        Marshal.Copy(data, 0, at, data.Length);
        GlobalUnlock(handle);
        if (SetClipboardData(format, handle) != IntPtr.Zero)
            return true;
        // handle is still ours if the clipboard didn't take it
        GlobalFree(handle);
        return false;
    }

    // BITMAPV5HEADER, then BGRA rows bottom up with straight alpha
    internal static byte[] DibV5(ClipboardPicture picture)
    {
        const int Header = 124;
        int width = picture.Width;
        int height = picture.Height;
        int stride = width * 4;
        var dib = new byte[Header + stride * height];
        Put32(dib, 0, Header);
        Put32(dib, 4, (uint)width);
        Put32(dib, 8, (uint)height);
        Put16(dib, 12, 1);
        Put16(dib, 14, 32);
        Put32(dib, 16, BI_BITFIELDS);
        Put32(dib, 20, (uint)(stride * height));
        Put32(dib, 24, PixelsPerMeter);
        Put32(dib, 28, PixelsPerMeter);
        Put32(dib, 40, 0x00FF0000);
        Put32(dib, 44, 0x0000FF00);
        Put32(dib, 48, 0x000000FF);
        Put32(dib, 52, 0xFF000000);
        Put32(dib, 56, LCS_sRGB);
        Put32(dib, 108, LCS_GM_IMAGES);
        var rgba = picture.Rgba;
        for (int y = 0; y < height; y++)
        {
            int from = y * stride;
            int to = Header + (height - 1 - y) * stride;
            for (int x = 0; x < stride; x += 4)
            {
                dib[to + x] = rgba[from + x + 2];
                dib[to + x + 1] = rgba[from + x + 1];
                dib[to + x + 2] = rgba[from + x];
                dib[to + x + 3] = rgba[from + x + 3];
            }
        }
        return dib;
    }

    // BITMAPINFOHEADER, BGR rows bottom up padded to four bytes, clear pixels flattened since nothing reading this keeps alpha
    internal static byte[] Dib(ClipboardPicture picture)
    {
        const int Header = 40;
        int width = picture.Width;
        int height = picture.Height;
        int stride = (width * 3 + 3) & ~3;
        var dib = new byte[Header + stride * height];
        Put32(dib, 0, Header);
        Put32(dib, 4, (uint)width);
        Put32(dib, 8, (uint)height);
        Put16(dib, 12, 1);
        Put16(dib, 14, 24);
        Put32(dib, 16, BI_RGB);
        Put32(dib, 20, (uint)(stride * height));
        Put32(dib, 24, PixelsPerMeter);
        Put32(dib, 28, PixelsPerMeter);
        var flat = PictureBytes.HasClear(picture.Rgba) ? PictureBytes.OnWhite(picture.Rgba) : picture.Rgba;
        for (int y = 0; y < height; y++)
        {
            int from = y * width * 4;
            int to = Header + (height - 1 - y) * stride;
            for (int x = 0; x < width; x++)
            {
                dib[to + x * 3] = flat[from + x * 4 + 2];
                dib[to + x * 3 + 1] = flat[from + x * 4 + 1];
                dib[to + x * 3 + 2] = flat[from + x * 4];
            }
        }
        return dib;
    }

    // DROPFILES then the path in UTF-16 with two terminators, one ends the name and one ends the list
    internal static byte[] DropList(string path)
    {
        var name = Encoding.Unicode.GetBytes(path + "\0\0");
        var drop = new byte[20 + name.Length];
        Put32(drop, 0, 20);
        Put32(drop, 16, 1);
        Buffer.BlockCopy(name, 0, drop, 20, name.Length);
        return drop;
    }

    private static byte[] Wide(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static void Put32(byte[] buffer, int at, uint value) => BitConverter.TryWriteBytes(buffer.AsSpan(at, 4), value);

    private static void Put16(byte[] buffer, int at, ushort value) => BitConverter.TryWriteBytes(buffer.AsSpan(at, 2), value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr data);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);
}
