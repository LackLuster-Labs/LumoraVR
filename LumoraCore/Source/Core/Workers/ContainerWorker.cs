// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;
using LumoraLogger = Lumora.Core.Logging.Logger;
// aliased because the Components PROPERTY shadows the namespace inside this type, cheers C# -xlinka
using IUndoBatch = Lumora.Core.Components.IUndoBatch;
using ComponentExistenceUndoBatch = Lumora.Core.Components.ComponentExistenceUndoBatch;
using FieldEditUndoBatch = Lumora.Core.Components.FieldEditUndoBatch;

namespace Lumora.Core;

public abstract class ContainerWorker<C> : Worker where C : ComponentBase<C>
{
    [NameOverride("Components")]
    [HideInInspector]
    protected readonly ReplicatedComponentCollection<C> componentCollection = new();

    protected readonly List<IInitializable> childInitializables = new();

    public IEnumerable<C> Components => componentCollection.Values;
    public int ComponentCount => componentCollection.Count;

    public bool IsInInitPhase { get; protected set; }

    internal bool RemovingComponentsByDecode => componentCollection.IsLoading;
    internal User? ComponentRemovalSender => componentCollection.DecodingRemovalSender;

    public event Action<C>? ComponentAdded;
    public event Action<C>? ComponentRemoved;

