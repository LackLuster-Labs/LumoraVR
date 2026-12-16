// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Components.UI;
using Lumora.Godot.Hooks;
using LumoraEngine = Lumora.Core.Engine;

namespace Lumora.Source.Godot.UI;

// world panel stays posed for the laser plane and u/v mapping, only stops drawing via SetExternalDisplay -xlinka
public partial class DashScreenOverlay : CanvasLayer
{
    // over the 3D view and world-loading indicator 99, under the desktop cursor layer 101
    private const int OverlayLayer = 100;
    private const string CompositeShader = "res://Shaders/DashCompositeScreen.gdshader";
    private const string PlainShader = "res://Shaders/DashPlainScreen.gdshader";

    private TextureRect _view = null!;
    private ShaderMaterial _glass = null!;
    private ShaderMaterial _plain = null!;
    private Texture2D? _boundTexture;
    private UserspaceDashboard? _appliedDash;
    private bool _appliedExternal;

    public override void _Ready()
    {
        Layer = OverlayLayer;
        Visible = false;

        _glass = new ShaderMaterial { Shader = GD.Load<Shader>(CompositeShader) };
        _plain = new ShaderMaterial { Shader = GD.Load<Shader>(PlainShader) };
        _view = new TextureRect
        {
            Name = "DashView",
            // stretch the capture over the whole window. its framed 1:1 on the dash canvas and the canvas keeps the
            // window aspect via SetAspect
            // so this is a straight rescale, no crop or letterbox
            StretchMode = TextureRect.StretchModeEnum.Scale,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            // capture is drawn on a clear background, this lays it over the blurred frame under it
            Material = _glass,
        };
        _view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_view);
    }

    // once a frame from the runner, right after the head/camera pose is pushed
    public void Tick(LumoraEngine? engine)
    {
        var dash = ResolveDash(engine);
        var texture = ResolveTexture(engine, dash);
        bool show = texture != null;

        // re-read every tick cos SubViewport is rebuilt on reconfigure and a ViewportTexture survives RESIZED but not
        // recreated -xlinka
        if (!ReferenceEquals(_boundTexture, texture))
        {
            _boundTexture = texture;
            _view.Texture = texture;
        }

        var look = dash?.Dashboard?.Simple == true ? _plain : _glass;
        if (!ReferenceEquals(_view.Material, look))
            _view.Material = look;

        if (Visible != show)
            Visible = show;

        // raised over a phone keyboard, the dash moves its pointer plane by the same share
        var lift = new Vector2(0f, -Lumora.Core.Input.KeyboardLift.Share * GetViewport().GetVisibleRect().Size.Y);
        if (Offset != lift)
            Offset = lift;

        ApplyExternalDisplay(dash, show);
    }

    private static UserspaceDashboard? ResolveDash(LumoraEngine? engine)
    {
        if (engine == null)
            return null;
        var dash = UserspaceDashboard.LocalInstance;
        return dash != null && !dash.IsDestroyed ? dash : null;
    }

    private static Texture2D? ResolveTexture(LumoraEngine? engine, UserspaceDashboard? dash)
    {
        if (engine == null || dash == null)
            return null;

        var input = engine.InputInterface;
        if (input == null || input.IsVRActive)
            return null;

        if (!dash.IsOpen.Value)
            return null;

        var capture = dash.RenderTextureSource?.Asset;
        if (capture?.Hook is not IGodotTexture hook || !hook.IsValid)
            return null;

        return hook.GodotTexture2D;
    }

    // a dash rebuilt on world reload comes back with its renderer on, sneaky shit, so applied state tracked per
    // instance, reset when it changes -xlinka
    private void ApplyExternalDisplay(UserspaceDashboard? dash, bool external)
    {
        if (!ReferenceEquals(dash, _appliedDash))
        {
            if (_appliedDash != null && !_appliedDash.IsDestroyed)
                _appliedDash.SetExternalDisplay(false);
            _appliedDash = dash;
            _appliedExternal = false;
        }

        if (dash == null || _appliedExternal == external)
            return;

        _appliedExternal = external;
        dash.SetExternalDisplay(external);
    }

    public override void _ExitTree()
    {
        // give the panel back before we go, or a dash that outlives this node keeps a hidden mesh
        if (_appliedDash != null && !_appliedDash.IsDestroyed)
            _appliedDash.SetExternalDisplay(false);
        _appliedDash = null;
        _appliedExternal = false;
        base._ExitTree();
    }
}
