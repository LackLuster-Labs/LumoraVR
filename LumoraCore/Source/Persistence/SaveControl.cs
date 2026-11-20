// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Persistence;

public sealed class SaveControl
{
    private readonly Dictionary<Type, int> _typeVersions = new();
    private Dictionary<string, int>? _savedTypeVersions;

    public ReferenceTranslator ReferenceTranslator { get; }

    public IWorldElement SaveRoot { get; }

    // false by default and saves only persistent content, graph saves set this true while writing
    // collected asset dependencies so theyre emitted whatever their slots persistence
    public bool SaveNonPersistent { get; set; }

    // applied to every saved reference, return RefID.Null to drop it. graph saves null refs leaving the subtree and
    // its collected dependencies
    public Func<RefID, RefID>? ReferenceFilter { get; set; }

    // bones a chain swings on the saving machine and what each holds at rest, Slot.Save writes that over the swing -xlinka
    internal Dictionary<Slot, (floatQ? Turn, float3? Position)>? SwungBones { get; set; }

    private HashSet<Slot>? _leftOutSlots;
    private HashSet<Component>? _leftOutAssets;

    // call before ReserveSubtreeIdentities
    public void LeaveOut(HashSet<Slot> slots, HashSet<Component> assets)
    {
        _leftOutSlots = slots;
        _leftOutAssets = assets;
    }

    public bool LeavesOut(Slot slot) => _leftOutSlots != null && _leftOutSlots.Contains(slot);

    public bool LeavesOut(Component component)
        => (_leftOutComponents != null && _leftOutComponents.Contains(component))
            || (_leftOutAssets != null && _leftOutAssets.Contains(component)
                && !(component is IAssetProvider provider && _referencedAssets != null && _referencedAssets.Contains(provider)));

    private HashSet<Component>? _leftOutComponents;

    // components left out, the slots holding them still go. call before ReserveSubtreeIdentities
    public void LeaveOutComponents(IEnumerable<Component> components)
    {
        _leftOutComponents ??= new HashSet<Component>();
        _leftOutComponents.UnionWith(components);
    }

    // undo snapshot of a delete, everything shared comes back and a non persistent slot or component gets marked
    // "Transient"
    // so it comes back non persistent. the Persistent flags themselves are never saved -xlinka
    public bool KeepAll { get; set; }

    public const string TransientKey = "Transient";

    // save target written whatever its persistence so a panel kept out of world saves still reaches inventory whole
    // children and everything else follow persistence -xlinka
    public bool Writes(Slot slot) => slot.IsPersistent || ReferenceEquals(slot, SaveRoot) || KeepAll && !slot.IsLocalElement;

    public bool Writes(Component component)
        => component.IsPersistent || component.Persistent && component.Slot != null && ReferenceEquals(component.Slot, SaveRoot)
            || KeepAll && !component.IsLocalElement;

    public SaveControl(IWorldElement saveRoot, ReferenceTranslator referenceTranslator)
    {
        SaveRoot = saveRoot;
        ReferenceTranslator = referenceTranslator;
    }

    // a null reference encodes as a null value
    public DataTreeValue SaveReference(RefID reference)
    {
        if (ReferenceFilter != null)
            reference = ReferenceFilter(reference);
        if (reference == RefID.Null)
            return new DataTreeValue((string?)null);
        return DataTreeValue.RawString(ReferenceTranslator.Fetch(reference).ToString());
    }


    // REFERENCE IDENTITY RESERVATION
    // Worker.Save only writes "<name>-ID" for members known to be referenced so a ref serialized AFTER its target
    // loads back fucking empty. before writing walk references under the save root and claim each targets GUID
    // targets only, extra keys scale with reference count not world size -xlinka

    // call once, before saving
    public void ReserveSubtreeIdentities(Slot root)
    {
        if (root == null || !Writes(root) || LeavesOut(root))
            return;

        ReserveWorkerIdentities(root);

        foreach (var component in root.Components)
        {
            if (component != null && Writes(component))
                ReserveWorkerIdentities(component);
        }

        foreach (var child in root.Children)
            ReserveSubtreeIdentities(child);
    }

