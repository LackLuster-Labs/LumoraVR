// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

// says a paid avatar is only being tried on and how long is left, with the way out beside it. the time left is read off
// the trial itself every update, nothing counts down here - xlinka
internal sealed class MarketTrialStrip
{
    public const float Height = 44f;
    private const float Pad = 12f;
    private const float Icon = 16f;

    public static readonly LocaleText Badge = "Market.Trial.Badge".AsLocale("Trial");
    private static readonly LocaleText Wearing = "Market.Trial.Wearing".AsLocale("Trying on {0}, {1, plural, one {# day} other {# days}} left");
    private static readonly LocaleText WearingHours = "Market.Trial.WearingHours".AsLocale("Trying on {0}, {1, plural, one {# hour} other {# hours}} left");
    private static readonly LocaleText Rules = "Market.Trial.Rules".AsLocale("Wear only: it can't be saved, spawned or changed.");
    private static readonly LocaleText Line = "Market.Trial.Line".AsLocale("Trial · {0, plural, one {# day} other {# days}} left");
    private static readonly LocaleText LineHours = "Market.Trial.LineHours".AsLocale("Trial · {0, plural, one {# hour} other {# hours}} left");
    private static readonly LocaleText TakeOff = "Market.Trial.TakeOff".AsLocale("Take off");
    private static readonly LocaleText Open = "Market.Trial.Open".AsLocale("Item page");

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly Text _words;
    private readonly Text _rules;
    private readonly BigTool _takeOff;
    private readonly BigTool _open;
    private string? _shownId;
    private int _shownLeft = -1;

    public bool Shown => Slot.ActiveSelf.Value;
    public string WordsShown => Shown ? _words.Content.Value : string.Empty;

    public MarketTrialStrip(Dashboard dash, Slot host)
    {
        Slot = SettingsUI.Child(host, "Trial", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        Slot.AttachComponent<DrawBatchRoot>();
        var hue = MarketSheet.Hue;
        // opaque mixes like every notice, glass behind a tint shows the sky through it
        _plate = SettingsUI.Panel(Slot, BigPaint.Mix(DashTheme.Surface, hue, 0.12f), BigPaint.Mix(DashTheme.Surface, hue, 0.6f), DashTheme.RadiusControl + 2f);
        var glyph = SettingsUI.Child(Slot, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(Pad, -Icon * 0.5f), new float2(Pad + Icon, Icon * 0.5f)).AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider("calendar")!;
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = hue;
        var bold = dash.FontSemibold.Target ?? dash.Font.Target;
        _words = SettingsUI.Label(Slot, "Words", bold, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(0f, 0.5f), float2.Zero, float2.Zero).Shrinks();
        _rules = SettingsUI.Label(Slot, "Rules", dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(0f, 0.5f), float2.Zero, float2.Zero);
        _words.HitTarget.Value = _rules.HitTarget.Value = false;
        _open = new BigTool(dash, Slot, "market", Open, hue, () =>
        {
            if (MarketTrial.WornIn(AvatarWear.FocusedWorld) is { } worn)
                MarketScreen.InDash(market => market.OpenItem(worn.Listing));
        });
        _takeOff = new BigTool(dash, Slot, "close", TakeOff, hue, () => MarketTrial.TakeOff(AvatarWear.FocusedWorld));
        Slot.ActiveSelf.Value = false;
    }

    // true when it came, went or its words changed, the page lays out again then
    public bool Step()
    {
        var worn = MarketTrial.WornIn(AvatarWear.FocusedWorld);
        int left = worn is { } w ? Left(w.EndsAt, out _) : -1;
        if (worn?.Listing == _shownId && left == _shownLeft)
            return false;
        _shownId = worn?.Listing;
        _shownLeft = left;
        ListingStyle.SetActive(Slot, worn != null);
        if (worn is { } now)
        {
            int count = Left(now.EndsAt, out bool hours);
            ListingStyle.SetText(_words, (hours ? WearingHours : Wearing).WithArgs(now.Name, count).Resolve());
            ListingStyle.SetText(_rules, Rules.Resolve());
        }
        return true;
    }

    // top counted down from the top of the host, the buttons at the right and the words take what is left
    public void Place(float top, float width)
    {
        SettingsUI.SetOffsets(SettingsUI.Rect(Slot), new float2(0f, -(top + Height)), new float2(0f, -top));
        if (!Shown)
            return;
        float right = Pad - 6f;
        right += _takeOff.Place(right, (Height - BigTool.Height) * 0.5f, false) + 8f;
        right += _open.Place(right, (Height - BigTool.Height) * 0.5f, false) + 8f;
        float left = Pad + Icon + 10f;
        float room = MathF.Max(40f, width - left - right - 8f);
        float words = MathF.Min(room, BigAction.Letters(_words.Content.Value) + 6f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_words.Slot), new float2(left, -10f), new float2(left + words, 10f));
        float rulesLeft = left + words + 12f;
        bool rules = room - words - 12f > 120f;
        ListingStyle.SetActive(_rules.Slot, rules);
        if (rules)
            SettingsUI.SetOffsets(SettingsUI.Rect(_rules.Slot), new float2(rulesLeft, -10f), new float2(left + room, 10f));
    }

    // whole days while there are any, hours on the last one, never below one
    private static int Left(DateTime endsAt, out bool hours)
    {
        var span = endsAt - DateTime.UtcNow;
        hours = span.TotalDays < 1;
        return System.Math.Max(1, hours ? (int)System.Math.Ceiling(span.TotalHours) : (int)System.Math.Ceiling(span.TotalDays));
    }

    public static string CardLine(DateTime endsAt)
    {
        int count = Left(endsAt, out bool hours);
        return (hours ? LineHours : Line).WithArgs(count).Resolve();
    }
}
