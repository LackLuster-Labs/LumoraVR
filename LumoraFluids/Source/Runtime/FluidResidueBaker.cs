// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// wearer's machine only. FluidPerson carries amounts at 0.05 mL plus birth second, machines derive drying
// spot change rebases birth and amount so drying never runs twice
// water never bakes, FluidWetSample patches leave a WetFilmMl film capped at that -xlinka
public sealed class FluidResidueBaker
{
    // m, a bake within this many spacings of a spot on the same part joins it
    public const float MergeSpacings = 2f;
    // mL below which a spot is gone
    public const float GoneMl = 0.002f;
    // mL, the smallest footprint worth a release, whatever a published spot can show
    public const float MinPrintMl = FluidSpot.QuantumMl;
    // share of a sole spot one step leaves on the ground per unit of surface stickiness, rough guess
    public const float PrintShare = 0.3f;
    // s between drip entries from the whole coat
    public const double DripGap = 0.1;
    // mL, the most one drip carries, rough guess
    public const float DripMl = 0.5f;
    // m2 a spot spreads over before it drips, a 1.5 cm disc at a guess
    public const float SpotArea = 7.07e-4f;
    // wetness e-folds this many times faster than the coat dries, a guess, so a water coat looks dry in about 4 min
    public const float WetnessRate = 8f;
    public const double PublishGap = 0.5;
    public const double CrowdPublishGap = 1.0;
    public const double PickupGap = 0.25;
    public const double CleanSeconds = 1.0;
    // mL of film one wet patch holds when soaked, a 3.5 cm patch at about 80 um at a guess
    public const float WetFilmMl = 0.1f;
    // particle frames on a patch before it counts as soaked, and the fewest that count at all
    public const int WetSoakContacts = 8;
    public const int WetMinContacts = 2;
    // m, a patch this close to a film spot of the same substance tops that spot up
    public const float WetMerge = 0.035f;
    // a substance stickier than this coats through anchors, not as a film
    public const float WetMaxStickiness = 0.05f;
    // mL under which a top-up only refreshes the wetness
    public const float WetMinTopUp = 0.005f;

    private static readonly ConditionalWeakTable<World, FluidResidueBaker> ByWorld = new();

    private readonly World _world;
    private readonly bool[] _used = new bool[FluidPerson.SpotCount];
    private readonly float3[] _local = new float3[FluidPerson.SpotCount];
    private readonly float3[] _normal = new float3[FluidPerson.SpotCount];
    private readonly float[] _ml = new float[FluidPerson.SpotCount];
    private readonly double[] _born = new double[FluidPerson.SpotCount];
    // when the spot first formed, cure counts from here across every rebase
    private readonly double[] _firstFormed = new double[FluidPerson.SpotCount];
    private readonly float[] _wet = new float[FluidPerson.SpotCount];
    private readonly int[] _part = new int[FluidPerson.SpotCount];
    private readonly uint[] _tint = new uint[FluidPerson.SpotCount];
    private readonly int[] _touched = new int[FluidPerson.SpotCount];
    private readonly int[] _substance = new int[FluidPerson.SpotCount];
    private readonly double[] _nextDrip = new double[FluidPerson.SpotCount];
    private readonly RefID[] _systems = new RefID[FluidPerson.TouchedCount];
    private readonly Dictionary<(int touched, int substance, uint cell, int part), float> _pickups = new();
    private double _nextPublish;
    private double _nextPickup;
    private double _lastDrip = double.NegativeInfinity;
    private double _cleanUntil = double.NegativeInfinity;
    private bool _dirty;
    private int _seed;
    private HumanoidRig? _rig;
    private UserRoot? _rigRoot;
    private double _nextRig;

    public FluidResidueBaker(World world)
    {
        _world = world;
        ByWorld.AddOrUpdate(world, this);
    }

    private double Time => _world.SessionSeconds;

    public static FluidResidueBaker? Find(World? world) => world != null && ByWorld.TryGetValue(world, out var baker) ? baker : null;

