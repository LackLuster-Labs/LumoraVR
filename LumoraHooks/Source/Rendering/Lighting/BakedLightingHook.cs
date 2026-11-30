// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(BakedLighting))]
public sealed partial class BakedLightingHook : NodeBackedComponentHook<BakedLighting, LightmapGI>
{
    private LightmapAsset? _loaded;
    private (TextureAsset?, TextureAsset?, TextureAsset?, LightmapEncoding, float, float, int, bool, LightProbeAsset?) _imported;
    private bool _destroyed;
    private bool _loading;
    private double _pollAt;
    private SceneTree? _tree;
    private bool _publishedReady;
    public bool Ready => !_destroyed && PlatformNode?.LightData != null && Owner.Enabled.Value;
    public int AtlasCount { get; private set; }
    public int DataVersion { get; private set; }

    public static IHook<BakedLighting> Constructor() => new BakedLightingHook();
    protected override LightmapGI CreatePlatformNode() => new() { Name = "BakedLighting" };

    protected override void OnAfterAttach()
    {
        _tree = PlatformNode.GetTree();
        _tree.ProcessFrame += Poll;
    }

    private void Poll()
    {
        if (_destroyed) return;
        if (Owner.TakeBakeRequest() && !Owner.IsBaking) Bake();
        double now = Time.GetTicksMsec() / 1000.0;
        if (now < _pollAt || Owner.IsBaking || _loading) return;
        _pollAt = now + 0.5;
        SyncProperties();
    }

    protected override void SyncProperties()
    {
        if (_destroyed || Owner.IsBaking || _loading) return;
        PlatformNode.Visible = Owner.Enabled.Value;
        var data = Owner.Data.Asset;
        if (data?.RawBytes != null)
        {
            if (ReferenceEquals(data, _loaded)) { PublishReady(); return; }
            _loaded = data;
            try { Install(LightmapStorage.Read(data.RawBytes)); }
            catch (Exception e) { Fail("Could not load baked lighting", e); Install(null); }
        }
        else if (Owner.Data.Target != null)
        {
            if (_loaded != null) { _loaded = null; Install(null); }
        }
        else if (Owner.ImportedColor.Target != null || Owner.ImportedProbes.Target != null) LoadImported();
        else if (PlatformNode.LightData != null) { _loaded = null; _imported = default; Install(null); }
        else PublishReady();
    }

    private void Install(LightmapGIData? data)
    {
        var old = PlatformNode.LightData;
        data?.ClearUsers();
        PlatformNode.LightData = data;
        DataVersion++;
        AtlasCount = data == null ? 0 : data.GetLightmapTextures().Sum(t => t.GetLayers()) / (data.IsUsingSphericalHarmonics() ? 4 : 1);
        if (data != null) Owner.Status = "Baked lighting loaded";
        PublishReady(true);
        if (old != data) old?.Dispose();
    }

    private void PublishReady(bool refresh = false)
    {
        bool ready = Ready;
        if (!refresh && ready == _publishedReady) return;
        _publishedReady = ready;
        Owner.World.RunSynchronously(() =>
        {
            if (Owner.IsDestroyed) return;
            Owner.SetReady(ready);
            if (refresh)
            {
                foreach (var r in Owner.BakeScope.GetComponentsInChildren<LightmapReceiver>())
                    if (r.Lighting.Target == Owner) r.Refresh();
                foreach (var l in Owner.BakeScope.GetComponentsInChildren<BakedLight>())
                    l.Refresh();
            }
        });
    }

    private Task InWorld(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Owner.World.RunSynchronously(() => { try { action(); done.SetResult(); } catch (Exception e) { done.SetException(e); } });
        return done.Task;
    }

    private void Fail(string message, Exception error)
    {
        Owner.Status = $"{message}: {error.Message}";
        LumoraLogger.Warn($"BakedLighting: {Owner.Status}");
    }

    private sealed record BakedMesh(LightmapReceiver Receiver, MeshInstance3D Node, ArrayMesh Mesh, PhosMesh Saved);

