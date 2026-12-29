// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// entries include required companions such as renderers and colliders
// omit components whose default setup steals the view or cannot work on a new slot - xlinka
public static class CreateNewCatalog
{
    public sealed class Entry
    {
        public string Name = string.Empty;
        public LocaleText Label;
        public Action<Slot> Build = null!;
        public bool OpensInspector;
    }

    public sealed class Node
    {
        public string Name = string.Empty;
        public LocaleText Label;
        public string Path = string.Empty;
        public readonly SortedDictionary<string, Node> Subcategories = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<Entry> Entries = new();
    }

    public static readonly Node Root = new();

    public static void Add(string path, string name, Action<Slot> build, bool opensInspector = false)
        => Add(path, LocaleText.Plain(name), build, opensInspector);

    // the English is the made slot's name, the row shows the line in each machine's language
    public static void Add(string path, in LocaleText label, Action<Slot> build, bool opensInspector = false)
    {
        Folder(path).Entries.Add(new Entry
        {
            Name = label.Fallback ?? string.Empty,
            Label = label,
            Build = build,
            OpensInspector = opensInspector,
        });
    }

    public static void LabelFolder(string path, in LocaleText label) => Folder(path).Label = label;

    private static Node Folder(string? path)
    {
        var node = Root;
        foreach (var part in (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!node.Subcategories.TryGetValue(part, out var child))
            {
                child = new Node
                {
                    Name = part,
                    Label = LocaleText.Plain(part),
                    Path = node.Path.Length == 0 ? part : node.Path + "/" + part,
                };
                node.Subcategories[part] = child;
            }
            node = child;
        }
        return node;
    }

    private static void SpawnDropdown(Slot slot)
    {
        UI.StarterCanvas.Build(slot);
        slot.SlotName.Value = "Dropdown";
        slot.GetComponent<Helio.UI.Canvas>()!.Size.Value = new float2(400f, 300f);
        var panel = slot.FindChild("Panel", recursive: false)!;
        panel.GetComponent<Helio.UI.Layout.VerticalLayout>()!.StretchHeight.Value = false;
        var dropdown = panel.AddSlot("Dropdown").AttachComponent<Helio.UI.Dropdown>();
        for (int i = 1; i <= 3; i++)
            dropdown.Options.Add(CreateNewLocale.Option(i).Resolve());
    }

    // every material kind as its own orb, under its component's category, so New and Convert on a material tool can
    // offer each one -xlinka
    private static void AddMaterialKinds()
    {
        const string root = "Assets/Materials";
        var kinds = typeof(MaterialProvider).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(MaterialProvider).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
            .Select(t => (Type: t, Category: t.GetCustomAttribute<ComponentCategoryAttribute>()?.Category))
            .Where(k => k.Category != null && k.Category.StartsWith(root, StringComparison.Ordinal))
            .OrderBy(k => k.Category, StringComparer.Ordinal)
            .ThenBy(k => KindName(k.Type), StringComparer.Ordinal)
            .ToList();
        foreach (var (type, category) in kinds)
        {
            var kind = type;
            Add("Materials" + category!.Substring(root.Length), KindName(kind),
                slot => MaterialOrb.Build(slot, (MaterialProvider)slot.AttachComponent(kind)));
        }
    }

    // LitMaterial -> "PBS Metallic", ToonExtendedMaterial -> "Toon Extended", UIUnlitMaterial -> "UI Unlit"
    private static string KindName(Type type)
    {
        var name = ComponentLabels.Of(type);
        if (name.EndsWith("Material", StringComparison.Ordinal) && name.Length > "Material".Length)
            name = name.Substring(0, name.Length - "Material".Length);
        name = name.Replace('_', ' ');
        return Regex.Replace(name, "(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ").Replace("  ", " ").Trim();
    }

    public static Node? GetNode(string? path)
    {
        var node = Root;
        foreach (var part in (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!node.Subcategories.TryGetValue(part, out var child))
                return null;
            node = child;
        }
        return node;
    }

