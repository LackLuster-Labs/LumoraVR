// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

public static class LaserCarry
{
    // full stick = one turn a second
    public const float TwistRate = MathF.PI * 2f;

    // a second trigger press inside this toggles upright/free, a load with its own press gets used instead
    public const double DoublePressWindow = 0.5;

    // radians. a straighten lands within float noise of zero, a degree clears that and still looks level
    public const float StraightTolerance = MathF.PI / 180f;

    private const float StraightenSeconds = 0.25f;

    // laser carry in VR owns the stick, turn walk fly and hop read it a set below, centred while this is held
    // request every frame, the hold lapses one pass after the last. click optional, scale modifier, jump sits on it
    public static void HoldStick(InteractionActions hand, bool click = false)
    {
        var map = Engine.Current?.InputInterface?.Actions;
        if (map == null)
            return;
        map.HoldControl(hand.Set, ControlRef.VR(hand.Side, InputControlCatalog.VRStick));
        if (click)
            map.HoldControl(hand.Set, ControlRef.VR(hand.Side, InputControlCatalog.VRStickPress));
    }

    // carry hold, stays on past the drop until the stick is back in the deadzone on both axes, so a stick still
    // pushed at release doesn't turn or walk
    // held is the caller's latch
    public static void HoldStickWhile(InteractionActions? hand, bool carrying, ref bool held, bool click = false)
    {
        if (hand == null)
        {
            held = false;
            return;
        }
        if (carrying)
            held = true;
        else if (held && hand.HoldAxis.Value == float2.Zero)
            held = false;
        if (held)
            HoldStick(hand, click);
    }

    public static void ApplyVrAxis(InteractionActions hand, float delta, bool canScale, ref float distance, ref float twist, out float scaleStep)
    {
        scaleStep = 0f;
        var axis = hand.HoldAxis.Value;
        // stronger axis only, a slanted push moves the load and doesnt spin it. minus so stick right turns its
        // forward right -xlinka
        if (MathF.Abs(axis.x) > MathF.Abs(axis.y))
        {
            twist -= axis.x * TwistRate * delta;
            return;
        }
        float slide = axis.y;
        if (hand.HoldModifier.Held && slide != 0f && canScale)
            scaleStep = slide * delta;
        else if (slide != 0f)
            distance += slide * MathF.Max(1f, distance) * 4f * delta;
    }

    // desktop, a wheel notch moves the load a fraction of its distance, with the modifier it resizes
    public static void ApplyWheel(InteractionActions hand, float scrollStep, float resizeStep, bool canScale, ref float distance, out float scaleStep)
    {
        scaleStep = 0f;
        float scroll = hand.HoldScroll.Value;
        if (scroll == 0f)
            return;
        if (hand.HoldModifier.Held && canScale)
            scaleStep = scroll * resizeStep;
        else
            distance += scroll * MathF.Max(0.05f, distance * scrollStep);
    }

    public static float ScaleFactor(float scaleStep) => MathF.Max(0.05f, 1f + scaleStep);

    public static floatQ UprightRotation(HandTool.BeamRotationMode mode, float3 rootUp, float3 headPosition, float3 holderPosition,
        float3 beam, float3 rightAxis, float3 fallbackForward, float angle)
    {
        rootUp = Unit(rootUp, float3.Up);
        // equal shares, a load far out must not outvote the aim -xlinka
        float3 toHolder = Unit(FlattenInRoot(rootUp, holderPosition - headPosition), float3.Zero);
        float3 tip = Unit(FlattenInRoot(rootUp, beam), float3.Zero);
        float3 forward = toHolder + tip;
        if (forward.LengthSquared <= 1e-8f)
            forward = tip.LengthSquared > 1e-8f ? tip : fallbackForward;
        return TurnedFacing(mode, forward, rootUp, rightAxis, angle);
    }

    // rotate the facing by angle about the modes axis, side axis, users up or the facing itself
    public static floatQ TurnedFacing(HandTool.BeamRotationMode mode, float3 forward, float3 rootUp, float3 rightAxis, float angle)
    {
        forward = Unit(forward, float3.Backward);
        rootUp = Unit(rootUp, float3.Up);
        rightAxis = Unit(rightAxis, float3.Right);
        switch (mode)
        {
            case HandTool.BeamRotationMode.AxisX:
                forward = (floatQ.AxisAngle(rightAxis, angle) * forward).Normalized;
                break;
            case HandTool.BeamRotationMode.AxisY:
                forward = (floatQ.AxisAngle(rootUp, angle) * forward).Normalized;
                break;
            case HandTool.BeamRotationMode.AxisZ:
                rootUp = (floatQ.AxisAngle(forward, angle) * rootUp).Normalized;
                break;
        }
        return FacingRotation(forward, rootUp);
    }

