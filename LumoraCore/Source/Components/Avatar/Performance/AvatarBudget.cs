// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.Avatar;

// local viewer budgets use explicit caps rather than free memory
// always retain nearby and own avatars with delayed downgrades to avoid boundary flicker - xlinka
public sealed class AvatarBudget
{
    public enum Detail : byte
    {
        Full,
        Light,
        Parked,
    }

    // textures on a light avatar, block compressed, about a sixteenth of a 2048 one
    public const int LightTextureSize = 512;

    private const float Reach = 2.5f;
    private const float Margin = 1.5f;
    private const double Dwell = 1.5;
    private const double Forget = 2.0;
    private const double RefreshEvery = 0.25;
    private const double MeasureEvery = 2.0;

    // A REMEASURE IS SPREAD OVER THE REFRESHES
    // every figure due was walked in the same refresh, 5-6 ms an avatar, so with 40 avatars a 20-40 ms frame about 15
    // times a minute. a first figure still lands at once, remeasures go in turn nearest first, a few a refresh,
    // each still about every two seconds. LUMORA_BUDGET_SPREAD=0 walks every due one at once -xlinka
    private static readonly bool SpreadMeasures = System.Environment.GetEnvironmentVariable("LUMORA_BUDGET_SPREAD") != "0";

    // hard caps a viewer sets, 0 is none
    public static long LightBudgetBytes()
    {
        int set = EngineSettings.AvatarLightMemory;
        return set > 0 ? (long)set << 20 : 0;
    }

    public static long FullBudgetBytes()
    {
        int set = EngineSettings.AvatarFullMemory;
        return set > 0 ? (long)set << 20 : 0;
    }

    private sealed class Member
    {
        public Slot Root = null!;
        public double NotedAt;
        public double ChangedAt = double.NegativeInfinity;
        public Detail Detail;
        public Detail Applied;
        public bool Decided;
        public bool Dirty;
        public float Distance;
        public AvatarMemory.Figure Figure = AvatarMemory.Empty;
        public int FigureMegabytes;
        public double FigureAt = double.NegativeInfinity;
        public Slot? Hidden;
        public Slot? AppliedAvatar;
        public bool Recheck;
    }

    private static readonly ConditionalWeakTable<World, AvatarBudget> Budgets = new();

    private readonly World _world;
    private readonly Dictionary<Slot, Member> _members = new();
    private readonly List<Member> _list = new();
    private readonly List<ImageProvider> _images = new();
    private readonly List<MeshProvider> _meshes = new();
    private readonly List<PoiyomiMaterial> _toons = new();
    private int _shadersSetting = -1;
    private double _refreshedAt = double.NegativeInfinity;
    private bool _pending;

    private AvatarBudget(World world)
    {
        _world = world;
        world.AddFramePass(Pass);
    }

    // world thread, root as from AvatarViewLod.RootOf. calling this keeps it a member and your own is always full
    public static Detail Of(Slot? root)
    {
        if (root == null || root.IsDestroyed || root.World is not { } world)
            return Detail.Full;
        var local = world.LocalUser?.Root;
        if (local == null || ReferenceEquals(root.ActiveUserRoot, local))
            return Detail.Full;
        var budget = Budgets.GetValue(world, static w => new AvatarBudget(w));
        double now = world.Time?.TotalTime ?? 0;
        if (!budget._members.TryGetValue(root, out var member))
        {
            member = new Member { Root = root, NotedAt = now };
            budget._members[root] = member;
            budget._list.Add(member);
            budget.Refresh(now);
        }
        member.NotedAt = now;
        return member.Detail;
    }

    // 0 means no cap
    public static int TextureCapFor(Slot? slot)
    {
        var root = AvatarViewLod.RootOf(slot);
        return root != null && Of(root) != Detail.Full ? LightTextureSize : 0;
    }

    // toon material on another users avatar drawn on the stand-in gives the renderer no source, nothing to compile,
    // no pipelines held
    // must match the rule SkinnedMeshRenderer.CheckViewerDistance draws by ffs
    public static bool WantsToon(Slot? slot)
    {
        var root = AvatarViewLod.RootOf(slot);
        if (root == null || root.IsDestroyed)
            return true;
        var local = root.World?.LocalUser?.Root;
        if (local == null || ReferenceEquals(root.ActiveUserRoot, local))
            return true;
        if (Of(root) != Detail.Full)
            return false;
        int shaders = EngineSettings.OthersAvatarShaders;
        return !(shaders != EngineSettings.OthersShadersFull && root.ActiveUserRoot is { } wearer
            && (shaders == EngineSettings.OthersShadersSimple || wearer.ActiveUser is not { IsFriendOfMine: true }));
    }

    public static bool ParkedFor(Slot? slot)
    {
        var root = AvatarViewLod.RootOf(slot);
        return root != null && Of(root) == Detail.Parked;
    }

    // 0 until measured
    public static int MegabytesOf(Slot? root)
        => root?.World is { } world && Budgets.TryGetValue(world, out var budget) && budget._members.TryGetValue(root, out var member)
            ? member.FigureMegabytes : 0;

