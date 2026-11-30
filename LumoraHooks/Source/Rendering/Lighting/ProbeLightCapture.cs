// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks;

// probe atlas has no readback, capture six linear untonemapped faces with the same mask after each bake - xlinka
internal sealed class ProbeLightCapture : IDisposable
{
    private const int FaceSize = 32;
    private const double Patience = 5.0;

    private readonly Node3D _holder;
    private readonly SubViewport[] _views = new SubViewport[6];
    private readonly global::Godot.Environment _environment;
    private readonly double _startedAt;
    private int _draws;
    private bool _hooked;

    public bool Done { get; private set; }

    public SphericalHarmonicsL2? Result { get; private set; }

    public ProbeLightCapture(global::Godot.ReflectionProbe probe)
    {
        _startedAt = Time.GetTicksMsec() / 1000.0;
        _environment = CaptureEnvironment(probe);
        _holder = new Node3D { Name = "ProbeLightCapture" };
        probe.AddChild(_holder);
        var world = probe.GetWorld3D();
        var origin = probe.GlobalTransform * probe.OriginOffset;
        float far = probe.MaxDistance > 0f ? probe.MaxDistance : Mathf.Max(probe.Size.Length(), 100f);
        for (int f = 0; f < 6; f++)
        {
            CubemapHarmonics.FaceView((CubemapFace)f, out var forward, out var up, out _);
            var view = new SubViewport
            {
                Name = "Face" + f,
                Size = new Vector2I(FaceSize, FaceSize),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
                RenderTargetClearMode = SubViewport.ClearMode.Always,
                OwnWorld3D = false,
                TransparentBg = false,
                UseHdr2D = true,
                UseOcclusionCulling = false,
                Msaa3D = Viewport.Msaa.Disabled,
                ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled,
                UseTaa = false,
                PositionalShadowAtlasSize = 0,
                HandleInputLocally = false,
            };
            if (world != null)
                view.World3D = world;
            var camera = new Camera3D
            {
                Name = "Lens",
                Fov = 90f,
                KeepAspect = Camera3D.KeepAspectEnum.Height,
                Near = 0.05f,
                Far = far,
                CullMask = probe.CullMask,
                Environment = _environment,
                PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            };
            view.AddChild(camera);
            _holder.AddChild(view);
            camera.GlobalTransform = new Transform3D(
                Basis.LookingAt(new Vector3(forward.x, forward.y, forward.z), new Vector3(up.x, up.y, up.z)), origin);
            camera.Current = true;
            _views[f] = view;
        }
        _hooked = true;
        RenderingServer.FramePostDraw += Drawn;
    }

    // a copy of the worlds look without the tonemapper or screen effects, the light as it is
    private static global::Godot.Environment CaptureEnvironment(global::Godot.ReflectionProbe probe)
    {
        var source = probe.GetWorld3D()?.Environment;
        var environment = source?.Duplicate() as global::Godot.Environment ?? new global::Godot.Environment();
        environment.TonemapMode = global::Godot.Environment.ToneMapper.Linear;
        environment.TonemapExposure = 1f;
        environment.GlowEnabled = false;
        environment.AdjustmentEnabled = false;
        environment.SsrEnabled = false;
        environment.SsaoEnabled = false;
        environment.SsilEnabled = false;
        // an interior probe never sees the sky
        if (probe.Interior)
        {
            environment.BackgroundMode = global::Godot.Environment.BGMode.Color;
            environment.BackgroundColor = new Color(0f, 0f, 0f);
        }
        return environment;
    }

    // with the renderer on its own thread the first post-draw can be the frame before the Once draw, so two
    private void Drawn()
    {
        if (++_draws < 2)
        {
            if (Time.GetTicksMsec() / 1000.0 - _startedAt < Patience)
                return;
        }
        Unhook();
        try
        {
            Result = Read();
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"ProbeLightCapture: could not read the capture back: {ex.Message}");
        }
        Done = true;
        Free();
    }

    private SphericalHarmonicsL2? Read()
    {
        var images = new Image[6];
        bool hdr = true;
        for (int f = 0; f < 6; f++)
        {
            var view = _views[f];
            if (view == null || !GodotObject.IsInstanceValid(view))
                return null;
            var image = view.GetTexture()?.GetImage();
            if (image == null || image.IsEmpty() || image.GetWidth() != FaceSize || image.GetHeight() != FaceSize)
                return null;
            hdr &= image.GetFormat() == Image.Format.Rgbah;
            images[f] = image;
        }
        var faces = new byte[6][];
        for (int f = 0; f < 6; f++)
        {
            var image = images[f];
            var format = hdr ? Image.Format.Rgbah : Image.Format.Rgba8;
            if (image.GetFormat() != format)
                image.Convert(format);
            faces[f] = image.GetData();
        }
        return CubemapHarmonics.ProjectViews(faces, FaceSize, hdr);
    }

    private void Unhook()
    {
        if (!_hooked)
            return;
        _hooked = false;
        RenderingServer.FramePostDraw -= Drawn;
    }

    private void Free()
    {
        if (GodotObject.IsInstanceValid(_holder))
            _holder.QueueFree();
        _environment.Dispose();
    }

    public void Dispose()
    {
        Unhook();
        if (!Done)
        {
            Done = true;
            Free();
        }
    }
}