    internal virtual void Initialize(IWorldElement parent)
    {
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));

        InitializeWorker(parent);
        componentCollection.OnElementAdded += OnComponentAdded;
        componentCollection.OnElementRemoved += OnComponentRemoved;
    }

    internal virtual void Initialize(World world, IWorldElement? parent = null)
    {
        InitializeWorker(world, parent);
        componentCollection.OnElementAdded += OnComponentAdded;
        componentCollection.OnElementRemoved += OnComponentRemoved;
    }

    public T AttachComponent<T>(bool runOnAttachBehavior = true, Action<T>? beforeAttach = null) where T : C, new()
    {
        ComponentExecutionPolicy.Demand(typeof(T), World);
        CheckAttachComponent(typeof(T));
        var component = WorkerManager.Instantiate<T>();
        AttachComponentInternal(component, runOnAttachBehavior, c => beforeAttach?.Invoke((T)c));
        return component;
    }

    public C AttachComponent(Type type, bool runOnAttachBehavior = true, Action<C>? beforeAttach = null)
    {
        ComponentExecutionPolicy.Demand(type, World);
        CheckAttachComponent(type);
        var component = (C)WorkerManager.Instantiate(type);
        AttachComponentInternal(component, runOnAttachBehavior, beforeAttach);
        return component;
    }

    // COMPONENT OPS
    // permission checked up front so a refusal leaves the container as it was -xlinka

    public T CopyComponent<T>(T source, IList<IUndoBatch>? undo = null) where T : C, new()
        => (T)CopyComponent((C)(ComponentBase<C>)source, undo);

    public C CopyComponent(C source, IList<IUndoBatch>? undo = null)
    {
        if (source == null || source.IsDestroyed)
            return null!;

        AuthorizeStructuralChange(World, DataModelPermissionAction.Create,
            DataModelPermissionSurface.Component, this, Parent);

        // runOnAttachBehavior false like the loader, attach defaults would overwrite the copied values
        var copy = AttachComponent(source.GetType(), runOnAttachBehavior: false);
        copy.CopyValues(source);

        if (undo != null && copy is Component undoable)
        {
            var batch = ComponentExistenceUndoBatch.CreateAttach(undoable);
            if (batch != null)
                undo.Add(batch);
        }

        return copy;
    }

    public T MoveComponent<T>(T original, IList<IUndoBatch>? undo = null) where T : C, new()
        => (T)MoveComponent((C)(ComponentBase<C>)original, undo);

    // copy gets a new RefID. refs to the original or its members are re-aimed, ones the type rejects are cleared
    // a ref outside the registry like a peer mid-join or an unloaded record cant be re-aimed and ends on a dead id,
    // tough shit -xlinka
    public C MoveComponent(C original, IList<IUndoBatch>? undo = null)
    {
        if (original == null || original.IsDestroyed)
            return null!;

        var world = World;
        AuthorizeStructuralChange(world, DataModelPermissionAction.Create,
            DataModelPermissionSurface.Component, this, Parent);
        AuthorizeStructuralChange(world, DataModelPermissionAction.Destroy,
            DataModelPermissionSurface.Component, original, original.Parent);

        var copy = CopyComponent(original, undo);
        if (copy == null)
            return null!;

        var map = new Dictionary<RefID, IWorldElement>();
        Worker.MapMembersOnto(original, copy, map);
        world?.ReplaceReferenceTargets(map, clearIfIncompatible: true);

        if (undo != null && original is Component undoableOriginal)
        {
            var batch = ComponentExistenceUndoBatch.CreateDestroy(undoableOriginal);
            if (batch != null)
            {
                undo.Add(batch);
                return copy; // CreateDestroy already destroyed it
            }
        }

        original.Destroy();
        return copy;
    }

    // false only when refused or nothing to reset
    public bool ResetComponent(C component, IList<IUndoBatch>? undo = null)
    {
        if (component == null || component.IsDestroyed)
            return false;

        AuthorizeStructuralChange(World, DataModelPermissionAction.Write,
            DataModelPermissionSurface.Component, component, component.Parent);

        if (undo == null)
            return component.ResetMembers() > 0;

        var fields = new List<(IField Field, object? Before, string Name)>();
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            if (component.GetSyncMember(i) is IField { CanWrite: true } field)
                fields.Add((field, SafeRead(field), component.GetSyncMemberName(i)));
        }

        int reset = component.ResetMembers();

        foreach (var (field, before, name) in fields)
        {
            var after = SafeRead(field);
            if (Equals(before, after))
                continue;
            undo.Add(new FieldEditUndoBatch(field, before, after, Localization.LocaleText.Keyed("Undo.Step.ResetField", "Reset {0}", name)));
        }

        return reset > 0;
    }

    private static object? SafeRead(IField field)
    {
        try { return field.BoxedValue; }
        catch (Exception) { return null; }
    }

    // predicate runs over a snapshot, safe to read the rest of the container from it
    public int RemoveAllComponents(Predicate<C> match, IList<IUndoBatch>? undo = null)
    {
        if (match == null)
            return 0;

        var doomed = new List<C>();
        foreach (var kvp in componentCollection)
        {
            var component = kvp.Value;
            if (component != null && !component.IsDestroyed && match(component))
                doomed.Add(component);
        }

        if (doomed.Count == 0)
            return 0;

        // authorise every removal before destroying any component so bulk refusal remains atomic - xlinka
        foreach (var component in doomed)
        {
            AuthorizeStructuralChange(World, DataModelPermissionAction.Destroy,
                DataModelPermissionSurface.Component, component, component.Parent);
        }

        int removed = 0;
        foreach (var component in doomed)
        {
            if (component.IsDestroyed)
                continue;

            if (undo != null && component is Component undoable)
            {
                var batch = ComponentExistenceUndoBatch.CreateDestroy(undoable);
                if (batch != null)
                {
                    undo.Add(batch);
                    removed++;
                    continue; // CreateDestroy already destroyed it
                }
            }

            component.Destroy();
            removed++;
        }

        return removed;
    }

    public int RemoveAllComponents<T>(Predicate<T>? match = null, IList<IUndoBatch>? undo = null) where T : class
        => RemoveAllComponents(c => c is T typed && (match == null || match(typed)), undo);

    public bool RemoveComponent(C component)
    {
        if (component == null)
            return false;

        if (RefuseConfigRemoval(component) || RefusedInsideReplicatedDestroy(component.ReferenceID))
            return false;

        return componentCollection.Remove(component.ReferenceID);
    }

    // removes here only, no removal sent. for a destroy every peer applies from the same records, or a component this
    // peer cant remove while tearing down its own slot
    // the authoritys destroy removes that one everywhere else -xlinka
    internal void RemoveComponentWithoutSync(C component)
    {
        if (component != null)
            componentCollection.RemoveWithoutSync(component.ReferenceID);
    }

    internal bool MayRemoveComponent(C component)
        => component != null && componentCollection.MayRemove(component.ReferenceID);

    internal bool MayRemoveComponentBy(C component, User actor)
        => component != null && componentCollection.MayRemoveQuietly(component.ReferenceID, actor, unscoped: true);

    internal bool MayRemoveComponentQuietly(C component)
        => component != null && Slot.MayTakeOut(componentCollection, component.ReferenceID);

    // removal set off here by another peers destroy that the peer isnt allowed to make, leave it same as slots, see Slot.Destroy
    private bool RefusedInsideReplicatedDestroy(in RefID id)
        => Slot.InsideReplicatedDestroy && !IsLocalElement && componentCollection.ContainsKey(id)
            && !Slot.MayTakeOut(componentCollection, id);

    public bool RemoveComponent(RefID id)
    {
        if (componentCollection.TryGetValue(id, out var existing) && RefuseConfigRemoval(existing))
            return false;
        if (RefusedInsideReplicatedDestroy(id))
            return false;

        return componentCollection.Remove(id);
    }

    // the world's two config components can't be detached from inside the world
    // both public removal paths and ComponentBase.Destroy end here, so inspector X, script Destroy and slot-stripping
    // tools all get the same refusal -xlinka
    private static bool RefuseConfigRemoval(object? component)
    {
        if (!WorldConfigLock.RefusesRemoval(component))
            return false;

        LumoraLogger.Warn(
            $"Config lock: refused removal of {component!.GetType().Name} - the world's configuration "
            + "components live on the world root for the session.");
        return true;
    }

    public C GetComponent(Predicate<C> predicate)
    {
        foreach (var kvp in componentCollection)
        {
            if (predicate(kvp.Value))
            {
                return kvp.Value;
            }
        }

        return null!;
    }

    protected virtual void CheckAttachComponent(Type componentType)
    {
    }

    protected virtual void RunComponentAdded(C component)
    {
        ComponentAdded?.Invoke(component);
    }

    protected virtual void RunComponentRemoved(C component)
    {
        ComponentRemoved?.Invoke(component);
    }

    private void AttachComponentInternal(C component, bool runOnAttachBehavior, Action<C>? beforeAttach)
    {
        if (component == null)
            return;

        // the add runs Initialize, OnAwake and OnInit inside this scope and any of them can throw
        // without the scope a throw skips the end of the local block and the controller mints LOCAL ids for the rest
        // of the fucking session -xlinka
        using (World.ReferenceController.ElementAllocationScope(RefID.Null, IsLocalElement))
        using (IsLocalElement ? default : World.ReferenceController.InheritedAllocationScope(ReferenceID))
        {
            var key = World.ReferenceController.PeekID();
            componentCollection.Add(key, component, isNewlyCreated: true);
        }

        beforeAttach?.Invoke(component);
        if (runOnAttachBehavior)
        {
            component.RunOnAttach();
        }
    }

    private void OnComponentAdded(ReplicatedDictionary<RefID, C> collection, RefID idStart, C component, bool isNew)
    {
        bool wasInInitPhase = IsInInitPhase;
        try
        {
            using (World.ReferenceController.AllocationScopeAt(idStart))
            {
                IsInInitPhase = true;
                component.Initialize(this, isNew);
                childInitializables.Add(component);
                if (!wasInInitPhase)
                {
                    EndInitPhase();
                }
            }
        }
        catch
        {
            // a throw out of Initialize mustnt leave IsInInitPhase set, a stuck container just silently stops fucking
            // replicating -xlinka
            IsInInitPhase = wasInInitPhase;
            childInitializables.Remove(component);
            throw;
        }

        // hold members in loading till decoded or a switch to Running marks them dirty early. network created only,
        // only a decode clears the flag so a client attached component here would never send a change -xlinka
        if (!World.IsAuthority && collection.IsLoading)
        {
            foreach (var member in component.SyncMembers)
            {
                if (member is Networking.Sync.SyncElement syncElement)
                {
                    World.SyncController.HoldLoading(syncElement);
                }
            }
        }

        RunComponentAdded(component);
        if (IsDestroyed)
        {
            component.PrepareDestruction();
        }
    }

    private void OnComponentRemoved(ReplicatedDictionary<RefID, C> collection, RefID key, C component)
    {
        component?.RunOnDetach();
        component?.PrepareDestruction();
        RunComponentRemoved(component!);
    }

    public virtual void EndInitPhase()
    {
        foreach (var child in childInitializables)
        {
            child.EndInitPhase();
        }
        childInitializables.Clear();
        IsInInitPhase = false;
    }

    internal virtual void PrepareDestruction()
    {
        if (IsDestroyed)
        {
            return;
        }

        IsDestroyed = true;
        foreach (var kvp in componentCollection)
        {
            kvp.Value.PrepareDestruction();
        }

        PrepareMembersForDestroy();
    }
}
