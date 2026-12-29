// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Utility;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Assets.Interop.Unity;

public sealed class UnityOutfitPiece
{
    public string Name = "";
    public Slot Slot = null!;
    public SkinnedMeshRenderer? Mesh;
    public AvatarToggle? Switch;
    // the switch being on takes the piece off
    public bool OnHides;
    // the package only ever brings it on with another piece's switch, so that switch decides
    public UnityOutfitPiece? ComesWith;
    public string Folder = "";
    public bool OnBodySkeleton;
    public readonly List<string> Moved = new();
    public readonly List<string> Linked = new();
    public readonly List<string> Loose = new();
    public readonly List<string> Own = new();
    public int OnBody;
    public readonly List<string> Riders = new();
    public readonly List<string> Missing = new();

    public bool Gone => Slot.IsDestroyed;
    public bool Locked => ComesWith != null || Switch == null && Slot.ActiveSelf is ILinkable { IsDriven: true };
    public int Follows => Moved.Count + Linked.Count;

    public bool Worn => Switch is { IsDestroyed: false } toggle ? toggle.Holder.State.Value != OnHides : Slot.ActiveSelf.Value;
}

// what an imported avatar wears and what switches it, found from the package once the build is done
public sealed class UnityOutfit
{
    public const string Folder = "Clothing";

    public Slot Avatar = null!;
    public SkinnedMeshRenderer? Body;
    public string Set = "";
    public readonly List<UnityOutfitPiece> Pieces = new();
    // meshes nothing switches, the body's own left out
    public readonly List<UnityOutfitPiece> BodyParts = new();

    private static readonly ConditionalWeakTable<UnityImportResult, UnityOutfit> Found = new();

    internal static void Note(UnityImportResult result, UnityOutfit outfit) => Found.AddOrUpdate(result, outfit);

    public static UnityOutfit? Of(UnityImportResult? result) => result != null && Found.TryGetValue(result, out var outfit) ? outfit : null;

    public bool IsEmpty => !Pieces.Any(p => !p.Gone);

    public string BodyName => Body?.Slot.SlotName.Value ?? "";

    // folders where something follows the body come first
    public List<(string Folder, List<UnityOutfitPiece> Pieces, bool Clothing)> Groups()
    {
        var groups = new List<(string Folder, List<UnityOutfitPiece> Pieces, bool Clothing)>();
        foreach (var piece in Pieces)
        {
            if (piece.Gone)
                continue;
            int at = groups.FindIndex(g => g.Folder == piece.Folder);
            if (at < 0)
            {
                groups.Add((piece.Folder, new List<UnityOutfitPiece>(), false));
                at = groups.Count - 1;
            }
            groups[at].Pieces.Add(piece);
        }
        for (int i = 0; i < groups.Count; i++)
        {
            var (folder, pieces, _) = groups[i];
            groups[i] = (folder, pieces, pieces.Any(p => p.Follows + p.Loose.Count > 0));
        }
        return groups.OrderByDescending(g => g.Clothing).ToList();
    }

    public void SetWorn(UnityOutfitPiece piece, bool worn)
    {
        if (piece.Gone || piece.Locked || piece.Worn == worn)
            return;
        var toggle = piece.Switch is { IsDestroyed: false } own ? own.Holder : GiveSwitch(piece);
        bool on = worn != piece.OnHides;
        toggle.Set(on);
        toggle.Default.Value = on;
        // the rest of an either-or group starts off with it
        var group = toggle.ExclusiveGroup.Value;
        if (on && !string.IsNullOrEmpty(group))
            foreach (var other in Avatar.GetComponentsInChildren<AvatarToggle>())
                if (!ReferenceEquals(other, toggle) && other.ExclusiveGroup.Value == group)
                    other.Default.Value = false;
    }

    // a folder name, the menu splits paths on slashes
    public static string SetName(string name) => string.IsNullOrWhiteSpace(name) ? "Set" : name.Replace('/', ' ').Trim();

