// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;
using Lumora.Source.UI;
using Lumora.Source.Godot.UI;
using Lumora.Source.Godot.Input;

namespace Lumora.Source.Input;

public partial class DesktopInput : Node3D
{
    private Camera3D _camera = null!;
    private Control _cursorUI = null!;
    private CircleCursor _cursorDot = null!;

    public Camera3D Camera => _camera;

    public override void _Ready()
    {
        CreateCursorUI();
        LumoraLogger.Log("DesktopInput initialized");
    }

    public override void _ExitTree()
    {
        InterfaceSettings.Changed -= ApplyCursorSettings;
        base._ExitTree();
    }

    private void CreateCursorUI()
    {
        var canvasLayer = new CanvasLayer();
        canvasLayer.Name = "DesktopCursorLayer";
        canvasLayer.Layer = 101;
        AddChild(canvasLayer);

        _cursorUI = new Control();
        _cursorUI.Name = "CursorContainer";
        _cursorUI.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _cursorUI.MouseFilter = Control.MouseFilterEnum.Ignore;
        canvasLayer.AddChild(_cursorUI);

        _cursorDot = new CircleCursor();
        _cursorDot.Name = "CursorDot";
        _cursorDot.MouseFilter = Control.MouseFilterEnum.Ignore;
        _cursorUI.AddChild(_cursorDot);

        ApplyCursorSettings();
        InterfaceSettings.Changed += ApplyCursorSettings;
    }

    private void ApplyCursorSettings()
    {
        if (_cursorDot == null) return;

        float size = InterfaceSettings.ReticleSize;
        _cursorDot.Radius = size;
        _cursorDot.Thickness = InterfaceSettings.ReticleThickness;
        _cursorDot.Style = InterfaceSettings.Style;
        _cursorDot.CursorColor = InterfaceSettings.ReticleColor;
        _cursorDot.CustomMinimumSize = new Vector2(size * 2 + 4, size * 2 + 4);
        _cursorDot.QueueRedraw();
    }

    // the runner calls this at the top of a display frame right after the lens settles, so the world reads a cursor
    // ray cast through the lens it draws that frame. _Process runs it again after the world for the cursor dot - xlinka
    public void PublishView()
    {
        UpdateCamera();
        UpdateCursorRay();
    }

