// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.


namespace Lumora.Core.Components.UI;

// the coin chip reads the same wherever it sits, the quick menu header, the top bar and the market header
internal static class MarketCoins
{
    // 0 until read so the chip never jumps from nothing to a number
    public static string Shown => MarketLook.Amount(Wallet.Balance);

    public static string Tip => MarketLocale.Tip(MarketLocale.CoinName, Shown).Resolve();

    public static bool Offered => Engine.Current?.CDNClient?.IsAuthenticated == true;

    public static void Open(Dashboard? dash) => MarketScreen.Open(dash, market => market.OpenCoins());
}
