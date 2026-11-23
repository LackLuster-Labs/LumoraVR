// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Components.Network;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class DirectoryWidgetPreset : HomeWidgetPreset
{
    private const float CollapsedHeight = 36f;
    private const float ExpandedHeight = 62f;

    private const float TitleTop = 6f;
    private const float RowHeight = 20f;
    private const float PlatformTop = TitleTop + RowHeight + 4f;
    private const float TotalWidth = 64f;
    private const float Glyph = 16f;
    private const float ChipWidth = 56f;

    // counts are indexed by the Platform enum, Icons is in the same order so no lookup table
    private const int PlatformCount = 4;
    private static readonly string[] Icons = { "panes", "prompt", "phone", "more" };

    private sealed class PlatformChip
    {
        public Slot Slot = null!;
        public RectTransform Rect = null!;
        public Text Count = null!;
    }

    private readonly int[] _counts = new int[PlatformCount];
    private readonly PlatformChip?[] _chips = new PlatformChip?[PlatformCount];

    private RectTransform? _titleRect;
    private Text? _title;
    private Text? _total;
    private Slot? _platforms;

    // null until the first poll, so the card writes its own footprint once instead of trusting where the grid put it
    private bool? _expanded;

    // title row count, -1 while Offline
    public int Shown { get; private set; } = -1;
    public int ShownOn(Platform platform)
    {
        int index = (int)platform;
        return index >= 0 && index < PlatformCount && _chips[index] is { } chip && chip.Slot.ActiveSelf.Value ? _counts[index] : 0;
    }

    public DirectoryWidgetPreset()
    {
        MinSize.Value = new float2(180f, 34f);
        PreferredSize.Value = new float2(300f, 62f);
        MaxSize.Value = new float2(520f, 120f);
    }

    protected override void Build(Widget widget, Slot root)
    {
        // title row is shared by both shapes so it moves instead of being built twice, pinned under the top edge
        // when open and centred when collapsed
        var title = SettingsUI.Child(root, "Title", new float2(0f, 1f), new float2(1f, 1f),
            new float2(Pad, -(TitleTop + RowHeight)), new float2(-Pad, -TitleTop));
        _titleRect = SettingsUI.Rect(title);
        _title = Label(title, "Text", string.Empty, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, new float2(1f, 1f),
            float2.Zero, new float2(-TotalWidth, 0f), SemiboldFont);
        LocaleTextRegistry.Bind(_title, WidgetLocale.UsersOnline);
        _total = Label(title, "Total", string.Empty, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Right, new float2(1f, 0f), new float2(1f, 1f),
            new float2(-TotalWidth, 0f), float2.Zero, BoldFont);

        _platforms = SettingsUI.Child(root, "Platforms", new float2(0f, 1f), new float2(1f, 1f),
            new float2(Pad, -(PlatformTop + RowHeight)), new float2(-Pad, -PlatformTop));
        for (int i = 0; i < PlatformCount; i++)
        {
            var slot = SettingsUI.Child(_platforms, "Platform" + i, new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(0f, -RowHeight * 0.5f), new float2(ChipWidth, RowHeight * 0.5f));
            var glyphSlot = SettingsUI.Child(slot, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(0f, -Glyph * 0.5f), new float2(Glyph, Glyph * 0.5f));
            var picture = glyphSlot.AttachComponent<Lumora.Core.Assets.ImageProvider>();
            picture.GenerateMipmaps.Value = false;
            picture.URL.Value = new Uri("res://Assets/Textures/Icons/" + Icons[i] + ".svg");
            var glyph = glyphSlot.AttachComponent<Image>();
            glyph.Texture.Target = picture;
            glyph.PreserveAspect.Value = true;
            glyph.InteractionTarget.Value = false;
            glyph.Tint.Value = PlatformColor(i);
            var count = Label(slot, "Count", "0", DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, new float2(1f, 1f), new float2(Glyph + 5f, 0f), float2.Zero, SemiboldFont);
            _chips[i] = new PlatformChip { Slot = slot, Rect = SettingsUI.Rect(slot), Count = count };
            SetActive(slot, false);
        }

        Poll();
    }

    protected override float PollInterval => 1f;

    protected override void Poll()
    {
        if (_total == null || _total.IsDestroyed)
            return;

        // still start the session browser, the other dash cards and the world links read its listing
        Browser();

        var counts = OnlinePresence.Counts;
        bool online = counts != null;
        ApplyFootprint(online);

        bool changed;
        if (counts != null)
        {
            _counts[(int)Platform.Windows] = counts.Windows;
            _counts[(int)Platform.Linux] = counts.Linux;
            _counts[(int)Platform.Android] = counts.Android;
            _counts[(int)Platform.Other] = counts.Other;
            Shown = counts.Total;
            changed = SetLine(_total, counts.Total.ToString(), DashTheme.Text);
            changed |= LayChips();
        }
        else
        {
            Shown = -1;
            string quiet = OnlinePresence.State switch
            {
                OnlinePresenceState.Waiting => string.Empty,
                OnlinePresenceState.NoCount => WidgetLocale.NoCount.Resolve(),
                _ => WidgetLocale.Offline.Resolve(),
            };
            changed = SetLine(_total, quiet, DashTheme.TextMuted);
        }
        if (_title != null && !_title.IsDestroyed)
        {
            var ink = online ? DashTheme.Text : DashTheme.TextDim;
            if (!_title.Color.Value.Equals(ink))
            {
                ListingStyle.SetTextColor(_title, ink);
                changed = true;
            }
        }

        if (changed)
            Repaint();
    }

    private bool LayChips()
    {
        bool changed = false;
        float x = 0f;
        for (int i = 0; i < PlatformCount; i++)
        {
            var chip = _chips[i];
            if (chip == null || chip.Slot.IsDestroyed)
                continue;
            bool show = _counts[i] > 0;
            if (chip.Slot.ActiveSelf.Value != show)
            {
                SetActive(chip.Slot, show);
                changed = true;
            }
            if (!show)
                continue;
            if (MathF.Abs(chip.Rect.OffsetMin.Value.x - x) > 0.01f)
            {
                SettingsUI.SetOffsets(chip.Rect, new float2(x, -RowHeight * 0.5f), new float2(x + ChipWidth, RowHeight * 0.5f));
                changed = true;
            }
            changed |= SetLine(chip.Count, _counts[i].ToString(), DashTheme.Text);
            x += ChipWidth;
        }
        return changed;
    }

    private static bool SetLine(Text? text, string value, in color ink)
    {
        if (text == null || text.IsDestroyed)
            return false;
        bool changed = false;
        if (!string.Equals(text.Content.Value, value, StringComparison.Ordinal))
        {
            ListingStyle.SetText(text, value);
            changed = true;
        }
        if (!text.Color.Value.Equals(ink))
        {
            ListingStyle.SetTextColor(text, ink);
            changed = true;
        }
        return changed;
    }

    // collapsed = one line, expanded = two. the bottom edge stays put, rows come off the top so the anchor row
    // doesn't change. a grid too short for the open card keeps its footprint and only the content switches -xlinka
    private void ApplyFootprint(bool expanded)
    {
        // layout switch latched, footprint write not, first poll can run before the Widget even exists
        // grid writes are equality-gated so every poll costs nothing -xlinka
        bool switched = _expanded != expanded;
        _expanded = expanded;

        if (switched)
            SetActive(_platforms, expanded);

        var rect = _titleRect;
        if (switched && rect != null && !rect.IsDestroyed)
        {
            if (expanded)
            {
                SettingsUI.SetAnchors(rect, new float2(0f, 1f), new float2(1f, 1f));
                SettingsUI.SetOffsets(rect, new float2(Pad, -(TitleTop + RowHeight)), new float2(-Pad, -TitleTop));
            }
            else
            {
                SettingsUI.SetAnchors(rect, new float2(0f, 0.5f), new float2(1f, 0.5f));
                SettingsUI.SetOffsets(rect, new float2(Pad, -RowHeight * 0.5f), new float2(-Pad, RowHeight * 0.5f));
            }
        }

        FitRows(expanded ? ExpandedHeight : CollapsedHeight);

        if (switched)
            Repaint();
    }

    private static color PlatformColor(int index) => ((Platform)index) switch
    {
        Platform.Windows => DashTheme.PlatformWindows,
        Platform.Linux => DashTheme.PlatformLinux,
        Platform.Android => DashTheme.PlatformAndroid,
        _ => DashTheme.TextMuted,
    };

    // same SessionBrowser the world browser uses, on the userspace root, attached on first use. StartScanning is idempotent
    private static SessionBrowser? Browser()
    {
        var root = Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot;
        if (root == null)
            return null;
        var browser = root.GetComponent<SessionBrowser>() ?? root.AttachComponent<SessionBrowser>();
        browser.StartScanning();
        return browser;
    }
}
