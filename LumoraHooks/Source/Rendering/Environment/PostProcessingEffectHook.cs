// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// a quad just past the near clip of the viewer's own camera, moved there each frame late in the frame, on the eyes'
// layer so mirrors, portals, cameras and probes never see it. it draws first of the see-through pass so see-through
// things and every panel land on top of it as they are. it wears our own copy of the material at the lowest
// priority, the material itself keeps its queue for anything else wearing it - xlinka
[ImplementableHook(typeof(PostProcessingEffect))]
public sealed partial class PostProcessingEffectHook : ComponentHook<PostProcessingEffect>
{
    private const int EffectPriority = -128;
    // twice the near clip away and this many times that distance out each way, past 80 degrees off axis, so a canted or
    // wide headset eye never finds its edge
    private const float Reach = 8f;
    // ahead of every other see-through surface, Order steps between effects
    private const float FirstSort = -100000f;
    // driven values and late textures reach the material without always touching this component, so the copy looks again
    // a few times a second
    private const int ResyncFrames = 15;

    private static QuadMesh? _sharedQuad;

    private EffectQuad? _quad;
    private Material? _drawn;
    private Shader? _shader;
    private StringName[] _uniforms = System.Array.Empty<StringName>();
    private bool _stale = true;
    private int _resync;

    // written by ApplyChanges, read by the quad's frame, both on the main thread
    private World? _world;
    private MaterialAsset? _asset;
    private bool _wanted;
    private int _order;
    // a zone on the same slot keeps it to where the zone reaches
    private PostProcessingZoneHook? _zone;
    private bool _personal;
    private bool _allowed = true;
    private int _rulesSeen = -1;

    public static IHook<PostProcessingEffect> Constructor() => new PostProcessingEffectHook();

    public override void Initialize()
    {
        base.Initialize();
        _sharedQuad ??= new QuadMesh { Size = new Vector2(2f, 2f) };
        // always processing, a background world stops its own nodes and the quad has to hide itself there. top level so
        // the world's own transforms never move it, late so the cameras have moved first
        _quad = new EffectQuad(this)
        {
            Name = "PostProcessingEffect",
            Mesh = _sharedQuad,
            TopLevel = true,
            ProcessPriority = 1000,
            Layers = (uint)Helpers.RenderHelper.EYES_ONLY_LAYER,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            IgnoreOcclusionCulling = true,
            Visible = false,
            ProcessMode = Node.ProcessModeEnum.Always,
        };
        attachedNode.AddChild(_quad);
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (Owner == null)
            return;
        _world = Owner.World;
        _asset = Owner.Material.Asset;
        _order = Owner.Order.Value;
        _wanted = Owner.Enabled && Owner.Slot?.IsActive == true && _asset != null;
        _zone = Owner.Slot?.GetComponent<PostProcessingZone>()?.Hook as PostProcessingZoneHook;
        _personal = WorldEffectRules.IsPersonal(Owner);
        _rulesSeen = -1;
        // a material edit lands here through its reference
        _stale = true;
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (_quad != null && GodotObject.IsInstanceValid(_quad))
            _quad.QueueFree();
        _quad = null;
        _drawn = null;
        _shader = null;
        _asset = null;
        _wanted = false;
        _zone = null;
        base.Destroy(destroyingWorld);
    }

    private void Frame(EffectQuad quad)
    {
        int rules = WorldEffectRules.Version;
        if (rules != _rulesSeen)
        {
            _rulesSeen = rules;
            _allowed = !_personal || WorldEffectRules.AllowsPeoples(_world);
        }
        var camera = Helpers.RenderHelper.ViewerCamera?.Invoke();
        var material = _wanted && _allowed && SkyEnvironment.WorldPostAllowed && camera != null && GodotObject.IsInstanceValid(camera)
            && Lumora.Core.Engine.Current?.FocusManager?.FocusedWorld == _world && InReach(camera)
            ? Current() : null;
        if (material == null || camera == null)
        {
            if (quad.Visible)
                quad.Visible = false;
            return;
        }

        float distance = System.MathF.Max(camera.Near, 0.0001f) * 2f;
        float span = distance * Reach;
        if (camera.Projection == Camera3D.ProjectionType.Orthogonal)
            span = System.MathF.Max(span, camera.Size * 2f);
        // the view ignores a scaled camera, so the quad has to as well or a small avatar puts it inside the near clip
        var place = camera.GlobalTransform.Orthonormalized() * new Transform3D(Basis.FromScale(new Vector3(span, span, 1f)), new Vector3(0f, 0f, -distance));
        if (quad.GlobalTransform != place)
            quad.GlobalTransform = place;
        float sort = FirstSort + _order;
        if (quad.SortingOffset != sort)
            quad.SortingOffset = sort;
        if (!ReferenceEquals(quad.MaterialOverride, material))
            quad.MaterialOverride = material;
        if (!quad.Visible)
            quad.Visible = true;
    }

    private bool InReach(Camera3D camera)
    {
        if (_zone == null)
            return true;
        var at = camera.GlobalPosition;
        return _zone.InfluenceAt(new Lumora.Core.Math.float3(at.X, at.Y, at.Z)) > 0f;
    }

    // null until the material draws something real, a shader still building would show as a blank screen
    private Material? Current()
    {
        if (_asset?.Hook is not MaterialAssetHook hook || !hook.IsValid || hook.ShaderStillArriving || hook.DrawsWithoutShader)
            return null;
        if (hook.GodotMaterial is not Material source || !GodotObject.IsInstanceValid(source))
            return null;

        if (source is ShaderMaterial shaderSource)
        {
            var shader = shaderSource.Shader;
            if (shader == null)
                return null;
            if (_drawn is not ShaderMaterial own || !GodotObject.IsInstanceValid(own))
            {
                own = new ShaderMaterial();
                _drawn = own;
                _shader = null;
            }
            if (!ReferenceEquals(_shader, shader))
            {
                own.Shader = shader;
                _shader = shader;
                _uniforms = UniformNames(shader);
                _stale = true;
            }
            if (_stale || --_resync <= 0)
            {
                foreach (var name in _uniforms)
                    own.SetShaderParameter(name, shaderSource.GetShaderParameter(name));
                _stale = false;
                _resync = ResyncFrames;
            }
        }
        else if (_stale || _drawn == null || !GodotObject.IsInstanceValid(_drawn) || _drawn is ShaderMaterial)
        {
            _drawn = source.Duplicate() as Material;
            _shader = null;
            _stale = false;
        }

        if (_drawn == null)
            return null;
        if (_drawn.NextPass != null)
            _drawn.NextPass = null;
        if (_drawn.RenderPriority != EffectPriority)
            _drawn.RenderPriority = EffectPriority;
        return _drawn;
    }

    private static StringName[] UniformNames(Shader shader)
    {
        var list = shader.GetShaderUniformList();
        var names = new StringName[list.Count];
        int count = 0;
        foreach (var entry in list)
        {
            var info = entry.AsGodotDictionary();
            if (info.TryGetValue("name", out var name))
                names[count++] = new StringName(name.AsString());
        }
        System.Array.Resize(ref names, count);
        return names;
    }

    private sealed partial class EffectQuad : MeshInstance3D
    {
        private readonly PostProcessingEffectHook _hook;
        public EffectQuad(PostProcessingEffectHook hook) => _hook = hook;
        public EffectQuad() => _hook = null!;

        public override void _Process(double delta)
        {
            using var godotSideCost = GodotSideCost.Time("PostProcessingEffectHook");
            _hook?.Frame(this);
        }
    }
}
