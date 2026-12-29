// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DesktopNotices : Component
{
    public const float CanvasWidth = 400f;
    public const float CanvasHeight = 640f;
    private const float CanvasScale = 0.001f;
    private const float CaptureDistance = 1f;
    private const int Supersample = 2;
    // keep the capture clear of the dash and chat rigs - xlinka
    private static readonly float3 RigWorldPosition = new float3(0f, 1300f, 0f);

    private const float Pad = 16f;
    private const float Gap = 10f;
    private const float Radius = 14f;
    private const float StripeWidth = 6f;
    private const float StripeLit = 10f;
    private const float TitleHeight = 24f;
    private const float LineHeight = 20f;
    private const float PillHeight = 30f;
    private const float PillGap = 8f;
    private const float PillPad = 16f;
    private const int LineChars = 46;
    private const float Linger = 6f;
    private const float FadeTime = 0.4f;
    private const float Ease = 0.12f;

    private static readonly color PanelColor = DashTheme.Panel.WithAlpha(0.95f);
    private static readonly color PanelLit = DashTheme.SurfaceHover.WithAlpha(0.97f);
    private static readonly color Pink = DashTheme.IconPink;

    public static DesktopNotices? LocalInstance { get; private set; }

    public readonly AssetRef<TextureAsset> Capture;

    private sealed class Card
    {
        public string Title = string.Empty;
        public string Text = string.Empty;
        public Action? Open;
        public FavouriteNotice.Pill? Pill;
        public FavouriteNotice.Pill? Other;
        public float Age;
        public bool Used;
        public float Height;
        public float Lit;
        public float PillLit;
        public float OtherLit;
        public float Alpha = -1f;
        public float StripeShown = -1f;
        public Rect Area;
        public Rect PillArea;
        public Rect OtherArea;
        public Slot Slot = null!;
        public RectTransform Rect = null!;
        public RoundedPanel Panel = null!;
        public RoundedPanel Stripe = null!;
        public RectTransform StripeRect = null!;
        public Text TitleText = null!;
        public Text BodyText = null!;
        public RoundedPanel? PillPanel;
        public Text? PillText;
        public RoundedPanel? OtherPanel;
        public Text? OtherText;
    }

    private enum Part
    {
        Card,
        Pill,
        Other,
    }

    private readonly List<Card> _cards = new();
    private Slot? _rig;
    private Slot? _canvasSlot;
    private Canvas? _canvas;
    private RenderTextureProvider? _capture;
    private FontProvider? _font;
    private FontProvider? _strong;
    private bool _built;
    private bool _dirty = true;
    private EngineSettings.ScreenCorner _laidCorner;
    private bool _wasShown;
    private RenderTexture? _appliedAsset;
    private bool _appliedRender;
    private int _lastFontGeneration = -1;

    private float2 _screenMin;
    private float2 _screenSize;
    private float2 _pointerAt;
    private bool _pointerLoose;
    private bool _holdsCursor;

    private int _pointerId = -1;
    private bool _pointerKnown;
    private bool _pointerDown;
    private Card? _hover;
    private Part _hoverPart;

    private bool _dockShown;
    private float2 _dockMin;
    private float2 _dockMax;

    public DesktopNotices()
    {
        Capture = new AssetRef<TextureAsset>(this);
    }

    public RenderTextureProvider? RenderTextureSource => _capture;
    public float2 CanvasSize => new float2(CanvasWidth, CanvasHeight);
    public bool IsShown { get; private set; }
    public int Count => _cards.Count;
    public float StackHeight { get; private set; }

    public bool TakesPointer
    {
        get
        {
            var input = Engine.Current?.InputInterface;
            return _built && IsShown && _screenSize.x > 0f && _screenSize.y > 0f && input != null && !input.IsVRActive
                && (input.CursorFree || input.IsDashboardOpen) && input.DesktopCursorRayValid && input.DesktopCameraPoseValid;
        }
    }

    internal static void Post(string title, string text, Action? open, FavouriteNotice.Pill? pill, float age = 0f,
        FavouriteNotice.Pill? other = null)
    {
        var userspace = Engine.Current?.WorldManager?.UserspaceWorld;
        if (userspace == null || userspace.IsDestroyed)
            return;
        userspace.RunSynchronously(() => Ensure(userspace)?.Add(title, text, open, pill, age, other));
    }

    private static DesktopNotices? Ensure(World userspace)
    {
        if (LocalInstance is { IsDestroyed: false } live)
            return live;
        var root = Templates.Userspace.LocalRoot ?? userspace.RootSlot;
        if (root == null || root.IsDestroyed)
            return null;
        var slot = root.FindChild("Desktop Notices", false) ?? root.AddSlot("Desktop Notices");
        slot.Persistent.Value = false;
        return slot.GetComponent<DesktopNotices>() ?? slot.AttachComponent<DesktopNotices>();
    }

    public override void OnAwake()
    {
        base.OnAwake();
        LocalInstance = this;
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(LocalInstance, this))
            LocalInstance = null;
        HoldCursor(false);
        base.OnDestroy();
    }

    private void Add(string title, string text, Action? open, FavouriteNotice.Pill? pill, float age, FavouriteNotice.Pill? other)
    {
        Build();
        if (_canvasSlot == null)
            return;
        var card = new Card { Title = title, Text = text, Open = open, Pill = pill, Other = pill != null ? other : null, Age = MathF.Min(age, Linger) };
        BuildCard(card);
        _cards.Add(card);
        _dirty = true;
    }

    public void SetScreenRect(float left, float top, float width, float height)
    {
        _screenMin = new float2(left, top);
        _screenSize = new float2(width, height);
    }

    public void SetPointer(float x, float y, bool loose)
    {
        _pointerAt = new float2(x, y);
        _pointerLoose = loose;
    }

    public bool TryDockRect(out float2 min, out float2 max)
    {
        min = _dockMin;
        max = _dockMax;
        return _dockShown;
    }


    internal bool TryCanvasPoint(in float3 direction, out float2 point)
    {
        point = default;
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.DesktopCameraPoseValid || !ToScreen(input, input.DesktopCameraRotation.Inverse * direction, out var screen))
            return false;
        return TryScreenToCanvas(screen, out point);
    }

    private bool TryScreenToCanvas(in float2 screen, out float2 point)
    {
        point = default;
        if (!(_screenSize.x > 0f) || !(_screenSize.y > 0f))
            return false;
        float across = (screen.x - _screenMin.x) / _screenSize.x;
        float down = (screen.y - _screenMin.y) / _screenSize.y;
        if (!float.IsFinite(across) || !float.IsFinite(down))
            return false;
        point = new float2((across - 0.5f) * CanvasWidth, (0.5f - down) * CanvasHeight);
        return true;
    }

    private static bool ToScreen(InputInterface input, in float3 local, out float2 screen)
    {
        screen = default;
        if (!(local.z < -1e-5f))
            return false;
        float tanY = MathF.Tan(input.DesktopCameraFovY * (MathF.PI / 180f) * 0.5f);
        float tanX = tanY * input.DesktopViewportAspect;
        if (!(tanY > 0f) || !(tanX > 0f))
            return false;
        float x = local.x / -local.z / tanX;
        float y = local.y / -local.z / tanY;
        screen = new float2((x + 1f) * 0.5f, (1f - y) * 0.5f);
        return float.IsFinite(screen.x) && float.IsFinite(screen.y);
    }

    internal bool Hits(in float2 point) => CardAt(point, out _) != null;

    private Card? CardAt(in float2 point, out Part part)
    {
        part = Part.Card;
        for (int i = _cards.Count - 1; i >= 0; i--)
        {
            var card = _cards[i];
            if (card.Used || (card.Open == null && card.Pill == null) || !card.Slot.ActiveSelf.Value || !card.Area.Contains(point))
                continue;
            part = card.Pill != null && card.PillArea.Contains(point) ? Part.Pill
                : card.Other != null && card.OtherArea.Contains(point) ? Part.Other : Part.Card;
            return card;
        }
        return null;
    }

    internal void Point(int pointerId, in float2 point, bool pressed)
    {
        if (pointerId != _pointerId)
        {
            _pointerId = pointerId;
            _pointerKnown = false;
        }
        var card = CardAt(point, out var part);
        if (pressed && !_pointerDown && _pointerKnown && card != null)
            Press(card, part);
        _pointerDown = pressed;
        _pointerKnown = true;
        _hover = card;
        _hoverPart = part;
    }

    internal void ClearPoint(int pointerId)
    {
        if (pointerId < 0 || pointerId != _pointerId)
            return;
        _pointerId = -1;
        _pointerKnown = false;
        _pointerDown = false;
        _hover = null;
        _hoverPart = Part.Card;
    }

    private void Press(Card card, Part part)
    {
        var run = part switch
        {
            Part.Pill => card.Pill?.Press,
            Part.Other => card.Other?.Press,
            _ => card.Open,
        };
        if (run == null)
            return;
        card.Used = true;
        card.Age = MathF.Max(card.Age, Linger);
        _hover = null;
        try
        {
            run();
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"Notice: the click threw: {ex.Message}");
        }
    }

    private void HoldCursor(bool hold)
    {
        if (hold == _holdsCursor)
            return;
        _holdsCursor = hold;
        Engine.Current?.InputInterface?.SetCursorFree(this, hold);
    }


    private void Build()
    {
        if (_built || Slot == null || Slot.IsDestroyed)
            return;
        _built = true;

        var fonts = Slot.AddSlot("Fonts");
        _font = fonts.AttachComponent<FontProvider>();
        _font.URL.Value = DashTheme.FontRegular;
        _font.FallbackURLs.Add(DashTheme.FontMono);
        _strong = fonts.AttachComponent<FontProvider>();
        _strong.URL.Value = DashTheme.FontSemibold;
        _strong.FallbackURLs.Add(DashTheme.FontRegular);

        _rig = Slot.AddSlot("NoticeRenderRig");
        _rig.Persistent.Value = false;
        _rig.GlobalPosition = RigWorldPosition;
        _rig.GlobalRotation = floatQ.Identity;
        _rig.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.HiddenLayer;
        _rig.ActiveSelf.Value = false;

        _canvasSlot = _rig.AddSlot("NoticeCanvas");
        _canvasSlot.LocalScale.Value = float3.One * CanvasScale;
        var rootRect = _canvasSlot.AttachComponent<RectTransform>();
        rootRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rootRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rootRect.OffsetMin.Value = new float2(CanvasWidth * -0.5f, CanvasHeight * -0.5f);
        rootRect.OffsetMax.Value = new float2(CanvasWidth * 0.5f, CanvasHeight * 0.5f);
        _canvas = _canvasSlot.AttachComponent<Canvas>();
        _canvas.FollowTextScale = false;

        Slot.AddSlot("Pointer").AttachComponent<DesktopNoticePortal>();

        _capture = _rig.AttachComponent<RenderTextureProvider>();
        _capture.Size.Value = new int2((int)CanvasWidth * Supersample, (int)CanvasHeight * Supersample);
        _capture.ClearColor.Value = color.Transparent;
        _capture.CullMask.Value = RenderLayerOverride.HiddenLayer;
        _capture.OrthographicSize.Value = CanvasHeight * CanvasScale;
        _capture.CameraPosition.Value = RigWorldPosition + new float3(0f, 0f, CaptureDistance);
        _capture.CameraRotation.Value = floatQ.Identity;
        Capture.Target = _capture;
    }

    private void BuildCard(Card card)
    {
        var lines = FavouriteNotice.Wrap(card.Text, LineChars);
        float pillRow = card.Pill != null ? PillGap + PillHeight : 0f;
        card.Height = Pad * 2f + TitleHeight + lines.Count * LineHeight + pillRow;
        float left = Pad + StripeWidth + 8f;

        var slot = _canvasSlot!.AddSlot("Notice");
        card.Slot = slot;
        card.Rect = slot.AttachComponent<RectTransform>();
        slot.AttachComponent<DrawBatchRoot>();
        card.Panel = SettingsUI.Panel(slot, PanelColor, DashTheme.OutlineStrong, Radius);

        var stripe = SettingsUI.Child(slot, "Stripe", float2.Zero, new float2(0f, 1f), new float2(Pad * 0.5f, Radius), new float2(Pad * 0.5f + StripeWidth, -Radius));
        card.StripeRect = SettingsUI.Rect(stripe);
        card.Stripe = SettingsUI.Panel(stripe, Pink, color.Transparent, StripeWidth * 0.5f);

        card.TitleText = SettingsUI.Label(slot, "Title", _strong, DashTheme.FontHeading, Pink, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(left, -Pad - TitleHeight), new float2(-Pad, -Pad));
        card.TitleText.Content.Value = card.Title;
        card.TitleText.HitTarget.Value = false;

        var body = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0)
                body.Append('\n');
            body.Append(lines[i]);
        }
        float bodyTop = -Pad - TitleHeight;
        card.BodyText = SettingsUI.Label(slot, "Body", _font, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(left, bodyTop - lines.Count * LineHeight), new float2(-Pad, bodyTop));
        card.BodyText.VerticalAlignment.Value = TextVerticalAlignment.Top;
        card.BodyText.Ellipsis.Value = false;
        card.BodyText.Content.Value = body.ToString();
        card.BodyText.HitTarget.Value = false;

        if (card.Pill is not { } pill)
            return;
        float right = Pad;
        (card.PillPanel, card.PillText, card.PillArea) = BuildPill(slot, "Pill", pill, ref right);
        right += PillGap;
        if (card.Other is { } other)
            (card.OtherPanel, card.OtherText, card.OtherArea) = BuildPill(slot, "OtherPill", other, ref right);
    }

    // right = width already taken from the cards right edge, grows by this pill
    private (RoundedPanel, Text, Rect) BuildPill(Slot card, string name, in FavouriteNotice.Pill pill, ref float right)
    {
        float width = System.Math.Clamp(FavouriteNotice.Ems(pill.Label) * DashTheme.FontBody + PillPad * 2f, 72f, 200f);
        var face = SettingsUI.Child(card, name, new float2(1f, 0f), new float2(1f, 0f), new float2(-right - width, Pad), new float2(-right, Pad + PillHeight));
        var panel = SettingsUI.Panel(face, pill.Fill, color.Transparent, PillHeight * 0.5f);
        var text = SettingsUI.FillLabel(face, "Label", _strong, DashTheme.FontBody, pill.Ink);
        text.Content.Value = pill.Label;
        text.HitTarget.Value = false;
        right += width;
        return (panel, text, new Rect(CanvasWidth * 0.5f - right, 0f, width, PillHeight));
    }

    private void Layout()
    {
        var corner = EngineSettings.NoticeCorner;
        bool top = corner is EngineSettings.ScreenCorner.TopRight or EngineSettings.ScreenCorner.TopLeft;
        float along = 0f;
        for (int i = _cards.Count - 1; i >= 0; i--)
        {
            var card = _cards[i];
            bool fits = along + card.Height <= CanvasHeight;
            if (card.Slot.ActiveSelf.Value != fits)
                card.Slot.ActiveSelf.Value = fits;
            if (!fits)
                continue;
            if (top)
            {
                SettingsUI.SetAnchors(card.Rect, new float2(0f, 1f), new float2(1f, 1f));
                SettingsUI.SetOffsets(card.Rect, new float2(0f, -along - card.Height), new float2(0f, -along));
                card.Area = new Rect(-CanvasWidth * 0.5f, CanvasHeight * 0.5f - along - card.Height, CanvasWidth, card.Height);
            }
            else
            {
                SettingsUI.SetAnchors(card.Rect, float2.Zero, new float2(1f, 0f));
                SettingsUI.SetOffsets(card.Rect, new float2(0f, along), new float2(0f, along + card.Height));
                card.Area = new Rect(-CanvasWidth * 0.5f, -CanvasHeight * 0.5f + along, CanvasWidth, card.Height);
            }
            if (card.Pill != null)
                card.PillArea = new Rect(card.PillArea.x, card.Area.y + Pad, card.PillArea.width, PillHeight);
            if (card.Other != null)
                card.OtherArea = new Rect(card.OtherArea.x, card.Area.y + Pad, card.OtherArea.width, PillHeight);
            along += card.Height + Gap;
        }
        StackHeight = _cards.Count == 0 ? 0f : MathF.Min(CanvasHeight, MathF.Max(0f, along - Gap));
        _laidCorner = corner;
        _dirty = false;
        _canvas?.MarkDirty();
    }


    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_built || World == null)
            return;
        var input = Engine.Current?.InputInterface;
        if (input == null)
            return;

        if (input.IsVRActive)
        {
            HandToWorld();
            HoldCursor(false);
            ClearPoint(_pointerId);
            ApplyShown(false);
            return;
        }

        Age(delta);
        if (_dirty || _laidCorner != EngineSettings.NoticeCorner)
            Layout();
        Paint(delta);
        UpdateDock(input);

        bool released = !input.IsDashboardOpen && !UserInputState.FocusedMouseCaptureRequested;
        bool over = released && _pointerLoose && _cards.Count > 0 && TryScreenToCanvas(_pointerAt, out var at) && Hits(at);
        HoldCursor(over);
        if (_hover != null && !TakesPointer)
            ClearPoint(_pointerId);

        ApplyShown(_cards.Count > 0);
        if (IsShown)
            PumpCapture();
    }

    private void Age(float delta)
    {
        for (int i = _cards.Count - 1; i >= 0; i--)
        {
            var card = _cards[i];
            if (!card.Used && ReferenceEquals(card, _hover))
                card.Age = MathF.Min(card.Age, Linger);
            else
                card.Age += delta;
            if (card.Age < Linger + FadeTime)
                continue;
            if (ReferenceEquals(card, _hover))
                _hover = null;
            card.Slot.Destroy();
            _cards.RemoveAt(i);
            _dirty = true;
        }
    }

    private void Paint(float delta)
    {
        float step = delta / Ease;
        foreach (var card in _cards)
        {
            if (!card.Slot.ActiveSelf.Value)
                continue;
            float alpha = card.Age <= Linger ? 1f : MathF.Max(0f, 1f - (card.Age - Linger) / FadeTime);
            bool onCard = !card.Used && ReferenceEquals(card, _hover);
            float lit = Toward(card.Lit, onCard && _hoverPart == Part.Card && card.Open != null ? 1f : 0f, step);
            float pillLit = Toward(card.PillLit, onCard && _hoverPart == Part.Pill ? 1f : 0f, step);
            float otherLit = Toward(card.OtherLit, onCard && _hoverPart == Part.Other ? 1f : 0f, step);
            if (alpha == card.Alpha && lit == card.Lit && pillLit == card.PillLit && otherLit == card.OtherLit)
                continue;
            card.Alpha = alpha;
            card.Lit = lit;
            card.PillLit = pillLit;
            card.OtherLit = otherLit;
            var fill = color.Lerp(PanelColor, PanelLit, lit);
            SettingsUI.SetPaint(card.Panel, Fade(fill, alpha), Fade(DashTheme.OutlineStrong, alpha));
            SettingsUI.SetFill(card.Stripe, Fade(Pink, alpha));
            float width = StripeWidth + (StripeLit - StripeWidth) * lit;
            if (width != card.StripeShown)
            {
                card.StripeShown = width;
                SettingsUI.SetOffsets(card.StripeRect, new float2(Pad * 0.5f, Radius), new float2(Pad * 0.5f + width, -Radius));
                card.Stripe.CornerRadius.Value = width * 0.5f;
            }
            Ink(card.TitleText, Fade(Pink, alpha));
            Ink(card.BodyText, Fade(DashTheme.Text, alpha));
            if (card.Pill is { } pill && card.PillPanel != null && card.PillText != null)
            {
                SettingsUI.SetFill(card.PillPanel, Fade(color.Lerp(pill.Fill, pill.HoverFill, pillLit), alpha));
                Ink(card.PillText, Fade(pill.Ink, alpha));
            }
            if (card.Other is { } other && card.OtherPanel != null && card.OtherText != null)
            {
                SettingsUI.SetFill(card.OtherPanel, Fade(color.Lerp(other.Fill, other.HoverFill, otherLit), alpha));
                Ink(card.OtherText, Fade(other.Ink, alpha));
            }
        }
    }

    private static color Fade(in color tint, float alpha) => tint.WithAlpha(tint.a * alpha);

    private static void Ink(Text text, in color tint)
    {
        if (!text.Color.Value.Equals(tint))
            text.Color.Value = tint;
    }

    private static float Toward(float from, float to, float step)
        => from < to ? MathF.Min(to, from + step) : MathF.Max(to, from - step);

    private void HandToWorld()
    {
        if (_cards.Count == 0)
            return;
        var focus = Engine.Current?.WorldManager?.FocusedWorld;
        foreach (var card in _cards)
        {
            if (!card.Used && focus != null && !focus.IsDestroyed && !focus.IsUserspace)
            {
                string title = card.Title, text = card.Text;
                var open = card.Open;
                var pill = card.Pill;
                var other = card.Other;
                float age = card.Age;
                focus.RunSynchronously(() => FavouriteNotice.ShowLocal(focus, null, title, text, open, pill, age, other));
            }
            card.Slot.Destroy();
        }
        _cards.Clear();
        _hover = null;
        _dirty = true;
    }

    private void UpdateDock(InputInterface input)
    {
        _dockShown = false;
        var udash = UserspaceDashboard.LocalInstance;
        var dash = udash?.Dashboard;
        var dock = dash?.Dock;
        if (!input.IsDashboardOpen || udash == null || dash == null || dock == null || !input.DesktopCameraPoseValid)
            return;
        var bounds = dock.Bounds;
        if (!(bounds.width > 0f) || !(bounds.height > 0f))
            return;
        var min = new float2(float.MaxValue, float.MaxValue);
        var max = new float2(float.MinValue, float.MinValue);
        Span<float2> corners = stackalloc float2[4];
        corners[0] = new float2(bounds.x, bounds.y);
        corners[1] = new float2(bounds.xMax, bounds.y);
        corners[2] = new float2(bounds.x, bounds.yMax);
        corners[3] = new float2(bounds.xMax, bounds.yMax);
        var toCamera = input.DesktopCameraRotation.Inverse;
        foreach (var corner in corners)
        {
            if (!udash.TryCanvasToSurface(dash.CanvasPoint(corner), out var at, out _, out _)
                || !ToScreen(input, toCamera * (at - input.DesktopCameraPosition), out var screen))
                return;
            min = new float2(MathF.Min(min.x, screen.x), MathF.Min(min.y, screen.y));
            max = new float2(MathF.Max(max.x, screen.x), MathF.Max(max.y, screen.y));
        }
        _dockMin = min;
        _dockMax = max;
        _dockShown = true;
    }


    private void ApplyShown(bool shown)
    {
        IsShown = shown;
        if (_rig != null && !_rig.IsDestroyed && _rig.ActiveSelf.Value != shown)
            _rig.ActiveSelf.Value = shown;
        if (shown && !_wasShown)
            _canvas?.MarkDirty();
        _wasShown = shown;

        // the asset can arrive after the show edge - xlinka
        var asset = _capture?.Asset;
        if (asset == null || (ReferenceEquals(asset, _appliedAsset) && _appliedRender == shown))
            return;
        _appliedAsset = asset;
        _appliedRender = shown;
        asset.SetRenderEnabled(shown);
        if (shown)
            asset.RequestRender();
    }

    private void PumpCapture()
    {
        var canvas = _canvas;
        var asset = _capture?.Asset;
        if (canvas == null || asset == null)
            return;
        if (canvas.ConsumeRenderRequested())
            asset.RequestRender();
        int generation = (_font?.Asset?.CacheGeneration ?? -1) + (_strong?.Asset?.CacheGeneration ?? -1) * 7919;
        if (generation != _lastFontGeneration && !canvas.IsRebuildInProgress)
        {
            _lastFontGeneration = generation;
            asset.RequestRender();
        }
    }
}