    public static bool TryFaceRotation(float3 headPosition, float3 viewForward, float3 rootUp, float3 panelPosition, out floatQ rotation)
    {
        rotation = floatQ.Identity;
        rootUp = Unit(rootUp, float3.Up);
        float3 face = FlattenInRoot(rootUp, headPosition - panelPosition);
        if (face.Length <= 0.0001f)
            face = -FlattenInRoot(rootUp, viewForward);
        if (face.Length <= 0.0001f)
            return false;
        rotation = FacingRotation(face.Normalized, rootUp);
        return true;
    }

    // manipulate held on a screen, the scale modifier (stick click) in a headset. the press is about how the load sits
    // then, it straightens and never fires what the load is, or a camera snaps and a card spawns instead of coming
    // upright -xlinka
    public static bool TurnsHeld(InputInterface? input, Chirality side)
    {
        if (input == null || side == Chirality.None || input.Actions?.Interaction(side) is not { } hand)
            return false;
        return input.IsVRActive ? hand.HoldModifier.Held : hand.HoldFreeze.Held;
    }

    // a closing hand runs the index past half on every grab so a headset aligns on the pulls click, a pinch has no click -xlinka
    public static bool AlignWaitsForClick(InputInterface? input, Chirality side)
    {
        if (input?.IsVRActive != true)
            return false;
        var controller = side == Chirality.Left ? input.LeftController : input.RightController;
        return controller is { TriggerIsPinch: false, TriggerPressed: true };
    }

    public sealed class Straightener
    {
        private readonly List<(Slot Slot, floatQ From, floatQ To, float Time)> _items = new();
        // where the last straighten left each load on its holder. in free the load tips with the wrist and would
        // never read straight again by its tilt alone -xlinka
        private readonly List<(Slot Slot, Slot? Holder, floatQ Straight)> _settled = new();

        public void Begin(Slot slot, float3 referenceGlobal)
        {
            _items.RemoveAll(item => ReferenceEquals(item.Slot, slot));
            if (TryStraightened(slot, referenceGlobal, out var straight))
            {
                _items.Add((slot, slot.LocalRotation.Value, straight, 0f));
                Remember(slot, straight);
            }
        }

        // remembers a load straightened in one step, like a panel faced on a screen
        public void Settled(Slot slot) => Remember(slot, slot.LocalRotation.Value);

        // true while a straighten is still easing it up, or when it hasn't been turned on its holder since
        public bool Keeps(Slot slot)
        {
            foreach (var item in _items)
                if (ReferenceEquals(item.Slot, slot))
                    return true;
            foreach (var item in _settled)
                if (ReferenceEquals(item.Slot, slot))
                    return ReferenceEquals(slot.Parent, item.Holder) && AngleBetween(slot.LocalRotation.Value, item.Straight) <= StraightTolerance;
            return false;
        }

        private void Remember(Slot slot, floatQ straight)
        {
            _settled.RemoveAll(item => ReferenceEquals(item.Slot, slot));
            _settled.Add((slot, slot.Parent, straight));
        }

