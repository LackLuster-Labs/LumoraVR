// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop.Unity;

// build on the world thread in small steps with parents before children - xlinka
internal sealed class UnityWorldBuild
{
    private readonly Slot _target;
    private readonly UnityPackageImporter.MaterialPlan _plan;
    private readonly Dictionary<PhosMesh, Uri> _meshes;
    private readonly List<UnityWorldTerrain> _terrains;
    private readonly UnityWorldSky? _sky;
    private readonly UnityWorldStats _stats;
    private readonly List<string> _notes;

    private readonly Queue<Action> _work = new();
    private readonly List<(UnityWorldNode Node, Slot Slot)> _levelSets = new();
    private readonly Dictionary<string, MaterialProvider?> _materials = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MaterialProvider> _sameLook = new(StringComparer.Ordinal);
    private readonly Dictionary<(Uri, float), MeshProvider> _providers = new();
    private readonly SortedSet<string> _approximated = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _withoutMaterial = new(StringComparer.Ordinal);
    private Slot _assets = null!, _materialHolder = null!, _meshHolder = null!;
    private Slot? _soundHolder, _textureHolder;
    private readonly IReadOnlyDictionary<string, Uri> _clips;
    private readonly IReadOnlyDictionary<(string, long), (Uri Uri, float Unit)> _scriptMeshes;
    private readonly Dictionary<string, StaticAudioClip> _clipProviders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageProvider?> _textureProviders = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyDictionary<string, UnityWorldAnimators.Stored> _controllers;
    private readonly List<(UnityDocument Doc, Slot Slot, UnityWorldAnimators.Stored Stored)> _animated = new();
    private readonly List<(UnityDocument Doc, UnityWorldNode Node, Slot Slot)> _uiLinks = new();
    private FontProvider? _uiFont;
    private MaterialProvider? _fallback;
    private Light? _sun;
    private Slot? _relit;
    private UnityWorldNode? _spawn;
    public UnityWorldLightmaps? Lightmaps;
    public bool AuthorBakeFlags;
    public UnityPostImport? Post;
    private Slot? _postTables;
    private Dictionary<int, BakedLighting> _lightmaps = new();
    private float _spawnRadius;
    private readonly bool _ownWorld;
    private readonly UnityWorldScriptedParts _parts;

    public Slot Root { get; private set; } = null!;
    public int MaterialsBuilt { get; private set; }
    public readonly Dictionary<UnityShaderFamily, int> Families = new();

    public UnityWorldBuild(Slot target, UnityPackageImporter.MaterialPlan plan, Dictionary<PhosMesh, Uri> meshes,
        List<UnityWorldTerrain> terrains, UnityWorldSky? sky, UnityWorldStats stats, List<string> notes, bool ownWorld = false,
        IReadOnlyDictionary<string, Uri>? clips = null, IReadOnlyDictionary<(string, long), (Uri Uri, float Unit)>? scriptMeshes = null,
        IReadOnlyDictionary<string, UnityWorldAnimators.Stored>? controllers = null)
    {
        _controllers = controllers ?? new Dictionary<string, UnityWorldAnimators.Stored>();
        _clips = clips ?? new Dictionary<string, Uri>();
        _scriptMeshes = scriptMeshes ?? new Dictionary<(string, long), (Uri Uri, float Unit)>();
        _target = target;
        _plan = plan;
        _meshes = meshes;
        _terrains = terrains;
        _sky = sky;
        _stats = stats;
        _notes = notes;
        _ownWorld = ownWorld;
        _parts = new UnityWorldScriptedParts(stats, Material, () => Root, new UnityWorldParticleLook.Sources(Material, MaterialData, ScriptAsset));
    }

    public bool Done => _work.Count == 0 && _levelSets.Count == 0 && _animated.Count == 0 && _uiLinks.Count == 0;

    public int Canvases { get; private set; }

    public int Animators { get; private set; }

    public void Begin()
    {
        Root = _target.AddSlot("World");
        _assets = Root.AddSlot("Assets");
        _materialHolder = _assets.AddSlot("Materials");
        _meshHolder = _assets.AddSlot("Meshes");
        _lightmaps = Lightmaps?.Build(Root) ?? new();
        _sky?.Build(Root);
        foreach (var terrain in _terrains)
        {
            var t = terrain;
            _work.Enqueue(() => BuildTerrain(t));
        }
    }

