// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[UserspaceOnly]
public abstract class HomeWidgetPreset : WidgetPreset, ILocaleLineHolder
{
    protected const float Pad = 14f;
    protected const float IconTile = 34f;

    protected const float IconTitleGap = 10f;

    // title left edge on cards with a tile, so every card lines up
    protected const float IconTitleLeft = Pad - 6f + IconTile + IconTitleGap;

    protected const float IconOnlyGlyph = 18f;

    private float _pollTimer;

    // set before Build for icon-only layout - xlinka
    public bool IconOnly { get; set; }

    public virtual string Tip => string.Empty;

    public Image? IconGlyph { get; private set; }

    protected HomeWidgetPreset()
    {
        Background.Value = DashTheme.GlassCard;
        BorderColor.Value = DashTheme.Outline;
        CornerRadius.Value = DashTheme.RadiusCard;
        // 2 cells like the built-in header pills. a widget dropped back on the top bar rebuilds from defaults, one
        // cell would dock it as a square stub
        GridWidth.Value = 2;
        MinSize.Value = new float2(160f, 36f);
        PreferredSize.Value = new float2(260f, 44f);
        MaxSize.Value = new float2(960f, 480f);
    }

    // world check, a cross-world asset target gets rejected quietly and leaves every label unfonted, cheers
    protected Dashboard? Dash
    {
        get
        {
            var dash = UserspaceDashboard.LocalInstance?.Dashboard;
            return dash != null && !dash.IsDestroyed && ReferenceEquals(dash.World, World) ? dash : null;
        }
    }

    protected IAssetProvider<FontSet>? BodyFont => Dash?.Font.Target;
    protected IAssetProvider<FontSet>? SemiboldFont => Dash?.FontSemibold.Target ?? BodyFont;
    protected IAssetProvider<FontSet>? BoldFont => Dash?.FontBold.Target ?? BodyFont;

    protected bool OnDashboard => Slot.GetComponentInParents<Dashboard>() != null;

    protected override void OnPreBuild()
    {
        // only the dash can cut a nine-slice for a radius. a popped-out widget never got one and would be a
        // hard-cornered box next to rounded siblings
        if (BackgroundSprite.Target != null)
            return;
        var dash = Dash;
        if (dash != null)
            BackgroundSprite.Target = dash.RoundedSpriteFor(CornerRadius.Value);
    }

    protected Slot IconTileAt(Slot root, string icon, in color tint, float left, float size)
    {
        var tile = root.AddSlot("IconTile");
        var rect = tile.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 0.5f);
        rect.AnchorMax.Value = new float2(0f, 0.5f);
        rect.OffsetMin.Value = new float2(left, -size * 0.5f);
        rect.OffsetMax.Value = new float2(left + size, size * 0.5f);
        SettingsUI.Panel(tile, BigPaint.On(tint), color.Transparent, DashTheme.RadiusControl + 1f);

