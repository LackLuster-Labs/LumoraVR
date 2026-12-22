// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Lumora.Audio.Wasapi;

namespace Lumora.Audio;

// where a copy of the sound for a streaming program can go: any Windows output, on linux any sink of the sound server.
// listing is a system call or a sound server round trip, Known is the last list read for anything that cant wait -xlinka
public static class StreamOutputs
{
    private static IReadOnlyList<AudioOutputEndpoint> _known = Array.Empty<AudioOutputEndpoint>();
    private static int _refreshing;

    public static bool Supported => OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid());

    public static IReadOnlyList<AudioOutputEndpoint> Known => Volatile.Read(ref _known);

    // blocks, on linux for a few round trips with the sound server
    public static IReadOnlyList<AudioOutputEndpoint> Enumerate()
    {
        IReadOnlyList<AudioOutputEndpoint> found = OperatingSystem.IsWindows() ? WasapiEndpoints.EnumerateOutputs()
            : Supported ? Pulse.PulseEndpoints.EnumerateOutputs()
            : Array.Empty<AudioOutputEndpoint>();
        Volatile.Write(ref _known, found);
        return found;
    }

    // Known again off this thread, one at a time
    public static void RefreshInBackground()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) != 0)
            return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                Enumerate();
            }
            finally
            {
                Volatile.Write(ref _refreshing, 0);
            }
        });
    }

    // null where nothing can play
    public static IAudioDeviceOutput? Open(string id)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        if (OperatingSystem.IsWindows())
            return new WasapiEndpointOutput(id);
        return Supported ? Pulse.PulseEndpoints.OpenOutput(id, NameOf(id)) : null;
    }

    private static string? NameOf(string id)
    {
        foreach (var output in Known)
        {
            if (string.Equals(output.Id, id, StringComparison.Ordinal))
                return output.Name;
        }
        return null;
    }
}
