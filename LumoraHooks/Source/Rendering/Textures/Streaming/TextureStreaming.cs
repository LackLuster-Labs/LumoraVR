// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Lumora.Godot.Helpers;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// Choose mips from every visible use across eye, mirror, portal and camera views. Unknown uses and uses outside material bindings keep the full chain. - xlinka
// Request sharper mips immediately; demote after eight seconds of agreement. Process one use at a time within the frame budget and serialize worker swaps. - xlinka
// Photos wait up to ShotWaitMs for required mips. Unsampled bindings can drop to the last whole-block level; newly sampling passes wait up to HoldMs for restoration. Main thread. - xlinka
public static class TextureStreaming
{
    private const double SliceSeconds = 0.00025;
    private const long LowerAfterMs = 8000;
    private const long ShotWaitMs = 2000;
    private const int MaxWarnings = 5;

    public static bool On { get; private set; } = true;

    private static readonly List<TextureAssetHook> Textures = new();
    private static readonly Dictionary<MaterialAssetHook, List<(ITextureStreamShape Shape, int Submesh)>> Wearers = new();
    private static readonly Dictionary<ITextureStreamShape, List<(MaterialAssetHook Material, int Submesh)>> Worn = new();
    private static readonly ConcurrentQueue<TextureAssetHook> Urgent = new();
    private static readonly List<TextureStreamView> Views = new();
    private static readonly List<(TextureAssetHook Texture, int Level, double Nearest)> Asked = new();
    private static readonly List<(Action Go, long Until, List<TextureStreamView> Views)> Shots = new();
    private static readonly TextureStreamLook Sweep = new();
    private static readonly TextureStreamLook Instant = new();
    // pictures a pass waits on, looked at on the next tick, and the materials holding a pass back for them
    private static readonly Queue<TextureAssetHook> Soon = new();
    private static readonly HashSet<TextureAssetHook> SoonQueued = new();
    private static readonly HashSet<MaterialAssetHook> Holders = new();
    private static readonly List<MaterialAssetHook> HoldersNow = new();
    private static TextureAssetHook? _moving;
    private static int _cursor;
    private static int _warnings;
    private static bool _toldNoLane;

    // bumped on every change to who wears or binds what, a look that saw one part way through only counts for going sharper
    private static int _version;

    // before any picture uploads. one recorded while on streams later, one recorded while off never does
    public static void Configure(bool on)
    {
        On = on;
        // a server holds no pictures on a card, nothing to say - xlinka
        if (Lumora.Core.Engine.IsDedicatedServer)
        {
            On = false;
            return;
        }
        LumoraLogger.Log(on
            ? "TextureStreaming: on, pictures 2048 and up keep on the card only the levels their nearest view can show, a picture no shader samples keeps its last levels (--no-texture-streaming turns it off)"
            : "TextureStreaming: off (--no-texture-streaming), every picture keeps its whole chain on the card");
    }

    // once a frame
    public static void Tick()
    {
        if (!On || (Textures.Count == 0 && Urgent.IsEmpty && Shots.Count == 0 && Holders.Count == 0))
            return;
        long now = System.Environment.TickCount64;
        if (!TextureAssetHook.OffMainReady)
        {
            TellNoLane();
            ReleaseShots(now, all: true);
            Soon.Clear();
            SoonQueued.Clear();
            ReleaseHolds(now, all: true);
            return;
        }

        long started = Stopwatch.GetTimestamp();
        long frame = (long)global::Godot.Engine.GetProcessFrames();
        GatherViews();
        while (Urgent.TryDequeue(out var hot))
        {
            if (hot.KeptWhole)
                Decide(hot, 0, 0.0, now, partial: false);
        }
        while (Soon.Count > 0)
        {
            var waited = Soon.Dequeue();
            SoonQueued.Remove(waited);
            if (waited.StreamListed)
                LookNow(waited, now, frame);
        }

        long budget = (long)(Stopwatch.Frequency * SliceSeconds);
        int begun = 0;
        while (Textures.Count > 0)
        {
            if (Sweep.Texture == null)
            {
                // one pass worth of starts a frame at most, a small list doesn't spin
                if (begun >= Textures.Count)
                    break;
                if (_cursor >= Textures.Count)
                    _cursor = 0;
                Sweep.Begin(Textures[_cursor++], _version);
                begun++;
            }
            if (Sweep.Step(Wearers, Views, frame, out int wanted, out double nearest))
            {
                var looked = Sweep.Texture!;
                bool partial = Sweep.Version != _version;
                Sweep.Clear();
                if (wanted >= 0)
                    Decide(looked, wanted, nearest, now, partial);
            }
            if (Stopwatch.GetTimestamp() - started >= budget)
                break;
        }
        StartNext();
        ReleaseShots(now, all: false);
        ReleaseHolds(now, all: false);
    }

