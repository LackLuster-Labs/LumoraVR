// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Audio.Pulse;

// linux capture endpoints straight from the sound server, every input by its own name, every outputs monitor and
// System audio. the regular voice input hides real monitors from its device list for some fucking reason so streaming
// what the machine plays has to come through here -xlinka
public static class PulseEndpoints
{
    public const string SystemAudioName = "System audio";

    internal const string ApplicationName = "LumoraVR";
    internal const string StreamName = "Stream audio";
    internal const string StreamOutName = "Stream sound";

    // warnings and the server line go here, the audio lib has no logger of its own
    public static Action<string>? Warn { get; set; }
    public static Action<string>? Note { get; set; }

    public static string Server { get; private set; } = string.Empty;

    internal static void Report(string message) => Say(Warn, "PulseAudio: " + message);

    private static void Say(Action<string>? to, string message)
    {
        try
        {
            to?.Invoke(message);
        }
        catch
        {
        }
    }

    // empty off linux, without libpulse or with no server, the caller keeps its own voice input either way
    public static IReadOnlyList<IAudioEndpointInput> Enumerate()
    {
        if (!OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            return Array.Empty<IAudioEndpointInput>();
        var api = PulseApi.System;
        if (api == null)
        {
            Report($"{PulseApi.LibraryName} is not on this machine: no output monitors to stream from");
            return Array.Empty<IAudioEndpointInput>();
        }
        return Enumerate(api);
    }

    internal static IReadOnlyList<IAudioEndpointInput> Enumerate(PulseApi api)
    {
        try
        {
            using var connection = PulseConnection.Open(api, ApplicationName, 2000, null, out string? error);
            if (connection == null)
            {
                Report("no sound server answered: " + error);
                return Array.Empty<IAudioEndpointInput>();
            }
            var server = connection.ServerInfo(1000, null);
            var sources = connection.ListSources(1000, null);
            if (sources == null)
            {
                Report("the sound server would not list its sources");
                return Array.Empty<IAudioEndpointInput>();
            }

            var found = new List<IAudioEndpointInput>();
            int monitors = 0, inputs = 0;
            bool system = false;
            foreach (var plan in PulsePlanning.Endpoints(sources, api.HasMonitorStreams))
            {
                switch (plan.Kind)
                {
                    case AudioEndpointKind.SystemLoopback:
                        found.Add(new PulseSystemLoopback(api, SystemAudioName));
                        system = true;
                        break;
                    case AudioEndpointKind.OutputLoopback:
                        found.Add(new PulseSourceInput(api, plan.Source!, plan.Kind));
                        monitors++;
                        break;
                    default:
                        found.Add(new PulseSourceInput(api, plan.Source!, plan.Kind));
                        inputs++;
                        break;
                }
            }
            Server = server != null ? (server.ServerName + " " + server.ServerVersion).Trim() : string.Empty;
            Say(Note, $"Audio endpoints: {(Server.Length > 0 ? Server : "a PulseAudio server")}, {inputs} input(s), {monitors} output monitor(s)"
                      + (system ? ", system audio by application" : string.Empty));
            return found;
        }
        catch (Exception ex)
        {
            Report("could not list the audio endpoints: " + ex.Message);
            return Array.Empty<IAudioEndpointInput>();
        }
    }

    private static readonly IReadOnlyDictionary<string, string> NoLabels = new Dictionary<string, string>();

    // the servers own description of every output and input, keyed by the device name the lists carry. empty when
    // theres no server. blocks for a few round trips so keep it off anything drawing
    public static IReadOnlyDictionary<string, string> DeviceLabels()
    {
        if (!OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            return NoLabels;
        var api = PulseApi.System;
        return api != null ? DeviceLabels(api) : NoLabels;
    }

    internal static IReadOnlyDictionary<string, string> DeviceLabels(PulseApi api)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var connection = PulseConnection.Open(api, ApplicationName, 1500, null, out _);
            if (connection == null)
                return labels;
            var sinks = connection.ListSinks(1000, null);
            if (sinks != null)
            {
                foreach (var (name, description) in sinks)
                    Label(labels, name, description);
            }
            var sources = connection.ListSources(1000, null);
            if (sources != null)
            {
                foreach (var source in sources)
                    Label(labels, source.Name, source.Description);
            }
        }
        catch (Exception ex)
        {
            Report("could not read the device descriptions: " + ex.Message);
        }
        return labels;
    }

    private static void Label(Dictionary<string, string> labels, string name, string description)
    {
        if (!string.IsNullOrEmpty(name) && !string.IsNullOrWhiteSpace(description))
            labels[name] = description.Trim();
    }

    // the server's default sink, which is where our own output goes on "Default"
    // blocks for a round trip so never call it from the main thread. null when unknown
    public static string? DefaultSinkName()
    {
        if (!OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            return null;
        var api = PulseApi.System;
        return api != null ? DefaultSinkName(api) : null;
    }

    internal static string? DefaultSinkName(PulseApi api)
    {
        try
        {
            using var connection = PulseConnection.Open(api, ApplicationName, 1500, null, out _);
            return connection?.ServerInfo(1000, null)?.DefaultSinkName;
        }
        catch
        {
            return null;
        }
    }

    // every sink a copy of the sound can be played into, by sink name with the servers description to show. empty
    // without a server or a lib that can play. blocks for a few round trips so keep it off anything drawing
    public static IReadOnlyList<Wasapi.AudioOutputEndpoint> EnumerateOutputs()
    {
        if (!OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() || PulseApi.System is not { HasPlayback: true } api)
            return Array.Empty<Wasapi.AudioOutputEndpoint>();
        try
        {
            using var connection = PulseConnection.Open(api, ApplicationName, 1500, null, out _);
            var sinks = connection?.ListSinks(1000, null);
            if (connection == null || sinks == null)
                return Array.Empty<Wasapi.AudioOutputEndpoint>();
            string? fallback = connection.ServerInfo(1000, null)?.DefaultSinkName;
            var found = new List<Wasapi.AudioOutputEndpoint>(sinks.Count);
            foreach (var (name, description) in sinks)
            {
                if (!string.IsNullOrEmpty(name))
                    found.Add(new Wasapi.AudioOutputEndpoint(name, string.IsNullOrWhiteSpace(description) ? name : description.Trim(),
                        string.Equals(name, fallback, StringComparison.Ordinal)));
            }
            return found;
        }
        catch (Exception ex)
        {
            Report("could not list the outputs: " + ex.Message);
            return Array.Empty<Wasapi.AudioOutputEndpoint>();
        }
    }

    // a copy of the sound into one sink, null where nothing can play
    public static IAudioDeviceOutput? OpenOutput(string sink, string? name = null)
    {
        if (string.IsNullOrEmpty(sink) || !OperatingSystem.IsLinux() || OperatingSystem.IsAndroid() || PulseApi.System is not { HasPlayback: true } api)
            return null;
        return new PulsePlaybackOutput(api, sink, name ?? sink);
    }
}
