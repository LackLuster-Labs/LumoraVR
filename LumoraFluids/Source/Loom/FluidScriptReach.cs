// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Scripting;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Fluids;

public static class FluidScriptReach
{
    public const int WarnSphereReadsPerFrame = 256;
    public const float WarnLitresPerSecond = 50f;

    // per script [frame the reads were counted in, read count, start of the emit second, litres emitted in it]
    private static readonly ConditionalWeakTable<ScriptContext, double[]> _counts = new();
    private static readonly ConditionalWeakTable<World, List<FluidSystem>> _systems = new();
    private static readonly ConditionalWeakTable<World, StrongBox<ulong>> _systemsFrame = new();

    public static bool Visible(ScriptContext ctx, Slot? slot)
        => slot != null && !slot.IsDestroyed && ReferenceEquals(slot.World, ctx.World)
            && (!slot.IsLocalElement || (ctx.Self != null && slot.IsDescendantOf(ctx.Self)));

    public static bool Visible(ScriptContext ctx, User? user)
        => user != null && !user.IsDestroyed && ReferenceEquals(user.World, ctx.World);

    public static bool Reached(ScriptContext ctx, [NotNullWhen(true)] Slot? slot, string what = "slot")
    {
        if (Visible(ctx, slot))
            return true;
        ctx.Fail(slot == null ? $"no {what}"
            : slot.IsDestroyed ? $"the {what} is gone"
            : !ReferenceEquals(slot.World, ctx.World) ? $"the {what} is in another world"
            : $"{Named(slot)} is only on one machine");
        return false;
    }

    public static bool Reached(ScriptContext ctx, [NotNullWhen(true)] User? user, string what = "user")
    {
        if (Visible(ctx, user))
            return true;
        ctx.Fail(user == null ? $"no {what}" : user.IsDestroyed ? $"the {what} has left" : $"the {what} is in another world");
        return false;
    }

    public static string Named(Slot slot) => string.IsNullOrEmpty(slot.Name.Value) ? "a slot with no name" : $"'{slot.Name.Value}'";

    public static string Named(User user) => string.IsNullOrEmpty(user.UserName.Value) ? "a user with no name" : $"'{user.UserName.Value}'";

    public static FluidSystem? System(ScriptContext ctx, Slot? slot, bool fail)
    {
        if (fail ? !Reached(ctx, slot, "fluid system") : !Visible(ctx, slot))
            return null;
        var system = slot!.GetComponent<FluidSystem>();
        if (system is { IsDestroyed: false })
            return system;
        if (fail)
            ctx.Fail($"{Named(slot)} holds no fluid system");
        return null;
    }

    public static IReadOnlyList<FluidSystem> Systems(ScriptContext ctx)
    {
        var world = ctx.World;
        var list = _systems.GetValue(world, static _ => new List<FluidSystem>());
        var walked = _systemsFrame.GetValue(world, static _ => new StrongBox<ulong>(ulong.MaxValue));
        ulong frame = world.Time.UpdateIndex;
        if (walked.Value != frame)
        {
            walked.Value = frame;
            list.Clear();
            var root = world.RootSlot;
            if (root != null)
            {
                foreach (var system in root.GetComponentsInChildren<FluidSystem>())
                {
                    if (!system.IsDestroyed && !system.Slot.IsLocalElement)
                        list.Add(system);
                }
            }
        }
        return list;
    }

    public static bool IsMachineUser(ScriptContext ctx, User? user)
        => user is { IsDestroyed: false } && ReferenceEquals(user, ctx.World.LocalUser);

    // uses the replicated root reference, valid on every machine
    public static UserRoot? RootOf(User? user)
    {
        if (user == null || user.IsDestroyed)
            return null;
        var root = user.Root ?? user.UserRootRef.Target;
        return root is { IsDestroyed: false } ? root : null;
    }

    // trusted FluidPerson means on the user's root, minted by the user's machine, every array at fixed length, oldest
    // if several. anything else counts as forged and reads as nothing
    public static FluidPerson? PersonOf(User? user) => user == null || user.IsDestroyed ? null : FluidProvenance.Of(user);

    // RefID packed into two lanes, low half first
    public static ulong PackedId(int low, int high) => FluidRings.Join(low, high);

    public static User? UserById(World world, ulong id)
        => id == 0 ? null : world.ReferenceController.GetObjectOrNull(new RefID(id)) as User is { IsDestroyed: false } user ? user : null;

    // RGBA8, red in the low byte
    public static colorHDR Rgba8(int packed)
    {
        uint value = (uint)packed;
        return new colorHDR((value & 0xFF) / 255f, ((value >> 8) & 0xFF) / 255f, ((value >> 16) & 0xFF) / 255f, ((value >> 24) & 0xFF) / 255f);
    }

    // WARNINGS
    // past these a script gets warned, never stopped

    public static void CountSphereRead(ScriptContext ctx)
    {
        var counts = Counted(ctx);
        double frame = ctx.World.Time.UpdateIndex;
        if (counts[0] != frame)
        {
            counts[0] = frame;
            counts[1] = 0;
        }
        if (++counts[1] == WarnSphereReadsPerFrame + 1)
            ctx.Warn(ScriptWarning.Rays, $"Fluid In Sphere: more than {WarnSphereReadsPerFrame} fluid reads in one frame");
    }

    public static void CountEmit(ScriptContext ctx, float litres)
    {
        var counts = Counted(ctx);
        double now = ctx.Now;
        if (now - counts[2] >= 1.0)
        {
            counts[2] = now;
            counts[3] = 0;
        }
        double before = counts[3];
        counts[3] += litres;
        if (before <= WarnLitresPerSecond && counts[3] > WarnLitresPerSecond)
            ctx.Warn(ScriptWarning.SyncedValues, $"Emit Fluid: more than {WarnLitresPerSecond:0} litres in one second");
    }

    private static double[] Counted(ScriptContext ctx)
        => _counts.GetValue(ctx, static _ => new[] { -1.0, 0.0, double.NegativeInfinity, 0.0 });

    // ROUTES
    // how an action reaches the fluid

    // host keeps the command ring, so a script on the host has the world's fluid space write the command
    // the ring is sim input like a body pose, written under the system's own bypass, not as the script
    public static bool OnHost(ScriptContext ctx) => ctx.World.IsAuthority;

    // point is world space, the ring carries it in the system's space
    public static bool Command(FluidSystem system, FluidCommandKind kind, float3 point, float radius, float litres, int origin = FluidCommand.AnyOrigin)
    {
        var space = FluidSpace.Ensure(system.World);
        if (space == null || system.Slot == null)
            return false;
        space.Command(system, kind, litres, system.Slot.GlobalPointToLocal(point), radius, origin);
        return true;
    }

    public static bool Ask(ScriptContext ctx, in FluidRequest request)
    {
        var person = FluidTool.OwnPerson(ctx.World, attach: true);
        if (person == null || !FluidTool.Ask(person, request))
        {
            ctx.Fail("the request could not be sent");
            return false;
        }
        return true;
    }

    public static int SubstanceIndex(FluidSystem system, Slot? substance)
    {
        if (substance == null)
            return 0;
        var wanted = substance.GetComponent<FluidSubstance>();
        for (int i = 0; i < system.Substances.Count; i++)
        {
            if (ReferenceEquals(system.Substances[i], wanted))
                return i;
        }
        return 0;
    }

    public static bool Finite(float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}
