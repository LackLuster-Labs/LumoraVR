// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Fluids;

// readers only trust it if its RefID was minted by the wearer and arrays are fixed length, see FluidProvenance
// arrays size at mint so the whole first state rides in the creation record and never grows -xlinka
[ComponentCategory("Users/Avatar")]
public sealed class FluidPerson : UserRootComponent
{
    public const int SpotCount = 48;
    public const int HeldCount = 2;
    public const int PourCount = 4;
    public const int LimbCount = 4;
    public const int TouchedCount = 8;
    public const int ReleaseCount = 64;
    public const int RequestCount = 32;
    public const int ReportCount = 128;

    // Gpu = tier in the low 4 bits, then the keeper elections candidate requirements
    public const int GpuTierMask = 15;
    public const int GpuFocused = 16;
    public const int GpuHealthy = 32;
    public const int GpuRealTime = 64;

    [NonPersistent]
    public readonly WearerSync<FluidStickMode> Stick = new(FluidStickMode.Sticky);
    // FluidGpuTier plus bits for focused on this world, budget healthy, drawing in real time
    [NonPersistent]
    public readonly WearerSync<int> Gpu = new(0);
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<float4> Spots = new(SpotCount);
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<int4> SpotMeta = new(SpotCount);
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<int4> Held = new(HeldCount);
    // 2 hands x 2, a held tools live pour
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<int4> Pour = new(PourCount);
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<float4> Limbs = new(LimbCount);
    // scalar copies of Limbs, so a generic On Value Changed can watch them
    [NonPersistent]
    public readonly WearerSync<int> SnapCount = new(0);
    [NonPersistent]
    public readonly WearerSync<int> StuckBits = new(0);
    // contact bits over FluidBodyParts, latched for one publish
    [NonPersistent]
    public readonly WearerSync<int> Touching = new(0);
    // x, y = packed RefID of the user
    [NonPersistent]
    public readonly WearerSync<int4> LastSplashedBy = new();
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<int4> Touched = new(TouchedCount);
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<int4> Releases = new(ReleaseCount);
    [NonPersistent]
    public readonly WearerSync<int> ReleaseSequence = new(0);
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<int4> Requests = new(RequestCount);
    [NonPersistent]
    public readonly WearerSync<int> RequestSequence = new(0);
    // the keeper's report ring, 64 entries x 2
    [NonPersistent]
    [HideInInspector]
    public readonly WearerArray<int4> Report = new(ReportCount);
    [NonPersistent]
    public readonly WearerSync<int> ReportSequence = new(0);
    [NonPersistent]
    public readonly WearerSync<int> PourNumber = new(0);

    public User? Wearer => Slot?.ActiveUserRoot?.ActiveUser;

    public bool IsLocalWearer => Wearer is { } wearer && wearer == World?.LocalUser;

    // minted by the wearers machine, the one check a forged copy on another root cant pass
    public bool MintedByWearer => Wearer is { } wearer && ReferenceID.GetUserByte() == wearer.AllocationID.Value;

    public bool HasFixedLengths => FluidProvenance.HasFixedLengths(this);

    public bool IsTrusted => FluidProvenance.IsTrusted(this);

    public FluidGpuTier GpuTier => (FluidGpuTier)System.Math.Clamp(Gpu.Value & GpuTierMask, 0, (int)FluidGpuTier.Ultra);

    public bool IsViewOnly => GpuTier == FluidGpuTier.None;

    // local user's FluidPerson, attached with the Self-ring actions when missing. null with no local user root yet
    // fine to call every frame, one registered-component scan
    public static FluidPerson? Ensure(World world)
    {
        var user = world?.LocalUser;
        var root = user?.Root;
        if (root == null || root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed)
            return null;
        var person = FluidProvenance.Of(user);
        if (person == null)
        {
            person = root.Slot.AttachComponent<FluidPerson>();
            person.SizeArrays();
        }
        if (root.Slot.GetComponent<FluidContextActions>() == null)
            root.Slot.AttachComponent<FluidContextActions>();
        FluidPeopleLink.Attach(FluidSpace.Find(world));
        return person;
    }

    public static FluidPerson? FindFor(User? user) => FluidProvenance.Of(user);

    public FluidSpot ReadSpot(int index)
        => index >= 0 && index < Spots.Count && index < SpotMeta.Count ? FluidSpot.Read(Spots[index], SpotMeta[index]) : default;

    // wearer only
    public void WriteSpot(int index, in FluidSpot spot)
    {
        if (index < 0 || index >= Spots.Count || index >= SpotMeta.Count)
            return;
        spot.Write(out var s, out var m);
        if (Spots[index] != s)
            Spots[index] = s;
        if (SpotMeta[index] != m)
            SpotMeta[index] = m;
    }

    // wearer only. one entry pair on a ring, sequence bumped in the same frame
    public void WriteRelease(in FluidRelease release)
    {
        release.Write(out var a, out var b);
        WriteRing(Releases, ReleaseSequence, a, b);
    }

    public void WriteRequest(int4 a, int4 b) => WriteRing(Requests, RequestSequence, a, b);

    public void WriteReport(int4 a, int4 b) => WriteRing(Report, ReportSequence, a, b);

    public static bool TryReadRing(SyncArray<int4> ring, int sequence, out int4 a, out int4 b)
    {
        int entries = ring.Count / 2;
        if (entries <= 0)
        {
            a = b = default;
            return false;
        }
        int at = (int)((uint)sequence % (uint)entries) * 2;
        a = ring[at];
        b = ring[at + 1];
        return true;
    }

    public static int4 PackRef(RefID id)
    {
        ulong raw = id.RawValue;
        return new int4(unchecked((int)(uint)raw), unchecked((int)(uint)(raw >> 32)), 0, 0);
    }

    public static RefID UnpackRef(int4 packed) => new(((ulong)(uint)packed.y << 32) | (uint)packed.x);

    private static void WriteRing(SyncArray<int4> ring, Sync<int> sequence, int4 a, int4 b)
    {
        int entries = ring.Count / 2;
        if (entries <= 0)
            return;
        int seq = sequence.Value;
        int at = (int)((uint)seq % (uint)entries) * 2;
        ring[at] = a;
        ring[at + 1] = b;
        sequence.Value = seq + 1;
    }

    // right after the attach, on the wearers machine, same frame, so the sizing appends ride in the creation batch
    // which the host doesnt check
    // writes from inside a members initialization never get sent
    private void SizeArrays()
    {
        Spots.EnsureLength();
        SpotMeta.EnsureLength();
        Held.EnsureLength();
        Pour.EnsureLength();
        Limbs.EnsureLength();
        Touched.EnsureLength();
        Releases.EnsureLength();
        Requests.EnsureLength();
        Report.EnsureLength();
    }
}