    public void Step()
    {
        // level sets last, each one names its levels slots which get built after the owner
        if (_work.Count == 0)
        {
            foreach (var (node, slot) in _levelSets)
                _work.Enqueue(() => AddLevels(node, slot));
            _levelSets.Clear();
            // animators bind to objects under them, so once every object stands
            if (_work.Count == 0)
            {
                foreach (var (doc, slot, stored) in _animated)
                    _work.Enqueue(() =>
                    {
                        if (!slot.IsDestroyed)
                        {
                            UnityWorldAnimators.Add(doc, slot, stored);
                            Animators++;
                        }
                    });
                _animated.Clear();
                foreach (var (doc, node, slot) in _uiLinks)
                    _work.Enqueue(() =>
                    {
                        if (!slot.IsDestroyed)
                            UnityWorldUi.Link(doc, slot, id => node.UiLinks?.GetValueOrDefault(id)?.Slot, id => node.UiLinks?.GetValueOrDefault(id));
                    });
                _uiLinks.Clear();
            }
        }
        if (_work.Count > 0)
            _work.Dequeue()();
    }

    public void Enqueue(UnityWorldNode node, Slot parent)
    {
        if (!node.Keep)
            return;
        _work.Enqueue(() => BuildNode(node, parent));
    }

    public void Finish()
    {
        _parts.Finish();
        if (_approximated.Count > 0)
            _notes.Add("Drawn with the closest material we have: " + string.Join(", ", _approximated) + ".");
        if (_withoutMaterial.Count > 0)
            _notes.Add("No material of their own, drawn plain grey: " + string.Join(", ", _withoutMaterial.Take(12)) + (_withoutMaterial.Count > 12 ? $" and {_withoutMaterial.Count - 12} more." : "."));
        if (_lightmaps.Count == 0 && _ownWorld && _sky == null && _sun == null && Root.World.RootSlot.GetComponentInChildren<GradientSkybox>() == null)
            _sun = DefaultSun();
        if (_lightmaps.Count == 0 && _sky == null && _sun != null)
            UnityWorldSky.BuildDaylight(Root, _sun, _notes);
        if (SceneFog is { } fog)
            UnityWorldSky.ApplyFog(Root, fog);
        if (SceneAmbient is { } ambient)
            UnityWorldSky.ApplyAmbient(Root, ambient);
        PlaceAtSpawn();
        PackageWorldLanding.Land(Root, _target);
        if (_ownWorld)
            LetPeopleIn();
    }

    private Light DefaultSun()
    {
        var slot = Root.AddSlot("Sun");
        slot.LocalRotation.Value = floatQ.Euler(0.698f, -0.611f, 0f);
        var light = slot.AttachComponent<Light>();
        light.Type.Value = LightType.Directional;
        light.Intensity.Value = 1.5f;
        light.Shadows.Value = ShadowType.Soft;
        return light;
    }

    // standalone world only takes its first user after the build on a finished floor, no falling mid build
    private void LetPeopleIn()
    {
        var world = Root.World;
        if (world.RootSlot.GetComponentInChildren<UserSpawnPoint>() != null)
            return;
        var door = _spawn?.Slot?.FindChild("Arrival") ?? _target;
        var spawner = door.AttachComponent<UserSpawnPoint>();
        if (world.LocalUser is { } user)
            spawner.OnUserJoined(user);
    }

    private void BuildNode(UnityWorldNode node, Slot parent)
    {
        var slot = parent.AddSlot(node.Name);
        slot.LocalPosition.Value = node.Position;
        slot.LocalRotation.Value = node.Rotation;
        slot.LocalScale.Value = node.Scale;
        if (!node.Active)
            slot.ActiveSelf.Value = false;
        node.Slot = slot;
        _stats.Slots++;

        // a mirror's own renderer only ever drew its reflection, the mirror's glass draws in its place
        if (node.Renderer != null && !UnityWorldMirrors.Replaces(node))
            AddRenderer(node, node.Renderer, slot);

        // a UI object's rect goes on before its picture, text or control
        if (node.Canvas != null)
        {
            UnityWorldUi.AddCanvas(node, slot);
            Canvases++;
        }
        else if (node.InUi)
            UnityWorldUi.AddRect(node, slot);

        if (node.Components != null)
        {
            foreach (var d in node.Components)
                AddComponent(node, d, slot);
            // a filter goes in its source's output, so after every source on the object
            foreach (var d in node.Components)
                if (d.ClassId == UnityWorldObjects.AudioLowPassClass)
                    UnityWorldObjects.AddLowPass(d, slot);
        }

        foreach (var child in node.Children)
            Enqueue(child, slot);

        if (node.Lod?.Owner == node)
            _levelSets.Add((node, slot));
    }