    static CreateNewCatalog()
    {
        LabelFolder("Text", CreateNewLocale.GroupText);
        LabelFolder("UI", CreateNewLocale.GroupUI);
        LabelFolder("Object", CreateNewLocale.GroupObject);
        LabelFolder("Materials", CreateNewLocale.GroupMaterials);
        LabelFolder("Wizards", CreateNewLocale.GroupWizards);
        LabelFolder("3D Model", CreateNewLocale.GroupModel);
        LabelFolder("Collider", CreateNewLocale.GroupCollider);
        LabelFolder("Light", CreateNewLocale.GroupLight);
        LabelFolder("Tools", CreateNewLocale.GroupTools);
        LabelFolder("Tools/Brushes", CreateNewLocale.GroupBrushes);

        Add("", CreateNewLocale.EmptyObject, _ => { }, opensInspector: true);

        // no emitter = fallback disc spray over a 24.5 m half-extent. emitter with no Rate emits fuck all, no default
        Add("", CreateNewLocale.ParticleSystem, SpawnParticles);

        Add("Text", CreateNewLocale.TextBasic, slot => SpawnText(slot, outline: false));
        Add("Text", CreateNewLocale.TextOutline, slot => SpawnText(slot, outline: true));

        Add("UI", CreateNewLocale.Canvas, UI.StarterCanvas.Build);
        Add("UI", CreateNewLocale.Dropdown, SpawnDropdown);
        Add("UI", CreateNewLocale.Notes, SpawnBoard<UI.Boards.NotesBoard>);
        Add("UI", CreateNewLocale.KanbanBoard, SpawnBoard<UI.Boards.KanbanBoard>);

        Add("Object", CreateNewLocale.AvatarStudio, SpawnAvatarStudio);
        Add("Object", CreateNewLocale.Seat, SpawnSeat);
        Add("Object", CreateNewLocale.GlowMarker, SpawnGlowMarker);
        Add("Object", CreateNewLocale.ReflectionProbe, SpawnReflectionProbe);
        Add("Object", CreateNewLocale.Mirror, SpawnMirror);
        Add("Object", CreateNewLocale.Keyboard, SpawnKeyboard);

        // blank material orb with its shader graph open above it and a Material Output ready to wire
        // the orb wears whatever the graph makes, the material tool takes it to anything else
        Add("Materials", CreateNewLocale.ShaderGraph, slot => Lumora.Core.Scripting.ShaderGraphMaterials.BuildOrb(slot));
        AddMaterialKinds();

        // wizards open a panel instead of spawning an object, so the slot the browser made for the entry is dropped first
        Add("Wizards", CreateNewLocale.WizardLighting, slot =>
        {
            var world = slot.World;
            slot.Destroy();
            if (world != null)
                LightingWizard.Spawn(world);
        });

        Add("Wizards", CreateNewLocale.WizardProbes, slot =>
        {
            var world = slot.World;
            slot.Destroy();
            if (world != null)
                ReflectionWizard.Spawn(world);
        });

        Add("Wizards", CreateNewLocale.WizardLightBaking, slot =>
        {
            var world = slot.World;
            slot.Destroy();
            if (world != null)
                LightBakingWizard.Spawn(world);
        });

        Add("Wizards", CreateNewLocale.WizardLoom, slot =>
        {
            var world = slot.World;
            slot.Destroy();
            if (world != null)
                LoomDiagnostic.Spawn(world);
        });

        Add("Wizards", CreateNewLocale.WizardUser, slot =>
        {
            var world = slot.World;
            slot.Destroy();
            if (world != null)
                UserInspectorPanel.Spawn(world);
        });

        Add("Wizards", CreateNewLocale.WizardColliders, slot =>
        {
            var world = slot.World;
            slot.Destroy();
            if (world != null)
                ColliderWizard.Spawn(world);
        });

        Add("Wizards", CreateNewLocale.WizardTextures, slot =>
        {
            var world = slot.World;
            slot.Destroy();
            if (world != null)
                TransferTextureWizard.Spawn(world);
        });

        Add("3D Model", CreateNewLocale.Box, slot => SpawnPrimitive(slot, ToolShape.Box));
        Add("3D Model", CreateNewLocale.Sphere, slot => SpawnPrimitive(slot, ToolShape.Sphere));
        Add("3D Model", CreateNewLocale.Capsule, slot => SpawnPrimitive(slot, ToolShape.Capsule));
        Add("3D Model", CreateNewLocale.Cone, slot => SpawnPrimitive(slot, ToolShape.Cone));
        Add("3D Model", CreateNewLocale.Cylinder, slot => SpawnPrimitive(slot, ToolShape.Cylinder));
        // Quad and Circle are single-sided so must be double-sided here or a shape spawned facing away renders bugger all
        Add("3D Model", CreateNewLocale.Quad, SpawnQuad);
        Add("3D Model", CreateNewLocale.Circle, slot => SpawnDisc(slot, segments: 32, name: "Circle"));
        Add("3D Model", CreateNewLocale.Triangle, SpawnTriangle);
        Add("3D Model", CreateNewLocale.Ring, SpawnRing);
        Add("3D Model", CreateNewLocale.Ramp, SpawnRamp);

        Add("Collider", CreateNewLocale.Box, slot => SpawnCollider(slot, ColliderKind.Box));
        Add("Collider", CreateNewLocale.Sphere, slot => SpawnCollider(slot, ColliderKind.Sphere));
        Add("Collider", CreateNewLocale.Capsule, slot => SpawnCollider(slot, ColliderKind.Capsule));
        Add("Collider", CreateNewLocale.Cylinder, slot => SpawnCollider(slot, ColliderKind.Cylinder));
        Add("Collider", CreateNewLocale.Cone, slot => SpawnCollider(slot, ColliderKind.Cone));

        Add("Light", CreateNewLocale.LightPoint, slot => SpawnLight(slot, LightType.Point));
        Add("Light", CreateNewLocale.LightSpot, slot => SpawnLight(slot, LightType.Spot));
        Add("Light", CreateNewLocale.LightDirectional, slot => SpawnLight(slot, LightType.Directional));

        Add("Tools", CreateNewLocale.DevTool, slot => SpawnTool<DevToolItem>(slot));
        Add("Tools", CreateNewLocale.ShapeTool, slot => SpawnTool<ShapeTool>(slot));
        Add("Tools", CreateNewLocale.LightTool, slot => SpawnTool<LightTool>(slot));
        Add("Tools", CreateNewLocale.MaterialTool, slot => SpawnTool<MaterialTool>(slot));
        Add("Tools", CreateNewLocale.TintTool, slot => SpawnTool<TintTool>(slot));
        Add("Tools", CreateNewLocale.GlueTool, slot => SpawnTool<GlueTool>(slot));
        Add("Tools", CreateNewLocale.MeshColliderTool, slot => SpawnTool<MeshColliderTool>(slot));
        Add("Tools", CreateNewLocale.JointTool, slot => SpawnTool<JointTool>(slot));
        Add("Tools", CreateNewLocale.Duplicator, slot => SpawnTool<DuplicatorTool>(slot));
        Add("Tools", CreateNewLocale.MeterTool, slot => SpawnTool<MeterTool>(slot));
        Add("Tools", CreateNewLocale.MicTool, slot => SpawnTool<MicTool>(slot));
        Add("Tools", CreateNewLocale.ScriptNodeTool, slot => SpawnTool<ScriptNodeTool>(slot));
        Add("Tools", CreateNewLocale.Camera, SpawnCamera);
        Add("Tools", CreateNewLocale.CameraAnchor, SpawnCameraAnchor);
        Add("Tools", CreateNewLocale.CameraLeaveOut, slot => SpawnTool<CameraLeaveOutTool>(slot));
        foreach (var tip in Enum.GetValues<BrushTip>())
        {
            var pick = tip;
            Add("Tools/Brushes", BrushTool.PresetName(pick), slot => slot.AttachComponent<BrushTool>().UsePreset(pick));
        }
    }

