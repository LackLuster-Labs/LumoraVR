// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using LumoraLogger = Lumora.Nexus.Diagnostics.NexusLog;

namespace Lumora.Nexus.Cloud;

public sealed class BackendSessionDirectoryClient : IDisposable
{
    // the token the listing rides on was refused. a server swaps its host key again on this, it lost its lease or
    // the token ran out - xlinka
    public static event Action? Unauthorized;

    // a server's owner may no longer host (not_supporter, unverified or sanctioned), the listing is refused until that
    // changes. the server closes its worlds and asks again now and then - xlinka
    public static event Action<string>? HostRefused;

    private static readonly string[] HostRefusals = { "not_supporter", "unverified", "sanctioned" };

    // true when a 403 is the owner losing the right to host, not the session id belonging to someone else
    private static async Task<bool> RaiseHostRefusedAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.Forbidden || HostRefused == null)
            return false;
        string body;
        try
        {
            body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
        if (body.Length == 0 || body.Length > 4096 || body.TrimStart()[0] != '{')
            return false;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("reason", out var reason)
                && reason.ValueKind == JsonValueKind.String && Array.IndexOf(HostRefusals, reason.GetString()) >= 0)
            {
                HostRefused?.Invoke(reason.GetString()!);
                return true;
            }
        }
        catch (JsonException)
        {
        }
        return false;
    }

    // backend expires an entry at 3x this, change SessionDirectoryService.SessionTimeout to match, dont forget
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(20);

    // after a failed register or heartbeat, short enough to stay inside the expiry window
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MinPushInterval = TimeSpan.FromSeconds(2);

    // mirrors the directorys limits, a rejected register or heartbeat repeats all session and leaves it unlisted
    // forever -xlinka
    private const int MaxNameLength = 128;
    private const int MaxDescriptionLength = 2048;
    private const int MaxHashLength = 128;
    private const int MaxRegionLength = 64;
    private const int MaxThumbnailUrlLength = 512;
    private const int MaxTagLength = 64;
    private const int MaxTags = 32;
    private const int MaxUsersCap = 256;
    private const int MaxUserListEntries = 64;
    private const int MaxSessionUrls = 8;
    private const int MaxUserIdLength = 64;
    private const string UserIdPrefix = "U-";

    private readonly string _apiBaseUrl;
    private readonly Func<string?> _tokenProvider;
    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonOptions;

    // one request at a time, the loop and user-count push write the same entry and can land out of order
    private readonly SemaphoreSlim _requestGate = new(1, 1);

    private CancellationTokenSource? _cts;
    private Task? _heartbeatTask;
    private SessionMetadata? _metadata;
    private Func<string[]>? _getUserList;
    private Func<string[]>? _getUserIds;

    private volatile bool _running;
    private volatile bool _registered;

    // backend refused in a way retrying cant fix, like the session id being owned by another account
    private volatile bool _rejected;

    private DateTime _lastPushUtc = DateTime.MinValue;

    // the listing picture goes up after registering and again when the capture changes, never more often than this
    // the directory keeps it only as long as the listing -xlinka
    private static readonly TimeSpan MinPictureInterval = TimeSpan.FromSeconds(60);
    private const int MaxPictureBytes = 64 * 1024;
    private string? _pictureSent;
    private DateTime _pictureAt = DateTime.MinValue;

    // sent with every call. on a guest host only the key holder can change or remove the listing. signed-in hosts
    // send it too, the account decides there
    private readonly string _hostKey = NewHostKey();

    public bool IsRegistered => _registered;

    public BackendSessionDirectoryClient(string apiBaseUrl, Func<string?> tokenProvider)
    {
        _apiBaseUrl = NormalizeBaseUrl(apiBaseUrl);
        _tokenProvider = tokenProvider;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }

    internal static string NormalizeBaseUrl(string apiBaseUrl)
    {
        return string.IsNullOrWhiteSpace(apiBaseUrl)
            ? "http://localhost:5178/api"
            : apiBaseUrl.TrimEnd('/');
    }

    public async Task<bool> StartAsync(SessionMetadata metadata, Func<string[]> getUserList, Func<string[]>? getUserIds = null)
    {
        if (_running)
            return true;

        if (metadata == null || string.IsNullOrEmpty(metadata.SessionId))
        {
            LumoraLogger.Warn("BackendSessionDirectoryClient: Cannot publish a session with no id");
            return false;
        }

        _metadata = metadata;
        _getUserList = getUserList;
        _getUserIds = getUserIds;
        _running = true;
        _cts = new CancellationTokenSource();

        // first attempt inline so the caller's log line is accurate
        await RegisterAsync(_cts.Token).ConfigureAwait(false);

        _heartbeatTask = Task.Run(() => RunAsync(_cts.Token));
        return true;
    }

    // out of band user count push on top of the timed heartbeat. throttled, no-op before registration since the loop
    // covers that. null userIds keeps the directorys list
    public void SendHeartbeat(int activeUsers, string[] userList, string[]? userIds = null)
    {
        if (!_running || !_registered || _metadata == null)
            return;

        var now = DateTime.UtcNow;
        if (now - _lastPushUtc < MinPushInterval)
            return;
        _lastPushUtc = now;

        var token = _cts?.Token ?? CancellationToken.None;
        _ = Task.Run(() => HeartbeatAsync(activeUsers, userList, userIds, token));
    }

    // safe to call twice. world thread callers await this, Dispose has to block
    public async Task StopAsync()
    {
        if (!_running)
            return;
        _running = false;

        _cts?.Cancel();

        var task = _heartbeatTask;
        _heartbeatTask = null;
        if (task != null)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"BackendSessionDirectoryClient: Heartbeat loop ended with {ex.Message}");
            }
        }

        _cts?.Dispose();
        _cts = null;

        // fresh token, the loops is cancelled and a leftover entry shows a dead session for up to a minute
        if (_registered)
            await UnregisterAsync().ConfigureAwait(false);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && !_rejected)
        {
            var delay = _registered ? HeartbeatInterval : RetryInterval;

            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (cancellationToken.IsCancellationRequested)
                break;

            try
            {
                if (_registered)
                {
                    var users = _getUserList?.Invoke() ?? Array.Empty<string>();
                    await HeartbeatAsync(_metadata?.ActiveUsers ?? users.Length, users, _getUserIds?.Invoke(), cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await RegisterAsync(cancellationToken).ConfigureAwait(false);
                }
                await SendPictureAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"BackendSessionDirectoryClient: Directory loop failed - {ex.Message}");
            }
        }
    }

    private async Task RegisterAsync(CancellationToken cancellationToken)
    {
        var metadata = _metadata;
        if (metadata == null || _rejected)
            return;

        if (!await _requestGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return;

        try
        {
            var payload = BuildRegistration(metadata);
            using var request = CreateRequest(HttpMethod.Post, $"{_apiBaseUrl}/sessions/register", payload);
            if (request == null)
                return;

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                if (!_registered)
                {
                    LumoraLogger.Log($"BackendSessionDirectoryClient: Listed session {metadata.SessionId} on the directory");
                    // a fresh entry has no picture even if the last one did
                    _pictureSent = null;
                    _pictureAt = DateTime.MinValue;
                }
                _registered = true;
                return;
            }

            _registered = false;
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                Unauthorized?.Invoke();

            if (await RaiseHostRefusedAsync(response).ConfigureAwait(false))
            {
                _rejected = true;
                LumoraLogger.Warn($"BackendSessionDirectoryClient: the directory won't list this server, its owner may not host right now");
                return;
            }
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                _rejected = true;
                LumoraLogger.Warn($"BackendSessionDirectoryClient: Session id {metadata.SessionId} is claimed by another account, not listing");
                return;
            }

            LumoraLogger.Warn($"BackendSessionDirectoryClient: Register failed ({(int)response.StatusCode}), retrying");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _registered = false;
            LumoraLogger.Warn($"BackendSessionDirectoryClient: Register failed - {ex.Message}");
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private async Task HeartbeatAsync(int activeUsers, string[] userList, string[]? userIds, CancellationToken cancellationToken)
    {
        var metadata = _metadata;
        if (metadata == null || !_registered)
            return;

        if (!await _requestGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return;

        try
        {
            var users = NormalizeUsers(userList);
            var payload = new HeartbeatPayload
            {
                ActiveUsers = Math.Clamp(Math.Max(activeUsers, users.Length), 0, MaxUsersCap),
                UserList = users,
                UserIds = userIds == null ? null : NormalizeUserIds(userIds, metadata.MaxUsers),
                SessionUrls = BuildSessionUrls(metadata),
                Name = Clamp(metadata.Name, MaxNameLength),
                Description = Clamp(metadata.Description, MaxDescriptionLength),
                Region = RegionOf(metadata),
                Tags = NormalizeTags(metadata.Tags)
            };

            var url = $"{_apiBaseUrl}/sessions/{Uri.EscapeDataString(metadata.SessionId)}/heartbeat";
            using var request = CreateRequest(HttpMethod.Patch, url, payload);
            if (request == null)
                return;

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
                return;
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                Unauthorized?.Invoke();
            if (await RaiseHostRefusedAsync(response).ConfigureAwait(false))
                return;

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // directory lost the entry, expired while we were unreachable or it restarted. go back to registering
                // or the heartbeat goes nowhere
                _registered = false;
                LumoraLogger.Log("BackendSessionDirectoryClient: Directory no longer has our session, re-registering");
                return;
            }

            LumoraLogger.Warn($"BackendSessionDirectoryClient: Heartbeat failed ({(int)response.StatusCode})");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"BackendSessionDirectoryClient: Heartbeat failed - {ex.Message}");
        }
        finally
        {
            _requestGate.Release();
        }
    }

    // listed sessions only, a private one hidden for invites keeps its picture to itself
    private async Task SendPictureAsync(CancellationToken cancellationToken)
    {
        var metadata = _metadata;
        var picture = metadata?.ThumbnailBase64;
        if (metadata == null || !_registered || string.IsNullOrEmpty(picture) || ReferenceEquals(picture, _pictureSent)
            || metadata.HideFromListing || metadata.Visibility is not (SessionVisibility.Public or SessionVisibility.Contacts)
            || DateTime.UtcNow - _pictureAt < MinPictureInterval)
            return;

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(picture);
        }
        catch (FormatException)
        {
            _pictureSent = picture;
            return;
        }
        if (bytes.Length == 0 || bytes.Length > MaxPictureBytes)
        {
            _pictureSent = picture;
            return;
        }

        if (!await _requestGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return;
        try
        {
            _pictureAt = DateTime.UtcNow;
            var url = $"{_apiBaseUrl}/sessions/{Uri.EscapeDataString(metadata.SessionId)}/thumbnail";
            using var request = CreateRequest(HttpMethod.Put, url, null);
            if (request == null)
                return;
            request.Content = new ByteArrayContent(bytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                _pictureSent = picture;
                return;
            }
            // Treat unsupported/rejected thumbnail responses as sent. A 404 can also mean an older server lacks the route; let heartbeats detect lost listings. - xlinka
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest
                or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.MethodNotAllowed)
                _pictureSent = picture;
            LumoraLogger.Debug($"BackendSessionDirectoryClient: Picture upload refused ({(int)response.StatusCode})");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"BackendSessionDirectoryClient: Picture upload failed - {ex.Message}");
        }
        finally
        {
            _requestGate.Release();
        }
    }

    // update in place, delete and re-add would race its own removal on the same session id
    public void PushListing()
    {
        if (!_running || !_registered || _metadata == null)
            return;
        var token = _cts?.Token ?? CancellationToken.None;
        _ = Task.Run(() => UpdateListingAsync(token));
    }

    private async Task UpdateListingAsync(CancellationToken cancellationToken)
    {
        var metadata = _metadata;
        if (metadata == null)
            return;

        try
        {
            var url = $"{_apiBaseUrl}/sessions/{Uri.EscapeDataString(metadata.SessionId)}";
            using var request = CreateRequest(HttpMethod.Patch, url, new ListingPayload
            {
                // hidden from listing = Private to the directory, invites still find it, browsers dont
                AccessLevel = (metadata.HideFromListing ? SessionVisibility.Private : metadata.Visibility).ToString(),
                VersionHash = Clamp(metadata.VersionHash, MaxHashLength),
                Name = Clamp(metadata.Name, MaxNameLength),
                Tags = NormalizeTags(metadata.Tags),
                WorldIdentifier = metadata.WorldId,
                WorldTicket = metadata.WorldTicket,
                Mature = metadata.Mature
            });
            if (request == null)
                return;

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                // gone from the directory so registering again carries the new level and build
                _registered = false;
                return;
            }
            if (!response.IsSuccessStatusCode && !await RaiseHostRefusedAsync(response).ConfigureAwait(false))
                LumoraLogger.Warn($"BackendSessionDirectoryClient: Listing update failed ({(int)response.StatusCode})");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"BackendSessionDirectoryClient: Listing update failed - {ex.Message}");
        }
    }

    private sealed class ListingPayload
    {
        public string? WorldIdentifier { get; set; }
        public string? WorldTicket { get; set; }
        public bool Mature { get; set; }
        public string AccessLevel { get; set; } = "";
        public string VersionHash { get; set; } = "";
        public string Name { get; set; } = "";
        public string[] Tags { get; set; } = Array.Empty<string>();
    }

    private async Task UnregisterAsync()
    {
        var metadata = _metadata;
        if (metadata == null)
            return;

        try
        {
            var url = $"{_apiBaseUrl}/sessions/{Uri.EscapeDataString(metadata.SessionId)}";
            using var request = CreateRequest(HttpMethod.Delete, url, null);
            if (request == null)
                return;

            using var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
            _registered = false;

            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
                LumoraLogger.Warn($"BackendSessionDirectoryClient: Unregister failed ({(int)response.StatusCode})");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"BackendSessionDirectoryClient: Unregister failed - {ex.Message}");
        }
    }

    // token on this message not HttpClient.DefaultRequestHeaders, the heartbeat loop and user-count push race there -xlinka
    private HttpRequestMessage? CreateRequest(HttpMethod method, string url, object? payload)
    {
        var request = new HttpRequestMessage(method, url);
        var token = _tokenProvider.Invoke();
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("X-Host-Key", _hostKey);

        if (payload != null)
        {
            var json = JsonSerializer.Serialize(payload, payload.GetType(), _jsonOptions);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return request;
    }

    private static string NewHostKey()
        => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // no host identity, the backend takes user id and username from the token and sending it just invites spoofing
    // relay/NAT flags and transport priorities left out rather than sent as plausible defaults, the region only once a
    // node really holds the session -xlinka
    private RegistrationPayload BuildRegistration(SessionMetadata metadata)
    {
        var users = NormalizeUsers(_getUserList?.Invoke());
        var maxUsers = Math.Clamp(metadata.MaxUsers, 1, MaxUsersCap);
        return new RegistrationPayload
        {
            SessionId = metadata.SessionId,
            WorldIdentifier = metadata.WorldId,
            WorldTicket = metadata.WorldTicket,
            Mature = metadata.Mature,
            Name = string.IsNullOrWhiteSpace(metadata.Name) ? "Unnamed Session" : Clamp(metadata.Name, MaxNameLength),
            Description = Clamp(metadata.Description, MaxDescriptionLength),
            SessionUrls = BuildSessionUrls(metadata),
            AccessLevel = metadata.Visibility.ToString(),
            HideFromListing = metadata.HideFromListing,
            MaxUsers = maxUsers,
            ActiveUsers = Math.Clamp(Math.Max(metadata.ActiveUsers, users.Length), 0, MaxUsersCap),
            UserList = users,
            UserIds = _getUserIds == null ? null : NormalizeUserIds(_getUserIds.Invoke(), maxUsers),
            Tags = NormalizeTags(metadata.Tags),
            IsHeadless = metadata.IsHeadless,
            AppVersion = NexusRuntime.AppVersion,
            // hosts build identity, session browsers only list matching builds
            CompatibilityHash = Clamp(metadata.VersionHash, MaxHashLength),
            ThumbnailUrl = string.IsNullOrWhiteSpace(metadata.ThumbnailUrl) || metadata.ThumbnailUrl.Length > MaxThumbnailUrlLength
                ? null
                : metadata.ThumbnailUrl,
            Region = RegionOf(metadata)
        };
    }

    // the real node region or nothing, never a made-up default
    private static string? RegionOf(SessionMetadata metadata)
    {
        var region = Clamp(metadata.Region, MaxRegionLength);
        return region.Length == 0 ? null : region;
    }

    private static string[] BuildSessionUrls(SessionMetadata metadata)
    {
        if (metadata.SessionURLs == null || metadata.SessionURLs.Count == 0)
            return Array.Empty<string>();

        var urls = metadata.SessionURLs
            .Where(uri => uri != null)
            .Select(uri => uri.ToString())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (urls.Count <= MaxSessionUrls)
            return urls.ToArray();

        // over the cap, private LAN addresses go first, or a host with many network cards pushes out its NAT node,
        // forwarded, IPv6 and Steam addresses, the ones remote joiners can use
        int direct = Math.Max(0, MaxSessionUrls - urls.Count(u => !IsPrivateDirect(u)));
        var kept = new List<string>();
        foreach (var url in urls)
        {
            if (!IsPrivateDirect(url) || direct-- > 0)
                kept.Add(url);
        }
        return kept.Take(MaxSessionUrls).ToArray();
    }

    private static bool IsPrivateDirect(string url)
        => url.StartsWith("lnl://", StringComparison.OrdinalIgnoreCase)
           && Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && IPAddress.TryParse(uri.DnsSafeHost, out var ip)
           && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
           && !Lumora.Nexus.Transport.PortMapping.RouterAddress.IsPublic(ip);

    private static string[] NormalizeTags(List<string>? tags)
    {
        if (tags == null || tags.Count == 0)
            return Array.Empty<string>();

        return tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => Clamp(tag, MaxTagLength))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxTags)
            .ToArray();
    }

    private static string Clamp(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed.Substring(0, maxLength);
    }

    private static string[] NormalizeUsers(string[]? users)
    {
        if (users == null || users.Length == 0)
            return Array.Empty<string>();

        return users
            .Where(user => !string.IsNullOrWhiteSpace(user))
            .Select(user => user.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxUserListEntries)
            .ToArray();
    }

    // directory refuses a list with non-account ids and a refused heartbeat repeats every interval, so filter here
    private static string[] NormalizeUserIds(string[]? ids, int maxUsers)
    {
        if (ids == null || ids.Length == 0)
            return Array.Empty<string>();

        return ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Where(id => id.StartsWith(UserIdPrefix, StringComparison.Ordinal) && id.Length <= MaxUserIdLength)
            .Distinct(StringComparer.Ordinal)
            .Take(Math.Clamp(maxUsers, 1, MaxUsersCap))
            .ToArray();
    }

    public void Dispose()
    {
        // fallback path since Session.Dispose runs on the world thread, await StopAsync when you can. tight budget on
        // purpose so a dead backend cant stall teardown
        try
        {
            StopAsync().Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"BackendSessionDirectoryClient: Shutdown failed - {ex.Message}");
        }

        _cts?.Dispose();
        _cts = null;
        _requestGate.Dispose();
        _httpClient.Dispose();
    }

    private sealed class RegistrationPayload
    {
        public string SessionId { get; set; } = "";
        public string? WorldIdentifier { get; set; }
        public string? WorldTicket { get; set; }
        public bool Mature { get; set; }
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string[] SessionUrls { get; set; } = Array.Empty<string>();
        public string AccessLevel { get; set; } = "Private";
        public bool HideFromListing { get; set; }
        public int MaxUsers { get; set; }
        public int ActiveUsers { get; set; }
        public string[] UserList { get; set; } = Array.Empty<string>();
        public string[]? UserIds { get; set; }
        public string[] Tags { get; set; } = Array.Empty<string>();
        public bool IsHeadless { get; set; }
        public string AppVersion { get; set; } = "";
        public string CompatibilityHash { get; set; } = "";
        public string? ThumbnailUrl { get; set; }
        public string? Region { get; set; }
    }

    private sealed class HeartbeatPayload
    {
        public int ActiveUsers { get; set; }
        public string[] UserList { get; set; } = Array.Empty<string>();
        public string[]? UserIds { get; set; }
        public string[] SessionUrls { get; set; } = Array.Empty<string>();
        public string Name { get; set; } = "";
        // older directories ignore both, the registration carried them already
        public string Description { get; set; } = "";
        public string? Region { get; set; }
        public string[] Tags { get; set; } = Array.Empty<string>();
    }
}
