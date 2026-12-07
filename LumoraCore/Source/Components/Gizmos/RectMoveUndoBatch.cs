// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// one gizmo drag of a canvas element, both offsets back and forth as one step
public sealed class RectMoveUndoBatch : IUndoBatch
{
    private readonly RectTransform _rect;
    private readonly float2 _beforeMin, _beforeMax, _afterMin, _afterMax;
    private readonly LocaleText _description;

    public RectMoveUndoBatch(RectTransform rect, float2 beforeMin, float2 beforeMax, LocaleText description)
    {
        _rect = rect;
        _beforeMin = beforeMin;
        _beforeMax = beforeMax;
        _afterMin = rect.OffsetMin.Value;
        _afterMax = rect.OffsetMax.Value;
        _description = description;
    }

    public bool Moved => _beforeMin != _afterMin || _beforeMax != _afterMax;

    public string Description => _description.Resolve();

    public LocaleText LocalizedDescription => _description;

    public bool Undo() => Put(_beforeMin, _beforeMax);

    public bool Redo() => Put(_afterMin, _afterMax);

    private bool Put(float2 min, float2 max)
    {
        if (_rect.IsDestroyed)
            return false;
        _rect.OffsetMin.Value = min;
        _rect.OffsetMax.Value = max;
        return true;
    }

    public void OnEvicted()
    {
    }
}
