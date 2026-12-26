// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Casting;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Casting;
using Lumora.Core.Desktop;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed partial class DesktopScreen : WidgetScreen, IDashboardKeyInput
{
    private const double DisplayRefreshSeconds = 5.0;

    private IReadOnlyList<DesktopDisplay> _displays = Array.Empty<DesktopDisplay>();
    private DesktopDisplay? _display;
    private DesktopCapture? _held;
    private DesktopCapture? _builtFor;
    private int _builtLayout = -1;
    private double _nextDisplayRefresh;

    private AspectRatioConstraint? _aspect;
    private DesktopPointerSurface? _surface;
    private Slot? _strips;
    private readonly List<(Slot Slot, DesktopTextureProvider Texture, RawImage Image)> _stripParts = new();
    private Slot? _pointer;
    private RectTransform? _pointerRect;
    private DesktopTextureProvider? _pointerTexture;
    private Text? _waiting;

    private SettingsSegments? _displayStrip;
    private QuickButton? _follow;
    private QuickButton? _keyboardButton;
    private Text? _brightnessValue;
    private Text? _status;

    private bool _keyboard;
    private bool _refused;
    private int _uploadsSeen;
    private Canvas? _canvas;

    private static bool InVr => Lumora.Core.Engine.Current?.InputInterface?.IsVRActive == true;

    private static IDesktopInput? Input => DesktopPlatform.Backend?.Input;

    private static World? ShareTarget => Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;

    private void PickQuality(ScreenCastQuality quality)
    {
        if (EngineSettings.ScreenShareQuality == quality)
            return;
        EngineSettings.ScreenShareQuality = quality;
        // a running share takes the new size at once, a moment of picture lost beats a share stuck at the old one
        if (ScreenCastShare.Active is { } cast && cast.World is { } world)
        {
            var display = DisplayByKey(ScreenCastShare.DisplayKey);
            if (display != null)
                ScreenCastShare.Start(world, display, quality);
        }
        RefreshShare();
    }

    private void ToggleShare()
    {
        if (ScreenCastShare.IsSharing)
            ScreenCastShare.Stop();
        else if (_display != null && ShareTarget is { } world && ScreenCastShare.Refusal(world).IsEmpty)
            ScreenCastShare.Start(world, _display, EngineSettings.ScreenShareQuality);
        RefreshShare();
    }

    private DesktopDisplay? DisplayByKey(string key)
    {
        foreach (var display in _displays)
        {
            if (display.Key == key)
                return display;
        }
        return null;
    }

    private void RefreshShare()
    {
        for (int i = 0; i < Qualities.Length; i++)
            _qualityStrip?.Paint(i, ScreenCastPreset.Label(Qualities[i]), Qualities[i] == EngineSettings.ScreenShareQuality, true);
        bool sharing = ScreenCastShare.IsSharing;
        if (_shareButton != null)
        {
            _shareButton.SetText((sharing ? ShareStop : ShareStart).Resolve());
            _shareButton.SetLook(sharing ? QuickButton.Look.Danger : QuickButton.Look.Accent);
            if (_shareShown != sharing)
                _laid = float2.Zero;
            _shareShown = sharing;
        }
        if (_shareStatus == null)
            return;
        LocaleText text;
        color tint = DashTheme.TextDim;
        if (sharing)
        {
            int index = 1;
            for (int i = 0; i < _displays.Count; i++)
            {
                if (_displays[i].Key == ScreenCastShare.DisplayKey)
                    index = i + 1;
            }
            text = ShareSharing.WithArgs(index, ScreenCastShare.WorldName);
            tint = DashTheme.NegativeHover;
        }
        else if (!ScreenCastShare.Ended.IsEmpty)
        {
            text = ScreenCastShare.Ended;
            tint = DashTheme.Warning;
        }
        else
        {
            var refusal = ScreenCastShare.Refusal(ShareTarget);
            text = refusal.IsEmpty ? ShareIdle : refusal;
        }
        LocaleTextRegistry.Bind(_shareStatus, in text);
        ListingStyle.SetTextColor(_shareStatus, tint);
    }

    private static void Pin(RectTransform rect, float2 anchorMin, float2 anchorMax, float2 offsetMin, float2 offsetMax)
    {
        rect.AnchorMin.Value = anchorMin;
        rect.AnchorMax.Value = anchorMax;
        rect.OffsetMin.Value = offsetMin;
        rect.OffsetMax.Value = offsetMax;
    }

    private static string Percent(float value) => $"{(int)MathF.Round(value * 100f)}%";

    // SHOW, HIDE AND THE CAPTURE

    public override void OnAwake()
    {
        base.OnAwake();
        Slot.ActiveChanged += OnActiveChanged;
    }

    public override void OnDestroy()
    {
        Slot.ActiveChanged -= OnActiveChanged;
        Release();
        base.OnDestroy();
    }

    protected override void OnShow()
    {
        DesktopPlatform.Backend?.Retry();
        RefreshDisplays();
        SyncHold();
    }

    protected override void OnHide()
    {
        _keyboard = false;
        _surface?.ReleaseButtons();
        RefreshToggles();
        SyncHold();
    }

    private void OnActiveChanged(Slot slot) => SyncHold();

    // held while the page is shown and the dash is open
    private void SyncHold()
    {
        bool want = !IsDestroyed && Slot.IsActive && _display != null;
        if (!want)
        {
            Release();
            return;
        }
        if (_held != null && _held.Display.Key == _display!.Key)
            return;
        Release();
        _held = DesktopCaptures.Hold(_display!);
    }

    private void Release()
    {
        if (_held == null)
            return;
        DesktopCaptures.Release(_held);
        _held = null;
    }

    // DISPLAYS

    private void RefreshDisplays()
    {
        _nextDisplayRefresh = (World?.Time.TotalTime ?? 0.0) + DisplayRefreshSeconds;
        RefreshChoose();
        var displays = DesktopPlatform.Backend?.Displays() ?? Array.Empty<DesktopDisplay>();
        bool changed = displays.Count != _displays.Count;
        for (int i = 0; !changed && i < displays.Count; i++)
            changed = displays[i] != _displays[i];
        if (!changed && _displaysListed)
            return;
        _displaysListed = true;
        _displays = displays;
        _displayStrip?.Grow(_displays.Count, PickDisplay);
        _displayStrip?.Layout(_displays.Count);
        _laid = float2.Zero;

        DesktopDisplay? pick = null;
        foreach (var display in _displays)
        {
            if (display.Key == (_display?.Key ?? EngineSettings.DesktopMonitor))
                pick = display;
        }
        Select(pick ?? (_displays.Count > 0 ? _displays[0] : null));
    }

    private bool _displaysListed;

    private void RefreshChoose()
    {
        bool show = DesktopPlatform.Backend?.CanChooseSource == true;
        if (_chooseButton == null || show == _chooseShown)
            return;
        _chooseShown = show;
        _chooseButton.Slot.Parent!.ActiveSelf.Value = show;
        _laid = float2.Zero;
    }

    private void ChooseSource()
    {
        DesktopPlatform.Backend?.ChooseSource();
        RefreshChoose();
        RefreshDisplays();
    }

    private void PickDisplay(int index)
    {
        if (index >= _displays.Count)
            return;
        EngineSettings.DesktopFollowCursor = false;
        Select(_displays[index]);
        RefreshToggles();
    }

    private void Select(DesktopDisplay? display)
    {
        bool moved = display?.Key != _display?.Key;
        _display = display;
        if (_surface != null)
            _surface.Display = display;
        if (display != null && moved)
            EngineSettings.DesktopMonitor = display.Key;
        if (_pointerTexture != null)
            _pointerTexture.Display.Value = display?.Key ?? string.Empty;
        for (int i = 0; i < _displays.Count; i++)
            _displayStrip?.Paint(i, (i + 1).ToString(), _displays[i].Key == display?.Key, true);
        SyncHold();
    }

    // switches to the monitor the real mouse is on
    private void FollowCursor()
    {
        if (!EngineSettings.DesktopFollowCursor || Input?.TryGetCursor(out int x, out int y) != true)
            return;
        foreach (var display in _displays)
        {
            if (display.Contains(x, y))
            {
                if (display.Key != _display?.Key)
                    Select(display);
                return;
            }
        }
    }

    // PER FRAME

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        Lay();
        if ((World?.Time.TotalTime ?? 0.0) >= _nextDisplayRefresh)
            RefreshDisplays();
        FollowCursor();

        var capture = _held;
        if (capture != null && (!ReferenceEquals(capture, _builtFor) || capture.LayoutVersion != _builtLayout))
            BuildStrips(capture);
        bool picture = capture != null && ReferenceEquals(capture, _builtFor) && capture.HasPicture;
        foreach (var part in _stripParts)
        {
            bool show = picture && part.Texture.Asset?.Version > 0;
            if (part.Slot.ActiveSelf.Value != show)
                part.Slot.ActiveSelf.Value = show;
        }
        if (_waiting != null && _waiting.Slot.ActiveSelf.Value == picture)
            _waiting.Slot.ActiveSelf.Value = !picture;
        UpdatePointer(picture ? capture : null);
        UpdateStatus(capture);
        RequestRenderOnNewPixels();

        _sharePoll -= World?.Time.RawDelta ?? 0f;
        if (_sharePoll <= 0f)
        {
            _sharePoll = SharePoll;
            RefreshShare();
        }
    }

    // dash offscreen capture only runs on canvas mesh change. strips change pixels in place, so without this the
    // picture stays frozen until a hover redraws the dash
    private void RequestRenderOnNewPixels()
    {
        int uploads = _pointerTexture?.Asset?.Uploads ?? 0;
        foreach (var part in _stripParts)
            uploads += part.Texture.Asset?.Uploads ?? 0;
        if (uploads == _uploadsSeen)
            return;
        _uploadsSeen = uploads;
        // re-found after the app moves, popped out it draws on the panel canvas
        if (_canvas == null || _canvas.IsDestroyed || !Slot.IsDescendantOf(_canvas.Slot))
            _canvas = Slot.GetComponentInParents<Canvas>();
        _canvas?.RequestRender();
    }

    private void BuildStrips(DesktopCapture capture)
    {
        int width = capture.Width, height = capture.Height, count = capture.StripCount;
        if (_strips == null || width <= 0 || height <= 0 || count <= 0)
            return;
        _builtFor = capture;
        _builtLayout = capture.LayoutVersion;
        if (_aspect != null)
            _aspect.AspectRatio.Value = (float)width / height;

        _strips.DestroyChildren();
        _stripParts.Clear();
        var tint = BrightnessTint();
        for (int i = 0; i < count; i++)
        {
            int top = i * DesktopCapture.StripHeight;
            int rows = System.Math.Min(DesktopCapture.StripHeight, height - top);
            var slot = _strips.AddSlot("Strip" + i);
            Pin(slot.AttachComponent<RectTransform>(), new float2(0f, 1f - (float)(top + rows) / height), new float2(1f, 1f - (float)top / height), float2.Zero, float2.Zero);
            var texture = slot.AttachComponent<DesktopTextureProvider>();
            texture.Display.Value = capture.Display.Key;
            texture.Layer.Value = i;
            var image = slot.AttachComponent<RawImage>();
            image.Texture.Target = texture;
            image.Tint.Value = tint;
            slot.ActiveSelf.Value = false;
            _stripParts.Add((slot, texture, image));
        }
    }

    // pointer image placed by its top-left in monitor pixels, anchor-sized so it scales with the picture
    private void UpdatePointer(DesktopCapture? capture)
    {
        if (_pointer == null || _pointerRect == null)
            return;
        int width = capture?.Width ?? 0, height = capture?.Height ?? 0;
        int pw = capture?.PointerWidth ?? 0, ph = capture?.PointerHeight ?? 0;
        bool show = capture != null && capture.PointerVisible && width > 0 && height > 0 && pw > 0
            && _pointerTexture?.Asset?.Version > 0;
        if (_pointer.ActiveSelf.Value != show)
            _pointer.ActiveSelf.Value = show;
        if (!show)
            return;
        int x = capture!.PointerX, y = capture.PointerY;
        var min = new float2((float)x / width, 1f - (float)(y + ph) / height);
        var max = new float2((float)(x + pw) / width, 1f - (float)y / height);
        if (_pointerRect.AnchorMin.Value != min)
            _pointerRect.AnchorMin.Value = min;
        if (_pointerRect.AnchorMax.Value != max)
            _pointerRect.AnchorMax.Value = max;
        if (_pointerRect.OffsetMin.Value != float2.Zero)
            _pointerRect.OffsetMin.Value = float2.Zero;
        if (_pointerRect.OffsetMax.Value != float2.Zero)
            _pointerRect.OffsetMax.Value = float2.Zero;
    }

    private void UpdateStatus(DesktopCapture? capture)
    {
        if (_status == null)
            return;
        LocaleText text;
        if (_displays.Count == 0)
            text = DesktopPlatform.Backend?.Status is { } backend ? backend : "Desktop.Status.NoMonitor".AsLocale("No monitor to show.");
        else if (capture?.Problem is { } problem)
            text = problem;
        else if (Input == null)
            text = "Desktop.Status.WatchOnly".AsLocale("This desktop lets itself be watched, not driven.");
        else if (!InVr)
            text = "Desktop.Status.Viewing".AsLocale("Viewing only. In VR the laser drives the mouse.");
        else if (_keyboard && _refused)
            text = "Desktop.Status.ClickFirst".AsLocale("Click a window on the desktop first, then type.");
        else if (_keyboard)
            text = "Desktop.Status.Keys".AsLocale("Keys go to the window you last clicked.");
        else
            text = "Desktop.Status.Laser".AsLocale("Change Desktop Tab clicks and scrolling in Settings > Controls.");
        LocaleTextRegistry.Bind(_status, in text);
    }

    // CONTROLS

    private void ToggleFollow()
    {
        EngineSettings.DesktopFollowCursor = !EngineSettings.DesktopFollowCursor;
        RefreshToggles();
    }

    private void ToggleKeyboard()
    {
        _keyboard = !_keyboard && InVr;
        _refused = false;
        RefreshToggles();
    }

    private void RefreshToggles()
    {
        _follow?.SetLook(EngineSettings.DesktopFollowCursor ? QuickButton.Look.Soft : QuickButton.Look.Plain);
        _keyboardButton?.SetLook(_keyboard ? QuickButton.Look.Soft : QuickButton.Look.Plain);
    }

    private color BrightnessTint()
    {
        float value = EngineSettings.DesktopBrightness;
        return new color(value, value, value, 1f);
    }

    private void ApplyBrightness()
    {
        var tint = BrightnessTint();
        foreach (var part in _stripParts)
            part.Image.Tint.Value = tint;
        if (_brightnessValue != null)
            _brightnessValue.Content.Value = Percent(EngineSettings.DesktopBrightness);
    }

    private void Press(DesktopKey key)
    {
        if (!InVr)
            return;
        _refused = Input?.Press(key) != true;
    }

    // KEYS

    public bool HasFieldFocus => IsExecutionAllowed && _keyboard && InVr;

    public bool ConsumeChar(char c)
    {
        if (!HasFieldFocus)
            return false;
        _refused = Input?.Type(c.ToString()) != true;
        return true;
    }

    public bool ConsumeBackspace() => ConsumeKey(DesktopKey.Backspace);

    public bool ConsumeEnter() => ConsumeKey(DesktopKey.Enter);

    public bool ConsumeEscape() => ConsumeKey(DesktopKey.Escape);

    // a key with no desktop twin stays unconsumed, ctrl + backspace falls back to a backspace that way
    public bool ConsumeKey(DashboardKey key) => key switch
    {
        DashboardKey.Tab => ConsumeKey(DesktopKey.Tab),
        DashboardKey.Left => ConsumeKey(DesktopKey.Left),
        DashboardKey.Right => ConsumeKey(DesktopKey.Right),
        DashboardKey.Up => ConsumeKey(DesktopKey.Up),
        DashboardKey.Down => ConsumeKey(DesktopKey.Down),
        DashboardKey.Copy => ConsumeKey(DesktopKey.Copy),
        DashboardKey.Paste => ConsumeKey(DesktopKey.Paste),
        _ => false,
    };

    private bool ConsumeKey(DesktopKey key)
    {
        if (!HasFieldFocus)
            return false;
        _refused = Input?.Press(key) != true;
        return true;
    }

    public void ReleaseFieldFocus()
    {
        if (!_keyboard)
            return;
        _keyboard = false;
        RefreshToggles();
    }
}
