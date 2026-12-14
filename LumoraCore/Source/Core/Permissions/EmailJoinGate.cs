// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;

namespace Lumora.Core;

// the service key enforces email verification and this check only avoids a doomed join request - xlinka
public static class EmailJoinGate
{
    // hosts text to a joiner held by the account service. this text IS the signal, this build exact matches it
    // and shows the verify panel, older builds print it as the join failure
    // must read fine alone. change it and the panel breaks for joiners already deployed, so fucking dont
    public const string Refusal = "Verify your email address to join worlds.";

    // host refusal text for any other account check failure, and all an older host sends for this one
    public const string Unverifiable = "Account verification failed";

    private static readonly TimeSpan FirstReadWait = TimeSpan.FromSeconds(3);

    public static async Task<bool> HoldsAsync()
    {
        await AccountEmail.EnsureKnownAsync(FirstReadWait).ConfigureAwait(false);
        return AccountEmail.JoinsHeld;
    }

    // older hosts only report a failed account check, which is also what an unverified account gets, so recheck the service
    public static async Task<bool> RefusedForEmailAsync(string? reason)
    {
        string said = reason?.Trim() ?? string.Empty;
        if (string.Equals(said, Refusal, StringComparison.Ordinal))
        {
            AccountEmail.Refused(saves: false, joins: true);
            return true;
        }
        if (!string.Equals(said, Unverifiable, StringComparison.Ordinal))
            return false;
        await AccountEmail.RecheckAsync(force: true).ConfigureAwait(false);
        return AccountEmail.JoinsHeld;
    }
}
