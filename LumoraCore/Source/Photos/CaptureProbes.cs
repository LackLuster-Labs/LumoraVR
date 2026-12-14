// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Text;

namespace Lumora.Core.Photos;

public interface ICaptureProbe
{
    bool Scan(CaptureScan scan);
}

// the runtimes own process list, no handles opened. the raw snapshot calls were zero garbage but scanners read
// them as process hunting, this costs ~800 KB every 4 s on the timer thread. under Wine it only sees the bloody
// prefix -xlinka
internal sealed class WindowsProcessProbe : ICaptureProbe
{
    public bool Scan(CaptureScan scan)
    {
        System.Diagnostics.Process[] all;
        try
        {
            all = System.Diagnostics.Process.GetProcesses();
        }
        catch (Exception)
        {
            return false;
        }
        foreach (var process in all)
        {
            try
            {
                scan.See(process.ProcessName);
            }
            catch (Exception)
            {
                // gone since the listing
            }
            finally
            {
                process.Dispose();
            }
        }
        return true;
    }
}

// read argv[0] because comm truncates names to 15 characters
// Wine must inspect the hosts /proc rather than only prefix processes - xlinka
internal sealed class ProcProbe : ICaptureProbe
{
    private readonly string _root;
    private readonly byte[] _bytes = new byte[512];
    private readonly char[] _chars = new char[512];

    public ProcProbe(string root) => _root = root;

    public bool Scan(CaptureScan scan)
    {
        if (!Directory.Exists(_root))
            return false;
        foreach (var dir in Directory.EnumerateDirectories(_root))
        {
            var id = Path.GetFileName(dir.AsSpan());
            if (id.Length == 0 || !IsNumber(id))
                continue;
            int length;
            try
            {
                using var handle = File.OpenHandle(Path.Join(dir, "cmdline"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                length = RandomAccess.Read(handle, _bytes, 0);
            }
            catch (Exception)
            {
                continue; // gone since the listing, or not ours to read
            }
            var first = _bytes.AsSpan(0, length);
            int nul = first.IndexOf((byte)0);
            if (nul >= 0)
                first = first[..nul];
            if (first.IsEmpty)
                continue;
            int count = Encoding.UTF8.GetChars(first, _chars);
            var name = _chars.AsSpan(0, count);
            int slash = name.LastIndexOfAny('/', '\\');
            if (slash >= 0)
                name = name[(slash + 1)..];
            // a program that rewrote its args into one line keeps them after a space
            int space = name.IndexOf(' ');
            if (space > 0)
                name = name[..space];
            scan.See(name);
        }
        return true;
    }

    private static bool IsNumber(ReadOnlySpan<char> text)
    {
        foreach (char c in text)
        {
            if (c is < '0' or > '9')
                return false;
        }
        return true;
    }
}

internal sealed class BothProbes : ICaptureProbe
{
    private readonly ICaptureProbe _first;
    private readonly ICaptureProbe _second;

    public BothProbes(ICaptureProbe first, ICaptureProbe second)
    {
        _first = first;
        _second = second;
    }

    public bool Scan(CaptureScan scan)
    {
        bool first = _first.Scan(scan);
        bool second;
        try
        {
            second = _second.Scan(scan);
        }
        catch (Exception)
        {
            second = false;
        }
        return first || second;
    }
}
