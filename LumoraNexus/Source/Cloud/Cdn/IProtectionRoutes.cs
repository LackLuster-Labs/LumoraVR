// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

public interface IProtectionRoutes
{
    // public, no sign in. 404 for an unknown account
    Task<ApiResponse<ProtectionKeySet>> GetProtectionKeys(string userId, CancellationToken ct = default);

    // signed in. itemId is 32 lowercase hex, rules 1..15
    Task<ApiResponse<SealGrant>> RequestSeal(string itemId, int rules, CancellationToken ct = default);

    // for the name shown on a refusal
    Task<ApiResponse<PublicUserInfo>> GetPublicUser(string userId);
}
