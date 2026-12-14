// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Cloud;

public sealed class BackendSessionDirectoryQuery : IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    private const int PageSize = 250;
    private const int MaxPages = 4;

    private readonly string _apiBaseUrl;
    private readonly Func<string?>? _build;
    private readonly Func<string?>? _token;
    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly SemaphoreSlim _refreshSignal = new(0);

    private CancellationTokenSource? _cts;
    private Task? _pollTask;

    private bool _reportedFailure;

    // after every completed poll, empty list on failure
    public event Action<IReadOnlyList<SessionListingDto>>? OnResults;

    // default until a poll reaches the backend
    public DateTime LastSuccessUtc { get; private set; }

    // drives the browser's offline text
    public bool IsUnreachable { get; private set; }

    public bool IsRunning => _pollTask != null;

    // build = this games build identity once known, the directory then only sends sessions on it
    public BackendSessionDirectoryQuery(string apiBaseUrl, Func<string?>? build = null, Func<string?>? token = null)
    {
        _apiBaseUrl = BackendSessionDirectoryClient.NormalizeBaseUrl(apiBaseUrl);
        _build = build;
        _token = token;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };
    }

    public void Start()
    {
        if (_pollTask != null)
            return;

        _cts = new CancellationTokenSource();
        _pollTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        if (_pollTask == null)
            return;

        _cts?.Cancel();
        _pollTask = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void RequestRefresh()
    {
        if (_pollTask == null)
            return;

        // repeated clicks queue at most one extra pass
        if (_refreshSignal.CurrentCount == 0)
            _refreshSignal.Release();
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        // first pass right away so the browser isn't empty for a whole interval
        await FetchAsync(cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _refreshSignal.WaitAsync(PollInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (cancellationToken.IsCancellationRequested)
                break;

            await FetchAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task FetchAsync(CancellationToken cancellationToken)
    {
        try
        {
            var build = _build?.Invoke();
            string filter = string.IsNullOrEmpty(build) ? string.Empty : $"&build={Uri.EscapeDataString(build)}";
            var listings = new List<SessionListingDto>();
            for (int page = 0; page < MaxPages; page++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{_apiBaseUrl}/sessions?limit={PageSize}&offset={page * PageSize}{filter}");
                var token = _token?.Invoke();
                if (!string.IsNullOrWhiteSpace(token))
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    ReportFailure($"directory returned {(int)response.StatusCode}");
                    return;
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var one = JsonSerializer.Deserialize<List<SessionListingDto>>(json, _jsonOptions);
                if (one != null)
                    listings.AddRange(one);
                if (one == null || one.Count < PageSize)
                    break;
            }

            ListedSessionHosts.Note(listings);
            IsUnreachable = false;
            LastSuccessUtc = DateTime.UtcNow;
            if (_reportedFailure)
            {
                _reportedFailure = false;
                LumoraLogger.Debug("BackendSessionDirectoryQuery: Session directory reachable again");
            }

            OnResults?.Invoke(listings);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportFailure(ex.Message);
        }
    }

    // Friends session skips the public list and only comes back here to the hosts friends, so this carries the
    // callers token
    // null = not listed, not visible to the caller, or no response -xlinka
    public async Task<SessionListingDto?> GetSessionAsync(string sessionId, string? token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{_apiBaseUrl}/sessions/{Uri.EscapeDataString(sessionId)}");
            if (!string.IsNullOrWhiteSpace(token))
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var listing = JsonSerializer.Deserialize<SessionListingDto>(json, _jsonOptions);
            ListedSessionHosts.Note(listing);
            return listing;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            LumoraLogger.Log($"BackendSessionDirectoryQuery: Session lookup failed ({ex.Message})");
            return null;
        }
    }

    // unreachable directory means no internet sessions, never a placeholder row, empty result so old rows age out
    private void ReportFailure(string reason)
    {
        IsUnreachable = true;

        if (!_reportedFailure)
        {
            _reportedFailure = true;
            LumoraLogger.Debug($"BackendSessionDirectoryQuery: Session directory unavailable ({reason}); listing local sessions only");
        }

        OnResults?.Invoke(Array.Empty<SessionListingDto>());
    }

    public void Dispose()
    {
        Stop();
        _refreshSignal.Dispose();
        _httpClient.Dispose();
    }
}
