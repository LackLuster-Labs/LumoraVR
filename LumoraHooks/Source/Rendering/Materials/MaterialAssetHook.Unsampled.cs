// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

// Count uniforms sampled by requested passes, current passes and the loading material; uncertain shader scans count every property. Unsampled maps may stream down to their block limit. - xlinka
// Delay a new pass until its sampled textures meet their mip floors or HoldMs expires, keeping the previous shader or stand-in visible. Main thread. - xlinka
public partial class MaterialAssetHook
{
    private const long HoldMs = 5000;
    private const int DeclaredKept = 4096;

    // the uniforms each toon source declares once preprocessed, null for one that cant be read for sure
    private static readonly Dictionary<string, SourceScan> DeclaredBySource = new(StringComparer.Ordinal);

    // an includes text, read on main. the scan runs on a worker and only looks here, a resource load from the worker
    // pool took the runtime down with it once (access violation under ResourceLoader.Load in this scan) -xlinka
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> IncludeText = new(StringComparer.Ordinal);

    private sealed class SourceScan
    {
        public readonly System.Threading.Tasks.Task<HashSet<string>?> Run;
        // includes the scan reached before main had read them, it stopped at the first
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Wanted = new();

        public SourceScan(string source)
        {
            Run = System.Threading.Tasks.Task.Run(() => ShaderDeclarations.Uniforms(source, Read));
        }

        // worker. throwing keeps a miss out of the scans own file cache, an unread include isnt a missing one
        private string? Read(string path)
        {
            if (IncludeText.TryGetValue(path, out var text))
                return text;
            Wanted.Enqueue(path);
            throw new IncludeNotRead();
        }
    }

    private sealed class IncludeNotRead : Exception
    {
    }

    private string? _wornMainSource, _wornNextSource;
    private readonly string?[] _sampledFor = new string?[4];
    private readonly HashSet<string>?[] _sampledBy = new HashSet<string>?[4];
    // a Poiyomi 2nd pass and its outline ride in the pass list, see MaterialAssetHook.Passes
    private readonly List<string?> _sampledPassFor = new();
    private readonly List<HashSet<string>?> _sampledPassBy = new();
    private readonly HashSet<string> _standInDraws = new(StringComparer.Ordinal);
    private bool _sampledAll, _sampledPending;
    private int _sampledApplies = -1;
    private int _streamApplies;

    private (ShaderMaterial Material, Shader Shader, string Source, long Since)? _heldMain;
    private (ShaderMaterial Owner, ShaderMaterial Pass, Shader Shader, string Source, long Since)? _heldNext;

    // a toon source is only ever worn through WearMainSource and ChainNextSource below and an empty one takes the
    // shader off or the pass out, so nothing asked for means nothing worn
    // a source asked for again before a look saw the gap still counts the old one, which only keeps more
    private string? WornMainSource
    {
        get
        {
            if (_customSource == null)
                _wornMainSource = null;
            return _wornMainSource;
        }
    }

    private string? WornNextSource
    {
        get
        {
            if (_nextPassSource == null)
                _wornNextSource = null;
            return _wornNextSource;
        }
    }

    // false only for a toon property that no pass asked for or worn declares and the stand-in doesn't draw
    internal bool StreamSamples(string property)
    {
        if (_materialType != MaterialType.Poiyomi)
            return true;
        RefreshSampled();
        if (_sampledAll || _standInDraws.Contains(property))
            return true;
        foreach (var declared in _sampledBy)
        {
            if (declared != null && declared.Contains(property))
                return true;
        }
        foreach (var declared in _sampledPassBy)
        {
            if (declared != null && declared.Contains(property))
                return true;
        }
        return false;
    }

    private bool SamePassSources()
    {
        if (_sampledPassFor.Count != _customPasses.Count)
            return false;
        for (int i = 0; i < _customPasses.Count; i++)
        {
            if (!ReferenceEquals(_sampledPassFor[i], _customPasses[i].Source))
                return false;
        }
        return true;
    }

    private void RefreshSampled()
    {
        string? wornMain = WornMainSource, wornNext = WornNextSource;
        if (!_sampledPending && _sampledApplies == _streamApplies && ReferenceEquals(_sampledFor[0], _customSource)
            && ReferenceEquals(_sampledFor[1], _nextPassSource) && ReferenceEquals(_sampledFor[2], wornMain) && ReferenceEquals(_sampledFor[3], wornNext)
            && SamePassSources())
            return;
        _sampledApplies = _streamApplies;
        _sampledFor[0] = _customSource;
        _sampledFor[1] = _nextPassSource;
        _sampledFor[2] = wornMain;
        _sampledFor[3] = wornNext;
        _sampledAll = false;
        _sampledPending = false;
        for (int i = 0; i < _sampledFor.Length; i++)
        {
            _sampledBy[i] = null;
            if (_sampledFor[i] is not { } source)
                continue;
            var declared = Declared(source, out bool pending);
            _sampledPending |= pending;
            if (declared == null)
                _sampledAll = true;
            _sampledBy[i] = declared;
        }
        _sampledPassFor.Clear();
        _sampledPassBy.Clear();
        foreach (var pass in _customPasses)
        {
            _sampledPassFor.Add(pass.Source);
            HashSet<string>? declared = null;
            if (pass.Source is { } source)
            {
                declared = Declared(source, out bool pending);
                _sampledPending |= pending;
                if (declared == null)
                    _sampledAll = true;
            }
            _sampledPassBy.Add(declared);
        }
        _standInDraws.Clear();
        if (asset is Lumora.Core.Assets.Asset { Owner: PoiyomiMaterial })
            AvatarFallbackReads.Add(_standInDraws);
        else
            _sampledAll = true;
    }

