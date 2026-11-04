// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// keeper sim findings for view-only users, 4 Hz during contact. only the wearer applies them, Pickups clamp to cells
// Payload x = person allocation byte 8 | body node 8 | substance 4 | proposal kind 4
// y = uL for a bake, contact bits for a contact, stuck strength x 65535 for a limb
// z = the cell's ledger index for a bake, limb index for a limb
// w = tint RGBA8 for a bake -xlinka
public sealed class FluidCoatProposals
{
    public const int KindBake = 0;
    public const int KindContact = 1;
    public const int KindLimb = 2;

    private readonly List<FluidReportEntry> _pending = new();

    public int Proposed { get; private set; }

    public static int4 Bake(User person, FluidSystem system, BodyNode part, double litres, int substance, int cellIndex, uint tint)
        => new(Header(person, part, substance, KindBake), (int)Math.Clamp(Math.Round(litres * 1e6), 0, int.MaxValue), cellIndex, unchecked((int)tint));

    public static int4 Contact(User person, int bits) => new(Header(person, BodyNode.NONE, 0, KindContact), bits, 0, 0);

    public static int4 Limb(User person, int limb, float stuck)
        => new(Header(person, BodyNode.NONE, 0, KindLimb), (int)Math.Clamp(MathF.Round(stuck * 65535f), 0, 65535), limb, 0);

    private static int Header(User person, BodyNode part, int substance, int kind)
        => person.AllocationID.Value | (((int)part & 255) << 8) | ((substance & 15) << 16) | ((kind & 15) << 20);

    public static byte PersonOf(int4 payload) => (byte)(payload.x & 255);

    public static BodyNode PartOf(int4 payload) => (BodyNode)((payload.x >> 8) & 255);

    public static int SubstanceOf(int4 payload) => (payload.x >> 16) & 15;

    public static int KindOf(int4 payload) => (payload.x >> 20) & 15;

    public static double LitresOf(int4 payload) => payload.y * 1e-6;

    public void Add(User person, FluidSystem system, int4 payload)
    {
        if (person == null || system == null)
            return;
        var record = FluidProvenance.Of(person);
        if (record == null || FluidKeeperElection.TierOf(record.Gpu.Value) != FluidGpuTier.None)
            return;
        _pending.Add(new FluidReportEntry(system.ReferenceID.RawValue, FluidReportKind.CoatProposal, 0, 0, payload));
        Proposed++;
    }

    // into the keeper's next report
    public void Drain(List<FluidReportEntry> output)
    {
        output.AddRange(_pending);
        _pending.Clear();
    }

    public static void For(User me, User sender, World world, IReadOnlyList<FluidReportEntry> entries, List<(FluidSystem System, int4 Payload)> output)
    {
        if (me == null || sender == null)
            return;
        foreach (var e in entries)
        {
            if (e.Kind != FluidReportKind.CoatProposal || PersonOf(e.Payload) != me.AllocationID.Value)
                continue;
            if (world.ReferenceController.GetObjectOrNull(new RefID(e.System)) is not FluidSystem system)
                continue;
            if (!ReferenceEquals(system.Keeper.Target, sender))
                continue;
            output.Add((system, e.Payload));
        }
    }
}
