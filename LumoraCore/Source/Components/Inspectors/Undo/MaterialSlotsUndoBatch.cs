// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// Store member IDs so undo and redo survive renderer reconstruction and material-list growth.
public sealed class MaterialSlotsUndoBatch : IUndoBatch, IUndoTargetQuery, IUndoRetarget
{
    public readonly struct State
    {
        public readonly RefID[] Materials;
        public readonly RefID Whole;
        public readonly RefID[] Blocks;

        public State(RefID[] materials, RefID whole, RefID[] blocks)
        {
            Materials = materials;
            Whole = whole;
            Blocks = blocks;
        }

        public bool SameAs(in State other)
            => Whole == other.Whole && Same(Materials, other.Materials) && Same(Blocks, other.Blocks);

        private static bool Same(RefID[] a, RefID[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }
    }

    private Component _renderer;
    private State _before;
    private State _after;

    public LocaleText LocalizedDescription { get; }

    public string Description => LocalizedDescription.Resolve();

    private MaterialSlotsUndoBatch(Component renderer, State before, State after, LocaleText description)
    {
        _renderer = renderer;
        _before = before;
        _after = after;
        LocalizedDescription = description;
    }

    public static State Capture(Component renderer) => renderer switch
    {
        MeshRenderer drawn => new State(Ids(drawn.Materials), RefID.Null, Ids(drawn.MaterialPropertyBlocks)),
        SkinnedMeshRenderer skinned => new State(Ids(skinned.Materials), skinned.Material.Value, Array.Empty<RefID>()),
        _ => new State(Array.Empty<RefID>(), RefID.Null, Array.Empty<RefID>()),
    };

    // null when nothing moved
    public static MaterialSlotsUndoBatch? Between(Component renderer, in State before, LocaleText description)
    {
        var after = Capture(renderer);
        return after.SameAs(before) ? null : new MaterialSlotsUndoBatch(renderer, before, after, description);
    }

    private static RefID[] Ids(ISyncList list)
    {
        var ids = new RefID[list.Count];
        for (int i = 0; i < ids.Length; i++)
            ids[i] = list.GetElement(i) is ISyncRef reference ? reference.Value : RefID.Null;
        return ids;
    }

    public bool Undo() => Apply(_before);

    public bool Redo() => Apply(_after);

    public void OnEvicted() { }

    public bool ReferencesElement(IWorldElement element)
        => element is Slot slot && _renderer.Slot is { } at && UndoTargets.Touches(at, slot);

    public void Retarget(UndoForward forward)
    {
        _renderer = forward.Live(_renderer)!;
        _before = Follow(forward, _before);
        _after = Follow(forward, _after);
    }

    private static State Follow(UndoForward forward, in State state)
    {
        var materials = new RefID[state.Materials.Length];
        for (int i = 0; i < materials.Length; i++)
            materials[i] = forward.Follow(state.Materials[i]);
        var blocks = new RefID[state.Blocks.Length];
        for (int i = 0; i < blocks.Length; i++)
            blocks[i] = forward.Follow(state.Blocks[i]);
        return new State(materials, forward.Follow(state.Whole), blocks);
    }

    private bool Apply(in State state)
    {
        if (_renderer is not { IsDestroyed: false })
            return false;
        switch (_renderer)
        {
            case MeshRenderer drawn:
                return Write(drawn.Materials, state.Materials) & Write(drawn.MaterialPropertyBlocks, state.Blocks);
            case SkinnedMeshRenderer skinned:
                bool listed = Write(skinned.Materials, state.Materials);
                if (skinned.Material is { IsDestroyed: false, IsConfigLocked: false } whole)
                {
                    FieldEdits.Put(whole, state.Whole);
                    return listed;
                }
                return false;
        }
        return false;
    }

    // a locked list takes no step at all, a write it swallowed would read as done
    private static bool Write(ISyncList list, RefID[] ids)
    {
        if (list is not SyncElement { IsDestroyed: false, IsConfigLocked: false })
            return false;
        try
        {
            while (list.Count > ids.Length)
                list.RemoveElement(list.Count - 1);
            while (list.Count < ids.Length)
                list.AddElement();
            for (int i = 0; i < ids.Length; i++)
            {
                if (list.GetElement(i) is IField entry && !Equals(entry.BoxedValue, ids[i]))
                    FieldEdits.Put(entry, ids[i]);
            }
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            Logging.Logger.Warn($"MaterialSlotsUndo: refused: {ex.Message}");
            return false;
        }
    }
}