    // main thread. a material holds a pass back until pictures it samples are back above their floor
    internal static void Holding(MaterialAssetHook material) => Holders.Add(material);

    // main thread. a waited-on texture gets a whole look on the next tick, not its turn in the sweep
    internal static void LookSoon(TextureAssetHook texture)
    {
        if (On && SoonQueued.Add(texture))
            Soon.Enqueue(texture);
    }

    private static void ReleaseHolds(long now, bool all)
    {
        if (Holders.Count == 0)
            return;
        HoldersNow.Clear();
        HoldersNow.AddRange(Holders);
        foreach (var material in HoldersNow)
        {
            if (material.ReleaseHolds(now, all))
                Holders.Remove(material);
        }
        HoldersNow.Clear();
    }

    // main thread. go runs once every picture the given views and every other view need sharper is up, or after
    // ShotWaitMs whatever happens. a camera that only just started filming hasnt had a look yet so this looks now
    internal static void WhenSharp(Action go, Action<List<TextureStreamView>>? views)
    {
        if (!On || !TextureAssetHook.OffMainReady || Textures.Count == 0)
        {
            go();
            return;
        }
        var own = new List<TextureStreamView>(2);
        views?.Invoke(own);
        long now = System.Environment.TickCount64;
        Shots.Add((go, now + ShotWaitMs, own));
        GatherViews();
        long frame = (long)global::Godot.Engine.GetProcessFrames();
        for (int i = 0; i < Textures.Count; i++)
            LookNow(Textures[i], now, frame);
        StartNext();
        ReleaseShots(now, all: false);
    }

    private static void LookNow(TextureAssetHook texture, long now, long frame)
    {
        Instant.Begin(texture, _version);
        int wanted;
        double nearest;
        while (!Instant.Step(Wearers, Views, frame, out wanted, out nearest))
        {
        }
        Instant.Clear();
        if (wanted >= 0)
            Decide(texture, wanted, nearest, now, partial: false);
    }

