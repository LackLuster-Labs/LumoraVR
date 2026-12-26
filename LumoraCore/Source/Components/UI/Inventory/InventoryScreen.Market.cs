// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class InventoryScreen
{
    private static LocaleText MarketPublishLabel => Market.MarketWords.PublishToMarket;

    // publishing seals and films a thing in the world, so the row's item goes down in front of you first and the page
    // opens on that. only your own rows get the button, whether it is all yours is checked on the publish page
    private void PublishToMarket(InventoryEntry entry)
    {
        if (_busy || World is not { } ui)
            return;
        _busy = true;
        Lumora.Core.InventorySpawn.Start(ui, entry, report =>
        {
            if (IsDestroyed)
                return;
            if (report.Step != Lumora.Core.InventorySpawn.Step.Fetching)
                _busy = false;
            SetStatus(report.Words.Resolve(), report.Step == Lumora.Core.InventorySpawn.Step.Refused ? DashTheme.Warning : DashTheme.TextDim);
            if (report is { Step: Lumora.Core.InventorySpawn.Step.Placed, Spawned: { } spawned })
                MarketScreen.Open(_dashboard, market => market.OpenPublishForSlot(spawned, entry));
        }, (wanted, _) => _source.FetchToCache(wanted));
    }
}
