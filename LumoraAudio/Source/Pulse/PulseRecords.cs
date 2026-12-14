// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Audio.Pulse;

// copied out of the server's structs while they were still valid
internal sealed class PulseSourceRecord
{
    public string Name = string.Empty;
    public uint Index;
    public string Description = string.Empty;
    public uint MonitorOfSink = PulseConstants.InvalidIndex;
    public string? MonitorOfSinkName;
    public string? DeviceClass;

    public bool IsMonitor => MonitorOfSink != PulseConstants.InvalidIndex;
}

internal sealed class PulseSinkInputRecord
{
    public uint Index;
    public uint Sink = PulseConstants.InvalidIndex;
    public string? ProcessId;
    public string? Application;
}

internal sealed class PulseServerRecord
{
    public string ServerName = string.Empty;
    public string ServerVersion = string.Empty;
    public string? DefaultSinkName;
    public string? DefaultSourceName;
}

internal readonly record struct PulseEndpointPlan(PulseSourceRecord? Source, AudioEndpointKind Kind);

internal readonly record struct PulseCaptureTarget(uint SinkInput, uint Sink, uint MonitorSource);

internal static class PulsePlanning
{
    // System audio first, then every output monitor, then every input, each in server order
    // System audio needs a server that can record one app at a time and at least one output to hear from
    public static List<PulseEndpointPlan> Endpoints(IReadOnlyList<PulseSourceRecord> sources, bool perApplication)
    {
        var plan = new List<PulseEndpointPlan>(sources.Count + 1);
        bool anyMonitor = false;
        for (int i = 0; i < sources.Count; i++)
            anyMonitor |= Usable(sources[i]) && sources[i].IsMonitor;
        if (perApplication && anyMonitor)
            plan.Add(new PulseEndpointPlan(null, AudioEndpointKind.SystemLoopback));
        for (int i = 0; i < sources.Count; i++)
        {
            if (Usable(sources[i]) && sources[i].IsMonitor)
                plan.Add(new PulseEndpointPlan(sources[i], AudioEndpointKind.OutputLoopback));
        }
        for (int i = 0; i < sources.Count; i++)
        {
            if (Usable(sources[i]) && !sources[i].IsMonitor)
                plan.Add(new PulseEndpointPlan(sources[i], AudioEndpointKind.Capture));
        }
        return plan;
    }

    private static bool Usable(PulseSourceRecord source) => !string.IsNullOrEmpty(source.Name);

    public static string DisplayName(PulseSourceRecord source)
        => string.IsNullOrWhiteSpace(source.Description) ? source.Name : source.Description.Trim();

    // every playing stream on the machine except our own, each read off the monitor of the output it plays on
    public static List<PulseCaptureTarget> Targets(IReadOnlyList<PulseSourceRecord> sources, IReadOnlyList<PulseSinkInputRecord> inputs, int ownProcess)
    {
        var monitors = new Dictionary<uint, uint>();
        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i].IsMonitor)
                monitors.TryAdd(sources[i].MonitorOfSink, sources[i].Index);
        }
        var targets = new List<PulseCaptureTarget>(inputs.Count);
        for (int i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            if (IsOwn(input, ownProcess) || !monitors.TryGetValue(input.Sink, out uint monitor))
                continue;
            targets.Add(new PulseCaptureTarget(input.Index, input.Sink, monitor));
        }
        return targets;
    }

    // libpulse fills in the process id itself so our own playback always carries our pid
    public static bool IsOwn(PulseSinkInputRecord input, int ownProcess)
        => input.ProcessId != null
           && int.TryParse(input.ProcessId.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)
           && pid == ownProcess;

    public static string DeviceId(PulseSourceRecord source) => "pulse:" + source.Name;

    public const string SystemDeviceId = "pulse:system";
}