    public static Slot MenuOf(Slot avatar)
    {
        var menu = avatar.GetComponentsInChildren<AvatarMenu>().FirstOrDefault()?.Slot;
        if (menu != null)
            return menu;
        menu = avatar.AddSlot("Avatar Menu");
        menu.AttachComponent<AvatarMenu>();
        return menu;
    }

    public static AvatarToggle NewSwitch(Slot menu, string path, Slot piece)
    {
        bool active = piece.ActiveSelf.Value;
        var slot = menu.AddSlot(AvatarToggle.LabelOf(path, piece));
        var toggle = slot.AttachComponent<AvatarToggle>();
        toggle.Path.Value = path;
        toggle.State.Value = active;
        toggle.Default.Value = active;
        var driver = slot.AttachComponent<ValueSwitchDriver<bool>>();
        driver.OffValue.Value = false;
        driver.AddSwitch(toggle.State, true);
        driver.AddDrive(piece.ActiveSelf);
        return toggle;
    }

    private AvatarToggle GiveSwitch(UnityOutfitPiece piece)
    {
        var toggle = NewSwitch(MenuOf(Avatar), Folder + "/" + piece.Name, piece.Slot);
        piece.Switch = toggle;
        piece.OnHides = false;
        piece.Folder = Folder;
        BodyParts.Remove(piece);
        if (!Pieces.Contains(piece))
            Pieces.Add(piece);
        return toggle;
    }

    // the package's own switches stay, they can move more than this one piece. one under Clothing goes with it
    public void LeaveOut(UnityOutfitPiece piece)
    {
        if (piece.Gone)
            return;
        var gone = new List<Slot> { piece.Slot };
        if (piece.Switch is { IsDestroyed: false } toggle && toggle.Path.Value.StartsWith(Folder + "/", StringComparison.Ordinal)
            && toggle.Slot.GetComponent<ValueSwitchDriver<bool>>() != null)
            gone.Add(toggle.Slot);
        if (piece.Mesh != null && Set.Length > 0)
        {
            // bones another piece of the set still binds stay
            var kept = new HashSet<Slot>(Pieces.Where(p => !ReferenceEquals(p, piece) && !p.Gone && p.Mesh != null)
                .SelectMany(p => BonesOf(p.Mesh!)));
            gone.AddRange(Riding(Avatar, new[] { piece.Mesh }, new[] { piece.Slot }).Where(r => !kept.Any(k => ReferenceEquals(k, r) || k.IsDescendantOf(r))));
        }
        Destroy(Avatar.World, Tops(gone));
    }

    // a set found again from the wearer's menu: its switches under Clothing / Set, the slots they drive, and the bones the
    // set's meshes brought that hang off the body's now -xlinka
    public static List<Slot> SetSlots(Slot avatar, string set)
    {
        var found = new List<Slot>();
        var prefix = Folder + "/" + SetName(set) + "/";
        var states = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var toggle in avatar.GetComponentsInChildren<AvatarToggle>())
        {
            if (!toggle.Path.Value.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            found.Add(toggle.Slot);
            states.Add(toggle.State);
        }
        if (found.Count == 0)
            return found;
        // the drivers sit with the switch or in the garment, whichever built them
        var roots = new List<Slot>();
        foreach (var driver in avatar.GetComponentsInChildren<ValueSwitchDriver<bool>>())
        {
            if (!driver.Switches.Any(s => s != null && states.Contains(s)))
                continue;
            for (int i = 0; i < driver.Drives.Count; i++)
            {
                if (driver.Drives[i]?.Field is not SyncElement { Parent: Slot piece } || piece.IsDestroyed || !piece.IsDescendantOf(avatar))
                    continue;
                var root = piece;
                while (root.Parent != null && !ReferenceEquals(root.Parent, avatar))
                    root = root.Parent;
                // a switch the set put on the avatar's own parts doesnt make those parts the set's
                if (ReferenceEquals(root.Parent, avatar) && !Holds(avatar, root) && !roots.Contains(root))
                    roots.Add(root);
            }
        }
        found.AddRange(roots);
        found.AddRange(Riding(avatar, roots.SelectMany(r => r.GetComponentsInChildren<SkinnedMeshRenderer>()), roots));
        return Tops(found);
    }

