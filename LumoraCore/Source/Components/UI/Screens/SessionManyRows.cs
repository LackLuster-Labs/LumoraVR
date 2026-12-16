// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a row where several options can be picked, like session moods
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
    private const float ChipHeight = 30f;
    private const float ChipGap = 7f;
    private const float ChipPad = 26f;

    public SessionManyTemplate(SettingsFonts fonts) : base(fonts) { }

    // -1 = no control on the right, the chips under the text add to the height themselves
    protected override float Own(ListingItem item) => -1f;

    public override float HeightFor(ListingItem item)
        => base.HeightFor(item) + (item is SessionManyItem many ? Walk(many, null) + SettingsMetrics.StackGap : 0f);

    private float Walk(SessionManyItem many, Action<int, float, float, float>? place)
    {
        float room = Room.Inner, x = 0f, y = 0f;
        for (int i = 0; i < many.Options.Count; i++)
        {
            float wide = Room.MeasureWidth(Fonts.Medium, many.Options[i], SettingsMetrics.StripSize) + ChipPad;
            if (x > 0f && x + wide > room)
            {
                x = 0f;
                y += ChipHeight + ChipGap;
            }
            place?.Invoke(i, x, y, wide);
            x += wide + ChipGap;
        }
        return y + ChipHeight;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);
        shell.Own = -1f;
        return new ManyRow { Template = this, Shell = shell };
    }

    private sealed class ManyRow : ListingRow
    {
        public required SessionManyTemplate Template;
        public required SettingsRowShell Shell;
        private readonly List<SettingsChip> _chips = new();

        private void Pick(int index)
        {
            if (Item is not SessionManyItem many || !many.Interactable || index >= many.Options.Count)
                return;
            many.Toggle(index);
            Bind(many);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            if (item is not SessionManyItem many)
                return;
            while (_chips.Count < many.Options.Count)
            {
                int index = _chips.Count;
                var made = SettingsChip.Build(SettingsUI.Child(Slot, "Choice", float2.Zero, float2.Zero, float2.Zero, float2.Zero), Template.Fonts.Medium, SettingsMetrics.StripSize, SettingsMetrics.ControlRadius);
                made.Button.Clicked += (_, _) => Pick(index);
                _chips.Add(made);
            }
            // the text centres in a normal row height and the chips go under it
            float block = Template.Walk(many, null), words = Template.HeightFor(many) - block - SettingsMetrics.StackGap;
            SettingsUI.SetAnchors(Shell.LabelsRect, new float2(0f, 1f), new float2(0f, 1f));
            var size = Template.Room.Words(Template.Fonts, many.Label, Template.HintOf(many), Template.Room.WordsWidth(-1f));
            float above = (words - size.Height) * 0.5f;
            SettingsUI.SetOffsets(Shell.LabelsRect, new float2(SettingsMetrics.RowInset, -(above + size.Height)), new float2(SettingsMetrics.RowInset + Template.Room.Inner, -above));
            Template.Walk(many, (i, x, y, wide) => SettingsUI.Place(_chips[i].Slot, SettingsMetrics.RowInset + x, words + y - 2f, wide, ChipHeight));
            for (int i = 0; i < _chips.Count; i++)
            {
                bool used = i < many.Options.Count;
                ListingStyle.SetActive(_chips[i].Slot, used);
                if (!used)
                    continue;
                ListingStyle.SetText(_chips[i].Text, many.Options[i]);
                if (many.IsPicked(i))
                    _chips[i].SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Accent, DashTheme.OnAccent);
                else
                    _chips[i].SetPaint(DashTheme.Field, DashTheme.SurfaceHover, BigPaint.CardRim, DashTheme.TextDim);
                _chips[i].SetInteractable(many.Interactable);
            }
        }

        public override void Unbind() => Shell.Unbind();
    }
}
