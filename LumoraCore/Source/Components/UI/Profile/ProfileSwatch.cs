// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one name colour: the dot, its name and what it takes. a locked one keeps its colour under a lock so you can see what
// the tier would give you
internal sealed class ProfileSwatch
{
    public const float Width = 96f;
    public const float Height = 104f;
    private const float Dot = 38f;
    private const float Ring = 5f;

    public readonly Slot Slot;
    public NameLookInfo Look { get; private set; } = new();
    private readonly RoundedPanel _ring;
    private readonly RoundedPanel _dot;
    private readonly Slot _lock;
    private readonly Text _name;
    private readonly Text _state;

    public ProfileSwatch(Dashboard dash, Slot row, string name, Action<ProfileSwatch> press)
    {
        Slot = QuickCentre.Box(row, name, Width, Height);
        Slot.AttachComponent<DrawBatchRoot>();
        var plate = SettingsUI.Panel(Slot, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        float half = Dot * 0.5f + Ring;
        var ringSlot = SettingsUI.Child(Slot, "Ring", new float2(0.5f, 1f), new float2(0.5f, 1f), new float2(-half, -(6f + half * 2f)), new float2(half, -6f));
        _ring = SettingsUI.Panel(ringSlot, color.Transparent, color.Transparent, half);
        var dotSlot = SettingsUI.Fill(ringSlot, "Dot", Ring, Ring, Ring, Ring);
        _dot = SettingsUI.Panel(dotSlot, color.White, BigPaint.CardRim, Dot * 0.5f);
        _lock = SettingsUI.Fill(dotSlot, "Lock");
        SettingsUI.Panel(_lock, new color(0f, 0f, 0f, 0.55f), color.Transparent, Dot * 0.5f);
        var glyph = SettingsUI.Child(_lock, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-8f, -8f), new float2(8f, 8f));
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider("lock");
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = color.White;
        _lock.ActiveSelf.Value = false;

        var semibold = dash.FontSemibold.Target ?? dash.Font.Target;
        float top = 6f + half * 2f + 4f;
        _name = SettingsUI.Label(Slot, "Name", semibold, DashTheme.FontLabel, DashTheme.Text, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(top + 28f)), new float2(-2f, -top));
        _name.WordWrap.Value = true;
        _name.Ellipsis.Value = true;
        _name.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _name.LineSpacing.Value = 0.95f;
        _name.HitTarget.Value = false;
        _state = SettingsUI.Label(Slot, "State", dash.Font.Target, 11f, DashTheme.TextMuted, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(1f, 1f), new float2(2f, -(top + 44f)), new float2(-2f, -(top + 30f)), shrinkToFit: true);
        _state.HitTarget.Value = false;

        var button = Slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => press(this);
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.Surface);
        button.HoverExited += _ => SettingsUI.SetFill(plate, color.Transparent);
    }

    public bool Locked => Look.State == NameLookStates.Locked;

    public void Bind(NameLookInfo look, string name, bool picked)
    {
        Look = look;
        SettingsUI.SetFill(_dot, PeopleFormat.ParseColor(look.Color, color.White));
        SettingsUI.SetPaint(_ring, color.Transparent, picked ? DashTheme.Accent : color.Transparent, 2.5f);
        ListingStyle.SetActive(_lock, Locked);
        ListingStyle.SetText(_name, name);
        ListingStyle.SetTextColor(_name, Locked ? DashTheme.TextDim : DashTheme.Text);
        var (word, tint) = look.State switch
        {
            NameLookStates.Free => (ProfileLocale.LookFree.Resolve(), DashTheme.TextMuted),
            NameLookStates.Tier => (ProfileLocale.LookTier.Resolve(), DashTheme.TextDim),
            NameLookStates.Owned => (ProfileLocale.LookOwned.Resolve(), DashTheme.IconTeal),
            _ => (ProfileLocale.LookLocked.Resolve(), DashTheme.TextMuted),
        };
        ListingStyle.SetText(_state, word);
        ListingStyle.SetTextColor(_state, tint);
    }
}
