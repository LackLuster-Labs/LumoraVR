// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// Gifted storage is already included in LimitBytes; this row is a breakdown only.
public sealed partial class AccountWidgetPreset
{
    private const float GiftLineTop = 131f;
    private const float GiftLineHeight = 18f;
    private const float GiftRowHeight = 22f;

    private Text? _giftLine;

    public bool HasGiftLine { get; private set; }
    public long StorageGiftedBytes { get; private set; }
    public string StorageGiftLabel { get; private set; } = string.Empty;

    private float GiftShift => HasGiftLine ? GiftRowHeight : 0f;

    private void BuildGiftLine(Slot root)
    {
        _giftLine = CardLabel(root, "Gifted", string.Empty, Pad, GiftLineTop, Pad, GiftLineHeight, 12f, DashTheme.TextDim);
        SetActive(_giftLine.Slot.Parent, false);
    }

    private void ApplyGifts(UserQuotaResponse? quota)
    {
        long gifted = quota == null ? 0 : System.Math.Max(0, quota.GiftedBytes);
        StorageGiftedBytes = gifted;
        StorageGiftLabel = gifted > 0 ? GiftLabel(gifted, quota!.Gifts) : string.Empty;
        if (_giftLine != null && !_giftLine.IsDestroyed)
            ListingStyle.SetText(_giftLine, StorageGiftLabel);
        bool show = StorageGiftLabel.Length > 0;
        SetActive(_giftLine?.Slot.Parent, show);
        if (HasGiftLine == show)
            return;
        HasGiftLine = show;
        if (_groupRows != null && !_groupRows.IsDestroyed)
            SettingsUI.SetOffsets(SettingsUI.Rect(_groupRows), new float2(0f, -GiftShift), new float2(0f, -GiftShift));
        FitCard();
    }

    // "Gifted 5 GB (Event)", several gifts list each category once in the order they came
    internal static string GiftLabel(long giftedBytes, IReadOnlyList<StorageGiftInfo>? gifts)
    {
        var names = new List<string>();
        if (gifts != null)
        {
            foreach (var gift in gifts)
            {
                string name = GiftCategory(gift.Category);
                if (!names.Contains(name))
                    names.Add(name);
            }
        }
        if (names.Count == 0)
            names.Add(AccountStorageLocale.GiftOther.Resolve());
        return AccountStorageLocale.Gifted(FormatSize(giftedBytes), string.Join(", ", names)).Resolve();
    }

    private static string GiftCategory(string? category) => category switch
    {
        "event" => AccountStorageLocale.GiftEvent.Resolve(),
        "bug-bounty" => AccountStorageLocale.GiftBugBounty.Resolve(),
        "translation" => AccountStorageLocale.GiftTranslation.Resolve(),
        _ => AccountStorageLocale.GiftOther.Resolve()
    };
}
