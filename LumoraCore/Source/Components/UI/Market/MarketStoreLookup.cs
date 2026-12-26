// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Market;

// whose store is whose, for the Store button on a profile. a profile opens again and again so the answer is kept a while,
// a miss too, most people have no store
internal static class MarketStoreLookup
{
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(5);

    public static readonly LocaleText StoreWord = "Market.Store.Button".AsLocale("Store");

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (MarketStore? Store, DateTime At)> Known = new(StringComparer.Ordinal);

    // null = no store, or the service didn't answer
    public static async Task<MarketStore?> OfAsync(string accountId)
    {
        lock (Gate)
        {
            if (Known.TryGetValue(accountId, out var kept) && DateTime.UtcNow - kept.At < Kept)
                return kept.Store;
        }
        if (Engine.Current?.CDNClient is not { } client)
            return null;
        ApiResponse<MarketStore> answer;
        try
        {
            answer = await client.GetMarketStoreOf(accountId).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
        // only a real answer is kept, a down service is asked again next time
        if (answer.Success || answer.Error == MarketErrors.NoStore)
        {
            lock (Gate)
                Known[accountId] = (answer.Data, DateTime.UtcNow);
        }
        return answer.Data;
    }

    public static void Forget(string accountId)
    {
        lock (Gate)
            Known.Remove(accountId);
    }
}
