// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

public static partial class PackageTypeMap
{
    static partial void AliasesRendering(Dictionary<string, string> aliases)
    {
        aliases["LightOrb"] = "LightBulb";
        // hidden layer that no eye or camera draws = our RenderLayerOverride, which starts on it
        aliases["HiddenLayer"] = "RenderLayerOverride";
        aliases["AmbientLightSH2"] = "AmbientLight";
        aliases["ReflectionProbeSH2"] = "ProbeHarmonics";
        aliases["LegacyGlowCircle"] = "GlowCircle";
        aliases["VideoTextureProvider"] = "VideoProvider";
        aliases["CameraPortal"] = "PlanarView";
        aliases["ConstrainedDelaunayMesh"] = "PolygonMesh";
        aliases["TubeBoxMesh"] = "BoxEdgesMesh";
        aliases["SlotSegmentMesh"] = "SlotLinkMesh";
        aliases["MultiSegmentMesh"] = "SegmentListMesh";
        aliases["GradientStripTexture"] = "GradientRampTexture";
        aliases["MeshRendererMaterialRelay"] = "RendererMaterialLink";
        aliases["ParticleBirthSubEmitter"] = "ParticleSpawnOnBirth";
        aliases["ParticleDeathSubEmitter"] = "ParticleSpawnOnDeath";
        aliases["ParticleLifetimeSubEmitter"] = "ParticleSpawnWhileAlive";
        // bodies here come from the spawn, an imported one would be empty and every user lookup would bloody find it
        Carried.Add("UserRoot");
    }
}

public static partial class PackageMemberMapper
{
    static partial void ApplyRendering(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl);

    // lands nowhere, worked out at run time here, never stored
    private const string IgnoredRendering = "\u0000rendering";

    static partial void MemberAliasesRendering(Dictionary<string, Dictionary<string, string>> table)
    {
        AliasRendering(table, "LightBulb", "FlipOnTouch", "SwitchOnTouch");
        AliasRendering(table, "LightBulb", "EmissionColor", "Glow");
        AliasRendering(table, "LightBulb", "AcceptPhysicalTouch", "AcceptFingertipTouch");
        AliasRendering(table, "AmbientLight", "AmbientLight", "Harmonics");
        AliasRendering(table, "AmbientLight", "IsActive", IgnoredRendering);
        AliasRendering(table, "ProbeHarmonics", "AmbientLight", "Harmonics");
        AliasRendering(table, "ProbeHarmonics", "Order0Scale", "Band0Scale");
        AliasRendering(table, "ProbeHarmonics", "Order1Scale", "Band1Scale");
        AliasRendering(table, "ProbeHarmonics", "Order2Scale", "Band2Scale");
        AliasRendering(table, "ReflectionProbe", "SkyboxOnly", "SkyOnly");
        AliasRendering(table, "ConeMesh", "Sides", "Segments");
        AliasRendering(table, "Camera", "NearClipping", "NearClip");
        AliasRendering(table, "Camera", "FarClipping", "FarClip");
        AliasRendering(table, "Camera", "ClearColor", "BackgroundColor");
        AliasRendering(table, "Camera", "RenderTexture", "TargetTexture");
        AliasRendering(table, "Camera", "Postprocessing", "RenderPostProcessing");
        AliasRendering(table, "Camera", "UseTransformScale", "ScaleWithSlot");
        // stored as half the height, read in ApplyRendering
        AliasRendering(table, "Camera", "OrthographicSize", IgnoredRendering);
        AliasRendering(table, "BoxArrayMesh", "UV_Scales", "UVScales");
    }

    // imported V starts at the bottom so flip each picture centre to 1 - v without changing its size - xlinka
    internal static void FlipMeshPictures(Component component)
    {
        switch (component)
        {
            case Components.Meshes.QuadArrayMesh quads:
                FlipPictureParts(quads.UVs);
                break;
            case Components.Meshes.PointMesh points:
                FlipPictureParts(points.UVs);
                break;
            case Components.Meshes.PolygonMesh delaunay:
                FlipCorners(delaunay.Outline);
                foreach (var hole in delaunay.Holes)
                    FlipCorners(hole.Corners);
                break;
        }
    }

