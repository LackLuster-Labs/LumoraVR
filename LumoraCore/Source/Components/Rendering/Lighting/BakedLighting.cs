// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Phos;
using Lumora.Core.Security;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Lighting")]
public sealed class BakedLighting : ImplementableComponent, ICustomInspectorUI, IInspectorActionHandler
{
    public readonly SyncRef<Slot> Scope;
    public readonly AssetRef<LightmapAsset> Data;
    public readonly Sync<LightmapQuality> Quality;
    public readonly Sync<float> TexelSize;
    public readonly Sync<int> Bounces;
    public readonly Sync<int> MaxAtlasSize;
    public readonly Sync<bool> Directional;
    public readonly Sync<bool> Interior;
    public readonly Sync<color> EnvironmentColor;
    public readonly Sync<float> EnvironmentEnergy;
    // on, the bake is lit by the world's own sky and ambient as the world draws them, off uses EnvironmentColor - xlinka
    public readonly Sync<bool> SkyFromWorld;

    // atlases from a package stay shared, the renderer converts the lighting convention - xlinka
    public readonly AssetRef<TextureAsset> ImportedColor;
    public readonly AssetRef<TextureAsset> ImportedDirection;
    public readonly AssetRef<TextureAsset> ImportedShadowMask;
    public readonly AssetRef<LightProbeAsset> ImportedProbes;
    public readonly Sync<LightmapEncoding> ImportedEncoding;
    public readonly Sync<bool> ImportedSrgb;
    public readonly Sync<float> DecodeMultiplier;
    public readonly Sync<float> DecodeExponent;
    public readonly Sync<int> ShadowMaskChannel;
    [HideInInspector] public readonly SyncRef<Slot> GeneratedAssets;

    public bool IsReady { get; private set; }
    public bool BakeRequested { get; private set; }
    public bool CancelRequested { get; private set; }
    public bool IsBaking { get; set; }
    public string Status { get; set; } = "No bake";
    public float Progress { get; set; }
    public Slot BakeScope => Scope.Target ?? Slot;

    public BakedLighting()
    {
        Scope = new(this);
        Data = new(this);
        Quality = new(this, LightmapQuality.Medium);
        TexelSize = new(this, 0.2f);
        Bounces = new(this, 3);
        MaxAtlasSize = new(this, 2048);
        Directional = new(this, true);
        Interior = new(this, false);
        EnvironmentColor = new(this, color.White);
        EnvironmentEnergy = new(this, 0.1f);
        SkyFromWorld = new(this, true);
        ImportedColor = new(this);
        ImportedDirection = new(this);
        ImportedShadowMask = new(this);
        ImportedProbes = new(this);
        ImportedEncoding = new(this, LightmapEncoding.Linear);
        ImportedSrgb = new(this, false);
        DecodeMultiplier = new(this, 1f);
        DecodeExponent = new(this, 1f);
        ShadowMaskChannel = new(this, -1);
        GeneratedAssets = new(this);
    }

