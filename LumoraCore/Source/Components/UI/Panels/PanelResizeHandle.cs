// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the opposite corner stays put and it snaps near the standard size
[ComponentCategory("UI")]
public sealed class PanelResizeHandle : PointerElement
{
    public readonly SyncRef<PanelShell> Panel = new();
    public readonly Sync<float2> Minimum = new(new float2(850, 650));
    public readonly Sync<float2> Standard = new(new float2(1000, 1360));
    private const float SnapDistance = 20f;
    private const float MaximumSide = 3000f;
    private float2 _size;
    private float3 _point, _position, _scale;
    private floatQ _rotation;
    private float2? _pending;
    private readonly PanelResizeFrame _outline = new();
    private static readonly float2 Sides = new(1f, -1f);

    protected override void OnPress(in UIInteractionContext context)
    {
        var panel = Panel.Target;
        _outline.Clear();
        _pending = null;
        if (panel == null || panel.IsDestroyed || panel.Slot.GetComponent<PanelWorkspace>()?.PositionLocked.Value == true) return;
        _size = panel.Size.Value;
        _point = context.WorldPoint;
        _position = panel.Slot.GlobalPosition;
        _rotation = panel.Slot.GlobalRotation;
        _scale = panel.Slot.GlobalScale;
        if (System.Math.Abs(_scale.x) > 1e-6f && System.Math.Abs(_scale.y) > 1e-6f)
            _pending = _size;
    }

    private float2 SizeAt(in float3 point)
    {
        var delta = _rotation.Inverse * (point - _point);
        var wanted = _size + new float2(delta.x / _scale.x, -delta.y / _scale.y);
        if (!float.IsFinite(wanted.x) || !float.IsFinite(wanted.y)) return _pending ?? _size;
        if (System.Math.Abs(wanted.x - Standard.Value.x) < SnapDistance) wanted.x = Standard.Value.x;
        if (System.Math.Abs(wanted.y - Standard.Value.y) < SnapDistance) wanted.y = Standard.Value.y;
        return new float2(System.Math.Clamp(wanted.x, System.Math.Min(Minimum.Value.x, MaximumSide), MaximumSide),
            System.Math.Clamp(wanted.y, System.Math.Min(Minimum.Value.y, MaximumSide), MaximumSide));
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        var panel = Panel.Target;
        if (!_pending.HasValue || panel == null || panel.IsDestroyed
            || panel.Slot.GetComponent<PanelWorkspace>()?.PositionLocked.Value == true) return;
        var wanted = SizeAt(context.WorldPoint);
        if (_pending.Value == wanted) return;
        _pending = wanted;
        _outline.Show(panel.Slot, _size, wanted, Sides);
    }

    public override void OnDisabled()
    {
        _pending = null;
        _outline.Clear();
        base.OnDisabled();
    }

    public override void OnDestroy()
    {
        _outline.Clear();
        base.OnDestroy();
    }

    protected override void OnRelease(in UIInteractionContext context)
    {
        _outline.Clear();
        if (!_pending.HasValue) return;
        var wanted = SizeAt(context.WorldPoint);
        _pending = null;
        if (Panel.Target is not { IsDestroyed: false } panel || panel.Size.Value != _size
            || panel.Slot.GetComponent<PanelWorkspace>()?.PositionLocked.Value == true
            || !panel.Size.IsWriteAllowedQuietly() || !panel.Slot.LocalPosition.IsWriteAllowedQuietly())
            return;
        if (wanted == panel.Size.Value)
            return;
        panel.Size.Value = wanted;
        if (panel.Size.Value != wanted) return;
        // pivot is the centre so growth splits both sides, shift by half to keep the top-left corner fixed
        var change = wanted - _size;
        panel.Slot.GlobalPosition = _position + _rotation * new float3(change.x * .5f * _scale.x, -change.y * .5f * _scale.y, 0);
    }
}
