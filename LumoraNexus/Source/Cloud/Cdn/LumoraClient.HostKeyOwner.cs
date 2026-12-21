// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// the account's own server keys and guest lists, with the normal sign in. a refusal comes back with the service's
// reason in Error (wrong_password, not_supporter, too_many_keys...). the password only goes in the body, nothing here
// logs a body - xlinka
public sealed partial class LumoraClient
{
    private static string HostKeysRoot => $"{ServiceConfig.Current.ApiBase}/api/user/host-keys";

    public Task<ApiResponse<List<HostKeyInfo>>> ListHostKeys(CancellationToken ct = default)
        => HostKeyCall<List<HostKeyInfo>>(HttpMethod.Get, HostKeysRoot, null, ct);

    // no guest list is all the owner's friends - xlinka
    public Task<ApiResponse<HostKeyIssued>> CreateHostKey(string name, string password, string? guestListId, CancellationToken ct = default)
        => HostKeyCall<HostKeyIssued>(HttpMethod.Post, HostKeysRoot, guestListId == null
            ? new { Name = name, Password = password }
            : new { Name = name, Password = password, GuestListId = guestListId }, ct);

    // same server id, a new key. a grace of 0 stops the old key at once, up to 24 keeps it working that many hours.
    // left out the key keeps its guest list, setGuests sends guestListId and null there is all the owner's friends - xlinka
    public Task<ApiResponse<HostKeyIssued>> RotateHostKey(string keyId, string password, int oldKeyGraceHours, bool setGuests,
        string? guestListId, CancellationToken ct = default)
        => HostKeyCall<HostKeyIssued>(HttpMethod.Post, $"{HostKeysRoot}/{Segment(keyId)}/rotate", setGuests
            ? new { Password = password, OldKeyGraceHours = oldKeyGraceHours, GuestListId = guestListId }
            : new { Password = password, OldKeyGraceHours = oldKeyGraceHours }, ct);

    public Task<ApiResponse<JsonElement>> RenameHostKey(string keyId, string name, CancellationToken ct = default)
        => HostKeyCall<JsonElement>(HttpMethod.Patch, $"{HostKeysRoot}/{Segment(keyId)}", new { Name = name }, ct);

    // null sends an explicit null, back to all the owner's friends - xlinka
    public Task<ApiResponse<JsonElement>> SetHostKeyGuestList(string keyId, string? guestListId, CancellationToken ct = default)
        => HostKeyCall<JsonElement>(HttpMethod.Patch, $"{HostKeysRoot}/{Segment(keyId)}", new { GuestListId = guestListId }, ct);

    // GUEST LISTS
    // every change to a list answers with the whole list, members with their names - xlinka

    private static string GuestListsRoot => $"{ServiceConfig.Current.ApiBase}/api/user/guest-lists";

    public Task<ApiResponse<List<GuestListInfo>>> ListGuestLists(CancellationToken ct = default)
        => HostKeyCall<List<GuestListInfo>>(HttpMethod.Get, GuestListsRoot, null, ct);

    public Task<ApiResponse<GuestListInfo>> CreateGuestList(string name, CancellationToken ct = default)
        => HostKeyCall<GuestListInfo>(HttpMethod.Post, GuestListsRoot, new { Name = name }, ct);

    public Task<ApiResponse<GuestListInfo>> RenameGuestList(string listId, string name, CancellationToken ct = default)
        => HostKeyCall<GuestListInfo>(HttpMethod.Patch, $"{GuestListsRoot}/{Segment(listId)}", new { Name = name }, ct);

    // keys that used it go back to all the owner's friends, the service does that part - xlinka
    public Task<ApiResponse<JsonElement>> DeleteGuestList(string listId, CancellationToken ct = default)
        => HostKeyCall<JsonElement>(HttpMethod.Delete, $"{GuestListsRoot}/{Segment(listId)}", null, ct);

    public Task<ApiResponse<GuestListInfo>> AddGuestListMember(string listId, string userId, CancellationToken ct = default)
        => HostKeyCall<GuestListInfo>(HttpMethod.Put, $"{GuestListsRoot}/{Segment(listId)}/members/{Segment(userId)}", null, ct);

    public Task<ApiResponse<GuestListInfo>> RemoveGuestListMember(string listId, string userId, CancellationToken ct = default)
        => HostKeyCall<GuestListInfo>(HttpMethod.Delete, $"{GuestListsRoot}/{Segment(listId)}/members/{Segment(userId)}", null, ct);

    // at once, its server's tokens end and its listings come down - xlinka
    public Task<ApiResponse<JsonElement>> RevokeHostKey(string keyId, CancellationToken ct = default)
        => HostKeyCall<JsonElement>(HttpMethod.Delete, $"{HostKeysRoot}/{Segment(keyId)}", null, ct);

    public Task<ApiResponse<AccountRolesInfo>> GetOwnRoles(CancellationToken ct = default)
        => HostKeyCall<AccountRolesInfo>(HttpMethod.Get, $"{ServiceConfig.Current.ApiBase}/api/staff/me", null, ct);

    // these routes answer { reason, message }, the reason goes where the other routes put their error code - xlinka
    private async Task<ApiResponse<T>> HostKeyCall<T>(HttpMethod method, string url, object? payload, CancellationToken ct)
    {
        var answer = await SendAsync<T>(_api, method, url, payload == null ? null : CreateJsonContent(payload), auth: true, ct).ConfigureAwait(false);
        if (answer.Success || answer.Error != null || ReasonOf(answer.RawBody) is not { } reason)
            return answer;
        return new ApiResponse<T>
        {
            Success = false,
            Status = answer.Status,
            Message = answer.Message,
            Error = reason,
            RawBody = answer.RawBody,
            RetryAfterSeconds = answer.RetryAfterSeconds,
        };
    }
}