    // for workers written outside a slot walk, e.g. a graph save's collected asset dependencies
    public void ReserveWorkerIdentities(Worker worker)
    {
        if (worker == null)
            return;

        // the reserve walk sees every worker the save will write so version stamps ride along, no second traversal
        // types with no declared version cost one memoised lookup -xlinka
        RegisterTypeVersion(worker.WorkerType, TypeVersioning.GetDeclaredVersion(worker.WorkerType));

        // keep the ORIGINAL files version stamp or the build reads this as version 0 and migrates current data, total mess -xlinka
        if (worker is UnresolvedComponent { HasPreservedData: true } preserved)
        {
            RegisterSavedTypeVersion(preserved.MissingType.Value, preserved.MissingTypeVersion.Value);
            preserved.NameIdentities(ReferenceTranslator);
        }

        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            var member = worker.GetSyncMember(i);
            if (member != null)
                ReserveMemberIdentities(member);
        }
    }

    // for a save rooted at a single member rather than a worker, e.g. an undo record of one list element
    public void ReserveMemberIdentities(ISyncMember member)
    {
        // non-persistent member never reaches the tree, nothing to resolve on load
        if (member is SyncElement { IsPersistent: false })
            return;

        switch (member)
        {
            case ISyncRef syncRef:
                // raw RefID not the resolved target, its what SyncRef.Save writes and costs no registry lookup
                Reserve(syncRef.Value);
                if (_referencedAssets != null && syncRef.Target is IAssetProvider asset)
                    _referencedAssets.Add(asset);
                break;
            default:
                // lists, sync objects and composite entries. a texture on a material property is a reference inside a list element
                foreach (var (_, child) in Worker.InnerMembers(member))
                    ReserveMemberIdentities(child);
                break;
        }
    }

    // ASSETS THE TREE DOES NOT HOLD
    // a persistent ref can point at a provider outside the save like an orb in a held tool or one parked by undo
    // reserve walk notes the providers, the save writes the ones its tree doesnt hold beside it -xlinka
    private HashSet<IAssetProvider>? _referencedAssets;

    // call before ReserveSubtreeIdentities
    public void TrackReferencedAssets() => _referencedAssets ??= new HashSet<IAssetProvider>();

    // both lists ordered by RefID so an unchanged world hashes the same
    public void CollectUnsavedAssets(Slot root, List<Component> kept, List<Slot> carried)
    {
        if (_referencedAssets == null || root == null)
            return;

        var carriedSaved = new HashSet<Slot>();
        var seen = new HashSet<Component>();
        var queue = new Queue<Component>();

        bool Written(Component component)
            => component.IsDestroyed || component.IsLocalElement
            || (component.IsPersistent && (carriedSaved.Contains(component.Slot) || SlotWrittenUnder(component.Slot, root)));

        void Consider(IWorldElement? element)
        {
            if (element is IAssetProvider and Component component && !Written(component) && seen.Add(component))
                queue.Enqueue(component);
        }

        void ConsiderReferencesOf(Worker worker)
        {
            for (int i = 0; i < worker.SyncMemberCount; i++)
            {
                if (worker.GetSyncMember(i) is not { } member)
                    continue;
                foreach (var target in Worker.CollectMemberReferences(member, assetRefOnly: true, persistentOnly: false))
                    Consider(target);
            }
        }

        foreach (var asset in _referencedAssets)
            Consider(asset);

        while (queue.Count > 0)
        {
            var component = queue.Dequeue();
            kept.Add(component);
            ConsiderReferencesOf(component);
            if (component is not IAssetSlotDependencies carrier)
                continue;
            foreach (var slot in carrier.SlotDependencies)
            {
                if (slot == null || slot.IsDestroyed || slot.IsLocalElement || !slot.IsPersistent
                    || carriedSaved.Contains(slot) || SlotWrittenUnder(slot, root))
                    continue;
                var subtree = new HashSet<Slot>();
                slot.GenerateSavedHierarchy(subtree);
                carried.RemoveAll(subtree.Contains);
                carried.Add(slot);
                carriedSaved.UnionWith(subtree);
                foreach (var held in subtree)
                {
                    ConsiderReferencesOf(held);
                    foreach (var inner in held.Components)
                    {
                        if (inner.IsPersistent)
                            ConsiderReferencesOf(inner);
                    }
                }
            }
        }

        kept.RemoveAll(component => component.IsPersistent && carriedSaved.Contains(component.Slot));
        kept.Sort(ByRefID);
        carried.Sort(ByRefID);
    }

    private static int ByRefID(IWorldElement a, IWorldElement b) => a.ReferenceID.RawValue.CompareTo(b.ReferenceID.RawValue);

    // true when a save of root writes this slot, ie it hangs from root through persistent, shared slots only
    private static bool SlotWrittenUnder(Slot? slot, Slot root)
    {
        while (slot != null && !ReferenceEquals(slot, root))
        {
            if (slot.IsLocalElement || !slot.IsPersistent)
                return false;
            slot = slot.Parent;
        }
        return slot != null;
    }

    private void Reserve(RefID target)
    {
        if (target == RefID.Null)
            return;

        // graph saves null refs leaving the subtree and never write their targets, reserving would burn GUIDs the
        // file never mentions
        if (ReferenceFilter != null && ReferenceFilter(target) == RefID.Null)
            return;

        ReferenceTranslator.Fetch(target);
    }

    // lets the loader detect and migrate older serialized data
    public void RegisterTypeVersion(Type type, int version)
    {
        if (version > 0)
            _typeVersions.TryAdd(type, version);
    }

    // stamp with no local Type behind it, a preserved component carrying its original file's version
    public void RegisterSavedTypeVersion(string typeName, int version)
    {
        if (version <= 0 || string.IsNullOrEmpty(typeName))
            return;
        _savedTypeVersions ??= new Dictionary<string, int>(StringComparer.Ordinal);
        _savedTypeVersions.TryAdd(typeName, version);
    }

    public void StoreTypeVersions(DataTreeDictionary dictionary)
    {
        foreach (var (type, version) in _typeVersions)
        {
            if (type.FullName != null)
                dictionary.AddOrUpdate(type.FullName, version);
        }

        if (_savedTypeVersions == null)
            return;

        foreach (var (typeName, version) in _savedTypeVersions)
        {
            // a live type with the same name already set it, the carried stamp only fills names this build has nothing for
            if (!dictionary.ContainsKey(typeName))
                dictionary.Add(typeName, version);
        }
    }
}