    // RECIPES

    private const float DefaultSize = 0.25f;

    // mirrors the renderer's TEMP_LAYER. editor chrome lives here, cameras and reflection probes mask it out
    private const int TempLayer = 1 << 2;

    private static readonly colorHDR DefaultTint = new(0.72f, 0.74f, 0.80f, 1f);

    // primitive recipe lifted from ShapeTool not re-derived, that path already makes a visible, grabbable, correctly
    // collided object
    private static void SpawnPrimitive(Slot slot, ToolShape shape)
    {
        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = DefaultTint;
        material.Metallic.Value = 0.1f;
        material.Smoothness.Value = 0.35f;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = BuildPrimitiveMesh(slot, shape, DefaultSize);
        BuildPrimitiveCollider(slot, shape, DefaultSize);
        slot.AttachComponent<Grabbable>();
    }

    private static Component BuildPrimitiveMesh(Slot slot, ToolShape shape, float size)
    {
        switch (shape)
        {
            case ToolShape.Sphere:
                {
                    var mesh = slot.AttachComponent<SphereMesh>();
                    mesh.Radius.Value = size * 0.5f;
                    mesh.Segments.Value = 24;
                    mesh.Rings.Value = 14;
                    return mesh;
                }
            case ToolShape.Cylinder:
                {
                    var mesh = slot.AttachComponent<CylinderMesh>();
                    mesh.Radius.Value = size * 0.5f;
                    mesh.Height.Value = size;
                    mesh.Segments.Value = 24;
                    return mesh;
                }
            case ToolShape.Cone:
                {
                    var mesh = slot.AttachComponent<ConeMesh>();
                    mesh.BottomRadius.Value = size * 0.5f;
                    mesh.TopRadius.Value = 0f;
                    mesh.Height.Value = size;
                    mesh.Segments.Value = 24;
                    return mesh;
                }
            case ToolShape.Capsule:
                {
                    var mesh = slot.AttachComponent<CapsuleMesh>();
                    mesh.Radius.Value = size * 0.25f;
                    mesh.Height.Value = size;
                    mesh.Segments.Value = 20;
                    return mesh;
                }
            default:
                {
                    var mesh = slot.AttachComponent<BoxMesh>();
                    mesh.Size.Value = float3.One * size;
                    return mesh;
                }
        }
    }