    // a bake saved before the world's sky was used keeps a colour someone picked, the old white placeholder goes to the sky - xlinka
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!SkyFromWorld.ValueCameFromData && (EnvironmentColor.Value != color.White || MathF.Abs(EnvironmentEnergy.Value - 0.1f) > 1e-6f))
            SkyFromWorld.Value = false;
    }

    public void RequestBake()
    {
        if (World?.IsAuthority != true || IsBaking || BakeRequested) return;
        if (!BakeScope.GetComponentsInChildren<LightmapReceiver>().Any(r => r.Lighting.Target == this)) MarkStaticScope(claimUnassigned: false);
        CancelRequested = false;
        BakeRequested = true;
        Status = "Waiting for renderer";
        RunApplyChanges();
    }

    public bool TakeBakeRequest()
    {
        bool requested = BakeRequested;
        BakeRequested = false;
        return requested;
    }

    // unowned receivers get claimed by the bake a slice at a time as it reads them, a fresh import would otherwise
    // change tens of thousands in one update - xlinka
    public void MarkStaticScope(bool claimUnassigned = true)
    {
        if (World?.IsAuthority != true || IsBaking) return;
        foreach (var renderer in BakeScope.GetComponentsInChildren<MeshRenderer>().ToArray())
        {
            var receiver = LightmapReceiver.For(renderer);
            // the bake checks again anyway, this just lets a whole world rebake skip the work - xlinka
            if (receiver != null && receiver.Lighting.Target == this && receiver.Renderer.Target == renderer) continue;
            if (receiver?.Lighting.Target != null && receiver.Lighting.Target != this) continue;
            if (receiver != null && receiver.Lighting.Target == null && !claimUnassigned) continue;
            if (!CanMark(renderer)) continue;
            receiver ??= renderer.Slot.AttachComponent<LightmapReceiver>();
            receiver.Renderer.Target = renderer;
            receiver.Lighting.Target = this;
        }
        foreach (var light in BakeScope.GetComponentsInChildren<Light>().ToArray())
        {
            if (!CanMark(light)) continue;
            var baked = BakedLight.For(light);
            if (baked?.Lighting.Target != null && baked.Lighting.Target != this) continue;
            baked ??= light.Slot.AttachComponent<BakedLight>();
            baked.Light.Target = light;
            baked.Lighting.Target = this;
        }
    }

    // the wizard count and bake selection must use the same filter - xlinka
    public static bool CanMark(Component component)
    {
        if (component.IsDestroyed || !component.Enabled.Value || !component.Slot.IsActive) return false;
        if (component is MeshRenderer renderer && (renderer.GetType() != typeof(MeshRenderer) || renderer.PerSurfaceOrdering)) return false;
        var slot = component.Slot;
        return !WizardReach.Hidden(slot) && slot.GetComponentInParents<UserRoot>() == null
            && slot.GetComponentInParents<RigidBody>() == null && slot.GetComponentInParents<Canvas>() == null
            && WizardReach.Judge(slot, WizardReach.Of(slot), slot.World.LocalUser, ItemSeals.CountIn(slot.World) > 0,
                ItemSeals.AccountOf(slot.World.LocalUser), out _) == WizardSkip.None;
    }

    public void CancelBake()
    {
        if (World?.IsAuthority != true) return;
        CancelRequested = true;
        if (BakeRequested && !IsBaking)
        {
            BakeRequested = false;
            Status = "Bake cancelled; previous lighting retained";
        }
    }

    // world thread only, readiness is local so peers still downloading keep real-time light - xlinka
    public void SetReady(bool ready)
    {
        if (!MarkReady(ready)) return;
        foreach (var receiver in BakeScope.GetComponentsInChildren<LightmapReceiver>())
            if (receiver.Lighting.Target == this) receiver.Refresh();
        foreach (var light in BakeScope.GetComponentsInChildren<BakedLight>())
            light.Refresh();
    }

    // readiness alone, the platform refreshes the receivers and lights a few at a time - xlinka
    public bool MarkReady(bool ready)
    {
        if (IsReady == ready) return false;
        IsReady = ready;
        return true;
    }

    public void ClearBake()
    {
        if (World?.IsAuthority != true || IsBaking || BakeRequested) return;
        Data.Target = null;
        ImportedColor.Target = null;
        ImportedDirection.Target = null;
        ImportedShadowMask.Target = null;
        ImportedProbes.Target = null!;
        var generated = GeneratedAssets.Target;
        GeneratedAssets.Target = null;
        foreach (var receiver in BakeScope.GetComponentsInChildren<LightmapReceiver>())
        {
            if (receiver.Lighting.Target != this || receiver.OriginalMesh.Target == null) continue;
            var renderer = receiver.TargetRenderer;
            if (renderer?.Mesh.Target?.Slot == generated) renderer.Mesh.Target = receiver.OriginalMesh.Target;
            receiver.OriginalMesh.Target = null;
        }
        if (generated != null && !generated.IsDestroyed && generated.Parent == Slot)
            generated.DestroyPreservingAssets(Slot);
        SetReady(false);
        Status = "No bake";
        RunApplyChanges();
    }

    // measured on the studio and canyon bakes, the area guess was 2/3 of what the unwraps took and pages held them 3/4
    // full or better. nothing unwraps under ~13 texels with padding, a twentieth on top lands within 6% - xlinka
    public const int DenoiserBorder = 10;
    public const float MeshFloor = 13f;
    public const float ChartPacking = 0.55f;
    public const float UnwrapGrowth = 1.05f;
    public const float PagePacking = 0.75f;
    public const float FitTarget = 0.9f;
    // own uv2 meshes never go under the floor, probe lit ones still shade the bake from a ProbeOnlySide patch - xlinka
    public const float OwnUvFloor = 4f;
    public const int ProbeOnlySide = 2;
    // godot keeps the whole bloody atlas in vram several times over while baking, albedo emission normals positions
    // occlusion direct and two light layers, four when directional, plus a fixed lump whatever the size - xlinka
    public const int GpuBytesPerTexelFlat = 76;
    public const int GpuBytesPerTexelDirectional = 124;
    public const long GpuFixedBytes = 256L << 20;

    public readonly record struct AtlasEstimate(double Pixels, int Meshes, int Unmeasured, bool Directional, float Texel,
        float FitTexel, float FitTexelFlat, int OwnUV2 = 0, int ProbesOnly = 0, long GpuBudget = 0)
    {
        // plus the sun's shadowmask byte, a page per light page - xlinka
        public static int BytesPerPixel(bool directional) => LightmapAsset.StoredBytesPerTexel * (directional ? 4 : 1) + 1;
        public static int GpuBytesPerPixel(bool directional) => directional ? GpuBytesPerTexelDirectional : GpuBytesPerTexelFlat;
        public long Bytes => (long)(Pixels * BytesPerPixel(Directional));
        public long GpuBytes => (long)(Pixels * GpuBytesPerPixel(Directional)) + GpuFixedBytes;
        public bool FitsStored => Bytes <= LightmapAsset.MaxBytes;
        // unknown card refuses nothing - xlinka
        public bool FitsGpu => GpuBudget <= 0 || GpuBytes <= GpuBudget;
        public bool Fits => FitsStored && FitsGpu;
        public int Megabytes => (int)(Bytes >> 20);
        public int GpuMegabytes => (int)(GpuBytes >> 20);
        public int GpuBudgetMegabytes => (int)(GpuBudget >> 20);
        public static int LimitMegabytes => LightmapAsset.MaxBytes >> 20;
    }

    // only the proportions in quarter octave steps, the overall size gets made up per renderer at bake time - xlinka
    public static int3 AspectStep(float3 size, out float magnitude)
    {
        size = new float3(MathF.Abs(size.x), MathF.Abs(size.y), MathF.Abs(size.z));
        float largest = MathF.Max(size.x, MathF.Max(size.y, size.z));
        magnitude = largest;
        if (!(largest > 0f) || !float.IsFinite(largest)) return default;
        int Step(float axis) => axis <= 0f ? -64 : System.Math.Max(-64, (int)MathF.Round(MathF.Log2(axis / largest) * 4f));
        return new int3(Step(size.x), Step(size.y), Step(size.z));
    }

    public static float3 AspectScale(int3 step) => new(MathF.Pow(2f, step.x / 4f), MathF.Pow(2f, step.y / 4f), MathF.Pow(2f, step.z / 4f));

    private static readonly ConditionalWeakTable<PhosMesh, Dictionary<int3, double>> Areas = new();

    public static double SurfaceArea(PhosMesh mesh, int3 aspect)
    {
        var known = Areas.GetValue(mesh, _ => new Dictionary<int3, double>());
        lock (known)
            if (known.TryGetValue(aspect, out double cached)) return cached;
        var scale = AspectScale(aspect);
        var points = mesh.RawPositions;
        double area = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh.Topology != PhosTopology.Triangles) continue;
            var index = submesh.RawIndices;
            for (int i = 0; i + 2 < submesh.IndexCount && i + 2 < index.Length; i += 3)
            {
                int a = index[i], b = index[i + 1], c = index[i + 2];
                if ((uint)a >= (uint)mesh.VertexCount || (uint)b >= (uint)mesh.VertexCount || (uint)c >= (uint)mesh.VertexCount) continue;
                var pa = points[a] * scale;
                area += 0.5 * float3.Cross(points[b] * scale - pa, points[c] * scale - pa).Length;
            }
        }
        lock (known) known[aspect] = area;
        return area;
    }

    private static readonly ConditionalWeakTable<PhosMesh, StrongBox<double>> UvAreas = new();

    // 0 when uv2 is missing, leaves the unit square or has no area, then it just unwraps like any other mesh - xlinka
    public static double UvDensity(PhosMesh mesh, int3 aspect)
    {
        double uv = UvAreas.GetValue(mesh, m => new StrongBox<double>(UvArea(m))).Value;
        return uv > 1e-9 ? System.Math.Sqrt(SurfaceArea(mesh, aspect) / uv) : 0;
    }

    private static double UvArea(PhosMesh mesh)
    {
        var uv = mesh.RawUV1s;
        if (!mesh.HasUV1s || uv.Length < mesh.VertexCount) return 0;
        for (int i = 0; i < mesh.VertexCount; i++)
            if (!(uv[i].x >= -0.001f && uv[i].x <= 1.001f && uv[i].y >= -0.001f && uv[i].y <= 1.001f)) return 0;
        double area = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh.Topology != PhosTopology.Triangles) continue;
            var index = submesh.RawIndices;
            for (int i = 0; i + 2 < submesh.IndexCount && i + 2 < index.Length; i += 3)
            {
                int a = index[i], b = index[i + 1], c = index[i + 2];
                if ((uint)a >= (uint)mesh.VertexCount || (uint)b >= (uint)mesh.VertexCount || (uint)c >= (uint)mesh.VertexCount) continue;
                var ab = uv[b] - uv[a];
                var ac = uv[c] - uv[a];
                area += 0.5 * System.Math.Abs((double)ab.x * ac.y - (double)ab.y * ac.x);
            }
        }
        return area;
    }

    // the estimate and the bake both size own uv2 meshes with this so they agree - xlinka
    public static float OwnUvSide(double metres, float texel, float widest)
        => (float)System.Math.Min(System.Math.Max(metres / texel, OwnUvFloor), widest);

    // from drawn surface area plus the denoiser border and loose chart packing, both measured off real bakes - xlinka
    public static AtlasEstimate EstimateAtlas(Slot space, IEnumerable<MeshRenderer> renderers, float texel, bool directional, int page)
    {
        var parts = new EstimateParts(space);
        foreach (var renderer in renderers) parts.Add(renderer);
        return parts.Estimate(texel, directional, page);
    }

    // the bake feeds this a few thousand renderers at a time so a whole world never stalls the world thread, the sums
    // need nothing from the world so they run off it - xlinka
    public sealed class EstimateParts(Slot space)
    {
        private readonly float3 _spaceScale = space.GlobalScale;
        private readonly List<double> _areas = new();
        private readonly List<double> _own = new();
        private int _unmeasured, _probesOnly;

        public void Add(MeshRenderer renderer)
        {
            var receiver = renderer.IsDestroyed ? null : LightmapReceiver.For(renderer);
            if (receiver != null && !receiver.Enabled.Value) return;
            if (receiver?.ProbesOnly == true)
            {
                _probesOnly++;
                return;
            }
            if (renderer.IsDestroyed || MeshSource.Geometry(renderer) is not { } mesh || mesh.VertexCount == 0)
            {
                _unmeasured++;
                return;
            }
            var step = AspectStep(renderer.Slot.GlobalScale / _spaceScale, out float magnitude);
            magnitude *= receiver?.EffectiveScale ?? 1f;
            if (receiver?.BakesOnOwnUV2 == true && UvDensity(mesh, step) is > 0 and var density)
                _own.Add(density * magnitude);
            else
                _areas.Add(SurfaceArea(mesh, step) * magnitude * magnitude);
        }

        public AtlasEstimate Estimate(float texel, bool directional, int page)
        {
            var areas = new List<double>(_areas);
            // a renderer still loading counts as the median one - xlinka
            if (_unmeasured > 0 && areas.Count > 0)
            {
                var sorted = areas.OrderBy(a => a).ToList();
                double typical = sorted[sorted.Count / 2];
                for (int i = 0; i < _unmeasured; i++) areas.Add(typical);
            }
            float widest = page - System.Math.Max(2, DenoiserBorder) - 2;
            int probesOnly = _probesOnly;
            var own = _own;
            double Pixels(float t)
            {
                double sum = 0;
                foreach (double a in areas)
                {
                    double side = System.Math.Min(System.Math.Max(System.Math.Sqrt(a / ChartPacking) / t + 2, MeshFloor), widest);
                    sum += (side + DenoiserBorder) * (side + DenoiserBorder) * UnwrapGrowth;
                }
                foreach (double metres in own)
                {
                    double side = OwnUvSide(metres, t, widest);
                    sum += (side + DenoiserBorder) * (side + DenoiserBorder);
                }
                sum += probesOnly * (double)(ProbeOnlySide + DenoiserBorder) * (ProbeOnlySide + DenoiserBorder);
                return sum / PagePacking;
            }
            long gpu = LightmapAsset.BakeVideoMemoryBytes;
            // smallest texel size that both stores and bakes on this card - xlinka
            float Fit(bool layered)
            {
                double budget = LightmapAsset.MaxBytes * (double)FitTarget / AtlasEstimate.BytesPerPixel(layered);
                if (gpu > 0)
                    budget = System.Math.Min(budget, (gpu * (double)FitTarget - GpuFixedBytes) / AtlasEstimate.GpuBytesPerPixel(layered));
                if (budget <= 0) return 0f;
                if (Pixels(texel) <= budget) return texel;
                float low = texel, high = 64f;
                if (Pixels(high) > budget) return 0f;
                for (int i = 0; i < 24; i++)
                {
                    float mid = (low + high) * 0.5f;
                    if (Pixels(mid) <= budget) high = mid; else low = mid;
                }
                return MathF.Ceiling(high * 100f) / 100f;
            }
            return new AtlasEstimate(Pixels(texel), areas.Count + own.Count + probesOnly, _unmeasured, directional, texel, Fit(directional), Fit(false),
                own.Count, probesOnly, gpu);
        }
    }

    public void HandleInspectorAction(string argument)
    {
        if (argument == "bake") RequestBake();
        else if (argument == "mark") MarkStaticScope();
        else if (argument == "clear") ClearBake();
        else if (argument == "cancel") CancelBake();
        else if (argument == "wizard") LightBakingWizard.Spawn(World, lighting: this);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, "Baked lighting", Status);
        InspectorStats.AddRow(ui, "Bake scope", BakeScope.Name.Value);
        if (IsBaking) InspectorStats.AddRow(ui, "Progress", $"{Progress:P0}");
        InspectorUI.RelayButton(ui, this, "bake", "Bake static lighting", 0f);
        InspectorUI.RelayButton(ui, this, "wizard", "Open baking wizard", 0f);
        InspectorUI.RelayButton(ui, this, "mark", "Mark static geometry and lights in scope", 0f);
        InspectorUI.RelayButton(ui, this, "cancel", "Cancel bake", 0f);
        InspectorUI.RelayButton(ui, this, "clear", "Clear bake", 0f);
    }

    public override void OnDestroy()
    {
        CancelRequested = true;
        SetReady(false);
        base.OnDestroy();
    }
}
