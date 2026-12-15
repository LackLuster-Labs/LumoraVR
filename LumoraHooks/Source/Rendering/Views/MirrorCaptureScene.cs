// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks;

// godot shares directional shadows across a scenario so the mirror needs its own to change shadows and visible users - xlinka
// share the resource RIDs, dont duplicate the animation or physics as well - xlinka
internal sealed class MirrorCaptureScene : IDisposable
{
    internal const uint CaptureMask = unchecked((uint)(RenderHelper.PUBLIC_RENDER_MASK
        & ~RenderHelper.FREECAM_INDICATOR_LAYER & ~RenderHelper.MIRROR_LAYER))
        | RenderHelper.MIRROR_VIEW_LAYER | RenderHelper.PORTAL_VIEW_LAYER;
    public World3D World { get; } = new();
    private readonly Dictionary<VisualInstance3D, CaptureInstance> _instances = new();
    private readonly HashSet<Node> _userRoots = new();
    private readonly List<VisualInstance3D> _removed = new();
    private double _nextScan;
    private bool _usersOnly, _noLights, _noShadows;
    private int _generation;
    private bool _disposed;
    private int _probesShown;

    // a scenario of its own starts on the projects whole probe atlas, 256 slots at 128 px is near a gigabyte on the
    // card once one probe draws in here. sized for the probes it shows the way the worlds own atlas is, and only ever
    // grown since a resize redraws every probe in it - xlinka
    private const int AtlasFewestSlots = 16;
    private const int AtlasHeadroom = 8;
    private const int AtlasMostSlots = 256;
    private static readonly StringName AtlasSizeCall = "scenario_set_reflection_atlas_size";
    private static readonly int AtlasSize = (int)ProjectSettings.GetSetting("rendering/reflections/reflection_atlas/reflection_size", 128);
    private static int _atlasCall;
    private int _atlasSlots;

    // a moving body can place its renderers past their nodes, poses come from DirectPoses while it does
    public MirrorCaptureScene()
    {
        DirectPoses.AddReader();
        FitAtlas(0);
    }

    private void FitAtlas(int probes)
    {
        if (_atlasCall == 0)
            _atlasCall = RenderingServer.Singleton.HasMethod(AtlasSizeCall) ? 1 : -1;
        if (_atlasCall < 0)
            return;
        int wanted = AtlasFewestSlots;
        while (wanted < probes + AtlasHeadroom && wanted < AtlasMostSlots)
            wanted *= 2;
        wanted = Math.Min(wanted, AtlasMostSlots);
        if (wanted <= _atlasSlots)
            return;
        _atlasSlots = wanted;
        RenderingServer.Singleton.Call(AtlasSizeCall, World.Scenario, AtlasSize, wanted);
    }

    public void Update(Node3D worldRoot, IReadOnlyCollection<Node3D> userRoots, bool usersOnly, bool noShadows, bool noLights)
    {
        double now = Time.GetTicksMsec() * 0.001;
        bool usersChanged = userRoots.Count != _userRoots.Count;
        foreach (var root in userRoots) usersChanged |= !_userRoots.Contains(root);
        bool scan = now >= _nextScan || usersChanged || usersOnly != _usersOnly || noLights != _noLights;
        bool refreshProperties = scan || noShadows != _noShadows;
        _noShadows = noShadows;
        if (scan)
        {
            _usersOnly = usersOnly;
            _noLights = noLights;
            _nextScan = now + 0.25;
            _generation++;
            _userRoots.Clear();
            foreach (var root in userRoots) _userRoots.Add(root);
            _probesShown = 0;
            Scan(worldRoot, null);
            FitAtlas(_probesShown);

            _removed.Clear();
            foreach (var (source, instance) in _instances)
                if (instance.Generation != _generation) _removed.Add(source);
            foreach (var source in _removed)
            {
                _instances[source].Dispose();
                _instances.Remove(source);
            }
        }

        foreach (var (source, instance) in _instances)
        {
            if (!GodotObject.IsInstanceValid(source) || !source.IsInsideTree()
                || (usersOnly && source is not Light3D
                    && (instance.UserRoot == null || !GodotObject.IsInstanceValid(instance.UserRoot)
                        || !instance.UserRoot.IsAncestorOf(source))))
            {
                instance.Hide();
                continue;
            }
            instance.Sync(source, noShadows, noLights, refreshProperties);
        }
    }

    private void Scan(Node node, Node3D? userRoot)
    {
        if (node is SubViewport) return;
        if (_userRoots.Contains(node)) userRoot = (Node3D)node;
        // lights off drops the point and spot lights only, the sun and the ambient stay so the room isnt flat
        if (node is VisualInstance3D visual && (visual.Layers & CaptureMask) != 0
            && (visual is Light3D ? !_noLights || visual is DirectionalLight3D : !_usersOnly || userRoot != null || visual is LightmapGI))
        {
            // geometry plus probes and decals. world geometry, fog and sky stay out of users-only mode
            if (visual is GeometryInstance3D or Light3D or ReflectionProbe or LightmapGI or Decal or FogVolume or VoxelGI)
            {
                if (!_instances.TryGetValue(visual, out var instance))
                {
                    instance = new CaptureInstance(visual, World.Scenario);
                    _instances.Add(visual, instance);
                }
                instance.Generation = _generation;
                instance.UserRoot = userRoot;
                if (visual is ReflectionProbe && visual.IsVisibleInTree())
                    _probesShown++;
            }
        }
        for (int i = 0, count = node.GetChildCount(); i < count; i++)
            Scan(node.GetChild(i), userRoot);
    }

