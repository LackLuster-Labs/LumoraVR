// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Security.Integrity;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Session;

// A BLIP IS NOT A MISSING KEY
// one ask for a joiner's published key or account status that came back empty refused the join, so a moment's hiccup at
// the account service turned people away at the door. an empty answer with no reason of the service's own gets one more
// ask after a short wait, never more. a key that really isnt published is still missing the second time, a refusal the
// service gave is final at once, and every check after the lookup is the same as before. the normal path never waits
// LUMORA_KEY_RETRY=0 asks once like before - xlinka
public partial class SessionConnectionManager
{
    private static readonly bool KeyRetryOn = Environment.GetEnvironmentVariable("LUMORA_KEY_RETRY") != "0";
    internal static TimeSpan KeyRetryWait = TimeSpan.FromSeconds(1);

    private async Task<JoinerKey> LookUpJoinerKeyAsync(LumoraClient cdn, string accountUserId, string accountSessionId)
    {
        var worldSession = World?.Session?.Metadata?.SessionId;
        var joiner = await cdn.GetJoinerKeyAsync(accountUserId, accountSessionId, worldSession, IsMature);
        if (joiner.Key != null || !KeyRetryOn || IsServiceRefusal(joiner.Refusal))
            return joiner;
        LumoraLogger.Warn($"[lnl] VerifyAccount: no key for {accountUserId} on the first ask{(joiner.Refusal != null ? " (" + joiner.Refusal + ")" : string.Empty)}, asking once more");
        await WaitForServiceAsync();
        return await cdn.GetJoinerKeyAsync(accountUserId, accountSessionId, worldSession, IsMature);
    }

    private static async Task<ApiResponse<PublicUserInfo>> LookUpPlatformUserAsync(LumoraClient cdn, string accountUserId)
    {
        var info = await cdn.GetPlatformUserAsync(accountUserId);
        if ((info.Success && info.Data != null) || !KeyRetryOn)
            return info;
        LumoraLogger.Warn($"[lnl] VerifyAccount: no account status for {accountUserId} on the first ask ({info.Status}), asking once more");
        await WaitForServiceAsync();
        return await cdn.GetPlatformUserAsync(accountUserId);
    }

    // a blip long enough to mark the service unreachable would only fail the second ask on the spot, so look first
    private static async Task WaitForServiceAsync()
    {
        await Task.Delay(KeyRetryWait);
        if (!Connectivity.IsOnline)
            await Connectivity.CheckAsync();
    }

    // the service's own reasons, final on the first answer
    private static bool IsServiceRefusal(string? code)
        => code == DeviceBannedCode || code == DevicePublicBannedCode || code == AccountEmail.NotVerifiedCode
           || code == BuildRefusals.ServiceCode || code == AgeJoinGate.ServiceCode;
}