    private void Pass()
    {
        if (_world.IsDestroyed || _list.Count == 0)
            return;
        double now = _world.Time?.TotalTime ?? 0;
        // gone or not looked up for a while, back to full with hiding and parking undone
        for (int i = _list.Count - 1; i >= 0; i--)
        {
            var member = _list[i];
            if (!member.Root.IsDestroyed && now - member.NotedAt <= Forget)
                continue;
            member.Detail = Detail.Full;
            Apply(member);
            _members.Remove(member.Root);
            _list[i] = _list[^1];
            _list.RemoveAt(_list.Count - 1);
        }
        if (now - _refreshedAt >= RefreshEvery)
            Refresh(now);
        if (!_pending)
            return;
        _pending = false;
        foreach (var member in _list)
        {
            if (member.Dirty)
                Apply(member);
        }
    }

    // decides only. the hiding, letting files go and asking for pictures again waits for the frame pass so a provider
    // calling in from inside its own load never gets the ground moved under it
    private void Refresh(double now)
    {
        _refreshedAt = now;
        var head = _world.LocalUser?.Root?.HeadSlot;
        var eye = head != null && !head.IsDestroyed ? head.GlobalPosition : Math.float3.Zero;
        int remeasures = SpreadMeasures ? (int)System.Math.Ceiling(_list.Count * RefreshEvery / MeasureEvery) + 1 : int.MaxValue;

        foreach (var member in _list)
        {
            if (member.Root.IsDestroyed)
                continue;
            member.Distance = (member.Root.GlobalPosition - eye).Length;
            // a new body under the same user gets the same treatment
            if (member.Decided && !ReferenceEquals(AvatarOf(member.Root), member.AppliedAvatar))
            {
                member.Dirty = true;
                _pending = true;
            }
            if (now - member.FigureAt < MeasureEvery || member.Applied == Detail.Parked)
                continue;
            if (!double.IsNegativeInfinity(member.FigureAt) && remeasures-- <= 0)
                continue;
            member.FigureAt = now;
            var avatar = AvatarOf(member.Root);
            if (avatar == null || avatar.IsDestroyed)
                continue;
            var figure = AvatarMemory.Of(avatar);
            // counted at full size whatever is loaded now, pictures by their own size, toon sources handed over or
            // not
            // a smaller count only replaces a full avatars own
            if (figure.Total >= member.Figure.Total || member.Applied == Detail.Full || !member.Figure.Complete)
            {
                member.Figure = figure;
                member.FigureMegabytes = figure.Megabytes;
            }
        }

        // nearest first, members already full get a little slack so two users at one distance don't keep swapping
        _list.Sort(static (a, b) => Score(a).CompareTo(Score(b)));

        // shader setting changed, every toon material checks again whether it draws
        if (_shadersSetting != EngineSettings.OthersAvatarShaders)
        {
            bool first = _shadersSetting < 0;
            _shadersSetting = EngineSettings.OthersAvatarShaders;
            if (!first)
            {
                foreach (var member in _list)
                {
                    member.Recheck = true;
                    member.Dirty = true;
                }
                _pending = true;
            }
        }

        int full = EngineSettings.AvatarFullDetailCount;
        int drawn = EngineSettings.AvatarsDrawn;
        int limit = EngineSettings.AvatarMemoryLimit > 0 ? EngineSettings.AvatarMemoryLimit : 0;
        float far = EngineSettings.AvatarDrawDistance;
        long total = FullBudgetBytes();
        long lightTotal = LightBudgetBytes();
        int fullSoFar = 0, drawnSoFar = 0;
        _held.Clear();
        _lightHeld.Clear();
        long held = 0, lightHeld = 0;
        foreach (var member in _list)
        {
            bool near = member.Distance < Reach;
            bool heavy = limit > 0 && member.FigureMegabytes > limit && !OverLimitShown(member.Root);
            bool beyond = far > 0f && member.Distance > (member.Detail == Detail.Parked ? far : far + Margin * 2f);
            Detail want;
            if (near)
                want = heavy ? Detail.Light : Detail.Full;
            else if ((drawn > 0 && drawnSoFar >= drawn) || beyond)
                want = Detail.Parked;
            else if ((full <= 0 || fullSoFar < full) && !heavy && (total <= 0 || held + Adds(member, _held) <= total))
                want = Detail.Full;
            else if (lightTotal <= 0 || lightHeld + AddsLight(member, _lightHeld) <= lightTotal)
                want = Detail.Light;
            else
                want = Detail.Parked;
            if (want == Detail.Light)
                lightHeld += HoldLight(member, _lightHeld);
            if (want != Detail.Parked)
                drawnSoFar++;
            if (want == Detail.Full)
            {
                fullSoFar++;
                held += Hold(member, _held);
            }

            if (want == member.Detail && member.Decided)
                continue;
            // first decision lands at once so nobody loads a full avatar only to drop it, coming nearer is instant too
            bool sooner = !member.Decided || want < member.Detail;
            if (!sooner && now - member.ChangedAt < Dwell)
                continue;
            member.Decided = true;
            member.ChangedAt = now;
            member.Detail = want;
            member.Dirty = true;
            _pending = true;
        }
    }

