// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Assets;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

public enum GizmoMaterialKind
{
    AxisX,
    AxisY,
    AxisZ,
    Center,
    PlaneYZ,
    PlaneXZ,
    PlaneXY,
    FreeMove,
}

// keyed by World, a process-global table that outlives its world hands out dead slots -xlinka
public sealed class WorldGizmos
{
    private static readonly ConditionalWeakTable<World, WorldGizmos> Registries = new();

    // a rig per selecting user, several people on one thing each get their own. keyed by target alone the last one
    // indexed wins and everyone elses goes missing from every lookup, so a press toggles another users rig and leaves
    // your own up for good -xlinka
    private readonly Dictionary<Slot, List<SlotGizmo>> _byTarget = new();
    private readonly Dictionary<User, List<SlotGizmo>> _byOwner = new();
    private readonly List<SlotGizmo> _pool = new();
    private readonly Dictionary<GizmoMaterialKind, OverlayUnlitMaterial> _materials = new();

    // no pool, each is a different type and a light gizmo cant be re-pointed at a collider -xlinka
    private readonly Dictionary<Component, List<ComponentGizmo>> _byComponent = new();
    private readonly Dictionary<User, List<ComponentGizmo>> _byComponentOwner = new();

    // every rig component on this machine whatever state its in, half built, parked, ownerless, target gone or
    // shadowed. the indexes above only hold rigs with a live target and clearing has to reach the rest too
    private readonly HashSet<Component> _every = new();

    // the move/rotate/scale and axes each user last picked, so their next rig starts that way. session only
    private readonly Dictionary<User, (int Mode, bool Local)> _picked = new();

    private Slot? _root;
    private Slot? _chrome;
    private Slot? _abandoned;

    // one parked rig per user covers single selection, click a row then the next. the outgoing gizmo parks and the
    // incoming one rents it back the same frame
    // multi-select still builds extras and those get destroyed -xlinka
    private const int PoolLimit = 4;

    private WorldGizmos() { }

    // created on first use, null world gives null
    public static WorldGizmos? For(World? world)
        => world == null ? null : Registries.GetValue(world, static _ => new WorldGizmos());

    // CONTAINER

    public Slot? Root(World? world)
    {
        Verify();
        if (_root != null)
            return _root;

        var worldRoot = world?.RootSlot;
        if (worldRoot == null)
            return null;

        // find before add, the hosts container replicates and a joiner adding one leaves a duplicate for the session
        var found = worldRoot.FindChild("Gizmos", recursive: false);
        _root = ReferenceEquals(found, _abandoned) ? null : found;
        if (_root == null)
        {
            _root = worldRoot.AddSlot("Gizmos");
            _root.Persistent.Value = false;
        }
        return _root;
    }

    // inspector delete parks the container in the undo pen alive and off, gizmos built inside draw nothing
    // left the world root or lost its chrome, give up, restart indexes and pool and destroy it for real -xlinka
    private void Verify()
    {
        if (_root == null || Intact())
            return;

        var old = _root;
        _root = null;
        _chrome = null;
        _materials.Clear();
        _pool.Clear();
        _byTarget.Clear();
        _byOwner.Clear();
        _byComponent.Clear();
        _byComponentOwner.Clear();
        _abandoned = old;
        try
        {
            old.Destroy();
        }
        catch (UnauthorizedAccessException)
        {
            Logger.Warn($"WorldGizmos: the old gizmo container '{old.Name.Value}' is not ours to destroy; building a new one beside it");
        }
    }

    private bool Intact()
    {
        if (!InPlace(_root, _root?.World?.RootSlot))
            return false;
        if (_chrome != null && !InPlace(_chrome, _root))
            return false;
        foreach (var material in _materials.Values)
        {
            if (material == null || material.IsDestroyed || !InPlace(material.Slot, _chrome))
                return false;
        }
        return true;
    }

    private static bool InPlace(Slot? slot, Slot? parent)
        => slot != null && parent != null && !slot.IsDestroyed && !slot.IsRemoved && ReferenceEquals(slot.Parent, parent);

    // SHARED MATERIALS

