// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

public sealed partial class LumoraClient
{
    private static readonly IReadOnlyList<string> NoDevices = Array.Empty<string>();

    // its own client so a redirect stays a redirect: an older service sends a missing route on to the website, and
    // following that every probe would load the website for nothing
    private static readonly HttpClient ProbeHttp = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };

    // set by the engine. null or a throw just means the request goes without, an older server ignores the block
    public Func<Task<DeviceEvidence?>>? DeviceEvidenceProvider { get; set; }

    private async Task<DeviceEvidence?> EvidenceAsync()
    {
        var provider = DeviceEvidenceProvider;
        if (provider == null)
            return null;
        try
        {
            return await provider().ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // the joiner's key plus the pseudonyms of its machine this host is allowed to keep, and whether that machine is
    // muted or a spectator by a machine ban. the same checks as GetSessionPublicKeyAsync, the host's token rides along
    // on the client's default header when signed in. an older service sends none of the extras
    public async Task<JoinerKey> GetJoinerKeyAsync(string userId, string sessionId, string? worldSessionId = null, bool mature = false)
    {
        if (!IsPlainId(userId) || !IsPlainId(sessionId))
            return new JoinerKey(null, null, NoDevices, false, false);
        var query = string.IsNullOrEmpty(worldSessionId) ? string.Empty : "?world=" + Uri.EscapeDataString(worldSessionId);
        if (mature)
            query += (query.Length == 0 ? "?" : "&") + "mature=true";
        var result = await SendAsync<SessionKeyInfo>(_api, HttpMethod.Get,
            $"{ServiceConfig.Current.ApiBase}/api/user/{userId}/rsa/{sessionId}{query}", null, auth: true, CancellationToken.None);
        if (result.Failed || result.Data == null || string.IsNullOrEmpty(result.Data.PublicKey))
            return new JoinerKey(null, result.Error, NoDevices, false, false);
        if (!string.Equals(result.Data.UserId, userId, StringComparison.Ordinal)
            || !string.Equals(result.Data.SessionId, sessionId, StringComparison.Ordinal))
            return new JoinerKey(null, null, NoDevices, false, false);
        try
        {
            var machine = result.Data.Machine;
            return new JoinerKey(Convert.FromBase64String(result.Data.PublicKey), null, Plain(result.Data.Devices),
                machine?.Mute == true, machine?.Spectator == true);
        }
        catch
        {
            return new JoinerKey(null, null, NoDevices, false, false);
        }
    }

    // only a real yes from the route counts as Live. a missing route on an older service is an empty 404 the service
    // turns into a redirect, a switched off one is a 404 with a body, both are Off
    public async Task<DeviceServiceState> ProbeDeviceServiceAsync(CancellationToken ct)
    {
        if (!Connectivity.IsOnline)
            return DeviceServiceState.Unknown;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ServiceConfig.Current.ApiBase}/api/device/status");
            using var response = await ProbeHttp.SendAsync(request, ct).ConfigureAwait(false);
            if ((int)response.StatusCode >= 500)
                return DeviceServiceState.Unknown;
            if (!response.IsSuccessStatusCode)
                return DeviceServiceState.Off;
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if ((property.NameEquals("Live") || property.NameEquals("live")) && property.Value.ValueKind == JsonValueKind.True)
                            return DeviceServiceState.Live;
                    }
                }
            }
            catch (JsonException)
            {
                // the website's page, not us
            }
            return DeviceServiceState.Off;
        }
        catch (Exception)
        {
            return DeviceServiceState.Unknown;
        }
    }

    public Task<ApiResponse<DeviceChallenge>> StartDeviceAttestationAsync(byte[] modulus, byte[] exponent, byte[] binding, CancellationToken ct)
    {
        if (!IsAuthenticated)
            return Task.FromResult(ApiResponse<DeviceChallenge>.Fail(HttpStatusCode.Unauthorized, "Not authenticated"));
        return SendAsync<DeviceChallenge>(_api, HttpMethod.Post, $"{ServiceConfig.Current.ApiBase}/api/device/attest/start",
            CreateJsonContent(new { Modulus = Convert.ToBase64String(modulus), Exponent = Convert.ToBase64String(exponent), Binding = Convert.ToBase64String(binding) }),
            auth: true, ct);
    }

    public async Task<bool> FinishDeviceAttestationAsync(string id, byte[] secret, CancellationToken ct)
    {
        if (!IsAuthenticated)
            return false;
        var result = await SendAsync<JsonElement>(_api, HttpMethod.Post, $"{ServiceConfig.Current.ApiBase}/api/device/attest/finish",
            CreateJsonContent(new { Id = id, Secret = Convert.ToBase64String(secret) }), auth: true, ct).ConfigureAwait(false);
        return result.Success;
    }

    private static IReadOnlyList<string> Plain(List<string>? devices)
    {
        if (devices == null || devices.Count == 0)
            return NoDevices;
        var plain = new List<string>(devices.Count);
        foreach (var device in devices)
        {
            if (IsPlainId(device) && device.Length <= 32)
                plain.Add(device);
        }
        return plain;
    }
}
