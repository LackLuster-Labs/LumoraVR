// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(RenderTexture))]
public class RenderTextureHook : AssetHook, IRenderTextureAssetHook, IStereoGodotTexture, IViewCapture
{
    private SubViewport _viewport = null!;
    private Camera3D _camera = null!;

    private bool _renderEnabled = true;
    private int _width = 1024;
    private int _height = 1024;
    private uint _cullMask;
    private Color _clearColor;
    private Vector3 _cameraPosition;
    private Quaternion _cameraRotation = Quaternion.Identity;
    private float _orthoSize = 1f;

    private Lumora.Core.Assets.RenderCameraParameters? _cameraOverride;
    private global::Godot.Environment? _cameraEnvironment;
    private global::Godot.Environment? _uiEnvironment;

    private static readonly StringName EyeCopy = "lumora_eye_copy";
    // the eye environment and world look the lens environments were built from, see TickFilming
    private int _skySeen = -1;
    private int _lookSeen = -1;
    // the base lens's colour table and auto exposure, each part holds its own
    private readonly PostLutSlot _lut = new();
    private CameraAttributesPractical? _attributes;

    private static readonly List<SubViewport> _liveViewports = new();
    private static readonly object _liveViewportLock = new();

    public static void CollectLiveViewports(List<SubViewport> into)
    {
        lock (_liveViewportLock)
        {
            for (int i = _liveViewports.Count - 1; i >= 0; i--)
            {
                var viewport = _liveViewports[i];
                if (viewport == null || !GodotObject.IsInstanceValid(viewport))
                {
                    _liveViewports.RemoveAt(i);
                    continue;
                }
                into.Add(viewport);
            }
        }
    }

    private Texture2D? _portalLeft;
    private Texture2D? _portalRight;

    public Texture2D? GodotTexture2D => _portalLeft
        ?? (_viewport != null && GodotObject.IsInstanceValid(_viewport) ? _viewport.GetTexture() : null);

    public Texture2D? RightEyeTexture2D => _portalRight;

    // for showing on the desktop window
    public SubViewport? FilmViewport => _viewport != null && GodotObject.IsInstanceValid(_viewport) ? _viewport : null;

    public bool IsValid => _portalLeft != null
        || (_viewport != null && GodotObject.IsInstanceValid(_viewport) && _viewport.IsInsideTree());

