// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

public sealed class ComponentTypeSwapUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private readonly World _world;
    private Slot _slot;
    private readonly Type _fromType;
    private readonly Type _toType;
    private readonly ReferenceTranslator _translator = new();

    // the currently absent side as data. re-taken on every transition so edits between an undo and a redo survive
    private DataTreeNode? _saved;
    private List<RefID> _dead = new();

    // captured once at first swap. repointed ones follow the live component, cleared ones only come back on undo
    private readonly List<ISyncRef> _repointed = new();
    private readonly List<ISyncRef> _cleared = new();

    private Component? _live;
    private bool _swapped;

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    private ComponentTypeSwapUndoBatch(Component source, Type toType)
    {
        _world = source.World;
        _slot = source.Slot;
        _fromType = source.GetType();
        _toType = toType;
        _live = source;
        LocalizedDescription = UndoLocale.TypeSwap(_fromType.Name, toType.Name);
    }

    // null when the swap could not run at all, in which case nothing was changed
    public static ComponentTypeSwapUndoBatch? Swap(Component? source, Type? toType)
    {
        if (source == null || source.IsDestroyed || source.Slot == null || source.World == null)
            return null;
        if (toType == null || toType == source.GetType() || !IsAttachable(toType))
            return null;

        var batch = new ComponentTypeSwapUndoBatch(source, toType);
        return batch.Apply(source, toType) ? batch : null;
    }

    public bool Undo() => _swapped && Transition(_fromType, forward: false);

    public bool Redo() => !_swapped && Transition(_toType, forward: true);

    public void OnEvicted() { }

    public bool ReferencesElement(IWorldElement element)
        => element is Slot slot && UndoTargets.Touches(_slot, slot);

    public void Retarget(UndoForward forward)
    {
        _slot = forward.Live(_slot)!;
        _live = forward.Live(_live);
        Follow(_repointed, forward);
        Follow(_cleared, forward);
    }

    private static void Follow(List<ISyncRef> refs, UndoForward forward)
    {
        for (int i = 0; i < refs.Count; i++)
        {
            if (forward.Live(refs[i] as IWorldElement) is ISyncRef live)
                refs[i] = live;
        }
    }

    public static bool IsAttachable(Type type)
        => typeof(Component).IsAssignableFrom(type) && !type.IsAbstract && !type.ContainsGenericParameters;

    // COMPATIBILITY
    // types sharing a non-framework base can swap, references to the old component are declared against it -xlinka

    // null when it has none, which means the type has no swap candidates at all
    public static Type? SwapFamily(Type type)
    {
        for (var current = type.BaseType; current != null; current = current.BaseType)
        {
            if (IsFrameworkBase(current))
                return null;
            if (current.IsAbstract)
                return current;
        }
        return null;
    }

    public static bool IsCompatible(Type source, Type candidate)
    {
        if (candidate == source || !IsAttachable(candidate))
            return false;
        var family = SwapFamily(source);
        return family != null && family.IsAssignableFrom(candidate);
    }

    // bases every component shares, reaching one means the walk left the type's own family
    private static bool IsFrameworkBase(Type type)
    {
        if (type == typeof(Component) || type == typeof(Worker) || type == typeof(ImplementableComponent))
            return true;
        if (!type.IsGenericType)
            return false;
        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(ComponentBase<>)
            || definition == typeof(ImplementableComponent<>)
            || definition == typeof(Core.Assets.AssetProvider<>);
    }

    private bool Transition(Type toType, bool forward)
    {
        var live = _live;
        if (live == null || live.IsDestroyed || _slot == null || _slot.IsDestroyed || _saved == null)
            return false;

        // grab the restore payload BEFORE the live side overwrites it
        var restoreNode = _saved;
        var restoreDead = _dead;

        if (!Snapshot(live))
            return false;
        live.Destroy();
        _live = null;

        UndoSerialization.Forget(_translator, restoreDead);
        Component? restored;
        try
        {
            restored = _slot.AttachComponent(toType, runOnAttachBehavior: false);
            if (restored == null)
                return false;
            var control = new LoadControl(_world, _translator);
            restored.Load(restoreNode, control);
            control.FinishLoad();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"TypeSwapUndo: restoring {toType.Name} failed: {ex.Message}");
            return false;
        }

        _live = restored;
        _swapped = forward;
        AimInbound(restored, clearUnaccepted: forward);
        return true;
    }

    private bool Apply(Component source, Type toType)
    {
        if (!Snapshot(source))
            return false;

        Component replacement;
        try
        {
            replacement = _slot.AttachComponent(toType);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"TypeSwap: attaching {toType.Name} failed: {ex.Message}");
            return false;
        }

        var skipped = replacement.CopyProperties(source);

        CaptureInbound(source, replacement);

        source.Destroy();
        _live = replacement;
        _swapped = true;
        AimInbound(replacement, clearUnaccepted: true);
        Report(skipped);
        return true;
    }

    private bool Snapshot(Component component)
    {
        _saved = UndoSerialization.SaveComponent(component, _translator);
        if (_saved == null)
            return false;
        _dead = new List<RefID>();
        UndoSerialization.CollectIdentities(component, _dead);
        return true;
    }

    // skips refs inside the replaced component, those die with it and come back from the snapshot
    private void CaptureInbound(Component source, Component replacement)
    {
        var sourceId = source.ReferenceID;
        var replacementType = replacement.GetType();

        var found = new List<ISyncRef>();
        foreach (var entry in _world.ReferenceController.AllObjects)
        {
            if (entry.Value is ISyncRef syncRef && syncRef.Value == sourceId && !OwnedBy(syncRef, source))
                found.Add(syncRef);
        }

        foreach (var syncRef in found)
        {
            if (syncRef.TargetType.IsAssignableFrom(replacementType))
                _repointed.Add(syncRef);
            else
                _cleared.Add(syncRef);
        }
    }

    private static bool OwnedBy(ISyncRef syncRef, Component component)
    {
        var element = syncRef as IWorldElement;
        while (element != null)
        {
            if (ReferenceEquals(element, component))
                return true;
            element = (element as SyncElement)?.Parent;
        }
        return false;
    }

    private void AimInbound(Component target, bool clearUnaccepted)
    {
        foreach (var syncRef in _repointed)
        {
            if (syncRef is SyncElement { IsDestroyed: false })
                syncRef.Value = target.ReferenceID;
        }
        foreach (var syncRef in _cleared)
        {
            if (syncRef is not SyncElement { IsDestroyed: false })
                continue;
            if (clearUnaccepted)
                syncRef.Clear();
            else
                syncRef.Value = target.ReferenceID;
        }
    }

    private void Report(List<string> skipped)
    {
        var message = new StringBuilder();
        message.Append($"TypeSwap: {_fromType.Name} -> {_toType.Name} on '{_slot.Name.Value}'; ");
        message.Append($"{_repointed.Count} reference(s) re-aimed");
        if (_cleared.Count > 0)
        {
            message.Append($", {_cleared.Count} cleared (");
            for (int i = 0; i < _cleared.Count; i++)
            {
                if (i > 0)
                    message.Append(", ");
                message.Append((_cleared[i] as ISyncMember)?.Name ?? "?");
            }
            message.Append(')');
        }
        if (skipped.Count > 0)
            message.Append($"; {skipped.Count} member(s) not carried over: {string.Join(", ", skipped)}");
        Logging.Logger.Log(message.ToString());
    }
}
