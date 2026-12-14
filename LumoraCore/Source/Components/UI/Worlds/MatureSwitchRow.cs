// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class MatureSwitchRow
{
    public const float RowHeight = 40f;
    private const float Inset = 12f;
    private const float NameWidth = 64f;

    public static readonly LocaleText Label = "Worlds.Host.Mature".AsLocale("18+");
    public static readonly LocaleText Section = "Worlds.Host.Mature.Section".AsLocale("Age");
    public static readonly LocaleText Hint = "Worlds.Host.Mature.Hint".AsLocale("Off the lists for anyone without a verified age, and only accounts with one can join.");
    public static readonly LocaleText Forced = "Worlds.Host.Mature.Forced".AsLocale("Its owner marked this world mature, so it stays 18+.");

    public readonly Slot Root;
    private readonly ToggleSwitch _switch;
    private readonly Text _hint;
    private readonly Action? _changed;

    public bool Value { get; private set; }
    public bool Locked { get; private set; }

    public MatureSwitchRow(BrowserParts parts, Slot parent, Action? changed)
    {
        _changed = changed;
        Root = parent.AddSlot("Mature");
        Root.AttachComponent<RectTransform>();
        BrowserParts.Height(Root, RowHeight);
        BrowserParts.Panel(Root, DashTheme.Field, DashTheme.RadiusControl);
        Root.AttachComponent<Button>().Clicked += (_, _) => Press();

        var host = Root.AddSlot("Switch");
        var hostRect = host.AttachComponent<RectTransform>();
        hostRect.AnchorMin.Value = float2.Zero;
        hostRect.AnchorMax.Value = new float2(0f, 1f);
        hostRect.OffsetMin.Value = new float2(Inset, 0f);
        hostRect.OffsetMax.Value = new float2(Inset + ToggleSwitch.Width, 0f);
        _switch = ToggleSwitch.Build(host, parts.Regular);

        const float textLeft = Inset + ToggleSwitch.Width + 8f;
        var name = SettingsUI.Label(Root, "Name", parts.FontFor(BrowserParts.Weight.Semibold), DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, new float2(0f, 1f), new float2(textLeft, 0f), new float2(textLeft + NameWidth, 0f));
        BrowserParts.SetText(name, Label.Resolve());
        _hint = SettingsUI.Label(Root, "Hint", parts.Regular, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(textLeft + NameWidth + 4f, 0f), new float2(-Inset, 0f));
        Paint();
    }

    public void Set(bool value, bool locked)
    {
        Value = value;
        Locked = locked;
        Paint();
    }

    public void Press()
    {
        if (Locked)
            return;
        Value = !Value;
        Paint();
        _changed?.Invoke();
    }

    private void Paint()
    {
        _switch.SetValue(Value || Locked, !Locked);
        BrowserParts.SetText(_hint, (Locked ? Forced : Hint).Resolve());
    }
}