    // Pending or uncertain scans return null so every uniform counts. Missing includes are read by main and retried by the worker scan. - xlinka
    private static HashSet<string>? Declared(string source, out bool pending)
    {
        if (!DeclaredBySource.TryGetValue(source, out var scan))
        {
            if (DeclaredBySource.Count >= DeclaredKept)
                DeclaredBySource.Clear();
            scan = new SourceScan(source);
            DeclaredBySource[source] = scan;
        }
        else if (scan.Run.IsCompleted && !scan.Wanted.IsEmpty)
        {
            _ = scan.Run.Exception;
            while (scan.Wanted.TryDequeue(out var path))
                IncludeText.TryAdd(path, ReadInclude(path));
            scan = new SourceScan(source);
            DeclaredBySource[source] = scan;
        }
        pending = !scan.Run.IsCompleted || !scan.Wanted.IsEmpty;
        return scan.Run.IsCompletedSuccessfully ? scan.Run.Result : null;
    }

    // what the compiler takes in for an include, the include resources own text. main thread
    private static string? ReadInclude(string path)
    {
        try
        {
            return ResourceLoader.Exists(path) ? ResourceLoader.Load<ShaderInclude>(path)?.Code : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // HOLDS

    // the main pass from a source, worn now or held. landed = it arrived after its update so sampler copies get worn
    // here the way that update would have
    private void WearMainSource(ShaderMaterial material, string source, Shader shader, bool landed, bool mayHold)
    {
        if (mayHold && WaitsFor(source, ask: true))
        {
            long since = _heldMain is { } held && held.Source == source ? held.Since : System.Environment.TickCount64;
            _heldMain = (material, shader, source, since);
            TextureStreaming.Holding(this);
            return;
        }
        _heldMain = null;
        material.Shader = shader;
        _wornMainSource = source;
        if (landed && _samplerAsks.Count > 0)
            WearSamplerVariants();
    }

    private void ChainNextSource(ShaderMaterial owner, ShaderMaterial pass, string source, Shader shader, bool landed, bool mayHold)
    {
        if (mayHold && WaitsFor(source, ask: true))
        {
            long since = _heldNext is { } held && held.Source == source ? held.Since : System.Environment.TickCount64;
            _heldNext = (owner, pass, shader, source, since);
            TextureStreaming.Holding(this);
            return;
        }
        _heldNext = null;
        pass.Shader = shader;
        owner.NextPass = pass;
        _wornNextSource = source;
        if (landed && _samplerAsks.Count > 0)
            WearSamplerVariants();
    }

    // a toon source about to be worn samples a picture under its floor. ask = look at it now, it comes back sharper first
    private bool WaitsFor(string source, bool ask)
    {
        if (_materialType != MaterialType.Poiyomi || !TextureStreaming.On || _streamBound.Count == 0)
            return false;
        var declared = Declared(source, out _);
        bool waits = false;
        foreach (var (property, picture) in _streamBound)
        {
            if (picture.Stream is not { Dead: false, BelowFloor: true } || (declared != null && !declared.Contains(property)))
                continue;
            waits = true;
            if (!ask)
                break;
            TextureStreaming.LookSoon(picture);
        }
        return waits;
    }

    // once a tick while held, true once nothing is held. a hold a newer source or material replaced goes without wearing
    internal bool ReleaseHolds(long now, bool all)
    {
        if (_heldMain is { } main)
        {
            if (_customSource != main.Source || !ReferenceEquals(_shaderMaterial, main.Material) || !GodotObject.IsInstanceValid(main.Material)
                || !GodotObject.IsInstanceValid(main.Shader))
                _heldMain = null;
            else if (all || now - main.Since >= HoldMs || !WaitsFor(main.Source, ask: false))
                WearMainSource(main.Material, main.Source, main.Shader, landed: true, mayHold: false);
        }
        if (_heldNext is { } next)
        {
            if (_nextPassSource != next.Source || !ReferenceEquals(_shaderMaterial, next.Owner) || !ReferenceEquals(_nextPassMaterial, next.Pass)
                || !GodotObject.IsInstanceValid(next.Owner) || !GodotObject.IsInstanceValid(next.Pass) || !GodotObject.IsInstanceValid(next.Shader))
                _heldNext = null;
            else if (all || now - next.Since >= HoldMs || !WaitsFor(next.Source, ask: false))
                ChainNextSource(next.Owner, next.Pass, next.Source, next.Shader, landed: true, mayHold: false);
        }
        return _heldMain == null && _heldNext == null;
    }

    private void DropHolds()
    {
        _heldMain = null;
        _heldNext = null;
    }
}
