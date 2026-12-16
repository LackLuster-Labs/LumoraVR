// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Input/Controllers/Haptic Pulse", Capability.UsersAffect, Description = "Vibrates a VR controller, or on a screen the game pad in use, at the given strength for a duration in seconds. Given right, a call someone set off buzzes only them, on their own machine. Given a target, it buzzes whichever hand has it, the hand holding it or the hand it sits in, on that person's machine.",
    Keywords = "vibrate, vibration, rumble, buzz, haptics, feedback")]
[FormerName("HolderPulse", Signature = "slot,float,float")]
public sealed class HapticPulse : ActionNode
{
    public const float MaxSeconds = 5f;

    [return: Port("pulsed")]
    public static bool Run(ScriptContext ctx, bool right = true, float strength = 0.5f, float seconds = 0.05f)
    {
        var side = right ? Chirality.Right : Chirality.Left;
        return ctx.CausedHere && Pulse(ctx, ScriptInput.Of(ctx), side, strength, seconds);
    }

    [return: Port("pulsed")]
    public static bool Run(ScriptContext ctx, Slot? target = null, float strength = 0.5f, float seconds = 0.05f)
    {
        var slot = target ?? ctx.Self;
        if (!ScriptReads.Reached(ctx, slot, "target"))
            return false;
        if ((slot.ActiveUser ?? PhysicsGrab.HolderOf(slot)) is not { IsDestroyed: false } holder)
            return false;
        if (ReferenceEquals(holder, ctx.World.LocalUser))
        {
            var side = SideHolding(holder.Root, slot);
            return side != Chirality.None && Pulse(ctx, ScriptUserActions.InputHere(ctx.World), side, strength, seconds);
        }
        if (!ScriptUserAsks.Away(ctx, holder))
            return false;
        return ScriptUserAsks.Send(ctx, holder, new ScriptUserAsks.Request(ScriptUserAskKind.HolderHaptic) { Target = slot, Amount = strength, Seconds = seconds });
    }

    internal static bool Pulse(ScriptContext ctx, InputInterface? input, Chirality side, float strength, float seconds)
    {
        string? refused = Buzz(input, side, strength, seconds);
        if (refused == null)
            return true;
        if (refused.Length > 0)
            ctx.Fail(refused);
        return false;
    }

    // null when buzzed, empty when there was nothing to do, else the reason it couldn't. the shared haptics path does
    // the buzz, so the settings strength holds and a pad player on a screen feels it too
    internal static string? Buzz(InputInterface? input, Chirality side, float strength, float seconds)
    {
        if (input == null)
            return "no controllers here";
        if (!float.IsFinite(strength) || !float.IsFinite(seconds))
            return "strength and seconds have to be finite numbers";
        float amplitude = System.Math.Clamp(strength, 0f, 1f);
        float duration = System.Math.Clamp(seconds, 0f, MaxSeconds);
        if (input.IsVRActive)
        {
            var controller = side switch
            {
                Chirality.Left => input.LeftController,
                Chirality.Right => input.RightController,
                _ => null,
            };
            if (controller == null || !controller.IsDeviceActive)
                return $"no {(side == Chirality.Left ? "left" : "right")} controller to pulse";
        }
        if (amplitude <= 0f || duration <= 0f)
            return string.Empty;
        if (Haptics.Pulse(input, side, amplitude, duration))
            return null;
        return input.IsVRActive || EngineSettings.HapticsStrength <= 0f ? string.Empty : "no VR controllers or game pad in use here";
    }

    // runs on the holder's machine. null when buzzed, else the reason
    internal static string? Buzz(World world, UserRoot root, Slot slot, float strength, float seconds)
    {
        var side = SideHolding(root, slot);
        return side == Chirality.None ? "not in a hand" : Buzz(ScriptUserActions.InputHere(world), side, strength, seconds);
    }

    private static Chirality SideHolding(UserRoot? root, Slot slot)
    {
        if (root == null || root.IsDestroyed || root.Slot == null)
            return Chirality.None;
        for (var current = slot; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, root.Slot))
                return Chirality.None;
            if (current.GetComponent<Grabbable>() is { Grabber: { Slot: { } grip } } && !ReferenceEquals(grip, current))
            {
                var held = HandAbove(root, grip);
                if (held != Chirality.None)
                    return held;
            }
            var side = HandAt(root, current);
            if (side != Chirality.None)
                return side;
        }
        return Chirality.None;
    }

    private static Chirality HandAbove(UserRoot root, Slot slot)
    {
        for (var current = slot; current != null && !ReferenceEquals(current, root.Slot); current = current.Parent)
        {
            var side = HandAt(root, current);
            if (side != Chirality.None)
                return side;
        }
        return Chirality.None;
    }

    private static Chirality HandAt(UserRoot root, Slot slot)
    {
        if (ReferenceEquals(slot, root.LeftHandSlot))
            return Chirality.Left;
        if (ReferenceEquals(slot, root.RightHandSlot))
            return Chirality.Right;
        if (slot.GetComponent<HandTool>() is { } tool && ReferenceEquals(slot.ActiveUserRoot, root))
            return tool.Side.Value;
        return Chirality.None;
    }
}
