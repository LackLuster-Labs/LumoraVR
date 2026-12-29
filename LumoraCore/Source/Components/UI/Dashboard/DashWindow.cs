// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class DashWindow : UIComponent
{
    public const float BarHeight = 44f;
    public const float ButtonSize = 34f;
    public const float ButtonGap = 4f;
    public const float Corner = 16f;
    public const float BodyInset = 6f;
    public const float GripSize = 28f;
    public const float OpenSeconds = 0.16f;
    public const float CloseSeconds = 0.12f;
    public const float DockSeconds = 0.18f;
    private const float IconTile = 26f;
    private const float IconGlyph = 16f;
    private const float ButtonGlyph = 16f;
    private const float BarPad = 6f;

    public enum WindowState
    {
        Closed,
        Open,
        Minimized,
        Out,
    }

    // desk is 2x2 cells, a tile = the cells it covers. the numbers are stored
    public enum WindowSnap
    {
        None,
        Left,
        Right,
        Fill,
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    public enum TileEdge
    {
        Left,
        Right,
        Top,
        Bottom,
    }

    // seconds held on the fill button before it shows the layouts and doesn't fill
    private const double HoldSeconds = 0.45;
    private const float EdgeStrip = 8f;

    private static readonly color FocusEdge = DashTheme.Accent.WithAlpha(0.55f);

    private sealed class Control
    {
        public RoundedButton Button = null!;
        public RoundedPanel Plate = null!;
        public Image Glyph = null!;
        public StateTint? Fill;
        public StateTint? Ink;
        // glyph at rest in the control's own colour, close is red as it takes the window away
        public color Rest = DashTheme.TextDim;
    }

    private Dashboard? _dash;
    private DashWorkspace? _workspace;
    private RectTransform? _rect;
    private StackLayer? _layer;
    private RectTransform? _resizeOutline;
    private RoundedPanel? _backing;
    private Slot? _body;
    private Text? _title;
    private string _label = string.Empty;
    private Control? _pop;
    private Control? _min;
    private Control? _fill;
    private Control? _close;
    private readonly Slot?[] _edges = new Slot?[4];
    private double _holdStart = -1;
    private bool _swallowClick;
    private float2 _position;
    private float2 _size;
    private float2 _gripStart;
    private float2 _gripPoint;
    private bool _focusedShown;
    private bool _focusKnown;
    private float _scale = 1f;
    private float2 _shift;
    private double _motionStart = -1;
    private float _motionSeconds;
    private float _fromScale = 1f;
    private float _toScale = 1f;
    private float2 _fromShift;
    private float2 _toShift;
    private Action? _motionDone;

    public DashboardScreen? Screen { get; private set; }
    public string Key { get; private set; } = string.Empty;
    // read from the title once its built, a language switch only changes it there
    public string Label => _title is { IsDestroyed: false } title ? title.Content.Value : _label;
    public string Icon { get; private set; } = string.Empty;
    public color Tint { get; private set; } = DashTheme.Accent;
    public bool InDock { get; private set; }
    public int DockGroup { get; private set; }
    public float2 MinSize { get; set; } = new(360f, 260f);
    public float2 DefaultSize { get; set; } = new(520f, 420f);
    public float2 MaxSize { get; set; } = new(3200f, 2000f);

    // shared by floating windows, saved layouts and detached world panels
    internal float2 ClampSize(float2 size, float2 available)
    {
        float maxX = MathF.Max(1f, MathF.Min(MaxSize.x, available.x));
        float maxY = MathF.Max(1f, MathF.Min(MaxSize.y, available.y));
        return new float2(System.Math.Clamp(size.x, MathF.Min(MinSize.x, maxX), maxX),
            System.Math.Clamp(size.y, MathF.Min(MinSize.y, maxY), maxY));
    }

    public WindowState State { get; internal set; }
    public WindowSnap Snap { get; internal set; }
    public bool IsFocused { get; private set; }
    // placed at least once, has its own rect to come back to
    public bool Placed { get; internal set; }
    // rect before a snap or fill
    public Rect? RestoreBounds { get; internal set; }
    public DashWindowPanel? Popped { get; internal set; }
    // moved, resized or tiled by hand at least once, then it opens where it was left
    public bool UserArranged { get; internal set; }
    public bool OpensFilled { get; set; }
    // tile it was in when filled, so un-filling returns it there
    internal WindowSnap FillFrom { get; set; }

    // canvas units from the top-left, x right, y down
    public float2 Position => _position;
    public float2 Size => _size;
    public Rect Bounds => new(_position.x, _position.y, _size.x, _size.y);

    public Slot? Body => _body;
    public DashWorkspace? Workspace => _workspace;
    public Dashboard? Dashboard => _dash;
    public bool Placeholder => Screen?.Placeholder.Value == true;
    // its screen opens as a dialog over the dash, this window only holds its place in the dock
    public bool IsDialog => Screen?.AsDialog == true;

    internal void Build(Dashboard dash, DashWorkspace workspace, string key, string label, string icon, color tint,
        bool inDock, int dockGroup)
    {
        _dash = dash;
        _workspace = workspace;
        Key = key;
        _label = label;
        Icon = icon;
        Tint = tint;
        InDock = inDock;
        DockGroup = dockGroup;

        _rect = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        _rect.AnchorMin.Value = new float2(0f, 1f);
        _rect.AnchorMax.Value = new float2(0f, 1f);
        _layer = Slot.AttachComponent<StackLayer>();
        Slot.AttachComponent<DrawBatchRoot>();

        // backing writes depth and draws before all window content, highest window first, so covered parts of lower
        // windows are hidden not seen through
        // solid, so nothing behind it is worth drawing and the composite has no room to blur there either
        _backing = Slot.AttachComponent<RoundedPanel>();
        _backing.CornerRadius.Value = Corner;
        _backing.Color.Value = DashTheme.Panel;
        _backing.OutlineColor.Value = DashTheme.OutlineStrong;
        _backing.OutlineThickness.Value = DashTheme.OutlineWidth;
        _backing.Material.Target = dash.BackingMaterial!;
        // catches presses the window's controls miss, so nothing under the window gets one
        Slot.AttachComponent<PointerElement>();

        BuildBar(dash);
        BuildBody();
        BuildGrip(dash);
        BuildEdges();
        SetSize(DefaultSize);
        ApplyFocus(false);
    }

    private void BuildBar(Dashboard dash)
    {
        var bar = SettingsUI.Child(Slot, "Bar", new float2(0f, 1f), new float2(1f, 1f),
            new float2(0f, -BarHeight), float2.Zero);
        bar.AttachComponent<DrawBatchRoot>();
        bar.AttachComponent<DashWindowBar>().Window = this;

        var tile = SettingsUI.Child(bar, "Icon", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(12f, -IconTile * 0.5f), new float2(12f + IconTile, IconTile * 0.5f));
        SettingsUI.Panel(tile, BigPaint.On(Tint), color.Transparent, 8f);
        var glyph = SettingsUI.Child(tile, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-IconGlyph * 0.5f, -IconGlyph * 0.5f), new float2(IconGlyph * 0.5f, IconGlyph * 0.5f));
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider(Icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = Tint;

        Rule(bar);

        float buttons = BarPad + 4f * ButtonSize + 3f * ButtonGap;
        _title = SettingsUI.Label(bar, "Title", dash.FontBold.Target ?? dash.Font.Target, DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(12f + IconTile + 10f, 0f),
            new float2(-(buttons + 8f), 0f), shrinkToFit: true);
        _title.Content.Value = _label;
        _title.HitTarget.Value = false;

        float right = BarPad;
        _close = AddControl(dash, bar, "Close", "close", CloseTip.Resolve(), right, DashTheme.Negative.WithAlpha(0.16f), DashTheme.Negative,
            () => _workspace?.Close(this), DashTheme.GlyphInk(ActionColour.Destroy));
        right += ButtonSize + ButtonGap;
        _fill = AddControl(dash, bar, "Fill", "maximize", FillTip.Resolve(), right, DashTheme.SurfaceHover, DashTheme.Text, PressFill,
            ActionColour.Pale(ActionColour.Fill));
        _fill.Button.HoverEntered += _ => _dash?.SnapPicker?.FillHover(this, true);
        _fill.Button.HoverExited += _ => _dash?.SnapPicker?.FillHover(this, false);
        // every press starts clean, a hold released off the button never hit its release here and would eat the next click
        _fill.Button.Pressed += _ =>
        {
            _swallowClick = false;
            _holdStart = World?.Time.TotalTime ?? -1;
        };
        // a hold shows the layouts, so fill waits for release to know it wasn't a hold
        _fill.Button.ActOnRelease.Value = true;
        _fill.Button.Released += _ => _holdStart = -1;
        right += ButtonSize + ButtonGap;
        _min = AddControl(dash, bar, "Minimize", "minimize", "Dash.Window.Minimize".AsLocale("Minimize").Resolve(), right,
            DashTheme.SurfaceHover, DashTheme.Text, () => _workspace?.Minimize(this), ActionColour.Pale(ActionColour.Minimize));
        right += ButtonSize + ButtonGap;
        _pop = AddControl(dash, bar, "PopOut", "pop-out", "Dash.Window.PopOut".AsLocale("Pop out").Resolve(), right,
            DashTheme.AccentSoft, DashTheme.Accent, () => _workspace?.PopOutFromBar(this), ActionColour.Pale(ActionColour.PopOut));
    }

    internal static void Rule(Slot bar)
    {
        var rule = SettingsUI.Child(bar, "Rule", float2.Zero, new float2(1f, 0f), new float2(1f, 0f), new float2(-1f, 1f)).AttachComponent<Image>();
        rule.Tint.Value = BigPaint.Rule;
        rule.HitTarget.Value = false;
    }

    private static readonly LocaleText CloseTip = "Dash.Window.Close".AsLocale("Close");
    private static readonly LocaleText FillTip = "Dash.Window.Fill".AsLocale("Fill");
    private static readonly LocaleText RestoreTip = "Dash.Window.Restore".AsLocale("Restore");

    // a hold already showed the layouts, its release isn't a fill
    private void PressFill()
    {
        if (_swallowClick)
        {
            _swallowClick = false;
            return;
        }
        _workspace?.ToggleFill(this);
    }

    // a hold still down that brought the layouts up keeps its swallow for its release, any other clears it
    internal void LayoutsClosed()
    {
        if (_fill == null || !_fill.Button.PushedNow)
            _swallowClick = false;
    }

    // top-down canvas units, the layouts hang under it
    public Rect FillButtonRect
    {
        get
        {
            float right = BarPad + ButtonSize + ButtonGap;
            return new Rect(_position.x + _size.x - right - ButtonSize, _position.y + (BarHeight - ButtonSize) * 0.5f, ButtonSize, ButtonSize);
        }
    }

    private Control AddControl(Dashboard dash, Slot bar, string name, string icon, string tip, float right,
        in color hoverFill, in color hoverInk, Action onClick, color? rest = null)
    {
        float cellRight = right > BarPad ? right - ButtonGap * 0.5f : 0f;
        float cellLeft = right + ButtonSize + ButtonGap * 0.5f;
        var slot = SettingsUI.Child(bar, name, new float2(1f, 0f), new float2(1f, 1f),
            new float2(-cellLeft, 0f), new float2(-cellRight, 0f));
        var button = slot.AttachComponent<RoundedButton>();
        button.Tip.Value = tip;
        button.Clicked += (_, _) => onClick();

        float inset = right - cellRight;
        var plateSlot = SettingsUI.Child(slot, "Plate", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(inset + ButtonSize), -ButtonSize * 0.5f), new float2(-inset, ButtonSize * 0.5f));
        var plate = plateSlot.AttachComponent<RoundedPanel>();
        plate.CornerRadius.Value = 9f;
        plate.Color.Value = color.Transparent;
        plate.OutlineThickness.Value = 0f;

        var glyphSlot = SettingsUI.Child(plateSlot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-ButtonGlyph * 0.5f, -ButtonGlyph * 0.5f), new float2(ButtonGlyph * 0.5f, ButtonGlyph * 0.5f));
        var glyph = glyphSlot.AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider(icon);
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = DashTheme.TextDim;

        var control = new Control { Button = button, Plate = plate, Glyph = glyph, Rest = rest ?? DashTheme.TextDim };
        glyph.Tint.Value = control.Rest;
        control.Fill = button.AddStateTint(plate.Color, color.Transparent, TintBlend.Replace);
        control.Ink = button.AddStateTint(glyph.Tint, control.Rest, TintBlend.Replace);
        PaintControl(control, true, hoverFill, hoverInk);
        return control;
    }

    // write all four states, a driver derives its ramp from the base colour and a transparent base gives nothing
    // useful
    // only Disabled differs
    private static void PaintControl(Control control, bool enabled, in color hoverFill, in color hoverInk)
    {
        if (control.Fill is { IsDestroyed: false } fill)
        {
            fill.RestColor.Value = color.Transparent;
            fill.HoverColor.Value = hoverFill;
            fill.PushedColor.Value = hoverFill.WithAlpha(MathF.Min(1f, hoverFill.a * 1.6f));
            fill.DisabledColor.Value = color.Transparent;
            fill.Apply();
        }
        if (control.Ink is { IsDestroyed: false } ink)
        {
            ink.RestColor.Value = control.Rest;
            ink.HoverColor.Value = hoverInk;
            ink.PushedColor.Value = hoverInk;
            ink.DisabledColor.Value = DashTheme.TextMuted.WithAlpha(0.45f);
            ink.Apply();
        }
        ListingStyle.SetInteractable(control.Button, enabled);
    }

    private void BuildBody()
    {
        _body = SettingsUI.Child(Slot, "Body", float2.Zero, float2.One,
            new float2(BodyInset, BodyInset), new float2(-BodyInset, -BarHeight));
        // masked so an app that doesn't fit is cut at the frame, not drawn across the next window
        _body.AttachComponent<Mask>();
    }

    internal static void PlaceBody(Slot body, DashboardScreen? screen, float bar)
    {
        float inset = screen?.ToEdges == true ? 0f : BodyInset;
        SettingsUI.SetOffsets(SettingsUI.Rect(body), new float2(inset, inset), new float2(-inset, -bar));
    }

    private void BuildGrip(Dashboard dash)
    {
        var grip = SettingsUI.Child(Slot, "Grip", new float2(1f, 0f), new float2(1f, 0f),
            new float2(-GripSize, 0f), new float2(0f, GripSize));
        grip.AttachComponent<DrawBatchRoot>();
        var element = grip.AttachComponent<PointerElement>();
        element.Tip.Value = "Dash.Window.Resize".AsLocale("Resize").Resolve();
        element.Pressed += context =>
        {
            _gripStart = _size;
            _gripPoint = context.LocalPoint;
        };
        element.Dragged += context => _workspace?.ResizeTo(this, GripTarget(context), false);
        element.Released += context => _workspace?.ResizeTo(this, GripTarget(context), true);

        var glyph = SettingsUI.Child(grip, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-8f, -8f), new float2(6f, 6f));
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider("resize");
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.TextMuted;
    }

    private void BuildEdges()
    {
        for (int i = 0; i < 4; i++)
        {
            var edge = (TileEdge)i;
            var (min, max, offMin, offMax) = edge switch
            {
                TileEdge.Left => (float2.Zero, new float2(0f, 1f), float2.Zero, new float2(EdgeStrip, -BarHeight)),
                TileEdge.Right => (new float2(1f, 0f), float2.One, new float2(-EdgeStrip, 0f), new float2(0f, -BarHeight)),
                TileEdge.Top => (new float2(0f, 1f), float2.One, new float2(GripSize, -EdgeStrip), new float2(-(GripSize + 4f * ButtonSize + 3f * ButtonGap + BarPad), 0f)),
                _ => (float2.Zero, new float2(1f, 0f), float2.Zero, new float2(-GripSize, EdgeStrip)),
            };
            var slot = SettingsUI.Child(Slot, "Edge" + edge, min, max, offMin, offMax);
            slot.AttachComponent<DrawBatchRoot>();
            var paint = SettingsUI.Panel(slot, color.Transparent, color.Transparent, EdgeStrip * 0.5f);
            var element = slot.AttachComponent<PointerElement>();
            element.HoverEntered += _ => SettingsUI.SetFill(paint, DashTheme.Accent.WithAlpha(0.45f));
            element.HoverExited += _ => SettingsUI.SetFill(paint, color.Transparent);
            element.Dragged += context => DragEdge(edge, context, false);
            element.Released += context =>
            {
                SettingsUI.SetFill(paint, color.Transparent);
                DragEdge(edge, context, true);
            };
            slot.ActiveSelf.Value = false;
            _edges[i] = slot;
        }
    }

    private void DragEdge(TileEdge edge, in UIInteractionContext context, bool final)
    {
        if (_workspace == null || _dash == null)
            return;
        _workspace.DragEdge(this, edge, _dash.TopDown(context.LocalPoint), final);
    }

    internal void SetSharedEdges(bool left, bool right, bool top, bool bottom)
    {
        SetEdge(TileEdge.Left, left);
        SetEdge(TileEdge.Right, right);
        SetEdge(TileEdge.Top, top);
        SetEdge(TileEdge.Bottom, bottom);
    }

    private void SetEdge(TileEdge edge, bool live)
    {
        var slot = _edges[(int)edge];
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != live)
            slot.ActiveSelf.Value = live;
    }

    public bool EdgeLive(TileEdge edge) => _edges[(int)edge] is { IsDestroyed: false } slot && slot.ActiveSelf.Value;

    public Slot? EdgeSlot(TileEdge edge) => _edges[(int)edge];

    // canvas space, y up. the window grows right and down
    private float2 GripTarget(in UIInteractionContext context)
    {
        var delta = context.LocalPoint - _gripPoint;
        return new float2(_gripStart.x + delta.x, _gripStart.y - delta.y);
    }

    internal void Attach(DashboardScreen screen)
    {
        Screen = screen;
        if (_body != null)
            PlaceBody(_body, screen, BarHeight);
        if (_close != null)
            ListingStyle.SetInteractable(_close.Button, true);
    }

    internal void SetPosition(in float2 position)
    {
        _position = position;
        ApplyLayer();
    }

    internal void PreviewSize(float2 position, float2 size)
    {
        if (_resizeOutline == null || _resizeOutline.IsDestroyed)
        {
            var top = new float2(0f, 1f);
            var slot = SettingsUI.Child(Slot, "Resize outline", top, top, float2.Zero, float2.Zero);
            _resizeOutline = slot.GetComponent<RectTransform>()!;
            slot.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
            var frame = slot.AttachComponent<RoundedPanel>();
            frame.Color.Value = DashTheme.Accent.WithAlpha(0.08f);
            frame.CornerRadius.Value = Corner;
            frame.OutlineThickness.Value = 3f;
            frame.OutlineColor.Value = DashTheme.Accent;
        }
        var origin = new float2(position.x - _position.x, _position.y - position.y);
        SettingsUI.SetOffsets(_resizeOutline, origin - new float2(0, size.y), origin + new float2(size.x, 0));
        if (!_resizeOutline.Slot.ActiveSelf.Value)
            _resizeOutline.Slot.ActiveSelf.Value = true;
    }

    private void HideOutline()
    {
        if (_resizeOutline is { IsDestroyed: false } outline && outline.Slot.ActiveSelf.Value)
            outline.Slot.ActiveSelf.Value = false;
    }

    internal void SetSize(in float2 size)
    {
        HideOutline();
        _size = size;
        if (_rect == null || _rect.IsDestroyed)
            return;
        SettingsUI.SetOffsets(_rect, new float2(0f, -size.y), new float2(size.x, 0f));
        if (_scale != 1f)
            ApplyLayer();
    }

    // window middle in canvas units from the canvas centre, y up, before offset. the drawn sheet scales about it
    private float2 Pivot()
    {
        var canvas = _dash?.Size.Value ?? float2.Zero;
        return new float2(-canvas.x * 0.5f + _size.x * 0.5f, canvas.y * 0.5f - _size.y * 0.5f);
    }

    // drawn middle at rest, same units
    public float2 DrawnCenter => Pivot() + new float2(_position.x, -_position.y);

    private void ApplyLayer()
    {
        if (_layer == null || _layer.IsDestroyed)
            return;
        var offset = new float2(_position.x, -_position.y) + _shift;
        if (_layer.Offset.Value != offset)
            _layer.Offset.Value = offset;
        if (_layer.Scale.Value != _scale)
            _layer.Scale.Value = _scale;
        if (_scale != 1f)
        {
            var pivot = Pivot();
            if (_layer.Pivot.Value != pivot)
                _layer.Pivot.Value = pivot;
        }
    }

    // MOTION: only the drawn sheet moves, layer scale plus a slide, the rect and hit area stay put
    // done runs when the motion ends unless a newer one replaced it

    public bool Moving => _motionStart >= 0;

    internal void Animate(float fromScale, in float2 fromShift, float toScale, in float2 toShift, float seconds, Action? done)
    {
        _fromScale = fromScale;
        _toScale = toScale;
        _fromShift = fromShift;
        _toShift = toShift;
        _motionSeconds = seconds;
        _motionDone = done;
        _motionStart = World?.Time.TotalTime ?? 0.0;
        _scale = fromScale;
        _shift = fromShift;
        ApplyLayer();
    }

    internal void CancelMotion()
    {
        _motionStart = -1;
        _motionDone = null;
        _scale = 1f;
        _shift = float2.Zero;
        ApplyLayer();
    }

    internal void RetargetMotion(in float2 shift)
    {
        if (Moving)
            _toShift = shift;
    }

    // ends it where it stopped. a window just hidden still draws until the canvas drops its chunks a frame or two
    // later, sent back to rest first it flashed full size after every minimise - xlinka
    internal void StopMotion()
    {
        _motionStart = -1;
        _motionDone = null;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_holdStart >= 0 && World != null && World.Time.TotalTime - _holdStart >= HoldSeconds)
        {
            _holdStart = -1;
            _swallowClick = true;
            _dash?.SnapPicker?.Open(this);
        }
        if (_motionStart < 0 || World == null)
            return;
        float t = _motionSeconds <= 0f ? 1f : (float)((World.Time.TotalTime - _motionStart) / _motionSeconds);
        if (t >= 1f)
        {
            _scale = _toScale;
            _shift = _toShift;
            _motionStart = -1;
            ApplyLayer();
            var done = _motionDone;
            _motionDone = null;
            done?.Invoke();
            return;
        }
        float eased = 1f - (1f - t) * (1f - t) * (1f - t);
        _scale = _fromScale + (_toScale - _fromScale) * eased;
        _shift = _fromShift + (_toShift - _fromShift) * eased;
        ApplyLayer();
    }

    // OrderOffset = tree order for the hit scan where last match wins, lift = draw depth
    // both only written on change, a reorder relayouts the host
    internal void SetStack(long order, float lift, bool focused)
    {
        if (Slot.OrderOffset.Value != order)
            Slot.OrderOffset.Value = order;
        if (_layer != null && !_layer.IsDestroyed && _layer.Lift.Value != lift)
            _layer.Lift.Value = lift;
        IsFocused = focused;
        ApplyFocus(focused);
    }

    private void ApplyFocus(bool focused)
    {
        if (_focusKnown && _focusedShown == focused)
            return;
        _focusKnown = true;
        _focusedShown = focused;
        if (_backing != null && !_backing.IsDestroyed)
            SettingsUI.SetPaint(_backing, DashTheme.Panel, focused ? FocusEdge : DashTheme.OutlineStrong, focused ? 1.5f : DashTheme.OutlineWidth);
        if (_title != null && !_title.IsDestroyed)
        {
            var ink = focused ? DashTheme.Text : DashTheme.TextDim;
            if (!_title.Color.Value.Equals(ink))
                _title.Color.Value = ink;
        }
    }

    internal void SetShown(bool shown)
    {
        if (!shown)
            HideOutline();
        if (Slot.ActiveSelf.Value != shown)
            Slot.ActiveSelf.Value = shown;
    }

    internal void SetFilledGlyph(bool filled)
    {
        if (_fill?.Glyph is { IsDestroyed: false } glyph && _dash != null)
        {
            var target = _dash.IconProvider(filled ? "restore" : "maximize");
            if (!ReferenceEquals(glyph.Texture.Target, target))
                glyph.Texture.Target = target;
        }
        if (_fill?.Button is { IsDestroyed: false } button)
        {
            string tip = (filled ? RestoreTip : FillTip).Resolve();
            if (button.Tip.Value != tip)
                button.Tip.Value = tip;
        }
    }

    // a page with its own way back takes the close off the bar while it shows, nothing moves along the bar
    internal void SetCloseShown(bool shown)
    {
        if (_close?.Button is { IsDestroyed: false } button && button.Slot.ActiveSelf.Value != shown)
            button.Slot.ActiveSelf.Value = shown;
    }

    internal void SetPopAvailable(bool available)
    {
        if (_pop == null)
            return;
        if (_pop.Button.Interactable.Value == available)
            return;
        PaintControl(_pop, available, DashTheme.AccentSoft, DashTheme.Accent);
    }
}