    private void AddComponent(UnityWorldNode node, UnityDocument d, Slot slot)
    {
        switch (d.ClassId)
        {
            case UnityWorldObjects.LightClass:
                AddLight(node, d, slot);
                break;
            case UnityWorldObjects.ReflectionProbeClass:
                {
                    var probe = UnityWorldObjects.AddProbe(d, slot, _stats);
                    if (Lightmaps?.ProbeCubemaps.TryGetValue(d.FileId, out var picture) == true)
                        UnityWorldObjects.ShowBaked(probe, picture);
                    break;
                }
            case UnityWorldObjects.BoxColliderClass:
            case UnityWorldObjects.SphereColliderClass:
            case UnityWorldObjects.CapsuleColliderClass:
            case UnityWorldObjects.MeshColliderClass:
                UnityWorldObjects.AddCollider(d, node, slot, Provider, _stats);
                break;
            case UnityWorldObjects.AudioSourceClass:
                UnityWorldObjects.AddSound(node, d, slot, Clip(d["m_audioClip"]?.Ref.Guid), _stats);
                break;
            case UnityWorldObjects.AnimatorClass:
                if (d["m_Controller"]?.Ref.Guid is { Length: > 0 } controller && _controllers.TryGetValue(controller, out var stored))
                    _animated.Add((d, slot, stored));
                else
                    Inert("Animators");
                break;
            case UnityWorldObjects.RigidbodyClass:
                // one a script reaches, held still in the file, comes in as a body the script can let go or set moving.
                // a hand's pickup stays the grabbable it already is, and the rest stay held still
                if (node.Scripted && UnityWorldObjects.IsKinematic(d) && !node.Components!.Any(UnityWorldObjects.IsPickup))
                    UnityWorldObjects.AddBody(d, slot);
                else
                    Inert("Rigid bodies (held still)");
                break;
            case UnityWorldObjects.MonoBehaviourClass:
                if (UnityWorldObjects.IsDescriptor(d))
                {
                    _spawn ??= node;
                    _spawnRadius = d["spawnRadius"]?.Float() ?? 0f;
                }
                else if (UnityWorldObjects.IsPickup(d))
                {
                    UnityWorldObjects.AddPickup(d, slot, _stats);
                }
                else if (UnityWorldObjects.IsMirror(d))
                {
                    UnityWorldMirrors.Add(node, d, slot, _stats);
                }
                else if (UnityWorldPost.IsVolume(d))
                {
                    if (Post != null)
                        UnityWorldPostBuild.Attach(Post, d, slot, PostTables, Texture);
                }
                else if (UnityWorldUiControls.Add(node, d, slot, _stats, OptionPicture))
                {
                    if (UnityWorldUiControls.NeedsLinks(d))
                        _uiLinks.Add((d, node, slot));
                }
                else if (node.InUi && UnityWorldUi.Add(node, d, slot, guid => guid != null ? Texture(guid) : null, UiFont, UiSprites))
                {
                    if (UnityWorldUi.IsToggle(d) || UnityWorldUi.IsSlider(d))
                        _uiLinks.Add((d, node, slot));
                    UnityWorldScriptedParts.Fill(d, slot);
                }
                else
                {
                    _parts.Add(node, d, slot);
                }
                break;
            default:
                _parts.Add(node, d, slot);
                break;
        }
    }