    // set by the space, maps a frame substance index the way bake candidates carry it to its component and system
    public Func<int, FluidSubstance?>? FrameSubstance { get; set; }

    public FluidStickMode Mode { get; set; } = FluidStickMode.Sticky;

    // mL per part, FluidWorldRules.CoatLimit
    public float CoatLimitMl { get; set; } = 200f;

    // mL per part in Wet mode, FluidWorldRules.WetCap
    public float WetCapMl { get; set; } = 5f;

    public int CoatedPeople { get; set; }

    public readonly List<uint> PendingRemoves = new();

    public int Spots
    {
        get
        {
            int n = 0;
            foreach (bool u in _used)
                n += u ? 1 : 0;
            return n;
        }
    }

    public bool IsCleaning => Time < _cleanUntil;

    public static float DryTimeFor(float dryTime, FluidStickMode mode)
        => mode == FluidStickMode.Wet && dryTime > 0f ? dryTime * 0.1f : dryTime;

    // wetness at birth fading WetnessRate times faster than the spot dries
    // a coat that never dries never stops looking wet
    public static float WetnessAt(in FluidSpot spot, double sessionSeconds, float dryTime)
    {
        if (spot.IsEmpty)
            return 0f;
        if (!(dryTime > 0f))
            return spot.Wetness;
        return spot.Wetness * MathF.Exp(-(float)spot.AgeAt(sessionSeconds) * WetnessRate / dryTime);
    }

    public float MillilitresOf(int index) => index >= 0 && index < _used.Length && _used[index] ? Now(index) : 0f;

    public float WetnessOf(int index)
    {
        if (index < 0 || index >= _used.Length || !_used[index])
            return 0f;
        float dry = DryTime(index);
        double age = Time - _born[index];
        return dry > 0f ? _wet[index] * MathF.Exp(-(float)age * WetnessRate / dry) : _wet[index];
    }

    public int PartOf(int index) => index >= 0 && index < _part.Length && _used[index] ? _part[index] : -1;

    public float CoatMl()
    {
        float sum = 0f;
        for (int i = 0; i < _used.Length; i++)
        {
            if (_used[i])
                sum += Now(i);
        }
        return sum;
    }

    public float PartMl(int part)
    {
        float sum = 0f;
        for (int i = 0; i < _used.Length; i++)
        {
            if (_used[i] && _part[i] == part)
                sum += Now(i);
        }
        return sum;
    }

    // candidates arrive in part bone space
    public int Bake(ReadOnlySpan<FluidBakeCandidate> candidates, int localSlot)
    {
        if (Mode == FluidStickMode.Off || localSlot < 0)
            return 0;
        int baked = 0;
        double now = Time;
        foreach (var c in candidates)
        {
            int person = (int)(c.Owner >> 16);
            int part = (int)((c.Owner >> 8) & 0xFF);
            int frameSubstance = (int)(c.Owner & 0xFF);
            if (person != localSlot || part >= FluidBodyParts.Count || !(c.Volume > 0f) || !float.IsFinite(c.Volume))
                continue;
            float ml = c.Volume * 1e6f;
            float limit = Mode == FluidStickMode.Wet ? WetCapMl : CoatLimitMl;
            if (PartMl(part) + ml > limit)
                continue;
            var substance = FrameSubstance?.Invoke(frameSubstance);
            if (!TryTouched(substance, out int touched, out int index))
                continue;
            float spacing = substance != null ? MathF.Max(0.004f, substance.Spacing.Value) : 0.01f;
            if (!AddToSpot(part, c.Local, ml, c.Tint, touched, index, spacing * MergeSpacings, now))
                continue;
            PendingRemoves.Add(c.Id);
            var key = (touched, index, PickupCell(substance, part, c), part);
            _pickups.TryGetValue(key, out float sum);
            _pickups[key] = sum + ml;
            baked++;
        }
        return baked;
    }

