// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Boards;

// entries are found by key so a step still works on one that was deleted and made again. only the fields the step changed
// go back, other peoples edits since then stay - xlinka
internal sealed class BoardStep : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    internal sealed class Change
    {
        public Type Kind = null!;
        public string Key = string.Empty;
        // null for an entry that wasnt there
        public object?[]? Before;
        public object?[]? After;
        public object?[] Stamps = Array.Empty<object?>();
    }

    private const double MergeTime = 1.5;

    private WritingSurface _on;
    private readonly List<Change> _changes;
    private readonly string? _merge;
    private double _at;

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    internal BoardStep(WritingSurface on, LocaleText what, List<Change> changes, string? merge)
    {
        _on = on;
        LocalizedDescription = what;
        _changes = changes;
        _merge = merge;
        _at = on.World?.Time.TotalTime ?? 0.0;
    }

    // typing keeps merging into one step until it stops for a moment
    internal bool TakeIn(WritingSurface on, string? merge, List<Change> changes)
    {
        double now = on.World?.Time.TotalTime ?? 0.0;
        if (merge == null || merge != _merge || !ReferenceEquals(on, _on) || now - _at > MergeTime
            || _changes.Count != 1 || changes.Count != 1 || _changes[0].Key != changes[0].Key)
            return false;
        _at = now;
        _changes[0].After = changes[0].After;
        return true;
    }

    public bool Undo() => Play(back: true);

    public bool Redo() => Play(back: false);

    // the step reversed, for one taken back out of order
    internal BoardStep Turned()
    {
        var turned = new List<Change>(_changes.Count);
        foreach (var change in _changes)
            turned.Add(new Change { Kind = change.Kind, Key = change.Key, Before = change.After, After = change.Before, Stamps = change.Stamps });
        return new BoardStep(_on, LocalizedDescription, turned, null);
    }

    public void OnEvicted() { }

    public bool ReferencesElement(IWorldElement element)
        => element is Slot slot && _on.Slot is { } own && UndoTargets.Touches(own, slot);

    public void Retarget(UndoForward forward) => _on = forward.Live(_on)!;

    private bool Play(bool back)
    {
        if (_on is not { IsDestroyed: false })
            return false;
        bool any = false;
        // a column comes back before its cards go to it and goes after they left
        foreach (var change in _changes)
        {
            if ((back ? change.Before : change.After) != null)
                any |= _on.PutBack(change, back);
        }
        foreach (var change in _changes)
        {
            if ((back ? change.Before : change.After) == null)
                any |= _on.PutBack(change, back);
        }
        return any;
    }
}
