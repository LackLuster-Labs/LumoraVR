// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

// a form in the worlds or market window. only rows in view are built, and the foot always stays in sight
internal abstract class WorldSheet
{
    public const float Side = 20f;
    private const float FootTall = 58f;
    private const float FootStacked = 86f;
    // least width for the words beside the buttons, under it the foot stacks
    private const float LeastWords = 220f;

    public readonly Slot Root;
    protected readonly ISheetHost Screen;
    protected readonly Dashboard Dash;
    protected readonly SettingsFonts Fonts;
    protected readonly SettingsRowFit Fit = new();
    protected readonly ListingItemSource Rows = new();
    protected readonly ListingView View;
    private readonly RectTransform _viewport;
    private readonly DashScrollbar _bar;
    private readonly RectTransform _rail;
    private readonly Slot _foot;
    private readonly Text _status;
    private readonly List<BigAction> _buttons = new();
    private bool _composed;
    private bool _relay = true;
    private float _width;

    public ListingItemSource Items => Rows;
    public ListingView List => View;
    public IReadOnlyList<BigAction> Buttons => _buttons;
    public string StatusText => _status.Content.Value ?? string.Empty;

    protected WorldSheet(ISheetHost screen, Dashboard dash, Slot host, string name)
    {
        Screen = screen;
        Dash = dash;
        Fonts = new SettingsFonts { Regular = dash.Font.Target, Semibold = dash.FontSemibold.Target, Bold = dash.FontBold.Target };
        Root = SettingsUI.Fill(host, name);
        var mapper = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        mapper.Map<ListingHeader>(new SettingsSectionTemplate(Fonts));
        mapper.Map<ListingToggle>(new SettingsToggleTemplate(Fonts) { Fit = Fit });
        mapper.Map<ListingSlider>(new SettingsSliderTemplate(Fonts) { Fit = Fit });
        mapper.Map<ListingChoice>(new SettingsChoiceTemplate(Fonts) { Fit = Fit });
        mapper.Map<ListingDropdown>(new SettingsDropdownTemplate(Fonts) { Fit = Fit });
        mapper.Map<ListingAction>(new SettingsActionTemplate(Fonts) { Fit = Fit });
        mapper.Map<ListingTextField>(new SettingsTextFieldTemplate(Fonts) { Fit = Fit });
        mapper.Map<ListingLabel>(new SettingsProseTemplate(Fonts) { Fit = Fit });
        mapper.Map<SheetArea>(new SheetAreaTemplate(Fonts) { Fit = Fit });
        mapper.Map<SheetPicks>(new SheetPicksTemplate(dash, Fonts) { Fit = Fit });
        mapper.Map<SheetTiles>(new SheetTilesTemplate(dash, Fonts, Fit));
        mapper.Map<SheetPicture>(new SheetPictureTemplate(dash, Fonts) { Fit = Fit });
        AddTemplates(mapper);
        var viewport = SettingsUI.Fill(Root, "Viewport", Side, FootTall, Side, 0f);
        _viewport = SettingsUI.Rect(viewport);
        View = ListingView.Attach(viewport, new ListingStyle { Font = Fonts.Body, RowSpacing = SettingsMetrics.SectionGap, RowFill = color.Transparent, RowBorder = color.Transparent }, mapper, Rows);
        if (View.Scroll != null)
            View.Scroll.RowsActOnRelease.Value = true;
        View.EndPadding = 12f;
        var rail = SettingsUI.Fill(Root, "Rail", 0f, FootTall, 0f, 0f);
        _rail = SettingsUI.Rect(rail);
        _bar = DashScrollbar.OnRightEdge(rail, 2f, 0f, 0f);
        _bar.Bind(View.Scroll, _viewport, View.ContentSlot == null ? null : SettingsUI.Rect(View.ContentSlot), screen.Redraw);

        _foot = SettingsUI.Child(Root, "Foot", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, FootTall));
        _foot.AttachComponent<DrawBatchRoot>();
        var rule = SettingsUI.Child(_foot, "Rule", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -1f), float2.Zero);
        rule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        _status = SettingsUI.Label(_foot, "Status", Fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        _status.WordWrap.Value = true;
        _status.HitTarget.Value = false;
        Root.ActiveSelf.Value = false;
    }

    protected virtual void AddTemplates(ListingTemplateMapper mapper)
    {
    }

    // puts every row in again, runs whenever one comes or goes
    protected abstract void Compose();

    protected BigAction AddButton(string icon, in LocaleText word, in color hue, BigAction.Look look, Action press)
    {
        var slot = SettingsUI.Child(_foot, "Button" + _buttons.Count, float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        var button = new BigAction(Dash, slot, icon, word, hue, look, () =>
        {
            // a focused text field only hands over its text when it loses focus
            if (TextInput.Focused is { IsDestroyed: false } typing)
                typing.Unfocus();
            press();
        }, centred: true);
        _buttons.Add(button);
        return button;
    }

    protected void Offer(BigAction button, bool shown)
    {
        if (button.Slot.ActiveSelf.Value == shown)
            return;
        button.Slot.ActiveSelf.Value = shown;
        _relay = true;
    }

    protected void RelayFoot() => _relay = true;

    protected void Rebuild()
    {
        if (_composed)
            View.HoldPlace();
        _composed = true;
        Rows.ClearAll();
        Compose();
        Screen.Redraw();
    }

    public void Reword()
    {
        _relay = true;
        Rebuild();
    }

    protected void Reread()
    {
        View.RefreshValues();
        Screen.Redraw();
    }

    protected void Section(string key, in LocaleText title) => Rows.AddRoot(new ListingHeader("h." + key, title));

    public virtual void Show()
    {
        ListingStyle.SetActive(Root, true);
        View.ResetToTop();
        _composed = false;
        Rebuild();
        _relay = true;
    }

    public virtual void Hide() => ListingStyle.SetActive(Root, false);

    public virtual void Tick()
    {
        float width = SettingsUI.Rect(Root).ArrangedRect.width;
        if (width > 101f && (_relay || MathF.Abs(width - _width) > 0.5f))
        {
            _width = width;
            _relay = false;
            LayFoot(width);
        }
        if (width > 101f && Fit.Update(width - Side * 2f))
        {
            View.HoldPlace();
            View.Refresh();
        }
        _bar.Refresh();
    }

    private void LayFoot(float width)
    {
        float buttons = 0f;
        foreach (var button in _buttons)
        {
            if (button.Slot.ActiveSelf.Value)
                buttons += WidthOf(button) + 8f;
        }
        bool said = StatusText.Length > 0;
        bool stacked = said && width - buttons - Side * 2f - 24f < LeastWords;
        float tall = stacked ? FootStacked : FootTall;
        SettingsUI.SetOffsets(SettingsUI.Rect(_foot), float2.Zero, new float2(0f, tall));
        SettingsUI.SetOffsets(_viewport, new float2(Side, tall), new float2(-Side, 0f));
        SettingsUI.SetOffsets(_rail, new float2(0f, tall), float2.Zero);
        float x = Side;
        float top = stacked ? tall - 10f - BigAction.Height : (tall - BigAction.Height) * 0.5f;
        float squeeze = MathF.Min(1f, (width - Side * 2f - (stacked ? 0f : 8f)) / MathF.Max(1f, buttons - 8f));
        foreach (var button in _buttons)
        {
            if (!button.Slot.ActiveSelf.Value)
                continue;
            float wide = WidthOf(button) * squeeze;
            SettingsUI.Place(button.Slot, x, top, wide, BigAction.Height);
            x += wide + 8f * squeeze;
        }
        if (stacked)
            SettingsUI.Place(_status.Slot, Side, 4f, width - Side * 2f, 32f);
        else
            SettingsUI.Place(_status.Slot, x + 10f, 8f, MathF.Max(20f, width - x - 10f - Side - 14f), FootTall - 16f);
    }

    private static float WidthOf(BigAction button) => MathF.Max(104f, BigAction.WidthFor(button.Word) + 12f);

    protected void Say(string words, in color ink)
    {
        _relay |= StatusText.Length > 0 != words.Length > 0 || words.Length > 0;
        ListingStyle.SetText(_status, words);
        ListingStyle.SetTextColor(_status, ink);
        Screen.Redraw();
    }

    protected void Say(in LocaleText words, in color ink) => Say(words.Resolve(), ink);

    protected void Hush() => Say(string.Empty, DashTheme.TextDim);
}