    private static void BuildPrimitiveCollider(Slot slot, ToolShape shape, float size)
    {
        switch (shape)
        {
            case ToolShape.Sphere:
                slot.AttachComponent<SphereCollider>().Radius.Value = size * 0.5f;
                break;
            case ToolShape.Cylinder:
                {
                    var collider = slot.AttachComponent<CylinderCollider>();
                    collider.Radius.Value = size * 0.5f;
                    collider.Height.Value = size;
                    break;
                }
            case ToolShape.Cone:
                {
                    var collider = slot.AttachComponent<ConeCollider>();
                    collider.Radius.Value = size * 0.5f;
                    collider.Height.Value = size;
                    break;
                }
            case ToolShape.Capsule:
                {
                    var collider = slot.AttachComponent<CapsuleCollider>();
                    collider.Radius.Value = size * 0.25f;
                    collider.Height.Value = size;
                    break;
                }
            default:
                slot.AttachComponent<BoxCollider>().Size.Value = float3.One * size;
                break;
        }
    }

    private static void SpawnQuad(Slot slot)
    {
        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = DefaultTint;
        material.Metallic.Value = 0.1f;
        material.Smoothness.Value = 0.35f;
        material.Culling.Value = Culling.None;

        var mesh = slot.AttachComponent<QuadMesh>();
        mesh.Size.Value = new float2(DefaultSize, DefaultSize);
        // two-sided comes from the material culling below NOT DualSided, that builds a second quad rotated 180
        // degrees exactly coplanar with this one and the two z-fight like shit
        mesh.DoubleSided.Value = false;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;

        var collider = slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(DefaultSize, DefaultSize, 0.005f);
        // flat and double-sided, so cast from both faces or the shadow vanishes when the light is behind it
        renderer.ShadowCastMode.Value = Components.ShadowCastMode.TwoSided;
        slot.AttachComponent<Grabbable>();
    }

    private static void SpawnDisc(Slot slot, int segments, string name)
    {
        slot.SlotName.Value = name;

        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = DefaultTint;
        material.Metallic.Value = 0.1f;
        material.Smoothness.Value = 0.35f;
        // a disc is one-sided geometry, the material draws both faces or half of every view is empty
        material.Culling.Value = Culling.None;

        var mesh = slot.AttachComponent<CircleMesh>();
        mesh.Radius.Value = DefaultSize * 0.5f;
        mesh.Segments.Value = segments;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;

        var collider = slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(DefaultSize, DefaultSize, 0.005f);
        // flat and double-sided, so cast from both faces or the shadow vanishes when the light is behind it
        renderer.ShadowCastMode.Value = Components.ShadowCastMode.TwoSided;
        slot.AttachComponent<Grabbable>();
    }

