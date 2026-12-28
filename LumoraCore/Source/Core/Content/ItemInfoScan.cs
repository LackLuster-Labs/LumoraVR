// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Components;

namespace Lumora.Core;

// world thread. a disabled Item Info still counts, switching one off is no way round an 18+ mark
// MatureParts only holds the topmost marked slots, the root too when RootMature
public readonly record struct ItemInfoScan(bool Found, bool Mature, bool RootMature, IReadOnlyList<Slot> MatureParts, bool MadeWithAi,
    string Credits, ItemLicence Licence, string LicenceText)
{
    public static readonly ItemInfoScan None = new(false, false, false, Array.Empty<Slot>(), false, string.Empty, ItemLicence.NotStated,
        string.Empty);

    // stops at user roots, a person sat on a thing isn't part of it
    public static ItemInfoScan Of(Slot? root)
    {
        if (root == null || root.IsDestroyed)
            return None;
        var infos = new List<ItemInfo>();
        OwnParts.Components(root, infos);
        if (infos.Count == 0)
            return None;

        bool ai = false;
        ItemInfo? own = null;
        List<Slot>? parts = null;
        foreach (var info in infos)
        {
            if (info.IsDestroyed || info.Slot is not { } at)
                continue;
            ai |= info.MadeWithAi.Value;
            if (own == null && ReferenceEquals(at, root))
                own = info;
            if (info.Mature.Value && !Inside(at, parts))
                (parts ??= new List<Slot>()).Add(at);
        }

        var credits = new StringBuilder();
        if (own != null)
            credits.Append((own.Credits.Value ?? string.Empty).Trim());
        foreach (var info in infos)
        {
            if (ReferenceEquals(info, own) || info.IsDestroyed)
                continue;
            var text = (info.Credits.Value ?? string.Empty).Trim();
            if (text.Length == 0 || credits.ToString().Contains(text, StringComparison.Ordinal))
                continue;
            if (credits.Length > 0)
                credits.Append("\n\n");
            credits.Append(info.Slot?.Name.Value ?? string.Empty).Append('\n').Append(text);
            if (credits.Length >= ItemInfo.MaxCredits)
                break;
        }

        return new ItemInfoScan(true, parts != null, own?.Mature.Value == true, (IReadOnlyList<Slot>?)parts ?? Array.Empty<Slot>(), ai,
            ItemInfo.Cut(credits.ToString(), ItemInfo.MaxCredits), own?.Licence.Value ?? ItemLicence.NotStated,
            own?.LicenceText.Value ?? string.Empty);
    }

    // relies on OwnParts going depth first, a marked ancestor is always in the list before its children
    private static bool Inside(Slot slot, List<Slot>? marked)
    {
        if (marked == null)
            return false;
        foreach (var top in marked)
        {
            if (slot.IsDescendantOf(top))
                return true;
        }
        return false;
    }
}
