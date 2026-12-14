// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Transport.PortMapping;

public enum PortMapState
{
    Off,
    Searching,
    Mapped,
    Refused,
    NoRouter,
    NotPublic,
}

public sealed class PortMapper : IDisposable
{
    private const int LeaseSeconds = 600;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(60);

    // Back off after repeated protocol refusals, but retry slowly for newly enabled routers. Network changes reset the backoff. - xlinka
    private const int QuietAfter = 3;
    private static readonly TimeSpan QuietRetry = TimeSpan.FromMinutes(30);

    private readonly int _port;
    private readonly PortProtocol _protocol;
    private readonly string _name;
    private CancellationTokenSource? _cts;
    private Func<CancellationToken, Task>? _unmap;
    private int _failures;
    private string _network = "";
    private CancellationTokenSource? _wake;

    public PortMapper(int port, PortProtocol protocol = PortProtocol.Udp)
    {
        _port = port;
        _protocol = protocol;
        _name = protocol == PortProtocol.Tcp ? "TCP" : "UDP";
    }

    public PortProtocol Protocol => _protocol;

    public PortMapState State { get; private set; } = PortMapState.Off;

    // "PCP", "NAT-PMP" or "UPnP" once mapped
    public string Method { get; private set; } = "";

    // router's external address and forwarded port, while mapped
    public IPEndPoint? External { get; private set; }

    public int InternalPort => _port;

    // raised off the main thread when the state or external address changes
    public event Action? Changed;

