// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// magnet socket outranks going home. glide frames use silent setters, only the final pose replicates
// no destination write up front, a delta carries the value at flush time so the bloody rewind would ship -xlinka
[ComponentCategory("Interaction/Grabbables")]
public class GrabTransformReset : GrabEventBehaviour, ICustomInspectorUI
{
    // empty leaves the parent alone
    public readonly SyncRef<Slot> OriginParent;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> OriginPosition;

    public readonly Sync<floatQ> OriginRotation;

    public readonly Sync<float3> OriginScale;

    // 0 snaps.
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SmoothTime;

    public readonly Sync<bool> ResetPosition;

    public readonly Sync<bool> ResetRotation;

    public readonly Sync<bool> ResetScale;

    public readonly Sync<bool> CaptureOnStart;

    private bool _captured;
    private bool _gliding;
    private float _elapsed;
    private Slot? _glideParent;
    private float3 _startPosition;
    private floatQ _startRotation;
    private float3 _startScale;

    public GrabTransformReset()
    {
        OriginParent = new SyncRef<Slot>(this);
        OriginPosition = new Sync<float3>(this, float3.Zero);
        OriginRotation = new Sync<floatQ>(this, floatQ.Identity);
        OriginScale = new Sync<float3>(this, float3.One);
        SmoothTime = new Sync<float>(this, 0.25f);
        ResetPosition = new Sync<bool>(this, true);
        ResetRotation = new Sync<bool>(this, true);
        ResetScale = new Sync<bool>(this, false);
        CaptureOnStart = new Sync<bool>(this, true);
    }

    public Slot? MovedSlot => Carrier?.Slot ?? Slot;

    // true while the glide plays on this machine
    public bool IsGliding => _gliding;

    public override void OnStart()
    {
        base.OnStart();
        if (CaptureOnStart.Value && !_captured)
            Capture();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        FinishInterruptedGlide();
    }

    public override void OnDestroy()
    {
        FinishInterruptedGlide();
        base.OnDestroy();
    }

    [SyncMethod]
    public void Capture()
    {
        var slot = MovedSlot;
        if (slot == null || slot.IsDestroyed)
            return;

        // capturing mid-carry records the holder slot as home, and that slot is gone the moment the user lets go
        if (Carrier?.IsGrabbed == true)
            return;

        OriginParent.Target = slot.Parent!;
        OriginPosition.Value = slot.LocalPosition.Value;
        OriginRotation.Value = slot.LocalRotation.Value;
        OriginScale.Value = slot.LocalScale.Value;
        _captured = true;
    }

    protected override void OnReleased(Grabbable carrier)
    {
        // two-update wait like the other release handlers, receiver claims at once, socket one update later, going
        // home only if neither did
        RunInUpdates(2, ResolveReset);
    }

    protected override void OnBehaviourUpdate(float delta)
    {
        if (_gliding)
            StepGlide(delta);
    }

    private void ResolveReset()
    {
        if (IsDestroyed || !Enabled.Value)
            return;

        var slot = MovedSlot;
        if (slot == null || slot.IsDestroyed)
            return;
        if (Carrier?.IsGrabbed == true)
            return;
        if (MagnetHelper.IsSocketed(slot))
            return;

        var parent = OriginParent.Target;
        if (parent != null && !parent.IsDestroyed && !ReferenceEquals(slot.Parent, parent)
            && ReparentGuard.CanReparent(slot, parent))
        {
            slot.SetParent(parent, preserveGlobalTransform: true);
        }

        BeginGlide(slot);
    }

    private void BeginGlide(Slot slot)
    {
        _glideParent = slot.Parent;
        _startPosition = slot.LocalPosition.Value;
        _startRotation = slot.LocalRotation.Value;
        _startScale = slot.LocalScale.Value;

        float duration = SmoothTime.Value;
        if (duration <= 0f)
        {
            _gliding = false;
            WriteHomePose();
            return;
        }

        _elapsed = 0f;
        _gliding = true;
    }

    private void StepGlide(float delta)
    {
        var slot = MovedSlot;
        if (slot == null || slot.IsDestroyed || !ReferenceEquals(slot.Parent, _glideParent)
            || Carrier?.IsGrabbed == true)
        {
            _gliding = false;
            return;
        }

        _elapsed += delta;
        float duration = SmoothTime.Value;
        float t = duration <= 0f ? 1f : System.Math.Clamp(_elapsed / duration, 0f, 1f);
        if (t >= 1f)
        {
            _gliding = false;
            WriteHomePose();
            return;
        }

        float eased = t * t * (3f - 2f * t);
        if (ResetPosition.Value)
            slot.LocalPosition.SetValueSilently(float3.Lerp(_startPosition, OriginPosition.Value, eased), change: true);
        if (ResetRotation.Value)
            slot.LocalRotation.SetValueSilently(floatQ.Slerp(_startRotation, OriginRotation.Value, eased), change: true);
        if (ResetScale.Value)
            slot.LocalScale.SetValueSilently(float3.Lerp(_startScale, OriginScale.Value, eased), change: true);
    }

    // early stop must still write the settled pose, its the only write that replicates or peers stay on the drop pose
    private void FinishInterruptedGlide()
    {
        if (!_gliding)
            return;
        _gliding = false;
        var slot = MovedSlot;
        if (slot != null && !slot.IsDestroyed && ReferenceEquals(slot.Parent, _glideParent))
            WriteHomePose();
    }

    private void WriteHomePose()
    {
        var slot = MovedSlot;
        if (slot == null || slot.IsDestroyed)
            return;
        if (ResetPosition.Value)
            slot.LocalPosition.Value = OriginPosition.Value;
        if (ResetRotation.Value)
            slot.LocalRotation.Value = OriginRotation.Value;
        if (ResetScale.Value)
            slot.LocalScale.Value = OriginScale.Value;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, GrabLocale.Home, OriginParent.Target?.SlotName.Value is { } home ? home : GrabLocale.SameParent);
        InspectorStats.AddRow(ui, GrabLocale.Captured, _captured ? GrabLocale.Yes : GrabLocale.NotYet);
        InspectorStats.AddRow(ui, GrabLocale.State, _gliding ? GrabLocale.GlidingHome : GrabLocale.Idle);
        var position = OriginPosition.Value;
        InspectorStats.AddRow(ui, GrabLocale.Origin, $"{position.x:0.##}, {position.y:0.##}, {position.z:0.##}");
    }
}
