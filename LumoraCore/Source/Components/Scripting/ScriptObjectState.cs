// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components.Scripting;

// made lazily per object, values and references sync and save and any authorised peer may write them - xlinka
[ComponentCategory("Hidden")]
public sealed class ScriptObjectState : Component
{
    public readonly SyncList<ScriptSyncedValue> Synced = new();
    public readonly SyncList<ScriptSyncedReference> References = new();

    public const string ReferenceType = "reference";

    internal static ScriptObjectState Of(Slot slot)
    {
        var existing = slot.GetComponent<ScriptObjectState>();
        if (existing is { IsDestroyed: false })
            return existing;
        using (slot.World?.DataModelPermissions?.EnterSystemBypass())
        {
            return slot.AttachComponent<ScriptObjectState>();
        }
    }

    // from any machine, true when the name was new and got added
    internal bool WriteSynced(string name, string type, string text)
    {
        var world = World;
        if (world == null || IsDestroyed)
            return false;
        var entry = FindSynced(name);
        bool added = entry == null;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            if (entry == null)
            {
                entry = Synced.Add();
                entry.Key.Value = name;
            }
            if (entry.Type.Value != type)
                entry.Type.Value = type;
            if (entry.Value.Value != text)
                entry.Value.Value = text;
        }
        return added;
    }

    internal void RemoveSynced(string name)
    {
        var world = World;
        if (world == null || IsDestroyed || FindSynced(name) is not { } entry)
            return;
        using (world.DataModelPermissions?.EnterSystemBypass())
            Synced.Remove(entry);
    }

    public bool TryReadSynced<T>(string name, out T value)
    {
        if (FindSynced(name) is { } entry)
            return entry.TryRead(out value);
        value = default!;
        return false;
    }

    // from any machine, true when the name was new and got added
    internal bool WriteReference(string name, IWorldElement? target)
    {
        var world = World;
        if (world == null || IsDestroyed)
            return false;
        var entry = FindReference(name);
        bool added = entry == null;
        using (world.DataModelPermissions?.EnterSystemBypass())
        {
            if (entry == null)
            {
                entry = References.Add();
                entry.Key.Value = name;
            }
            if (!ReferenceEquals(entry.Target.Target, target))
                entry.Target.Target = target;
        }
        return added;
    }

    // target is null when it points at nothing, at something gone, or at something of another kind
    public bool TryReadReference<T>(string name, out T? target) where T : class, IWorldElement
    {
        target = null;
        if (FindReference(name) is not { } entry)
            return false;
        target = entry.Target.Target is T { IsDestroyed: false } held ? held : null;
        return true;
    }

    public ScriptSyncedReference? FindReference(string name)
    {
        foreach (var entry in References)
        {
            if (string.Equals(entry.Key.Value, name, System.StringComparison.Ordinal))
                return entry;
        }
        return null;
    }

    public ScriptSyncedValue? FindSynced(string name)
    {
        foreach (var entry in Synced)
        {
            if (string.Equals(entry.Key.Value, name, System.StringComparison.Ordinal))
                return entry;
        }
        return null;
    }

    // every value by name, the first state wins per name
    internal static void ReadAll(Slot slot, Dictionary<string, (string Type, string Value)> into)
    {
        into.Clear();
        if (slot.IsDestroyed)
            return;
        // the slot's own list, the typed search allocated an iterator a watched slot a frame
        foreach (var component in slot.Components)
        {
            if (component is not ScriptObjectState state || state.IsDestroyed)
                continue;
            foreach (var value in state.Synced)
            {
                string name = value.Key.Value ?? string.Empty;
                if (name.Length > 0)
                    into.TryAdd(name, (value.Type.Value ?? string.Empty, value.Value.Value ?? string.Empty));
            }
            foreach (var reference in state.References)
            {
                string name = reference.Key.Value ?? string.Empty;
                if (name.Length > 0)
                    into.TryAdd(name, (ReferenceType, reference.Target.Value.ToString()));
            }
        }
    }
}