        var glyph = tile.AddSlot("Glyph");
        var glyphRect = glyph.AttachComponent<RectTransform>();
        glyphRect.AnchorMin.Value = float2.Zero;
        glyphRect.AnchorMax.Value = float2.One;
        glyphRect.OffsetMin.Value = new float2(8f, 8f);
        glyphRect.OffsetMax.Value = new float2(-8f, -8f);
        var picture = glyph.AttachComponent<Lumora.Core.Assets.ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new System.Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.PreserveAspect.Value = true;
        image.Tint.Value = tint;
        return tile;
    }

    // the action's own colour from ActionColour, the same here, on the desk and anywhere else it shows -xlinka
    protected virtual color IconTint => DashTheme.Accent;

    // flips something on and off, an icon only one gets a state bar under its glyph
    protected virtual bool IsSwitch => false;

    private RoundedPanel? _statePip;
    private RectTransform? _statePipRect;

    protected Image IconOnlyGlyphAt(Slot root, string icon)
    {
        var slot = SettingsUI.Child(root, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-IconOnlyGlyph * 0.5f, -IconOnlyGlyph * 0.5f), new float2(IconOnlyGlyph * 0.5f, IconOnlyGlyph * 0.5f));
        var picture = slot.AttachComponent<Lumora.Core.Assets.ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new System.Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.GlyphInk(IconTint);
        IconGlyph = image;
        if (IsSwitch)
        {
            var pip = SettingsUI.Child(root, "State", new float2(0.5f, 0f), new float2(0.5f, 0f), float2.Zero, float2.Zero);
            _statePipRect = SettingsUI.Rect(pip);
            _statePip = SettingsUI.Panel(pip, color.Transparent, color.Transparent, PipHeight * 0.5f);
            _statePip.OutlineThickness.Value = 0f;
        }
        return image;
    }

    private const float PipHeight = 3f;
    private const float PipOff = 8f;
    private const float PipOn = 14f;
    private const float PipLift = 3f;

    // rest = clear with the glyph in its hue, hover = glass. a switch that is on = its hue washed in under a white glyph
    // and a long lit bar, off = a dimmer glyph over a short grey bar, so on and off read by brightness and length and
    // not hue alone. unavailable = faded glyph that doesnt light
    protected void PaintIcon(StateTint? driver, bool on, bool available)
    {
        var tint = IconTint;
        if (!available)
            SetCardRamp(driver, color.Transparent, color.Transparent, color.Transparent);
        else if (on)
            SetCardRamp(driver, tint.WithAlpha(0.20f), tint.WithAlpha(0.28f), tint.WithAlpha(0.36f));
        else
            SetCardRamp(driver, color.Transparent, DashTheme.GlassCardHover, DashTheme.GlassCardPressed);
        var ink = !available ? DashTheme.TextMuted.WithAlpha(0.5f)
            : on ? DashTheme.Text
            : IsSwitch ? color.Lerp(DashTheme.TextDim, DashTheme.GlyphInk(tint), 0.45f)
            : DashTheme.GlyphInk(tint);
        if (IconGlyph != null && !IconGlyph.IsDestroyed && !IconGlyph.Tint.Value.Equals(ink))
            IconGlyph.Tint.Value = ink;
        if (_statePip != null && !_statePip.IsDestroyed && _statePipRect != null)
        {
            float width = on ? PipOn : PipOff;
            SettingsUI.SetOffsets(_statePipRect, new float2(-width * 0.5f, PipLift), new float2(width * 0.5f, PipLift + PipHeight));
            SettingsUI.SetFill(_statePip, !available ? color.Transparent : on ? tint : DashTheme.TextMuted.WithAlpha(0.45f));
        }
    }

    // sets the card's grid rows from height, bottom edge fixed so it grows and shrinks from the top. writes nothing
    // while the grid has no size yet or is too short for it -xlinka
    protected void FitRows(float height)
    {
        var widget = Slot.GetComponent<Widget>();
        var grid = Slot.GetComponentInParents<WidgetGrid>();
        if (widget == null || grid == null)
            return;
        var rect = grid.RectTransform?.ArrangedRect;
        float pitch = grid.Pitch.y;
        if (rect == null || rect.Value.height <= 0f || pitch <= 1f)
            return;
        int rows = System.Math.Max(1, (int)MathF.Ceiling((height + grid.Spacing.Value.y) / pitch - 0.001f));
        int gridRows = grid.GridSize.rows;
        if (gridRows > 0 && gridRows < rows)
            return;
        int bottom = widget.GridY.Value + widget.GridHeight.Value;
        int y = System.Math.Max(0, bottom - rows);
        if (widget.GridHeight.Value != rows)
            widget.GridHeight.Value = rows;
        if (widget.GridY.Value != y)
            widget.GridY.Value = y;
    }

    protected void Repaint()
    {
        if (IsDestroyed)
            return;
        Slot.GetComponentInParents<Canvas>()?.MarkDirty();
    }

    protected static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed)
            ListingStyle.SetActive(slot, active);
    }

    protected static World? FocusedWorld
    {
        get
        {
            var world = Engine.Current?.WorldManager?.FocusedWorld;
            return world != null && !world.IsDestroyed ? world : null;
        }
    }

    protected static bool IsLocalHome(World? world)
        => world != null && !world.IsDestroyed && world.WorldName?.Value == "LocalHome";

    // whole-card click target, on the WIDGET slot not the content child. edit mode turns it off via GateForEdit so
    // the
    // grid under it gets the pointer and a grab becomes a pick-up
    protected Button AddCardButton(Action onClick)
    {
        var button = Slot.AttachComponent<Button>();
        button.Clicked += (_, _) => onClick();
        return button;
    }

    protected void PaintPicked(StateTint? driver, bool on, in color hue)
    {
        if (on)
            SetCardRamp(driver, BigPaint.On(hue), BigPaint.On(hue, true), BigPaint.Mix(DashTheme.Panel, hue, 0.34f));
        else
            SetCardRamp(driver, DashTheme.GlassCard, DashTheme.GlassCardHover, DashTheme.GlassCardPressed);
        var rim = on ? BigPaint.OnRim(hue) : BorderColor.Value;
        if (CardBackground is { IsDestroyed: false } card && !card.BorderTint.Value.Equals(rim))
            card.BorderTint.Value = rim;
    }

    // all four written, AddStateTint's ramp lands any old where on near-black fills
    // disabled = normal, a widget builds on an inactive slot so the first Apply paints disabled until hover -xlinka
    protected StateTint? DriveCard(Button button, in color normal, in color hover, in color pressed)
    {
        var background = CardBackground;
        if (background == null)
            return null;
        var driver = button.AddStateTint(background.Tint, normal, TintBlend.Replace);
        SetCardRamp(driver, normal, hover, pressed);
        return driver;
    }

    protected static void SetCardRamp(StateTint? driver, in color normal, in color hover, in color pressed)
    {
        if (driver == null || driver.IsDestroyed)
            return;
        driver.RestColor.Value = normal;
        driver.HoverColor.Value = hover;
        driver.PushedColor.Value = pressed;
        driver.DisabledColor.Value = normal;
        driver.Apply();
    }

    // dead in edit mode, child slots hit-test after the parent so a field button would nick the pickup drag -xlinka
    protected static void GateForEdit(PointerElement? element)
        => ListingStyle.SetInteractable(element, !WidgetPanel.EditMode);

    protected virtual float PollInterval => 0.25f;

    protected virtual void Poll()
    {
    }

    // a language switch polls on the next update instead of up to a second later
    public virtual void SwapLines(Dictionary<string, string> keys) => _pollTimer = PollInterval;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Slot.IsActive)
            return;
        _pollTimer += delta;
        if (_pollTimer < PollInterval)
            return;
        _pollTimer = 0f;
        Poll();
    }

    protected Text Label(Slot parent, string name, string content, float size, in color tint,
        TextHorizontalAlignment align, in float2 anchorMin, in float2 anchorMax, in float2 offsetMin, in float2 offsetMax,
        IAssetProvider<FontSet>? font = null)
    {
        var text = SettingsUI.Label(parent, name, font ?? BodyFont, size, tint, align,
            anchorMin, anchorMax, offsetMin, offsetMax);
        text.Content.Value = content;
        return text;
    }

    // fixed-height band measured DOWN from the top edge. width follows the card, rows stay put on resize
    protected static Slot Row(Slot parent, string name, float top, float height, float left, float right)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(1f, 1f),
            new float2(left, -(top + height)), new float2(-right, -top));
}
