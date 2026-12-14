// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

[ComponentCategory("Hidden")]
public class TranslateHandle : TransformHandle
{
    private float3 _axis;
    private float3 _lineOrigin;
    private float3 _startPosition;
    private float _startParam;
    private bool _valid;

    protected override Localization.LocaleText DragDescription => UndoLocale.Move;

    protected override bool PosesTarget => true;

    protected override void BeginDrag(Slot target, float3 rayOrigin, float3 rayDirection)
    {
        ReadDragRay(ref rayOrigin, ref rayDirection);
        _axis = DragAxis;
        _lineOrigin = DragCenter; // frozen at grab so the axis line doesnt chase the object it moves
        _startPosition = DragPoint(target.GlobalPosition);
        _startParam = ClosestLineParam(_lineOrigin, _axis, rayOrigin, rayDirection);
        _valid = !float.IsNaN(_startParam);
    }

    protected override void UpdateDrag(Slot target, float3 rayOrigin, float3 rayDirection)
    {
        ReadDragRay(ref rayOrigin, ref rayDirection);
        if (!_valid)
            return;
        float param = ClosestLineParam(_lineOrigin, _axis, rayOrigin, rayDirection);
        if (float.IsNaN(param))
            return; // beam swung parallel to the axis this frame, hold position
        MoveTarget(target, _startPosition + _axis * (param - _startParam));
    }
}