    private static void SpawnTriangle(Slot slot)
    {
        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = DefaultTint;
        material.Metallic.Value = 0.1f;
        material.Smoothness.Value = 0.35f;
        // single sided geometry so the material draws both faces
        material.Culling.Value = Culling.None;

        float h = DefaultSize * 0.5f;
        var mesh = slot.AttachComponent<TriangleMesh>();
        mesh.Vertex0.Position.Value = new float3(-h, -h, 0f);
        mesh.Vertex1.Position.Value = new float3(0f, h, 0f);
        mesh.Vertex2.Position.Value = new float3(h, -h, 0f);

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;
        renderer.ShadowCastMode.Value = Components.ShadowCastMode.TwoSided;

        slot.AttachComponent<BoxCollider>().Size.Value = new float3(DefaultSize, DefaultSize, 0.005f);
        slot.AttachComponent<Grabbable>();
    }

    private static void SpawnRamp(Slot slot)
    {
        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = DefaultTint;
        material.Metallic.Value = 0.1f;
        material.Smoothness.Value = 0.35f;

        var mesh = slot.AttachComponent<RampMesh>();
        mesh.Length.Value = DefaultSize;
        mesh.Height.Value = DefaultSize * 0.5f;
        mesh.Width.Value = DefaultSize;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;
        mesh.CreateCollider();
        slot.AttachComponent<Grabbable>();
    }

    private static void SpawnRing(Slot slot)
    {
        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = DefaultTint;
        material.Metallic.Value = 0.1f;
        material.Smoothness.Value = 0.35f;
        material.Culling.Value = Culling.None;

        var mesh = slot.AttachComponent<RingMesh>();
        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;

        var collider = slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(DefaultSize, DefaultSize, 0.01f);
        // flat and double-sided, so cast from both faces or the shadow vanishes when the light is behind it
        renderer.ShadowCastMode.Value = Components.ShadowCastMode.TwoSided;
        slot.AttachComponent<Grabbable>();
    }

    private enum ColliderKind { Box, Sphere, Capsule, Cylinder, Cone }

    // a bare collider is invisible and cant be seen to grab, a dead button. so it gets a translucent hull of the same
    // shape, the object IS the collider
    private static void SpawnCollider(Slot slot, ColliderKind kind)
    {
        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = new colorHDR(0.35f, 0.85f, 0.55f, 0.30f);
        material.BlendMode.Value = BlendMode.Alpha;
        material.Culling.Value = Culling.None;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;

        switch (kind)
        {
            case ColliderKind.Sphere:
                renderer.Mesh.Target = BuildPrimitiveMesh(slot, ToolShape.Sphere, DefaultSize);
                slot.AttachComponent<SphereCollider>().Radius.Value = DefaultSize * 0.5f;
                break;
            case ColliderKind.Capsule:
                {
                    renderer.Mesh.Target = BuildPrimitiveMesh(slot, ToolShape.Capsule, DefaultSize);
                    var collider = slot.AttachComponent<CapsuleCollider>();
                    collider.Radius.Value = DefaultSize * 0.25f;
                    collider.Height.Value = DefaultSize;
                    break;
                }
            case ColliderKind.Cylinder:
                {
                    renderer.Mesh.Target = BuildPrimitiveMesh(slot, ToolShape.Cylinder, DefaultSize);
                    var collider = slot.AttachComponent<CylinderCollider>();
                    collider.Radius.Value = DefaultSize * 0.5f;
                    collider.Height.Value = DefaultSize;
                    break;
                }
            case ColliderKind.Cone:
                {
                    renderer.Mesh.Target = BuildPrimitiveMesh(slot, ToolShape.Cone, DefaultSize);
                    var collider = slot.AttachComponent<ConeCollider>();
                    collider.Radius.Value = DefaultSize * 0.5f;
                    collider.Height.Value = DefaultSize;
                    break;
                }
            default:
                renderer.Mesh.Target = BuildPrimitiveMesh(slot, ToolShape.Box, DefaultSize);
                slot.AttachComponent<BoxCollider>().Size.Value = float3.One * DefaultSize;
                break;
        }

        slot.AttachComponent<Grabbable>();
    }

