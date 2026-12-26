// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// coins live with the account on the api service, not with the market
public sealed partial class LumoraClient
{
    public Task<ApiResponse<WalletInfo>> GetWallet(CancellationToken ct = default)
    {
        if (!IsAuthenticated)
            return Task.FromResult(ApiResponse<WalletInfo>.Fail(HttpStatusCode.Unauthorized, "Not authenticated"));
        return SendAsync<WalletInfo>(_api, HttpMethod.Get, $"{ServiceConfig.Current.ApiBase}/api/wallet", null, auth: true, ct);
    }

    public Task<ApiResponse<WalletHistory>> GetWalletHistory(int page = 1, CancellationToken ct = default)
    {
        if (!IsAuthenticated)
            return Task.FromResult(ApiResponse<WalletHistory>.Fail(HttpStatusCode.Unauthorized, "Not authenticated"));
        return SendAsync<WalletHistory>(_api, HttpMethod.Get, $"{ServiceConfig.Current.ApiBase}/api/wallet/history?page={System.Math.Max(1, page)}",
            null, auth: true, ct);
    }
}