    private static void ReleaseShots(long now, bool all)
    {
        if (Shots.Count == 0)
            return;
        bool busy = !all && (_moving != null || AnySharper());
        for (int i = Shots.Count - 1; i >= 0; i--)
        {
            if (busy && now < Shots[i].Until)
                continue;
            var go = Shots[i].Go;
            Shots.RemoveAt(i);
            try
            {
                go();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"TextureStreaming: a shot waiting on sharper pictures threw: {ex.Message}");
            }
        }
    }

    private static bool AnySharper()
    {
        foreach (var (texture, level, _) in Asked)
        {
            if (texture.Stream is { } source && level < source.Level)
                return true;
        }
        return false;
    }

    // REGISTRY

    internal static void Add(TextureAssetHook texture)
    {
        if (texture.StreamListed)
            return;
        texture.StreamListed = true;
        Textures.Add(texture);
    }

    internal static void Drop(TextureAssetHook texture)
    {
        if (texture.StreamListed)
        {
            texture.StreamListed = false;
            int at = Textures.IndexOf(texture);
            if (at >= 0)
            {
                Textures.RemoveAt(at);
                if (_cursor > at)
                    _cursor--;
            }
        }
        if (ReferenceEquals(Sweep.Texture, texture))
            Sweep.Clear();
        Unask(texture);
    }

    // any thread. something took the texture outside a material binding so it goes back to whole next tick
    internal static void Hurry(TextureAssetHook texture) => Urgent.Enqueue(texture);

    internal static void Bind(MaterialAssetHook material, string property, TextureAssetHook texture)
    {
        var bindings = texture.StreamBindings;
        for (int i = 0; i < bindings.Count; i++)
        {
            if (ReferenceEquals(bindings[i].Material, material) && bindings[i].Property == property)
                return;
        }
        bindings.Add((material, property));
        _version++;
    }

    internal static void Unbind(MaterialAssetHook material, string property, TextureAssetHook texture)
    {
        var bindings = texture.StreamBindings;
        for (int i = bindings.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(bindings[i].Material, material) && bindings[i].Property == property)
            {
                bindings.RemoveAt(i);
                _version++;
            }
        }
    }

    // what each surface of a renderer wears now, replaces what it wore. surfaces = (material, submesh)
    internal static void Wear(ITextureStreamShape shape, List<(MaterialAssetHook Material, int Submesh)> surfaces)
    {
        if (!On)
            return;
        Worn.TryGetValue(shape, out var had);
        if (had != null && Same(had, surfaces))
            return;
        _version++;
        if (had != null)
            Remove(shape, had);
        if (surfaces.Count == 0)
        {
            Worn.Remove(shape);
            return;
        }
        var list = had ?? new List<(MaterialAssetHook Material, int Submesh)>(surfaces.Count);
        list.Clear();
        list.AddRange(surfaces);
        Worn[shape] = list;
        foreach (var (material, submesh) in list)
        {
            if (!Wearers.TryGetValue(material, out var wearers))
                Wearers[material] = wearers = new List<(ITextureStreamShape Shape, int Submesh)>(2);
            wearers.Add((shape, submesh));
        }
    }

    internal static void Unwear(ITextureStreamShape shape)
    {
        if (!Worn.Remove(shape, out var had))
            return;
        _version++;
        Remove(shape, had);
    }

    internal static void ForgetMaterial(MaterialAssetHook material)
    {
        if (Wearers.Remove(material))
            _version++;
    }

    private static bool Same(List<(MaterialAssetHook Material, int Submesh)> a, List<(MaterialAssetHook Material, int Submesh)> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!ReferenceEquals(a[i].Material, b[i].Material) || a[i].Submesh != b[i].Submesh)
                return false;
        }
        return true;
    }

    private static void Remove(ITextureStreamShape shape, List<(MaterialAssetHook Material, int Submesh)> had)
    {
        foreach (var (material, submesh) in had)
        {
            if (!Wearers.TryGetValue(material, out var wearers))
                continue;
            for (int i = wearers.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(wearers[i].Shape, shape) && wearers[i].Submesh == submesh)
                {
                    wearers.RemoveAt(i);
                    break;
                }
            }
            if (wearers.Count == 0)
                Wearers.Remove(material);
        }
    }

    // DECISIONS

    // partial = who wears or binds what changed during the look so its only trusted to go sharper
    private static void Decide(TextureAssetHook texture, int wanted, double nearest, long now, bool partial)
    {
        var source = texture.Stream;
        if (source == null || source.Dead)
            return;
        if (wanted < source.Level)
        {
            source.LowerSince = -1;
            Ask(texture, source, wanted, nearest);
        }
        else if (wanted == source.Level || partial)
        {
            source.LowerSince = -1;
            Unask(texture);
        }
        else if (source.LowerSince < 0)
        {
            source.LowerSince = now;
            source.LowerTo = wanted;
            Unask(texture);
        }
        else
        {
            source.LowerTo = Math.Min(source.LowerTo, wanted);
            if (now - source.LowerSince >= LowerAfterMs)
                Ask(texture, source, source.LowerTo, nearest);
        }
    }

    private static void Ask(TextureAssetHook texture, TextureStreamSource source, int level, double nearest)
    {
        if (source.Asked)
        {
            for (int i = 0; i < Asked.Count; i++)
            {
                if (ReferenceEquals(Asked[i].Texture, texture))
                {
                    Asked[i] = (texture, level, nearest);
                    return;
                }
            }
        }
        source.Asked = true;
        Asked.Add((texture, level, nearest));
    }

    private static void Unask(TextureAssetHook texture)
    {
        var source = texture.Stream;
        if (source != null && !source.Asked)
            return;
        for (int i = Asked.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(Asked[i].Texture, texture))
                Asked.RemoveAt(i);
        }
        if (source != null)
            source.Asked = false;
    }

    // sharper first and nearest first among those, then the smaller ones that free the most. nothing goes smaller while a
    // shot waits
    private static void StartNext()
    {
        if (_moving != null || Asked.Count == 0)
            return;
        for (int i = Asked.Count - 1; i >= 0; i--)
        {
            var source = Asked[i].Texture.Stream;
            if (source == null || source.Dead || Asked[i].Level == source.Level)
            {
                if (source != null)
                    source.Asked = false;
                Asked.RemoveAt(i);
            }
        }
        int pick = -1;
        bool pickSharper = false;
        double pickNearest = 0.0;
        long pickFrees = 0;
        for (int i = 0; i < Asked.Count; i++)
        {
            var (texture, level, nearest) = Asked[i];
            var source = texture.Stream!;
            bool sharper = level < source.Level;
            if (!sharper && Shots.Count > 0)
                continue;
            long frees = source.BytesFrom(source.Level) - source.BytesFrom(level);
            bool better = pick < 0
                || (sharper && !pickSharper)
                || (sharper == pickSharper && (sharper ? nearest < pickNearest : frees > pickFrees));
            if (!better)
                continue;
            pick = i;
            pickSharper = sharper;
            pickNearest = nearest;
            pickFrees = frees;
        }
        if (pick < 0)
            return;
        var (chosen, target, _) = Asked[pick];
        Asked.RemoveAt(pick);
        chosen.Stream!.Asked = false;
        // a look can finish on what was bound when it began, under the floor only what nothing samples now
        if (target > chosen.Stream.MaxDrop && !NothingSamples(chosen))
            return;
        if (chosen.StartStreamSwap(target, Landed))
            _moving = chosen;
    }

    // main thread. bound somewhere, sampled nowhere, nothing pinned, so a level under the floor shows nowhere. asked
    // again as a swap there lands
    internal static bool NothingSamples(TextureAssetHook texture)
    {
        var bindings = texture.StreamBindings;
        if (texture.KeptWhole || bindings.Count == 0)
            return false;
        foreach (var (material, property) in bindings)
        {
            if (material.StreamSamples(property))
                return false;
        }
        return true;
    }

    private static void Landed(TextureAssetHook texture)
    {
        if (ReferenceEquals(_moving, texture))
            _moving = null;
        if (texture.Stream is { } source)
            source.LowerSince = -1;
        // a waiting shot might need what just went smaller so look again before it films
        if (Shots.Count > 0)
            LookNow(texture, System.Environment.TickCount64, (long)global::Godot.Engine.GetProcessFrames());
    }

    internal static void TellFailure(int width, int height, string why)
    {
        int told = ++_warnings;
        if (told > MaxWarnings)
            return;
        LumoraLogger.Warn($"TextureStreaming: a {width}x{height} picture stays where it is and won't stream again: {why}"
                          + (told == MaxWarnings ? " (further ones go unreported)" : string.Empty));
    }

    private static void TellNoLane()
    {
        if (_toldNoLane || TextureAssetHook.OffMainUnknown)
            return;
        _toldNoLane = true;
        LumoraLogger.Log("TextureStreaming: this renderer makes textures on the main thread only, so every picture keeps its whole chain");
    }


    private static void GatherViews()
    {
        Views.Clear();
        var camera = RenderHelper.ViewerCamera?.Invoke();
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
            camera = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root?.GetCamera3D();
        if (camera != null && GodotObject.IsInstanceValid(camera) && camera.IsInsideTree())
            AddEye(camera);
        TextureViewers.AddStreamViews(Views);
        foreach (var shot in Shots)
            Views.AddRange(shot.Views);
    }

    private static void AddEye(Camera3D camera)
    {
        var viewport = camera.GetViewport();
        if (viewport == null)
            return;
        float finer = Finer(viewport);
        var xr = XRServer.PrimaryInterface;
        if (viewport.UseXR && xr != null && xr.IsInitialized())
        {
            // an eye's own picture, its field taken as 90 degrees
            float eyeRows = xr.GetRenderTargetSize().Y * finer;
            if (eyeRows > 0f)
                Views.Add(new TextureStreamView(camera.GlobalPosition, (float)TextureStreamMath.PixelsPerRadian(eyeRows, 90.0), 0f));
            return;
        }
        float rows = viewport.GetVisibleRect().Size.Y;
        if (viewport is Window window)
            rows = MathF.Max(rows, window.Size.Y);
        AddCamera(Views, camera, rows * finer);
    }

    // supersampling and a negative mip bias both read finer levels than the rows alone say
    private static float Finer(Viewport viewport)
    {
        float scale = viewport.Scaling3DScale;
        float finer = scale > 1f && float.IsFinite(scale) ? scale : 1f;
        float bias = viewport.TextureMipmapBias;
        if (bias < 0f && float.IsFinite(bias))
            finer *= MathF.Pow(2f, -bias);
        return finer;
    }

    internal static void AddCamera(List<TextureStreamView> into, Camera3D camera, float rows)
        => AddView(into, camera.GlobalPosition, camera.GetCameraProjection(), rows);

    // pixels a radian of height holds is half the rows times the projection's vertical scale, for any frustum
    internal static void AddView(List<TextureStreamView> into, Vector3 at, Projection projection, float rows)
    {
        float vertical = MathF.Abs(projection.Y.Y);
        if (!(rows > 0f) || !(vertical > 0f) || !float.IsFinite(vertical))
            return;
        if (projection.IsOrthogonal())
            into.Add(new TextureStreamView(at, 0f, 2f / (vertical * rows)));
        else
            into.Add(new TextureStreamView(at, 0.5f * vertical * rows, 0f));
    }
}
