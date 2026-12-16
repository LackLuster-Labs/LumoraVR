// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Helio.UI;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

// up to five choices that fit on a line are a strip, anything more is a list that comes up on a press
internal sealed class SettingsChoiceTemplate : SettingsRowTemplate
{
    private const int MostInStrip = 5;

    private sealed class Form
    {
        public IReadOnlyList<string>? For;
        public float Width;
        public int Measures = -1;
        public float[]? Strip;
    }

    private readonly ConditionalWeakTable<ListingItem, Form> _forms = new();

    public SettingsChoiceTemplate(SettingsFonts fonts) : base(fonts) { }

    private float[]? StripOf(ListingChoice choice)
    {
        var form = _forms.GetOrCreateValue(choice);
        float width = Room.Plan(Fonts, choice, 0f).Control;
        if (!ReferenceEquals(form.For, choice.Options) || form.Width != width || form.Measures != Room.Measures)
        {
            form.For = choice.Options;
            form.Width = width;
            form.Measures = Room.Measures;
            form.Strip = choice.Options.Count is > 0 and <= MostInStrip ? SettingsSegments.Share(Room, Fonts, choice.Options, width) : null;
        }
        return form.Strip;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var made = new ChoiceRow { Template = this, Shell = BuildShell(row, clickable: false), Fonts = Fonts };
        return made;
    }

    private sealed class ChoiceRow : ListingRow
    {
        public required SettingsChoiceTemplate Template;
        public required SettingsRowShell Shell;
        public required SettingsFonts Fonts;

        // only built when first needed, most rows use just one
        private SettingsSegments? _segments;
        private SettingsDropButton? _drop;

        private void Pick(int index)
        {
            if (Item is not ListingChoice choice || !choice.Interactable || index < 0 || index >= choice.Options.Count)
                return;
            choice.Write(index);
            Bind(choice);
        }

        private void Open()
        {
            if (Item is ListingChoice choice)
                SettingsDropButton.Open(View, Slot, choice);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            if (item is not ListingChoice choice)
                return;
            var strip = Template.StripOf(choice);
            if (_segments != null)
                ListingStyle.SetActive(_segments.Slot, strip != null);
            if (_drop != null)
                ListingStyle.SetActive(_drop.Slot, strip == null);
            if (strip == null)
            {
                _drop ??= SettingsDropButton.Build(SettingsDropButton.Host(Shell.Control), Fonts.Medium, Open);
                _drop.Show(choice);
                return;
            }
            _segments ??= new SettingsSegments(SettingsSegments.Strip(Shell.Control), Fonts);
            int count = choice.Options.Count, selected = choice.Read();
            _segments.Grow(count, Pick);
            _segments.Layout(strip);
            for (int i = 0; i < count; i++)
                _segments.Paint(i, choice.Options[i], i == selected, item.Interactable);
        }

        public override void Unbind() => Shell.Unbind();
    }
}