    // fluid that ran over the wearer since the last read. a non-sticking substance leaves its film, topped up to what
    // a patch holds
    // returns the patches that changed the coat
    public int Wet(IReadOnlyList<FluidWetSample> samples, int localSlot)
    {
        if (Mode == FluidStickMode.Off || localSlot < 0)
            return 0;
        int changed = 0;
        foreach (var w in samples)
        {
            if (w.Person != localSlot)
                continue;
            if (WetPatch(FrameSubstance?.Invoke(w.FrameSubstance), w.Part, w.Local, w.Contacts))
                changed++;
        }
        return changed;
    }

    // one skin patch fluid ran over, the wearer's own read-back or the keeper's proposal on a view-only machine via
    // FluidCoatRelay
    // true if it changed the coat
    public bool WetPatch(FluidSubstance? substance, int part, float3 local, int contacts)
    {
        if (Mode == FluidStickMode.Off || part < 0 || part >= FluidBodyParts.Count || contacts < WetMinContacts)
            return false;
        if (!float.IsFinite(local.x + local.y + local.z))
            return false;
        if (substance != null && substance.Stickiness.Value > WetMaxStickiness)
            return false;
        if (!TryTouched(substance, out int touched, out int index))
            return false;
        double now = Time;
        float film = WetFilmMl * System.Math.Clamp(contacts / (float)WetSoakContacts, 0.25f, 1f);
        float limit = Mode == FluidStickMode.Wet ? WetCapMl : CoatLimitMl;
        int near = FilmNear(part, local, touched, index);
        float have = near >= 0 ? Now(near) : 0f;
        float add = MathF.Min(film - have, limit - PartMl(part));
        if (add < WetMinTopUp)
        {
            if (near >= 0 && _wet[near] < 0.99f)
            {
                Rebase(near, have, now);
                _wet[near] = 1f;
                return true;
            }
            return false;
        }
        if (near < 0 && Spots >= _used.Length)
            return false;
        uint tint = substance != null ? Rgba8(substance.Tint.Value) : 0xFFFFFFFFu;
        return AddToSpot(part, local, add, tint, touched, index, WetMerge, now);
    }

    // bake from the keeper's sim on this view-only wearer via FluidCoatRelay
    // coat goes where the keeper saw the goo, under this wearer's own stick mode and limits, and a Pickup claims it
    // from the cell like a local GPU bake
    // keeper removes the particles when it reads the Pickup. true if taken
    public bool ApplyCoat(FluidSubstance? substance, int part, float3 local, float ml, uint tint, uint cell)
    {
        if (Mode == FluidStickMode.Off || part < 0 || part >= FluidBodyParts.Count || !(ml > 0f) || !float.IsFinite(ml))
            return false;
        if (!float.IsFinite(local.x + local.y + local.z))
            return false;
        float limit = Mode == FluidStickMode.Wet ? WetCapMl : CoatLimitMl;
        if (PartMl(part) + ml > limit)
            return false;
        if (!TryTouched(substance, out int touched, out int index))
            return false;
        float spacing = substance != null ? MathF.Max(0.004f, substance.Spacing.Value) : 0.01f;
        if (!AddToSpot(part, local, ml, tint, touched, index, spacing * MergeSpacings, Time))
            return false;
        var key = (touched, index, cell, part);
        _pickups.TryGetValue(key, out float sum);
        _pickups[key] = sum + ml;
        return true;
    }

    // kernel's cell field is packed frame-space coords not a ledger index, so the cell comes from the bone spot
    // a system kept here already removed by id in PendingRemoves, Pickup names no cell or the litres come out twice.
    // easy to fuck up
    private uint PickupCell(FluidSubstance? substance, int part, in FluidBakeCandidate c)
    {
        var system = substance?.Slot?.GetComponentInParents<FluidSystem>();
        if (system == null)
            return c.Cell;
        var bone = Bone(part);
        int index = bone != null && !ReferenceEquals(system.Keeper.Target, _world.LocalUser)
            ? FluidCoatPlacement.LedgerCellAt(system, bone.LocalPointToGlobal(c.Local))
            : FluidRelease.NoCell;
        return unchecked((uint)index);
    }