    // packages without lightmaps get the inactive room lights as their real-time fallback
    private void AddLight(UnityWorldNode node, UnityDocument d, Slot slot)
    {
        var host = slot;
        if (!node.ActiveInTree)
        {
            if (_lightmaps.Count > 0) return;
            if (UnityWorldObjects.IsDirectional(d))
                return;
            _relit ??= Root.AddSlot("Room lights");
            host = _relit.AddSlot(node.Name);
            host.GlobalPosition = slot.GlobalPosition;
            host.GlobalRotation = slot.GlobalRotation;
        }
        var light = UnityWorldObjects.AddLight(d, host, _stats);
        if (light != null && _lightmaps.Count > 0 && (d["m_Lightmapping"]?.Int(4) ?? 4) is 1 or 2)
        {
            var baked = host.AttachComponent<BakedLight>();
            baked.Light.Target = light;
            baked.Lighting.Target = _lightmaps.Values.First();
            foreach (var volume in _lightmaps.Values) baked.RequiredLighting.Add(volume);
            baked.Mode.Value = d["m_Lightmapping"]!.Int() == 2 || Lightmaps?.Subtractive == true ? BakedLightMode.Static : BakedLightMode.Indirect;
            baked.DynamicShadows.Value = baked.Mode.Value == BakedLightMode.Indirect;
        }
        else if (light != null && _lightmaps.Count == 0 && AuthorBakeFlags)
        {
            // mixed lights bake their bounce and stay live, baked ones bake whole, realtime ones stay out - xlinka
            var baked = host.AttachComponent<BakedLight>();
            baked.Light.Target = light;
            baked.Mode.Value = (d["m_Lightmapping"]?.Int(4) ?? 4) switch
            {
                1 => BakedLightMode.Indirect,
                2 => BakedLightMode.Static,
                _ => BakedLightMode.Realtime,
            };
            baked.DynamicShadows.Value = baked.Mode.Value == BakedLightMode.Indirect;
        }
        if (light != null && !node.ActiveInTree)
            light.Intensity.Value = MathF.Min(light.Intensity.Value, 2f);
        if (light != null && _sun == null && node.ActiveInTree && UnityWorldObjects.IsDirectional(d) && light.Enabled.Value)
            _sun = light;
    }

    private void Inert(string what) => _stats.Inert[what] = _stats.Inert.GetValueOrDefault(what) + 1;

    private void AddRenderer(UnityWorldNode node, UnityWorldRenderer renderer, Slot slot)
    {
        Component? source = null;
        if (renderer.Mesh is { } mesh)
        {
            if (_meshes.TryGetValue(mesh, out var uri))
                source = Provider(uri, renderer.Unit);
        }
        else if (renderer.Added is { } added)
        {
            source = Builtin(slot, added);
        }
        if (source == null)
            return;
        var draw = slot.AttachComponent<MeshRenderer>();
        draw.Mesh.Target = source;
        // a slot per surface, then only the slots past them that hold a material, each a pass over the last, never grey - xlinka
        int surfaces = renderer.Surfaces >= 0 ? renderer.Surfaces : renderer.Materials.Count;
        var materials = new List<MaterialProvider?>();
        for (int i = 0; i < renderer.Materials.Count; i++)
        {
            var guid = renderer.Materials[i];
            if (i < surfaces)
                materials.Add(Material(guid));
            else if (guid != null && _plan.Materials.ContainsKey(guid) && Material(guid) is { } pass)
            {
                materials.Add(pass);
                _stats.ExtraPasses++;
            }
        }
        if (materials.Count == 0)
            materials.Add(Fallback());
        if (renderer.Materials.Count == 0 || renderer.Materials.Take(surfaces).Any(m => m == null || !_plan.Materials.ContainsKey(m)))
            _withoutMaterial.Add(node.Name);
        if (materials.Count == 1)
        {
            draw.Material.Target = materials[0]!;
        }
        else
        {
            foreach (var material in materials)
                draw.Materials.Add(material!);
        }
        if (!renderer.CastShadows)
            draw.ShadowCastMode.Value = ShadowCastMode.Off;
        draw.Enabled.Value = renderer.Enabled;
        if (_lightmaps.TryGetValue(renderer.LightmapIndex, out var lighting))
        {
            var receiver = slot.AttachComponent<LightmapReceiver>();
            receiver.Renderer.Target = draw;
            receiver.Lighting.Target = lighting;
            receiver.UVScaleOffset.Value = renderer.LightmapScaleOffset;
        }
        else
        {
            if (CarryBakeSettings(node, draw, renderer.ReceiveGI, renderer.LightmapScale, renderer.OwnUv2, renderer.ProbeUsage == 0) is { } carried
                && renderer.ProbeAnchor is { } anchor)
                AnchorProbes(carried, anchor);
        }
        _stats.Renderers++;
    }

