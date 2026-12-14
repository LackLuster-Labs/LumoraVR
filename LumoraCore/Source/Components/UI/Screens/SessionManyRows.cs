// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// a row of pills where more than one can be on, like a session's moods
internal sealed class SessionManyItem : ListingItem
{
    public required IReadOnlyList<string> Options;
    public required Func<int, bool> IsPicked;
    public required Action<int> Toggle;

    public SessionManyItem(string key, LocaleText label) : base(key)
    {
        LabelText = label;
    }
}

internal sealed class SessionManyTemplate : SettingsRowTemplate
{
    private const int InitialSegments = 5;

    public SessionManyTemplate(SettingsFonts fonts) : base(fonts) { }

    protected override float ControlHeight(ListingItem item)
        => SettingsSegments.BlockHeight(Fit, (item as SessionManyItem)?.Options.Count ?? 0);

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        var strip = SettingsSegments.Strip(shell.Control);
        var listingRow = new ManyRow { Shell = shell, Segments = new SettingsSegments(strip, Fonts), Fit = Fit };
        for (int i = 0; i < InitialSegments; i++)
            listingRow.Segments.Add(index => listingRow.Pick(index));
        return listingRow;
    }

    private sealed class ManyRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public required SettingsSegments Segments;
        public SettingsRowFit? Fit;

        public void Pick(int index)
        {
            if (Item is not SessionManyItem many || !many.Interactable || index < 0 || index >= many.Options.Count)
                return;
            many.Toggle(index);
            Bind(many);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            var many = item as SessionManyItem;
            int count = many?.Options.Count ?? 0;
            Segments.Grow(count, index => Pick(index));
            Segments.Layout(Fit, count);
            for (int i = 0; i < count; i++)
                Segments.Paint(i, many!.Options[i], many.IsPicked(i), item.Interactable);
        }
    }
}