    // nearest film spot of this substance to a patch on the part, within WetMerge, -1 if none
    private int FilmNear(int part, float3 local, int touched, int substance)
    {
        int best = -1;
        float bestDistance = WetMerge * WetMerge;
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i] || _part[i] != part || _touched[i] != touched || _substance[i] != substance)
                continue;
            float d = float3.DistanceSquared(_local[i], local);
            if (d <= bestDistance)
            {
                bestDistance = d;
                best = i;
            }
        }
        return best;
    }

    private static uint Rgba8(colorHDR c)
    {
        static uint B(float v) => (uint)System.Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        return B(c.r) | (B(c.g) << 8) | (B(c.b) << 16) | (B(c.a) << 24);
    }

    // cured spots don't transfer. returns the print in mL, 0 when too faint to show
    public float Footstep(int foot, float3 point, float surfaceStickiness = 1f)
    {
        if (Mode == FluidStickMode.Off || (foot != FluidBodyParts.LeftFoot && foot != FluidBodyParts.RightFoot))
            return 0f;
        int toes = foot == FluidBodyParts.LeftFoot ? FluidBodyParts.LeftToes : FluidBodyParts.RightToes;
        float share = System.Math.Clamp(PrintShare * surfaceStickiness, 0.2f, 0.4f);
        double now = Time;
        float print = 0f;
        for (int i = 0; i < _used.Length; i++)
        {
            if (_used[i] && (_part[i] == foot || _part[i] == toes) && FacesDown(i, 0.5f) && !Cured(i))
                print += Now(i) * share;
        }
        if (print < MinPrintMl)
            return 0f;
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i] || (_part[i] != foot && _part[i] != toes) || !FacesDown(i, 0.5f) || Cured(i))
                continue;
            float v = Now(i);
            Release(FluidReleaseKind.Footprint, point, float3.Zero, v * share, foot, i);
            Rebase(i, v - v * share, now);
        }
        return print;
    }

    // water over a part, each spot loses Washability x the water, a fifth of that once cured
    // returns mL washed off
    public float Wash(int part, float waterMl)
    {
        if (!(waterMl > 0f))
            return 0f;
        double now = Time;
        float coat = PartMl(part);
        if (!(coat > 0f))
            return 0f;
        float washed = 0f;
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i] || _part[i] != part)
                continue;
            float v = Now(i);
            var s = SubstanceOf(i);
            float washability = s != null ? System.Math.Clamp(s.Washability.Value, 0f, 1f) : 1f;
            float take = MathF.Min(v, waterMl * (v / coat) * washability * (Cured(i) ? 0.2f : 1f));
            if (!(take > 0f))
                continue;
            washed += take;
            Release(FluidReleaseKind.Wash, World(i), float3.Zero, take, part, i);
            Rebase(i, v - take, now);
        }
        return washed;
    }

    // hand sweeping a coated part moves a share of the coat onto the hand, off it as a Wipe when the hand is full
    // returns mL moved
    public float Wipe(int part, int hand, float share)
    {
        if (part == hand || !(share > 0f))
            return 0f;
        double now = Time;
        float moved = 0f;
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i] || _part[i] != part || Cured(i))
                continue;
            float v = Now(i);
            float take = v * System.Math.Clamp(share, 0f, 1f);
            Rebase(i, v - take, now);
            moved += take;
            var palm = HandLocal(hand);
            if (!AddToSpot(hand, palm, take, _tint[i], _touched[i], _substance[i], 0.05f, now))
                Release(FluidReleaseKind.Wipe, World(i), float3.Zero, take, part, i);
        }
        return moved;
    }

    public float TakeFromPart(int part, float ml, out int touched, out int substance, out uint tint)
    {
        touched = 0;
        substance = 0;
        tint = 0xFFFFFFFF;
        double now = Time;
        float taken = 0f;
        for (int pass = 0; pass < _used.Length && taken < ml; pass++)
        {
            int best = -1;
            float bestMl = 0f;
            for (int i = 0; i < _used.Length; i++)
            {
                if (_used[i] && _part[i] == part && Now(i) > bestMl)
                {
                    bestMl = Now(i);
                    best = i;
                }
            }
            if (best < 0)
                break;
            float take = MathF.Min(bestMl, ml - taken);
            touched = _touched[best];
            substance = _substance[best];
            tint = _tint[best];
            Rebase(best, bestMl - take, now);
            taken += take;
        }
        return taken;
    }

    // FluidBodyParts bits of coated parts with a spot within reach of a world point, except is left out
    public int PartsNear(float3 point, float reach, int except)
    {
        int bits = 0;
        float r2 = reach * reach;
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i] || _part[i] == except || (bits & FluidBodyParts.Bit(_part[i])) != 0)
                continue;
            if (float3.DistanceSquared(World(i), point) <= r2)
                bits |= FluidBodyParts.Bit(_part[i]);
        }
        return bits;
    }

    // Clean off, whole coat falls away over a second
    public void CleanOff() => _cleanUntil = Time + CleanSeconds;

    public int ApplyProposal(ReadOnlySpan<FluidBakeCandidate> candidates, int localSlot) => Bake(candidates, localSlot);

    // every update on the wearer's machine, cleaning, drips, dried out spots, Pickup flushes, publish
    public void Update(FluidPerson? person)
    {
        double now = Time;
        RefreshRig(now);
        if (_cleanUntil > double.NegativeInfinity)
            Clean(now);
        Drip(now);
        for (int i = 0; i < _used.Length; i++)
        {
            if (_used[i] && Now(i) < GoneMl)
                Clear(i);
        }
        if (now >= _nextPickup && _pickups.Count > 0)
        {
            _nextPickup = now + PickupGap;
            FlushPickups();
        }
        if (person != null && _dirty && now >= _nextPublish)
        {
            _nextPublish = now + (CoatedPeople > 8 ? CrowdPublishGap : PublishGap);
            Publish(person, now);
        }
    }

    // after a respawn the new root has an empty FluidPerson, republish the local copy as is
    public void Republish(FluidPerson person)
    {
        _dirty = true;
        Publish(person, Time);
    }

    // writes the whole local copy to the wearer's own FluidPerson
    public void Publish(FluidPerson person, double now)
    {
        if (!person.IsLocalWearer || !person.HasFixedLengths)
            return;
        _dirty = false;
        PublishTouched(person);
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i])
            {
                person.WriteSpot(i, default);
                continue;
            }
            // published from when it first formed, with the amount and wetness it would have had then, so every
            // machine dries and cures it on the same curve
            // a spot so old its birth amount doesn't fit restarts its clock
            float dry = DryTime(i);
            double age = now - _firstFormed[i];
            float back = dry > 0f ? MathF.Exp((float)age / dry) : 1f;
            if (!float.IsFinite(back) || back > 1e4f)
            {
                _firstFormed[i] = now;
                age = 0;
                back = 1f;
            }
            float wetBack = dry > 0f ? MathF.Exp((float)age * WetnessRate / dry) : 1f;
            float wet = float.IsFinite(wetBack) ? MathF.Min(1f, WetnessOf(i) * wetBack) : 1f;
            var spot = FluidSpot.Make(_local[i], Now(i) * back, FluidBodyParts.Nodes[_part[i]], _tint[i], _normal[i], 0.6f, wet,
                _touched[i], _substance[i], _firstFormed[i]);
            person.WriteSpot(i, spot);
        }
    }

    private void PublishTouched(FluidPerson person)
    {
        for (int t = 0; t < _systems.Length && t < person.Touched.Count; t++)
        {
            var packed = FluidPerson.PackRef(_systems[t]);
            if (person.Touched[t] != packed)
                person.Touched[t] = packed;
        }
    }

    private bool AddToSpot(int part, float3 local, float ml, uint tint, int touched, int substance, float mergeDistance, double now)
    {
        int merge = -1;
        float best = mergeDistance * mergeDistance;
        int free = -1;
        int sameNode = -1;
        float sameNodeDistance = float.MaxValue;
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i])
            {
                if (free < 0)
                    free = i;
                continue;
            }
            if (_part[i] != part)
                continue;
            float d = float3.DistanceSquared(_local[i], local);
            if (_touched[i] == touched && _substance[i] == substance && d <= best)
            {
                best = d;
                merge = i;
            }
            if (d < sameNodeDistance)
            {
                sameNodeDistance = d;
                sameNode = i;
            }
        }
        if (merge < 0 && free < 0)
            merge = sameNode;
        if (merge >= 0)
        {
            float v = Now(merge);
            float total = v + ml;
            _local[merge] = (_local[merge] * v + local * ml) / total;
            _tint[merge] = ml > v ? tint : _tint[merge];
            _wet[merge] = 1f;
            Rebase(merge, total, now);
            _normal[merge] = NormalAt(part, _local[merge]);
            return true;
        }
        if (free < 0)
            return false;
        _used[free] = true;
        _part[free] = part;
        _local[free] = local;
        _normal[free] = NormalAt(part, local);
        _tint[free] = tint;
        _touched[free] = touched;
        _substance[free] = substance;
        _wet[free] = 1f;
        _ml[free] = ml;
        _born[free] = now;
        _firstFormed[free] = now;
        // first drop waits one DripPeriod of its substance
        _nextDrip[free] = now + DripPeriod(SubstanceOf(free));
        _dirty = true;
        return true;
    }

    private void Drip(double now)
    {
        if (now - _lastDrip < DripGap)
            return;
        for (int i = 0; i < _used.Length; i++)
        {
            if (!_used[i] || now < _nextDrip[i] || Cured(i) || !FacesDown(i, 0.3f))
                continue;
            var s = SubstanceOf(i);
            float hold = HoldMl(s);
            float v = Now(i);
            if (v <= hold)
                continue;
            float drop = MathF.Min(v - hold, DripMl);
            Rebase(i, v - drop, now);
            _nextDrip[i] = now + DripPeriod(s);
            _lastDrip = now;
            Release(FluidReleaseKind.Drip, World(i), float3.Zero, drop, _part[i], i);
            return;
        }
    }

    // a film holds without running while thinner than max(yield height, capillary length)
    public static float HoldMl(FluidSubstance? s)
    {
        float rho = s != null ? MathF.Max(100f, s.Density.Value) : 1000f;
        float yield = s != null ? MathF.Max(0f, s.YieldStress.Value) : 0f;
        float gamma = s != null ? MathF.Max(0f, s.SurfaceTension.Value) : 0.072f;
        float h = MathF.Max(yield / (rho * 9.81f), MathF.Sqrt(gamma / (rho * 9.81f)));
        return SpotArea * h * 1e6f;
    }

    // s between drops, thin liquids about once a second, the thickest every 6 s, rough guess
    public static double DripPeriod(FluidSubstance? s)
    {
        float mu = s != null ? MathF.Max(1e-4f, s.Viscosity.Value) : 0.001f;
        return System.Math.Clamp(1.0 + 2.0 * System.Math.Log10(1.0 + mu / 0.01), 1.0, 6.0);
    }

    private void Clean(double now)
    {
        if (now >= _cleanUntil)
        {
            for (int i = 0; i < _used.Length; i++)
            {
                if (_used[i])
                {
                    Release(FluidReleaseKind.Drop, World(i), float3.Zero, Now(i), _part[i], i);
                    Clear(i);
                }
            }
            _cleanUntil = double.NegativeInfinity;
            return;
        }
        // one spot per frame, largest first, so the ring never gets a burst
        int best = -1;
        float bestMl = 0f;
        for (int i = 0; i < _used.Length; i++)
        {
            if (_used[i] && Now(i) > bestMl)
            {
                bestMl = Now(i);
                best = i;
            }
        }
        if (best >= 0)
        {
            Release(FluidReleaseKind.Drop, World(best), float3.Zero, bestMl, _part[best], best);
            Clear(best);
        }
    }

    private void FlushPickups()
    {
        foreach (var entry in _pickups)
        {
            var (touched, substance, cell, part) = entry.Key;
            var bone = Bone(part);
            var at = bone != null ? bone.GlobalPosition : float3.Zero;
            Write(new FluidRelease(FluidReleaseKind.Pickup, at, float3.Zero, entry.Value * 1e-3f, FluidBodyParts.Nodes[part],
                substance, ++_seed, touched, unchecked((int)cell)));
        }
        _pickups.Clear();
    }

    // release carries the substance the way FluidRelease packs it, index in the system and system as its Touched
    // index on this user
    private void Release(FluidReleaseKind kind, float3 point, float3 velocity, float ml, int part, int spot)
    {
        if (!(ml > 0f))
            return;
        int touched = spot >= 0 ? _touched[spot] : 0;
        int substance = spot >= 0 ? _substance[spot] : 0;
        Write(new FluidRelease(kind, point, velocity, ml * 1e-3f, FluidBodyParts.Nodes[System.Math.Clamp(part, 0, FluidBodyParts.Count - 1)],
            substance, ++_seed, touched, FluidRelease.NoCell));
    }

    private void Write(in FluidRelease release)
    {
        var person = FluidPerson.Ensure(_world);
        if (person != null && person.IsLocalWearer && person.HasFixedLengths)
        {
            // publish the Touched entry with the release never after
            // a Pickup read before its Touched entry lands names no system and gets lost, ffs
            PublishTouched(person);
            person.WriteRelease(release);
        }
        _dirty = true;
    }

    // hand query uses the same provenance as a coat, its Touched entry must go up before the Pickup -xlinka
    public bool PreparePickup(FluidSubstance substance, out int touched, out int index)
    {
        touched = 0;
        index = 0;
        if (substance == null || substance.IsDestroyed || substance.World != _world
            || substance.Slot?.GetComponentInParents<FluidSystem>() is not { IsDestroyed: false } system
            || system.Substances.IndexOf(substance) < 0)
            return false;
        var person = FluidPerson.Ensure(_world);
        if (person == null || !person.IsLocalWearer || !person.HasFixedLengths || !TryTouched(substance, out touched, out index))
            return false;
        PublishTouched(person);
        return true;
    }

    private bool TryTouched(FluidSubstance? substance, out int touched, out int index)
    {
        touched = 0;
        index = 0;
        if (substance == null || substance.IsDestroyed)
            return true;
        var system = substance.Slot?.GetComponentInParents<FluidSystem>();
        if (system == null)
            return true;
        index = System.Math.Max(0, system.Substances.IndexOf(substance));
        var id = system.ReferenceID;
        int free = -1;
        for (int t = 0; t < _systems.Length; t++)
        {
            if (_systems[t] == id)
            {
                touched = t;
                return true;
            }
            if (free < 0 && (_systems[t].IsNull || !SpotUses(t)))
                free = t;
        }
        if (free < 0)
            return false;
        _systems[free] = id;
        touched = free;
        _dirty = true;
        return true;
    }

    private bool SpotUses(int touched)
    {
        // held fluid keeps its source even when no coat spot uses that Touched entry
        // reusing the entry would send the later hand release into another system -xlinka
        var person = FluidPerson.FindFor(_world.LocalUser);
        if (person != null)
            foreach (var held in person.Held)
                if (held.x > 0 && (held.z & 255) == touched)
                    return true;
        for (int i = 0; i < _used.Length; i++)
        {
            if (_used[i] && _touched[i] == touched)
                return true;
        }
        return false;
    }

    private FluidSubstance? SubstanceOf(int i)
    {
        var id = _systems[_touched[i]];
        if (id.IsNull)
            return null;
        return _world.ReferenceController.GetObjectOrNull(id) is FluidSystem system && _substance[i] < system.Substances.Count
            ? system.Substances[_substance[i]]
            : null;
    }

    private float DryTime(int i)
    {
        var s = SubstanceOf(i);
        return DryTimeFor(s != null ? s.DryTime.Value : 900f, Mode);
    }

    private bool Cured(int i)
    {
        var s = SubstanceOf(i);
        if (s == null || !(s.CureTime.Value > 0f))
            return false;
        return Time - _firstFormed[i] >= s.CureTime.Value;
    }

    private float Now(int i)
    {
        float dry = DryTime(i);
        if (!(dry > 0f))
            return _ml[i];
        return _ml[i] * MathF.Exp(-(float)(Time - _born[i]) / dry);
    }

    private void Rebase(int i, float ml, double now)
    {
        _wet[i] = WetnessOf(i);
        _ml[i] = MathF.Max(0f, ml);
        _born[i] = now;
        _dirty = true;
        if (_ml[i] < GoneMl)
            Clear(i);
    }

    private void Clear(int i)
    {
        _used[i] = false;
        _ml[i] = 0f;
        _dirty = true;
    }

    private void RefreshRig(double now)
    {
        var root = _world.LocalUser?.Root;
        if (root == _rigRoot && now < _nextRig && (_rig == null || !_rig.IsDestroyed))
            return;
        _rigRoot = root;
        _nextRig = now + 1.0;
        _rig = null;
        if (root != null && !root.IsDestroyed)
            FluidPeopleGather.WornAvatar(root, out _rig);
    }

    private Slot? Bone(int part)
    {
        if (_rig == null || _rig.IsDestroyed)
            RefreshRig(double.PositiveInfinity);
        return FluidBodyParts.BoneOf(_rig, part);
    }

    private float3 World(int i)
    {
        var bone = Bone(_part[i]);
        return bone != null ? bone.LocalPointToGlobal(_local[i]) : _local[i];
    }

    private bool FacesDown(int i, float threshold)
    {
        var bone = Bone(_part[i]);
        if (bone == null)
            return false;
        var n = bone.LocalDirectionToGlobal(_normal[i]);
        float len = n.Length;
        return len > 1e-6f && n.y / len < -threshold;
    }

    // spot outward direction in bone space, away from the bone's segment, down for a sole
    private float3 NormalAt(int part, float3 local)
    {
        var bone = Bone(part);
        var axis = float3.Zero;
        if (bone != null)
        {
            var child = ChildPoint(part);
            if (child.HasValue)
                axis = bone.GlobalPointToLocal(child.Value);
        }
        float lengthSquared = axis.LengthSquared;
        float t = lengthSquared > 1e-12f ? System.Math.Clamp(float3.Dot(local, axis) / lengthSquared, 0f, 1f) : 0f;
        var outward = local - axis * t;
        float len = outward.Length;
        return len > 1e-6f ? outward / len : float3.Up;
    }

    private float3? ChildPoint(int part)
    {
        BodyNode child = part switch
        {
            FluidBodyParts.LeftFoot => BodyNode.LeftToes,
            FluidBodyParts.RightFoot => BodyNode.RightToes,
            FluidBodyParts.LeftLowerLeg => BodyNode.LeftFoot,
            FluidBodyParts.RightLowerLeg => BodyNode.RightFoot,
            FluidBodyParts.LeftUpperLeg => BodyNode.LeftLowerLeg,
            FluidBodyParts.RightUpperLeg => BodyNode.RightLowerLeg,
            FluidBodyParts.LeftLowerArm => BodyNode.LeftHand,
            FluidBodyParts.RightLowerArm => BodyNode.RightHand,
            FluidBodyParts.LeftUpperArm => BodyNode.LeftLowerArm,
            FluidBodyParts.RightUpperArm => BodyNode.RightLowerArm,
            FluidBodyParts.LeftHand => BodyNode.LeftMiddleFinger_Proximal,
            FluidBodyParts.RightHand => BodyNode.RightMiddleFinger_Proximal,
            FluidBodyParts.Chest => BodyNode.Neck,
            _ => BodyNode.NONE,
        };
        var slot = child != BodyNode.NONE ? _rig?.TryGetBone(child) : null;
        return slot != null && !slot.IsDestroyed ? slot.GlobalPosition : null;
    }

    // wiped coat sits on the palm, a little past the wrist along the hand
    private float3 HandLocal(int hand)
    {
        var bone = Bone(hand);
        var child = ChildPoint(hand);
        if (bone == null || !child.HasValue)
            return float3.Zero;
        return bone.GlobalPointToLocal(child.Value) * 0.5f;
    }
}