    public void Dispose()
    {
        foreach (var instance in _instances.Values) instance.Dispose();
        _instances.Clear();
        World.Dispose();
        if (!_disposed)
        {
            _disposed = true;
            DirectPoses.RemoveReader();
        }
    }

    private sealed class CaptureInstance : IDisposable
    {
        public Rid Rid { get; }
        public int Generation;
        public Node3D? UserRoot;
        private Rid _base;
        private readonly Light3D? _light;
        private readonly StringName[] _lightProperties = Array.Empty<StringName>();
        private int _lightVersion = int.MinValue;
        private bool _lightDark;
        private int _uniformVersion = -1;
        private Mesh? _countedMesh;
        private int _countedSurfaces, _countedShapes, _blendCount;
        private Rid _skeleton;
        private Transform3D _transform;
        private TransparencySortGroups.State _transparencySortGroup;
        private TransparencySortGroups.Shell _transparencyShell;
        private uint _layers = uint.MaxValue;
        private bool? _visible;
        private float[] _blendWeights = Array.Empty<float>();

        public CaptureInstance(VisualInstance3D source, Rid scenario)
        {
            if (source is Light3D light)
            {
                _light = light switch
                {
                    DirectionalLight3D => new DirectionalLight3D(),
                    SpotLight3D => new SpotLight3D(),
                    _ => new OmniLight3D(),
                };
                _lightProperties = LightProperties(light);
            }
            // Light3D sets its base on its instance directly and GetBase() is empty for lights, of course, so use the
            // new lights own instance in the private scenario
            Rid = _light?.GetInstance() ?? RenderingServer.InstanceCreate();
            RenderingServer.InstanceSetScenario(Rid, scenario);
        }

        // every light of a class stores the same settings in a game, asking the renderer per light built about a hundred
        // property dictionaries each time a capture met one -xlinka
        private static readonly Dictionary<Type, StringName[]> LightPropertiesByClass = new();

        private static StringName[] LightProperties(Light3D light)
        {
            var type = light.GetType();
            if (LightPropertiesByClass.TryGetValue(type, out var known))
                return known;
            var names = new List<StringName>();
            foreach (var property in light.GetPropertyList())
            {
                string name = property["name"].AsString();
                if ((property["usage"].AsInt32() & (int)PropertyUsageFlags.Storage) != 0
                    && (name.StartsWith("light_", StringComparison.Ordinal)
                        || name.StartsWith("shadow_", StringComparison.Ordinal)
                        || name.StartsWith("directional_", StringComparison.Ordinal)
                        || name.StartsWith("omni_", StringComparison.Ordinal)
                        || name.StartsWith("spot_", StringComparison.Ordinal)
                        || name.StartsWith("distance_fade_", StringComparison.Ordinal))
                    && name != "shadow_enabled")
                    names.Add(new StringName(name));
            }
            known = names.ToArray();
            LightPropertiesByClass[type] = known;
            return known;
        }