    public void Start()
    {
        if (_cts != null)
            return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetworkMoved;
        }
        catch (Exception)
        {
            // not every platform reports address changes, the slow ask still covers a router showing up later
        }
        _ = Task.Run(() => RunAsync(token));
    }

    // removes the forward before returning, up to 2s, so quitting never leaves one behind
    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts == null)
            return;
        try
        {
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetworkMoved;
        }
        catch (Exception)
        {
        }
        cts.Cancel();
        var unmap = Interlocked.Exchange(ref _unmap, null);
        if (unmap != null)
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                Task.Run(() => unmap(limit.Token)).Wait(TimeSpan.FromSeconds(2));
                LumoraLogger.Log($"[lnl] Router forward of {_name} {_port} removed");
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"[lnl] Removing the router forward of {_name} {_port} failed: {ex.GetBaseException().Message}");
            }
        }
        Set(PortMapState.Off, "", null);
    }

    public void Dispose() => Stop();

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                Set(PortMapState.Searching, "", null);
                var (state, renewEvery) = await MapOnceAsync(cancellationToken).ConfigureAwait(false);
                if (state != PortMapState.Mapped)
                {
                    await RestAsync(WaitAfter(state, Volatile.Read(ref _failures)), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                Interlocked.Exchange(ref _failures, 0);
                while (!cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(renewEvery, cancellationToken).ConfigureAwait(false);
                    var renewed = await RenewAsync(cancellationToken).ConfigureAwait(false);
                    if (!renewed)
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (LogsFailure(Interlocked.Increment(ref _failures)))
                    LumoraLogger.Warn($"[lnl] Router forward of {_name} {_port}: {ex.Message}");
                try
                {
                    await RestAsync(WaitAfter(PortMapState.Refused, Volatile.Read(ref _failures)), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    private Func<CancellationToken, Task<PortMapResult?>>? _renew;

    private async Task<bool> RenewAsync(CancellationToken cancellationToken)
    {
        var renew = _renew;
        var result = renew != null ? await renew(cancellationToken).ConfigureAwait(false) : null;
        if (result is { Mapped: true })
            return true;
        LumoraLogger.Warn($"[lnl] Router stopped renewing the forward of {_name} {_port}: {result?.Detail ?? "no answer"}");
        Interlocked.Exchange(ref _unmap, null);
        Set(PortMapState.Refused, Method, null);
        return false;
    }

    private async Task<(PortMapState State, TimeSpan RenewEvery)> MapOnceAsync(CancellationToken cancellationToken)
    {
        if (!RouterAddress.TryFind(out var gateway, out var local))
        {
            Interlocked.Increment(ref _failures);
            Set(PortMapState.NoRouter, "", null);
            return (PortMapState.NoRouter, default);
        }
        string network = NetworkKey(gateway, local);
        if (!string.Equals(network, Volatile.Read(ref _network), StringComparison.Ordinal))
        {
            Volatile.Write(ref _network, network);
            Interlocked.Exchange(ref _failures, 0);
        }

        bool refused = false;
        var answers = new List<string>();
        var pcp = new PcpClient(gateway, local, _protocol);
        var result = await pcp.MapAsync(_port, _port, LeaseSeconds, cancellationToken).ConfigureAwait(false);
        if (result is { Mapped: true })
            return Accept("PCP", result, ct => pcp.MapAsync(_port, result.ExternalPort, LeaseSeconds, ct), ct => pcp.UnmapAsync(_port, ct));
        refused |= result is { Refused: true };
        answers.Add(result?.Detail ?? "no PCP");

        var pmp = new NatPmpClient(gateway, local, _protocol);
        result = await pmp.MapAsync(_port, _port, LeaseSeconds, cancellationToken).ConfigureAwait(false);
        if (result is { Mapped: true })
            return Accept("NAT-PMP", result, ct => pmp.MapAsync(_port, result.ExternalPort, LeaseSeconds, ct), ct => pmp.UnmapAsync(_port, ct));
        refused |= result is { Refused: true };
        answers.Add(result?.Detail ?? "no NAT-PMP");

        var upnp = new UpnpIgdClient(local, _protocol);
        if (await upnp.DiscoverAsync(cancellationToken).ConfigureAwait(false))
        {
            await upnp.SweepAsync(cancellationToken).ConfigureAwait(false);
            int lease = LeaseSeconds;
            for (int external = _port; external < _port + 8 && external <= ushort.MaxValue; external++)
            {
                result = await upnp.MapAsync(_port, external, lease, cancellationToken).ConfigureAwait(false);
                // 725 = shit router only takes permanent forwards. the sweep on a later start cleans up after a crash
                if (result is { Mapped: false } && result.Detail.EndsWith(" 725", StringComparison.Ordinal))
                {
                    lease = 0;
                    result = await upnp.MapAsync(_port, external, lease, cancellationToken).ConfigureAwait(false);
                }
                if (result is { Mapped: true })
                {
                    int port = external;
                    int held = lease;
                    return Accept("UPnP", result, ct => upnp.MapAsync(_port, port, held, ct), ct => upnp.UnmapAsync(port, ct));
                }
                // 718 = outside port already forwarded elsewhere, try the next one up
                if (result == null || !result.Detail.EndsWith(" 718", StringComparison.Ordinal))
                    break;
            }
            refused = true;
            answers.Add(result?.Detail ?? "no UPnP answer");
        }
        else
        {
            answers.Add("no UPnP");
        }

        var state = refused ? PortMapState.Refused : PortMapState.NoRouter;
        if (LogsFailure(Interlocked.Increment(ref _failures)))
            LumoraLogger.Log($"[lnl] Router forward of {_name} {_port}: {(refused ? "the router refused" : "no router answered")} ({string.Join(", ", answers)}), "
                + $"asking {QuietAfter - 1} more times then every {QuietRetry.TotalMinutes:0} minutes or when the network changes");
        Set(state, "", null);
        return (state, default);
    }

    private static string NetworkKey(IPAddress gateway, IPAddress local) => gateway + "|" + local;

    private static TimeSpan WaitAfter(PortMapState state, int failures)
        => failures >= QuietAfter ? QuietRetry : state == PortMapState.NoRouter ? RetryAfter * 5 : RetryAfter;

    private static bool LogsFailure(int failures) => failures == 1;

    // any card changing an address fires this, a temporary IPv6 address rolling over too, so only another gateway or
    // local address counts as a new network
    private void NetworkMoved(object? sender, EventArgs e)
    {
        string network = RouterAddress.TryFind(out var gateway, out var local) ? NetworkKey(gateway, local) : "";
        if (string.Equals(network, Volatile.Read(ref _network), StringComparison.Ordinal))
            return;
        Volatile.Write(ref _network, network);
        Interlocked.Exchange(ref _failures, 0);
        try
        {
            Volatile.Read(ref _wake)?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // a network change cuts the wait short
    private async Task RestAsync(TimeSpan wait, CancellationToken cancellationToken)
    {
        using var wake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Volatile.Write(ref _wake, wake);
        try
        {
            await Task.Delay(wait, wake.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            Interlocked.CompareExchange(ref _wake, null, wake);
        }
    }

    private (PortMapState, TimeSpan) Accept(string method, PortMapResult result,
        Func<CancellationToken, Task<PortMapResult?>> renew, Func<CancellationToken, Task> unmap)
    {
        _unmap = unmap;
        _renew = renew;
        var external = new IPEndPoint(result.External, result.ExternalPort);
        if (!RouterAddress.IsPublic(result.External))
        {
            if (LogsFailure(Interlocked.Increment(ref _failures)))
                LumoraLogger.Log($"[lnl] Router forward of {_name} {_port} by {method} lands on {external}, which is not public; taking it back");
            var undo = Interlocked.Exchange(ref _unmap, null);
            if (undo != null)
                _ = Task.Run(() => undo(CancellationToken.None));
            Set(PortMapState.NotPublic, method, null);
            return (PortMapState.NotPublic, default);
        }
        int lifetime = result.LifetimeSeconds > 0 ? result.LifetimeSeconds : LeaseSeconds;
        var renewEvery = TimeSpan.FromSeconds(Math.Clamp(lifetime / 2, 30, LeaseSeconds / 2));
        LumoraLogger.Log($"[lnl] Router forwards {external} to {_name} {_port} by {method}, lease {(result.LifetimeSeconds > 0 ? result.LifetimeSeconds + " s" : "permanent")}");
        Set(PortMapState.Mapped, method, external);
        return (PortMapState.Mapped, renewEvery);
    }

    private void Set(PortMapState state, string method, IPEndPoint? external)
    {
        if (State == state && Method == method && Equals(External, external))
            return;
        State = state;
        Method = method;
        External = external;
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"[lnl] Router forward change handler threw: {ex.Message}");
        }
    }
}
