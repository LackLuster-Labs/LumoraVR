// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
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
    // probe points cost bigger cull boxes so they only go on while some baked lighting is up - xlinka
    private static int _live;
    public static bool AnyLive => _live > 0;
    private int _leftOut;
    private readonly List<TaskCompletionSource> _waiting = new();
    private (LightmapAsset Asset, Task<LightmapStorage.Parsed> Read)? _reading;
    private Stopwatch? _readClock;
    private int _background;
    // the bake before stays on the other node till every mesh drawn with it has swapped, no frame shows new light on old rects - xlinka
    private LightmapGI? _spare;
    private LightmapGI? _current;
    private LightmapGI? _retiring;
    private double _retireBy;
    private const double RetireSeconds = 30;
    private LightmapAsset? _settled;
    private object? _waitFor;
    private double _waitSince;
    private const double WaitSeconds = 60;
    // a cold card compiles every mesh's lightmapped pipeline the first frame it draws one, a world load froze for
    // seconds on it. godot compiles them beside the frame loop first and the meshes keep the light they had meanwhile - xlinka
    private static readonly StringName WarmCall = "lightmap_pipelines_warm";
    private static readonly StringName PendingCall = "lightmap_pipelines_pending";
    private static int _engineWarm = -1;
    private const double WarmSeconds = 60;
    private bool _warming;
    private double _warmSince;
    private ulong _warmFrame;
    // the refresh behind a publish walked every receiver in one world action, 152 ms on a whole world. it now runs a few
    // ms a world update in the same order, and the bake counts as published once the last one is done - xlinka
    private const double SpreadMs = 2.5;
    private readonly object _spreadGate = new();
    private Stack<Slot>? _walk;
    private List<BakedLight>? _lights;
    private int _lightAt;
    private bool _walkAll;
    private int _spreadCount;
    private volatile int _spreadVersion;
    private volatile bool _spreading;
    private volatile bool _spreadQueued;
    private int _spreadUpdates;
    private Stopwatch? _spreadClock;
    // how a bake's sun shadowmask meets the real-time sun, the bake asks for it and an install with a mask sets it on
    // the node, a bake without one installs with none. overlay keeps the sun's own range, bound statics stop casting
    // into the far cascades and the mask stands in there - xlinka
    private const LightmapGIData.ShadowmaskMode SunMask = LightmapGIData.ShadowmaskMode.Overlay;
    private LightmapGI Current => _current ?? PlatformNode;
    public Rid Volume => Current.GetInstance();
    public bool Holds(Rid volume) => volume == Current.GetInstance() || _retiring is { LightData: not null } old && volume == old.GetInstance();
    // meshes keep the light they were drawn with while this holds, a spread publish binds them to the new one - xlinka
    internal bool Holding => !_destroyed && (_warming || Owner.Data.Target is { } target && !ReferenceEquals(Owner.Data.Asset, _settled)
        && (!ReferenceEquals(target, _waitFor) || Time.GetTicksMsec() / 1000.0 - _waitSince < WaitSeconds));
    public bool Waiting => !_destroyed && (_spreading || Holding);
    public bool Ready => !_destroyed && Current.LightData != null && Owner.Enabled.Value;
    public int AtlasCount { get; private set; }
    public int DataVersion { get; private set; }

    public static IHook<BakedLighting> Constructor() => new BakedLightingHook();
    protected override LightmapGI CreatePlatformNode() => new() { Name = "BakedLighting" };

    protected override void OnAfterAttach()
    {
        _tree = PlatformNode.GetTree();
        _tree.ProcessFrame += Poll;
        LightmapDevice.Remember();
    }

    private void Poll()
    {
        if (_destroyed) return;
        if (_reading is { } reading && reading.Read.IsCompleted) FinishRead(reading);
        if (Owner.TakeBakeRequest() && !Owner.IsBaking) Bake();
        double now = Time.GetTicksMsec() / 1000.0;
        if (!ReferenceEquals(Owner.Data.Target, _waitFor)) { _waitFor = Owner.Data.Target; _waitSince = now; }
        if (_warming && global::Godot.Engine.GetProcessFrames() > _warmFrame
            && (RenderingServer.Singleton.Call(PendingCall).AsInt32() == 0 || now - _warmSince > WarmSeconds))
        {
            _warming = false;
            _retireBy = now + RetireSeconds;
            Owner.Status = LoadedStatus();
            LumoraLogger.Log($"BakedLighting: lightmapped pipelines ready after {now - _warmSince:0.00} s, baked light shown");
            PublishReady(true);
        }
        if (_retiring != null && !_warming && (LightmapBinding.UsersOf(_retiring.GetInstance()) == 0 || now > _retireBy)) Retire(_retiring);
        if (_spreading && !_spreadQueued && _walk != null)
        {
            _spreadQueued = true;
            int version = _spreadVersion;
            Owner.World.RunSynchronously(() => { _spreadQueued = false; Spread(version); });
        }
        if (now < _pollAt || Owner.IsBaking || _loading) return;
        _pollAt = now + 0.5;
        SyncProperties();
    }

    protected override void SyncProperties()
    {
        if (_destroyed || Owner.IsBaking || _loading) return;
        PlatformNode.Visible = Owner.Enabled.Value;
        var data = Owner.Data.Asset;
        if (data is { LoadState: AssetLoadState.FullyLoaded })
        {
            if (ReferenceEquals(data, _loaded)) { PublishReady(); return; }
            _loaded = data;
            byte[]? held = data.RawBytes;
            bool decode = !LightmapDevice.SamplesBlocks();
            _loading = true;
            _readClock = Stopwatch.StartNew();
            _reading = (data, Beside(async () => LightmapStorage.Parse(
                held ?? await data.ReadBytesAsync() ?? throw new InvalidDataException("The lightmap file could not be read again"), decode)));
        }
        else if (Owner.Data.Target != null)
        {
            // a newer bake still loading keeps the one in place, unless it never turns up - xlinka
            if (_loaded != null && !Holding) { _loaded = null; Install(null); }
        }
        else if (Owner.ImportedColor.Target != null || Owner.ImportedProbes.Target != null) LoadImported();
        else if (Current.LightData != null) { _loaded = null; _imported = default; Install(null); }
        else PublishReady();
    }

    // a big atlas is seconds of inflating, so it is read beside the frame loop and uploaded and put in place on it - xlinka
    private void FinishRead((LightmapAsset Asset, Task<LightmapStorage.Parsed> Read) reading)
    {
        _reading = null;
        _loading = false;
        if (!reading.Read.IsCompletedSuccessfully)
        {
            _settled = reading.Asset;
            Fail("Could not load baked lighting", reading.Read.Exception?.InnerException ?? new InvalidDataException("Lightmap read failed"));
            Install(null);
            return;
        }
        using var parsed = reading.Read.Result;
        if (!ReferenceEquals(Owner.Data.Asset, reading.Asset))
        {
            _loaded = null;
            return;
        }
        double parseSeconds = _readClock?.Elapsed.TotalSeconds ?? 0;
        var upload = Stopwatch.StartNew();
        _settled = reading.Asset;
        try { Install(LightmapStorage.Build(parsed)); }
        catch (Exception e) { Fail("Could not load baked lighting", e); Install(null); return; }
        // the lighting is on the card now, the file goes back to the store till something needs it again - xlinka
        reading.Asset.ReleaseBytes();
        string stored = parsed.Decoded ? "block compressed, decoded to shared exponent floats for this graphics chip" : parsed.Compressed ? "block compressed" : "half floats";
        string mask = parsed.Mask.Count > 0 ? $", sun shadowmask {parsed.Mask.Count} pages" : "";
        LumoraLogger.Log($"BakedLighting: loaded {parsed.FileBytes >> 20} MB ({stored}{mask}), read {parseSeconds:0.00} s beside the frame loop, upload {upload.Elapsed.TotalMilliseconds:0} ms");
    }

    private void Install(LightmapGIData? data)
    {
        _warming = false;
        StopSpread();
        data?.ClearUsers();
        var from = Current;
        if (data != null && from.LightData != null)
        {
            var to = ReferenceEquals(from, PlatformNode) ? Spare() : PlatformNode;
            Retire(to);
            to.ShadowmaskMode = MaskModeFor(data);
            to.LightData = data;
            _current = to;
            _retiring = from;
            _retireBy = Time.GetTicksMsec() / 1000.0 + RetireSeconds;
        }
        else
        {
            var old = from.LightData;
            if (old != null && old != data) LightmapBinding.Release(from.GetInstance());
            from.ShadowmaskMode = MaskModeFor(data);
            from.LightData = data;
            if (data == null) Retire(_retiring);
            if (old != data) old?.Dispose();
        }
        DataVersion++;
        AtlasCount = data == null ? 0 : data.GetLightmapTextures().Sum(t => t.GetLayers()) / (data.IsUsingSphericalHarmonics() ? 4 : 1);
        if (data != null) Owner.Status = LoadedStatus();
        if (data != null && Warm())
        {
            Owner.Status = "Baked lighting loaded, preparing its shaders";
            return;
        }
        PublishReady(true);
    }

    private static LightmapGIData.ShadowmaskMode MaskModeFor(LightmapGIData? data)
    {
        if (data == null) return LightmapGIData.ShadowmaskMode.None;
        var masks = data.GetShadowmaskTextures();
        bool any = masks.Count > 0;
        ((global::Godot.Collections.Array)masks).Dispose();
        return any ? SunMask : LightmapGIData.ShadowmaskMode.None;
    }

    private string LoadedStatus() => _leftOut > 0 ? $"Baked lighting loaded, {_leftOut} meshes kept real-time light" : "Baked lighting loaded";

    // false on an engine without the call, the light then shows at once like before - xlinka
    private bool Warm()
    {
        if (_engineWarm < 0) _engineWarm = RenderingServer.Singleton.HasMethod(WarmCall) ? 1 : 0;
        if (_engineWarm == 0 || PlatformNode.GetWorld3D() is not { } world) return false;
        RenderingServer.Singleton.Call(WarmCall, world.Scenario);
        _warming = true;
        _warmSince = Time.GetTicksMsec() / 1000.0;
        _warmFrame = global::Godot.Engine.GetProcessFrames();
        return true;
    }

    private LightmapGI Spare()
    {
        if (_spare == null || !GodotObject.IsInstanceValid(_spare))
        {
            _spare = new LightmapGI { Name = "BakedLighting next" };
            PlatformNode.AddChild(_spare);
        }
        return _spare;
    }

    private void Retire(LightmapGI? node)
    {
        if (node == null || !GodotObject.IsInstanceValid(node)) return;
        LightmapBinding.Release(node.GetInstance());
        var old = node.LightData;
        node.LightData = null;
        old?.Dispose();
        if (ReferenceEquals(node, _retiring)) _retiring = null;
    }

    private void PublishReady(bool refresh = false)
    {
        if (_warming) return;
        bool ready = Ready;
        bool flipped = ready != _publishedReady;
        if (!refresh && !flipped) return;
        if (flipped) _live += ready ? 1 : -1;
        _publishedReady = ready;
        int version;
        lock (_spreadGate)
        {
            version = ++_spreadVersion;
            _walk = null;
            _spreading = true;
        }
        if (ready) Owner.Status = "Baked lighting loaded, applying it";
        _spreadClock = Stopwatch.StartNew();
        Owner.World.RunSynchronously(() =>
        {
            if (Owner.IsDestroyed || version != _spreadVersion) return;
            bool changed = Owner.MarkReady(ready);
            var walk = new Stack<Slot>();
            walk.Push(Owner.BakeScope);
            lock (_spreadGate)
            {
                if (version != _spreadVersion) return;
                _walk = walk;
                _walkAll = refresh || changed;
                _lights = new List<BakedLight>();
                _lightAt = 0;
                _spreadUpdates = 0;
                _spreadCount = 0;
            }
            Spread(version);
        });
    }

    // world thread, one bite of the walk and refresh, the last bite ends the publish. the walk keeps the order of a
    // component search, receivers as it meets them and every light after, each once - xlinka
    private void Spread(int version)
    {
        Stack<Slot>? walk;
        List<BakedLight> lights;
        int lightAt, count;
        bool all;
        lock (_spreadGate)
        {
            if (version != _spreadVersion || _walk == null || _lights == null) return;
            walk = _walk;
            lights = _lights;
            lightAt = _lightAt;
            count = _spreadCount;
            all = _walkAll;
            _spreadUpdates++;
        }
        long start = Stopwatch.GetTimestamp();
        long budget = (long)(SpreadMs * Stopwatch.Frequency / 1000.0);
        int steps = 0;
        while (version == _spreadVersion)
        {
            if (walk.Count > 0)
            {
                var slot = walk.Pop();
                if (slot.IsDestroyed) continue;
                var components = slot.Components;
                for (int i = 0; i < components.Count; i++)
                {
                    if (components[i] is LightmapReceiver receiver)
                    {
                        if (!receiver.IsDestroyed && ((all && receiver.Lighting.Target == Owner) || receiver.ProbePoint.Target != null))
                        {
                            receiver.Refresh();
                            count++;
                        }
                    }
                    else if (all && components[i] is BakedLight light) lights.Add(light);
                }
                for (int i = slot.LocalChildCount - 1; i >= 0; i--) walk.Push(slot.LocalChildren[i]);
                for (int i = slot.ChildCount - 1; i >= 0; i--) walk.Push(slot.Children[i]);
            }
            else if (lightAt < lights.Count)
            {
                var light = lights[lightAt++];
                if (!light.IsDestroyed)
                {
                    light.Refresh();
                    count++;
                }
            }
            else break;
            if ((++steps & 15) == 0 && Stopwatch.GetTimestamp() - start > budget) break;
        }
        int updates;
        lock (_spreadGate)
        {
            if (version != _spreadVersion) return;
            _lightAt = lightAt;
            _spreadCount = count;
            if (walk.Count > 0 || lightAt < lights.Count) return;
            _walk = null;
            _lights = null;
            _spreading = false;
            updates = _spreadUpdates;
        }
        if (Owner.IsReady && !Owner.IsDestroyed) Owner.Status = LoadedStatus();
        LumoraLogger.Log($"BakedLighting: {count} receivers and lights refreshed over {_spreadClock?.Elapsed.TotalSeconds ?? 0:0.00} s in {updates} world updates");
    }

    // a new install or none drops what is left, its own publish refreshes every receiver again - xlinka
    private void StopSpread()
    {
        lock (_spreadGate)
        {
            _spreadVersion++;
            _walk = null;
            _lights = null;
            _spreading = false;
        }
    }

    // a closed world never runs what was queued on it, so these waits end with the hook - xlinka
    private Task InWorld(BakedLighting owner, Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_waiting)
        {
            if (_destroyed || owner.World is not { IsDisposed: false, IsDestroyed: false } world)
            {
                done.SetCanceled();
                return done.Task;
            }
            _waiting.Add(done);
            world.RunSynchronously(() =>
            {
                try { action(); done.TrySetResult(); }
                catch (Exception e) { done.TrySetException(e); }
                finally { lock (_waiting) _waiting.Remove(done); }
            });
        }
        return done.Task;
    }

    private void Fail(string message, Exception error) => Fail(Owner, message, error);

    private static void Fail(BakedLighting owner, string message, Exception error)
    {
        owner.Status = $"{message}: {error.Message}";
        LumoraLogger.Warn($"BakedLighting: {owner.Status}");
    }

    // main thread work runs a few ms a frame so the view keeps drawing through a bake - xlinka
    private const double SliceMs = 4;
    private static readonly int UnwrapThreads = System.Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4);

    // one unwrap per mesh for its renderers up to this many times the size of the smallest, made at that smallest size
    // so every chart keeps its padding, own uv2 meshes bake as drawn and probe only ones get a flat patch of a couple of
    // texels - xlinka
    private const float UnwrapSpan = 2f;
    private enum ShapeKind { Unwrap, Own, ProbesOnly }

    private sealed class Shape(ShapeKind kind, Vector3I aspect, string mesh, global::Godot.Mesh source, Material?[] materials)
    {
        public readonly ShapeKind Kind = kind;
        public readonly Vector3I Aspect = aspect;
        public readonly string Mesh = mesh;
        public readonly global::Godot.Mesh Source = source;
        public readonly Material?[] Materials = materials;
        public global::Godot.Collections.Array[] Surfaces = Array.Empty<global::Godot.Collections.Array>();
        public global::Godot.Mesh.PrimitiveType[] Primitives = Array.Empty<global::Godot.Mesh.PrimitiveType>();
        public float Reference = float.MaxValue;
        public Vector3 Scale;
        public ArrayMesh? Unwrapped;
        public PhosMesh? Saved;
        public string? SavedUri;
        // metres of surface per side of the own uv2 at size one - xlinka
        public double Density;

        public global::Godot.Mesh? Baked => Kind == ShapeKind.Own ? Source : Unwrapped;
    }

    private sealed class Placed(LightmapReceiver receiver, string name, (string, Vector3I) key, Transform3D transform, Vector3 size,
        Material?[] materials, GeometryInstance3D.ShadowCastingSetting shadow, float magnitude, float authorScale, global::Godot.Mesh source)
    {
        public readonly LightmapReceiver Receiver = receiver;
        public readonly string Name = name;
        public (string Mesh, Vector3I Aspect) Key = key;
        public readonly global::Godot.Mesh Source = source;
        public readonly Transform3D Transform = transform;
        public readonly Vector3 Size = size;
        public readonly Material?[] Materials = materials;
        public readonly GeometryInstance3D.ShadowCastingSetting Shadow = shadow;
        public readonly float Magnitude = magnitude;
        public readonly float AuthorScale = authorScale;
        public Shape Shape = null!;
        public float TexelScale;
        public bool LowerLod;
    }

    // godot bakes on uv2 and normals so every triangle surface needs both - xlinka
    private static bool BakesAsDrawn(global::Godot.Mesh mesh)
    {
        if (mesh is not ArrayMesh array) return false;
        bool any = false;
        for (int s = 0; s < array.GetSurfaceCount(); s++)
        {
            if (array.SurfaceGetPrimitiveType(s) != global::Godot.Mesh.PrimitiveType.Triangles) continue;
            var format = array.SurfaceGetFormat(s);
            if ((format & global::Godot.Mesh.ArrayFormat.FormatTexUV2) == 0 || (format & global::Godot.Mesh.ArrayFormat.FormatNormal) == 0) return false;
            any = true;
        }
        return any;
    }

    // godot treats a mesh with no size hint as 64 texels a side - xlinka
    private static float HintSide(global::Godot.Mesh mesh)
    {
        var hint = mesh.LightmapSizeHint;
        return hint.X > 0 && hint.Y > 0 ? System.Math.Max(hint.X, hint.Y) : 64f;
    }

    // longest side in texels, before the denoiser border - xlinka
    private static float PlacedSide(Placed item, float texel, float widest) => item.Shape.Kind switch
    {
        ShapeKind.Own => BakedLighting.OwnUvSide(item.Shape.Density * item.Magnitude * item.AuthorScale, texel, widest),
        ShapeKind.ProbesOnly => BakedLighting.ProbeOnlySide,
        _ => 0f,
    };

    // finished unwraps by mesh, proportions and texel size, so a rebake or a restart after a cancel skips them - xlinka
    private readonly Dictionary<(string Mesh, Vector3I Aspect, float Texel), Shape> _unwraps = new();

    private sealed class FrameSlice(SceneTree tree)
    {
        private long _start = Stopwatch.GetTimestamp();

        public async ValueTask Next()
        {
            if (Stopwatch.GetElapsedTime(_start).TotalMilliseconds < SliceMs) return;
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            _start = Stopwatch.GetTimestamp();
        }
    }

    private static Vector3I AspectOf(Vector3 size, out float magnitude)
    {
        var step = BakedLighting.AspectStep(new float3(size.X, size.Y, size.Z), out magnitude);
        return new Vector3I(step.x, step.y, step.z);
    }

    private static Vector3 AspectScale(Vector3I step)
    {
        var scale = BakedLighting.AspectScale(new int3(step.X, step.Y, step.Z));
        return new Vector3(scale.x, scale.y, scale.z);
    }

    private static string Refusal(BakedLighting.AtlasEstimate estimate)
    {
        string advice = estimate.FitTexel > 0f
            ? $"{estimate.FitTexel:0.##} m per texel or more fits, or {estimate.FitTexelFlat:0.##} m with Directional off"
            : estimate.FitTexelFlat > 0f ? $"with Directional off, {estimate.FitTexelFlat:0.##} m per texel or more fits"
            : "no texel size fits, bake smaller roots one at a time";
        string why = estimate.FitsStored
            ? $"baking {estimate.Meshes} meshes at {estimate.Texel:0.##} m per texel takes about {estimate.GpuMegabytes} MB of video memory and {estimate.GpuBudgetMegabytes} MB is free"
            : $"about {estimate.Megabytes} MB of lightmap for {estimate.Meshes} meshes at {estimate.Texel:0.##} m per texel, one bake holds {BakedLighting.AtlasEstimate.LimitMegabytes} MB";
        return $"Bake refused: {why}; {advice}";
    }

    private void ThrowIfStopped(BakedLighting owner)
    {
        if (_destroyed || owner.CancelRequested) throw new OperationCanceledException();
    }

    // the component can be destroyed mid bake and the hook then loses Owner, so the bake keeps its own - xlinka
    private async void Bake()
    {
        var owner = Owner;
        if (owner?.World?.IsAuthority != true || owner.IsBaking) return;
        owner.IsBaking = true;
        owner.Progress = 0f;
        _leftOut = 0;
        Node3D? stage = null;
        var clock = Stopwatch.StartNew();
        try
        {
            if (!PlatformNode.HasMethod("bake_runtime")) throw new InvalidOperationException("This engine build does not include runtime lightmap baking");
            if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("Baking needs the Forward+ or Mobile renderer on a desktop GPU");
            float texel = System.Math.Clamp(owner.TexelSize.Value, 0.01f, 10f);
            bool directional = owner.Directional.Value;
            // a mesh's lightmap must fit one atlas page with the denoiser's border round it - xlinka
            int page = System.Math.Clamp(owner.MaxAtlasSize.Value, 2048, 8192);
            float widest = page - System.Math.Max(2, DenoiserBorder) - 2;
            LightmapReceiver[] receivers = Array.Empty<LightmapReceiver>();
            BakedLight[] lights = Array.Empty<BakedLight>();
            string?[] meshKeys = Array.Empty<string?>();
            (float Scale, bool ProbesOnly, PhosMesh? OwnUv, bool LowerLod)[] settings = Array.Empty<(float, bool, PhosMesh?, bool)>();
            LightmapReceiver[] probeLit = Array.Empty<LightmapReceiver>();
            BakedLighting.AtlasEstimate estimate = default;
            // a whole world is tens of thousands of receivers, read a few ms a world update not in one quarter second
            // update, and the estimate's sums run beside the frame loop - xlinka
            LightmapDevice.Remember();
            owner.Status = "Reading the bake scope";
            var receiving = new List<LightmapReceiver>();
            var lightList = new List<BakedLight>();
            var groupList = new List<LodGroup>();
            BakedLighting.EstimateParts parts = null!;
            var pending = new Stack<Slot>();
            await InWorld(owner, () =>
            {
                parts = new BakedLighting.EstimateParts(owner.Slot);
                pending.Push(owner.BakeScope);
            });
            // same walk order as GetComponentsInChildren, a slice of the tree per world update - xlinka
            while (pending.Count > 0)
            {
                if (_destroyed) return;
                await InWorld(owner, () =>
                {
                    var spent = Stopwatch.StartNew();
                    while (pending.Count > 0 && spent.Elapsed.TotalMilliseconds < SliceMs)
                    {
                        var slot = pending.Pop();
                        if (slot.IsDestroyed) continue;
                        foreach (var component in slot.Components)
                        {
                            if (component is LightmapReceiver receiver) receiving.Add(receiver);
                            else if (component is BakedLight baked) lightList.Add(baked);
                            else if (component is LodGroup group) groupList.Add(group);
                        }
                        for (int c = slot.LocalChildren.Count - 1; c >= 0; c--) pending.Push(slot.LocalChildren[c]);
                        for (int c = slot.Children.Count - 1; c >= 0; c--) pending.Push(slot.Children[c]);
                    }
                });
            }
            var all = receiving.ToArray();
            var groups = groupList.ToArray();
            await InWorld(owner, () =>
            {
                lights = lightList.Where(l => !l.IsDestroyed && l.Enabled.Value && l.Lighting.Target == owner && l.Mode.Value != BakedLightMode.Realtime
                    && (l.Light.Target ?? l.Slot.GetComponent<Lumora.Core.Components.Light>()) is { } light
                    && BakedLighting.CanMark(light)).ToArray();
            });
            // lower lods get separate texels but only lod 0 stands in the traced scene - xlinka
            var lower = new HashSet<MeshRenderer>();
            var first = new HashSet<MeshRenderer>();
            for (int at = 0; at < groups.Length;)
                await InWorld(owner, () =>
                {
                    var spent = Stopwatch.StartNew();
                    while (at < groups.Length && spent.Elapsed.TotalMilliseconds < SliceMs)
                    {
                        var group = groups[at++];
                        if (group.IsDestroyed) continue;
                        for (int level = 0; level < group.Levels.Count; level++)
                            foreach (var root in group.Levels[level].Renderers)
                                if (root is { IsDestroyed: false })
                                    foreach (var part in OwnParts.Components<MeshRenderer>(root))
                                        (level == 0 ? first : lower).Add(part);
                    }
                });
            var baking = new List<LightmapReceiver>();
            var keys = new List<string?>();
            var taken = new List<(float, bool, PhosMesh?, bool)>();
            var left = new List<LightmapReceiver>();
            for (int at = 0; at < all.Length;)
            {
                if (_destroyed) return;
                owner.Status = $"Reading the bake scope {at}/{all.Length}";
                await InWorld(owner, () =>
                {
                    var spent = Stopwatch.StartNew();
                    while (at < all.Length && spent.Elapsed.TotalMilliseconds < SliceMs)
                    {
                        var r = all[at++];
                        if (r.IsDestroyed || r.TargetRenderer is not { } renderer || !BakedLighting.CanMark(renderer)) continue;
                        if (r.Enabled.Value && (r.Lighting.Target == owner || r.Lighting.Target == null))
                        {
                            if (r.Lighting.Target == null) r.Lighting.Target = owner;
                            baking.Add(r);
                            // key on the original mesh, an earlier bake swapped the renderer onto its own copy - xlinka
                            keys.Add((r.OriginalMesh.Target ?? renderer.Mesh.Target) is MeshProvider { URL.Value: { } url } ? url.ToString() : null);
                            taken.Add((r.EffectiveScale, r.ProbesOnly, r.BakesOnOwnUV2 ? Lumora.Core.Components.Meshes.MeshSource.Geometry(renderer) : null,
                                lower.Contains(renderer) && !first.Contains(renderer)));
                            parts.Add(renderer);
                        }
                        // receivers switched off stay out of the bake and get probes placed where they are - xlinka
                        else if (!r.Enabled.Value && (r.Lighting.Target == owner || r.Lighting.Target == null))
                            left.Add(r);
                    }
                });
            }
            receivers = baking.ToArray();
            meshKeys = keys.ToArray();
            settings = taken.ToArray();
            probeLit = left.ToArray();
            int terrainPoints = 0;
            await InWorld(owner, () => terrainPoints = TerrainPoints(probeLit));
            estimate = await Beside(() => parts.Estimate(texel, directional, page));
            if (_destroyed) return;
            if (receivers.Length == 0) throw new InvalidOperationException("No static mesh receivers in the bake scope");
            // a bake whose atlas cannot be saved is refused before any work, never after it - xlinka
            if (!estimate.Fits)
            {
                owner.Status = Refusal(estimate);
                LumoraLogger.Warn($"BakedLighting: {owner.Status}");
                return;
            }
            var space = attachedNode.GlobalTransform;
            var inverse = space.AffineInverse();
            var slice = new FrameSlice(_tree!);
            var shapes = new Dictionary<(string Mesh, Vector3I Aspect), Shape>();
            var sizing = new Dictionary<string, List<Placed>>();
            var sources = new Dictionary<ulong, (global::Godot.Collections.Array[] Surfaces, Mesh.PrimitiveType[] Primitives)>();
            var placed = new List<Placed>(receivers.Length);
            var leftOut = new List<(LightmapReceiver Receiver, string Name, string Why)>();
            var drawn = new List<MeshInstance3D>();
            var probeAt = new List<Vector3>(probeLit.Length);
            for (int i = 0; i < receivers.Length; i++)
            {
                await slice.Next();
                ThrowIfStopped(owner);
                if (i % 64 == 0) { owner.Progress = 0.05f * i / receivers.Length; owner.Status = $"Reading meshes {i}/{receivers.Length}"; }
                var receiver = receivers[i];
                var renderer = receiver.TargetRenderer;
                string name = renderer?.Slot.Name.Value ?? receiver.Slot.Name.Value;
                drawn.Clear();
                (renderer?.Hook as IDrawnInstances)?.CollectDrawn(drawn);
                if (drawn.Count != 1 || drawn[0].Mesh is not { } source || source.GetSurfaceCount() == 0)
                {
                    leftOut.Add((receiver, name, "not drawn yet"));
                    continue;
                }
                var original = drawn[0];
                var transform = inverse * original.GlobalTransform;
                var size = new Vector3(transform.Basis.Column0.Length(), transform.Basis.Column1.Length(), transform.Basis.Column2.Length());
                if (!float.IsFinite(size.X + size.Y + size.Z) || size.X < 1e-5f || size.Y < 1e-5f || size.Z < 1e-5f)
                {
                    leftOut.Add((receiver, name, "scaled to nothing"));
                    continue;
                }
                int surfaceCount = source.GetSurfaceCount();
                var materials = new Material?[surfaceCount];
                for (int s = 0; s < surfaceCount; s++) materials[s] = original.GetActiveMaterial(s);
                var aspect = AspectOf(size, out float magnitude);
                var (authorScale, probesOnly, ownUv, lowerLod) = settings[i];
                string mesh = meshKeys[i] ?? $"drawn:{source.GetInstanceId()}";
                var kind = probesOnly ? ShapeKind.ProbesOnly
                    : ownUv != null && BakesAsDrawn(source) && BakedLighting.UvDensity(ownUv, new int3(aspect.X, aspect.Y, aspect.Z)) is > 0 ? ShapeKind.Own
                    : ShapeKind.Unwrap;
                // an unwrap gets its key once every renderer of its mesh is read, the sizes of those say how many it needs - xlinka
                var key = kind switch
                {
                    ShapeKind.Own => ("own:" + mesh, aspect),
                    ShapeKind.ProbesOnly => ("probes:" + mesh, Vector3I.Zero),
                    _ => (mesh, Vector3I.Zero),
                };
                var entry = new Placed(receiver, name, key, transform, size, materials, original.CastShadow, magnitude, authorScale, source) { LowerLod = lowerLod };
                placed.Add(entry);
                if (kind == ShapeKind.Unwrap)
                {
                    if (!sizing.TryGetValue(mesh, out var same)) sizing[mesh] = same = new List<Placed>();
                    same.Add(entry);
                }
                else
                {
                    if (!shapes.TryGetValue(key, out var shape))
                    {
                        shapes[key] = shape = new Shape(kind, key.Item2, key.Item1, source, materials);
                        if (kind == ShapeKind.Own) shape.Density = BakedLighting.UvDensity(ownUv!, new int3(aspect.X, aspect.Y, aspect.Z));
                    }
                    // the author's texel scale counts as the renderer scaled by it - xlinka
                    shape.Reference = System.Math.Min(shape.Reference, magnitude * authorScale);
                }
                // probe only meshes are still solid in the bake so the probe for one sits just over it not inside - xlinka
                if (kind == ShapeKind.ProbesOnly)
                {
                    var box = original.GlobalTransform * original.GetAabb();
                    probeAt.Add(inverse * new Vector3(box.GetCenter().X, box.End.Y + 0.25f, box.GetCenter().Z));
                }
            }
            // copies of one mesh never share a draw, so a rock scattered at a dozen sizes and stretches gets one unwrap in
            // its own proportions and each renderer a texel scale from its widest axis. past UnwrapSpan the padding round
            // every small chart swells the big one's share, so a cliff at a tenth here and five times there gets two - xlinka
            foreach (var (mesh, same) in sizing)
            {
                same.Sort((a, b) => (a.Magnitude * a.AuthorScale).CompareTo(b.Magnitude * b.AuthorScale));
                Shape? shape = null;
                float smallest = 0f;
                int made = 0;
                foreach (var entry in same)
                {
                    float effective = entry.Magnitude * entry.AuthorScale;
                    if (shape == null || effective > smallest * UnwrapSpan)
                    {
                        smallest = effective;
                        var key = ($"{mesh}#{made++}", Vector3I.Zero);
                        shapes[key] = shape = new Shape(ShapeKind.Unwrap, key.Item2, key.Item1, entry.Source, entry.Materials);
                    }
                    shape.Reference = System.Math.Min(shape.Reference, effective);
                    entry.Key = (shape.Mesh, shape.Aspect);
                }
            }
            for (int i = 0; i < probeLit.Length; i++)
            {
                await slice.Next();
                ThrowIfStopped(owner);
                if (i % 256 == 0) owner.Status = $"Reading meshes lit by probes {i}/{probeLit.Length}";
                drawn.Clear();
                (probeLit[i].TargetRenderer?.Hook as IDrawnInstances)?.CollectDrawn(drawn);
                foreach (var instance in drawn)
                    if (instance.Mesh != null)
                        probeAt.Add(inverse * (instance.GlobalTransform * instance.GetAabb()).GetCenter());
            }

            // an unwrap from an earlier bake serves again when it was made no bigger than this bake's smallest renderer of it
            int reused = 0;
            foreach (var key in shapes.Keys.ToArray())
            {
                var shape = shapes[key];
                if (shape.Kind != ShapeKind.Unwrap)
                {
                    shape.Scale = AspectScale(key.Aspect) * shape.Reference;
                    continue;
                }
                Shape? kept;
                lock (_unwraps) _unwraps.TryGetValue((key.Mesh, key.Aspect, texel), out kept);
                if (kept is { Unwrapped: not null } && kept.Reference <= shape.Reference * 1.0001f)
                {
                    shapes[key] = kept;
                    reused++;
                    continue;
                }
                shape.Scale = AspectScale(key.Aspect) * shape.Reference;
            }
            foreach (var item in placed)
            {
                var shape = item.Shape = shapes[item.Key];
                item.TexelScale = shape.Kind switch
                {
                    ShapeKind.Unwrap => System.Math.Max(item.Size.X / shape.Scale.X, System.Math.Max(item.Size.Y / shape.Scale.Y, item.Size.Z / shape.Scale.Z))
                        * item.AuthorScale,
                    // godot sizes a mesh as hint times this so the own uv2 side in texels goes over the hint - xlinka
                    ShapeKind.Own => PlacedSide(item, texel, widest) / HintSide(shape.Source),
                    _ => 1f,
                };
            }
            var unique = shapes.Values.Where(s => s.Kind != ShapeKind.Own && s.Unwrapped == null).ToArray();
            for (int i = 0; i < unique.Length; i++)
            {
                await slice.Next();
                ThrowIfStopped(owner);
                if (i % 64 == 0) owner.Status = $"Reading meshes to unwrap {i}/{unique.Length}";
                var shape = unique[i];
                ulong id = shape.Source.GetInstanceId();
                if (!sources.TryGetValue(id, out var read))
                {
                    int count = shape.Source.GetSurfaceCount();
                    var surfaces = new global::Godot.Collections.Array[count];
                    var primitives = new global::Godot.Mesh.PrimitiveType[count];
                    for (int s = 0; s < count; s++)
                    {
                        surfaces[s] = shape.Source.SurfaceGetArrays(s);
                        primitives[s] = shape.Source is ArrayMesh array ? array.SurfaceGetPrimitiveType(s) : global::Godot.Mesh.PrimitiveType.Triangles;
                    }
                    sources[id] = read = (surfaces, primitives);
                }
                shape.Surfaces = read.Surfaces;
                shape.Primitives = read.Primitives;
            }

            // the unwrap is the slow part and touches only meshes this bake made, so it runs beside the frame loop - xlinka
            int unwrapped = 0;
            var unwrapClock = Stopwatch.StartNew();
            owner.Status = $"Preparing UV2 0/{unique.Length}";
            await Beside(() => Parallel.ForEach(unique, new ParallelOptions { MaxDegreeOfParallelism = UnwrapThreads }, (shape, loop) =>
            {
                if (_destroyed || owner.CancelRequested) { loop.Stop(); return; }
                if (shape.Kind == ShapeKind.ProbesOnly)
                {
                    Flat(shape);
                }
                else
                {
                    Unwrap(shape, texel, widest);
                    if (shape.Unwrapped != null)
                        lock (_unwraps) _unwraps[(shape.Mesh, shape.Aspect, texel)] = shape;
                }
                int done = Interlocked.Increment(ref unwrapped);
                owner.Progress = 0.05f + 0.2f * done / unique.Length;
                owner.Status = $"Preparing UV2 {done}/{unique.Length}";
            }));
            foreach (var read in sources.Values)
                foreach (var array in read.Surfaces) array.Dispose();
            sources.Clear();
            foreach (var shape in unique) shape.Surfaces = Array.Empty<global::Godot.Collections.Array>();
            ThrowIfStopped(owner);
            double unwrapSeconds = unwrapClock.Elapsed.TotalSeconds;

            // the unwraps' real sizes, checked again before the engine's long part - xlinka
            double needed = 0;
            foreach (var item in placed)
            {
                if (item.Shape.Kind != ShapeKind.Unwrap)
                {
                    float side = PlacedSide(item, texel, widest);
                    needed += (side + DenoiserBorder) * (double)(side + DenoiserBorder);
                    continue;
                }
                if (item.Shape.Unwrapped is not { } mesh) continue;
                var hint = mesh.LightmapSizeHint;
                int longest = System.Math.Max(hint.X, hint.Y);
                float scale = longest > 0 ? System.Math.Max(System.Math.Min(item.TexelScale, widest / longest), BakedLighting.OwnUvFloor / longest) : item.TexelScale;
                needed += (hint.X * scale + DenoiserBorder) * (double)(hint.Y * scale + DenoiserBorder);
            }
            var measured = estimate with { Pixels = needed / BakedLighting.PagePacking, FitTexel = 0f, FitTexelFlat = 0f };
            if (!measured.Fits)
            {
                var flat = measured with { Directional = false };
                string why = measured.FitsStored
                    ? $"baking {placed.Count} meshes at {texel:0.##} m per texel takes about {measured.GpuMegabytes} MB of video memory and {measured.GpuBudgetMegabytes} MB is free"
                    : $"about {measured.Megabytes} MB of lightmap for {placed.Count} meshes at {texel:0.##} m per texel, one bake holds {BakedLighting.AtlasEstimate.LimitMegabytes} MB";
                owner.Status = $"Bake refused after the unwraps: {why}; "
                    + (directional && flat.Fits ? $"with Directional off it fits ({flat.Megabytes} MB stored, {flat.GpuMegabytes} MB of video memory)" : "try a larger texel size or bake smaller roots")
                    + "; the unwraps are kept for another try at this texel size";
                LumoraLogger.Warn($"BakedLighting: {owner.Status}");
                return;
            }

            // under the tree root so closing the world mid-bake never frees what the bake thread is reading - xlinka
            stage = new Node3D { Name = "LightmapBake", Transform = space };
            _tree!.Root.AddChild(stage);
            var sky = SkyFor(owner);
            var baker = new LightmapGI
            {
                Name = "Baker",
                Quality = (LightmapGI.BakeQuality)System.Math.Clamp((int)owner.Quality.Value, 0, 3),
                Bounces = System.Math.Clamp(owner.Bounces.Value, 0, 16),
                MaxTextureSize = page,
                DenoiserRange = DenoiserBorder,
                Directional = owner.Directional.Value,
                Interior = owner.Interior.Value,
                GenerateProbesSubdiv = LightmapGI.GenerateProbes.Subdiv8,
                EnvironmentMode = sky.Mode,
                EnvironmentCustomSky = sky.Sky,
                EnvironmentCustomColor = sky.Colour,
                EnvironmentCustomEnergy = System.Math.Max(0f, sky.Energy),
                UseDenoiser = true,
                ShadowmaskMode = SunMask,
            };
            stage.AddChild(baker);
            baker.Owner = stage;
            var nodes = new List<(Placed Item, MeshInstance3D Node)>(placed.Count);
            // one mesh wider than an atlas page fails the whole engine bake, so only that mesh gets fewer texels - xlinka
            int fitted = 0;
            for (int i = 0; i < placed.Count; i++)
            {
                await slice.Next();
                ThrowIfStopped(owner);
                if (i % 256 == 0) { owner.Progress = 0.25f + 0.05f * i / placed.Count; owner.Status = $"Placing meshes {i}/{placed.Count}"; }
                var item = placed[i];
                if (item.Shape.Baked is not { } mesh)
                {
                    leftOut.Add((item.Receiver, item.Name, "could not be unwrapped"));
                    continue;
                }
                float texelScale = item.TexelScale;
                var hint = mesh.LightmapSizeHint;
                int longest = System.Math.Max(hint.X, hint.Y);
                if (longest > 0 && longest * texelScale > widest)
                {
                    texelScale = widest / longest;
                    fitted++;
                }
                // a grass clump scaled down to two texels has no texel centre on any blade and bakes black, so an
                // unwrap never goes under the floor an own uv2 gets - xlinka
                if (item.Shape.Kind == ShapeKind.Unwrap && longest > 0 && longest * texelScale < BakedLighting.OwnUvFloor)
                    texelScale = BakedLighting.OwnUvFloor / longest;
                var node = new MeshInstance3D
                {
                    Name = $"Mesh{nodes.Count}",
                    Mesh = mesh,
                    Transform = item.Transform,
                    GIMode = GeometryInstance3D.GIModeEnum.Static,
                    Layers = 0,
                    CastShadow = item.Shadow,
                    GILightmapTexelScale = texelScale
                };
                for (int s = 0; s < item.Materials.Length && s < mesh.GetSurfaceCount(); s++)
                    node.SetSurfaceOverrideMaterial(s, item.Materials[s]!);
                // a build that knows this mark lights it untraced, like the author's lower lods were baked - xlinka
                if (item.LowerLod) node.SetMeta("lightmap_receive_only", true);
                stage.AddChild(node);
                node.Owner = stage;
                nodes.Add((item, node));
            }
            if (nodes.Count == 0)
                throw new InvalidOperationException($"None of the {receivers.Length} meshes could be prepared for baking, '{leftOut[0].Name}' {leftOut[0].Why}");
            var (probeSpacing, probes) = AddProbes(stage, probeAt);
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
            owner.Status = "Baking lighting";
            var progress = Callable.From<float, string, bool>((amount, message) =>
            {
                if (_destroyed || owner.CancelRequested) return true;
                owner.Progress = 0.3f + 0.65f * System.Math.Clamp(amount, 0f, 1f); owner.Status = message;
                return false;
            });
            var bakeClock = Stopwatch.StartNew();
            var bakeStage = stage;
            // godot sends the bake to the card in pieces this many ms long and the view waits behind each one, so a
            // headset gets a frames worth and a desktop two. only read when the bake starts - xlinka
            const string pieceSetting = "rendering/lightmapping/bake_performance/gpu_budget_per_submission_ms";
            var pieceBefore = ProjectSettings.HasSetting(pieceSetting) ? ProjectSettings.GetSetting(pieceSetting) : default;
            ProjectSettings.SetSetting(pieceSetting, XRServer.PrimaryInterface?.IsInitialized() == true ? 16 : 33);
            int result;
            try { result = await OffMain(() => baker.Call("bake_runtime", bakeStage, progress).AsInt32()); }
            finally
            {
                if (pieceBefore.VariantType != Variant.Type.Nil) ProjectSettings.SetSetting(pieceSetting, pieceBefore);
                else ProjectSettings.Clear(pieceSetting);
            }
            double bakeSeconds = bakeClock.Elapsed.TotalSeconds;
            ThrowIfStopped(owner);
            if (result != 0 || baker.LightData == null) throw new InvalidOperationException($"Godot bake failed ({(LightmapGI.BakeError)result})");
            var baked = baker.LightData;
            var lightTextures = baked.GetLightmapTextures();
            var atlas = lightTextures.FirstOrDefault();
            int pages = atlas == null ? 0 : atlas.GetLayers() / (baked.IsUsingSphericalHarmonics() ? 4 : 1);
            long atlasTexels = atlas == null ? 0 : (long)atlas.GetWidth() * atlas.GetHeight() * atlas.GetLayers();
            string atlasSize = atlas == null ? "no atlas" : $"atlas {atlas.GetWidth()}x{atlas.GetHeight()}, {pages} pages, {atlasTexels * 8 >> 20} MB as half floats"
                + $" (estimated {estimate.Megabytes} MB stored and {estimate.GpuMegabytes} MB of video memory before the unwraps, {measured.Megabytes} and {measured.GpuMegabytes} MB after"
                + (estimate.GpuBudget > 0 ? $", {estimate.GpuBudgetMegabytes} MB free for it" : "") + ")";
            var users = baked.Call("_get_user_data").AsGodotArray();
            var assignments = new Dictionary<string, (Rect2 Rect, int Slice)>();
            for (int i = 0; i < users.Count; i += 4)
                assignments[users[i].AsNodePath().ToString()] = (users[i + 1].AsRect2(), users[i + 2].AsInt32());
            // a whole world is tens of thousands of stage nodes so paths get looked up and nodes freed a few hundred a
            // frame, not all in the one frame after the bake - xlinka
            var placement = new (Rect2 Rect, int Slice)[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                await slice.Next();
                placement[i] = assignments.TryGetValue(baker.GetPathTo(nodes[i].Node).ToString(), out var a)
                    ? a : throw new InvalidDataException("A baked mesh has no atlas assignment");
            }
            // nothing reads the stage after this, so it goes before the slow save - xlinka
            var leaving = stage.GetChildren();
            for (int i = 0; i < leaving.Count; i++)
            {
                leaving[i].QueueFree();
                if (i % 400 == 399) await _tree!.ToSignal(_tree, SceneTree.SignalName.ProcessFrame);
            }
            stage.QueueFree();
            stage = null;
            owner.Progress = 0.95f;
            owner.Status = "Saving bake";
            // a big atlas is seconds of conversion and block encoding so its off the frame loop and the world thread,
            // the upload stays on main. the round trip proves it parses before it replaces a usable bake - xlinka
            var saveClock = Stopwatch.StartNew();
            bool compressed = false;
            long stored = 0;
            bool encoding = LightmapDevice.CanCompress();
            // thin blades scaled down to a few texels with none on a texel centre come out black, so each mesh's
            // brightest texel gets read as the page saves and one far under the typical mesh goes to probes - xlinka
            var peak = new float[nodes.Count];
            int layersPerPage = baked.IsUsingSphericalHarmonics() ? 4 : 1;
            var onPage = nodes.Select((n, i) => i).Where(i => nodes[i].Item.Shape.Kind != ShapeKind.ProbesOnly).ToLookup(i => placement[i].Slice);
            byte[] bytes = await Beside(() =>
            {
                byte[] written = LightmapStorage.Write(baked, encoding, out compressed, out stored,
                    (done, total) =>
                    {
                        owner.Progress = 0.95f + 0.04f * done / System.Math.Max(1, total);
                        owner.Status = encoding ? $"Saving bake, block compressing {done}/{total}" : $"Saving bake {done}/{total}";
                    },
                    () => _destroyed || owner.CancelRequested,
                    (layer, image) =>
                    {
                        if (layer % layersPerPage != 0) return;
                        foreach (int i in onPage[layer / layersPerPage])
                            peak[i] = Brightest(image, placement[i].Rect);
                    });
                LightmapStorage.Check(written);
                return written;
            });
            // the half float atlas sat on the card for the whole save behind these two wrappers, a gc much later let it go - xlinka
            atlas?.Dispose();
            ((global::Godot.Collections.Array)lightTextures).Dispose();
            baked.Dispose();
            double saveSeconds = saveClock.Elapsed.TotalSeconds;
            var lit = Enumerable.Range(0, nodes.Count).Where(i => nodes[i].Item.Shape.Kind != ShapeKind.ProbesOnly).Select(i => peak[i]).OrderBy(p => p).ToList();
            float typical = lit.Count > 0 ? lit[lit.Count / 2] : 0f;
            var unlit = Enumerable.Range(0, nodes.Count).Select(i => nodes[i].Item.Shape.Kind != ShapeKind.ProbesOnly && peak[i] <= typical * 0.01f).ToArray();
            if (LightmapDevice.CanCompress() && !compressed)
                LumoraLogger.Warn("BakedLighting: the block encoder refused this atlas, it is stored uncompressed");
            atlasSize += $", stored {(compressed ? "block compressed" : "as half floats")} {stored >> 20} MB of the {BakedLighting.AtlasEstimate.LimitMegabytes} MB a bake holds"
                + $" ({bytes.LongLength >> 20} MB on disk) in {saveSeconds:0.0} s";
            var db = Lumora.Core.Engine.Current.LocalDB ?? throw new InvalidOperationException("Asset storage is unavailable");
            string uri = await db.SaveAssetAsync(bytes, ".lmlight");
            // a mesh save serialises on the calling thread, so the saves run beside the frame loop - xlinka
            var toSave = nodes.Select(n => n.Item.Shape).Where(s => s.Kind == ShapeKind.Unwrap).Distinct().ToArray();
            var meshUris = await Beside(async () =>
            {
                var saved = new Dictionary<Shape, string>();
                foreach (var shape in toSave)
                {
                    ThrowIfStopped(owner);
                    shape.SavedUri ??= await db.SaveMeshAsync(shape.Saved!);
                    if (shape.SavedUri is { } meshUri) saved[shape] = meshUri;
                }
                return saved;
            });
            await InWorld(owner, () =>
            {
                if (owner.IsDestroyed || owner.CancelRequested || owner.World?.IsAuthority != true) throw new OperationCanceledException();
                if (nodes.Any(n => n.Item.Receiver.IsDestroyed || n.Item.Receiver.TargetRenderer == null))
                    throw new InvalidOperationException("Geometry changed during the bake");
                var holder = owner.Slot.AddSlot("Baked lighting assets");
                var providers = new Dictionary<Shape, MeshProvider>();
                var previousAssets = owner.GeneratedAssets.Target;
                for (int i = 0; i < nodes.Count; i++)
                {
                    var item = nodes[i].Item;
                    var receiver = item.Receiver;
                    var renderer = receiver.TargetRenderer!;
                    if (unlit[i])
                    {
                        leftOut.Add((receiver, item.Name, "came out of the bake with no light, lit by the probes"));
                        continue;
                    }
                    // own uv2 and probe only renderers keep the mesh they came with - xlinka
                    if (item.Shape.Kind != ShapeKind.Unwrap)
                    {
                        if (receiver.OriginalMesh.Target != null && previousAssets != null && renderer.Mesh.Target?.Slot == previousAssets)
                            renderer.Mesh.Target = receiver.OriginalMesh.Target;
                        receiver.OriginalMesh.Target = null!;
                        receiver.AtlasSlice.Value = item.Shape.Kind == ShapeKind.Own ? placement[i].Slice : -1;
                        var own = placement[i].Rect;
                        if (item.Shape.Kind == ShapeKind.Own)
                            receiver.UVScaleOffset.Value = new float4(own.Size.X, own.Size.Y, own.Position.X, own.Position.Y);
                        continue;
                    }
                    if (!meshUris.TryGetValue(item.Shape, out var meshUri))
                    {
                        leftOut.Add((receiver, item.Name, "could not be saved"));
                        continue;
                    }
                    if (!providers.TryGetValue(item.Shape, out var provider))
                    {
                        provider = holder.AttachComponent<MeshProvider>();
                        provider.URL.Value = new Uri(meshUri);
                        providers[item.Shape] = provider;
                    }
                    receiver.OriginalMesh.Target ??= renderer.Mesh.Target;
                    renderer.Mesh.Target = provider;
                    receiver.AtlasSlice.Value = placement[i].Slice;
                    var uv = placement[i].Rect;
                    receiver.UVScaleOffset.Value = new float4(uv.Size.X, uv.Size.Y, uv.Position.X, uv.Position.Y);
                }
                var asset = holder.AttachComponent<StaticLightmap>();
                asset.URL.Value = new Uri(uri);
                owner.ImportedColor.Target = null!;
                owner.ImportedProbes.Target = null!;
                owner.ImportedDirection.Target = null!;
                owner.ImportedShadowMask.Target = null!;
                owner.Data.Target = asset;
                owner.GeneratedAssets.Target = holder;
                // left out of this bake, back to the old mesh and off the atlas so they keep real-time light - xlinka
                foreach (var receiver in leftOut.Select(l => l.Receiver).Concat(probeLit))
                {
                    if (receiver.IsDestroyed) continue;
                    if (receiver.OriginalMesh.Target != null && previousAssets != null
                        && receiver.TargetRenderer is { } renderer && renderer.Mesh.Target?.Slot == previousAssets)
                        renderer.Mesh.Target = receiver.OriginalMesh.Target;
                    receiver.OriginalMesh.Target = null!;
                    receiver.AtlasSlice.Value = -1;
                }
                if (previousAssets != null && !previousAssets.IsDestroyed && previousAssets.Parent == owner.Slot)
                    previousAssets.DestroyPreservingAssets(holder);
            });
            _leftOut = leftOut.Count;
            owner.Progress = 1f;
            owner.Status = leftOut.Count > 0 ? $"Bake saved, {leftOut.Count} meshes kept real-time light; loading lighting" : "Bake saved; loading lighting";
            int ownCount = nodes.Count(n => n.Item.Shape.Kind == ShapeKind.Own), shading = nodes.Count(n => n.Item.Shape.Kind == ShapeKind.ProbesOnly);
            LumoraLogger.Log($"BakedLighting: {nodes.Count} meshes baked from {unique.Count(u => u.Kind == ShapeKind.Unwrap)} unwraps ({unwrapSeconds:0.0} s on {UnwrapThreads} threads)"
                + $" and {reused} kept from earlier bakes, {ownCount} on their own uv set, {shading} only shading the bake, {probeLit.Length} left to the probes"
                + $" ({probes} probes added{(probes > 0 ? $", one per {probeSpacing:0.#} m" : "")}),"
                + $" engine bake {bakeSeconds:0.0} s, {clock.Elapsed.TotalSeconds:0.0} s in all, {atlasSize}, lit by {sky.Source}"
                + (terrainPoints > 0 ? $", {terrainPoints} terrains given one probe point" : "")
                + (fitted > 0 ? $", {fitted} meshes too wide for one page baked at fewer texels" : "")
                + (leftOut.Count > 0 ? $"; {leftOut.Count} kept real-time light: {string.Join(", ", leftOut.Take(8).Select(l => $"'{l.Name}' ({l.Why})"))}" : ""));
        }
        catch (OperationCanceledException) { owner.Status = "Bake cancelled; previous lighting retained"; }
        catch (Exception e) { Fail(owner, "Bake failed", e); }
        finally
        {
            stage?.QueueFree();
            owner.IsBaking = false;
            _pollAt = 0;
        }
    }

    // a package's UV2 can overlap or belong to another atlas so unwrap fresh, a failure leaves its renderers out - xlinka
    private const int DenoiserBorder = 10;

    private readonly record struct BakeSky(LightmapGI.EnvironmentModeEnum Mode, Sky? Sky, Color Colour, float Energy, string Source);

    // the world's ambient the way the world draws it, read on main as the bake starts. the live sky only while the world
    // is in front, godot renders no other, so a world behind gets the same light worked out from its components - xlinka
    private BakeSky SkyFor(BakedLighting owner)
    {
        var own = owner.EnvironmentColor.Value;
        var custom = new BakeSky(LightmapGI.EnvironmentModeEnum.CustomColor, null, new Color(own.r, own.g, own.b), owner.EnvironmentEnergy.Value, "the bake's own colour");
        if (!owner.SkyFromWorld.Value) return custom;
        var world = owner.World;
        const LightmapGI.EnvironmentModeEnum flat = LightmapGI.EnvironmentModeEnum.CustomColor;
        if (ReferenceEquals(Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld, world) && _tree?.Root.FindWorld3D()?.Environment is { } environment)
        {
            var source = environment.AmbientLightSource;
            var background = environment.BackgroundMode;
            if (source == global::Godot.Environment.AmbientSource.Sky
                || (source == global::Godot.Environment.AmbientSource.Bg && background == global::Godot.Environment.BGMode.Sky))
            {
                // the sky's radiance already carries the background energy, ambient energy goes on top like the renderer does - xlinka
                if (environment.Sky != null)
                    return new(LightmapGI.EnvironmentModeEnum.CustomSky, environment.Sky, default,
                        source == global::Godot.Environment.AmbientSource.Sky ? environment.AmbientLightEnergy : 1f, "the world's sky");
            }
            else if (source == global::Godot.Environment.AmbientSource.Color)
                return new(flat, null, environment.AmbientLightColor.SrgbToLinear(), environment.AmbientLightEnergy, "the world's ambient colour");
            else if (source == global::Godot.Environment.AmbientSource.Disabled)
                return new(flat, null, Colors.Black, 0f, "nothing, this world has its ambient off");
            else if (background is global::Godot.Environment.BGMode.Color or global::Godot.Environment.BGMode.ClearColor)
                return new(flat, null, (background == global::Godot.Environment.BGMode.Color ? environment.BackgroundColor : RenderingServer.GetDefaultClearColor()).SrgbToLinear(),
                    environment.BackgroundEnergyMultiplier, "the world's background colour");
        }
        if (AmbientLight.ActiveIn(world) is { } ambient)
        {
            var light = ambient.AverageLight;
            return new(flat, null, new Color(light.x, light.y, light.z), 1f, "the world's ambient light");
        }
        if (Skybox.ActiveIn(world) is { } skybox)
        {
            float energy = skybox.AmbientEnergy.Value;
            if (!skybox.AmbientFromSky.Value)
            {
                var c = skybox.AmbientColor.Value;
                return new(flat, null, new Color(c.r, c.g, c.b).SrgbToLinear(), energy, "the world's ambient colour");
            }
            if (skybox.Radiance() is { } radiance)
            {
                var average = CubemapHarmonics.Average(radiance);
                return new(flat, null, new Color(System.Math.Max(0f, average.x), System.Math.Max(0f, average.y), System.Math.Max(0f, average.z)), energy,
                    "the average of the world's sky, it was not in front so its direction could not be read");
            }
        }
        return custom with { Source = "the bake's own colour, the world's sky could not be read while it was not in front" };
    }

    // a world brought in before terrain probe points has each terrain piece sampling the probes at its own middle, a step
    // at every piece border once a bake is up. the importer's one point per terrain goes in here the same way, only for
    // probe lit pieces sharing one terrain material under the terrain's own holder, and only once all have loaded - xlinka
    private static int TerrainPoints(LightmapReceiver[] receivers)
    {
        var terrains = new Dictionary<(Slot Holder, LitTerrainMaterial Material), List<MeshRenderer>>();
        foreach (var receiver in receivers)
        {
            if (receiver.IsDestroyed || receiver.ProbePoint.Target != null || receiver.TargetRenderer is not { } renderer
                || renderer.Materials.Count == 0 || renderer.Materials.GetElement(0).Target is not LitTerrainMaterial material
                || renderer.Slot.Parent is not { } holder || !holder.Name.Value.StartsWith("Terrain", StringComparison.Ordinal)) continue;
            if (!terrains.TryGetValue((holder, material), out var pieces)) terrains[(holder, material)] = pieces = new();
            pieces.Add(renderer);
        }
        int made = 0;
        foreach (var ((holder, _), pieces) in terrains)
        {
            if (pieces.Count < 2) continue;
            var bounds = BoundingBox.Empty;
            bool loaded = true;
            foreach (var piece in pieces)
            {
                if ((piece.Mesh.Target as MeshProvider)?.Asset is not { } mesh || mesh.Bounds.IsEmpty) { loaded = false; break; }
                var b = mesh.Bounds;
                for (int corner = 0; corner < 8; corner++)
                    bounds.Encapsulate(piece.Slot.LocalPointToSpace(new float3((corner & 1) != 0 ? b.Max.x : b.Min.x,
                        (corner & 2) != 0 ? b.Max.y : b.Min.y, (corner & 4) != 0 ? b.Max.z : b.Min.z), holder));
            }
            if (!loaded) continue;
            var point = holder.AddSlot("Probe point");
            point.LocalPosition.Value = bounds.Center;
            foreach (var piece in pieces)
                if (LightmapReceiver.For(piece) is { } receiver) receiver.ProbePoint.Target = point;
            made++;
        }
        return made;
    }

    // samples an 8x8 grid over the rect, not every texel - xlinka
    private static float Brightest(Image page, Rect2 rect)
    {
        int width = page.GetWidth(), height = page.GetHeight();
        float most = 0f;
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                int px = System.Math.Clamp((int)((rect.Position.X + rect.Size.X * (x + 0.5f) / 8f) * width), 0, width - 1);
                int py = System.Math.Clamp((int)((rect.Position.Y + rect.Size.Y * (y + 0.5f) / 8f) * height), 0, height - 1);
                var c = page.GetPixel(px, py);
                float light = 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;
                if (float.IsFinite(light) && light > most) most = light;
            }
        return most;
    }

    // godot tetrahedralises probes on the bake thread and 4000 took 85 s, so cells double until the count fits - xlinka
    private const int ExtraProbes = 2048;

    private static (float Spacing, int Count) AddProbes(Node3D stage, List<Vector3> points)
    {
        if (points.Count == 0) return (0f, 0);
        float spacing = 1f;
        var cells = new Dictionary<Vector3I, (Vector3 Sum, int Count)>();
        while (true)
        {
            cells.Clear();
            foreach (var p in points)
            {
                if (!p.IsFinite()) continue;
                var cell = new Vector3I(Mathf.FloorToInt(p.X / spacing), Mathf.FloorToInt(p.Y / spacing), Mathf.FloorToInt(p.Z / spacing));
                cells[cell] = cells.TryGetValue(cell, out var held) ? (held.Sum + p, held.Count + 1) : (p, 1);
            }
            if (cells.Count <= ExtraProbes || spacing >= 1024f) break;
            spacing *= 2f;
        }
        foreach (var (sum, count) in cells.Values)
        {
            var probe = new LightmapProbe { Name = $"Probe{stage.GetChildCount()}", Position = sum / count };
            stage.AddChild(probe);
            probe.Owner = stage;
        }
        return (spacing, cells.Count);
    }

    // a couple of texels cant show any uv layout so any set inside the square does, positions flattened over the two
    // widest sides. never saved or drawn - xlinka
    private static void Flat(Shape shape)
    {
        var mesh = new ArrayMesh();
        try
        {
            var low = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var high = -low;
            foreach (var arrays in shape.Surfaces)
                foreach (var p in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                {
                    low = low.Min(p);
                    high = high.Max(p);
                }
            var span = high - low;
            int[] widest = { 0, 1, 2 };
            Array.Sort(widest, (x, y) => span[y].CompareTo(span[x]));
            int a = widest[0], b = widest[1];
            // the binding stands a fresh container in for each one left out and holds none of them during the native
            // call, a collection then can free one under the engine. ours, kept alive past it like MeshLodCache -xlinka
            var noShapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();
            var noLods = new global::Godot.Collections.Dictionary();
            for (int s = 0; s < shape.Surfaces.Length; s++)
            {
                if (shape.Surfaces[s][(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil)
                    throw new InvalidDataException("a surface has no normals");
                var flat = new global::Godot.Collections.Array();
                flat.Resize((int)Mesh.ArrayType.Max);
                var points = shape.Surfaces[s][(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var uv2 = new Vector2[points.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i] - low;
                    uv2[i] = new Vector2(span[a] > 0f ? p[a] / span[a] : 0.5f, span[b] > 0f ? p[b] / span[b] : 0.5f);
                }
                flat[(int)Mesh.ArrayType.Vertex] = points;
                flat[(int)Mesh.ArrayType.Normal] = shape.Surfaces[s][(int)Mesh.ArrayType.Normal];
                flat[(int)Mesh.ArrayType.TexUV] = shape.Surfaces[s][(int)Mesh.ArrayType.TexUV];
                flat[(int)Mesh.ArrayType.TexUV2] = uv2;
                flat[(int)Mesh.ArrayType.Index] = shape.Surfaces[s][(int)Mesh.ArrayType.Index];
                mesh.AddSurfaceFromArrays(shape.Primitives[s], flat, noShapes, noLods);
                System.GC.KeepAlive(flat);
                mesh.SurfaceSetMaterial(s, shape.Materials[s]!);
            }
            System.GC.KeepAlive(noShapes);
            System.GC.KeepAlive(noLods);
            mesh.LightmapSizeHint = new Vector2I(BakedLighting.ProbeOnlySide, BakedLighting.ProbeOnlySide);
            shape.Unwrapped = mesh;
        }
        catch (Exception e)
        {
            LumoraLogger.Warn($"BakedLighting: could not lay out a probe-lit mesh: {e.Message}");
            mesh.Dispose();
        }
    }

    // a kilometre wide mountain at 0.2 m a texel is tens of thousands of texels across, more than any page holds and
    // minutes of chart packing, so it unwraps at whatever density fits a page - xlinka
    private static float FittedTexel(Shape shape, float texel, float widest)
    {
        double area = 0;
        foreach (var arrays in shape.Surfaces)
        {
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            int count = index.Length > 0 ? index.Length : points.Length;
            for (int i = 0; i + 2 < count; i += 3)
            {
                int a = index.Length > 0 ? index[i] : i, b = index.Length > 0 ? index[i + 1] : i + 1, c = index.Length > 0 ? index[i + 2] : i + 2;
                if (a >= points.Length || b >= points.Length || c >= points.Length) continue;
                var pa = points[a] * shape.Scale;
                area += 0.5 * (points[b] * shape.Scale - pa).Cross(points[c] * shape.Scale - pa).Length();
            }
        }
        // charts never pack tight, half the page is a fair guess for the gaps
        double across = System.Math.Sqrt(area * 2.0) / texel;
        return across > widest ? (float)(texel * across / widest) : texel;
    }

    private static void Unwrap(Shape shape, float texel, float widest)
    {
        texel = FittedTexel(shape, texel, widest);
        var mesh = new ArrayMesh();
        var extra = new float[]?[shape.Surfaces.Length];
        try
        {
            // our own containers for the ones left out, same as in the probe-only path above -xlinka
            var noShapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();
            var noLods = new global::Godot.Collections.Dictionary();
            for (int s = 0; s < shape.Surfaces.Length; s++)
            {
                if (!WithoutCustom(shape.Surfaces[s], out var bare, out extra[s]))
                {
                    mesh.Dispose();
                    return;
                }
                mesh.AddSurfaceFromArrays(shape.Primitives[s], bare, noShapes, noLods);
                System.GC.KeepAlive(bare);
                mesh.SurfaceSetMaterial(s, shape.Materials[s]!);
            }
            System.GC.KeepAlive(noShapes);
            System.GC.KeepAlive(noLods);
            if (mesh.LightmapUnwrap(new Transform3D(Basis.FromScale(shape.Scale), Vector3.Zero), texel) != Error.Ok)
            {
                mesh.Dispose();
                return;
            }
            shape.Saved = ToPhos(mesh, shape.Surfaces, extra);
            shape.Unwrapped = mesh;
        }
        catch (Exception e)
        {
            LumoraLogger.Warn($"BakedLighting: unwrap failed: {e.Message}");
            mesh.Dispose();
        }
    }

    // the bake only reads the stage it was handed and nothing else moves it, so node checks are lifted on its own
    // thread while main keeps drawing. render server calls from here queue to main - xlinka
    private Task<int> OffMain(Func<int> work)
    {
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Increment(ref _background);
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                GodotThread.SetThreadSafetyChecksEnabled(false);
                done.TrySetResult(work());
            }
            catch (Exception e) { done.TrySetException(e); }
            finally
            {
                GodotThread.SetThreadSafetyChecksEnabled(true);
                Interlocked.Decrement(ref _background);
            }
        })
        { IsBackground = true, Name = "Lightmap bake" };
        thread.Start();
        return done.Task;
    }

    private Task<T> Beside<T>(Func<T> work)
    {
        Interlocked.Increment(ref _background);
        return Task.Run(() =>
        {
            try { return work(); }
            finally { Interlocked.Decrement(ref _background); }
        });
    }

    private Task<T> Beside<T>(Func<Task<T>> work)
    {
        Interlocked.Increment(ref _background);
        return Task.Run(async () =>
        {
            try { return await work(); }
            finally { Interlocked.Decrement(ref _background); }
        });
    }

    // a closing game frees the renderer right after the worlds while unwraps and the bake still call into it, so
    // they get told to stop and a few seconds to do it with the render queue kept moving - xlinka
    private void LetBackgroundEnd()
    {
        if (Volatile.Read(ref _background) == 0 || Lumora.Core.Engine.Current?.IsShuttingDown != true
            || OS.GetThreadCallerId() != OS.GetMainThreadId()) return;
        var clock = Stopwatch.StartNew();
        while (Volatile.Read(ref _background) > 0 && clock.Elapsed.TotalSeconds < 20)
        {
            RenderingServer.ForceSync();
            System.Threading.Thread.Sleep(2);
        }
        int left = Volatile.Read(ref _background);
        LumoraLogger.Log(left == 0 ? $"BakedLighting: the bake stopped for the game closing in {clock.Elapsed.TotalSeconds:0.0} s"
            : $"BakedLighting: {left} bake jobs still running as the game closes");
    }

    // godots unwrap only rebuilds the standard channels so uv3 and uv4 in custom1 go round it and come back by
    // vertex in ToPhos, any other custom data and the mesh keeps real-time light - xlinka
    private static bool WithoutCustom(global::Godot.Collections.Array arrays, out global::Godot.Collections.Array bare, out float[]? custom1)
    {
        bare = arrays;
        custom1 = null;
        for (int c = (int)Mesh.ArrayType.Custom0; c <= (int)Mesh.ArrayType.Custom3; c++)
        {
            using var value = arrays[c];
            if (value.VariantType == Variant.Type.Nil) continue;
            if (c != (int)Mesh.ArrayType.Custom1 || value.VariantType != Variant.Type.PackedFloat32Array) return false;
            custom1 = value.AsFloat32Array();
        }
        if (custom1 == null) return true;
        using var vertices = arrays[(int)Mesh.ArrayType.Vertex];
        if (custom1.Length != vertices.AsVector3Array().Length * 4) return false;
        bare = arrays.Duplicate();
        bare[(int)Mesh.ArrayType.Custom1] = default;
        return true;
    }

    private static PhosMesh ToPhos(ArrayMesh source, global::Godot.Collections.Array[] original, float[]?[] custom1)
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
            if (s < custom1.Length && custom1[s] is { } extra) Restore(mesh, offset, vertices, uv, original[s], extra);
        }
        return mesh;
    }

    // the unwrap keeps every position and uv it was given and only splits seams so each new vertex finds its source,
    // normals stay out of the match cause the vertex buffer stores them packed - xlinka
    private static void Restore(PhosMesh mesh, int offset, Vector3[] vertices, Vector2[] uv,
        global::Godot.Collections.Array original, float[] extra)
    {
        var sourceVertices = original[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var sourceUv = original[(int)Mesh.ArrayType.TexUV].AsVector2Array();
        var lookup = new Dictionary<(Vector3, Vector2), int>(sourceVertices.Length);
        for (int i = 0; i < sourceVertices.Length; i++)
            lookup.TryAdd((sourceVertices[i], sourceUv.Length > i ? sourceUv[i] : default), i);
        for (int i = 0; i < vertices.Length; i++)
        {
            if (!lookup.TryGetValue((vertices[i], uv.Length > i ? uv[i] : default), out int from)) continue;
            mesh.SetUV(2, offset + i, new float2(extra[from * 4], extra[from * 4 + 1]));
            mesh.SetUV(3, offset + i, new float2(extra[from * 4 + 2], extra[from * 4 + 3]));
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        _destroyed = true;
        StopSpread();
        if (_publishedReady) _live--;
        _publishedReady = false;
        _reading?.Read.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); });
        _reading = null;
        lock (_unwraps) _unwraps.Clear();
        LetBackgroundEnd();
        lock (_waiting)
        {
            foreach (var waiting in _waiting) waiting.TrySetCanceled();
            _waiting.Clear();
        }
        if (_tree != null) _tree.ProcessFrame -= Poll;
        base.Destroy(destroyingWorld);
    }
}
