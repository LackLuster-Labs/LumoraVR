// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Net;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// the age check goes through our api only, the game never talks to the checking service itself
public sealed partial class LumoraClient
{
    // refusal in Error is one of AgeCheckCodes, RetryAfterSeconds set on too_many_starts and a timed lock
    public Task<ApiResponse<AgeCheckStart>> StartAgeCheck(string? locale)
    {
        if (!IsAuthenticated)
            return Task.FromResult(ApiResponse<AgeCheckStart>.Fail(HttpStatusCode.Unauthorized, "Not authenticated"));
        return PostAsync<AgeCheckStart>($"{ServiceConfig.Current.ApiBase}/api/age/start", new { Locale = locale });
    }

    public Task<ApiResponse<AgeCheckStatus>> GetAgeCheckStatus()
    {
        if (!IsAuthenticated)
            return Task.FromResult(ApiResponse<AgeCheckStatus>.Fail(HttpStatusCode.Unauthorized, "Not authenticated"));
        return GetAsync<AgeCheckStatus>($"{ServiceConfig.Current.ApiBase}/api/age/status");
    }
}
