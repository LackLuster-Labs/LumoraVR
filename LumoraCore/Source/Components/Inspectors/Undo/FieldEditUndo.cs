// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

public sealed class FieldEditUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    private IField _field;
    private object? _before;
    private object? _after;
    private readonly bool _mergeable;

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    public FieldEditUndoBatch(IField field, object? before, object? after, LocaleText description, bool mergeable = true)
    {
        _field = field;
        _before = before;
        _after = after;
        LocalizedDescription = description;
        _mergeable = mergeable;
    }

    // consecutive edits of one field merge into one step, slider drags and typing
    // a step recorded whole like a dropped value card never merges with the steps before or after it
    public bool TryMerge(IField field, object? after)
    {
        if (!_mergeable || !ReferenceEquals(field, _field))
            return false;
        _after = after;
        return true;
    }

    public bool Undo()
    {
        if (!IsReplayable())
            return false;
        FieldEdits.Put(_field, _before);
        return true;
    }

    public bool Redo()
    {
        if (!IsReplayable())
            return false;
        FieldEdits.Put(_field, _after);
        return true;
    }

    // a config-locked member swallows the write and reports success, lying shit, the cursor would walk past a step
    // that did nothing. refuse it here -xlinka
    private bool IsReplayable()
        => _field is SyncElement { IsDestroyed: false, IsConfigLocked: false };

    public void OnEvicted() { }

    public bool ReferencesElement(IWorldElement element)
        => element is Slot slot && ObjectBoundary.SlotOf(_field) is { } owner && UndoTargets.Touches(owner, slot);

    // a reference edit's before and after are RefIDs so they follow too
    public void Retarget(UndoForward forward)
    {
        if (forward.Live(_field as IWorldElement) is IField live)
            _field = live;
        _before = forward.Value(_before);
        _after = forward.Value(_after);
    }
}

public static class InspectorUndo
{
    // no-op without a manager or batch
    public static void Record(Worker context, IUndoBatch? batch)
        => Record(context?.World, batch);

    // for callers with a world and no worker, static import paths
    public static void Record(World? world, IUndoBatch? batch)
    {
        if (batch == null)
            return;
        OwnParts.Component<UndoManager>(world?.LocalUser?.Root?.Slot)?.Record(batch);
    }

    // panel view state like filter, page and scroll isnt a world edit, a step for it would sit between the user and
    // the edit they want to undo -xlinka
    private static bool IsViewState(IField field) => field is SyncElement { IsUiState: true };

    public static void RecordEdit(Worker context, IField field, object? before, object? after)
    {
        if (IsViewState(field))
            return;
        var world = context?.World;
        var manager = OwnParts.Component<UndoManager>(world?.LocalUser?.Root?.Slot);
        if (manager == null)
            return;

        if (manager.CurrentBatch is FieldEditUndoBatch merge && merge.TryMerge(field, after))
            return;
        string name = (field as ISyncMember)?.Name ?? "field";
        manager.Record(new FieldEditUndoBatch(field, before, after, UndoLocale.EditField(name)));
    }

    // own step, never merged with the typing or slider steps around it
    public static void RecordEditStep(Worker context, IField field, object? before, object? after)
    {
        if (IsViewState(field))
            return;
        string name = (field as ISyncMember)?.Name ?? "field";
        Record(context, new FieldEditUndoBatch(field, before, after, UndoLocale.EditField(name), mergeable: false));
    }
}
