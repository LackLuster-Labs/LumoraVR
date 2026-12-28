// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.


using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

public sealed partial class LumoraClient : IDisposable, IProtectionRoutes
{
    private readonly HttpClient _api;
    private readonly HttpClient _content;
    private readonly JsonSerializerOptions _json;
    private readonly string _deviceId;
    private Session? _session;

    // per-login account keypair for join verification. fresh every sign in, private half stays in memory
    // public half goes to the backend so a host can fetch it and verify us. cleared on sign out -xlinka
    private RSA? _accountKey;
    private string? _accountUserId;
    private string? _hostIdentityId;
    private string? _accountSessionId;
    // build identity the account key was published with, so a host's fetch gets refused for another build's session
    private string? _publishedBuild;

    public const int DefaultChunkSize = 4 * 1024 * 1024;

    public static TimeSpan ApiTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public static TimeSpan ContentTimeout { get; set; } = TimeSpan.FromMinutes(10);
    // no body bytes for this long = a dead connection, same as ContentCache.StallTimeout. ContentTimeout stops at the
    // headers when the body is streamed, so a read on a link that died mid-file waited for good and kept its transfer
    // row Active, an avatar's arrival card sat at Downloading 99% behind it - xlinka
    public static TimeSpan ContentStallTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public static bool EnableCompression { get; set; } = false;

    public string DeviceId => _deviceId;
    public Session? CurrentSession => _session;
    public bool IsAuthenticated => _session != null && !string.IsNullOrEmpty(_session.Token);

    // JWT jti once signed in, else null
    public string? AccountSessionId => _accountSessionId;
    public string? AccountUserId => _accountUserId;
    // who the join key is published under and what a host offers joiners: the account, or a server's own id when a host
    // key signed in - xlinka
    public string? JoinIdentityId => _hostIdentityId ?? _accountUserId;
    // DER SubjectPublicKeyInfo, else null
    public byte[]? AccountPublicKey => _accountKey?.ExportSubjectPublicKeyInfo();
    public bool HasAccountIdentity => _accountKey != null && !string.IsNullOrEmpty(JoinIdentityId) && !string.IsNullOrEmpty(_accountSessionId);

    // build identity reported with the account key, null until known. set by the engine
    public Func<string?>? BuildProvider { get; set; }

    // signs a host's join challenge nonce
    public byte[]? SignWithAccountKey(byte[] nonce)
        => _accountKey?.SignData(nonce, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    public event Action<Session>? Authenticated;
    public event Action? SignedOut;
    // runs before sign out while the token is still valid, so the last cloud variable writes go out
    public Func<Task>? BeforeSignOut { get; set; }
    // fires after sign in once the account key is published or failed, and after sign out
    // Authenticated fires before the key even exists, annoyingly, so anything proving the account to a host waits for this
    public event Action? AccountIdentityChanged;


    public LumoraClient(string deviceId, string appName = "LumoraVR", string version = "0.1.0")
    {
        _deviceId = deviceId;
        var userAgent = new ProductInfoHeaderValue(appName, version);

        var apiHandler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };
        _api = new HttpClient(apiHandler) { Timeout = ApiTimeout };
        _api.DefaultRequestHeaders.UserAgent.Add(userAgent);
        _api.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
        _api.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        _api.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("deflate"));

