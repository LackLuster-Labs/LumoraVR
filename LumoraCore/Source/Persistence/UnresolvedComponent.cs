// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Persistence;

// keep unknown components inert while preserving type names, raw member data and payload IDs across saves
// unresolved member references remain in UnresolvedReferences
// never rename this placeholder because its own full name is also persisted - xlinka
[ComponentCategory(ComponentLibrary.HiddenCategory)]
public sealed class UnresolvedComponent : Component
{
    public readonly Sync<string> MissingType = new();

    // version the original file stamped for that type, so a re-save reproduces it
    [HideInInspector]
    public readonly Sync<int> MissingTypeVersion = new();

    // verbatim member data, doesnt replicate cos SyncRawData. hidden, this build cant interpret it anyway
    [HideInInspector]
    public readonly SyncRawData Data = new();

    public bool HasPreservedData => !Data.IsEmpty;

    // empty = a peers copy, payload never replicated, saving would write an empty component over the real one -xlinka
    public override bool IsPersistent => HasPreservedData && base.IsPersistent;

    private Guid? _ownId;
    private List<(Guid Id, RefID Element)>? _named;

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        _ownId = null;
        _named = null;
        if (Data.Node is not DataTreeDictionary data)
            return;
        if (data.TryGetNode("ID") is DataTreeValue own && !own.IsNull && Guid.TryParse(own.Extract<string>(), out var id))
        {
            _ownId = id;
            control.AssociateReference(ReferenceID, own);
        }
        // after the whole tree cos a live element the data names might load after this
        control.OnLoaded(() => NameLiveElements(data, control.ReferenceTranslator));
    }

    private void NameLiveElements(DataTreeNode data, ReferenceTranslator translator)
    {
        var seen = new HashSet<Guid>();
        Walk(data, value =>
        {
            if (value.Length != 36 || !Guid.TryParse(value, out var id) || id == _ownId || !seen.Add(id))
                return;
            if (translator.TryGetLocal(id, out var element) && !element.IsNull)
                (_named ??= new List<(Guid, RefID)>()).Add((id, element));
        });
    }

    private static void Walk(DataTreeNode node, Action<string> text)
    {
        switch (node)
        {
            case DataTreeValue { Value: string value }:
                text(value);
                break;
            case DataTreeDictionary dictionary:
                foreach (var (_, child) in dictionary.Children)
                    Walk(child, text);
                break;
            case DataTreeList list:
                foreach (var child in list.Children)
                    Walk(child, text);
                break;
        }
    }

    // a save writes the data raw so this placeholder and the live elements it names keep the ids the data uses
    // runs while the save reserves identities, before anything gets written
    internal void NameIdentities(ReferenceTranslator translator)
    {
        if (_ownId is { } own)
            translator.Associate(ReferenceID, own);
        if (_named == null || World?.ReferenceController is not { } controller)
            return;
        foreach (var (id, element) in _named)
        {
            if (controller.GetObjectOrNull(in element) is { IsDestroyed: false })
                translator.Associate(element, id);
        }
    }

    public override string ToString()
        => $"Unresolved({(string.IsNullOrEmpty(MissingType.Value) ? "?" : MissingType.Value)})";
}