    // a light has no geometry so it spawns with a small emissive bulb to see and grab
    // directional is tamed on purpose, both shipping world templates already have a sun and a second at stock
    // settings costs four bloody full-map shadow splits out to 60 m
    private static void SpawnLight(Slot slot, LightType type)
    {
        var light = slot.AttachComponent<Light>();
        light.Type.Value = type;

        if (type == LightType.Directional)
        {
            light.Intensity.Value = 0.35f;
            light.Shadows.Value = ShadowType.None;
        }
        else
        {
            light.Intensity.Value = 1.2f;
            light.Range.Value = 4f;
            // a lamp shadows nearby and stops across the room. thirty catalog lamps at stock settings = thirty
            // unbounded cube-shadow lights forever, fuck that
            // an unshadowed light is close to free and its shadow is six face renders so the shadow is what fades
            light.ShadowFadeDistance.Value = 8f;
        }

        var bulb = slot.AddSlot("Bulb");
        var material = bulb.AttachComponent<LitMaterial>();
        material.BaseColor.Value = new colorHDR(0.1f, 0.1f, 0.1f, 1f);
        material.GlowColor.Value = new colorHDR(1.6f, 1.5f, 1.15f, 1f);

        var mesh = bulb.AttachComponent<SphereMesh>();
        mesh.Radius.Value = 0.03f;
        mesh.Segments.Value = 16;
        mesh.Rings.Value = 10;

        var renderer = bulb.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;

        slot.AttachComponent<SphereCollider>().Radius.Value = 0.05f;
        slot.AttachComponent<Grabbable>();
    }

    private static void SpawnText(Slot slot, bool outline)
    {
        var text = slot.AttachComponent<TextRenderer>();
        text.Text.Value = "Text";
        text.Size.Value = 0.1f;
        text.Color.Value = new color(1f, 1f, 1f, 1f);
        text.TrueTagColors.Value = true;
        // a text renderer with no font is an empty mesh and renders fuck all, the shared world font isnt optional
        if (SharedFont(slot.World) is { } font)
            text.Font.Target = font;

        if (outline)
        {
            text.OutlineColor.Value = new colorHDR(0f, 0f, 0f, 0.9f);
            text.OutlineThickness.Value = 1f;
        }

        // the box follows what the text draws, so the end of a long line and every line under the first still grab -xlinka
        var collider = slot.AttachComponent<BoxCollider>();
        var fit = slot.AttachComponent<Utility.BoundsDriver>();
        fit.Source.Target = text;
        fit.Size.DriveTarget(collider.Size);
        fit.Center.DriveTarget(collider.Offset);
        // glyphs are flat, keep the box a centimetre deep
        fit.Padding.Value = new float3(0f, 0f, 0.01f);
        var grabbable = slot.AttachComponent<Grabbable>();
        grabbable.Scalable.Value = true;
    }

    private static FontProvider? SharedFont(World? world)
    {
        if (world?.RootSlot == null)
            return null;

        var shared = world.RootSlot.FindChildOrAdd("Shared Assets");
        var provider = shared.GetComponent<FontProvider>();
        if (provider != null)
            return provider;

        provider = shared.AttachComponent<FontProvider>();
        var url = ImportPanel.ResolveFontUrl(world);
        if (url != null)
            provider.URL.Value = url;
        return provider;
    }

    private static void SpawnParticles(Slot slot)
    {
        var system = slot.AttachComponent<ParticleSystem>();
        system.MaxParticles.Value = 240;
        // World space on purpose, this one is made to be grabbed and swung it leaves its stream in the air behind it
        system.Space.Value = Lumora.Simulation.Particles.ParticleSpace.World;

        // emitter is mandatory, without one the system runs its built-in disc spray over a 24.5 m half-extent
        // no Rate emits nothing, Rate has no default, great
        var nozzle = slot.AddSlot("Nozzle");
        var emitter = nozzle.AttachComponent<ConeEmitter>();
        emitter.System.Target = system;
        emitter.Rate.Value = 110f;
        emitter.Radius.Value = 0.05f;
        emitter.Angle.Value = 13f;

        // a bare system draws plain balls, soft camera-facing sprites are the better start
        var look = slot.AttachComponent<ParticleQuadRenderer>();
        look.System.Target = system;
        look.Blend.Value = ParticleBlendMode.Additive;

        // keep a handle for direct grabs, pointing rays pass through the effect
        var handle = slot.AttachComponent<SphereCollider>();
        handle.Radius.Value = 0.1f;
        handle.SkipRaycasts.Value = true;
        handle.CharacterSolid.Value = false;
        slot.AttachComponent<Grabbable>();
    }