    public void SetPortalTextures(Texture2D? left, Texture2D? right)
    {
        _portalLeft = left;
        _portalRight = right;
        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport))
            return;
        ApplySize();
        _viewport.RenderTargetUpdateMode = left != null
            ? SubViewport.UpdateMode.Disabled
            : (_renderEnabled ? SubViewport.UpdateMode.Once : SubViewport.UpdateMode.Disabled);
    }

    // A PICTURE NOBODY DRAWS HOLDS NO MEMORY
    // the viewport target gets made at full size on creation drawn or not, so stay at token size till theres a draw
    // full size is kept from then on so the last picture survives -xlinka
    private static readonly Vector2I ParkedSize = new(2, 2);
    private bool _everFilmed;
    private bool _newTarget;
    private bool _waitingForDraw;
    private bool _waitingForKeep;

    private void ApplySize()
    {
        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport))
            return;
        bool parked = _portalLeft != null || (_cameraOverride.HasValue && !_everFilmed);
        var size = parked ? ParkedSize : new Vector2I(_width, _height);
        if (_viewport.Size != size)
        {
            _viewport.Size = size;
            _newTarget = true;
            DrawNewTarget();
        }
        if (_newTarget && !parked && _renderEnabled && !_waitingForDraw)
        {
            _waitingForDraw = true;
            RenderingServer.FramePreDraw += InitialiseTarget;
        }
        foreach (var part in _parts)
            PlacePart(part, parked);
    }

    // a new size is a new empty target and a UI texture only draws when its canvas changed, so without this the desktop
    // dash shows whatever shit was in that memory for a few frames on every step of a window drag. the rebuild for the
    // new size asks for its own draw when its ready - xlinka
    private void DrawNewTarget()
    {
        if (_cameraOverride.HasValue || _portalLeft != null || !_renderEnabled || _firstFrameIn > 0 || TakenOver())
            return;
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    // A parked or hidden camera can wait several frames before the first draw.
    private void InitialiseTarget()
    {
        if (GodotObject.IsInstanceValid(_viewport) && _viewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled)
            return;
        RenderingServer.FramePreDraw -= InitialiseTarget;
        _waitingForDraw = false;
        if (!GodotObject.IsInstanceValid(_viewport))
            return;
        _newTarget = false;
        if (_viewport.Disable3D || _cameraOverride is not { } camera || !Keeps(camera.Clear)
            || _cameraEnvironment == null)
            return;

        // BG_KEEP loads the 3D colour buffer even when the viewport itself clears.
        _viewport.RenderTargetClearMode = SubViewport.ClearMode.Once;
        _cameraEnvironment.BackgroundMode = global::Godot.Environment.BGMode.Color;
        _cameraEnvironment.BackgroundColor = _clearColor;
        if (!_waitingForKeep)
        {
            _waitingForKeep = true;
            RenderingServer.FramePreDraw += ResumeKeeping;
        }
    }

    private void ResumeKeeping()
    {
        RenderingServer.FramePreDraw -= ResumeKeeping;
        _waitingForKeep = false;
        if (GodotObject.IsInstanceValid(_viewport) && !_viewport.Disable3D &&
            _cameraOverride is { } camera && Keeps(camera.Clear) && _cameraEnvironment != null)
            _cameraEnvironment.BackgroundMode = global::Godot.Environment.BGMode.Keep;
    }

    public void Configure(
        int width,
        int height,
        int cullMask,
        Lumora.Core.Math.color clearColor,
        Lumora.Core.Math.float3 cameraPosition,
        Lumora.Core.Math.floatQ cameraRotation,
        float orthographicSize)
    {
        _width = System.Math.Max(1, width);
        _height = System.Math.Max(1, height);
        if (cullMask != 0)
            _cullMask = (uint)cullMask;
        _clearColor = new Color(clearColor.r, clearColor.g, clearColor.b, clearColor.a);
        _cameraPosition = new Vector3(cameraPosition.x, cameraPosition.y, cameraPosition.z);
        _cameraRotation = new Quaternion(cameraRotation.x, cameraRotation.y, cameraRotation.z, cameraRotation.w);
        _orthoSize = orthographicSize <= 0f ? 1f : orthographicSize;

        Callable.From(ApplyOnMainThread).CallDeferred();
    }

    private void ApplyOnMainThread()
    {
        var host = WorldManagerHook.Instance?.Root;
        if (host == null || !GodotObject.IsInstanceValid(host))
        {
            LumoraLogger.Warn("RenderTextureHook: no WorldManager root to host the viewport yet");
            return;
        }

        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport))
        {
            _newTarget = true;
            _viewport = new SubViewport
            {
                Name = "RenderTexture",
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
                RenderTargetClearMode = SubViewport.ClearMode.Always,
                OwnWorld3D = false,
                HandleInputLocally = false,
                Disable3D = false,
            };

            _camera = new Camera3D
            {
                Name = "CaptureCamera",
                Projection = Camera3D.ProjectionType.Orthogonal,
                Near = 0.01f,
                Far = 50f,
                PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            };
            _viewport.AddChild(_camera);
            host.AddChild(_viewport);

            var world = host.GetWorld3D();
            if (world != null)
                _viewport.World3D = world;

            lock (_liveViewportLock)
                _liveViewports.Add(_viewport);
            FirstFrame();

            // IsValid turns true here, a material applied before this bound a null
            asset?.NotifyBackingReady();
        }

        ApplySize();

        if (_cameraOverride.HasValue)
            ApplyCameraOverride(_cameraOverride.Value);
        else
            ApplyProviderFraming();

        _camera.Current = true;
    }

    private void ApplyProviderFraming()
    {
        _viewport.Disable3D = false;
        _viewport.RenderTargetClearMode = SubViewport.ClearMode.Always;
        // switching transparency makes a new target too
        if (_viewport.TransparentBg != _clearColor.A < 1f)
        {
            _viewport.TransparentBg = _clearColor.A < 1f;
            DrawNewTarget();
        }
        _viewport.Msaa3D = Viewport.Msaa.Disabled;
        _viewport.UseOcclusionCulling = false;
        _viewport.PositionalShadowAtlasSize = 2048;

        if (_cullMask != 0)
            _camera.CullMask = _cullMask;
        // never the eyes-only band, thats the wearers headless twin and this camera isnt an eye
        _camera.CullMask = Helpers.CameraHiding.Widen(_camera.CullMask) & ~(uint)Helpers.RenderHelper.EYES_ONLY_LAYER;
        _camera.Projection = Camera3D.ProjectionType.Orthogonal;
        _camera.Size = _orthoSize;
        _camera.Near = 0.01f;
        _camera.Far = 50f;
        _camera.Position = _cameraPosition;
        _camera.Quaternion = _cameraRotation;
        ApplyUiEnvironment();
    }

    private void ApplyUiEnvironment()
    {
        if (_cameraOverride.HasValue || _camera == null || !GodotObject.IsInstanceValid(_camera)
            || _viewport == null || !GodotObject.IsInstanceValid(_viewport))
            return;
        var world = _viewport.FindWorld3D();
        var source = world?.Environment ?? world?.FallbackEnvironment;
        if (source == null || !GodotObject.IsInstanceValid(source))
        {
            _camera.Environment = null;
            ReleaseUiEnvironment();
            return;
        }
        var env = _uiEnvironment ??= new global::Godot.Environment();
        // Environment setters dont emit Changed, so refresh in place when the UI draws. - xlinka
        env.CopyFromResource(source);
        env.SsaoEnabled = false;
        env.SsilEnabled = false;
        env.SsrEnabled = false;
        env.SdfgiEnabled = false;
        // the copy is only here for its light. the world's grade, the viewer's bloom and the fog belong to the room, a
        // dash or panel picture that keeps them gets graded twice on its way into the eye - xlinka
        env.TonemapMode = global::Godot.Environment.ToneMapper.Linear;
        env.TonemapExposure = 1f;
        env.TonemapWhite = 1f;
        env.AdjustmentEnabled = false;
        env.GlowEnabled = false;
        env.FogEnabled = false;
        env.VolumetricFogEnabled = false;
        if (!ReferenceEquals(_camera.Environment, env))
            _camera.Environment = env;
        SkyEnvironment.WriteAttributes(_camera, ref _attributes, null, false);
    }

    private void ReleaseUiEnvironment()
    {
        if (_uiEnvironment == null)
            return;
        if (_camera != null && GodotObject.IsInstanceValid(_camera)
            && ReferenceEquals(_camera.Environment, _uiEnvironment))
            _camera.Environment = null;
        _uiEnvironment.Dispose();
        _uiEnvironment = null;
    }

    private void ApplyCameraOverride(Lumora.Core.Assets.RenderCameraParameters p)
    {
        ReleaseUiEnvironment();
        _cameraMask = ApplyLens(_camera, _viewport, p, ref _cameraEnvironment, ref _attributes, layered: false,
            _filmingCamera?.World, _lut);
        ApplyFilmedAlone();

        _onWindow = OnWindow;
        MatchWindow(p);
        // the first camera only fills part of the picture, its own lens draws nothing and its part is laid on the canvas
        bool own = _parts.Count == 0 || _base != null;
        _viewport.Disable3D = !own;
        if (!own)
        {
            _viewport.TransparentBg = true;
            _viewport.RenderTargetClearMode = SubViewport.ClearMode.Always;
        }
    }

    // not an eye so never the eyes-only twin, unless it films as the wearer and sees what the eyes do, the twin
    // instead of the real head and no own name plate. returns the mask before the hiding groups
    private uint ApplyLens(Camera3D lens, SubViewport view, in Lumora.Core.Assets.RenderCameraParameters p,
        ref global::Godot.Environment? environment, ref CameraAttributesPractical? attributes, bool layered, World? world,
        PostLutSlot lut)
    {
        lens.Projection = p.Perspective ? Camera3D.ProjectionType.Perspective : Camera3D.ProjectionType.Orthogonal;
        lens.Fov = float.IsFinite(p.FieldOfView) ? Mathf.Clamp(p.FieldOfView, 1f, 179f) : 75f;
        lens.Size = p.OrthographicSize <= 0f ? 1f : p.OrthographicSize;
        lens.Near = System.Math.Max(0.001f, p.NearClip);
        lens.Far = System.Math.Max(lens.Near + 0.001f, p.FarClip);
        lens.Position = new Vector3(p.Position.x, p.Position.y, p.Position.z);
        lens.Quaternion = new Quaternion(p.Rotation.x, p.Rotation.y, p.Rotation.z, p.Rotation.w);
        uint mask = p.WearerView
            ? (unchecked((uint)p.CullMask) & ~(uint)(Helpers.RenderHelper.LOCAL_HEAD_LAYER | Helpers.RenderHelper.OWN_NAMEPLATE_LAYER))
                | (uint)Helpers.RenderHelper.EYES_ONLY_LAYER
            : unchecked((uint)p.CullMask) & ~(uint)Helpers.RenderHelper.EYES_ONLY_LAYER;

        // only while some occluder exists, see OcclusionGate
        view.UseOcclusionCulling = p.OcclusionCulling && Helpers.OcclusionGate.Active;
        // only per-viewport shadow switch godot has, piss poor, covers point and spot lights. the suns shadow belongs
        // to the light so a directional still casts
        view.PositionalShadowAtlasSize = p.RenderShadows ? 2048 : 0;

        bool wantsSky = p.Clear == Lumora.Core.Components.ClearMode.Skybox;
        bool keeps = Keeps(p.Clear);
        // godot clears depth every frame whatever you tell it, bloody thing, keeping the colour is the best we get
        // laid over another cameras picture keeping means see-through
        view.RenderTargetClearMode = keeps && !layered ? SubViewport.ClearMode.Never : SubViewport.ClearMode.Always;
        view.TransparentBg = keeps ? layered || _clearColor.A < 1f : !wantsSky && p.BackgroundColor.a < 1f;
        lens.Environment = BuildCameraEnvironment(p, ref environment, layered, world, lut, lens, ref attributes);
        return mask;
    }

    private static bool Keeps(Lumora.Core.Components.ClearMode clear)
        => clear is Lumora.Core.Components.ClearMode.DepthOnly or Lumora.Core.Components.ClearMode.Nothing;

    // a sky swap or the viewer's stack moves every lens, a world's look only the ones with post on
    private void RefreshEnvironments()
    {
        int sky = SkyEnvironment.Version, look = WorldLook.Version;
        bool skyMoved = sky != _skySeen;
        bool lookMoved = look != _lookSeen;
        _skySeen = sky;
        _lookSeen = look;
        if (!skyMoved && !(lookMoved && FilmsPost()))
            return;
        if (_cameraOverride is { } own && _camera != null && GodotObject.IsInstanceValid(_camera))
            _camera.Environment = BuildCameraEnvironment(own, ref _cameraEnvironment, false, _filmingCamera?.World, _lut,
                _camera, ref _attributes);
        foreach (var part in _parts)
        {
            if (ReferenceEquals(part, _base) || part.Lens == null || !GodotObject.IsInstanceValid(part.Lens))
                continue;
            part.Lens.Environment = BuildCameraEnvironment(part.P, ref part.Environment, true, part.Owner.World, part.Lut,
                part.Lens, ref part.Attributes);
        }
    }

    private bool FilmsPost()
    {
        if (_cameraOverride is { PostProcessing: true })
            return true;
        foreach (var part in _parts)
        {
            if (part.P.PostProcessing)
                return true;
        }
        return false;
    }

    private bool _onWindow;

    private bool OnWindow => asset != null && ReferenceEquals(Lumora.Core.Photos.DesktopFeed.Shown, asset);

    private void MatchWindow(in Lumora.Core.Assets.RenderCameraParameters p)
    {
        var window = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root;
        if (_onWindow && window != null)
        {
            _viewport.Msaa3D = window.Msaa3D;
            _viewport.ScreenSpaceAA = window.ScreenSpaceAA;
            _viewport.UseDebanding = window.UseDebanding;
            return;
        }
        _viewport.Msaa3D = p.Msaa ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
        _viewport.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        _viewport.UseDebanding = false;
    }

    // requested mask before the hiding groups' bits are added or dropped for this camera. those change, TickFilming
    // rechecks each frame
    private uint _cameraMask;
    private int _hidingSeen = -1;
    private int _ownHidingSeen = -1;

    private int OwnHiding => (_filmingCamera?.Hook as CameraHook)?.HidingIndex ?? -1;

    private bool FilmedAloneChanged
        => _hidingSeen != Helpers.CameraHiding.Version || _ownHidingSeen != OwnHiding;

    private int _occlusionSeen = -1;

    // the first occluder in or the last one out flips every camera asking for occlusion
    private void ApplyOcclusion()
    {
        _occlusionSeen = Helpers.OcclusionGate.Version;
        bool any = Helpers.OcclusionGate.Active;
        if (_cameraOverride is { } own && _viewport != null && GodotObject.IsInstanceValid(_viewport))
        {
            bool on = own.OcclusionCulling && any;
            if (_viewport.UseOcclusionCulling != on)
                _viewport.UseOcclusionCulling = on;
        }
        foreach (var part in _parts)
        {
            if (part.View == null || !GodotObject.IsInstanceValid(part.View))
                continue;
            bool on = part.P.OcclusionCulling && any;
            if (part.View.UseOcclusionCulling != on)
                part.View.UseOcclusionCulling = on;
        }
    }

    private void ApplyFilmedAlone()
    {
        _hidingSeen = Helpers.CameraHiding.Version;
        _ownHidingSeen = OwnHiding;
        if (_camera != null && GodotObject.IsInstanceValid(_camera))
            _camera.CullMask = Helpers.CameraHiding.ViewMask(_cameraMask, _ownHidingSeen);
    }

    // post on films the camera's own world as it looks where the camera stands, its PostProcessing and zones there, so a
    // photo looks like the place it was taken. a sky camera with post and reflections copies the eye's environment for
    // its sky, light and the viewer's stack, the others each build one and borrow the world's Sky resource -xlinka
    private global::Godot.Environment? BuildCameraEnvironment(in Lumora.Core.Assets.RenderCameraParameters p,
        ref global::Godot.Environment? held, bool layered, World? world, PostLutSlot lut, Camera3D lens,
        ref CameraAttributesPractical? attributes)
    {
        bool wantsSky = p.Clear == Lumora.Core.Components.ClearMode.Skybox;
        var grade = p.PostProcessing ? WorldLook.GradeAt(world, new Vector3(p.Position.x, p.Position.y, p.Position.z), lut) : null;
        // a studio-lit picture is lit for itself, the place's exposure and focus have nothing to do with it. a camera
        // blurs by depth wherever it is, a headset only stops the eye's own
        SkyEnvironment.WriteAttributes(lens, ref attributes, p.StudioLight ? null : grade, true);
        if (wantsSky && p.PostProcessing && !p.StudioLight && p.ScreenSpaceReflections && SkyEnvironment.EyeEnvironment is { } eye)
        {
            var copy = held ??= new global::Godot.Environment();
            copy.CopyFromResource(eye);
            copy.SetMeta(EyeCopy, true);
            // indirect light only knows the camera's own picture, same as every other camera
            copy.SsilEnabled = false;
            SkyEnvironment.WriteGradeOrLinear(copy, grade);
            return copy;
        }

        // a copy carries the eye's fog, glow levels and the rest, the build below only sets its own share
        if (held != null && held.HasMeta(EyeCopy))
            held = null;
        var env = held ??= new global::Godot.Environment();
        env.Sky = null;
        env.AmbientLightSource = global::Godot.Environment.AmbientSource.Bg;
        env.ReflectedLightSource = global::Godot.Environment.ReflectionSource.Bg;

        if (wantsSky)
        {
            env.BackgroundMode = global::Godot.Environment.BGMode.Sky;
            env.Sky = SkyEnvironment.CurrentSky;
        }
        else if (p.Clear == Lumora.Core.Components.ClearMode.Color)
        {
            env.BackgroundMode = global::Godot.Environment.BGMode.Color;
            env.BackgroundColor = new Color(
                p.BackgroundColor.r, p.BackgroundColor.g, p.BackgroundColor.b, p.BackgroundColor.a);
        }
        else if (layered)
        {
            // over another cameras picture, see-through where it draws nothing
            env.BackgroundMode = global::Godot.Environment.BGMode.Color;
            env.BackgroundColor = new Color(0f, 0f, 0f, 0f);
        }
        else
        {
            // DepthOnly and Nothing on their own keep whatever the last frame left where nothing draws now
            env.BackgroundMode = global::Godot.Environment.BGMode.Keep;
        }

        // post on uses the users stack same as the view so a photo looks like the world it was taken in. off is a raw
        // linear read of the scene
        if (p.PostProcessing)
        {
            SkyEnvironment.WritePost(env, grade);
            if (!p.ScreenSpaceReflections)
                env.SsrEnabled = false;
        }
        else
        {
            env.TonemapMode = global::Godot.Environment.ToneMapper.Linear;
            env.GlowEnabled = false;
            env.SsaoEnabled = false;
            env.SsrEnabled = false;
            env.AdjustmentEnabled = false;
        }
        env.SsilEnabled = false;

        if (p.StudioLight)
            LightStudio(env, p, wantsSky);

        return env;
    }

    private void LightStudio(global::Godot.Environment env, in Lumora.Core.Assets.RenderCameraParameters p, bool wantsSky)
    {
        env.GlowEnabled = false;
        env.SsaoEnabled = false;
        env.SsrEnabled = false;
        env.SsilEnabled = false;
        // the world's own sky is the background, an environment holds only one sky
        if (wantsSky)
        {
            env.AmbientLightSource = global::Godot.Environment.AmbientSource.Color;
            env.AmbientLightColor = new Color(0.55f, 0.55f, 0.58f);
            env.AmbientLightEnergy = 1f;
            return;
        }
        var basis = new Basis(new Quaternion(p.Rotation.x, p.Rotation.y, p.Rotation.z, p.Rotation.w));
        var material = _studioMaterial ??= new ShaderMaterial { Shader = StudioShader };
        material.SetShaderParameter("key_direction", (basis * new Vector3(-0.55f, 0.65f, 0.55f)).Normalized());
        material.SetShaderParameter("rim_direction", (basis * new Vector3(0.6f, 0.45f, -0.65f)).Normalized());
        _studioSky ??= new Sky
        {
            SkyMaterial = material,
            ProcessMode = Sky.ProcessModeEnum.Quality,
            RadianceSize = Sky.RadianceSizeEnum.Size64,
        };
        env.Sky = _studioSky;
        env.AmbientLightSource = global::Godot.Environment.AmbientSource.Sky;
        env.AmbientLightSkyContribution = 1f;
        env.AmbientLightEnergy = 1f;
        env.ReflectedLightSource = global::Godot.Environment.ReflectionSource.Sky;
    }

    private ShaderMaterial? _studioMaterial;
    private Sky? _studioSky;
    private static Shader? _studioShader;

    private static Shader StudioShader => _studioShader ??= new Shader
    {
        Code = @"shader_type sky;
uniform vec3 key_direction = vec3(0.0, 1.0, 0.0);
uniform vec3 rim_direction = vec3(0.0, 1.0, 0.0);
uniform vec3 key_color = vec3(2.7, 2.62, 2.55);
uniform vec3 rim_color = vec3(3.0, 3.05, 3.2);
uniform vec3 top_color = vec3(0.38, 0.39, 0.42);
uniform vec3 bottom_color = vec3(0.05, 0.05, 0.06);

void sky() {
	vec3 d = normalize(EYEDIR);
	vec3 fill = mix(bottom_color, top_color, smoothstep(-0.7, 0.8, d.y));
	float key = smoothstep(0.72, 0.94, dot(d, key_direction));
	float rim = smoothstep(0.82, 0.95, dot(d, rim_direction));
	COLOR = fill + key_color * key + rim_color * rim;
}
",
    };

    // the texture viewport only takes the first camera in Depth order if it covers the whole frame, the rest
    // composite from private viewports in Depth order and whatever nothing covers stays transparent - xlinka
    private sealed class Part
    {
        public Lumora.Core.Components.Camera Owner = null!;
        public Lumora.Core.Assets.RenderCameraParameters P;
        public int Order;
        public SubViewport? View;
        public Camera3D? Lens;
        public TextureRect? Picture;
        public global::Godot.Environment? Environment;
        public readonly PostLutSlot Lut = new();
        public CameraAttributesPractical? Attributes;
        public uint Mask;
        public int HidingSeen = -1;
        public int OwnHidingSeen = -1;
    }

    private readonly List<Part> _parts = new();
    private static int _partOrder;
    private Part? _base;

    internal int LaidParts => _parts.Count - (_base != null ? 1 : 0);

    public void SetPart(Lumora.Core.Components.Camera owner, Lumora.Core.Assets.RenderCameraParameters? parameters)
    {
        var part = _parts.Find(p => ReferenceEquals(p.Owner, owner));
        if (parameters == null)
        {
            if (part == null)
                return;
            _parts.Remove(part);
            FreePart(part);
        }
        else
        {
            if (part == null)
                _parts.Add(part = new Part { Owner = owner, Order = ++_partOrder });
            part.P = parameters.Value;
        }
        ApplyParts();
    }

    private static bool Whole(Lumora.Core.Math.Rect? area)
        => area is not { } r || (Mathf.Abs(r.x) < 1e-4f && Mathf.Abs(r.y) < 1e-4f
            && Mathf.Abs(r.width - 1f) < 1e-4f && Mathf.Abs(r.height - 1f) < 1e-4f);

    private void ApplyParts()
    {
        for (int i = _parts.Count - 1; i >= 0; i--)
        {
            if (_parts[i].Owner.IsDestroyed)
            {
                FreePart(_parts[i]);
                _parts.RemoveAt(i);
            }
        }
        _parts.Sort(static (a, b) => a.P.Depth != b.P.Depth ? a.P.Depth.CompareTo(b.P.Depth) : a.Order.CompareTo(b.Order));
        var first = _parts.Count > 0 ? _parts[0] : null;
        _base = first != null && Whole(first.P.Viewport) ? first : null;
        if (first == null)
        {
            SetFilmingCamera(null);
            SetCameraOverride(null);
        }
        else
        {
            SetFilmingCamera(first.Owner);
            SetCameraOverride(first.P);
        }
        Callable.From(LayParts).CallDeferred();
    }

    // main thread only
    private void LayParts()
    {
        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport))
            return;
        bool parked = _portalLeft != null || (_cameraOverride.HasValue && !_everFilmed);
        foreach (var part in _parts)
        {
            if (ReferenceEquals(part, _base))
            {
                FreePart(part);
                continue;
            }
            if (part.View == null || !GodotObject.IsInstanceValid(part.View))
            {
                part.View = new SubViewport
                {
                    Name = "CameraPart",
                    RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
                    RenderTargetClearMode = SubViewport.ClearMode.Always,
                    OwnWorld3D = false,
                    HandleInputLocally = false,
                };
                part.Lens = new Camera3D { Name = "PartCamera", PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
                part.View.AddChild(part.Lens);
                part.Picture = new TextureRect
                {
                    Name = "CameraPartPicture",
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.Scale,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                _viewport.AddChild(part.View);
                _viewport.AddChild(part.Picture);
                part.Picture.Texture = part.View.GetTexture();
                part.Lens.Current = true;
                part.HidingSeen = -1;
            }
            part.Mask = ApplyLens(part.Lens!, part.View, part.P, ref part.Environment, ref part.Attributes, layered: true,
                part.Owner.World, part.Lut);
            part.View.Msaa3D = part.P.Msaa ? Viewport.Msaa.Msaa2X : Viewport.Msaa.Disabled;
            HidePart(part);
            PlacePart(part, parked);
            // drawn in Depth order, the last child draws last
            _viewport.MoveChild(part.Picture!, _viewport.GetChildCount() - 1);
            FilmPart(part);
        }
    }

    private void PlacePart(Part part, bool parked)
    {
        if (part.View == null || !GodotObject.IsInstanceValid(part.View) || part.Picture == null)
            return;
        var area = part.P.Viewport ?? Lumora.Core.Math.Rect.UnitRect;
        float x = Mathf.Clamp(area.x, 0f, 1f), y = Mathf.Clamp(area.y, 0f, 1f);
        float w = Mathf.Clamp(area.width, 0f, 1f - x), h = Mathf.Clamp(area.height, 0f, 1f - y);
        int width = parked ? ParkedSize.X : _width, height = parked ? ParkedSize.Y : _height;
        var size = new Vector2I(System.Math.Max(1, (int)Mathf.Round(w * width)), System.Math.Max(1, (int)Mathf.Round(h * height)));
        if (part.View.Size != size)
            part.View.Size = size;
        part.Picture.Position = new Vector2(x * width, (1f - y - h) * height);
        part.Picture.Size = new Vector2(w * width, h * height);
        part.Picture.Visible = w > 0f && h > 0f;
    }

    private void HidePart(Part part)
    {
        int own = (part.Owner.Hook as CameraHook)?.HidingIndex ?? -1;
        part.HidingSeen = Helpers.CameraHiding.Version;
        part.OwnHidingSeen = own;
        if (part.Lens != null && GodotObject.IsInstanceValid(part.Lens))
            part.Lens.CullMask = Helpers.CameraHiding.ViewMask(part.Mask, own);
    }

    private static bool PartLive(Part part)
        => !part.Owner.IsDestroyed && part.Owner.Enabled && part.Owner.Slot is { IsActive: true };

    private void FilmPart(Part part)
    {
        if (part.View == null || !GodotObject.IsInstanceValid(part.View))
            return;
        bool film = _filmingNow && PartLive(part);
        var mode = film ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (part.View.RenderTargetUpdateMode != mode && !(mode == SubViewport.UpdateMode.Disabled
            && part.View.RenderTargetUpdateMode == SubViewport.UpdateMode.Once))
            part.View.RenderTargetUpdateMode = mode;
    }

    private static void FreePart(Part part)
    {
        if (part.View != null && GodotObject.IsInstanceValid(part.View))
            part.View.QueueFree();
        if (part.Picture != null && GodotObject.IsInstanceValid(part.Picture))
            part.Picture.QueueFree();
        part.View = null;
        part.Lens = null;
        part.Picture = null;
        part.Environment = null;
    }

    public void SetCameraOverride(Lumora.Core.Assets.RenderCameraParameters? parameters)
    {
        _cameraOverride = parameters;
        Callable.From(ApplyOnMainThread).CallDeferred();
        Callable.From(ApplyRenderEnabled).CallDeferred();
    }

    public void SetRenderEnabled(bool enabled)
    {
        _renderEnabled = enabled;
        Callable.From(ApplyRenderEnabled).CallDeferred();
    }

    private void ApplyRenderEnabled()
    {
        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport)) return;
        if (_cameraOverride.HasValue)
        {
            Filming(true);
            bool was = _filmingNow;
            _filmingNow = _renderEnabled && WantsFilm();
            ReportFilming(_filmingNow);
            RefreshHiding();
            if (_filmingNow && !was)
                _filmFrom = global::Godot.Engine.GetFramesDrawn();
            if (_filmingNow)
                _everFilmed = true;
            ApplySize();
            _viewport.RenderTargetUpdateMode = _filmingNow ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
            return;
        }
        Filming(false);
        ApplySize();
        _viewport.RenderTargetUpdateMode = _renderEnabled ? SubViewport.UpdateMode.Once : SubViewport.UpdateMode.Disabled;
    }

    private Lumora.Core.Components.Camera? _filmingCamera;
    private bool _filmingNow;
    // frame count when filming last started. till a draw passes the texture still holds its old picture since a
    // camera that was off keeps its last frame, so the window waits for it
    private long _filmFrom;

    public bool PictureCurrent => _filmingNow && global::Godot.Engine.GetFramesDrawn() > _filmFrom;
    private bool _registeredFilming;
    // ignore the camera rendering into it, it holds the texture too
    private readonly TextureViewers _viewers = new() { IgnoreHolder = static holder => holder is Lumora.Core.Components.Camera };

    // steps between this camera and an eye watching what it films, 0 when watched directly
    private int _watchDepth = int.MaxValue;

    int IViewCapture.Depth => _filmingNow && _cameraOverride.HasValue ? _watchDepth : int.MaxValue;

    float IViewCapture.Share(in Vector3 centre, float radius, uint layers, object? asker)
    {
        if (ReferenceEquals(asker, this) || !_filmingNow || !_cameraOverride.HasValue
            || _camera == null || !GodotObject.IsInstanceValid(_camera) || !_camera.IsInsideTree()
            || (_camera.CullMask & layers) == 0)
            return 0f;
        return TextureViewers.ShareIn(_camera.GetCameraTransform(), _camera.GetCameraProjection(), _camera.Far, centre, radius);
    }

    void IViewCapture.AddStreamViews(List<TextureStreamView> into)
    {
        if (_filmingNow && _cameraOverride.HasValue)
            CameraViews(into, drawingOnly: true);
    }

    // a shot films every live part whether it was drawing or not
    private void ShotViews(List<TextureStreamView> into) => CameraViews(into, drawingOnly: false);

    private void CameraViews(List<TextureStreamView> into, bool drawingOnly)
    {
        if (_camera != null && GodotObject.IsInstanceValid(_camera) && _camera.IsInsideTree()
            && _viewport != null && GodotObject.IsInstanceValid(_viewport))
            TextureStreaming.AddCamera(into, _camera, _viewport.Size.Y);
        foreach (var part in _parts)
        {
            if (ReferenceEquals(part, _base) || part.Lens == null || part.View == null || !GodotObject.IsInstanceValid(part.Lens)
                || !GodotObject.IsInstanceValid(part.View) || !part.Lens.IsInsideTree())
                continue;
            if (drawingOnly ? part.View.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled : !PartLive(part))
                continue;
            TextureStreaming.AddCamera(into, part.Lens, part.View.Size.Y);
        }
    }

    float IViewCapture.GlassPixels(in Transform3D glass, Vector2 size, uint layers, object? asker)
    {
        if (ReferenceEquals(asker, this) || !_filmingNow || !_cameraOverride.HasValue
            || _camera == null || !GodotObject.IsInstanceValid(_camera) || !_camera.IsInsideTree()
            || _viewport == null || !GodotObject.IsInstanceValid(_viewport) || (_camera.CullMask & layers) == 0)
            return 0f;
        return Mathf.Max(0f, Helpers.MirrorCaptureMath.GlassPixels(_camera.GetCameraTransform(), _camera.GetCameraProjection(),
            glass, size, new Vector2(_viewport.Size.X, _viewport.Size.Y), 0f, out _));
    }
    private static readonly List<RenderTextureHook> _filming = new();
    private static bool _filmTicking;

    public void SetFilmingCamera(Lumora.Core.Components.Camera? camera)
    {
        if (ReferenceEquals(_filmingCamera, camera))
            return;
        _filmingCamera = camera;
        _viewers.Forget();
    }

    private void Filming(bool on)
    {
        if (on == _registeredFilming)
            return;
        _registeredFilming = on;
        _viewers.Self = this;
        TextureViewers.Watch(this, on);
        if (on)
        {
            _filming.Add(this);
            EnsureTicking();
        }
        else
        {
            _filming.Remove(this);
        }
    }

    // A NEW TEXTURE'S FIRST PICTURE
    // a first picture makes the viewport keep full buffers for good, so wait a few frames and draw only if not taken over -xlinka
    private const int FirstFrameDelay = 3;
    private int _firstFrameIn;
    private static readonly List<RenderTextureHook> _firstFrames = new();

    private void FirstFrame()
    {
        if (_firstFrameIn > 0)
            return;
        _firstFrameIn = FirstFrameDelay;
        _firstFrames.Add(this);
        EnsureTicking();
    }

    private static void EnsureTicking()
    {
        if (!_filmTicking && global::Godot.Engine.GetMainLoop() is SceneTree tree)
        {
            _filmTicking = true;
            tree.ProcessFrame += TickFilming;
        }
    }

    private bool TakenOver()
    {
        if (_cameraOverride.HasValue || _portalLeft != null)
            return true;
        if ((asset as Asset)?.Owner is not Lumora.Core.Assets.IAssetProvider provider)
            return false;
        try
        {
            foreach (var reference in provider.References)
            {
                if (TextureViewers.OwnerOf(reference) is Lumora.Core.Components.Camera or Lumora.Core.Components.PlanarView)
                    return true;
            }
        }
        catch (System.InvalidOperationException)
        {
        }
        return false;
    }

    // still frames keep the camera counted as filming this many frames, the Once draw lands within them
    private const int StillHoldFrames = 3;
    private int _stillHold;

    // CameraHiding hands bits round between cameras by who films, so every camera says each frame and a still says
    // before its draw
    private void ReportFilming(bool film)
    {
        bool on = film || _stillHold > 0;
        if (_stillHold > 0)
            _stillHold--;
        Helpers.CameraHiding.SetFilming(OwnHiding, on);
        foreach (var part in _parts)
        {
            if (ReferenceEquals(part, _base))
                continue;
            Helpers.CameraHiding.SetFilming((part.Owner.Hook as CameraHook)?.HidingIndex ?? -1, on && PartLive(part));
        }
    }

    // masks follow a table change before this frame draws, not a frame late with the wrong things in shot
    private void RefreshHiding()
    {
        if (FilmedAloneChanged)
            ApplyFilmedAlone();
        foreach (var part in _parts)
        {
            if (ReferenceEquals(part, _base) || part.View == null)
                continue;
            if (part.HidingSeen != Helpers.CameraHiding.Version || part.OwnHidingSeen != ((part.Owner.Hook as CameraHook)?.HidingIndex ?? -1))
                HidePart(part);
        }
    }

    // main thread, before every frame's draw
    private static void TickFilming()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("RenderTextureHook.Filming");
        int hidingAtStart = Helpers.CameraHiding.Version;
        for (int i = _firstFrames.Count - 1; i >= 0; i--)
        {
            var hook = _firstFrames[i];
            if (--hook._firstFrameIn > 0)
                continue;
            _firstFrames.RemoveAt(i);
            var viewport = hook._viewport;
            if (viewport != null && GodotObject.IsInstanceValid(viewport) && hook._renderEnabled && !hook.TakenOver()
                && viewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled)
                viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }

        for (int i = _filming.Count - 1; i >= 0; i--)
        {
            var hook = _filming[i];
            var viewport = hook._viewport;
            if (viewport == null || !GodotObject.IsInstanceValid(viewport) || !hook._cameraOverride.HasValue)
            {
                hook._registeredFilming = false;
                TextureViewers.Watch(hook, false);
                _filming.RemoveAt(i);
                hook.ReportFilming(false);
                continue;
            }
            if (hook.FilmedAloneChanged)
                hook.ApplyFilmedAlone();
            if (hook._occlusionSeen != Helpers.OcclusionGate.Version)
                hook.ApplyOcclusion();
            hook.RefreshEnvironments();
            foreach (var part in hook._parts)
            {
                if (ReferenceEquals(part, hook._base) || part.View == null)
                    continue;
                if (part.HidingSeen != Helpers.CameraHiding.Version || part.OwnHidingSeen != ((part.Owner.Hook as CameraHook)?.HidingIndex ?? -1))
                    hook.HidePart(part);
                hook.FilmPart(part);
            }
            if (hook._onWindow != hook.OnWindow)
            {
                hook._onWindow = !hook._onWindow;
                hook.MatchWindow(hook._cameraOverride.Value);
            }
            bool film = hook._renderEnabled && hook.WantsFilm();
            if (film)
                hook.NoteViewpoints();
            hook.ReportFilming(film);
            if (film == hook._filmingNow)
                continue;
            hook._filmingNow = film;
            if (film)
                hook._filmFrom = global::Godot.Engine.GetFramesDrawn();
            if (film && !hook._everFilmed)
            {
                hook._everFilmed = true;
                hook.ApplySize();
            }
            if (!film && viewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Once)
                continue;
            viewport.RenderTargetUpdateMode = film ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        }

        if (Helpers.CameraHiding.Version != hidingAtStart)
        {
            foreach (var hook in _filming)
                hook.RefreshHiding();
        }
    }

    private bool WantsFilm()
    {
        _watchDepth = int.MaxValue;
        var camera = _filmingCamera;
        foreach (var part in _parts)
        {
            if (PartLive(part))
            {
                camera = part.Owner;
                break;
            }
        }
        if (camera == null)
            return Watched(0);
        if (camera.IsDestroyed || !camera.Enabled || camera.Slot is not { IsActive: true })
            return false;
        // on the desktop window it counts as watched whether or not its screen is in view
        if (OnWindow)
            return Watched(0);
        var world = camera.World;
        if (world == null || world.Focus == World.WorldFocus.Background)
            return false;
        if (camera.ShowPrivateUI.Value || world.IsUserspace || camera.Slot.IsUnderLocalUser)
            return Watched(0);
        if (!_viewers.InView(asset))
            return false;
        return Watched(_viewers.Depth);
    }

    // avatars a filming camera shows keep their full pose rate, see AvatarViewLod
    private void NoteViewpoints()
    {
        if (_parts.Count == 0)
        {
            Note(_filmingCamera);
            return;
        }
        foreach (var part in _parts)
        {
            if (PartLive(part))
                Note(part.Owner);
        }

        static void Note(Lumora.Core.Components.Camera? camera)
        {
            if (camera?.Slot is not { IsDestroyed: false } slot || camera.World == null)
                return;
            Lumora.Core.Components.Avatar.AvatarViewLod.NoteViewpoint(camera.World, slot.GlobalPosition,
                camera.ViewRotation * Lumora.Core.Math.float3.Backward);
        }
    }

    private bool Watched(int depth)
    {
        _watchDepth = depth;
        return true;
    }

    public void RequestRender()
    {
        if (!_renderEnabled) return;
        Callable.From(ApplyRequestRender).CallDeferred();
    }

    private void ApplyRequestRender()
    {
        if (!_renderEnabled || _viewport == null || !GodotObject.IsInstanceValid(_viewport)) return;
        // UpdateMode.Once renders one frame then reverts to no updates by itself, that frame stays on the texture
        // until the next request -xlinka
        ApplyUiEnvironment();
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    public System.Threading.Tasks.Task<byte[]?> CaptureAsync(ImageEncoding encoding, float quality)
    {
        var done = new System.Threading.Tasks.TaskCompletionSource<byte[]?>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        Callable.From(() => BeginCapture(done, encoding, quality)).CallDeferred();
        return done.Task;
    }

    public System.Threading.Tasks.Task<PixelFrame?> CaptureRawAsync()
    {
        var done = new System.Threading.Tasks.TaskCompletionSource<PixelFrame?>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        Callable.From(() => AfterNextFrame(done, ReadRaw)).CallDeferred();
        return done.Task;
    }

    private void BeginCapture(System.Threading.Tasks.TaskCompletionSource<byte[]?> done, ImageEncoding encoding, float quality)
        => AfterNextFrame(done, () => ReadImage(encoding, quality));

    // textures the shot needs sharper stream up first, a camera made for one shot hasn't been seen by the streaming sweep yet
    private void AfterNextFrame<T>(System.Threading.Tasks.TaskCompletionSource<T?> done, System.Func<T?> read) where T : class
        => TextureStreaming.WhenSharp(() => FilmNextFrame(done, read), ShotViews);

    private void FilmNextFrame<T>(System.Threading.Tasks.TaskCompletionSource<T?> done, System.Func<T?> read) where T : class
    {
        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport))
        {
            done.TrySetResult(null);
            return;
        }
        if (!_everFilmed && _portalLeft == null)
        {
            _everFilmed = true;
            ApplySize();
        }
        // a camera sitting out of the hiding table takes its groups back before the still is drawn
        _stillHold = StillHoldFrames;
        ReportFilming(true);
        RefreshHiding();
        if (_viewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Always)
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        foreach (var part in _parts)
        {
            if (part.View != null && GodotObject.IsInstanceValid(part.View) && PartLive(part)
                && part.View.RenderTargetUpdateMode != SubViewport.UpdateMode.Always)
                part.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
        // a still of the wearers own body needs it in the lights, ShadowBudget keeps it out while nothing films it
        if (_camera != null && GodotObject.IsInstanceValid(_camera)
            && (_camera.CullMask & (uint)Helpers.RenderHelper.LOCAL_HEAD_LAYER) != 0)
            ShadowBudget.FilmLocalHead();
        int drawn = 0;
        void Drawn()
        {
            using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("RenderTextureHook.Drawn");
            if (++drawn < 2)
                return;
            RenderingServer.FramePostDraw -= Drawn;
            done.TrySetResult(read());
        }
        RenderingServer.FramePostDraw += Drawn;
        // with no window drawing, headless or minimised, the frame never comes and the photo would hold its camera open forever
        var tree = _viewport.GetTree();
        if (tree != null)
        {
            tree.CreateTimer(DrawPatience, processAlways: true, processInPhysics: false, ignoreTimeScale: true).Timeout += () =>
            {
                if (done.Task.IsCompleted)
                    return;
                RenderingServer.FramePostDraw -= Drawn;
                done.TrySetResult(null);
            };
        }
    }

    private const double DrawPatience = 5.0;

    private PixelFrame? ReadRaw()
    {
        try
        {
            if (_viewport == null || !GodotObject.IsInstanceValid(_viewport))
                return null;
            var image = _viewport.GetTexture()?.GetImage();
            if (image == null || image.IsEmpty())
                return null;
            if (image.GetFormat() != Image.Format.Rgba8)
                image.Convert(Image.Format.Rgba8);
            return new PixelFrame(image.GetWidth(), image.GetHeight(), image.GetData());
        }
        catch (System.Exception ex)
        {
            LumoraLogger.Warn($"RenderTextureHook: photo read failed: {ex.Message}");
            return null;
        }
    }

    public static byte[]? EncodeLosslessWebp(byte[] rgba, int width, int height)
    {
        using var image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, rgba);
        var data = image.SaveWebpToBuffer(false);
        return data is { Length: > 0 } ? data : null;
    }

    // encodes raw RGBA into an image file, for photos stitched from several frames
    public static byte[]? Encode(byte[] rgba, int width, int height, ImageEncoding encoding, float quality)
    {
        var image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, rgba);
        if (encoding != ImageEncoding.Png)
            image.Convert(Image.Format.Rgb8);
        float q = System.Math.Clamp(quality, 0.05f, 1f);
        byte[] data = encoding switch
        {
            ImageEncoding.Png => image.SavePngToBuffer(),
            ImageEncoding.Jpg => image.SaveJpgToBuffer(q),
            _ => image.SaveWebpToBuffer(true, q),
        };
        return data is { Length: > 0 } ? data : null;
    }

    // frame comes back in the renderers format, half floats on Forward+, and the encoders want 8 bits
    private byte[]? ReadImage(ImageEncoding encoding, float quality)
    {
        try
        {
            if (_viewport == null || !GodotObject.IsInstanceValid(_viewport))
                return null;
            var image = _viewport.GetTexture()?.GetImage();
            if (image == null || image.IsEmpty())
                return null;
            var format = encoding == ImageEncoding.Png ? Image.Format.Rgba8 : Image.Format.Rgb8;
            if (image.GetFormat() != format)
                image.Convert(format);
            float q = System.Math.Clamp(quality, 0.05f, 1f);
            byte[] data = encoding switch
            {
                ImageEncoding.Png => image.SavePngToBuffer(),
                ImageEncoding.Jpg => image.SaveJpgToBuffer(q),
                _ => image.SaveWebpToBuffer(true, q),
            };
            return data is { Length: > 0 } ? data : null;
        }
        catch (System.Exception ex)
        {
            LumoraLogger.Warn($"RenderTextureHook: photo read failed: {ex.Message}");
            return null;
        }
    }

    public void UploadData(byte[] pixels, int width, int height, bool hasMipmaps) { }

    // viewport is built synchronously in Configure, nothing to wait on -xlinka
    public System.Threading.Tasks.Task WaitForUploadAsync() => System.Threading.Tasks.Task.CompletedTask;

    public void SetWrapMode(TextureWrapMode wrapU, TextureWrapMode wrapV) { }

    public override void Unload()
    {
        if (_waitingForDraw)
            RenderingServer.FramePreDraw -= InitialiseTarget;
        if (_waitingForKeep)
            RenderingServer.FramePreDraw -= ResumeKeeping;
        _waitingForDraw = false;
        _waitingForKeep = false;
        Filming(false);
        TextureViewers.Watch(this, false);
        foreach (var part in _parts)
            FreePart(part);
        _parts.Clear();
        _base = null;
        _firstFrames.Remove(this);
        _firstFrameIn = 0;
        _filmingCamera = null;
        _viewers.Forget();
        ReleaseUiEnvironment();
        if (_viewport != null && GodotObject.IsInstanceValid(_viewport))
        {
            lock (_liveViewportLock)
                _liveViewports.Remove(_viewport);
            _viewport.QueueFree();
        }
        _viewport = null!;
        _camera = null!;
        _cameraEnvironment = null;
        _studioSky = null;
        _studioMaterial = null;
    }
}
