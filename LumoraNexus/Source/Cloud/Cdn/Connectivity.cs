// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

// tracks if we have internet or if everything is fucked

using System;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

public static class Connectivity
{
    private static volatile bool _isOnline = true;
    private static volatile bool _isChecking;
    private static DateTime _lastCheck = DateTime.MinValue;
    private static DateTime _lastFailure = DateTime.MinValue;
    private static int _consecutiveFailures;
    private static int _monitoring;
    private static string? _pingUrl;

    public static TimeSpan CheckInterval { get; set; } = TimeSpan.FromSeconds(5);
    public static TimeSpan BackoffDuration { get; set; } = TimeSpan.FromSeconds(30);
    public static int FailureThreshold { get; set; } = 3;

    // accounts service health check on the current ApiBase unless overridden
    public static string PingUrl
    {
        get => _pingUrl ?? $"{ServiceConfig.Current.ApiBase}/health";
        set => _pingUrl = value;
    }

    // round trip of the last good health check in ms, -1 until one succeeds. the dash shows it as service ping
    public static int LastLatencyMs { get; private set; } = -1;

    public static bool IsOnline
    {
        get
        {
            // offline but past BackoffDuration so let the next call through to find out. success brings us back,
            // failure restarts the wait, so one bad minute never leaves us offline for the whole run -xlinka
            if (!_isOnline && DateTime.UtcNow - _lastFailure >= BackoffDuration)
                return true;
            return _isOnline;
        }
    }

    public static event Action<bool>? StatusChanged;

    public static void ReportSuccess()
    {
        _consecutiveFailures = 0;
        if (!_isOnline)
        {
            _isOnline = true;
            StatusChanged?.Invoke(true);
        }
    }

    // failed calls only ask the health check, it alone takes us offline. three queued downloads timing out behind a
    // stalled frame isnt the service being down, and refusing every call on that guess failed 125 textures in the two
    // seconds the check took to answer - xlinka
    public static void ReportFailure()
    {
        if (!_isOnline)
        {
            _lastFailure = DateTime.UtcNow;
            return;
        }

        var failures = Interlocked.Increment(ref _consecutiveFailures);
        if (failures >= FailureThreshold && !_isChecking)
            _ = CheckConnectivityAsync(force: true);
    }

    public static async Task<bool> CheckAsync() => await CheckConnectivityAsync(force: true);

    public static bool CheckSystemNetwork()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable();
        }
        catch
        {
            return true; // assume online if check fails
        }
    }

    private static async Task<bool> CheckConnectivityAsync(bool force = false)
    {
        if (_isChecking && !force)
            return _isOnline;

        if (!force && DateTime.UtcNow - _lastCheck < CheckInterval)
            return _isOnline;

        _isChecking = true;
        _lastCheck = DateTime.UtcNow;

        try
        {
            if (!CheckSystemNetwork())
            {
                SetOffline();
                return false;
            }

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var response = await client.GetAsync(PingUrl);

            if (response.IsSuccessStatusCode)
            {
                LastLatencyMs = (int)watch.ElapsedMilliseconds;
                SetOnline();
                return true;
            }

            SetOffline();
            return false;
        }
        catch
        {
            SetOffline();
            return false;
        }
        finally
        {
            _isChecking = false;
        }
    }

    private static void SetOnline()
    {
        _consecutiveFailures = 0;
        if (!_isOnline)
        {
            _isOnline = true;
            StatusChanged?.Invoke(true);
        }
    }

    // only going online -> offline starts the wait. a repeat health check failure while offline doesn't, or a check
    // pointed somewhere unreachable would hold real calls back forever
    private static void SetOffline()
    {
        if (_isOnline)
        {
            _lastFailure = DateTime.UtcNow;
            _isOnline = false;
            StatusChanged?.Invoke(false);
            EnsureMonitoring();
        }
    }

    public static void StartMonitoring(TimeSpan interval)
    {
        if (Interlocked.Exchange(ref _monitoring, 1) == 0)
            _ = MonitorLoop(interval);
    }

    // started on the first offline, a poll has to run while offline or waiters never find out the connection came back
    private static void EnsureMonitoring() => StartMonitoring(CheckInterval);

    private static async Task MonitorLoop(TimeSpan interval)
    {
        while (true)
        {
            await Task.Delay(interval);
            if (!_isOnline)
                await CheckConnectivityAsync(force: true);
        }
    }
}