    private static void SpawnAvatarStudio(Slot slot)
    {
        slot.AttachComponent<Avatar.AvatarStudio>();
    }

    private static void SpawnSeat(Slot slot)
    {
        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = new colorHDR(0.30f, 0.32f, 0.38f, 1f);
        material.Metallic.Value = 0.2f;
        material.Smoothness.Value = 0.4f;

        var mesh = slot.AttachComponent<BoxMesh>();
        mesh.Size.Value = new float3(0.6f, 0.08f, 0.5f);

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;

        var collider = slot.AttachComponent<BoxCollider>();
        collider.Size.Value = new float3(0.6f, 0.08f, 0.5f);
        collider.Type.Value = ColliderType.Static;

        var seat = slot.AttachComponent<Avatar.Seat>();
        seat.PreserveUpOnExit.Value = true;
    }

    private static void SpawnGlowMarker(Slot slot)
    {
        var glow = slot.AttachComponent<GlowCircle>();
        glow.Setup(0.5f, 0.08f, new colorHDR(0.35f, 0.85f, 1f, 1f));
    }

    private static void SpawnReflectionProbe(Slot slot)
    {
        var probe = slot.AttachComponent<ReflectionProbe>();
        probe.UpdateMode.Value = ProbeUpdateMode.Always;
        probe.DebugVisual.Value = true;

        // ReflectionProbe owns wire bounds and a local chrome preview kept out of capture. grab the probe itself so
        // its capture point follows the sphere
        slot.AttachComponent<SphereCollider>().Radius.Value = 0.15f;
        slot.AttachComponent<Grabbable>();
    }

    private static void SpawnCameraAnchor(Slot slot)
    {
        var head = slot.World?.LocalUser?.Root?.HeadPosition;
        var toward = head.HasValue ? head.Value - slot.GlobalPosition : float3.Zero;
        if (toward.LengthSquared > 1e-6f)
            slot.GlobalRotation = Lumora.Core.Photos.PhotoShot.Looking(toward.Normalized, float3.Up);
        slot.AttachComponent<CameraAnchor>();
    }

    private static void SpawnKeyboard(Slot slot)
    {
        UI.VrKeyboardLayout.Build(slot);
        slot.LocalScale.Value = float3.One * UI.VrKeyboardLayout.PanelScale;
        var head = slot.World?.LocalUser?.Root?.HeadPosition;
        var toViewer = head.HasValue ? head.Value - slot.GlobalPosition : float3.Zero;
        toViewer.y = 0f;
        if (toViewer.LengthSquared > 1e-6f)
            slot.GlobalRotation = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toViewer.x, toViewer.z));
    }

    private static void SpawnBoard<T>(Slot slot) where T : UI.Boards.WritingSurface, new()
    {
        slot.AttachComponent<T>();
        if (slot.World is { } world)
            InspectorSpawnPose.PlaceInFront(slot, world, 1f);
    }

    private static void SpawnTool<T>(Slot slot) where T : ToolItem, new()
    {
        slot.AttachComponent<T>();
    }

    // favourite can arrive after its fetch so late attaches go in the makers own allocation
    private static void SpawnCamera(Slot slot) => FavouriteSpawn.Fill<PhotoCamera>(slot, FavouriteKind.Camera, camera =>
    {
        if (slot.IsDestroyed)
            return;
        using var own = slot.World.EnterSpawnAllocation();
        if (camera == null)
            slot.AttachComponent<PhotoCamera>();
        else
            camera.Operator.Target = slot.World.LocalUser!;
    });

    private static void SpawnMirror(Slot slot) => FavouriteSpawn.Fill<Mirror>(slot, FavouriteKind.Mirror, mirror =>
    {
        if (slot.IsDestroyed || mirror != null)
            return;
        using var own = slot.World.EnterSpawnAllocation();
        var head = slot.World.LocalUser?.Root?.HeadPosition;
        if (head.HasValue)
        {
            var toward = head.Value - slot.GlobalPosition;
            toward.y = 0f;
            if (toward.LengthSquared > 1e-6f)
                slot.GlobalRotation = floatQ.AxisAngleRad(float3.Up, MathF.Atan2(-toward.x, -toward.z));
        }
        Mirror.SetUp(slot);
    });
}