    // keyed by content so the same file or toon source on two full avatars counts once
    private readonly HashSet<object> _held = new();
    private readonly HashSet<object> _lightHeld = new();

    // what a member adds to a set already holding held, its pieces nobody in the set holds yet plus the allowance while
    // it's still loading
    private static long AddsLight(Member member, HashSet<object> held)
        => Adds(member.Figure.LightParts, member.Figure.DrawnParts, held, member.Figure.Complete);

    private static long HoldLight(Member member, HashSet<object> held)
    {
        long bytes = AddsLight(member, held);
        foreach (var (key, _) in member.Figure.LightParts)
            held.Add(key);
        foreach (var (key, _) in member.Figure.DrawnParts)
            held.Add(key);
        return bytes;
    }

    private static long Adds(Member member, HashSet<object> held)
        => Adds(member.Figure.Parts, member.Figure.DrawnParts, held, member.Figure.Complete);

    private static long Adds(List<(object Key, long Bytes)> parts, List<(object Key, long Bytes)> drawn, HashSet<object> held, bool complete)
    {
        long bytes = complete ? 0 : AvatarMemory.MissingAllowance;
        foreach (var (key, size) in parts)
        {
            if (!held.Contains(key))
                bytes += size;
        }
        foreach (var (key, size) in drawn)
        {
            if (!held.Contains(key))
                bytes += size;
        }
        return bytes;
    }

    private static long Hold(Member member, HashSet<object> held)
    {
        long bytes = Adds(member, held);
        foreach (var (key, _) in member.Figure.Parts)
            held.Add(key);
        foreach (var (key, _) in member.Figure.DrawnParts)
            held.Add(key);
        return bytes;
    }

    public static (long Held, long Budget, int Full) Summary(World? world)
    {
        if (world == null || !Budgets.TryGetValue(world, out var budget))
            return (0, FullBudgetBytes(), 0);
        var keys = new HashSet<object>();
        long held = 0;
        int full = 0;
        foreach (var member in budget._list)
        {
            if (member.Detail != Detail.Full)
                continue;
            full++;
            held += Hold(member, keys);
        }
        return (held, FullBudgetBytes(), full);
    }

    private static float Score(Member member) => member.Distance - (member.Detail == Detail.Full && member.Decided ? Margin : 0f);

    private static bool OverLimitShown(Slot root) => EngineSettings.OverLimitAvatars switch
    {
        EngineSettings.OverLimitFull => true,
        EngineSettings.OverLimitFriends => root.ActiveUserRoot?.ActiveUser is { IsFriendOfMine: true },
        _ => false,
    };

    // slot carrying the body, the worn avatar under a user root else the avatar root itself
    private static Slot? AvatarOf(Slot root)
    {
        var userRoot = root.ActiveUserRoot;
        if (userRoot != null && ReferenceEquals(userRoot.Slot, root))
            return userRoot.GetRegisteredComponent<AvatarEquipManager>()?.EquippedAvatar;
        return root;
    }

    private void Apply(Member member)
    {
        member.Dirty = false;
        var detail = member.Detail;
        var before = member.Applied;
        member.Applied = detail;
        var avatar = AvatarOf(member.Root);
        bool newBody = !ReferenceEquals(avatar, member.AppliedAvatar);
        member.AppliedAvatar = avatar;
        bool park = detail == Detail.Parked && avatar != null && !avatar.IsDestroyed;
        if (member.Hidden != null && (!park || !ReferenceEquals(member.Hidden, avatar)))
        {
            if (!member.Hidden.IsDestroyed)
                member.Hidden.SetLocallyHidden(Slot.LocalHide.Parked, false);
            member.Hidden = null;
        }
        if (park && member.Hidden == null)
        {
            avatar!.SetLocallyHidden(Slot.LocalHide.Parked, true);
            member.Hidden = avatar;
        }
        bool recheck = member.Recheck;
        member.Recheck = false;
        if ((before == detail && !newBody && !recheck) || member.Root.IsDestroyed)
            return;
        // textures re-request their size, a parked avatar's textures and meshes release their files
        bool parked = detail == Detail.Parked;
        OwnParts.Components(member.Root, _images);
        OwnParts.Components(member.Root, _meshes);
        foreach (var image in _images)
        {
            image.ParkLocally(parked);
            image.MarkChangeDirty();
        }
        foreach (var mesh in _meshes)
        {
            mesh.ParkLocally(parked);
            mesh.MarkChangeDirty();
        }
        // toon materials hand their source over again, or take it back (WantsToon)
        OwnParts.Components(member.Root, _toons);
        foreach (var toon in _toons)
            toon.MarkChangeDirty();
        _images.Clear();
        _meshes.Clear();
        _toons.Clear();
    }
}