        public void Sync(VisualInstance3D source, bool noShadows, bool noLights, bool refreshProperties)
        {
            bool visible = source.IsVisibleInTree()
                && (source.Layers & CaptureMask) != 0 && !(noLights && _light != null && _light is not DirectionalLight3D)
                && !(noShadows && source is GeometryInstance3D { CastShadow: GeometryInstance3D.ShadowCastingSetting.ShadowsOnly });
            if (_visible != visible) RenderingServer.InstanceSetVisible(Rid, visible);
            _visible = visible;
            uint layers = source.Layers & CaptureMask;
            if (_layers != layers) RenderingServer.InstanceSetLayerMask(Rid, layers);
            _layers = layers;
            if (!DirectPoses.Any || !DirectPoses.TryGet(source.GetInstanceId(), out var transform))
                transform = source.GlobalTransform;
            if (_transform != transform) RenderingServer.InstanceSetTransform(Rid, transform);
            _transform = transform;
            if (_light == null)
            {
                var newBase = source.GetBase();
                if (newBase != _base)
                {
                    _base = newBase;
                    RenderingServer.InstanceSetBase(Rid, newBase);
                    _blendWeights = Array.Empty<float>();
                    _countedMesh = null;
                    _skeleton = default;
                    refreshProperties = true;
                }
            }
            if (_light != null && source is Light3D light)
            {
                // read back only after one of our writers touched the light, see LightNodeWrites
                int version = LightNodeWrites.VersionOf(light);
                bool dark = noShadows || noLights;
                if (version < 0 || version != _lightVersion || dark != _lightDark)
                {
                    _lightVersion = version;
                    _lightDark = dark;
                    foreach (var property in _lightProperties)
                    {
                        var value = light.Get(property);
                        if (!_light.Get(property).Equals(value)) _light.Set(property, value);
                    }
                    bool shadow = !dark && light.ShadowEnabled;
                    if (_light.ShadowEnabled != shadow) _light.ShadowEnabled = shadow;
                }
            }
            if (source is not GeometryInstance3D geometry) return;
            TransparencySortGroups.Copy(geometry, Rid, ref _transparencySortGroup, ref _transparencyShell);
            // static draw config only refreshes with discovery, otherwise its dozens of native calls per object per eye frame
            if (refreshProperties)
            {
                RenderingServer.InstanceGeometrySetCastShadowsSetting(Rid, noShadows
                    ? RenderingServer.ShadowCastingSetting.Off
                    : (RenderingServer.ShadowCastingSetting)geometry.CastShadow);
                RenderingServer.InstanceGeometrySetMaterialOverride(Rid, geometry.MaterialOverride?.GetRid() ?? default);
                RenderingServer.InstanceGeometrySetMaterialOverlay(Rid, geometry.MaterialOverlay?.GetRid() ?? default);
                RenderingServer.InstanceGeometrySetTransparency(Rid, geometry.Transparency);
                RenderingServer.InstanceSetCustomAabb(Rid, geometry.CustomAabb);
                RenderingServer.InstanceSetExtraVisibilityMargin(Rid, geometry.ExtraCullMargin);
                RenderingServer.InstanceGeometrySetLodBias(Rid, geometry.LodBias);
                RenderingServer.InstanceGeometrySetFlag(Rid, RenderingServer.InstanceFlags.UseBakedLight,
                    geometry.GIMode == GeometryInstance3D.GIModeEnum.Static);
                LightmapBinding.Copy(geometry, Rid);
                RenderingServer.InstanceGeometrySetFlag(Rid, RenderingServer.InstanceFlags.UseDynamicGI,
                    geometry.GIMode == GeometryInstance3D.GIModeEnum.Dynamic);
                RenderingServer.InstanceGeometrySetVisibilityRange(Rid, geometry.VisibilityRangeBegin,
                    geometry.VisibilityRangeEnd, geometry.VisibilityRangeBeginMargin, geometry.VisibilityRangeEndMargin,
                    (RenderingServer.VisibilityRangeFadeMode)geometry.VisibilityRangeFadeMode);

                if (source is MeshInstance3D { Mesh: not null } configuredMesh)
                {
                    for (int i = 0; i < configuredMesh.GetSurfaceOverrideMaterialCount(); i++)
                        RenderingServer.InstanceSetSurfaceOverrideMaterial(Rid, i,
                            configuredMesh.GetSurfaceOverrideMaterial(i)?.GetRid() ?? default);
                    int count = BlendShapeCount(configuredMesh.Mesh);
                    if (_blendWeights.Length != count)
                    {
                        _blendWeights = new float[count];
                        Array.Fill(_blendWeights, float.NaN);
                    }
                }
                _uniformVersion = -1;
            }
            // reads what our code wrote not the renderers copy, reading that one waits on the render thread when it
            // runs separately
            int uniforms = InstanceUniforms.VersionOf(geometry);
            if (uniforms != _uniformVersion)
            {
                _uniformVersion = uniforms;
                InstanceUniforms.CopyTo(geometry, Rid);
            }

            if (source is MeshInstance3D { Mesh: not null } meshInstance)
            {
                // SkinReference carries the bind poses, the Skeleton3D RID loses them
                var skeleton = meshInstance.GetSkinReference()?.GetSkeleton() ?? default;
                if (_skeleton != skeleton) RenderingServer.InstanceAttachSkeleton(Rid, skeleton);
                _skeleton = skeleton;
                for (int i = 0; i < _blendWeights.Length; i++)
                {
                    float weight = meshInstance.GetBlendShapeValue(i);
                    if (_blendWeights[i] != weight) RenderingServer.InstanceSetBlendShapeWeight(Rid, i, weight);
                    _blendWeights[i] = weight;
                }
            }
        }

        // the renderers count bounds the weights and a write past it errors. asked once per mesh change, asking every
        // refresh means a bloody render thread wait for each skinned object in the capture four times a second -xlinka
        private int BlendShapeCount(Mesh mesh)
        {
            int surfaces = mesh.GetSurfaceCount();
            int shapes = (mesh as ArrayMesh)?.GetBlendShapeCount() ?? 0;
            if (!ReferenceEquals(mesh, _countedMesh) || surfaces != _countedSurfaces || shapes != _countedShapes)
            {
                _countedMesh = mesh;
                _countedSurfaces = surfaces;
                _countedShapes = shapes;
                _blendCount = shapes == 0 ? 0 : (int)RenderingServer.MeshGetBlendShapeCount(mesh.GetRid());
            }
            return _blendCount;
        }

        public void Hide()
        {
            if (_visible != false) RenderingServer.InstanceSetVisible(Rid, false);
            _visible = false;
        }

        public void Dispose()
        {
            if (_light != null) _light.Free();
            else RenderingServer.FreeRid(Rid);
        }
    }
}
