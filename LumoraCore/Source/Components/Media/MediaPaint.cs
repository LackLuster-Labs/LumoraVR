// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// fades a group by its colours, a canvas has no opacity of its own
internal sealed class MediaPaint
{
    private readonly Dictionary<Sync<color>, color> _inks = new();
    private readonly List<Sync<color>> _gone = new();

    public float Shown { get; private set; } = 1f;

    public void Ink(Sync<color> field, in color ink)
    {
        _inks[field] = ink;
        Write(field, ink);
    }

    public void Fade(float shown)
    {
        if (shown == Shown)
            return;
        Shown = shown;
        foreach (var (field, ink) in _inks)
        {
            if (field.IsDestroyed)
                _gone.Add(field);
            else
                Write(field, ink);
        }
        foreach (var field in _gone)
            _inks.Remove(field);
        _gone.Clear();
    }

    private void Write(Sync<color> field, in color ink)
    {
        var value = ink.WithAlpha(ink.a * Shown);
        if (!field.Value.Equals(value))
            field.Value = value;
    }
}
