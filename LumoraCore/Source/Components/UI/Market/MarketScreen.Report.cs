// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class MarketScreen
{
    private MarketReportForm? _reportForm;

    private MarketReportForm? Report => _reportForm ??= _dashboard != null && _content != null ? new MarketReportForm(this, _dashboard, _content) : null;

    private void OpenReport(MarketCard card) => Report?.Show(card.Id, store: false);

    private void OpenStoreReport(string storeId) => Report?.Show(storeId, store: true);
}