        public void Step(Slot? holder, float delta)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                var item = _items[i];
                if (item.Slot.IsRemoved || !ReferenceEquals(item.Slot.Parent, holder))
                {
                    _items.RemoveAt(i);
                    continue;
                }
                item.Time = MathF.Min(1f, item.Time + delta / StraightenSeconds);
                item.Slot.LocalRotation.Value = floatQ.Slerp(item.From, item.To, MathF.Sin(item.Time * MathF.PI * 0.5f)).Normalized;
                if (item.Time >= 1f)
                    _items.RemoveAt(i);
                else
                    _items[i] = item;
            }
        }

        public void Clear()
        {
            _items.Clear();
            _settled.Clear();
        }
    }

    // radians a straighten would take out, the angle from up to the load's nearest axis. ownUp measures a screen panel
    // on its own up since that align stands it upright, so one lying flat counts as crooked
    public static float Tilt(Slot slot, float3 rootUp, bool ownUp = false)
    {
        if (rootUp.Length <= 0.0001f)
            return 0f;
        float3 up = slot.GlobalRotation.Inverse * rootUp.Normalized;
        if (up.Length <= 0.0001f)
            return 0f;
        up = up.Normalized;
        float3 axis = ownUp ? float3.Up : ClosestLocalAxis(up);
        return MathF.Atan2(float3.Cross(axis, up).Length, float3.Dot(axis, up));
    }

    // radians
    public static float AngleBetween(floatQ a, floatQ b)
    {
        floatQ delta = (a.Inverse * b).Normalized;
        float sine = MathF.Sqrt(delta.x * delta.x + delta.y * delta.y + delta.z * delta.z);
        return 2f * MathF.Atan2(sine, MathF.Abs(delta.w));
    }

    // snaps the local axis nearest the direction onto it. done in the parent's frame (the holder when in a hand) so
    // the holder's turn never enters the delta
    private static bool TryStraightened(Slot slot, float3 referenceGlobal, out floatQ rotation)
    {
        rotation = slot.LocalRotation.Value;
        if (referenceGlobal.Length <= 0.0001f)
            return false;
        referenceGlobal = referenceGlobal.Normalized;

        float3 referenceInTarget = slot.GlobalRotation.Inverse * referenceGlobal;
        if (referenceInTarget.Length <= 0.0001f)
            return false;
        float3 localAxis = ClosestLocalAxis(referenceInTarget.Normalized);

        var parent = slot.Parent;
        float3 selectedParent = slot.LocalRotation.Value * localAxis;
        float3 referenceParent = parent != null ? parent.GlobalRotation.Inverse * referenceGlobal : referenceGlobal;
        floatQ delta = RotationFromTo(selectedParent, referenceParent);
        rotation = delta * slot.LocalRotation.Value;
        return true;
    }

    // controller roll about the beam, root frame, radians. only read as a delta from the grab value, so zero can sit
    // anywhere as long as it's stable
    public static float TwistAngle(float3 rootUp, float3 beam, float3 tipUp)
    {
        if (beam.LengthSquared <= 1e-8f)
            return 0f;
        rootUp = Unit(rootUp, float3.Up);
        float3 side = float3.Cross(rootUp, beam);
        if (side.LengthSquared <= 1e-8f)
            return 0f;
        side = side.Normalized;
        float3 levelUp = float3.Cross(beam.Normalized, side);
        return MathF.Atan2(float3.Dot(tipUp, side), float3.Dot(tipUp, levelUp));
    }

    public static float DeltaAngle(float from, float to)
    {
        float delta = to - from;
        while (delta > MathF.PI) delta -= 2f * MathF.PI;
        while (delta < -MathF.PI) delta += 2f * MathF.PI;
        return delta;
    }

    // floatQ.LookRotation builds from matrix rows and returns the bloody inverse facing. inverted, local +Z is along forward
    public static floatQ FacingRotation(float3 forward, float3 up) => floatQ.LookRotation(forward, up).Inverse;

    // strips the user's up out so the user's own tilt stays out of the aim
    public static float3 FlattenInRoot(float3 rootUp, float3 direction)
    {
        rootUp = Unit(rootUp, float3.Up);
        return direction - rootUp * float3.Dot(direction, rootUp);
    }

    public static float3 ProjectOnPlane(float3 vector, float3 normal)
    {
        if (normal.Length <= 0.0001f)
            return vector;
        normal = normal.Normalized;
        return vector - normal * float3.Dot(vector, normal);
    }

    public static float3 ClosestLocalAxis(float3 direction)
    {
        float3 best = float3.Up;
        float bestDot = float3.Dot(best, direction);
        TestAxis(float3.Down, direction, ref best, ref bestDot);
        TestAxis(float3.Right, direction, ref best, ref bestDot);
        TestAxis(float3.Left, direction, ref best, ref bestDot);
        TestAxis(float3.Forward, direction, ref best, ref bestDot);
        TestAxis(float3.Backward, direction, ref best, ref bestDot);
        return best;
    }

    private static void TestAxis(float3 axis, float3 direction, ref float3 best, ref float bestDot)
    {
        float dot = float3.Dot(axis, direction);
        if (dot > bestDot)
        {
            bestDot = dot;
            best = axis;
        }
    }

    public static floatQ RotationFromTo(float3 from, float3 to)
    {
        if (from.Length <= 0.0001f || to.Length <= 0.0001f)
            return floatQ.Identity;

        from = from.Normalized;
        to = to.Normalized;
        float dot = float3.Dot(from, to);
        float3 rotationAxis = float3.Cross(from, to);
        float sine = rotationAxis.Length;
        // atan2 and a tiny cutoff, acos near 1 loses the last fraction of a degree and a straightened load stays that crooked
        if (sine <= 1e-6f && dot > 0f)
            return floatQ.Identity;

        if (sine <= 1e-6f)
        {
            float3 fallback = MathF.Abs(float3.Dot(from, float3.Up)) > 0.9f ? float3.Right : float3.Up;
            float3 axis = float3.Cross(from, fallback);
            return axis.Length <= 0.0001f ? floatQ.Identity : floatQ.AxisAngle(axis.Normalized, MathF.PI);
        }

        return floatQ.AxisAngle(rotationAxis / sine, MathF.Atan2(sine, dot));
    }

    private static float3 Unit(float3 vector, float3 fallback)
        => vector.LengthSquared > 1e-8f ? vector.Normalized : fallback;
}