    private async void Bake()
    {
        if (Owner.World?.IsAuthority != true || Owner.IsBaking) return;
        Owner.IsBaking = true;
        Node3D? stage = null;
        var meshes = new List<BakedMesh>();
        try
        {
            if (!PlatformNode.HasMethod("bake_runtime")) throw new InvalidOperationException("This engine build does not include runtime lightmap baking");
            if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("Baking needs the Forward+ or Mobile renderer on a desktop GPU");
            LightmapReceiver[] receivers = Array.Empty<LightmapReceiver>();
            BakedLight[] lights = Array.Empty<BakedLight>();
            await InWorld(() =>
            {
                receivers = Owner.BakeScope.GetComponentsInChildren<LightmapReceiver>()
                    .Where(r => r.Enabled.Value && r.Lighting.Target == Owner && r.TargetRenderer is { } renderer
                        && BakedLighting.CanMark(renderer)).ToArray();
                lights = Owner.BakeScope.GetComponentsInChildren<BakedLight>()
                    .Where(l => l.Enabled.Value && l.Lighting.Target == Owner && l.Mode.Value != BakedLightMode.Realtime
                        && (l.Light.Target ?? l.Slot.GetComponent<Lumora.Core.Components.Light>()) is { } light
                        && BakedLighting.CanMark(light)).ToArray();
            });
            if (_destroyed) return;
            if (receivers.Length == 0) throw new InvalidOperationException("No static mesh receivers in the bake scope");
            stage = new Node3D { Name = "LightmapBake" };
            attachedNode.AddChild(stage);
            var baker = new LightmapGI {
                Name = "Baker", Quality = (LightmapGI.BakeQuality)System.Math.Clamp((int)Owner.Quality.Value, 0, 3),
                Bounces = System.Math.Clamp(Owner.Bounces.Value, 0, 16),
                MaxTextureSize = System.Math.Clamp(Owner.MaxAtlasSize.Value, 2048, 8192),
                Directional = Owner.Directional.Value, Interior = Owner.Interior.Value,
                GenerateProbesSubdiv = LightmapGI.GenerateProbes.Subdiv8,
                EnvironmentMode = LightmapGI.EnvironmentModeEnum.CustomColor,
                EnvironmentCustomColor = new Color(Owner.EnvironmentColor.Value.r, Owner.EnvironmentColor.Value.g, Owner.EnvironmentColor.Value.b),
                EnvironmentCustomEnergy = System.Math.Max(0f, Owner.EnvironmentEnergy.Value), UseDenoiser = true,
            };
            stage.AddChild(baker);
            baker.Owner = stage;
            var inverse = stage.GlobalTransform.AffineInverse();
            Owner.Status = "Preparing UV2";
            var drawn = new List<MeshInstance3D>();
            foreach (var receiver in receivers)
            {
                if (Owner.CancelRequested) throw new OperationCanceledException();
                var renderer = receiver.TargetRenderer!;
                drawn.Clear();
                (renderer.Hook as IDrawnInstances)?.CollectDrawn(drawn);
                if (drawn.Count != 1 || drawn[0].Mesh is not { } source)
                    throw new InvalidOperationException($"Mesh is not ready for baking: {renderer.Slot.Name.Value}");
                var original = drawn[0];
                var mesh = new ArrayMesh();
                for (int s = 0; s < source.GetSurfaceCount(); s++)
                {
                    mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, source.SurfaceGetArrays(s));
                    mesh.SurfaceSetMaterial(s, original.GetActiveMaterial(s));
                }
                var transform = inverse * original.GlobalTransform;
                // Always unwrap the copy: imported UV2 may overlap or be intended for a different atlas.
                if (mesh.LightmapUnwrap(transform, System.Math.Clamp(Owner.TexelSize.Value, 0.01f, 10f)) != Error.Ok)
                    throw new InvalidOperationException($"Could not unwrap {renderer.Slot.Name.Value}");
                var node = new MeshInstance3D { Name = $"Mesh{meshes.Count}", Mesh = mesh, Transform = transform,
                    GIMode = GeometryInstance3D.GIModeEnum.Static, Layers = 0, CastShadow = original.CastShadow };
                stage.AddChild(node);
                node.Owner = stage;
                meshes.Add(new(receiver, node, mesh, ToPhos(mesh)));
            }
            foreach (var item in lights)
            {
                var component = item.Light.Target ?? item.Slot.GetComponent<Lumora.Core.Components.Light>();
                if (component?.Hook is not LightHook hook || !component.Enabled.Value || !component.Slot.IsActive) continue;
                var light = (Light3D)hook.GodotLight.Duplicate();
                light.Transform = inverse * hook.GodotLight.GlobalTransform;
                light.Visible = true;
                light.LightCullMask = 0;
                light.LightBakeMode = item.Mode.Value == BakedLightMode.Static ? Light3D.BakeMode.Static : Light3D.BakeMode.Dynamic;
                stage.AddChild(light);
                light.Owner = stage;
            }
            Owner.Status = "Baking lighting";
            var progress = Callable.From<float, string, bool>((amount, message) => {
                Owner.Progress = amount; Owner.Status = message;
                return Owner.CancelRequested || _destroyed;
            });
            int result = baker.Call("bake_runtime", stage, progress).AsInt32();
            if (result != 0 || baker.LightData == null) throw new InvalidOperationException($"Godot bake failed ({(LightmapGI.BakeError)result})");
            if (Owner.CancelRequested) throw new OperationCanceledException();
            var baked = baker.LightData;
            var users = baked.Call("_get_user_data").AsGodotArray();
            var assignments = new Dictionary<string, (Rect2 Rect, int Slice)>();
            for (int i = 0; i < users.Count; i += 4)
                assignments[users[i].AsNodePath().ToString()] = (users[i + 1].AsRect2(), users[i + 2].AsInt32());
            var placement = meshes.Select(m => assignments.TryGetValue(baker.GetPathTo(m.Node).ToString(), out var a)
                ? a : throw new InvalidDataException("A baked mesh has no atlas assignment")).ToArray();
            byte[] bytes = LightmapStorage.Write(baked);
            // Validate a round trip before replacing a usable bake.
            using (var check = LightmapStorage.Read(bytes)) { }
            Owner.Status = "Saving bake";
            var db = Lumora.Core.Engine.Current.LocalDB ?? throw new InvalidOperationException("Asset storage is unavailable");
            string uri = await db.SaveAssetAsync(bytes, ".lmlight");
            var meshUris = new string[meshes.Count];
            for (int i = 0; i < meshes.Count; i++) meshUris[i] = await db.SaveMeshAsync(meshes[i].Saved);
            await InWorld(() =>
            {
                if (Owner.IsDestroyed || Owner.CancelRequested || !Owner.World.IsAuthority) throw new OperationCanceledException();
                if (meshes.Any(m => m.Receiver.IsDestroyed || m.Receiver.TargetRenderer == null))
                    throw new InvalidOperationException("Geometry changed during the bake");
                var holder = Owner.Slot.AddSlot("Baked lighting assets");
                for (int i = 0; i < meshes.Count; i++)
                {
                    var receiver = meshes[i].Receiver;
                    var renderer = receiver.TargetRenderer!;
                    var provider = holder.AttachComponent<MeshProvider>();
                    provider.URL.Value = new Uri(meshUris[i]);
                    receiver.OriginalMesh.Target ??= renderer.Mesh.Target;
                    renderer.Mesh.Target = provider;
                    receiver.AtlasSlice.Value = placement[i].Slice;
                    var uv = placement[i].Rect;
                    receiver.UVScaleOffset.Value = new float4(uv.Size.X, uv.Size.Y, uv.Position.X, uv.Position.Y);
                }
                var asset = holder.AttachComponent<StaticLightmap>();
                asset.URL.Value = new Uri(uri);
                Owner.ImportedColor.Target = null!;
                Owner.ImportedProbes.Target = null!;
                Owner.ImportedDirection.Target = null!;
                Owner.ImportedShadowMask.Target = null!;
                Owner.Data.Target = asset;
                var previousAssets = Owner.GeneratedAssets.Target;
                Owner.GeneratedAssets.Target = holder;
                if (previousAssets != null && !previousAssets.IsDestroyed && previousAssets.Parent == Owner.Slot)
                    previousAssets.DestroyPreservingAssets(holder);
            });
            Owner.Progress = 1f;
            Owner.Status = "Bake saved; loading lighting";
        }
        catch (OperationCanceledException) { Owner.Status = "Bake cancelled; previous lighting retained"; }
        catch (Exception e) { Fail("Bake failed", e); }
        finally
        {
            stage?.QueueFree();
            Owner.IsBaking = false;
            _pollAt = 0;
        }
    }

    private static PhosMesh ToPhos(ArrayMesh source)
    {
        bool tangentsPresent = Enumerable.Range(0, source.GetSurfaceCount()).All(s =>
            (source.SurfaceGetFormat(s) & Mesh.ArrayFormat.FormatTangent) != 0);
        var mesh = new PhosMesh { HasNormals = true, HasTangents = tangentsPresent, HasColors = true, HasUV0s = true, HasUV1s = true };
        for (int s = 0; s < source.GetSurfaceCount(); s++)
        {
            var a = source.SurfaceGetArrays(s);
            var vertices = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = a[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var tangents = a[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
            var colors = a[(int)Mesh.ArrayType.Color].AsColorArray();
            var uv = a[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            var uv2 = a[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            var indices = a[(int)Mesh.ArrayType.Index].AsInt32Array();
            int offset = mesh.VertexCount;
            mesh.IncreaseVertexCount(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
            {
                var p = vertices[i]; mesh.RawPositions[offset + i] = new(p.X, p.Y, p.Z);
                if (normals.Length > i) { var n = normals[i]; mesh.RawNormals[offset + i] = new(n.X, n.Y, n.Z); }
                if (tangentsPresent && tangents.Length >= i * 4 + 4) mesh.RawTangents[offset + i] = new(tangents[i * 4], tangents[i * 4 + 1], tangents[i * 4 + 2], tangents[i * 4 + 3]);
                if (colors.Length > i) { var c = colors[i]; mesh.RawColors[offset + i] = new(c.R, c.G, c.B, c.A); }
                if (uv.Length > i) mesh.RawUV0s[offset + i] = new(uv[i].X, uv[i].Y);
                if (uv2.Length > i) mesh.RawUV1s[offset + i] = new(uv2[i].X, uv2[i].Y);
            }
            var submesh = new PhosTriangleSubmesh(mesh);
            if (indices.Length == 0) indices = Enumerable.Range(0, vertices.Length).ToArray();
            for (int i = 0; i + 2 < indices.Length; i += 3) submesh.AddTriangle(offset + indices[i], offset + indices[i + 1], offset + indices[i + 2]);
            mesh.Submeshes.Add(submesh);
        }
        return mesh;
    }

    public override void Destroy(bool destroyingWorld)
    {
        _destroyed = true;
        if (_tree != null) _tree.ProcessFrame -= Poll;
        base.Destroy(destroyingWorld);
    }
}
