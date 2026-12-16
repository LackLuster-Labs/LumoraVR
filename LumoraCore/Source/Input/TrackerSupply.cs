// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Input;

// what the vr runtime says about trackers it knows but isnt handing over, filled by the platform driver. a tracker
// with no role never shows up, a runtime without tracker roles shows none, and the calibration says which -xlinka
public static class TrackerSupply
{
    // null = not asked yet or no runtime to ask
    public static bool? Offered { get; set; }

    // trackers the runtime knows that have no role yet
    public static int WithoutRole { get; set; }

    // asks the runtime again, set by the platform driver
    public static Action? Refresh { get; set; }

    // tracker id to model like VIVE Tracker, never a serial
    private static volatile Dictionary<string, string> _models = new(StringComparer.Ordinal);

    public static long ModelsVersion { get; private set; }

    public static string ModelOf(string id) => _models.TryGetValue(id, out var model) ? model : string.Empty;

    public static void SetModels(Dictionary<string, string> models)
    {
        var old = _models;
        bool same = old.Count == models.Count;
        foreach (var (id, model) in models)
            same &= old.TryGetValue(id, out var was) && was == model;
        if (same)
            return;
        _models = models;
        ModelsVersion++;
    }
}