    public static bool TakeOff(Slot avatar, string set)
    {
        var gone = SetSlots(avatar, set);
        if (gone.Count == 0)
            return false;
        Destroy(avatar.World, gone);
        return true;
    }

    // the body's skeleton is the one its solver poses, else the one on the avatar slot itself
    internal static SkeletonBuilder? BodySkeleton(Slot avatar)
        => OwnParts.Component<AvatarIK>(avatar)?.Skeleton.Target ?? avatar.GetComponent<SkeletonBuilder>();

    // a branch that carries the body's skeleton or a mesh drawn on it is the avatar's own
    private static bool Holds(Slot avatar, Slot root)
    {
        var body = BodySkeleton(avatar);
        if (body == null)
            return true;
        if (ReferenceEquals(body.Slot, root) || body.Slot.IsDescendantOf(root) || body.BoneSlots.Any(b => b != null && (ReferenceEquals(b, root) || b.IsDescendantOf(root))))
            return true;
        return root.GetComponentsInChildren<SkinnedMeshRenderer>().Any(r => ReferenceEquals(r.Skeleton.Target, body));
    }

    // bones the meshes bind that the body's skeleton doesnt have, that no other mesh on the avatar binds and that hold
    // nothing another mesh needs. destroying a body bone here would take the avatar apart, so anything in doubt stays
    private static List<Slot> Riding(Slot avatar, IEnumerable<SkinnedMeshRenderer> meshes, IReadOnlyCollection<Slot> sets)
    {
        var body = BodySkeleton(avatar);
        if (body == null)
            return new List<Slot>();
        var bodyBones = new HashSet<Slot>(body.BoneSlots.Where(b => b != null).Select(b => b!));
        var mine = meshes.ToList();
        var others = new List<Slot>();
        foreach (var renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (mine.Contains(renderer) || sets.Any(r => renderer.Slot.IsDescendantOf(r)))
                continue;
            others.AddRange(BonesOf(renderer));
        }
        var riders = new HashSet<Slot>();
        foreach (var mesh in mine)
            foreach (var bone in BonesOf(mesh))
                if (bone != null && !bone.IsDestroyed && !bodyBones.Contains(bone) && bone.IsDescendantOf(avatar)
                    && !sets.Any(r => bone.IsDescendantOf(r)))
                    riders.Add(bone);
        return Tops(riders).Where(r => !bodyBones.Any(b => b.IsDescendantOf(r)) && !others.Any(b => ReferenceEquals(b, r) || b.IsDescendantOf(r))).ToList();
    }

    // the bones a mesh is drawn with, its own list and its skeleton's, imports often leave the list empty
    internal static IEnumerable<Slot> BonesOf(SkinnedMeshRenderer mesh)
    {
        var bones = mesh.Bones.Where(b => b != null).Select(b => b!);
        if (mesh.Skeleton.Target is { IsDestroyed: false } skeleton)
            bones = bones.Concat(skeleton.BoneSlots.Where(b => b != null).Select(b => b!));
        return bones.Where(b => !b.IsDestroyed).Distinct();
    }

    private static List<Slot> Tops(IEnumerable<Slot> slots)
    {
        var all = slots.Distinct().ToList();
        return all.Where(s => !all.Any(o => !ReferenceEquals(o, s) && s.IsDescendantOf(o))).ToList();
    }

    private static void Destroy(World? world, List<Slot> slots)
    {
        var undo = SlotExistenceUndoBatch.Destroy(world, slots);
        if (undo != null)
            InspectorUndo.Record(world, undo);
        else
            foreach (var slot in slots)
                if (!slot.IsDestroyed)
                    slot.Destroy();
    }
}