        var contentHandler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        };
        _content = new HttpClient(contentHandler) { Timeout = ContentTimeout };
        _content.DefaultRequestHeaders.UserAgent.Add(userAgent);
        _content.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
        _content.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

        _json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };
    }

    public void Dispose()
    {
        _accountKey?.Dispose();
        _api.Dispose();
        _content.Dispose();
    }

    #region Auth

    public async Task<ApiResponse<Session>> SignIn(string username, string password, bool remember = false, string? twoFactorCode = null)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse<Session>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        // the machine name stays home, it often carries the owner's real name. hashed identifiers go instead
        var device = await EvidenceAsync();
        object payload = string.IsNullOrEmpty(twoFactorCode)
            ? new { Username = username, Password = password, Remember = remember, Device = device }
            : new { Username = username, Password = password, Remember = remember, Device = device, TwoFactorCode = twoFactorCode };

        var result = await PostAsync<Session>($"{ServiceConfig.Current.ApiBase}/api/user/login", payload);
        if (result.Failed)
            return new ApiResponse<Session>
            {
                Status = result.Status,
                Message = SignInError(result.Status, !string.IsNullOrEmpty(twoFactorCode)),
                Error = result.Error,
                RetryAfterSeconds = result.RetryAfterSeconds,
            };

        if (result.Success && result.Data != null)
        {
            ApplySession(result.Data);
            await EstablishAccountIdentityAsync(result.Data);
        }

        return result;
    }

    // fixed wording for login failures, never response bodies or account details in the dialog
    // login returns 403 after the credential check to ask for a 2FA code
    private static string SignInError(HttpStatusCode status, bool sentCode) => status switch
    {
        HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized => sentCode
            ? "Invalid login credentials or two-factor code."
            : "Invalid login credentials.",
        HttpStatusCode.Forbidden => "Enter your two-factor code.",
        HttpStatusCode.Locked => "This account is suspended.",
        HttpStatusCode.TooManyRequests => "Too many sign-in attempts. Please wait and try again.",
        HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => "Sign-in timed out. Please try again.",
        HttpStatusCode.ServiceUnavailable => "Unable to reach the sign-in service. Please try again.",
        _ when (int)status >= 500 => "Unable to sign in right now. Please try again later.",
        _ => "Unable to sign in. Please try again."
    };

    public async Task<ApiResponse<Session>> SignInWithToken(string userId, string token)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse<Session>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        var payload = new { UserId = userId, Token = token, Device = await EvidenceAsync() };
        var result = await PostAsync<Session>($"{ServiceConfig.Current.ApiBase}/api/user/token", payload);

        if (result.Success && result.Data != null)
        {
            ApplySession(result.Data);
            await EstablishAccountIdentityAsync(result.Data);
        }

        return result;
    }

    public async Task<ApiResponse> SignOut()
    {
        if (!IsAuthenticated)
            return ApiResponse.Ok();

        if (BeforeSignOut is { } last)
        {
            try
            {
                await last();
            }
            catch (Exception)
            {
                // what did not go out in time is lost, never a reason to stay signed in
            }
        }

        if (!Connectivity.IsOnline)
        {
            ClearSession();
            return ApiResponse.Ok("Signed out locally (offline)");
        }

        var result = await PostAsync($"{ServiceConfig.Current.ApiBase}/api/user/logout", null);
        ClearSession();
        return result;
    }

    public void SetSession(Session session) => ApplySession(session);

    // no accounts service call, every service call checks the token so a stale one gets refused there -xlinka
    public void RestoreSession(string userId, string token)
    {
        _accountUserId = userId;
        ApplySession(new Session { Token = token });
    }

    private void ApplySession(Session session)
    {
        _session = session;
        _api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        Authenticated?.Invoke(session);
    }

    private void ClearSession()
    {
        _session = null;
        _accountKey?.Dispose();
        _accountKey = null;
        _accountUserId = null;
        _hostIdentityId = null;
        _accountSessionId = null;
        _publishedBuild = null;
        _api.DefaultRequestHeaders.Authorization = null;
        SetRepresentedGroup(null);
        SignedOut?.Invoke();
        AccountIdentityChanged?.Invoke();
    }

    // makes this logins account keypair and publishes the public half so a host can verify us on join
    // best effort, on failure like no session id or offline theres no account identity and joins fall back to machine
    // key only, guest -xlinka
    private async Task EstablishAccountIdentityAsync(Session session)
    {
        try
        {
            await PublishAccountKeyAsync(session);
        }
        finally
        {
            AccountIdentityChanged?.Invoke();
        }
    }

    private async Task PublishAccountKeyAsync(Session session)
    {
        try
        {
            if (string.IsNullOrEmpty(session.SessionId))
                return; // backend didn't hand us a session id, can't bind a key to it

            var me = await GetCurrentUser();
            if (me.Failed || me.Data == null || string.IsNullOrEmpty(me.Data.Id))
                return;

            _accountKey?.Dispose();
            _accountKey = RSA.Create(2048);
            _accountUserId = me.Data.Id;
            _accountSessionId = session.SessionId;

            var publicKey = Convert.ToBase64String(_accountKey.ExportSubjectPublicKeyInfo());
            var build = BuildProvider?.Invoke();
            var publish = await PutAsync(
                $"{ServiceConfig.Current.ApiBase}/api/user/{_accountUserId}/rsa/{_accountSessionId}",
                new { PublicKey = publicKey, Build = build });
            _publishedBuild = publish.Failed ? null : build;

            if (publish.Failed)
            {
                // couldnt publish so the key is useless to a host, drop it so HasAccountIdentity is honest
                _accountKey?.Dispose();
                _accountKey = null;
                _accountUserId = null;
                _accountSessionId = null;
            }
        }
        catch
        {
            _accountKey?.Dispose();
            _accountKey = null;
            _accountUserId = null;
            _accountSessionId = null;
        }

        // load the represented group now so the first world we join already shows the card
        // outside the try above on purpose, a failure here must not drop the account key
        try { await RefreshRepresentedGroupAsync(); } catch { /* no card is a fine outcome */ }
    }

    // build identity changed, known after sign in or something got loaded into the game, so republish the same key
    // with it
    // no-op when signed out or the service already has this build
    public async Task RepublishBuildAsync()
    {
        var key = _accountKey;
        string? userId = JoinIdentityId, sessionId = _accountSessionId;
        var build = BuildProvider?.Invoke();
        if (key == null || string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(build)
            || string.Equals(build, _publishedBuild, StringComparison.Ordinal))
            return;
        try
        {
            var publish = await PutAsync(
                $"{ServiceConfig.Current.ApiBase}/api/user/{userId}/rsa/{sessionId}",
                new { PublicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), Build = build });
            if (!publish.Failed)
                _publishedBuild = build;
        }
        catch
        {
            // next change retries, the host's handshake check still applies meanwhile
        }
    }

    // DER SubjectPublicKeyInfo bytes, or null with the services code when given
    // "email_not_verified" = account held back from other users worlds
    // "build_mismatch" = account reported other game files than worldSessionId was listed with
    // "age_not_verified" = session marked mature by the host or directory, account has no age flag
    public async Task<(byte[]? Key, string? Refusal)> GetSessionPublicKeyAsync(string userId, string sessionId, string? worldSessionId = null, bool mature = false)
    {
        if (!IsPlainId(userId) || !IsPlainId(sessionId))
            return (null, null);
        var query = string.IsNullOrEmpty(worldSessionId) ? string.Empty : "?world=" + Uri.EscapeDataString(worldSessionId);
        if (mature)
            query += (query.Length == 0 ? "?" : "&") + "mature=true";
        var result = await SendAsync<SessionKeyInfo>(_api, HttpMethod.Get,
            $"{ServiceConfig.Current.ApiBase}/api/user/{userId}/rsa/{sessionId}{query}", null, auth: false, CancellationToken.None);
        if (result.Failed || result.Data == null || string.IsNullOrEmpty(result.Data.PublicKey))
            return (null, result.Error);
        // a key filed under any other account or login proves nothing about this one
        if (!string.Equals(result.Data.UserId, userId, StringComparison.Ordinal)
            || !string.Equals(result.Data.SessionId, sessionId, StringComparison.Ordinal))
            return (null, null);
        try { return (Convert.FromBase64String(result.Data.PublicKey), null); }
        catch { return (null, null); }
    }

    // ids a peer hands us end up in api paths and Uri folds dot segments away, so a session id like
    // ../../<id>/rsa/<login> would fetch somebody elses key and walk the joiner in as whoever they named.
    // letters digits - and _ only - xlinka
    public static bool IsPlainId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 128)
            return false;
        foreach (char c in id)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
                return false;
        }
        return true;
    }

    // public user record incl platform ban status, for a host to gate a join
    // world bans are separate, host side in BanManager. null if the call fails -xlinka
    public Task<ApiResponse<PublicUserInfo>> GetPlatformUserAsync(string userId)
        => IsPlainId(userId)
            ? GetAsync<PublicUserInfo>($"{ServiceConfig.Current.ApiBase}/api/user/{userId}")
            : Task.FromResult(ApiResponse<PublicUserInfo>.Fail(HttpStatusCode.BadRequest, "Not an account id"));

    #endregion

    #region User Profile

    public Task<ApiResponse<UserProfile>> GetCurrentUser()
        => GetAsync<UserProfile>($"{ServiceConfig.Current.ApiBase}/api/user/me");

    // public profile by id, bio, status, badges, ban status -xlinka
    public Task<ApiResponse<PublicUserInfo>> GetPublicUser(string userId)
        => IsPlainId(userId)
            ? GetAsync<PublicUserInfo>($"{ServiceConfig.Current.ApiBase}/api/user/{userId}")
            : Task.FromResult(ApiResponse<PublicUserInfo>.Fail(HttpStatusCode.BadRequest, "Not an account id"));

    public Task<ApiResponse<AccountSettingsResponse>> GetAccountSettings()
        => GetAsync<AccountSettingsResponse>($"{ServiceConfig.Current.ApiBase}/api/user/settings");

    public Task<ApiResponse<AccountSettingsResponse>> MergeAccountSettings(IReadOnlyList<AccountSettingEntry> entries)
        => PostAsync<AccountSettingsResponse>($"{ServiceConfig.Current.ApiBase}/api/user/settings", new { entries });

    public Task<ApiResponse<OnlineCounts>> ReportPresence(string clientId, string platform)
        => PostAsync<OnlineCounts>($"{ServiceConfig.Current.ApiBase}/api/presence", new { clientId, platform });

    public async Task<ApiResponse> UpdateProfile(string bio, string status)
    {
        if (!IsAuthenticated)
            return ApiResponse.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        var payload = new { Bio = bio, Status = status };
        return await PutAsync($"{ServiceConfig.Current.ApiBase}/api/user/profile", payload);
    }

    public async Task<ApiResponse> ChangePassword(string currentPassword, string newPassword)
    {
        if (!IsAuthenticated)
            return ApiResponse.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        var payload = new { CurrentPassword = currentPassword, NewPassword = newPassword };
        return await PostAsync($"{ServiceConfig.Current.ApiBase}/api/user/reset-password", payload);
    }

    public async Task<ApiResponse<TwoFactorSetup>> Enable2FA(string password)
    {
        if (!IsAuthenticated)
            return ApiResponse<TwoFactorSetup>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        var payload = new { Password = password };
        return await PostAsync<TwoFactorSetup>($"{ServiceConfig.Current.ApiBase}/api/user/enable2fa", payload);
    }

    // swaps the authenticator while 2FA is on. code can be empty right after a recovery code sign in
    public async Task<ApiResponse<TwoFactorSetup>> Replace2FA(string password, string? code)
    {
        if (!IsAuthenticated)
            return ApiResponse<TwoFactorSetup>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        var payload = new { Password = password, Code = code };
        return await PostAsync<TwoFactorSetup>($"{ServiceConfig.Current.ApiBase}/api/user/replace2fa", payload);
    }

    public async Task<ApiResponse> Verify2FA(string code)
    {
        if (!IsAuthenticated)
            return ApiResponse.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        var payload = new { Code = code };
        return await PostAsync($"{ServiceConfig.Current.ApiBase}/api/user/verify2fa", payload);
    }

    // no credentials come back, caller signs in with what it sent. a refusal keeps the body naming the field
    // 423 = this machine may not make an account, the same answer a banned sign-in gets
    public async Task<ApiResponse<UserProfile>> Register(string username, string email, string password)
        => await SendAsync<UserProfile>(_api, HttpMethod.Post, $"{ServiceConfig.Current.ApiBase}/api/user/register",
            CreateJsonContent(new { Username = username, Email = email, Password = password, Device = await EvidenceAsync() }), auth: false, CancellationToken.None);

    // resends the confirmation mail to the signed-in accounts address
    // refusal in Error is too_soon (retryAfter in the body), mail_unavailable or already_verified
    public async Task<ApiResponse> ResendVerificationEmail()
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        return await SendAsync<JsonElement>(_api, HttpMethod.Post,
            $"{ServiceConfig.Current.ApiBase}/api/user/resend-verification?userId={Uri.EscapeDataString(id.Data)}", null, auth: true,
            CancellationToken.None);
    }

    #endregion

    #region Inventory

    private async Task<ApiResponse<string>> ResolveUserIdAsync()
    {
        if (!IsAuthenticated)
            return ApiResponse<string>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        if (!string.IsNullOrEmpty(_accountUserId))
            return ApiResponse<string>.Ok(_accountUserId!);

        var me = await GetCurrentUser();
        if (me.Failed || me.Data == null || string.IsNullOrEmpty(me.Data.Id))
            return ApiResponse<string>.Fail(me.Status, me.Message);

        _accountUserId = me.Data.Id;
        return ApiResponse<string>.Ok(_accountUserId!);
    }

    public Task<ApiResponse<string>> ResolveAccountUserId() => ResolveUserIdAsync();

    public async Task<ApiResponse<UserQuotaResponse>> GetQuota()
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse<UserQuotaResponse>.Fail(id.Status, id.Message);

        return await GetAsync<UserQuotaResponse>($"{ServiceConfig.Current.ContentBase}/api/inventory/users/{id.Data}/quota");
    }
    public async Task<ApiResponse<FolderSummary>> UpsertFolder(string folderId, string name, string? parentId, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse<FolderSummary>.Fail(id.Status, id.Message);

        var payload = new { Name = name, ParentId = string.IsNullOrEmpty(parentId) ? InventoryRoot : parentId };
        var answer = await SendAsync<JsonElement>(_api, HttpMethod.Put,
            $"{InventoryOf(id.Data)}/folders/{Uri.EscapeDataString(folderId)}",
            CreateJsonContent(payload), auth: true, CancellationToken.None);
        return answer.Success ? ApiResponse<FolderSummary>.Ok(Read<FolderSummary>(answer.Data)!) : Refused<FolderSummary>(answer);
    }

    // inventory browsing, one folders direct children or a search over the whole tree. "root" is the top
    public const string InventoryRoot = "root";

    // the game's own library, a group under this id. shows as a folder at the top of every signed-in inventory, staff
    // save into it
    public const string InventoryLibrary = "G-00000000-0000-4000-8000-00000000f11b";

    private async Task<ApiResponse<string>> OwnerOrSelfAsync(string? ownerId)
    {
        if (string.IsNullOrEmpty(ownerId))
            return await ResolveUserIdAsync();
        return IsAuthenticated
            ? ApiResponse<string>.Ok(ownerId!)
            : ApiResponse<string>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");
    }

    private static string InventoryOf(string ownerId)
        => $"{ServiceConfig.Current.ContentBase}/api/inventory/users/{Uri.EscapeDataString(ownerId)}";

    public async Task<ApiResponse<FolderContents>> GetFolderContents(string? folderId, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse<FolderContents>.Fail(id.Status, id.Message);
        var folder = string.IsNullOrEmpty(folderId) ? InventoryRoot : folderId;
        return await GetAsync<FolderContents>($"{InventoryOf(id.Data)}/folders/{Uri.EscapeDataString(folder)}/contents");
    }

    public async Task<ApiResponse<FolderContents>> SearchInventory(string query, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse<FolderContents>.Fail(id.Status, id.Message);
        return await GetAsync<FolderContents>($"{InventoryOf(id.Data)}/search?q={Uri.EscapeDataString(query)}");
    }

    public Task<ApiResponse<GroupInventoryQuota>> GetGroupInventoryQuota(string groupId)
        => GetAsync<GroupInventoryQuota>($"{InventoryOf(groupId)}/quota");

    // upsert under the client-chosen id so a resend after a lost response changes nothing
    // gone folder 404 Error "folder", foreign id 409 "id-taken", too big 413 "quota", view-only folder 403
    // "read-only", item saved from another machine since baseVersion 409 "version-conflict" -xlinka
    // mature null keeps what the service has, a world never sends it
    public async Task<ApiResponse<InventoryItemInfo>> UpsertInventoryItem(string itemId, string fileHash, string name, string kind,
        string? folderId, string? thumbnailHash, long fileBytes, string? worldMode, IReadOnlyList<AssetManifestEntry> manifest,
        CancellationToken ct = default, string? ownerId = null, long? baseVersion = null, bool? mature = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse<InventoryItemInfo>.Fail(id.Status, id.Message);
        var payload = new
        {
            Name = name,
            Kind = kind,
            FolderId = string.IsNullOrEmpty(folderId) ? InventoryRoot : folderId,
            FileHash = fileHash,
            FileBytes = fileBytes,
            ThumbnailHash = thumbnailHash,
            WorldMode = worldMode,
            Manifest = manifest,
            BaseVersion = baseVersion,
            Mature = mature,
        };
        var answer = await SendAsync<JsonElement>(_api, HttpMethod.Put,
            $"{InventoryOf(id.Data)}/items/{Uri.EscapeDataString(itemId)}",
            CreateJsonContent(payload), auth: true, ct);
        return answer.Success ? ApiResponse<InventoryItemInfo>.Ok(Read<InventoryItemInfo>(answer.Data)!) : Refused<InventoryItemInfo>(answer);
    }

    public async Task<ApiResponse> RenameInventoryItem(string itemId, string name, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        var result = await PatchAsync<InventoryItemInfo>($"{InventoryOf(id.Data)}/items/{Uri.EscapeDataString(itemId)}", new { Name = name });
        return result.Success ? ApiResponse.Ok() : ApiResponse.Fail(result.Status, result.Message);
    }

    // refusal keeps the services code. "needs-approval" = group builder, files a request
    public async Task<ApiResponse> DeleteInventoryItem(string itemId, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        return await SendAsync<JsonElement>(_api, HttpMethod.Delete, $"{InventoryOf(id.Data)}/items/{Uri.EscapeDataString(itemId)}",
            null, auth: true, CancellationToken.None);
    }

    // one of ownerId's items if this account can reach it. 403 for both hidden and missing
    public Task<ApiResponse<InventoryItemInfo>> GetInventoryItem(string ownerId, string itemId)
        => SendAsync<InventoryItemInfo>(_api, HttpMethod.Get, $"{InventoryOf(ownerId)}/items/{Uri.EscapeDataString(itemId)}",
            null, auth: true, CancellationToken.None);

    // sibling name clash is 409 Error "name-taken", body carries that folder (folderId, name)
    // same for MoveFolder and a new folder through UpsertFolder
    public async Task<ApiResponse> RenameFolder(string folderId, string name, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        return await SendAsync<JsonElement>(_api, HttpMethod.Post, $"{InventoryOf(id.Data)}/folders/{Uri.EscapeDataString(folderId)}/rename",
            CreateJsonContent(new { Name = name }), auth: true, CancellationToken.None);
    }

    public async Task<ApiResponse> MoveFolder(string folderId, string? targetFolderId, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        var target = string.IsNullOrEmpty(targetFolderId) || targetFolderId == InventoryRoot ? null : targetFolderId;
        return await SendAsync<JsonElement>(_api, HttpMethod.Post, $"{InventoryOf(id.Data)}/folders/{Uri.EscapeDataString(folderId)}/move",
            CreateJsonContent(new { TargetFolderId = target }), auth: true, CancellationToken.None);
    }

    // with a grant 409 "shared", with a pending delete request 409 "delete-requested"
    // both name it (folderId, name) -xlinka
    public async Task<ApiResponse<FolderMergeResult>> MergeFolder(string folderId, string? targetFolderId, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse<FolderMergeResult>.Fail(id.Status, id.Message);
        var target = string.IsNullOrEmpty(targetFolderId) || targetFolderId == InventoryRoot ? null : targetFolderId;
        var answer = await SendAsync<JsonElement>(_api, HttpMethod.Post, $"{InventoryOf(id.Data)}/folders/{Uri.EscapeDataString(folderId)}/merge",
            CreateJsonContent(new { TargetFolderId = target }), auth: true, CancellationToken.None);
        return answer.Success ? ApiResponse<FolderMergeResult>.Ok(Read<FolderMergeResult>(answer.Data) ?? new FolderMergeResult()) : Refused<FolderMergeResult>(answer);
    }

    public async Task<ApiResponse> DeleteFolder(string folderId, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        return await SendAsync<JsonElement>(_api, HttpMethod.Delete, $"{InventoryOf(id.Data)}/folders/{Uri.EscapeDataString(folderId)}",
            null, auth: true, CancellationToken.None);
    }

    // DELETE REQUESTS
    // group builders request, moderators and up decide

    public Task<ApiResponse<InventoryDeleteRequest>> RequestInventoryDelete(string groupId, string kind, string targetId)
        => SendAsync<InventoryDeleteRequest>(_api, HttpMethod.Post, $"{InventoryOf(groupId)}/delete-requests",
            CreateJsonContent(new { Kind = kind, Id = targetId }), auth: true, CancellationToken.None);

    // moderator+ gets every pending request, a builder only their own
    public Task<ApiResponse<List<InventoryDeleteRequest>>> GetInventoryDeleteRequests(string groupId)
        => SendAsync<List<InventoryDeleteRequest>>(_api, HttpMethod.Get, $"{InventoryOf(groupId)}/delete-requests",
            null, auth: true, CancellationToken.None);

    public Task<ApiResponse<JsonElement>> ApproveInventoryDelete(string groupId, string requestId)
        => SendAsync<JsonElement>(_api, HttpMethod.Post, $"{InventoryOf(groupId)}/delete-requests/{Uri.EscapeDataString(requestId)}/approve",
            CreateJsonContent(new { }), auth: true, CancellationToken.None);

    // moderator deny, or the requester withdrawing it
    public Task<ApiResponse<JsonElement>> DropInventoryDeleteRequest(string groupId, string requestId)
        => SendAsync<JsonElement>(_api, HttpMethod.Delete, $"{InventoryOf(groupId)}/delete-requests/{Uri.EscapeDataString(requestId)}",
            null, auth: true, CancellationToken.None);

    public async Task<ApiResponse> MoveItemToFolder(string itemId, string? targetFolderId, string? ownerId = null)
    {
        var id = await OwnerOrSelfAsync(ownerId);
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        var target = string.IsNullOrEmpty(targetFolderId) || targetFolderId == InventoryRoot ? null : targetFolderId;
        return await PostAsync($"{InventoryOf(id.Data)}/items/{Uri.EscapeDataString(itemId)}/move",
            new { TargetFolderId = target });
    }

    // SHARING

    // who can reach one of ownerId's folders or items. caller must be allowed to share it
    public Task<ApiResponse<InventoryShareListing>> GetInventoryShares(string ownerId, string targetId)
        => SendAsync<InventoryShareListing>(_api, HttpMethod.Get, $"{InventoryOf(ownerId)}/shares/{Uri.EscapeDataString(targetId)}",
            null, auth: true, CancellationToken.None);

    // kind "user" or "group" with that id, or "public" for any link holder. access "read" or "write" (link: read)
    // re-sharing to the same target changes its access
    public Task<ApiResponse<InventoryShareListing>> SetInventoryShare(string ownerId, string targetId, string kind, string? granteeId, string access)
        => SendAsync<InventoryShareListing>(_api, HttpMethod.Put, $"{InventoryOf(ownerId)}/shares/{Uri.EscapeDataString(targetId)}",
            CreateJsonContent(new { Kind = kind, Id = granteeId ?? string.Empty, Access = access }), auth: true, CancellationToken.None);

    // revokes one grant, or every grant on it when kind is null
    public Task<ApiResponse<InventoryShareListing>> RemoveInventoryShare(string ownerId, string targetId, string? kind = null, string? granteeId = null)
    {
        var url = $"{InventoryOf(ownerId)}/shares/{Uri.EscapeDataString(targetId)}";
        if (!string.IsNullOrEmpty(kind))
            url += $"?kind={Uri.EscapeDataString(kind)}&id={Uri.EscapeDataString(granteeId ?? string.Empty)}";
        return SendAsync<InventoryShareListing>(_api, HttpMethod.Delete, url, null, auth: true, CancellationToken.None);
    }

    // shares waiting on this account's yes, newest first - xlinka
    public async Task<ApiResponse<List<InventoryShareRequest>>> GetIncomingShares()
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse<List<InventoryShareRequest>>.Fail(id.Status, id.Message);
        return await SendAsync<List<InventoryShareRequest>>(_api, HttpMethod.Get, $"{InventoryOf(id.Data)}/incoming", null, auth: true, CancellationToken.None);
    }

    // lands in this account's shared with me folder, made with folderName the first time. answers the new entry's row
    public async Task<ApiResponse<JsonElement>> AcceptInventoryShare(string shareId, string folderName)
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse<JsonElement>.Fail(id.Status, id.Message);
        return await SendAsync<JsonElement>(_api, HttpMethod.Post, $"{InventoryOf(id.Data)}/incoming/{Uri.EscapeDataString(shareId)}/accept",
            CreateJsonContent(new { SharedFolderName = folderName }), auth: true, CancellationToken.None);
    }

    // a no to a waiting share, every route it reached this account by
    public async Task<ApiResponse> DeclineInventoryShare(string shareId)
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        return await SendAsync<JsonElement>(_api, HttpMethod.Post, $"{InventoryOf(id.Data)}/incoming/{Uri.EscapeDataString(shareId)}/decline",
            CreateJsonContent(new { }), auth: true, CancellationToken.None);
    }

    public async Task<ApiResponse<List<InventoryShareBlock>>> GetShareBlocks()
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse<List<InventoryShareBlock>>.Fail(id.Status, id.Message);
        return await SendAsync<List<InventoryShareBlock>>(_api, HttpMethod.Get, $"{InventoryOf(id.Data)}/share-blocks", null, auth: true, CancellationToken.None);
    }

    // nothing they share reaches this account any more, apart from the social block. answers the list
    public async Task<ApiResponse<List<InventoryShareBlock>>> BlockSharer(string userId)
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse<List<InventoryShareBlock>>.Fail(id.Status, id.Message);
        return await SendAsync<List<InventoryShareBlock>>(_api, HttpMethod.Put, $"{InventoryOf(id.Data)}/share-blocks/{Uri.EscapeDataString(userId)}",
            CreateJsonContent(new { }), auth: true, CancellationToken.None);
    }

    public async Task<ApiResponse<List<InventoryShareBlock>>> UnblockSharer(string userId)
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse<List<InventoryShareBlock>>.Fail(id.Status, id.Message);
        return await SendAsync<List<InventoryShareBlock>>(_api, HttpMethod.Delete, $"{InventoryOf(id.Data)}/share-blocks/{Uri.EscapeDataString(userId)}",
            null, auth: true, CancellationToken.None);
    }

    public async Task<ApiResponse> AddInventoryLink(string targetOwnerId, string kind, string targetId, string? folderId, string? name = null)
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        var answer = await SendAsync<JsonElement>(_api, HttpMethod.Post, $"{InventoryOf(id.Data)}/links",
            CreateJsonContent(new
            {
                OwnerId = targetOwnerId,
                Kind = kind,
                Id = targetId,
                FolderId = string.IsNullOrEmpty(folderId) ? InventoryRoot : folderId,
                Name = name,
            }), auth: true, CancellationToken.None);
        return answer.Success ? ApiResponse.Ok() : Refused<object>(answer);
    }

    // rename or move a kept link, null leaves that part unchanged
    public async Task<ApiResponse> UpdateInventoryLink(string linkId, string? name, string? folderId)
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        var result = await PatchAsync<JsonElement>($"{InventoryOf(id.Data)}/links/{Uri.EscapeDataString(linkId)}",
            new { Name = name, FolderId = folderId });
        return result.Success ? ApiResponse.Ok() : ApiResponse.Fail(result.Status, result.Message);
    }

    public async Task<ApiResponse> DeleteInventoryLink(string linkId)
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || id.Data == null)
            return ApiResponse.Fail(id.Status, id.Message);
        return await DeleteAsync($"{InventoryOf(id.Data)}/links/{Uri.EscapeDataString(linkId)}");
    }

    #endregion

    #region Variants

    public const string WorkerKeyHeader = "X-Lumora-Worker-Key";

    public Task<ApiResponse<List<VariantInfo>>> ListVariants(string hash) => ListVariants(hash, CancellationToken.None);

    public async Task<ApiResponse<List<VariantInfo>>> ListVariants(string hash, CancellationToken ct)
    {
        var url = $"{ServiceConfig.Current.ContentBase}/api/variants/{Uri.EscapeDataString(hash)}";
        var turns = ContentTurns.For(new Uri(url));
        ApiResponse<List<VariantInfo>> listed;
        using (await turns.WaitAsync(new ContentAsk(ContentUrgency.Lookup, ContentAsk.Current.Rank, 1), ct).ConfigureAwait(false))
            listed = await SendAsync<List<VariantInfo>>(_content, HttpMethod.Get, url, null, auth: false, ct);
        if (listed.Success || listed.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            turns.Eased();
        else if ((int)listed.Status >= 500 || listed.Status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
            turns.Strained();
        return listed.Success && listed.Data == null ? ApiResponse<List<VariantInfo>>.Ok(new List<VariantInfo>()) : listed;
    }

    public Task<ApiResponse> RegisterVariant(string hash, string variantId, string resultHash, long size)
        => RegisterVariant(hash, variantId, resultHash, size, CancellationToken.None);

    public async Task<ApiResponse> RegisterVariant(string hash, string variantId, string resultHash, long size, CancellationToken ct)
    {
        if (!IsAuthenticated)
            return ApiResponse.Fail(HttpStatusCode.Unauthorized, "Not authenticated");
        return await SendAsync<JsonElement>(_api, HttpMethod.Put,
            $"{ServiceConfig.Current.ContentBase}/api/variants/{Uri.EscapeDataString(hash)}/{Uri.EscapeDataString(variantId)}",
            CreateJsonContent(new { ResultHash = resultHash, Size = size }), auth: true, ct);
    }

    // raw blob into the store under the system owner, auth by worker key. the publisher uses it for built-in assets
    public async Task<ApiResponse<string>> WorkerStoreBlob(string workerKey, byte[] bytes, string extension)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"{ServiceConfig.Current.ContentBase}/api/variants/blob?extension={Uri.EscapeDataString(extension)}");
            request.Headers.Add(WorkerKeyHeader, workerKey);
            request.Content = new ByteArrayContent(bytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            using var response = await _content.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                return ApiResponse<string>.Fail(response.StatusCode, ErrorMessage(body));
            using var doc = JsonDocument.Parse(body);
            var hash = doc.RootElement.TryGetProperty("hash", out var h) ? h.GetString() : null;
            return string.IsNullOrEmpty(hash)
                ? ApiResponse<string>.Fail(HttpStatusCode.InternalServerError, "No hash in the answer")
                : ApiResponse<string>.Ok(hash!);
        }
        catch (Exception ex)
        {
            return ApiResponse<string>.Fail(HttpStatusCode.ServiceUnavailable, ex.Message);
        }
    }

    #endregion

    #region Protection

    public Task<ApiResponse<ProtectionKeySet>> GetProtectionKeys(string userId, CancellationToken ct = default)
        => SendAsync<ProtectionKeySet>(_api, HttpMethod.Get,
            $"{ServiceConfig.Current.ApiBase}/api/users/{Uri.EscapeDataString(userId)}/protection-keys", null, auth: false, ct);

    public Task<ApiResponse<SealGrant>> RequestSeal(string itemId, int rules, CancellationToken ct = default)
    {
        if (!IsAuthenticated)
            return Task.FromResult(ApiResponse<SealGrant>.Fail(HttpStatusCode.Unauthorized, "Not authenticated"));
        return SendAsync<SealGrant>(_api, HttpMethod.Post, $"{ServiceConfig.Current.ApiBase}/api/protection/seal",
            CreateJsonContent(new { ItemId = itemId, Rules = rules }), auth: true, ct);
    }

    #endregion

    #region Groups

    // biggest groups first, optional name search
    public Task<ApiResponse<List<GroupInfo>>> GetGroups(string? query = null, int skip = 0, int take = 25)
    {
        var url = $"{ServiceConfig.Current.ApiBase}/api/groups?skip={skip}&take={take}";
        if (!string.IsNullOrWhiteSpace(query))
            url += $"&query={Uri.EscapeDataString(query)}";
        return GetAsync<List<GroupInfo>>(url);
    }

    public Task<ApiResponse<List<GroupInfo>>> GetMyGroups()
        => GetAsync<List<GroupInfo>>($"{ServiceConfig.Current.ApiBase}/api/groups/mine");

    // MyRole is null if the caller isn't a member
    public Task<ApiResponse<GroupInfo>> GetGroup(string groupId)
        => GetAsync<GroupInfo>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}");

    // visibility = Public | Private | Hidden. needs a free group allocation
    public async Task<ApiResponse<GroupInfo>> CreateGroup(string name, string description = "", string visibility = "Public", bool mature = false)
    {
        if (!IsAuthenticated)
            return ApiResponse<GroupInfo>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");
        var payload = new { Name = name, Description = description, Visibility = visibility, Mature = mature };
        return await PostAsync<GroupInfo>($"{ServiceConfig.Current.ApiBase}/api/groups", payload);
    }

    // an invite to private or hidden admits directly, the result says which happened
    // accepting an invite IS this call -xlinka
    public Task<ApiResponse<GroupJoinResult>> JoinGroup(string groupId)
        => PostAsync<GroupJoinResult>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/join", null);

    // owners must transfer or delete the group instead of leaving
    public Task<ApiResponse> LeaveGroup(string groupId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/membership");

    public Task<ApiResponse<List<GroupMemberInfo>>> GetGroupMembers(string groupId)
        => GetAsync<List<GroupMemberInfo>>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/members");

    // admin+. role has to be below the caller, Moderator | Builder | Member, owner can also set Admin
    // Owner isnt settable here, transfer has its own route
    public Task<ApiResponse> SetGroupRole(string groupId, string userId, string role)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/members/{userId}/role", new { Role = role });

    // the groups KickMembers rung, moderators by default, and only members ranked below
    public Task<ApiResponse> KickGroupMember(string groupId, string userId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/members/{userId}");

    // the groups ManageRequests rung, moderators by default
    public Task<ApiResponse<List<GroupJoinRequestInfo>>> GetGroupRequests(string groupId)
        => GetAsync<List<GroupJoinRequestInfo>>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/requests");

    // the groups ManageRequests rung, moderators by default
    public Task<ApiResponse> ApproveGroupRequest(string groupId, string userId)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/requests/{userId}/approve", null);

    // the groups ManageRequests rung, moderators by default
    public Task<ApiResponse> DenyGroupRequest(string groupId, string userId)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/requests/{userId}/deny", null);

    public Task<ApiResponse> TransferGroup(string groupId, string newOwnerUserId)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/transfer/{newOwnerUserId}", null);

    public Task<ApiResponse> DeleteGroup(string groupId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}");

    public Task<ApiResponse<GroupInfo>> UpdateGroup(string groupId, GroupPatch patch)
        => PatchAsync<GroupInfo>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}", patch);

    // admin+. only the keys to change, each to the lowest role allowed. nobody gives a permission to a role above their
    // own or moves one held above it
    public Task<ApiResponse> SetGroupPermissions(string groupId, Dictionary<string, string> permissions)
        => PutAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/permissions", new { Permissions = permissions });

    // the groups BanMembers rung, admins by default
    public Task<ApiResponse<List<GroupBanInfo>>> GetGroupBans(string groupId)
        => GetAsync<List<GroupBanInfo>>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/bans");

    // the groups BanMembers rung, admins by default. also drops the membership, join request and any invite in the same call
    public Task<ApiResponse> BanGroupMember(string groupId, string userId, string? reason = null)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/bans/{userId}", new { Reason = reason ?? "" });

    // the groups BanMembers rung, admins by default
    public Task<ApiResponse> UnbanGroupMember(string groupId, string userId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/bans/{userId}");

    // the groups SetStorage rung, admins by default, a lower rung only for members below it. all slices together must
    // fit the pool or 409
    public Task<ApiResponse> SetGroupMemberStorage(string groupId, string userId, long bytes)
        => PutAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/members/{userId}/storage", new { Bytes = bytes });

    // callers owner pool with each owned groups share. no tier and no groups is total 0 and an empty list, not a failure
    public Task<ApiResponse<GroupStorageInfo>> GetGroupStorage()
        => GetAsync<GroupStorageInfo>($"{ServiceConfig.Current.ApiBase}/api/groups/storage");

    // 404 from an older service
    public Task<ApiResponse<GroupAllowanceInfo>> GetGroupAllowance()
        => GetAsync<GroupAllowanceInfo>($"{ServiceConfig.Current.ApiBase}/api/groups/allowance");

    // owner only, null puts the group back on an even share
    // 409 if the pins exceed the pool, the share drops below what members hold, or the pool is locked and this raises it
    public Task<ApiResponse> SetGroupPool(string groupId, long? bytes)
        => PutAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/pool", new { Bytes = bytes });

    // the groups ManageRequests rung, moderators by default
    public Task<ApiResponse<List<GroupInviteInfo>>> GetGroupInvites(string groupId)
        => GetAsync<List<GroupInviteInfo>>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/invites");

    // the groups ManageRequests rung, moderators by default
    public Task<ApiResponse> InviteToGroup(string groupId, string userId)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/invites/{userId}", null);

    public Task<ApiResponse> WithdrawGroupInvite(string groupId, string userId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/invites/{userId}");

    public Task<ApiResponse<List<GroupInviteSummary>>> GetMyGroupInvites()
        => GetAsync<List<GroupInviteSummary>>($"{ServiceConfig.Current.ApiBase}/api/groups/invites/mine");

    // members only, upcoming skips events that already ended
    public Task<ApiResponse<List<GroupEventInfo>>> GetGroupEvents(string groupId, bool upcoming = true)
        => GetAsync<List<GroupEventInfo>>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/events?upcoming={(upcoming ? "true" : "false")}");

    // builder+ only
    public Task<ApiResponse<GroupEventInfo>> CreateGroupEvent(string groupId, string title, string description,
        string worldName, DateTime startsAt, DateTime? endsAt = null)
    {
        var payload = new
        {
            Title = title,
            Description = description,
            WorldName = worldName,
            StartsAt = startsAt,
            EndsAt = endsAt,
        };
        return PostAsync<GroupEventInfo>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/events", payload);
    }

    // the event's host, or moderator+
    public Task<ApiResponse> DeleteGroupEvent(string groupId, string eventId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/events/{eventId}");

    // members only, newest first
    public Task<ApiResponse<List<GroupAnnouncementInfo>>> GetGroupAnnouncements(string groupId, int take = 25)
        => GetAsync<List<GroupAnnouncementInfo>>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/announcements?take={take}");

    // builder+ only
    public Task<ApiResponse<GroupAnnouncementInfo>> PostGroupAnnouncement(string groupId, string text)
        => PostAsync<GroupAnnouncementInfo>($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/announcements", new { Text = text });

    // the author, or moderator+
    public Task<ApiResponse> DeleteGroupAnnouncement(string groupId, string announcementId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/announcements/{announcementId}");

    // REPRESENTATION
    // account service stores one id and the resolved card only comes back on the callers own public profile, of
    // course
    // so a successful represent call is followed by a profile read -xlinka

    public RepresentedGroupInfo? RepresentedGroup { get; private set; }

    public event Action<RepresentedGroupInfo?>? RepresentedGroupChanged;

    // member only
    public async Task<ApiResponse> RepresentGroup(string groupId)
    {
        if (!IsAuthenticated)
            return ApiResponse.Fail(HttpStatusCode.Unauthorized, "Not authenticated");
        var result = await PutAsync($"{ServiceConfig.Current.ApiBase}/api/groups/{groupId}/represent", null);
        if (result.Success)
            await RefreshRepresentedGroupAsync();
        return result;
    }

    public async Task<ApiResponse> ClearRepresentedGroup()
    {
        if (!IsAuthenticated)
            return ApiResponse.Fail(HttpStatusCode.Unauthorized, "Not authenticated");
        var result = await DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/groups/represent");
        if (result.Success)
            await RefreshRepresentedGroupAsync();
        return result;
    }

    public async Task RefreshRepresentedGroupAsync()
    {
        var id = await ResolveUserIdAsync();
        if (id.Failed || string.IsNullOrEmpty(id.Data))
            return;

        var me = await GetPublicUser(id.Data!);
        if (me.Failed || me.Data == null)
            return;

        SetRepresentedGroup(me.Data.RepresentedGroup);
    }

    private void SetRepresentedGroup(RepresentedGroupInfo? group)
    {
        var current = RepresentedGroup;
        if (current == null && group == null)
            return;
        if (current != null && group != null && current == group)
            return; // records compare by value, so an unchanged profile read raises nothing
        RepresentedGroup = group;
        RepresentedGroupChanged?.Invoke(group);
    }

    #endregion

    #region Social

    // refusals are 400, 403, 404 or 409 with { "message": "..." }, landing in Message
    // lists are never null on success

    public Task<ApiResponse<ProfileInfo>> GetProfile(string userId)
        => GetAsync<ProfileInfo>($"{ServiceConfig.Current.ApiBase}/api/user/{Uri.EscapeDataString(userId)}/profile");

    // null fields unchanged. response is the caller's own view, with real StatusMode
    public Task<ApiResponse<ProfileInfo>> UpdateMyProfile(ProfileUpdate update)
        => SendAsync<ProfileInfo>(_api, HttpMethod.Put, $"{ServiceConfig.Current.ApiBase}/api/user/me/profile",
            CreateJsonContent(update), auth: true, CancellationToken.None);

    // username prefix, min 2 chars. take is 1..50
    public Task<ApiResponse<List<UserSearchResult>>> SearchUsers(string query, int skip = 0, int take = 20)
        => GetAsync<List<UserSearchResult>>(
            $"{ServiceConfig.Current.ApiBase}/api/users/search?q={Uri.EscapeDataString(query ?? "")}&skip={skip}&take={take}");

    // caller's private note on an account, empty or null clears it
    public Task<ApiResponse> SetNote(string userId, string? text)
    {
        var url = $"{ServiceConfig.Current.ApiBase}/api/user/{Uri.EscapeDataString(userId)}/note";
        return string.IsNullOrWhiteSpace(text) ? DeleteAsync(url) : PutAsync(url, new { Text = text });
    }

    // full badge catalogue, granted or not
    public Task<ApiResponse<List<BadgeInfo>>> GetBadges()
        => GetAsync<List<BadgeInfo>>($"{ServiceConfig.Current.ApiBase}/api/badges");

    // every active supporter, public and anonymous, top tier first. same order on every machine
    public Task<ApiResponse<List<SupporterInfo>>> GetSupporters()
        => GetAsync<List<SupporterInfo>>($"{ServiceConfig.Current.ApiBase}/api/patreon/supporters");

    // pinned first, then online, then by name
    public Task<ApiResponse<List<FriendInfo>>> GetFriends()
        => GetAsync<List<FriendInfo>>($"{ServiceConfig.Current.ApiBase}/api/friends");

    // incoming and outgoing, newest first
    public Task<ApiResponse<List<FriendRequestInfo>>> GetFriendRequests()
        => GetAsync<List<FriendRequestInfo>>($"{ServiceConfig.Current.ApiBase}/api/friends/requests");

    public Task<ApiResponse<FriendRequestResult>> SendFriendRequest(string userId)
        => PostAsync<FriendRequestResult>($"{ServiceConfig.Current.ApiBase}/api/friends/requests", new { UserId = userId });

    // the recipient only
    public Task<ApiResponse<FriendInfo>> AcceptFriendRequest(string requestId)
        => PostAsync<FriendInfo>($"{ServiceConfig.Current.ApiBase}/api/friends/requests/{Uri.EscapeDataString(requestId)}/accept", null);

    // the recipient only
    public Task<ApiResponse> DeclineFriendRequest(string requestId)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/friends/requests/{Uri.EscapeDataString(requestId)}/decline", null);

    // the sender only
    public Task<ApiResponse> CancelFriendRequest(string requestId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/friends/requests/{Uri.EscapeDataString(requestId)}");

    public Task<ApiResponse> RemoveFriend(string userId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/friends/{Uri.EscapeDataString(userId)}");

    // the caller's side only
    public Task<ApiResponse> SetFriendPinned(string userId, bool pinned)
    {
        var url = $"{ServiceConfig.Current.ApiBase}/api/friends/{Uri.EscapeDataString(userId)}/pin";
        return pinned ? PutAsync(url, null) : DeleteAsync(url);
    }

    public Task<ApiResponse<List<BlockInfo>>> GetBlocks()
        => GetAsync<List<BlockInfo>>($"{ServiceConfig.Current.ApiBase}/api/blocks");

    // also ends the friendship both ways and any pending request between them
    public Task<ApiResponse> BlockUser(string userId)
        => PutAsync($"{ServiceConfig.Current.ApiBase}/api/blocks/{Uri.EscapeDataString(userId)}", null);

    public Task<ApiResponse> UnblockUser(string userId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/blocks/{Uri.EscapeDataString(userId)}");

    // content client for its long timeout, a 5 MB picture on a slow line outlasts the api clients 30 s
    // bearer on the request. 201 { reportId }. refusals 400, 404 no such account, 409 self, 429 too many this hour -xlinka
    public async Task<ApiResponse<ReportReceipt>> SubmitReport(ReportSubmission report, IProgress<float>? progress = null,
        CancellationToken ct = default)
    {
        if (!IsAuthenticated)
            return ApiResponse<ReportReceipt>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        byte[] body;
        MediaTypeHeaderValue? type;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(report.TargetUserId), "targetUserId");
            form.Add(new StringContent(report.Category), "category");
            form.Add(new StringContent(report.Reason), "reason");
            if (!string.IsNullOrEmpty(report.WorldName))
                form.Add(new StringContent(report.WorldName), "worldName");
            if (!string.IsNullOrEmpty(report.SessionId))
                form.Add(new StringContent(report.SessionId), "sessionId");
            if (report.Image is { Length: > 0 } image)
            {
                var file = new ByteArrayContent(image);
                file.Headers.ContentType = new MediaTypeHeaderValue(report.ImageType ?? "application/octet-stream");
                form.Add(file, "image", string.IsNullOrEmpty(report.ImageName) ? "picture" : report.ImageName);
            }
            type = form.Headers.ContentType;
            body = await form.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }
        return await SendAsync<ReportReceipt>(_content, HttpMethod.Post, $"{ServiceConfig.Current.ApiBase}/api/reports",
            new UploadProgressContent(body, type, progress), auth: true, ct).ConfigureAwait(false);
    }

    // signed-in account's presence for friends. expires after ~2.5 min on the service, so send every minute and on change
    public Task<ApiResponse> ReportMyPresence(PresenceReportBody report)
        => PutAsync($"{ServiceConfig.Current.ApiBase}/api/presence/me", report);

    // newest last message first
    public Task<ApiResponse<List<ChatSummaryInfo>>> GetChats()
        => GetAsync<List<ChatSummaryInfo>>($"{ServiceConfig.Current.ApiBase}/api/chats");

    // newest last. before is a message id to page back from, take is 1..100
    public Task<ApiResponse<List<ChatMessageInfo>>> GetChatMessages(string userId, string? before = null, int take = 50)
    {
        var url = $"{ServiceConfig.Current.ApiBase}/api/chats/{Uri.EscapeDataString(userId)}/messages?take={take}";
        if (!string.IsNullOrEmpty(before))
            url += $"&before={Uri.EscapeDataString(before)}";
        return GetAsync<List<ChatMessageInfo>>(url);
    }

    // friends only. Body for text, Item for an item, never both
    public Task<ApiResponse<ChatMessageInfo>> SendChatMessage(string userId, SendMessageBody message)
        => PostAsync<ChatMessageInfo>($"{ServiceConfig.Current.ApiBase}/api/chats/{Uri.EscapeDataString(userId)}/messages", message);

    public Task<ApiResponse> MarkChatRead(string userId)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/chats/{Uri.EscapeDataString(userId)}/read", null);

    // hides every message so far, caller side only
    public Task<ApiResponse> ClearChat(string userId)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/chats/{Uri.EscapeDataString(userId)}");

    // hides for the caller only, forBoth retracts the caller's own from both sides. a missing message returns done
    public Task<ApiResponse> DeleteChatMessage(string userId, string messageId, bool forBoth)
        => DeleteAsync($"{ServiceConfig.Current.ApiBase}/api/chats/{Uri.EscapeDataString(userId)}/messages"
            + $"?id={Uri.EscapeDataString(messageId)}&for={(forBoth ? "both" : "me")}");

    // one result per id, up to 20 at a time
    public Task<ApiResponse<List<ChatInviteStateInfo>>> GetChatInviteStates(string userId, IReadOnlyList<string> messageIds)
    {
        var escaped = new string[messageIds.Count];
        for (int i = 0; i < escaped.Length; i++)
            escaped[i] = Uri.EscapeDataString(messageIds[i]);
        var ids = string.Join(",", escaped);
        return GetAsync<List<ChatInviteStateInfo>>($"{ServiceConfig.Current.ApiBase}/api/chats/{Uri.EscapeDataString(userId)}/invites?ids={ids}");
    }

    // open asks to be let in, both ways
    public Task<ApiResponse<List<JoinAskInfo>>> GetJoinAsks()
        => GetAsync<List<JoinAskInfo>>($"{ServiceConfig.Current.ApiBase}/api/joinasks");

    // the service works out where the friend is
    public Task<ApiResponse<JoinAskInfo>> AskToJoin(string friendId)
        => PostAsync<JoinAskInfo>($"{ServiceConfig.Current.ApiBase}/api/joinasks", new { UserId = friendId });

    // the asked friend only. invited = the invite is already on its way to them
    public Task<ApiResponse> AnswerJoinAsk(string askerId, string askId, bool invited)
        => PostAsync($"{ServiceConfig.Current.ApiBase}/api/joinasks/{Uri.EscapeDataString(askerId)}/answer", new { Id = askId, Invited = invited });

    #endregion

    #region Content

    public async Task<ApiResponse<List<string>>> MissingContent(IReadOnlyList<string> hashes, CancellationToken ct = default)
    {
        if (!IsAuthenticated)
            return ApiResponse<List<string>>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");
        const int Batch = 512;
        var missing = new List<string>();
        for (int start = 0; start < hashes.Count; start += Batch)
        {
            var batch = new List<string>(System.Math.Min(Batch, hashes.Count - start));
            for (int i = start; i < hashes.Count && i < start + Batch; i++)
                batch.Add(hashes[i]);
            var answer = await SendAsync<MissingContentResponse>(_content, HttpMethod.Post, $"{ServiceConfig.Current.ContentBase}/content/missing",
                CreateJsonContent(new { Hashes = batch }), auth: true, ct);
            if (answer.Failed || answer.Data == null)
                return Refused<List<string>>(answer);
            missing.AddRange(answer.Data.Missing);
        }
        return ApiResponse<List<string>>.Ok(missing);
    }

    public async Task<ApiResponse<byte[]>> FetchContent(string hash, IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        var fetched = await FetchContentTo(hash, buffer, progress, ct).ConfigureAwait(false);
        return fetched.Success ? ApiResponse<byte[]>.Ok(buffer.ToArray()) : ApiResponse<byte[]>.Fail(fetched.Status, fetched.Message);
    }

    // returns the length written. a body short of the declared length is a failed fetch, not a smaller blob
    // waits its turn on the content host first, see ContentTurns
    public async Task<ApiResponse<long>> FetchContentTo(string hash, Stream destination, IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse<long>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");
        ContentTurns.Turn turn;
        try
        {
            turn = await ContentTurns.For(ContentHost).WaitAsync(ContentAsk.Current, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ReportDownload(progress, new TransferProgress { Hash = hash, State = TransferState.Cancelled });
            return ApiResponse<long>.Fail(HttpStatusCode.RequestTimeout, "Cancelled");
        }
        using (turn)
            return await FetchContentHeld(hash, destination, progress, ct).ConfigureAwait(false);
    }

    // where content blobs come from, the host their turns are counted against
    internal static Uri ContentHost => new(ServiceConfig.Current.GetContentUrl(string.Empty));

    // caller already holds a turn for the content host
    internal async Task<ApiResponse<long>> FetchContentHeld(string hash, Stream destination, IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        // a queued turn can outlast the connection
        if (!Connectivity.IsOnline)
            return ApiResponse<long>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        var url = ServiceConfig.Current.GetContentUrl(hash);
        var state = new TransferProgress { Hash = hash, State = TransferState.Active };
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);

        try
        {
            using var response = await _content.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);

            if (!response.IsSuccessStatusCode)
            {
                ReportDownload(progress, state with { State = TransferState.Error });
                if ((int)response.StatusCode >= 500 || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
                    ContentTurns.For(ContentHost).Strained();
                return ApiResponse<long>.Fail(response.StatusCode);
            }

            Connectivity.ReportSuccess();

            var totalBytes = response.Content.Headers.ContentLength ?? 0;
            state = state with { TotalBytes = totalBytes };

            await using var stream = await response.Content.ReadAsStreamAsync(ct);

            // pooled buffer so we dont shit on the gc
            var chunk = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                long received = 0;
                int read;

                while (true)
                {
                    stall.CancelAfter(ContentStallTimeout);
                    read = await stream.ReadAsync(chunk.AsMemory(0, 81920), stall.Token);
                    if (read == 0)
                        break;
                    await destination.WriteAsync(chunk.AsMemory(0, read), ct);
                    received += read;
                    ReportDownload(progress, state with { TransferredBytes = received });
                }

                if (totalBytes > 0 && received != totalBytes)
                {
                    ReportDownload(progress, state with { TransferredBytes = received, State = TransferState.Error });
                    return ApiResponse<long>.Fail(HttpStatusCode.BadGateway, $"The download stopped at {received} of {totalBytes} bytes");
                }

                ReportDownload(progress, state with { TransferredBytes = received, State = TransferState.Completed });
                ContentTurns.For(ContentHost).Eased();
                return ApiResponse<long>.Ok(received);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && stall.IsCancellationRequested)
        {
            ContentTurns.For(ContentHost).Strained();
            ReportDownload(progress, state with { State = TransferState.Error });
            return ApiResponse<long>.Fail(HttpStatusCode.GatewayTimeout, $"The download stalled, nothing came for {ContentStallTimeout.TotalSeconds:0} s");
        }
        catch (OperationCanceledException)
        {
            ReportDownload(progress, state with { State = TransferState.Cancelled });
            return ApiResponse<long>.Fail(HttpStatusCode.RequestTimeout, "Cancelled");
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            ContentTurns.For(ContentHost).Strained();
            ReportDownload(progress, state with { State = TransferState.Error });
            return ApiResponse<long>.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            if (ex is IOException)
                ContentTurns.For(ContentHost).Strained();
            ReportDownload(progress, state with { State = TransferState.Error });
            return ApiResponse<long>.FromException(ex);
        }
    }

    public async Task<ApiResponse<ContentInfo>> UploadContent(byte[] data, string hash, string? extension, string? contentType,
        IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        if (!IsAuthenticated)
            return ApiResponse<ContentInfo>.Fail(HttpStatusCode.Unauthorized, "Not authenticated");

        var state = new TransferProgress { Hash = hash, TotalBytes = data.LongLength, State = TransferState.Queued };
        var contentBase = ServiceConfig.Current.ContentBase;
        for (int round = 0; ; round++)
        {
            var begun = await SendAsync<UploadHandle>(_content, HttpMethod.Post, $"{contentBase}/content/upload/begin",
                CreateJsonContent(new { Hash = hash, Size = data.LongLength, Extension = extension, ContentType = contentType }), auth: true, ct);
            if (begun.Failed || begun.Data == null)
            {
                ReportUpload(progress, state with { State = TransferState.Error });
                return Refused<ContentInfo>(begun);
            }

            var handle = begun.Data;
            if (handle.AlreadyStored || string.IsNullOrEmpty(handle.UploadId))
            {
                ReportUpload(progress, state with { TransferredBytes = data.LongLength, State = TransferState.Completed });
                return ApiResponse<ContentInfo>.Ok(new ContentInfo { Hash = hash, Size = data.LongLength });
            }

            int chunkSize = handle.ChunkSize > 0 ? handle.ChunkSize : DefaultChunkSize;
            int chunks = System.Math.Max(handle.TotalChunks, (int)((data.LongLength + chunkSize - 1) / chunkSize));
            var session = $"{contentBase}/content/upload/{Uri.EscapeDataString(handle.UploadId!)}";
            state = state with { State = TransferState.Active, TransferredBytes = 0 };
            ReportUpload(progress, state);

            ApiResponse? refused = null;
            long sent = 0;
            for (int index = 0; index < chunks; index++)
            {
                int offset = (int)System.Math.Min((long)index * chunkSize, data.LongLength);
                int length = (int)System.Math.Min(chunkSize, data.LongLength - offset);
                var body = new ByteArrayContent(data, offset, length);
                body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                var put = await SendAsync<JsonElement>(_content, HttpMethod.Put, $"{session}/chunk/{index}", body, auth: true, ct);
                if (put.Failed)
                {
                    refused = put;
                    break;
                }
                sent += length;
                ReportUpload(progress, state with { TransferredBytes = sent });
            }

            if (refused == null)
            {
                var finished = await SendAsync<JsonElement>(_content, HttpMethod.Post, $"{session}/finish", null, auth: true, ct);
                if (finished.Success)
                {
                    ReportUpload(progress, state with { TransferredBytes = data.LongLength, State = TransferState.Completed });
                    return ApiResponse<ContentInfo>.Ok(new ContentInfo { Hash = hash, Size = data.LongLength });
                }
                refused = finished;
            }

            bool again = round == 0 && (refused.Error == "no-session" || refused.Error == "missing-chunks");
            if (!again)
            {
                ReportUpload(progress, state with { State = ct.IsCancellationRequested ? TransferState.Cancelled : TransferState.Error });
                return Refused<ContentInfo>(refused);
            }
        }
    }

    #endregion

    #region HTTP

    private async Task<ApiResponse<T>> GetAsync<T>(string url)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        try
        {
            using var response = await _api.GetAsync(url);
            Connectivity.ReportSuccess();

            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                return ApiResponse<T>.Fail(response.StatusCode, ErrorMessage(body));

            // no payload (204, or 200 with an empty body) is success not a parse failure, deserialising empty text
            // throws ffs -xlinka
            if (string.IsNullOrWhiteSpace(body))
                return ApiResponse<T>.Ok(default!);

            var data = JsonSerializer.Deserialize<T>(body, _json);
            return ApiResponse<T>.Ok(data!);
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            return ApiResponse<T>.FromException(ex);
        }
    }

    private async Task<ApiResponse> PostAsync(string url, object? payload)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        try
        {
            using var content = CreateJsonContent(payload);
            using var response = await _api.PostAsync(url, content);
            Connectivity.ReportSuccess();
            var body = await response.Content.ReadAsStringAsync();
            return new ApiResponse
            {
                Success = response.IsSuccessStatusCode,
                Status = response.StatusCode,
                RawBody = body,
                Message = response.IsSuccessStatusCode ? null : ErrorMessage(body),
                Error = response.IsSuccessStatusCode ? null : ErrorCode(body),
                RetryAfterSeconds = response.IsSuccessStatusCode ? 0 : RetryAfter(body),
            };
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            return ApiResponse.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            return ApiResponse.FromException(ex);
        }
    }

    private async Task<ApiResponse<T>> PostAsync<T>(string url, object? payload)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        try
        {
            using var content = CreateJsonContent(payload);
            using var response = await _api.PostAsync(url, content);
            Connectivity.ReportSuccess();

            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                return new ApiResponse<T>
                {
                    Status = response.StatusCode,
                    Message = ErrorMessage(body),
                    Error = ErrorCode(body),
                    RetryAfterSeconds = RetryAfter(body),
                    RawBody = body,
                };
            }

            // no payload (204, or 200 with an empty body) is success not a parse failure, deserialising empty text
            // throws ffs -xlinka
            if (string.IsNullOrWhiteSpace(body))
                return ApiResponse<T>.Ok(default!);

            var data = JsonSerializer.Deserialize<T>(body, _json);
            return ApiResponse<T>.Ok(data!);
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            return ApiResponse<T>.FromException(ex);
        }
    }

    private async Task<ApiResponse> DeleteAsync(string url)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        try
        {
            using var response = await _api.DeleteAsync(url);
            Connectivity.ReportSuccess();
            var body = await response.Content.ReadAsStringAsync();
            return new ApiResponse
            {
                Success = response.IsSuccessStatusCode,
                Status = response.StatusCode,
                RawBody = body,
                Message = response.IsSuccessStatusCode ? null : ErrorMessage(body)
            };
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            return ApiResponse.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            return ApiResponse.FromException(ex);
        }
    }

    private async Task<ApiResponse> PutAsync(string url, object? payload)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        try
        {
            using var content = CreateJsonContent(payload);
            using var response = await _api.PutAsync(url, content);
            Connectivity.ReportSuccess();
            var body = await response.Content.ReadAsStringAsync();
            return new ApiResponse
            {
                Success = response.IsSuccessStatusCode,
                Status = response.StatusCode,
                RawBody = body,
                Message = response.IsSuccessStatusCode ? null : ErrorMessage(body)
            };
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            return ApiResponse.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            return ApiResponse.FromException(ex);
        }
    }

    private async Task<ApiResponse<T>> PatchAsync<T>(string url, object? payload)
    {
        if (!Connectivity.IsOnline)
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");

        try
        {
            using var content = CreateJsonContent(payload);
            using var response = await _api.PatchAsync(url, content);
            Connectivity.ReportSuccess();

            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                return ApiResponse<T>.Fail(response.StatusCode, ErrorMessage(body));

            // no payload (204, or 200 with an empty body) is success not a parse failure, deserialising empty text
            // throws ffs -xlinka
            if (string.IsNullOrWhiteSpace(body))
                return ApiResponse<T>.Ok(default!);

            var data = JsonSerializer.Deserialize<T>(body, _json);
            return ApiResponse<T>.Ok(data!);
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            return ApiResponse<T>.FromException(ex);
        }
    }

    // services return { "message": "..." } or ProblemDetails { "title": "..." }
    // unwrap the summary once for callers, diagnostic details stay out of the message -xlinka
    private static string? ErrorMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        var trimmed = body!.TrimStart();
        if (trimmed.Length == 0 || trimmed[0] != '{')
            return body;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (string key in new[] { "message", "title" })
                {
                    if (document.RootElement.TryGetProperty(key, out var message)
                        && message.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(message.GetString()))
                        return message.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // not JSON after all
        }
        return body;
    }

    private static int RetryAfter(string? body)
    {
        var trimmed = body?.TrimStart();
        if (string.IsNullOrEmpty(trimmed) || trimmed[0] != '{')
            return 0;
        try
        {
            using var document = JsonDocument.Parse(trimmed);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("retryAfter", out var wait) && wait.TryGetInt32(out int seconds) ? seconds : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    // error code of a refusal, { "error": "quota", ... }, for callers that branch on it
    private static string? ErrorCode(string? body)
    {
        var trimmed = body?.TrimStart();
        if (string.IsNullOrEmpty(trimmed) || trimmed[0] != '{')
            return null;
        try
        {
            using var document = JsonDocument.Parse(trimmed);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private T? Read<T>(JsonElement body) where T : class
    {
        if (body.ValueKind != JsonValueKind.Object)
            return null;
        try
        {
            return body.Deserialize<T>(_json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private static ApiResponse<T> Refused<T>(ApiResponse answer) => new()
    {
        Success = false,
        Status = answer.Status,
        Message = answer.Message,
        Error = answer.Error,
        RawBody = answer.RawBody,
    };

    // bearer goes on the request, the content client is shared with anonymous reads and never holds the token
    // caller cancel = 408 "Cancelled", timeout = 408 "Timed out" -xlinka
    private async Task<ApiResponse<T>> SendAsync<T>(HttpClient http, HttpMethod method, string url, HttpContent? content, bool auth,
        CancellationToken ct)
    {
        if (!Connectivity.IsOnline)
        {
            content?.Dispose();
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Offline");
        }

        try
        {
            using var request = new HttpRequestMessage(method, url) { Content = content };
            var token = _session?.Token;
            if (auth && !string.IsNullOrEmpty(token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct);
            Connectivity.ReportSuccess();

            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                return new ApiResponse<T>
                {
                    Success = false,
                    Status = response.StatusCode,
                    Message = ErrorMessage(body),
                    Error = ErrorCode(body),
                    RawBody = body,
                };
            }
            if (string.IsNullOrWhiteSpace(body))
                return ApiResponse<T>.Ok(default!);
            return ApiResponse<T>.Ok(JsonSerializer.Deserialize<T>(body, _json)!);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return ApiResponse<T>.Fail(HttpStatusCode.RequestTimeout, "Cancelled");
        }
        catch (OperationCanceledException)
        {
            Connectivity.ReportFailure();
            return ApiResponse<T>.Fail(HttpStatusCode.RequestTimeout, "Timed out");
        }
        catch (HttpRequestException)
        {
            Connectivity.ReportFailure();
            return ApiResponse<T>.Fail(HttpStatusCode.ServiceUnavailable, "Network error");
        }
        catch (Exception ex)
        {
            return ApiResponse<T>.FromException(ex);
        }
    }

    private HttpContent CreateJsonContent(object? payload)
    {
        if (payload == null)
            return new StringContent("", Encoding.UTF8, "application/json");

        var json = JsonSerializer.Serialize(payload, _json);

        if (!EnableCompression)
            return new StringContent(json, Encoding.UTF8, "application/json");

        var jsonBytes = Encoding.UTF8.GetBytes(json);
        using var outputStream = new MemoryStream();
        using (var gzip = new GZipStream(outputStream, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(jsonBytes, 0, jsonBytes.Length);
        }

        var compressedBytes = outputStream.ToArray();
        var content = new ByteArrayContent(compressedBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        content.Headers.ContentEncoding.Add("gzip");
        return content;
    }

    private static void ReportDownload(IProgress<TransferProgress>? progress, TransferProgress state)
    {
        TransferRegistry.Report(state, upload: false);
        progress?.Report(state);
    }

    private static void ReportUpload(IProgress<TransferProgress>? progress, TransferProgress state)
    {
        TransferRegistry.Report(state, upload: true);
        progress?.Report(state);
    }

    #endregion
}
