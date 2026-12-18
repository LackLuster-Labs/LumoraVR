// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Device;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security;

// this machine's identifiers, hashed in LumoraDevice and read once per launch on a worker thread, only once the
// account service runs device checks (DeviceService). sign-in waits for them a short while and goes without if they
// are slow, the server treats a missing report as a signal only. nothing raw ever reaches here, let alone leaves - xlinka
public static class DeviceTraits
{
    public static readonly TimeSpan SignInWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan TicketWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ServiceWait = TimeSpan.FromSeconds(2);

    private static readonly object Gate = new();
    private static readonly List<KeyValuePair<string, string?>> HostValues = new();
    private static Func<CancellationToken, Task<string?>>? _ticket;
    private static Task<DeviceReport?>? _read;

    // values only the engine host can read, the OS unique id on phones, headsets and Macs. read by the host on its
    // own thread at startup and handed in before Start, the read itself runs on a worker
    public static void Use(IEnumerable<KeyValuePair<string, string?>> values)
    {
        lock (Gate)
            HostValues.AddRange(values);
    }

    // a fresh store account ticket per sign-in, hex
    public static void UseTicket(Func<CancellationToken, Task<string?>> ticket)
    {
        lock (Gate)
            _ticket = ticket;
    }

    public static string Platform
    {
        get
        {
            if (WinePlatform.IsWine)
                return DeviceKinds.Wine;
            if (OperatingSystem.IsAndroid())
                return DeviceKinds.Android;
            if (OperatingSystem.IsMacOS())
                return DeviceKinds.MacOs;
            if (OperatingSystem.IsWindows())
                return DeviceKinds.Windows;
            return DeviceKinds.Linux;
        }
    }

    public static void Start()
    {
        lock (Gate)
        {
            if (_read != null)
                return;
            var extras = new List<KeyValuePair<string, string?>>(HostValues);
            _read = Task.Run(() => Read(extras));
        }
    }

    private static DeviceReport? Read(List<KeyValuePair<string, string?>> extras)
    {
        try
        {
            extras.Add(new KeyValuePair<string, string?>(DeviceKinds.MachineKey, MachineIdentity.Local.MachineId));
            var report = DeviceReader.Read(Platform, extras);
            LumoraLogger.Log($"DeviceTraits: {report.Traits.Count} identifiers in {report.TotalMs:F0} ms ({report.Platform})");
            return report;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"DeviceTraits: reading failed ({ex.GetType().Name}), signing in without");
            return null;
        }
    }

    public static async Task<DeviceReport?> ReportAsync(TimeSpan wait)
    {
        Start();
        var read = _read!;
        if (await Task.WhenAny(read, Task.Delay(wait)).ConfigureAwait(false) != read)
        {
            LumoraLogger.Warn("DeviceTraits: still reading, this request goes without");
            return null;
        }
        return await read.ConfigureAwait(false);
    }

    // what LumoraClient sends at sign-up, sign-in and renewal. nothing at all, and nothing read off the machine,
    // while the service says device checks are off or is an older one without them
    public static async Task<DeviceEvidence?> EvidenceAsync()
    {
        var state = await DeviceService.KnownAsync(ServiceWait).ConfigureAwait(false);
        if (state == DeviceServiceState.Off)
            return null;
        var report = await ReportAsync(SignInWait).ConfigureAwait(false);
        if (report == null)
            return null;
        var traits = new List<DeviceEvidenceTrait>(report.Traits.Count);
        foreach (var trait in report.Traits)
            traits.Add(new DeviceEvidenceTrait(trait.Kind, trait.Hash));
        return new DeviceEvidence
        {
            Platform = report.Platform,
            Traits = traits,
            Hints = new List<string>(report.Hints),
            // the store ticket only once the service said yes, it costs a round trip to the store
            Ticket = state == DeviceServiceState.Live ? await TicketAsync().ConfigureAwait(false) : null
        };
    }

    private static async Task<DeviceEvidenceTicket?> TicketAsync()
    {
        Func<CancellationToken, Task<string?>>? ticket;
        lock (Gate)
            ticket = _ticket;
        if (ticket == null)
            return null;
        try
        {
            using var timeout = new CancellationTokenSource(TicketWait);
            var data = await ticket(timeout.Token).ConfigureAwait(false);
            return string.IsNullOrEmpty(data) ? null : new DeviceEvidenceTicket("steam", data);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
