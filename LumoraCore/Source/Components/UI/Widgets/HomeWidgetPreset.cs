// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[UserspaceOnly]
public abstract class HomeWidgetPreset : WidgetPreset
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

    // glyph is a bundled line icon, the tile takes the card's hue
    protected Slot IconTileAt(Slot root, string icon, in color tint, float left, float size)
    {
        var tile = root.AddSlot("IconTile");
        var rect = tile.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 0.5f);
        rect.AnchorMax.Value = new float2(0f, 0.5f);
        rect.OffsetMin.Value = new float2(left, -size * 0.5f);
        rect.OffsetMax.Value = new float2(left + size, size * 0.5f);
        SettingsUI.Panel(tile, tint, color.Transparent, DashTheme.RadiusControl);

        var glyph = tile.AddSlot("Glyph");
        var glyphRect = glyph.AttachComponent<RectTransform>();
        glyphRect.AnchorMin.Value = float2.Zero;
        glyphRect.AnchorMax.Value = float2.One;
        glyphRect.OffsetMin.Value = new float2(6f, 6f);
        glyphRect.OffsetMax.Value = new float2(-6f, -6f);
        var picture = glyph.AttachComponent<Lumora.Core.Assets.ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new System.Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = color.White;
        return tile;
    }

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
        image.InteractionTarget.Value = false;
        image.Tint.Value = DashTheme.TextDim;
        IconGlyph = image;
        return image;
    }

    // rest = clear, hover = glass. on = faint accent under an accent glyph. unavailable = faded glyph that doesnt light
    protected void PaintIcon(ColorDriver? driver, bool on, bool available)
    {
        if (!available)
            SetCardRamp(driver, color.Transparent, color.Transparent, color.Transparent);
        else if (on)
            SetCardRamp(driver, DashTheme.AccentSoft, DashTheme.Accent.WithAlpha(0.26f), DashTheme.Accent.WithAlpha(0.34f));
        else
            SetCardRamp(driver, color.Transparent, DashTheme.GlassCardHover, DashTheme.GlassCardPressed);
        var ink = !available ? DashTheme.TextMuted.WithAlpha(0.5f) : on ? DashTheme.Accent : DashTheme.TextDim;
        if (IconGlyph != null && !IconGlyph.IsDestroyed && !IconGlyph.Tint.Value.Equals(ink))
            IconGlyph.Tint.Value = ink;
    }

    // sets the card's grid rows from height, bottom edge fixed so it grows and shrinks from the top. writes nothing
    // while the grid has no size yet or is too short for it -xlinka
    protected void FitRows(float height)
    {
        var widget = Slot.GetComponent<Widget>();
        var grid = Slot.GetComponentInParents<WidgetGrid>();
        if (widget == null || grid == null)
            return;
        var rect = grid.RectTransform?.LocalComputeRect;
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

    // all four written, AddColorDriver's ramp lands any old where on near-black fills
    // disabled = normal, a widget builds on an inactive slot so the first Apply paints disabled until hover -xlinka
    protected ColorDriver? DriveCard(Button button, in color normal, in color hover, in color pressed)
    {
        var background = CardBackground;
        if (background == null)
            return null;
        var driver = button.AddColorDriver(background.Tint, normal, InteractionColorMode.Direct);
        SetCardRamp(driver, normal, hover, pressed);
        return driver;
    }

    protected static void SetCardRamp(ColorDriver? driver, in color normal, in color hover, in color pressed)
    {
        if (driver == null || driver.IsDestroyed)
            return;
        driver.NormalColor.Value = normal;
        driver.HighlightColor.Value = hover;
        driver.PressedColor.Value = pressed;
        driver.DisabledColor.Value = normal;
        driver.Apply();
    }

    // dead in edit mode, child slots hit-test after the parent so a field button would nick the pickup drag -xlinka
    protected static void GateForEdit(InteractionElement? element)
        => ListingStyle.SetInteractable(element, !WidgetPanel.EditMode);

    protected virtual float PollInterval => 0.25f;

    protected virtual void Poll()
    {
    }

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