    // every gizmo in the world shares the same eight providers, so a selection change allocates no material
    // components and the renderers batch
    public OverlayUnlitMaterial? GetMaterial(World? world, GizmoMaterialKind kind)
    {
        // through the container first, a parked or moved one takes its materials with it
        var root = Root(world);
        if (root == null)
            return null;

        if (_materials.TryGetValue(kind, out var cached) && cached != null && !cached.IsDestroyed)
            return cached;

        if (_chrome == null || _chrome.IsRemoved || _chrome.IsDestroyed)
        {
            _chrome = root.FindChild("Shared", recursive: false) ?? root.AddSlot("Shared");
            _chrome.Persistent.Value = false;
        }

        // one slot per tint so the lookup survives a peer that already got the hosts set. eight unnamed providers on
        // one slot cant be matched back to their tint
        string name = kind.ToString();
        var host = _chrome.FindChild(name, recursive: false) ?? _chrome.AddSlot(name);
        var material = host.GetComponent<OverlayUnlitMaterial>();
        if (material == null)
        {
            var tint = TintFor(kind);
            material = host.AttachComponent<OverlayUnlitMaterial>();
            // alpha blended never additive, a handle is a colour over the scene not light
            // additive stacks front and back faces onto whats behind, blows past white and the glow pass blooms it
            // across the room, green worst of all
            material.BlendMode.Value = BlendMode.Alpha;
            // never quite solid so the edge or corner being lined up still reads through a handle over it
            material.FrontTintColor.Value = new colorHDR(tint.r, tint.g, tint.b, tint.a);
            material.BehindTintColor.Value = new colorHDR(tint.r, tint.g, tint.b, tint.a * 0.3f);
        }
        _materials[kind] = material;
        return material;
    }

    private static color TintFor(GizmoMaterialKind kind) => kind switch
    {
        GizmoMaterialKind.AxisX => new color(0.9f, 0.1f, 0.1f, 0.85f),
        GizmoMaterialKind.AxisY => new color(0.1f, 0.8f, 0.1f, 0.85f),
        GizmoMaterialKind.AxisZ => new color(0.15f, 0.35f, 0.95f, 0.85f),
        GizmoMaterialKind.Center => new color(0.92f, 0.92f, 0.95f, 0.7f),
        GizmoMaterialKind.PlaneYZ => new color(0.5f, 1f, 1f, 0.45f),
        GizmoMaterialKind.PlaneXZ => new color(1f, 0.5f, 1f, 0.45f),
        GizmoMaterialKind.PlaneXY => new color(1f, 1f, 0.5f, 0.45f),
        _ => new color(0.75f, 0.75f, 0.8f, 0.55f),
    };

    // TARGET INDEX

    public void Track(Slot? target, SlotGizmo gizmo)
    {
        if (target == null || gizmo == null)
            return;
        if (!_byTarget.TryGetValue(target, out var list))
            _byTarget[target] = list = new List<SlotGizmo>(1);
        if (!list.Contains(gizmo))
            list.Add(gizmo);
        IndexOwner(gizmo);
    }

    // a gizmo dropping its own entry, everyone elses rig on the same target keeps theirs
    public void Untrack(Slot? target, SlotGizmo gizmo)
    {
        DropOwner(gizmo);
        if (target != null && _byTarget.TryGetValue(target, out var list) && list.Remove(gizmo) && list.Count == 0)
            _byTarget.Remove(target);
    }

