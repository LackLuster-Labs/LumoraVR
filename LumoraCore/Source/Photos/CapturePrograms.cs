// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Photos;

public static class CapturePrograms
{
    public enum Kind : byte
    {
        None,
        Obs,
        Capturing,
    }

    private static readonly (string Name, Kind Kind)[] Known =
    {
        ("obs64", Kind.Obs),
        ("obs32", Kind.Obs),
        ("obs", Kind.Obs),
        // started for a file recording and closed when the file ends, by every program built on the same core
        ("obs-ffmpeg-mux", Kind.Capturing),
    };

    public static Kind Classify(ReadOnlySpan<char> processName)
    {
        var name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        foreach (var (known, kind) in Known)
        {
            if (name.Equals(known, StringComparison.OrdinalIgnoreCase))
                return kind;
        }
        return Kind.None;
    }
}

// keep only recognised process matches to avoid allocations beyond probe reads - xlinka
public sealed class CaptureScan
{
    public bool ObsOpen { get; private set; }

    public CaptureState Strongest { get; private set; }

    public int Looked { get; private set; }

    public void Reset()
    {
        ObsOpen = false;
        Strongest = CaptureState.None;
        Looked = 0;
    }

    public void See(ReadOnlySpan<char> processName)
    {
        Looked++;
        switch (CapturePrograms.Classify(processName))
        {
            case CapturePrograms.Kind.Obs:
                ObsOpen = true;
                break;
            case CapturePrograms.Kind.Capturing:
                Strongest = CaptureState.Recording;
                break;
        }
    }
}
