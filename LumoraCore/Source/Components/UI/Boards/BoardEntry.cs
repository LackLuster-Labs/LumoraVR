// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Components.UI.Boards;

// every entry has its own slot under the boards store, so edits to different entries never clash. the look is built from
// these fields on every machine and holds no data itself - xlinka
public abstract class BoardEntry : Component
{
    // never changes, an entry made again by an undo gets the same one. views, steps and columns look entries up by it
    public readonly Sync<string> Key = new(string.Empty);
    public readonly Sync<string> Title = new(string.Empty);
    // utc seconds
    public readonly Sync<long> EditedAt = new();
    public readonly Sync<string> EditedBy = new(string.Empty);

    private int _look;

    internal WritingSurface? Surface { get; private set; }

    internal virtual IEnumerable<IField> Fields()
    {
        yield return Title;
    }

    // an undo puts these back with the entry but they never count as a change
    internal IEnumerable<IField> Stamps()
    {
        yield return EditedAt;
        yield return EditedBy;
    }

    internal virtual Sync<string>? Words => null;

    public override void OnStart()
    {
        base.OnStart();
        if (Surface == null && Slot?.GetComponentInParents<WritingSurface>() is { } surface)
            Join(surface);
    }

    // a freshly made entry joins straight away, OnStart only gets round to it next update
    internal void Join(WritingSurface surface)
    {
        Surface = surface;
        surface.Took(this);
    }

    // hash of what shows. where a carried card hovers stays out, it moves ten times a second and its column needn't care
    internal virtual int Look() => HashCode.Combine(Key.Value, Title.Value, EditedAt.Value, EditedBy.Value);

    public override void OnChanges()
    {
        base.OnChanges();
        int look = Look();
        if (look == _look)
            return;
        _look = look;
        Surface?.Altered(this);
    }

    public override void OnDestroy()
    {
        Surface?.Lost(this);
        Surface = null;
        base.OnDestroy();
    }
}
