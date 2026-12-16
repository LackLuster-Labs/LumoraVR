// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// pooled with its card and set again for every person
internal sealed class SocialChip
{
    public const float Height = 32f;
    private const float Inset = 14f;

    public readonly Slot Slot;
    private readonly RoundedPanel _plate;
    private readonly Text _word;
    private readonly Image _glyph;
    private readonly Dashboard _dash;
    private readonly RoundedButton _button;
    private color? _hue;
    private bool _quiet;
    private string _icon = string.Empty;
    private bool _live = true;
    private bool _hovered;

    public SocialAct Act { get; private set; }
    public string Label => _word.Content.Value;
    public bool Live => _live;

    public SocialChip(Dashboard dash, Slot row, string name, System.Action<SocialAct> press)
    {
        _dash = dash;
        Slot = row.AddSlot(name);
        Slot.AttachComponent<RectTransform>();
        _plate = SettingsUI.Panel(Slot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
        var lay = Slot.AttachComponent<HorizontalLayout>();
        lay.PaddingLeft.Value = Inset;
        lay.PaddingRight.Value = Inset;
        lay.StretchWidth.Value = false;
        lay.StretchHeight.Value = false;
        lay.MainAlignment.Value = MainAxisAlignment.Center;
        lay.CrossAlignment.Value = LayoutAlignment.Center;
        SocialLay.Tall(Slot, Height);
        lay.Spacing.Value = 7f;
        _glyph = QuickCentre.Glyph(Slot, dash, "Glyph", "forward", 13f, DashTheme.Text);
        _glyph.Slot.ActiveSelf.Value = false;
        _word = QuickCentre.Word(Slot, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text);
        _button = Slot.AttachComponent<RoundedButton>();
        _button.CornerRadius.Value = DashTheme.RadiusControl;
        _button.Clicked += (_, _) => press(Act);
        _button.HoverEntered += _ => { _hovered = true; Paint(); };
        _button.HoverExited += _ => { _hovered = false; Paint(); };
        Paint();
    }

    public void Show(bool shown)
    {
        ListingStyle.SetActive(Slot, shown);
        if (!shown)
            _hovered = false;
    }

    public void Set(in SocialDeed deed)
    {
        Act = deed.Act;
        ListingStyle.SetText(_word, deed.Label);
        if (_button.Tip.Value != deed.Tip)
            _button.Tip.Value = deed.Tip;
        _hue = deed.Hue;
        _quiet = deed.Quiet;
        ListingStyle.SetActive(_glyph.Slot, deed.Icon.Length > 0);
        if (deed.Icon.Length > 0 && deed.Icon != _icon)
        {
            _icon = deed.Icon;
            _glyph.Texture.Target = _dash.IconProvider(_icon);
        }
        if (_live != deed.Live)
        {
            _live = deed.Live;
            ListingStyle.SetInteractable(_button, _live);
            if (!_live)
                _hovered = false;
        }
        Paint();
    }

    private void Paint()
    {
        if (_plate.IsDestroyed)
            return;
        var ink = !_live ? DashTheme.TextMuted : _hue ?? DashTheme.Text;
        bool tinted = _live && _hue != null && (!_quiet || _hovered);
        SettingsUI.SetPaint(_plate, tinted ? BigPaint.Soft(_hue!.Value, _hovered) : _live && _hovered ? DashTheme.SurfaceHover : DashTheme.Surface,
            tinted ? BigPaint.SoftRim(_hue!.Value, _hovered) : BigPaint.CardRim);
        ListingStyle.SetTextColor(_word, ink);
        SettingsUI.SetTint(_glyph, ink);
    }
}