    public SlotGizmo? Get(Slot? target, User? owner)
    {
        Verify();
        if (target == null || owner == null || !_byTarget.TryGetValue(target, out var list))
            return null;
        SlotGizmo? found = null;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var gizmo = list[i];
            if (!IsLive(gizmo))
            {
                list.RemoveAt(i);
                DropOwner(gizmo);
                continue;
            }
            if (found == null && ReferenceEquals(gizmo.Owner.Target, owner))
                found = gizmo;
        }
        if (list.Count == 0)
            _byTarget.Remove(target);
        return found;
    }

    public bool Has(Slot? target, User? owner) => Get(target, owner) != null;

    // EVERY RIG

    internal void Enrol(Component gizmo)
    {
        if (gizmo is SlotGizmo or ComponentGizmo)
            _every.Add(gizmo);
    }

    internal void Forget(Component gizmo) => _every.Remove(gizmo);

    // every rig of the users on this machine, parked and broken ones included
    internal List<Component> EveryRigOf(World world, User user)
    {
        var result = new List<Component>();
        foreach (var gizmo in _every)
        {
            if (gizmo is { IsDestroyed: false, Slot: { IsDestroyed: false } } && IsUsers(gizmo, world, user))
                result.Add(gizmo);
        }
        return result;
    }

    internal bool HasAnyRigOf(World world, User user)
    {
        foreach (var gizmo in _every)
        {
            if (gizmo is { IsDestroyed: false, Slot: { IsDestroyed: false } } && IsUsers(gizmo, world, user))
                return true;
        }
        return false;
    }

    // named for the user is theirs whatever byte it came from. named for nobody who is still here it goes by the
    // byte it was made in, a parked rig, one from before a rejoin. the authority also takes what nobody holds anymore
    internal static bool IsUsers(Component gizmo, World world, User user)
    {
        var named = gizmo switch
        {
            SlotGizmo slot => slot.Owner,
            ComponentGizmo component => component.Owner,
            _ => null,
        };
        if (named == null)
            return false;
        if (named.Target is { } owner)
            return ReferenceEquals(owner, user);
        return MadeBy(gizmo.Slot, world, user);
    }

    internal static bool MadeBy(Slot? slot, World world, User user)
    {
        if (slot == null || slot.IsLocalElement)
            return false;
        var id = slot.ReferenceID;
        if (id.IsAuthorityID)
            return world.IsAuthority;
        byte made = id.GetUserByte();
        if (user.HoldsByte(made))
            return true;
        return world.IsAuthority && RefIDConstants.IsValidUserByte(made) && world.UserHoldingByte(made) == null;
    }

    // TYPE PICKED

    public (int Mode, bool Local) PickedType(User? user)
        => user != null && _picked.TryGetValue(user, out var picked) ? picked : (0, true);

    public void PickMode(User? user, int mode)
    {
        if (user != null && mode is >= 0 and <= 2)
            _picked[user] = (mode, PickedType(user).Local);
    }

    public void PickSpace(User? user, bool local)
    {
        if (user != null)
            _picked[user] = (PickedType(user).Mode, local);
    }

    // OWNER INDEX

    public List<SlotGizmo> OwnedBy(User? owner)
    {
        var result = new List<SlotGizmo>();
        if (owner == null || !_byOwner.TryGetValue(owner, out var list))
            return result;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (IsLive(list[i]))
                result.Add(list[i]);
            else
                list.RemoveAt(i);
        }
        if (list.Count == 0)
            _byOwner.Remove(owner);
        return result;
    }

    public bool HasAnyOwnedBy(User? owner)
    {
        if (owner == null || !_byOwner.TryGetValue(owner, out var list))
            return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (IsLive(list[i]))
                return true;
        }
        return false;
    }

    // after a late-resolving owner ref on a joining peer
    public void ReindexOwner(SlotGizmo gizmo)
    {
        DropOwner(gizmo);
        IndexOwner(gizmo);
    }

    private void IndexOwner(SlotGizmo gizmo)
    {
        var owner = gizmo.Owner.Target;
        if (owner == null)
            return;
        if (!_byOwner.TryGetValue(owner, out var list))
            _byOwner[owner] = list = new List<SlotGizmo>();
        if (!list.Contains(gizmo))
            list.Add(gizmo);
    }

    private void DropOwner(SlotGizmo gizmo)
    {
        // scan dont look the owner up. by the time a gizmo drops its owner ref can already read null while the user
        // is torn down and the entry would orphan
        List<User>? empty = null;
        foreach (var entry in _byOwner)
        {
            if (entry.Value.Remove(gizmo) && entry.Value.Count == 0)
                (empty ??= new List<User>()).Add(entry.Key);
        }
        if (empty == null)
            return;
        foreach (var user in empty)
            _byOwner.Remove(user);
    }

    // PARK POOL

    // null when the pool is empty. building the handle rig is the expensive bit of a selection change so the outgoing
    // gizmo keeps its slots
    public SlotGizmo? Rent()
    {
        Verify();
        for (int i = _pool.Count - 1; i >= 0; i--)
        {
            var gizmo = _pool[i];
            _pool.RemoveAt(i);
            if (IsLive(gizmo))
                return gizmo;
        }
        return null;
    }

    // false when the pool is full, caller destroys it then
    public bool Park(SlotGizmo gizmo)
    {
        if (!IsLive(gizmo) || _pool.Count >= PoolLimit || _pool.Contains(gizmo))
            return false;
        _pool.Add(gizmo);
        return true;
    }

    // for when it's being destroyed outright
    public void Unpark(SlotGizmo gizmo) => _pool.Remove(gizmo);

    // a rig parked by an undoable delete is still alive, just out of the world
    private static bool IsLive(SlotGizmo? gizmo)
        => gizmo != null && !gizmo.IsDestroyed && gizmo.Slot is { IsDestroyed: false, IsRemoved: false } slot && !UndoGraveyard.Holds(slot);

    // COMPONENT GIZMO INDEX

    public void TrackComponent(Component? target, ComponentGizmo gizmo)
    {
        if (target == null || gizmo == null)
            return;
        if (!_byComponent.TryGetValue(target, out var list))
            _byComponent[target] = list = new List<ComponentGizmo>(1);
        if (!list.Contains(gizmo))
            list.Add(gizmo);
        IndexComponentOwner(gizmo);
    }

    public void UntrackComponent(Component? target, ComponentGizmo gizmo)
    {
        DropComponentOwner(gizmo);
        if (target != null && _byComponent.TryGetValue(target, out var list) && list.Remove(gizmo) && list.Count == 0)
            _byComponent.Remove(target);
    }

    public ComponentGizmo? GetComponentGizmo(Component? target, User? owner)
    {
        Verify();
        if (target == null || owner == null || !_byComponent.TryGetValue(target, out var list))
            return null;
        ComponentGizmo? found = null;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var gizmo = list[i];
            if (!IsLive(gizmo))
            {
                list.RemoveAt(i);
                DropComponentOwner(gizmo);
                continue;
            }
            if (found == null && ReferenceEquals(gizmo.Owner.Target, owner))
                found = gizmo;
        }
        if (list.Count == 0)
            _byComponent.Remove(target);
        return found;
    }

    public bool HasComponentGizmo(Component? target, User? owner) => GetComponentGizmo(target, owner) != null;

    public List<ComponentGizmo> ComponentGizmosOwnedBy(User? owner)
    {
        var result = new List<ComponentGizmo>();
        if (owner == null || !_byComponentOwner.TryGetValue(owner, out var list))
            return result;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (IsLive(list[i]))
                result.Add(list[i]);
            else
                list.RemoveAt(i);
        }
        if (list.Count == 0)
            _byComponentOwner.Remove(owner);
        return result;
    }

    public bool HasAnyComponentGizmoOwnedBy(User? owner)
    {
        if (owner == null || !_byComponentOwner.TryGetValue(owner, out var list))
            return false;
        for (int i = 0; i < list.Count; i++)
        {
            if (IsLive(list[i]))
                return true;
        }
        return false;
    }

    // after a joining peer resolves the owner ref
    public void ReindexComponentOwner(ComponentGizmo gizmo)
    {
        DropComponentOwner(gizmo);
        IndexComponentOwner(gizmo);
    }

    private void IndexComponentOwner(ComponentGizmo gizmo)
    {
        var owner = gizmo.Owner.Target;
        if (owner == null)
            return;
        if (!_byComponentOwner.TryGetValue(owner, out var list))
            _byComponentOwner[owner] = list = new List<ComponentGizmo>();
        if (!list.Contains(gizmo))
            list.Add(gizmo);
    }

    private void DropComponentOwner(ComponentGizmo gizmo)
    {
        // scan dont look the owner up. by the time a gizmo drops its owner ref can already read null while the user
        // is torn down and the entry would orphan
        List<User>? empty = null;
        foreach (var entry in _byComponentOwner)
        {
            if (entry.Value.Remove(gizmo) && entry.Value.Count == 0)
                (empty ??= new List<User>()).Add(entry.Key);
        }
        if (empty == null)
            return;
        foreach (var user in empty)
            _byComponentOwner.Remove(user);
    }

    private static bool IsLive(ComponentGizmo? gizmo)
        => gizmo != null && !gizmo.IsDestroyed && gizmo.Slot is { IsDestroyed: false, IsRemoved: false } slot && !UndoGraveyard.Holds(slot);
}