    // a plain flagged renderer gets no receiver so it picks up the defaults when the scope gets marked later - xlinka
    private LightmapReceiver? CarryBakeSettings(UnityWorldNode node, MeshRenderer draw, int receive, float scale, bool ownUv, bool noProbes = false)
    {
        if (!AuthorBakeFlags)
            return null;
        bool contributes = (node.StaticFlags & 1) != 0;
        bool probes = receive == 2 || !(scale > 0f);
        bool scaled = float.IsFinite(scale) && scale > 0f && MathF.Abs(scale - 1f) > 1e-6f;
        if (contributes && !probes && !scaled && !ownUv)
            return null;
        var receiver = draw.Slot.AttachComponent<LightmapReceiver>();
        receiver.Renderer.Target = draw;
        receiver.Enabled.Value = contributes;
        receiver.LitByProbes.Value = probes;
        if (scaled)
            receiver.TexelScale.Value = scale;
        receiver.UseMeshUV2.Value = ownUv;
        receiver.IgnoreProbes.Value = noProbes;
        if (!contributes)
            _stats.ProbeLit++;
        return receiver;
    }

    // its anchor may not be built yet, so it waits its turn like a terrain does - xlinka
    private void AnchorProbes(LightmapReceiver receiver, UnityWorldNode anchor, int tries = 0)
    {
        if (anchor.Slot != null)
            receiver.ProbePoint.Target = anchor.Slot;
        else if (anchor.Keep && tries < 256)
            _work.Enqueue(() => AnchorProbes(receiver, anchor, tries + 1));
    }

    private static Component? Builtin(Slot slot, UnityMeshRef added)
    {
        switch ((int)added.MeshFileId)
        {
            case 10202:
                {
                    var box = slot.AttachComponent<BoxMesh>();
                    box.Size.Value = float3.One;
                    return box;
                }
            case 10207:
                {
                    var sphere = slot.AttachComponent<SphereMesh>();
                    sphere.Radius.Value = 0.5f;
                    return sphere;
                }
            case 10206:
                {
                    var cylinder = slot.AttachComponent<CylinderMesh>();
                    cylinder.Radius.Value = 0.5f;
                    cylinder.Height.Value = 2f;
                    return cylinder;
                }
            case 10208:
                {
                    var capsule = slot.AttachComponent<CapsuleMesh>();
                    capsule.Radius.Value = 0.5f;
                    capsule.Height.Value = 2f;
                    return capsule;
                }
            default:
                return null;
        }
    }

    private MeshProvider Provider(Uri uri, float unit)
    {
        if (_providers.TryGetValue((uri, unit), out var provider))
            return provider;
        provider = _meshHolder.AttachComponent<MeshProvider>();
        provider.URL.Value = uri;
        if (MathF.Abs(unit - 1f) > 1e-5f)
            provider.ImportScale.Value = unit;
        _providers[(uri, unit)] = provider;
        return provider;
    }

    // the file's own values for a material the plan read, what a particle draws by
    private (UnityMaterialData Data, UnityShaderFamily Family, string? Shader)? MaterialData(string guid)
        => _plan.Materials.TryGetValue(guid, out var entry) ? entry : null;

    private MaterialProvider? Material(string? guid)
    {
        if (guid == null)
            return Fallback();
        if (_materials.TryGetValue(guid, out var known))
            return known ?? Fallback();
        MaterialProvider? built = null;
        if (_plan.Materials.TryGetValue(guid, out var entry))
        {
            // files that would build the same material share one
            var look = UnityWorldMaterials.SameLookKey(entry.Data, entry.Family, entry.Shader, _plan.Textures);
            if (_sameLook.TryGetValue(look, out var same))
            {
                built = same;
                _stats.SharedMaterials++;
                Logger.Debug($"UnityWorld: material '{entry.Data.Name}' is the same as '{same.Slot.SlotName.Value}', sharing it.");
            }
            else
            {
                built = UnityWorldMaterials.Build(_materialHolder, entry.Data, entry.Family, _plan.Textures, _plan.Cubemaps, entry.Shader, _approximated);
                _sameLook[look] = built;
                Families[entry.Family] = Families.GetValueOrDefault(entry.Family) + 1;
                MaterialsBuilt++;
            }
        }
        _materials[guid] = built;
        return built ?? Fallback();
    }

    // every imported text reads with our own regular face
    private readonly Dictionary<(string Guid, long FileId), Helio.UI.Sprite?> _optionPictures = new();
    private Slot? _spriteHolder;

