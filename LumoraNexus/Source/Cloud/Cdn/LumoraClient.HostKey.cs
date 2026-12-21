// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

public sealed partial class LumoraClient
{
    public bool HasHostToken => _hostIdentityId != null && IsAuthenticated;

    // the key goes out here and nowhere else, never into a log, the settings store or a header. a renewal sends the
    // current host token too so the service knows it's the same host and not a second one.
    // granted runs with the answer before anything is told the identity changed, so the server's own identity is
    // already in place when the worlds take it - xlinka
    public async Task<HostKeySignIn> SignInWithHostKeyAsync(string key, string? build, string? device, Action<HostTokenGrant>? granted = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            return new HostKeySignIn(HostKeyRefusal.BadKey, HttpStatusCode.Unauthorized, null, null);
        if (!Connectivity.IsOnline)
            return new HostKeySignIn(HostKeyRefusal.Unreachable, HttpStatusCode.ServiceUnavailable, null, null);

        HttpStatusCode status;
        string body;
        int retryAfter;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{ServiceConfig.Current.ApiBase}/api/host/token")
            {
                Content = CreateJsonContent(new { Key = key.Trim(), Build = build ?? string.Empty, Device = device ?? string.Empty }),
            };
            if (HasHostToken && _session?.Token is { Length: > 0 } current)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", current);
            using var response = await _api.SendAsync(request, ct).ConfigureAwait(false);
            Connectivity.ReportSuccess();
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            retryAfter = RetryAfterOf(response);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new HostKeySignIn(HostKeyRefusal.Unreachable, HttpStatusCode.RequestTimeout, null, "cancelled");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Connectivity.ReportFailure();
            return new HostKeySignIn(HostKeyRefusal.Unreachable, HttpStatusCode.ServiceUnavailable, null, null);
        }

        if ((int)status < 200 || (int)status > 299)
            return Refused(status, body, retryAfter);

        HostTokenGrant? grant;
        try
        {
            grant = JsonSerializer.Deserialize<HostTokenGrant>(body, _json);
        }
        catch (JsonException)
        {
            grant = null;
        }
        string? jti = grant == null ? null : grant.SessionId.Length > 0 ? grant.SessionId : TokenId(grant.Token);
        if (grant == null || string.IsNullOrEmpty(grant.Token) || jti == null || !IsPlainId(grant.ServerId) || !IsPlainId(grant.OwnerId)
            || !IsPlainId(jti))
            return new HostKeySignIn(HostKeyRefusal.BadAnswer, status, null, null);

        granted?.Invoke(grant);
        ApplySession(new Session { Token = grant.Token, SessionId = jti });
        _accountUserId = grant.OwnerId;
        _hostIdentityId = grant.ServerId;
        try
        {
            await PublishJoinKeyAsync(jti).ConfigureAwait(false);
        }
        finally
        {
            AccountIdentityChanged?.Invoke();
        }
        return new HostKeySignIn(HostKeyRefusal.None, status, grant, null);
    }

    // a clean stop gives the key back, so another machine can take it over at once instead of after the lease runs out
    // - xlinka
    public async Task<bool> ReleaseHostTokenAsync(CancellationToken ct = default)
    {
        if (!HasHostToken || _session?.Token is not { Length: > 0 } token)
            return false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"{ServiceConfig.Current.ApiBase}/api/host/token");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _api.SendAsync(request, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    // the owner's friends and blocks, for a server's Friends door. only a host token may read it - xlinka
    public Task<ApiResponse<HostFriends>> GetHostFriendsAsync()
        => GetAsync<HostFriends>($"{ServiceConfig.Current.ApiBase}/api/host/friends");

    // a fresh key under the token's own login id, it lives exactly as long as the token. joiners read it there - xlinka
    private async Task PublishJoinKeyAsync(string sessionId)
    {
        var fresh = RSA.Create(2048);
        var identity = _hostIdentityId;
        var build = BuildProvider?.Invoke();
        ApiResponse publish;
        try
        {
            publish = await PutAsync($"{ServiceConfig.Current.ApiBase}/api/user/{identity}/rsa/{sessionId}",
                new { PublicKey = Convert.ToBase64String(fresh.ExportSubjectPublicKeyInfo()), Build = build }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            publish = ApiResponse.FromException(ex);
        }
        if (publish.Failed)
        {
            fresh.Dispose();
            return;
        }
        var old = _accountKey;
        _accountKey = fresh;
        _accountSessionId = sessionId;
        _publishedBuild = build;
        old?.Dispose();
    }

    private static int RetryAfterOf(HttpResponseMessage response)
    {
        var retry = response.Headers.RetryAfter;
        if (retry?.Delta is { } delta)
            return (int)System.Math.Clamp(delta.TotalSeconds, 0, 3600);
        if (retry?.Date is { } date)
            return (int)System.Math.Clamp((date - DateTimeOffset.UtcNow).TotalSeconds, 0, 3600);
        return 0;
    }

    private static HostKeySignIn Refused(HttpStatusCode status, string? body, int retryAfter)
    {
        string? reason = ReasonOf(body);
        var refusal = status switch
        {
            HttpStatusCode.Unauthorized => HostKeyRefusal.BadKey,
            HttpStatusCode.Forbidden => reason switch
            {
                "unverified" => HostKeyRefusal.OwnerUnverified,
                "not_supporter" => HostKeyRefusal.OwnerNotSupporter,
                "sanctioned" => HostKeyRefusal.OwnerSanctioned,
                _ => HostKeyRefusal.Forbidden,
            },
            HttpStatusCode.Conflict => HostKeyRefusal.LiveElsewhere,
            HttpStatusCode.ServiceUnavailable or HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout
                or HttpStatusCode.BadGateway or HttpStatusCode.TooManyRequests => HostKeyRefusal.Unreachable,
            _ when (int)status >= 500 => HostKeyRefusal.Unreachable,
            _ => HostKeyRefusal.Other,
        };
        return new HostKeySignIn(refusal, status, null, reason, retryAfter);
    }

    private static string? ReasonOf(string? body)
    {
        var trimmed = body?.TrimStart();
        if (string.IsNullOrEmpty(trimmed) || trimmed[0] != '{')
            return null;
        try
        {
            using var document = JsonDocument.Parse(trimmed);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            foreach (var name in new[] { "reason", "error" })
            {
                if (document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                {
                    var text = value.GetString();
                    return text != null && text.Length <= 64 ? text : null;
                }
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }

    // the login id inside our own token, read not checked, the service checks it on every call - xlinka
    internal static string? TokenId(string? token)
    {
        if (string.IsNullOrEmpty(token))
            return null;
        var parts = token.Split('.');
        if (parts.Length != 3 || parts[1].Length == 0 || parts[1].Length > 8192)
            return null;
        try
        {
            string body = parts[1].Replace('-', '+').Replace('_', '/');
            body = body.PadRight(body.Length + (4 - body.Length % 4) % 4, '=');
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(body)));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("jti", out var id) && id.ValueKind == JsonValueKind.String
                ? id.GetString()
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