    private static void FlipPictureParts(SyncFieldList<float4> parts)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            parts[i] = new float4(part.x, 1f - part.y, part.z, part.w);
        }
    }

    private static void FlipCorners(SyncList<Components.Meshes.MeshCorner> corners)
    {
        foreach (var corner in corners)
        {
            corner.UV0.Value = Turned(corner.UV0.Value);
            corner.UV1.Value = Turned(corner.UV1.Value);
            corner.UV2.Value = Turned(corner.UV2.Value);
            corner.UV3.Value = Turned(corner.UV3.Value);
        }
    }

    private static float2 Turned(float2 uv) => new(uv.x, 1f - uv.y);

    private static void AliasRendering(Dictionary<string, Dictionary<string, string>> table, string ours, string stored, string mine)
    {
        if (!table.TryGetValue(ours, out var names))
            table[ours] = names = new Dictionary<string, string>(StringComparer.Ordinal);
        names[stored] = mine;
    }

    static partial void ApplyRendering(Component component, DataTreeDictionary data, Action<ISyncRef, string> queueReference,
        Action<object, string, IReadOnlyList<string>> queueReferenceList, Func<Uri, Uri?> remapUrl)
    {
        switch (component)
        {
            // canvas image with its own material, and materials a selector swaps onto one, see DrawInCanvasOrder
            case Helio.UI.Image when (data.TryGetNode("Material") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string material }:
                queueReference(new FoundRendering(found =>
                {
                    DrawInCanvasOrder(found);
                    return true;
                }), material);
                break;
            case Components.Utility.ReferenceSelector<IAssetProvider<MaterialAsset>> selector
                when (data.TryGetNode("Target") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string target }:
                queueReference(new FoundRendering(found =>
                {
                    if (found is Networking.Sync.SyncElement { Parent: Helio.UI.Image } && !selector.IsDestroyed)
                    {
                        foreach (var entry in selector.References)
                            DrawInCanvasOrder(entry);
                    }
                    return true;
                }), target);
                break;
            // package OrthographicSize is half the height, ours the full height
            case Components.Camera camera:
                if ((data.TryGetNode("OrthographicSize") as DataTreeDictionary)?.TryGetNode("Data") is { } halfHeight
                    && TryConvert(halfHeight, typeof(float), out var half, remapUrl, "OrthographicSize")
                    && half is float halfValue && float.IsFinite(halfValue))
                    camera.OrthographicSize.Value = halfValue * 2f;
                break;
            // a glow marker stored with its disc and ring uses those not its own built parts, one colour tints both
            case Components.GlowCircle glow:
                glow.DropBuiltParts();
                glow.RingColor.Value = glow.Color.Value;
                foreach (var (stored, part) in GlowParts)
                {
                    if ((data.TryGetNode(stored) as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string { Length: > 0 } id })
                        queueReference(new FoundRendering(found => !glow.IsDestroyed && glow.Adopt(part, found)), id);
                }
                break;
            // package grid counts points per side, ours the spans between them
            case Components.Meshes.GridMesh grid when (data.TryGetNode("Points") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeList points:
                var counts = ReadNumbers(points);
                if (counts.Length >= 2)
                {
                    grid.SegmentsX.Value = System.Math.Max(1, Whole(counts[0]) - 1);
                    grid.SegmentsY.Value = System.Math.Max(1, Whole(counts[1]) - 1);
                }
                break;
        }
    }

    // value read another way on import, name table bins it. a drive can still land on this name or its own
    private static readonly Dictionary<string, Dictionary<string, string>> DriveAliases = new(StringComparer.Ordinal)
    {
        ["Sprite"] = new(StringComparer.Ordinal) { ["Scale"] = "BorderScale" },
    };

    // where a drive or ref at a package member lands when the name table sends its value elsewhere
    // a mirror switching its pictures material drives the images own material
    internal static IWorldElement? DriveTargetOf(IWorldElement owner, string member, int index)
    {
        if (owner is not Component component || component.IsDestroyed)
            return null;
        string name;
        if (DriveAliases.TryGetValue(component.GetType().Name, out var names) && names.TryGetValue(member, out var mine))
            name = mine;
        else if (ResolveMemberName(component, member) is { Length: > 0 } resolved && resolved[0] == '\u0000')
            name = member;
        else
            return null;
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            if (component.GetSyncMemberName(i) != name)
                continue;
            var found = component.GetSyncMember(i);
            if (index < 0)
                return found as IWorldElement;
            return found is Networking.Sync.ISyncList list && index < list.Count ? list.GetElement(index) as IWorldElement : null;
        }
        return null;
    }

    // ours only orders a canvas's see-through surfaces, opaque draws first so a mirror on a canvas ends up under
    // the panel behind, brilliant. see-through at full opacity looks the same and takes its place in the order -xlinka
    private static void DrawInCanvasOrder(object? found)
    {
        if (found is not MaterialProvider material || material.IsDestroyed || material is UIUnlitMaterial or UITextMaterial)
            return;
        if (material.GetType().GetField("BlendMode")?.GetValue(material) is Sync<BlendMode> { Value: BlendMode.Opaque } blend)
            blend.Value = BlendMode.Alpha;
    }

    private static readonly (string Stored, Components.GlowCircle.Part Part)[] GlowParts =
    {
        ("_circleQuadSize", Components.GlowCircle.Part.Disc),
        ("_cylinderRadius", Components.GlowCircle.Part.Ring),
        ("_cylinderOffset", Components.GlowCircle.Part.RingSlot),
        ("_circleTint", Components.GlowCircle.Part.DiscMaterial),
        ("_cylinderTint", Components.GlowCircle.Part.RingMaterial),
    };

    private sealed class FoundRendering : ISyncRef
    {
        private readonly Func<IWorldElement, bool> _then;

        public FoundRendering(Func<IWorldElement, bool> then) => _then = then;

        public RefID Value { get => default; set { } }
        public IWorldElement Target { get => null!; set { } }
        public IWorldElement RawTarget => null!;
        public Type TargetType => typeof(IWorldElement);
        public ReferenceState State => default;
        public void Clear() { }
        public bool TrySet(IWorldElement target) => target != null && _then(target);
    }

    // whole number the vector reader reads as a float, rounded so 1023.9999 is 1024 not 1023, floats ffs
    private static int Whole(float value) => (int)System.Math.Round(value);

    // nine colours, each [r, g, b, a, profile], are our nine linear RGB coefficients
    // z, yz and xz change sign under the package's Z reflection - xlinka
    private static bool TryHarmonics(DataTreeNode node, out object? value)
    {
        value = null;
        if (node is not DataTreeList entries || entries.Count < SphericalHarmonicsL2.Count)
            return false;
        var sh = default(SphericalHarmonicsL2);
        for (int i = 0; i < SphericalHarmonicsL2.Count; i++)
        {
            var entry = entries[i] is DataTreeDictionary held ? held.TryGetNode("Data") : entries[i];
            if (entry is not DataTreeList parts)
                return false;
            var rgb = ReadNumbers(parts);
            if (rgb.Length < 3)
                return false;
            var coefficient = new float3(rgb[0], rgb[1], rgb[2]);
            if (!IsLinearProfile(parts) && HasProfile(parts))
                coefficient = new float3(Linear(rgb[0]), Linear(rgb[1]), Linear(rgb[2]));
            if (i is 2 or 5 or 7)
                coefficient = -coefficient;
            sh[i] = coefficient;
        }
        value = sh;
        return true;
    }

    private static bool HasProfile(DataTreeList list)
    {
        foreach (var entry in list.Children)
        {
            if (entry is DataTreeValue { Value: string })
                return true;
        }
        return false;
    }

    // package gamma to linear, the curve below 1, as is from 1 up
    private static float Linear(float value)
        => System.Math.Abs(value) >= 1f ? value : value < 0f ? -ColorSpace.GammaToLinear(-value) : ColorSpace.GammaToLinear(value);
}