    private Helio.UI.Sprite? OptionPicture(UnityRef reference)
    {
        var key = (reference.Guid!.ToLowerInvariant(), reference.FileId);
        if (_optionPictures.TryGetValue(key, out var known))
            return known;
        Helio.UI.Sprite? made = null;
        if (Texture(reference.Guid!) is { } texture && UiSprites?.Find(reference) is { } cut)
        {
            _spriteHolder ??= _assets.AddSlot("Sprites");
            made = _spriteHolder.AttachComponent<Helio.UI.Sprite>();
            made.Texture.Target = texture;
            made.UVRect.Value = cut.Uv;
        }
        return _optionPictures[key] = made;
    }

    private FontProvider UiFont()
    {
        if (_uiFont is { IsDestroyed: false })
            return _uiFont;
        var holder = _assets.AddSlot("Font");
        _uiFont = holder.AttachComponent<FontProvider>();
        _uiFont.URL.Value = Lumora.Core.Components.UI.DashTheme.FontRegular;
        return _uiFont;
    }

    // one stored sound per clip, shared by every source and script field that plays it
    private StaticAudioClip? Clip(string? guid)
    {
        if (string.IsNullOrEmpty(guid) || !_clips.TryGetValue(guid, out var uri))
            return null;
        if (_clipProviders.TryGetValue(guid, out var known) && !known.IsDestroyed)
            return known;
        _soundHolder ??= _assets.AddSlot("Sounds");
        var provider = _soundHolder.AttachComponent<StaticAudioClip>();
        provider.URL.Value = uri;
        _clipProviders[guid] = provider;
        return provider;
    }

    private Slot PostTables() => _postTables ??= _assets.AddSlot("Post Assets");

    // a picture a script puts on a material, one provider per file
    private ImageProvider? Texture(string guid)
    {
        if (_textureProviders.TryGetValue(guid, out var known))
            return known;
        ImageProvider? provider = null;
        if (guid is UnityWorldUi.CheckPicture or UnityWorldUi.ArrowPicture)
        {
            _textureHolder ??= _assets.AddSlot("Textures");
            provider = _textureHolder.AttachComponent<ImageProvider>();
            provider.URL.Value = new Uri("res://Assets/Textures/Icons/" + (guid == UnityWorldUi.CheckPicture ? "check" : "chevron-down") + ".svg");
        }
        else if (_plan.Textures.TryGetValue(guid, out var texture))
        {
            _textureHolder ??= _assets.AddSlot("Textures");
            provider = _textureHolder.AttachComponent<ImageProvider>();
            provider.URL.Value = texture.Uri;
            if (texture.NormalMap)
                provider.TreatAsNormalMap.Value = true;
            provider.WrapModeU.Value = texture.WrapU;
            provider.WrapModeV.Value = texture.WrapV;
            UnityMaterialBuilder.Label(provider, texture);
        }
        _textureProviders[guid] = provider;
        return provider;
    }

    // build script-referenced skies lazily when first bound - xlinka
    public IReadOnlyDictionary<string, UnityWorldSky> ScriptSkies { get; set; } = new Dictionary<string, UnityWorldSky>();
    // the part of its texture each UI picture is and the border it keeps, read with the materials
    public UnityUiSprites? UiSprites { get; set; }
    // the scene's fog, on the sky the build puts up
    public UnityWorldSky.SceneFog? SceneFog { get; set; }
    // the scene's ambient light, on the same sky
    public UnityWorldSky.SceneAmbient? SceneAmbient { get; set; }
    private readonly Dictionary<string, PanoramaMaterial> _skyMaterials = new(StringComparer.OrdinalIgnoreCase);
    private Slot? _skyHolder;

    private PanoramaMaterial? SkyMaterial(string guid)
    {
        if (_skyMaterials.TryGetValue(guid, out var made))
            return made;
        if (!ScriptSkies.TryGetValue(guid, out var sky))
            return null;
        _skyHolder ??= _assets.AddSlot("Skies");
        return _skyMaterials[guid] = sky.BuildMaterial(_skyHolder);
    }

    public IWorldElement? ScriptAsset(string guid, long fileId, string kind) => kind switch
    {
        "sky" => SkyMaterial(guid),
        "material" => _plan.Materials.ContainsKey(guid) ? Material(guid) : null,
        "texture" => Texture(guid),
        "mesh" => _scriptMeshes.TryGetValue((guid, fileId), out var mesh) ? Provider(mesh.Uri, mesh.Unit) : null,
        "clip" => Clip(guid),
        _ => null,
    };