    public override void _Process(double delta)
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("DesktopInput");
        UpdateCamera();
        UpdateCursorPosition();
        UpdateCursorRay();
        ReportDisplay();
    }

    // window position and the screen under it, in the same pixels as the mouse desktop position, so a script can
    // place the mouse inside the window
    private static void ReportDisplay()
    {
        var input = Lumora.Core.Engine.Current?.InputInterface;
        if (input == null)
            return;
        var window = DisplayServer.WindowGetSize();
        var position = DisplayServer.WindowGetPosition();
        var screen = DisplayServer.ScreenGetSize();
        input.Display.Report(new Lumora.Core.Math.int2(window.X, window.Y),
            new Lumora.Core.Math.int2(position.X, position.Y),
            new Lumora.Core.Math.int2(screen.X, screen.Y),
            ScreenDpi(window));
    }

    // a phone sizes its dash and ring from the screen density, so only a phone asks. read again when the window
    // changes, a fold opening, and every couple of seconds for a display size change - xlinka
    private static int _dpi;
    private static Vector2I _dpiWindow;
    private static ulong _dpiAt;

    private static int ScreenDpi(Vector2I window)
    {
        if (!Lumora.Core.Engine.IsHandheld)
            return 0;
        ulong now = Time.GetTicksMsec();
        if (_dpi <= 0 || window != _dpiWindow || now - _dpiAt > 2000UL)
        {
            _dpiWindow = window;
            _dpiAt = now;
            _dpi = DisplayServer.ScreenGetDpi();
        }
        return _dpi;
    }

    private void UpdateCursorRay()
    {
        var input = Lumora.Core.Engine.Current?.InputInterface;
        if (input == null)
            return;

        var viewport = GetViewport();
        if (_camera != null && viewport != null)
        {
            var size = viewport.GetVisibleRect().Size;
            if (size.Y > 0f)
            {
                var camPos = _camera.GlobalPosition;
                var camRot = _camera.GlobalTransform.Basis.GetRotationQuaternion();
                input.SetDesktopViewInfo(
                    _camera.Fov,
                    size.X / size.Y,
                    new Lumora.Core.Math.float3(camPos.X, camPos.Y, camPos.Z),
                    new Lumora.Core.Math.floatQ(camRot.X, camRot.Y, camRot.Z, camRot.W));
            }
        }

        var camera = _camera;
        if ((!DashboardToggle.IsDashboardVisible && TouchControls.Instance?.PointerActive != true && !input.CursorFree)
            || input.IsVRActive || camera == null || viewport == null)
        {
            _pinnedAt = null;
            input.SetDesktopCursorRay(false, default, default);
            return;
        }

        var mousePos = TouchControls.Instance is { PointerActive: true } touch ? touch.PointerPosition : PinnedOr(viewport, input);
        var origin = camera.ProjectRayOrigin(mousePos);
        var direction = camera.ProjectRayNormal(mousePos);
        input.SetDesktopCursorRay(
            true,
            new Lumora.Core.Math.float3(origin.X, origin.Y, origin.Z),
            new Lumora.Core.Math.float3(direction.X, direction.Y, direction.Z));
    }

    private void UpdateCamera()
    {
        _camera = Lumora.Source.Godot.Bootstrap.XRModeManager.Instance?.CurrentCamera ?? _camera;
    }

    private void UpdateCursorPosition()
    {
        if (_cursorDot == null)
            return;

        var input = Lumora.Core.Engine.Current?.InputInterface;
        bool overDash = input is { IsVRActive: false, IsDashboardOpen: true };
        var touch = TouchControls.Instance;
        _cursorDot.Visible = overDash && (touch == null || touch.ControllerActive || touch.MouseActive);
        if (overDash)
            _cursorDot.Position = PointerPosition(_cursorDot.GetViewport(), input!) - _cursorDot.Size / 2f;
    }

    // pad dash cursor while a pad steers it, mouse otherwise
    // where the cursor was pinned, the locked mouse sits mid window meanwhile. it goes back there once the lock lets
    // go, which is a frame after the pin does
    private Vector2? _pinnedAt;

    private Vector2 PinnedOr(Viewport viewport, Lumora.Core.Input.InputInterface input)
    {
        if (input.CursorPinned)
            return _pinnedAt ??= PointerPosition(viewport, input);
        if (_pinnedAt is not { } pinned)
            return PointerPosition(viewport, input);
        if (global::Godot.Input.MouseMode == global::Godot.Input.MouseModeEnum.Captured)
            return pinned;
        _pinnedAt = null;
        if (DisplayServer.WindowIsFocused())
            viewport.WarpMouse(pinned);
        return pinned;
    }

    private static Vector2 PointerPosition(Viewport viewport, Lumora.Core.Input.InputInterface input)
    {
        var pad = input.PadCursor;
        if (!pad.Active)
            return viewport.GetMousePosition();
        var size = viewport.GetVisibleRect().Size;
        return new Vector2(pad.Position.x * size.X, pad.Position.y * size.Y);
    }

    public void SetCamera(Camera3D camera)
    {
        _camera = camera;
    }
}

// desktop crosshair. style comes from InterfaceSettings.Style so the dash reticle setting applies live
public partial class CircleCursor : Control
{
    public Color CursorColor { get; set; } = new Color(1f, 1f, 1f, 0.5f);
    public float Radius { get; set; } = 12f;
    public float Thickness { get; set; } = 2f;
    public Lumora.Source.Godot.UI.InterfaceSettings.ReticleStyle Style { get; set; }
        = Lumora.Source.Godot.UI.InterfaceSettings.ReticleStyle.Ring;

    public override void _Draw()
    {
        var center = Size / 2f;

        switch (Style)
        {
            case Lumora.Source.Godot.UI.InterfaceSettings.ReticleStyle.Off:
                return;

            case Lumora.Source.Godot.UI.InterfaceSettings.ReticleStyle.Dot:
                DrawCircle(center, Mathf.Max(Thickness, Radius * 0.25f), CursorColor);
                break;

            case Lumora.Source.Godot.UI.InterfaceSettings.ReticleStyle.Crosshair:
                float arm = Radius;
                DrawLine(center + new Vector2(-arm, 0f), center + new Vector2(arm, 0f), CursorColor, Thickness, true);
                DrawLine(center + new Vector2(0f, -arm), center + new Vector2(0f, arm), CursorColor, Thickness, true);
                break;

            case Lumora.Source.Godot.UI.InterfaceSettings.ReticleStyle.Ring:
            default:
                DrawArc(center, Radius, 0, Mathf.Tau, 32, CursorColor, Thickness, true);
                break;
        }
    }
}
