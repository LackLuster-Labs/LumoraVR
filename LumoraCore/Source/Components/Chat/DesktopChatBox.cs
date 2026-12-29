// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Chat;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DesktopChatBox : Component, IKeepsTextFocus
{
    // canvas in pixels at a 1080-line window, the platform scales it with the window
    public const float CanvasWidth = 460f;
    public const float CanvasHeight = 300f;
    private const float CanvasScale = 0.001f;
    private const float CaptureDistance = 1f;
    private const int Supersample = 2;
    // far from the dash rig so neither capture sees the other
    private static readonly float3 RigWorldPosition = new float3(0f, 1100f, 0f);

    private const float Inset = 10f;
    private const float FieldHeight = 72f;
    private const float FieldGap = 8f;
    private const float RowSpacing = 4f;
    private const float RowPadX = 10f;
    private const float RowPadY = 5f;
    private const float FontSize = DashTheme.FontBody;
    private const int CollapsedRows = 4;
    private const int ScrollStep = 3;
    private const float FeedHeight = CanvasHeight - Inset * 2f - FieldHeight - FieldGap;
    private const float RowTextWidth = CanvasWidth - Inset * 2f - RowPadX * 2f;

    // shut, a new line keeps the box up ShowSeconds then fades over FadeSeconds
    private const float ShowSeconds = 9f;
    private const float FadeSeconds = 1.5f;

    private const float TypingIdleSeconds = 8f;

    // names take presses where drawn plus this much past the end
    private const float NameSlack = 3f;
    private const float TipHeight = 24f;
    private const float TipPadX = 9f;
    private const float TipGap = 2f;
    // ray start in front of the canvas, metres at the rig
    private const float PointerReach = 0.5f;
    private const UIInteractionSource PointerSource = UIInteractionSource.Desktop;

    private static readonly color RowFill = DashTheme.GlassCard;
    private static readonly color OwnRowFill = new color(DashTheme.Accent.r, DashTheme.Accent.g, DashTheme.Accent.b, 0.26f);
    private static readonly color WorldRowFill = new color(WorldChat.WorldInk.r, WorldChat.WorldInk.g, WorldChat.WorldInk.b, 0.2f);

    public static DesktopChatBox? LocalInstance { get; private set; }

    // holds the capture so it gets made at all, a provider only makes its asset while something refers to it
    // and the window composite reads the texture straight off the provider not through a material
    public readonly AssetRef<TextureAsset> Capture;

    private Slot? _rig;
    private Slot? _canvasSlot;
    private Canvas? _canvas;
    private RenderTextureProvider? _capture;
    private FontProvider? _font;
    private Slot? _glass;
    private Slot? _rowsSlot;
    private Slot? _fieldSlot;
    private TextInput? _input;
    private Text? _hint;
    private Slot? _tipSlot;
    private RectTransform? _tipRect;
    private Text? _tipText;
    private bool _built;

    private sealed class Row
    {
        public Slot Slot = null!;
        public LayoutElement Element = null!;
        public RoundedPanel Panel = null!;
        public Text Text = null!;
        public RectTransform NameRect = null!;
        public Text Name = null!;
        public ProfileLink Link = null!;
    }

    private readonly List<Row> _rows = new();
    private readonly List<WorldChatLine> _visibleLines = new();
    private readonly List<float> _visibleHeights = new();
    private readonly TextShaper _shaper = new();
    private readonly StringBuilder _builder = new(256);

    private World? _world;
    private WorldChat? _chat;
    private int _shownVersion = -1;
    private int _shownScroll = -1;
    private bool _shownOpen;
    private int _shownFontGeneration = -1;
    private int _lastFontGeneration = -1;
    private WorldChatLine? _newest;

    private bool _open;
    private bool _focusPending;
    private bool _closing;
    private int _scrollBack;
    private double _lastActivity = double.NegativeInfinity;
    private string _lastDraft = string.Empty;
    private double _lastKeyAt;
    private bool _typingSent;
    private bool _wasShown;
    private RenderTexture? _appliedAsset;
    private bool _appliedRender;

    private bool _freesCursor;
    private bool _holdsPointer;
    private UserInputState? _heldState;
    private int _pointerId = -1;
    private float _wheel;

    // where the platform drew the box, as window fractions, top left first
    private float2 _screenMin;
    private float2 _screenSize;

    private ProfileLink? _tipFor;
    private double _tipSince;
    private bool _tipDismissed;

    public DesktopChatBox()
    {
        Capture = new AssetRef<TextureAsset>(this);
    }

    public RenderTextureProvider? RenderTextureSource => _capture;
    public float2 CanvasSize => new float2(CanvasWidth, CanvasHeight);
    public bool IsOpen => _open;
    public bool IsShown { get; private set; }
    public float Opacity { get; private set; }
    public TextInput? Input => _input;
    public WorldChat? Chat => _chat;

    public IReadOnlyList<WorldChatLine> VisibleLines => _visibleLines;

    public bool HoldsPointer => _holdsPointer;
    public bool TakesPointer
    {
        get
        {
            var input = Engine.Current?.InputInterface;
            return _built && _open && IsShown && _screenSize.x > 0f && _screenSize.y > 0f && input != null
                && !input.IsVRActive && !input.IsDashboardOpen && input.CursorFree && input.DesktopCursorRayValid
                && input.DesktopCameraPoseValid;
        }
    }

    // tip showing over the history, null when none
    public string? ShownTip => _tipSlot != null && _tipSlot.ActiveSelf.Value ? _tipText?.Content.Value : null;

    public override void OnStart()
    {
        base.OnStart();
        LocalInstance = this;
        Build();
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(LocalInstance, this))
            LocalInstance = null;
        if (_typingSent)
            _chat?.SetTyping(false);
        HoldPointer(false);
        base.OnDestroy();
    }

    public void Open()
    {
        if (_open || !_built)
            return;
        _open = true;
        _focusPending = true;
        _scrollBack = 0;
        _lastActivity = World.Time.TotalTime;
        _freesCursor = Engine.Current?.InputInterface?.Actions?.HintDevice != InputDeviceKind.Gamepad;
    }

    // text waiting in the field for the next open, open or shut, nothing sends. userspace thread
    public void SetDraft(string? text)
    {
        if (_input == null || _input.IsDestroyed)
            return;
        string draft = ChatText.Clean(text);
        if (!string.Equals(_input.Text.Value, draft, StringComparison.Ordinal))
            _input.Text.Value = draft;
    }

    // box placement on the window as fractions of width and height from the top left
    public void SetScreenRect(float left, float top, float width, float height)
    {
        _screenMin = new float2(left, top);
        _screenSize = new float2(width, height);
    }

    public void Close()
    {
        HoldPointer(false);
        if (!_open)
            return;
        _open = false;
        _focusPending = false;
        _scrollBack = 0;
        if (_input != null && _input.IsFocused)
        {
            _closing = true;
            try
            {
                _input.Unfocus();
            }
            finally
            {
                _closing = false;
            }
        }
        ClearPoint(_pointerId);
        HideTip();
        _lastActivity = World.Time.TotalTime;
    }

    // THE MOUSE

    // open = cursor goes loose and the view stops following the mouse, like the context menu
    // held on the input state it was taken on so a world switch while open releases the right one
    private void HoldPointer(bool hold)
    {
        if (hold == _holdsPointer)
            return;
        _holdsPointer = hold;
        var input = Engine.Current?.InputInterface;
        if (hold)
        {
            input?.SetCursorFree(this, true);
            var state = _world?.LocalUser?.Root?.Slot?.GetComponent<UserInputState>() ?? UserInputState.ForFocusedLocalUser;
            _heldState = state;
            if (state == null)
                return;
            // the views own hold not the third-person look flag, a camera switch while the box is open mustnt leave
            // either stuck. view only in every camera, the feet keep walking -xlinka
            state.SetViewHeld(this, true);
            return;
        }

        input?.SetCursorFree(this, false);
        var held = _heldState;
        _heldState = null;
        if (held is { IsDestroyed: false })
            held.SetViewHeld(this, false);
    }

    // canvas point, centre at zero, y up
    internal bool TryCanvasPoint(in float3 direction, out float2 point, out bool inside)
    {
        point = default;
        inside = false;
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.DesktopCameraPoseValid || !(_screenSize.x > 0f) || !(_screenSize.y > 0f))
            return false;
        var local = input.DesktopCameraRotation.Inverse * direction;
        if (!(local.z < -1e-5f))
            return false;
        float tanY = System.MathF.Tan(input.DesktopCameraFovY * (System.MathF.PI / 180f) * 0.5f);
        float tanX = tanY * input.DesktopViewportAspect;
        if (!(tanY > 0f) || !(tanX > 0f))
            return false;
        float x = local.x / -local.z / tanX;
        float y = local.y / -local.z / tanY;
        float across = ((x + 1f) * 0.5f - _screenMin.x) / _screenSize.x;
        float down = ((1f - y) * 0.5f - _screenMin.y) / _screenSize.y;
        if (!float.IsFinite(across) || !float.IsFinite(down))
            return false;
        point = new float2((across - 0.5f) * CanvasWidth, (0.5f - down) * CanvasHeight);
        inside = across >= 0f && across <= 1f && down >= 0f && down <= 1f;
        return true;
    }

    // fields rest span on the window with no keyboard pushing the box up, as fractions of height from the top
    public bool TryFieldSpan(out float top, out float bottom)
    {
        top = bottom = 0f;
        if (!(_screenSize.y > 0f))
            return false;
        float boxTop = _screenMin.y + KeyboardLift.Share;
        bottom = boxTop + _screenSize.y * (CanvasHeight - Inset) / CanvasHeight;
        top = boxTop + _screenSize.y * (CanvasHeight - Inset - FieldHeight) / CanvasHeight;
        return true;
    }

    // pointer on the canvas at a point, from in front of it, same as the dash feeds its own
    internal void Point(int pointerId, in float2 point, bool pressed)
    {
        var canvas = _canvas;
        var slot = _canvasSlot;
        if (canvas == null || slot == null || canvas.IsDestroyed || slot.IsDestroyed)
            return;
        if (_pointerId >= 0 && _pointerId != pointerId)
            ClearPoint(_pointerId);
        _pointerId = pointerId;
        var at = slot.LocalPointToGlobal(new float3(point.x, point.y, 0f));
        var forward = slot.Forward;
        canvas.UpdatePointer(PointerSource, pointerId, at + forward * PointerReach, -forward, pressed, World?.LocalUser);
    }

    internal void ClearPoint(int pointerId)
    {
        if (pointerId < 0 || pointerId != _pointerId)
            return;
        _pointerId = -1;
        if (_canvas is { IsDestroyed: false } canvas)
            canvas.ClearPointer(PointerSource, pointerId, World?.LocalUser);
    }

    // wheel over the history, open only, up goes back
    internal void Wheel(float notches)
    {
        if (!_open || !float.IsFinite(notches))
            return;
        _wheel += notches;
        int whole = (int)_wheel;
        if (whole == 0)
            return;
        _wheel -= whole;
        _scrollBack = System.Math.Max(0, _scrollBack + whole * ScrollStep);
    }

    // BUILD

    private void Build()
    {
        if (_built || Slot == null || Slot.IsDestroyed)
            return;
        _built = true;

        var fonts = Slot.AddSlot("Fonts");
        _font = fonts.AttachComponent<FontProvider>();
        _font.URL.Value = DashTheme.FontRegular;
        _font.FallbackURLs.Add(DashTheme.FontMono);

        _rig = Slot.AddSlot("ChatRenderRig");
        _rig.Persistent.Value = false;
        _rig.GlobalPosition = RigWorldPosition;
        _rig.GlobalRotation = floatQ.Identity;
        _rig.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.HiddenLayer;
        _rig.ActiveSelf.Value = false;

        _canvasSlot = _rig.AddSlot("ChatCanvas");
        _canvasSlot.LocalScale.Value = float3.One * CanvasScale;
        var rootRect = _canvasSlot.AttachComponent<RectTransform>();
        rootRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rootRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rootRect.OffsetMin.Value = new float2(CanvasWidth * -0.5f, CanvasHeight * -0.5f);
        rootRect.OffsetMax.Value = new float2(CanvasWidth * 0.5f, CanvasHeight * 0.5f);
        _canvas = _canvasSlot.AttachComponent<Canvas>();
        _canvas.FollowTextScale = false;

        // glass pane only while open, shut each line gets its own card
        _glass = SettingsUI.Fill(_canvasSlot, "Glass");
        SettingsUI.Panel(_glass, DashTheme.GlassWindow, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        _glass.ActiveSelf.Value = false;

        // separate chunks, within one chunk a rounded panel can land over whatever follows
        var feed = SettingsUI.Fill(_canvasSlot, "Feed", Inset, Inset + FieldHeight + FieldGap, Inset, Inset);
        feed.AttachComponent<DrawBatchRoot>();
        feed.AttachComponent<Mask>().ShowShape.Value = false;
        _rowsSlot = SettingsUI.Fill(feed, "Rows");
        var column = _rowsSlot.AttachComponent<VerticalLayout>();
        column.Spacing.Value = RowSpacing;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        column.MainAlignment.Value = MainAxisAlignment.End;

        _fieldSlot = SettingsUI.Child(_canvasSlot, "Field", new float2(0f, 0f), new float2(1f, 0f),
            new float2(Inset, Inset), new float2(-Inset, Inset + FieldHeight));
        _fieldSlot.AttachComponent<DrawBatchRoot>();
        _input = DashTextField.AttachChat(_fieldSlot, _font, FontSize, string.Empty, ChatText.MaxLength);
        _input.FocusLost += OnFocusLost;
        _input.EditingFinished += OnSubmitted;
        _hint = SettingsUI.Label(_fieldSlot, "Hint", _font, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(DashTextField.TextInset, 0f), new float2(-DashTextField.TextInset, 0f));
        _hint.Content.Value = ChatLocale.Hint.Resolve();
        _hint.HitTarget.Value = false;
        _fieldSlot.ActiveSelf.Value = false;

        // solid not glass over the rows, through glass the line under it ghosts behind the words
        // own band since two nested chunks on one band draw in no set bloody order
        _tipSlot = SettingsUI.Child(_canvasSlot, "Tip", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        _tipRect = _tipSlot.GetComponent<RectTransform>();
        _tipSlot.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        SettingsUI.Panel(_tipSlot, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusChip);
        _tipText = SettingsUI.Label(_tipSlot, "Text", _font, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center,
            float2.Zero, float2.One, float2.Zero, float2.Zero);
        _tipText.Ellipsis.Value = false;
        _tipText.HitTarget.Value = false;
        _tipSlot.ActiveSelf.Value = false;

        Slot.AddSlot("Pointer").AttachComponent<ChatBoxPortal>();

        _capture = _rig.AttachComponent<RenderTextureProvider>();
        _capture.Size.Value = new int2((int)CanvasWidth * Supersample, (int)CanvasHeight * Supersample);
        // transparent clear, UI comes out premultiplied by its coverage which the window composite expects
        _capture.ClearColor.Value = color.Transparent;
        _capture.CullMask.Value = RenderLayerOverride.HiddenLayer;
        _capture.OrthographicSize.Value = CanvasHeight * CanvasScale;
        _capture.CameraPosition.Value = RigWorldPosition + new float3(0f, 0f, CaptureDistance);
        _capture.CameraRotation.Value = floatQ.Identity;
        Capture.Target = _capture;
    }


    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_built || World == null)
            return;

        var engine = Engine.Current;
        var input = engine?.InputInterface;
        var world = engine?.WorldManager?.FocusedWorld;
        bool desktop = input != null && !input.IsVRActive;
        bool usable = desktop && world != null && !world.IsDestroyed && !world.IsUserspace && world.LocalUser != null;
        Bind(usable ? world : null);

        double now = World.Time.TotalTime;
        if (!usable || input!.IsDashboardOpen || _chat == null)
        {
            Close();
            if (_typingSent)
            {
                _typingSent = false;
                _chat?.SetTyping(false);
            }
            ApplyShown(false, 0f);
            return;
        }

        // a frame after the key so the opening letter isnt typed in, the field reads this frames text in its own
        // update which can run after this one
        if (_focusPending && _input != null)
        {
            _focusPending = false;
            if (_fieldSlot != null && !_fieldSlot.ActiveSelf.Value)
                _fieldSlot.ActiveSelf.Value = true;
            _input.Focus();
        }

        if (!_open && input.Actions?.Menu.OpenChat.Pressed == true && TextInput.Focused == null)
            Open();
        HoldPointer(_open && _freesCursor);

        if (_open)
        {
            Scroll(input);
            // open is reading, the session tab stops counting these as unread - xlinka
            ChatSeen.Read(_chat);
        }
        UpdateTyping(now);

        int fontGeneration = _font?.Asset?.CacheGeneration ?? -1;
        if (_chat.Version != _shownVersion || _scrollBack != _shownScroll || _open != _shownOpen || fontGeneration != _shownFontGeneration)
            Refresh(now, fontGeneration);

        float opacity;
        if (_open)
            opacity = 1f;
        else if (!EngineSettings.ShowDesktopChat || _visibleLines.Count == 0)
            opacity = 0f;
        else
        {
            float since = (float)(now - _lastActivity);
            opacity = since <= ShowSeconds ? 1f : 1f - System.Math.Clamp((since - ShowSeconds) / FadeSeconds, 0f, 1f);
        }
        ApplyShown(opacity > 0.002f, opacity);
        UpdateTip(now);

        if (IsShown)
            PumpCapture(fontGeneration);
    }

    private void Bind(World? world)
    {
        if (ReferenceEquals(world, _world) && (world == null || _chat != null && !_chat.IsDestroyed))
            return;

        if (!ReferenceEquals(world, _world))
        {
            if (_typingSent)
                _chat?.SetTyping(false);
            _typingSent = false;
            Close();
            _world = world;
            _chat = null;
            _requestedFor = null;
            _shownVersion = -1;
            _newest = null;
            _lastActivity = double.NegativeInfinity;
        }
        if (world == null)
            return;

        // chat belongs to that world, made inside its own update, never from here
        _chat = WorldChat.Find(world);
        if (_chat == null && !ReferenceEquals(_requestedFor, world))
        {
            _requestedFor = world;
            world.RunSynchronously(() => WorldChat.For(world));
        }
    }

    private World? _requestedFor;

    private void Scroll(InputInterface input)
    {
        var keyboard = input.Keyboard;
        if (keyboard == null || _input == null || !_input.IsFocused)
            return;
        if (keyboard.IsKeyJustPressed(Key.PageUp))
            _scrollBack += ScrollStep;
        if (keyboard.IsKeyJustPressed(Key.PageDown))
            _scrollBack = System.Math.Max(0, _scrollBack - ScrollStep);
    }

    // typing = field not empty and a key went down lately. every change goes to the record, nothing else does
    private void UpdateTyping(double now)
    {
        string draft = _input?.Text.Value ?? string.Empty;
        if (!string.Equals(draft, _lastDraft, StringComparison.Ordinal))
        {
            _lastDraft = draft;
            _lastKeyAt = now;
        }
        bool typing = _open && _input != null && _input.IsFocused && draft.Trim().Length > 0
            && now - _lastKeyAt < TypingIdleSeconds;

        bool hint = _open && draft.Length == 0;
        if (_hint != null && !_hint.IsDestroyed && _hint.Slot.ActiveSelf.Value != hint)
            _hint.Slot.ActiveSelf.Value = hint;
        if (hint)
            NameHintKeys();

        if (typing == _typingSent)
            return;
        _typingSent = typing;
        _chat?.SetTyping(typing);
    }

    // hint shows the keys of whatever was pressed last, pad keys if it was the pad
    private bool? _hintPad;

    private void NameHintKeys()
    {
        bool pad = InputHints.PadNames;
        if (_hint == null || _hint.IsDestroyed || _hintPad == pad)
            return;
        _hintPad = pad;
        var menu = Engine.Current?.InputInterface?.Actions?.Menu;
        _hint.Content.Value = pad && menu != null
            ? ChatLocale.HintPad(InputHints.Name(menu.Click), InputHints.Name(menu.Back)).Resolve()
            : ChatLocale.Hint.Resolve();
    }

    private void OnFocusLost(TextInput input, string text)
    {
        if (_closing || !_open || input.Submitting)
            return;
        var keyboard = Engine.Current?.InputInterface?.Keyboard;
        if (keyboard != null && keyboard.IsKeyJustPressed(Key.Escape) && !string.IsNullOrEmpty(text))
        {
            input.Text.Value = string.Empty;
            input.Focus();
            return;
        }
        Close();
    }

    private void OnSubmitted(TextInput input, string value)
    {
        if (_closing || !_open)
            return;
        if (ChatText.Clean(value).Length == 0)
        {
            input.Text.Value = string.Empty;
            Close();
            return;
        }
        // full queue keeps the line in the field to retry
        if (_chat != null && _chat.TrySend(value))
            input.Text.Value = string.Empty;
        _scrollBack = 0;
        input.Focus();
    }

    // CONTENT

    private void Refresh(double now, int fontGeneration)
    {
        if (_chat == null)
            return;
        var history = _chat.History;
        var newest = history.Count > 0 ? history[history.Count - 1] : null;
        if (!ReferenceEquals(newest, _newest))
        {
            if (newest != null && !newest.IsBlocked && _shownVersion >= 0)
                _lastActivity = now;
            // scrolled back counts from the newest, so lines landing under it would walk the view down - xlinka
            if (_scrollBack > 0)
                _scrollBack += ShownAfter(history, _newest);
            _newest = newest;
        }
        _shownVersion = _chat.Version;
        _shownOpen = _open;
        _shownFontGeneration = fontGeneration;

        if (_glass != null && _glass.ActiveSelf.Value != _open)
            _glass.ActiveSelf.Value = _open;
        if (_fieldSlot != null && _fieldSlot.ActiveSelf.Value != _open && !_open)
            _fieldSlot.ActiveSelf.Value = false;

        int shown = 0;
        for (int i = history.Count - 1; i >= 0; i--)
        {
            if (!history[i].IsBlocked)
                shown++;
        }
        if (_scrollBack > System.Math.Max(0, shown - 1))
            _scrollBack = System.Math.Max(0, shown - 1);
        _shownScroll = _scrollBack;

        _visibleLines.Clear();
        _visibleHeights.Clear();
        float used = 0f;
        int skipped = 0;
        int limit = _open ? int.MaxValue : CollapsedRows;
        for (int i = history.Count - 1; i >= 0 && _visibleLines.Count < limit; i--)
        {
            var line = history[i];
            if (line.IsBlocked)
                continue;
            if (skipped < _scrollBack)
            {
                skipped++;
                continue;
            }
            float height = MeasureRow(line);
            float next = used + height + (_visibleLines.Count > 0 ? RowSpacing : 0f);
            if (next > FeedHeight && _visibleLines.Count > 0)
                break;
            _visibleLines.Insert(0, line);
            _visibleHeights.Insert(0, height);
            used = next;
        }

        for (int i = 0; i < _visibleLines.Count; i++)
            Paint(RowAt(i), _visibleLines[i], _visibleHeights[i]);
        for (int i = _visibleLines.Count; i < _rows.Count; i++)
        {
            if (_rows[i].Slot.ActiveSelf.Value)
                _rows[i].Slot.ActiveSelf.Value = false;
        }
    }

    // shown lines newer than this one, none when it has left the history
    private static int ShownAfter(IReadOnlyList<WorldChatLine> history, WorldChatLine? line)
    {
        if (line == null)
            return 0;
        int count = 0;
        for (int i = history.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(history[i], line))
                return count;
            if (!history[i].IsBlocked)
                count++;
        }
        return 0;
    }

    private Row RowAt(int index)
    {
        while (_rows.Count <= index)
        {
            var slot = _rowsSlot!.AddSlot("Row");
            slot.AttachComponent<RectTransform>();
            var element = slot.AttachComponent<LayoutElement>();
            element.FlexibleHeight.Value = 0f;
            element.FlexibleWidth.Value = 1f;
            var panel = SettingsUI.Panel(slot, RowFill, DashTheme.Outline, DashTheme.RadiusControl);
            // top aligned so the name laid over the first line sits on it however many lines wrap. the rows two
            // spare units split one above, one below
            var text = SettingsUI.Label(slot, "Text", _font, FontSize, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(RowPadX, RowPadY), new float2(-RowPadX, -RowPadY - 1f));
            text.VerticalAlignment.Value = TextVerticalAlignment.Top;
            text.Ellipsis.Value = false;
            text.WordWrap.Value = true;
            text.RichText.Value = true;
            text.HitTarget.Value = false;
            var name = SettingsUI.Label(slot, "Name", _font, FontSize, DashTheme.Text, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(0f, 1f), new float2(RowPadX, -RowPadY - 1f - FontSize), new float2(RowPadX + 1f, -RowPadY - 1f));
            name.VerticalAlignment.Value = TextVerticalAlignment.Top;
            name.Ellipsis.Value = false;
            name.RichText.Value = true;
            name.HitTarget.Value = false;
            _rows.Add(new Row
            {
                Slot = slot,
                Element = element,
                Panel = panel,
                Text = text,
                NameRect = SettingsUI.Rect(name.Slot),
                Name = name,
                Link = ProfileLink.On(name),
            });
        }
        return _rows[index];
    }

    private void Paint(Row row, WorldChatLine line, float height)
    {
        if (!row.Slot.ActiveSelf.Value)
            row.Slot.ActiveSelf.Value = true;
        if (row.Element.MinHeight.Value != height)
            row.Element.MinHeight.Value = height;
        if (row.Element.PreferredHeight.Value != height)
            row.Element.PreferredHeight.Value = height;
        SettingsUI.SetFill(row.Panel, line.FromWorld ? WorldRowFill : line.Own ? OwnRowFill : RowFill);
        string name = NameOf(line);
        string content = Markup(name, ChatText.Clean(line.Text), line.FromWorld);
        if (!string.Equals(row.Text.Content.Value, content, StringComparison.Ordinal))
            row.Text.Content.Value = content;

        string shown = (line.FromWorld ? "<b><i><noparse=" : "<b><noparse=") + name.Length.ToString(CultureInfo.InvariantCulture) + ">" + name;
        if (!string.Equals(row.Name.Content.Value, shown, StringComparison.Ordinal))
            row.Name.Content.Value = shown;
        var size = MeasureName(name);
        var min = new float2(RowPadX, -RowPadY - 1f - size.y);
        var max = new float2(RowPadX + System.MathF.Min(size.x, RowTextWidth) + NameSlack, -RowPadY - 1f);
        if (row.NameRect.OffsetMin.Value != min)
            row.NameRect.OffsetMin.Value = min;
        if (row.NameRect.OffsetMax.Value != max)
            row.NameRect.OffsetMax.Value = max;
        row.Link.Bind(line.FromWorld ? string.Empty : line.AccountId, line.FromWorld ? WorldChat.WorldInk : line.Ink);
    }

    // world lines take the label in the current language, slanted and in their own tint so no name can pass for it
    private static string NameOf(WorldChatLine line)
        => line.FromWorld ? ChatText.CleanName(ChatLocale.World.Resolve()) : ChatText.CleanName(line.Name);

    // the line with a gap held for the name. the name is its own text over the gap so it can highlight and take
    // presses
    // and the line wraps as if the name were in it. both runs go in literal so nothing reads as a tag even if a clean missed one
    private string Markup(string name, string text, bool world)
    {
        var builder = _builder;
        builder.Clear();
        builder.Append(world ? "<b><i><alpha=#00><noparse=" : "<b><alpha=#00><noparse=").Append(name.Length.ToString(CultureInfo.InvariantCulture))
            .Append('>').Append(name).Append(world ? "</alpha></i></b>  <noparse=" : "</alpha></b>  <noparse=")
            .Append(text.Length.ToString(CultureInfo.InvariantCulture)).Append('>').Append(text);
        return builder.ToString();
    }

    // name width and line height off its font, a guess until the font loads
    private float2 MeasureName(string name)
    {
        var font = _font?.Asset;
        if (font != null && font.IsValid)
        {
            TextShaper.RequestGlyphs(font, name, FontSize);
            _shaper.Shape(font, name, FontSize, wrap: false, maxWidth: 100000f);
            float width = _shaper.Lines.Count > 0 ? _shaper.Lines[0].Width : 0f;
            return new float2(width, font.GetLineHeight(FontSize));
        }
        return new float2(name.Length * FontSize * 0.6f, FontSize * 1.3f);
    }

    // TIP

    private void UpdateTip(double now)
    {
        Row? hovered = null;
        if (_open && IsShown)
        {
            for (int i = 0; i < _visibleLines.Count && i < _rows.Count && hovered == null; i++)
            {
                var row = _rows[i];
                if (!row.Link.IsLive)
                    continue;
                foreach (var button in row.Link.Buttons)
                {
                    if (!button.IsDestroyed && button.CanInteract && button.Hovered.Value)
                    {
                        hovered = row;
                        break;
                    }
                }
            }
        }

        if (!ReferenceEquals(hovered?.Link, _tipFor))
        {
            _tipFor = hovered?.Link;
            _tipSince = now;
            _tipDismissed = false;
        }
        if (hovered == null)
        {
            HideTip();
            return;
        }
        foreach (var button in hovered.Link.Buttons)
        {
            if (!button.IsDestroyed && button.Pushed.Value)
                _tipDismissed = true;
        }
        string tip = hovered.Link.Buttons.Count > 0 ? hovered.Link.Buttons[0].Tip.Value ?? string.Empty : string.Empty;
        if (_tipDismissed || tip.Length == 0 || !EngineSettings.Tooltips || now - _tipSince < EngineSettings.TooltipDelay)
        {
            HideTip();
            return;
        }
        ShowTip(hovered, tip);
    }

    private void ShowTip(Row row, string tip)
    {
        var slot = _tipSlot;
        var rect = _tipRect;
        var text = _tipText;
        var root = _canvasSlot?.GetComponent<RectTransform>();
        if (slot == null || rect == null || text == null || root == null)
            return;
        var name = row.NameRect.ArrangedRect;
        var card = SettingsUI.Rect(row.Slot).ArrangedRect;
        var canvas = root.ArrangedRect;
        if (name.IsEmpty || card.IsEmpty || canvas.IsEmpty)
        {
            HideTip();
            return;
        }

        float width = MeasureTip(tip) + TipPadX * 2f;
        float left = System.Math.Clamp(name.xMin - 2f, canvas.xMin + 2f, System.MathF.Max(canvas.xMin + 2f, canvas.xMax - 2f - width));
        // just above the names card, or under it when the box top leaves no room
        float bottom = card.yMax + TipGap;
        if (bottom + TipHeight > canvas.yMax - 2f)
            bottom = card.yMin - TipGap - TipHeight;
        var centre = canvas.Center;
        var min = new float2(left - centre.x, bottom - centre.y);
        var max = new float2(left + width - centre.x, bottom + TipHeight - centre.y);
        if (rect.OffsetMin.Value != min)
            rect.OffsetMin.Value = min;
        if (rect.OffsetMax.Value != max)
            rect.OffsetMax.Value = max;
        if (!string.Equals(text.Content.Value, tip, StringComparison.Ordinal))
            text.Content.Value = tip;
        if (!slot.ActiveSelf.Value)
            slot.ActiveSelf.Value = true;
    }

    private void HideTip()
    {
        if (_tipSlot != null && !_tipSlot.IsDestroyed && _tipSlot.ActiveSelf.Value)
            _tipSlot.ActiveSelf.Value = false;
    }

    private float MeasureTip(string tip)
    {
        var font = _font?.Asset;
        if (font == null || !font.IsValid)
            return tip.Length * DashTheme.FontSmall * 0.55f;
        TextShaper.RequestGlyphs(font, tip, DashTheme.FontSmall);
        _shaper.Shape(font, tip, DashTheme.FontSmall, wrap: false, maxWidth: 100000f);
        return _shaper.Lines.Count > 0 ? _shaper.Lines[0].Width : tip.Length * DashTheme.FontSmall * 0.55f;
    }

    // row height off the same shaper the text draws with so the stack is exact the frame a line lands, no layout
    // pass wait. no font yet = generous guess
    private float MeasureRow(WorldChatLine line)
    {
        string plain = NameOf(line) + "  " + ChatText.Clean(line.Text);
        var font = _font?.Asset;
        int lines;
        float lineHeight;
        if (font != null && font.IsValid)
        {
            TextShaper.RequestGlyphs(font, plain, FontSize);
            // a bit narrower than the row, the name is bold and runs wider than it shapes here
            _shaper.Shape(font, plain, FontSize, wrap: true, maxWidth: RowTextWidth - 8f);
            lines = System.Math.Max(1, _shaper.Lines.Count);
            lineHeight = font.GetLineHeight(FontSize);
        }
        else
        {
            int perLine = System.Math.Max(8, (int)(RowTextWidth / (FontSize * 0.5f)));
            lines = 0;
            foreach (var paragraph in plain.Split('\n'))
                lines += System.Math.Max(1, (paragraph.Length + perLine - 1) / perLine);
            lineHeight = FontSize * 1.3f;
        }
        return lines * lineHeight + RowPadY * 2f + 2f;
    }

    // SHOWING

    private void ApplyShown(bool shown, float opacity)
    {
        Opacity = shown ? opacity : 0f;
        IsShown = shown;
        if (_rig != null && !_rig.IsDestroyed && _rig.ActiveSelf.Value != shown)
            _rig.ActiveSelf.Value = shown;
        // a parked rig coming back doesn't dirty its canvas by itself
        if (shown && !_wasShown)
            _canvas?.MarkDirty();
        _wasShown = shown;

        // the asset can turn up a few frames after the first show, so this tracks the asset, not the show edge
        var asset = _capture?.Asset;
        if (asset == null || (ReferenceEquals(asset, _appliedAsset) && _appliedRender == shown))
            return;
        _appliedAsset = asset;
        _appliedRender = shown;
        asset.SetRenderEnabled(shown);
        if (shown)
            asset.RequestRender();
    }

    // capture renders only when the canvas changed, plus once after new glyphs reach the atlas
    private void PumpCapture(int fontGeneration)
    {
        var canvas = _canvas;
        var asset = _capture?.Asset;
        if (canvas == null || asset == null)
            return;
        if (canvas.ConsumeRenderRequested())
            asset.RequestRender();
        if (fontGeneration != _lastFontGeneration && !canvas.IsRebuildInProgress)
        {
            _lastFontGeneration = fontGeneration;
            asset.RequestRender();
        }
    }
}