    // fallback for surfaces with no material, never the renderer's bare white
    private MaterialProvider Fallback()
    {
        if (_fallback == null)
        {
            var slot = _materialHolder.AddSlot("No material");
            var pbs = slot.AttachComponent<LitMaterial>();
            pbs.BaseColor.Value = new colorHDR(0.6f, 0.6f, 0.6f, 1f);
            pbs.Smoothness.Value = 0.2f;
            _fallback = pbs;
        }
        return _fallback;
    }

    private void AddLevels(UnityWorldNode node, Slot slot)
    {
        var set = node.Lod!;
        var group = slot.AttachComponent<LodGroup>();
        float scale = MathF.Max(node.Global.MultiplyVector(float3.Right).Length, MathF.Max(node.Global.MultiplyVector(float3.Up).Length, node.Global.MultiplyVector(float3.Forward).Length));
        foreach (var (height, nodes) in set.Levels)
        {
            float distance = height > 1e-4f ? set.Size * scale * 1.732f / height : 100000f;
            var level = group.AddLevel(distance);
            foreach (var target in nodes)
                if (target.Slot != null)
                    level.Renderers.Add(target.Slot);
        }
        group.IgnoreScale.Value = true;
    }

    private void BuildTerrain(UnityWorldTerrain terrain)
    {
        var node = terrain.Node;
        if (!node.Keep)
            return;
        // its object isn't built yet, requeue
        if (node.Slot == null)
        {
            _work.Enqueue(() => BuildTerrain(terrain));
            return;
        }
        var material = terrain.BuildMaterial(_materialHolder, _plan.Textures);
        var holder = node.Slot.AddSlot("Terrain " + terrain.Data.Name);
        Slot? probePoint = null;
        foreach (var chunk in terrain.Chunks)
        {
            var c = chunk;
            _work.Enqueue(() =>
            {
                var slot = holder.AddSlot(c.Name);
                var provider = slot.AttachComponent<MeshProvider>();
                provider.URL.Value = c.Uri;
                var draw = slot.AttachComponent<MeshRenderer>();
                draw.Mesh.Target = provider;
                draw.Material.Target = material;
                if (Lightmaps?.Assignments.TryGetValue(terrain.Doc.FileId, out var assignment) == true
                    && _lightmaps.TryGetValue(assignment.Index, out var lighting))
                {
                    var receiver = slot.AttachComponent<LightmapReceiver>();
                    receiver.Renderer.Target = draw;
                    receiver.Lighting.Target = lighting;
                    receiver.UVScaleOffset.Value = assignment.Uv;
                }
                else
                {
                    // terrain uvs span the whole terrain so the pieces unwrap like any other mesh - xlinka
                    if (CarryBakeSettings(node, draw, terrain.Doc["m_ReceiveGI"]?.Int(1) ?? 1, terrain.Doc["m_ScaleInLightmap"]?.Float(1f) ?? 1f, false) is { } carried)
                        carried.ProbePoint.Target = probePoint ??= TerrainProbePoint(holder, terrain.Middle);
                }
                if (!terrain.CastsShadows)
                    draw.ShadowCastMode.Value = ShadowCastMode.Off;
                if (terrain.Solid)
                {
                    var collider = slot.AttachComponent<MeshCollider>();
                    collider.Mesh.Target = provider;
                    collider.CharacterSolid.Value = true;
                    _stats.Colliders++;
                }
                _stats.Slots++;
                _stats.Renderers++;
            });
        }
    }

    // the author's terrain is one object lit from the probes at its middle, our pieces have to sample there too - xlinka
    private static Slot TerrainProbePoint(Slot holder, float3 middle)
    {
        var point = holder.AddSlot("Probe point");
        point.LocalPosition.Value = middle;
        return point;
    }

    private void PlaceAtSpawn()
    {
        if (_spawn?.Slot is not { } spawn)
            return;
        Root.LocalPosition.Value = Root.LocalPosition.Value - _spawn.Global.MultiplyPoint(float3.Zero);
        if (Root.World.RootSlot.GetComponentInChildren<SpawnZone>() != null)
            return;
        // arrivals face the object's +Z, users here look along -Z
        var arrival = spawn.AddSlot("Arrival");
        arrival.LocalRotation.Value = floatQ.AxisAngle(float3.Up, MathF.PI);
        var area = arrival.AttachComponent<SpawnZone>();
        if (_spawnRadius > 0.01f)
        {
            var generator = arrival.AttachComponent<RingPointSource>();
            generator.Radius.Value = _spawnRadius;
            area.Points.Target = generator;
        }
    }
}
