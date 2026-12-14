// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Assets;
using System.Collections.Generic;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// log line names the dependency still out. silence on a checkered surface = material ready, re-drive never came -xlinka
internal sealed class LoadingSkinWatch
{
    // long enough that a big texture on a cold cache never trips it
    private const ulong StuckAfterMs = 10_000;

    private Dictionary<int, ulong>? _since;
    private HashSet<int>? _reported;

    public void Clear(int surface, string? owner = null)
    {
        if (_since != null && _since.Remove(surface, out ulong since))
            LumoraLogger.Debug($"Loading skin off: '{owner}' surface {surface} after {(Time.GetTicksMsec() - since)}ms");
    }

    public void Note(int surface, IAssetProvider? provider, string? owner)
    {
        _since ??= new Dictionary<int, ulong>();
        ulong now = Time.GetTicksMsec();

        if (!_since.TryGetValue(surface, out ulong since))
        {
            _since[surface] = now;
            return;
        }

        if (now - since < StuckAfterMs)
            return;

        // a shader queued behind others is slow, not stuck, and a failed build stops counting as arriving -xlinka
        if (provider is MaterialProvider { Asset.ShaderStillArriving: true })
            return;

        _reported ??= new HashSet<int>();
        if (!_reported.Add(surface))
            return;

        string detail = provider is MaterialProvider material
            ? material.DescribePendingDependency()
            : "no material provider on this surface";

        // a slow world has hundreds of these, log once
        LumoraLogger.LogOnce("Loading skin stuck",
            $"Loading skin stuck: '{owner}' surface {surface} has been on the placeholder for " +
            $"{(now - since) / 1000}s - {detail}");
    }
}
