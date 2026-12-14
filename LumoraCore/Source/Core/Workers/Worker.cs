// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public abstract class Worker : IWorker
{
    protected readonly WorkerInitInfo InitInfo;

    // every sync member in index order, snapshotted once at init. init, change hookup, save/load and per-frame
    // GetSyncMember read this, no reflection
    // empty until InitializeWorker fills it -xlinka
    private ISyncMember[] _syncMemberTable = Array.Empty<ISyncMember>();

    public World World { get; private set; } = null!;
    public IWorldElement? Parent { get; private set; }

    public RefID ReferenceID { get; private set; } = RefID.Null;
    public bool IsLocalElement { get; private set; }

    // id minted in this machines allocation, on the host the authority byte counts too for content built before its
    // user exists
    // OnInit is NOT this test, a component made mid-session turns up at every peer marked new and runs OnInit there too -xlinka
    public bool IsMintedHere
    {
        get
        {
            if (IsLocalElement)
                return true;
            var world = World;
            if (world == null || ReferenceID.IsNull)
                return false;
            byte owner = ReferenceID.GetUserByte();
            if (world.IsAuthority)
                return owner == RefIDConstants.AUTHORITY_BYTE || world.LocalUser?.HoldsByte(owner) == true;
            // a clients byte reads 0 till the hosts values arrive and 0 is the authoritys, so nothing counts as
            // minted here until then
            var local = world.LocalUser;
            return local != null && local.AllocationIDEnd.Value != 0 && local.AllocationID.Value == owner;
        }
    }
    public bool IsDestroyed { get; protected set; }
    public bool IsInitialized { get; private set; }

    public virtual bool IsPersistent => true;
    public virtual bool IsRemoved => IsDestroyed;
    public bool PreserveWithAssets => InitInfo.PreserveWithAssets;
    public bool DontDuplicate => InitInfo.DontDuplicate;
    public bool GloballyRegistered => InitInfo.RegisterGlobally;

    public Type WorkerType => GetType();
    public string WorkerTypeName => WorkerType.FullName!;

    public int SyncMemberCount => InitInfo.SyncMemberFields.Length;

    protected Worker()
    {
        InitInfo = WorkerInitializer.GetInitInfo(GetType());
    }

    public IEnumerable<ISyncMember> SyncMembers
    {
        get
        {
            for (int i = 0; i < SyncMemberCount; i++)
            {
                yield return GetSyncMember(i);
            }
        }
    }

    // before init (a detached worker being inspected) the table is empty and fields are read live
    public virtual ISyncMember GetSyncMember(int index)
    {
        var table = _syncMemberTable;
        if (index < table.Length)
        {
            return table[index];
        }

        var live = new ISyncMember?[SyncMemberCount];
        InitInfo.FillSyncMembers(this, live);
        return live[index]!;
    }

    public FieldInfo GetSyncMemberFieldInfo(int index)
    {
        return InitInfo.SyncMemberFields[index];
    }

    public string GetSyncMemberName(int index)
    {
        return InitInfo.SyncMemberNames[index];
    }

    public int ListedMethodCount => InitInfo.ListedMethods.Length;

    public MethodInfo GetSyncMethod(int index) => InitInfo.ListedMethods[index];

    public MethodInfo? GetSyncMethod(string name)
    {
        var index = IndexOfSyncMethod(name);
        return index >= 0 ? InitInfo.ListedMethods[index] : null;
    }

    public int IndexOfSyncMethod(string name)
        => !string.IsNullOrEmpty(name) && InitInfo.ListedMethodNameToIndex.TryGetValue(name, out var index) ? index : -1;

    public bool IsListedSyncMethod(string name) => IndexOfSyncMethod(name) >= 0;

    // SCHEDULING
    // no-ops once the worker has no world (detached/destroyed)

    public virtual void RunSynchronously(Action action) => World?.RunSynchronously(action);

    public virtual void RunInUpdates(int updateCount, Action action) => World?.RunInUpdates(updateCount, action);

    public void RunInSeconds(float seconds, Action action) => World?.RunInSeconds(seconds, action);

    public Task DelaySeconds(float seconds) => World?.DelaySeconds(seconds) ?? Task.CompletedTask;

    // worker gone, the next world-bound switch cancels the task. StartGlobalTask for work that must finish
    public void StartTask(Func<Task> task) => WorldContext.Start(World, this, task);

    // same with one argument, no closure
    public void StartTask<T>(Func<T, Task> task, T argument) => WorldContext.Start(World, this, task, argument);

    // outlives the worker, dies with the world. for work that must finish after the component is gone, flushing a
    // write, an upload
    public void StartGlobalTask(Func<Task> task) => WorldContext.Start(World, null, task);

    public void StartCoroutine(IEnumerator routine) => World?.StartCoroutine(routine);

    // VALUE COPY
    // shallow, references shared, Slot.Duplicate for a deep clone. [DontCopy] and non-field members skipped

    public void CopyValues(Worker source)
    {
        if (source == null || source.GetType() != GetType())
            return;

        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (InitInfo.SyncMemberDontCopy[i])
                continue;
            try { CopyMember(source.GetSyncMember(i), GetSyncMember(i)); }
            catch (Exception ex) { LumoraLogger.Warn($"CopyValues: member '{GetSyncMemberName(i)}' on {WorkerTypeName} failed: {ex.Message}"); }
        }
    }

    // lists copy per entry and entries per member. skip it and a material keeping its values in a list copies blank,
    // plain fucking white
    private static void CopyMember(ISyncMember? from, ISyncMember? to)
    {
        if (from == null || to == null || from.GetType() != to.GetType())
            return;
        // host-only member, a guest's copy leaves it for the host to fill
        if (to is ConflictingSyncElement { IsHostOnly: true } hostOnly && hostOnly.World?.IsAuthority == false)
            return;
        if (from is ISyncList fromList && to is ISyncList toList)
        {
            for (int i = 0; i < fromList.Count; i++)
                CopyMember(fromList.GetElement(i), i < toList.Count ? toList.GetElement(i) : toList.AddElement());
            return;
        }
        if (from is ISyncMemberCopy && to is ISyncMemberCopy copies)
        {
            copies.CopyFromSource(from, CopyMember);
            return;
        }
        if (from is SyncElement { MemberType: SyncMemberType.Object })
        {
            var done = new List<ISyncMember>();
            foreach (var member in Slot.CompositeMembers(from.GetType()))
            {
                if (Slot.MemberValue(member, from) is ISyncMember inner && !done.Contains(inner))
                {
                    done.Add(inner);
                    CopyMember(inner, Slot.MemberValue(member, to) as ISyncMember);
                }
            }
            return;
        }
        if (from is IField source && to is IField target)
            target.BoxedValue = source.BoxedValue;
    }

    // returns the field names that got NO value, so a type change can report what it dropped
    public List<string> CopyProperties(Worker source)
    {
        var skipped = new List<string>();
        if (source == null)
            return skipped;

        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (InitInfo.SyncMemberDontCopy[i])
                continue;
            if (GetSyncMember(i) is not IField target)
                continue;

            var name = GetSyncMemberName(i);
            var src = source.TryGetField(name);
            if (src == null || !CanCopyBetween(src, target))
            {
                skipped.Add(name);
                continue;
            }

            try { target.BoxedValue = src.BoxedValue; }
            catch (Exception ex)
            {
                skipped.Add(name);
                LumoraLogger.Warn($"CopyProperties: member '{name}' on {WorkerTypeName} failed: {ex.Message}");
            }
        }
        return skipped;
    }

    private static bool CanCopyBetween(IField source, IField destination)
    {
        if (source.ValueType != destination.ValueType)
            return false;
        if (source is ISyncRef sourceRef && destination is ISyncRef destinationRef)
            return destinationRef.TargetType.IsAssignableFrom(sourceRef.TargetType);
        return true;
    }

    // RESET
    // references get cleared not null-assigned, the RefID must drop too
    // driven members skip, next grant overwrites -xlinka

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, object?[]> _typeDefaults = new();

    public virtual int ResetMembers()
    {
        var defaults = GetTypeDefaults(GetType(), InitInfo);
        int reset = 0;

        for (int i = 0; i < SyncMemberCount; i++)
        {
            var member = GetSyncMember(i);
            if (member is not IField field || !field.CanWrite)
                continue;
            if (member is SyncElement { IsBlockedByDrive: true })
                continue;

            try
            {
                if (member is ISyncRef syncRef)
                {
                    syncRef.Clear();
                }
                else
                {
                    field.BoxedValue = defaults[i]!;
                }
                reset++;
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"ResetMembers: member '{GetSyncMemberName(i)}' on {WorkerTypeName} failed: {ex.Message}");
            }
        }

        return reset;
    }

    private static object?[] GetTypeDefaults(Type workerType, WorkerInitInfo info)
    {
        if (_typeDefaults.TryGetValue(workerType, out var cached))
            return cached;

        var defaults = new object?[info.SyncMemberFields.Length];
        Worker? probe = null;
        try
        {
            probe = Activator.CreateInstance(workerType) as Worker;
        }
        catch (Exception)
        {
            // a type that can't be built detached still gets defaults below
        }

        var probeMembers = new ISyncMember?[defaults.Length];
        if (probe != null)
        {
            try
            {
                info.FillSyncMembers(probe, probeMembers);
            }
            catch (Exception)
            {
            }
        }

        for (int i = 0; i < defaults.Length; i++)
        {
            if (info.DefaultValues[i] != null)
            {
                defaults[i] = info.DefaultValues[i];
                continue;
            }

            object? value = null;
            if (probe != null)
            {
                try
                {
                    value = (probeMembers[i] as IField)?.BoxedValue;
                }
                catch (Exception)
                {
                    value = null;
                }
            }

            if (value == null)
            {
                var valueType = (probeMembers[i] as IField)?.ValueType;
                value = valueType is { IsValueType: true } ? Activator.CreateInstance(valueType) : null;
            }

            defaults[i] = value;
        }

        _typeDefaults.TryAdd(workerType, defaults);
        return defaults;
    }

    // PERMISSION GATE
    // atomicity guard not the enforcement, per-member writes stay gated underneath -xlinka
    protected static bool AuthorizeStructuralChange(
        World? world,
        DataModelPermissionAction action,
        DataModelPermissionSurface surface,
        IWorldElement? target,
        IWorldElement? parent,
        bool throwOnError = true)
    {
        var permissions = world?.DataModelPermissions;
        if (permissions == null)
            return true;

        var request = new DataModelPermissionRequest(
            world, null, target, parent, target, surface, action, isNetwork: false);

        if (permissions.Authorize(request, out var reason))
            return true;

        if (throwOnError)
            throw new UnauthorizedAccessException(reason ?? "datamodel mutation denied");

        return false;
    }

    public static void MapMembersOnto(Worker source, Worker target, Dictionary<RefID, IWorldElement> map)
    {
        if (source == null || target == null || map == null || source.GetType() != target.GetType())
            return;

        map[source.ReferenceID] = target;
        int count = System.Math.Min(source.SyncMemberCount, target.SyncMemberCount);
        for (int i = 0; i < count; i++)
        {
            MapMemberPair(source.GetSyncMember(i), target.GetSyncMember(i), map);
        }
    }

    private static void MapMemberPair(ISyncMember? source, ISyncMember? target, Dictionary<RefID, IWorldElement> map)
    {
        if (source == null || target == null)
            return;

        if (target is IWorldElement targetElement)
            map[source.ReferenceID] = targetElement;

        if (source is ISyncList sourceList && target is ISyncList targetList)
        {
            if (sourceList.Count != targetList.Count)
                return;
            for (int i = 0; i < sourceList.Count; i++)
            {
                MapMemberPair(sourceList.GetElement(i), targetList.GetElement(i), map);
            }
        }
        else if (source is ISyncObject sourceObject && target is ISyncObject targetObject)
        {
            var sourceMembers = sourceObject.SyncMembers;
            var targetMembers = targetObject.SyncMembers;
            if (sourceMembers == null || targetMembers == null || sourceMembers.Count != targetMembers.Count)
                return;
            for (int i = 0; i < sourceMembers.Count; i++)
            {
                MapMemberPair(sourceMembers[i], targetMembers[i], map);
            }
        }
        else if (source is SyncElement { MemberType: SyncMemberType.Object }
            && target is SyncElement { MemberType: SyncMemberType.Object })
        {
            var targetMembers = new Dictionary<string, ISyncMember>(StringComparer.Ordinal);
            foreach (var (name, member) in InnerMembers(target))
                targetMembers[name] = member;
            foreach (var (name, member) in InnerMembers(source))
            {
                if (targetMembers.TryGetValue(name, out var paired) && member.GetType() == paired.GetType())
                    MapMemberPair(member, paired, map);
            }
        }
    }

    // PERSISTENCE
    // { ID, memberName: member.Save(), ... }. Slot overrides it to write child slots, its components serialize
    // through the "Components" member

    public virtual DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("ID", control.SaveReference(ReferenceID));
        for (int i = 0; i < SyncMemberCount; i++)
        {
            var member = GetSyncMember(i);
            if (member == null)
                continue;
            var memberName = GetSyncMemberName(i);

            if (!ShouldSerializeMember(member))
            {
                // an excluded value may still need an ID: links and earlier references must resolve to the same member - xlinka
                if (NeedsSavedIdentity(member, control))
                    dictionary.Add(memberName + "-ID", control.SaveReference(member.ReferenceID));
                continue;
            }

            try
            {
                dictionary.Add(memberName, member.Save(control));

                // saved value carries no identity, a drive or binding aimed at this member comes back empty without
                // it
                // conditional, a GUID on every member is real weight in a large world -xlinka
                if (NeedsSavedIdentity(member, control))
                    dictionary.Add(memberName + "-ID", control.SaveReference(member.ReferenceID));

                // list elements and fields inside them have no key to write an ID beside so referenced ones go by
                // path under the member
                // "2" = third element, "2/Texture" = a field inside it -xlinka
                if (SaveInnerIdentities(member, control) is { } inner)
                    dictionary.Add(memberName + "-IDs", inner);
            }
            catch (NotSupportedException ex)
            {
                // the value is gone from this save, say so or nobody finds out till the next reload -xlinka
                Logging.Logger.Warn($"Save: {GetType().Name}.{memberName} not saved: {ex.Message}");
                dictionary.Add(memberName + "-ID", control.SaveReference(member.ReferenceID));
            }
        }
        return dictionary;
    }

    // a linked member is held by a drive or hook whatever the save order. a minted GUID only covers references saved
    // earlier, one saved after its target slips through, so links are the reliable half -xlinka
    private static bool NeedsSavedIdentity(ISyncMember member, SaveControl control)
        => member is ILinkable { IsLinked: true }
        || control.ReferenceTranslator.HasLocal(member.ReferenceID);

    private static DataTreeDictionary? SaveInnerIdentities(ISyncMember member, SaveControl control)
    {
        DataTreeDictionary? identities = null;
        SaveInnerIdentities(member, string.Empty, control, ref identities);
        return identities;
    }

    private static void SaveInnerIdentities(ISyncMember member, string path, SaveControl control, ref DataTreeDictionary? identities)
    {
        foreach (var (key, inner) in InnerMembers(member))
        {
            if (inner is SyncElement { IsPersistent: false })
                continue;
            bool named = inner.ReferenceID != RefID.Null && NeedsSavedIdentity(inner, control);
            if (!named && !HoldsMembers(inner))
                continue;
            var at = path.Length == 0 ? key : path + "/" + key;
            if (named)
                (identities ??= new DataTreeDictionary()).Add(at, control.SaveReference(inner.ReferenceID));
            SaveInnerIdentities(inner, at, control, ref identities);
        }
    }

    private static void LoadInnerIdentities(ISyncMember member, DataTreeDictionary identities, LoadControl control)
    {
        foreach (var (path, identity) in identities.Children)
        {
            ISyncMember? at = member;
            foreach (var key in path.Split('/'))
                at = at == null ? null : InnerMember(at, key);
            if (at != null && at.ReferenceID != RefID.Null)
                control.AssociateReference(at.ReferenceID, identity);
        }
    }

    private static ISyncMember? InnerMember(ISyncMember member, string key)
    {
        if (member is ISyncList list)
            return int.TryParse(key, out int index) && index >= 0 && index < list.Count ? list.GetElement(index) : null;
        foreach (var (name, inner) in InnerMembers(member))
        {
            if (name == key)
                return inner;
        }
        // a field inside a composite renamed since the save still answers to its old name
        if (member is SyncElement { MemberType: SyncMemberType.Object })
        {
            foreach (var field in CompositeFields(member.GetType()))
            {
                if (field.GetCustomAttribute<OldNameAttribute>() is { } old && Array.IndexOf(old.OldNames, key) >= 0)
                    return field.GetValue(member) as ISyncMember;
            }
        }
        return null;
    }

    public virtual void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;

        var idNode = dictionary.TryGetNode("ID");
        if (idNode != null)
            control.AssociateReference(ReferenceID, idNode);

        for (int i = 0; i < SyncMemberCount; i++)
        {
            var member = GetSyncMember(i);
            if (member == null)
                continue;
            var memberName = GetSyncMemberName(i);

            // bind <name>-ID before reading the value, including non-codeable or excluded members, so waiting references resolve
            // neither key means absent: keep the constructed value for OnStart defaults
            // explicitly loaded members suppress attach defaults - xlinka
            var memberIdNode = dictionary.TryGetNode(memberName + "-ID") ?? OldMemberNode(dictionary, memberName, "-ID");
            if (memberIdNode != null)
                control.AssociateReference(member.ReferenceID, memberIdNode);

            if (!ShouldSerializeMember(member))
                continue;

            // renamed member, fall back to its [OldName] aliases so the old key still loads
            var memberNode = dictionary.TryGetNode(memberName) ?? OldMemberNode(dictionary, memberName, "");

            if (memberNode == null)
                continue;

            if (member is SyncElement syncElement)
                syncElement.ValueCameFromData = true;

            try
            {
                member.Load(memberNode, control);
                if (HoldsMembers(member) && (dictionary.TryGetDictionary(memberName + "-IDs")
                    ?? OldMemberNode(dictionary, memberName, "-IDs") as DataTreeDictionary) is { } inner)
                    LoadInnerIdentities(member, inner, control);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Worker.Load: member '{memberName}' on {WorkerTypeName} failed: {ex.Message}");
            }
        }
    }

    // a renamed member was saved under its old name, value and identity keys alike - xlinka
    private DataTreeNode? OldMemberNode(DataTreeDictionary dictionary, string memberName, string suffix)
    {
        if (InitInfo.OldSyncMemberNames == null || !InitInfo.OldSyncMemberNames.TryGetValue(memberName, out var oldNames))
            return null;
        foreach (var oldName in oldNames)
        {
            if (dictionary.TryGetNode(oldName + suffix) is { } node)
                return node;
        }
        return null;
    }

    // the member that used to go by this name, -1 for none
    public int IndexOfOldMemberName(string name)
    {
        if (InitInfo.OldSyncMemberNames == null || string.IsNullOrEmpty(name))
            return -1;
        foreach (var (current, oldNames) in InitInfo.OldSyncMemberNames)
        {
            if (oldNames.Contains(name) && InitInfo.SyncMemberNameToIndex.TryGetValue(current, out var index))
                return index;
        }
        return -1;
    }

    protected virtual bool ShouldSerializeMember(ISyncMember member)
        => member is not SyncElement { IsPersistent: false };

    public int IndexOfMember(ISyncMember member)
    {
        if (member == null)
            return -1;

        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (GetSyncMember(i) == member)
            {
                return i;
            }
        }
        return -1;
    }

    public IField TryGetField(string name)
    {
        if (string.IsNullOrEmpty(name))
            return null!;

        if (InitInfo.SyncMemberNameToIndex.TryGetValue(name, out var index))
        {
            return (GetSyncMember(index) as IField) ?? null!;
        }

        // a clip or script made before a rename still asks by the old name
        int old = IndexOfOldMemberName(name);
        if (old >= 0)
            return (GetSyncMember(old) as IField) ?? null!;

        return null!;
    }

    public IField<T> TryGetField<T>(string name)
    {
        return (TryGetField(name) as IField<T>) ?? null!;
    }

    public virtual IEnumerable<IWorldElement> GetReferencedObjects(bool assetRefOnly, bool persistentOnly = true)
    {
        for (int i = 0; i < SyncMemberCount; i++)
        {
            var member = GetSyncMember(i);
            if (member == null)
            {
                continue;
            }

            foreach (var referenced in CollectMemberReferences(member, assetRefOnly, persistentOnly))
            {
                yield return referenced;
            }
        }
    }

    internal static IEnumerable<IWorldElement> CollectMemberReferences(ISyncMember member, bool assetRefOnly, bool persistentOnly)
    {
        if (member is ISyncRef syncRef)
        {
            var target = syncRef.Target;
            if (target == null)
            {
                yield break;
            }

            bool isAsset = syncRef is IAssetRef
                || target is IAssetProvider
                || (target is Worker worker && worker.PreserveWithAssets);

            if (assetRefOnly && !isAsset)
            {
                yield break;
            }
            // asset refs stay even when non-persistent, the asset has to travel with the content
            if (persistentOnly && !target.IsPersistent && !isAsset)
            {
                yield break;
            }

            yield return target;
        }
        else
        {
            foreach (var (_, inner) in InnerMembers(member))
            {
                foreach (var referenced in CollectMemberReferences(inner, assetRefOnly, persistentOnly))
                {
                    yield return referenced;
                }
            }
        }
    }

    // list elements by index, sync object members and composite entry fields by name
    // the one walk for looking inside members, so refs a save follows, ids it allows and identities it writes all see
    // the same set -xlinka
    internal static IEnumerable<(string Key, ISyncMember Member)> InnerMembers(ISyncMember member)
        => HoldsMembers(member) ? WalkInnerMembers(member) : Array.Empty<(string, ISyncMember)>();

    private static bool HoldsMembers(ISyncMember member)
        => member is ISyncList or ISyncObject or SyncElement { MemberType: SyncMemberType.Object };

    private static IEnumerable<(string Key, ISyncMember Member)> WalkInnerMembers(ISyncMember member)
    {
        switch (member)
        {
            case ISyncList list:
                for (int i = 0; i < list.Count; i++)
                {
                    if (list.GetElement(i) is { } element)
                        yield return (i.ToString(), element);
                }
                break;
            case ISyncObject syncObject:
                foreach (var child in syncObject.SyncMembers)
                {
                    if (child != null)
                        yield return (child.Name ?? string.Empty, child);
                }
                break;
            case SyncElement { MemberType: SyncMemberType.Object }:
                foreach (var field in CompositeFields(member.GetType()))
                {
                    if (field.GetValue(member) is ISyncMember child)
                        yield return (field.Name, child);
                }
                break;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, FieldInfo[]> _compositeFields = new();

    // readonly ISyncMember fields only, same as member discovery
    private static FieldInfo[] CompositeFields(Type type) => _compositeFields.GetOrAdd(type, static t =>
        Array.FindAll(t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance),
            field => field.IsInitOnly && typeof(ISyncMember).IsAssignableFrom(field.FieldType)));

    public virtual string ParentHierarchyToString()
    {
        return WorkerType.Name;
    }

    // fields are readonly and never rewritten, so the table snapshot stays correct for the worker's life
    protected virtual void InitializeSyncMembers()
    {
        var table = new ISyncMember?[SyncMemberCount];
        InitInfo.FillSyncMembers(this, table);
        for (int i = 0; i < table.Length; i++)
        {
            var member = table[i];
            if (member == null)
            {
                var field = InitInfo.SyncMemberFields[i];
                member = Activator.CreateInstance(field.FieldType) as ISyncMember;
                if (member == null)
                {
                    throw new InvalidOperationException($"Failed to create sync member for field {field.Name} on {GetType().FullName}");
                }
                field.SetValue(this, member);
                table[i] = member;
            }

            if (member is SyncElement syncElement)
            {
                if (InitInfo.SyncMemberNonpersistent[i])
                {
                    syncElement.MarkNonPersistent();
                }
                if (InitInfo.SyncMemberNonDrivable[i])
                {
                    syncElement.MarkNonDrivable();
                }
            }
        }
        _syncMemberTable = table!;
    }


    protected virtual void InitializeSyncMemberDefaults()
    {
        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (InitInfo.DefaultValues[i] == null)
            {
                continue;
            }

            if (GetSyncMember(i) is IField field)
            {
                field.BoxedValue = InitInfo.DefaultValues[i];
            }
        }
    }

    protected void AssignSyncMemberMetadata()
    {
        for (int i = 0; i < SyncMemberCount; i++)
        {
            var member = GetSyncMember(i);
            if (member == null)
            {
                continue;
            }

            member.MemberIndex = i;
            member.Name = InitInfo.SyncMemberNames[i];
        }
    }

    protected void InitializeWorker(IWorldElement parent)
    {
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));

        InitializeWorker(parent.World, parent);
    }

    protected void InitializeWorker(World world, IWorldElement? parent)
    {
        if (world == null)
            throw new ArgumentNullException(nameof(world));

        try
        {
            World = world;
            Parent = parent;

            InitializeSyncMembers();
            AssignSyncMemberMetadata();

            ReferenceID = World.ReferenceController.AllocateID();
            IsLocalElement = ReferenceID.IsLocalID;

            for (int i = 0; i < SyncMemberCount; i++)
            {
                var member = GetSyncMember(i);
                if (member != null && member.World == null)
                {
                    member.Initialize(World, this);
                }
            }

            InitializeSyncMemberDefaults();
            HookSyncMemberChanges();

            World.ReferenceController.RegisterObject(this);
            PostInitializeWorker();
            IsInitialized = true;
        }
        catch (Exception ex)
        {
            throw new Exception($"{GetType().FullName} failed while setting up", ex);
        }
    }

    protected virtual void PostInitializeWorker()
    {
    }

    protected virtual void SyncMemberChanged(IChangeable member)
    {
    }

    protected void EndInitializationStageForMembers()
    {
        for (int i = 0; i < SyncMemberCount; i++)
        {
            var member = GetSyncMember(i);
            if (member != null && member.IsInInitPhase)
            {
                member.EndInitPhase();
            }
        }
    }

    protected void PrepareMembersForDestroy()
    {
    }

    public virtual void Dispose()
    {
        if (World == null && Parent == null)
        {
            return;
        }

        for (int i = 0; i < SyncMemberCount; i++)
        {
            GetSyncMember(i)?.Dispose();
        }

        World?.ReferenceController?.UnregisterObject(this);
        World = null!;
        Parent = null;
        IsDestroyed = true;
    }

    // one handler for every member, a method group allocates a delegate per member, a worlds worth of fucking garbage
    // per load -xlinka
    private Action<IChangeable>? _memberChanged;

    private void HookSyncMemberChanges()
    {
        var handler = _memberChanged ??= SyncMemberChangedInternal;
        for (int i = 0; i < SyncMemberCount; i++)
        {
            if (GetSyncMember(i) is IChangeable changeable)
            {
                changeable.Changed += handler;
            }
        }
    }

    private void SyncMemberChangedInternal(IChangeable member)
    {
        SyncMemberChanged(member);
    }
}
