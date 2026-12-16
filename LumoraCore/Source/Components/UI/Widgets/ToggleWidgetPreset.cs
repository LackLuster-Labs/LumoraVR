// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public abstract class ToggleWidgetPreset : HomeWidgetPreset
{
    protected abstract string Title { get; }

    protected abstract bool Value { get; set; }

    // edit mode kills every click target inside a widget so drags reach the grid. the card that TURNS EDIT MODE OFF
    // has to stay live or there's no way out -xlinka
    protected virtual bool LiveInEditMode => false;

    protected virtual string? Icon => null;

    protected override bool IsSwitch => true;

    // StateRevision must change when this line reads differently with the value unchanged
    protected virtual bool StateLine => false;
    protected virtual int StateRevision => 0;

    protected virtual string StateText(bool on) => StateFor(on);

    // under this width the card is a tile, title on one line and state under it instead of "Title: State" squeezed onto one
    private const float CompactWidth = 210f;

    private Text? _title;
    private Text? _state;
    private Button? _cardButton;
    private StateTint? _driver;
    private bool _last;
    private int _lastRevision;
    private bool _known;
    private bool _compact;
    private bool _layoutKnown;
    private float _laidTall;
    private float _titleLeft = Pad;

    public override string Tip => Title + ": " + StateText(Value);

    protected ToggleWidgetPreset()
    {
        MinSize.Value = new float2(180f, 32f);
        PreferredSize.Value = new float2(250f, 42f);
        MaxSize.Value = new float2(560f, 120f);
    }

    protected override void Build(Widget widget, Slot root)
    {
        if (IconOnly)
        {
            IconOnlyGlyphAt(root, Icon ?? "plus");
            _cardButton = AddCardButton(Flip);
            _driver = DriveCard(_cardButton, color.Transparent, DashTheme.GlassCardHover, DashTheme.GlassCardPressed);
            _known = false;
            Refresh();
            return;
        }
        float titleLeft = Pad;
        string? icon = Icon;
        if (icon != null)
        {
            IconTileAt(root, icon, IconTint, Pad - 6f, IconTile);
            titleLeft = IconTitleLeft;
        }
        _titleLeft = titleLeft;
        _title = Label(root, "Title", TitleFor(Value), DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0f, 0f), new float2(1f, 1f),
            new float2(titleLeft, 0f), new float2(-Pad, 0f), SemiboldFont);
        _title.AutoSizeHorizontal.Value = true;
        _title.AutoSizeFloor.Value = BigWords.Least;
        _state = Label(root, "State", StateText(Value), DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, new float2(0f, 0f), new float2(1f, 0.5f),
            new float2(titleLeft, 4f), new float2(-Pad, 0f));
        _state.Slot.ActiveSelf.Value = false;
        if (StateLine)
        {
            _state.AutoSizeHorizontal.Value = true;
            _state.AutoSizeFloor.Value = BigWords.Least;
        }

        _cardButton = AddCardButton(Flip);
        _driver = DriveCard(_cardButton, DashTheme.GlassCard, DashTheme.GlassCardHover, DashTheme.GlassCardPressed);
        _known = false;
        Refresh();
    }

    protected override void Poll()
    {
        if (_cardButton == null || _cardButton.IsDestroyed)
            return;
        ApplyCompact();
        Refresh();
        ListingStyle.SetInteractable(_cardButton, LiveInEditMode || !WidgetPanel.EditMode);
    }

    public override void SwapLines(Dictionary<string, string> keys)
    {
        base.SwapLines(keys);
        _known = false;
        if (_cardButton is { IsDestroyed: false })
            Refresh();
    }

    private void ApplyCompact()
    {
        var size = Slot.GetComponent<RectTransform>()?.ArrangedRect.Size ?? float2.Zero;
        float width = size.x;
        if (width <= 1f || _title == null || _title.IsDestroyed)
            return;
        bool compact = StateLine || width < CompactWidth;
        // capped so a card pulled taller still keeps its two lines together
        float tall = System.MathF.Min(size.y, 54f);
        if (_layoutKnown && _compact == compact && _laidTall == tall)
            return;
        _layoutKnown = true;
        _laidTall = tall;
        _compact = compact;
        _known = false;
        var rect = SettingsUI.Rect(_title.Slot);
        var middle = new float2(0f, 0.5f);
        if (compact)
        {
            SettingsUI.SetAnchors(rect, middle, new float2(1f, 0.5f));
            SettingsUI.SetOffsets(rect, new float2(_titleLeft, tall * -0.05f), new float2(-Pad, tall * 0.5f - 4f));
        }
        else
        {
            SettingsUI.SetAnchors(rect, float2.Zero, float2.One);
            SettingsUI.SetOffsets(rect, new float2(_titleLeft, 0f), new float2(-Pad, 0f));
        }
        if (_state != null && !_state.IsDestroyed)
        {
            var line = SettingsUI.Rect(_state.Slot);
            SettingsUI.SetAnchors(line, middle, new float2(1f, 0.5f));
            SettingsUI.SetOffsets(line, new float2(_titleLeft, 4f - tall * 0.5f), new float2(-Pad, 0f));
            SetActive(_state.Slot, compact);
        }
    }

    private void Flip()
    {
        Value = !Value;
        Refresh();
    }

    private void Refresh()
    {
        bool on = Value;
        int revision = StateRevision;
        if (_known && on == _last && revision == _lastRevision)
            return;
        _known = true;
        _last = on;
        _lastRevision = revision;

        if (IconOnly)
        {
            PaintIcon(_driver, on, true);
            Repaint();
            return;
        }

        PaintPicked(_driver, on, IconTint);
        if (_title != null && !_title.IsDestroyed)
            ListingStyle.SetText(_title, _compact ? Title : TitleFor(on));
        if (_state != null && !_state.IsDestroyed)
        {
            ListingStyle.SetText(_state, StateText(on));
            ListingStyle.SetTextColor(_state, on ? BigPaint.RowWord : DashTheme.TextDim);
        }
        Repaint();
    }

    private string TitleFor(bool on) => Title + ": " + StateText(on);

    protected static string StateFor(bool on)
        => (on ? "Widget.Toggle.On".AsLocale("On") : "Widget.Toggle.Off".AsLocale("Off")).Resolve();
}
