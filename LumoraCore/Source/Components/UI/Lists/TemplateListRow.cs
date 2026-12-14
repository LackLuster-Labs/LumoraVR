// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

[ComponentCategory("UI")]
public class TemplateListRow : Component
{
    public readonly SyncRef<IField<string>> Name;
    public readonly SyncRef<IField<string>> Key;
    public readonly SyncRef<IField<bool>> Shown;

    // entry's element goes in here when the ref type accepts it
    public readonly SyncRef<IWorldElement> Entity;

    public TemplateListRow()
    {
        Name = new SyncRef<IField<string>>(this);
        Key = new SyncRef<IField<string>>(this);
        Shown = new SyncRef<IField<bool>>(this);
        Entity = new SyncRef<IWorldElement>(this);
    }

    public void Write(in ListEntry entry)
    {
        WriteText(Name.Target, entry.Name);
        WriteText(Key.Target, entry.Key);
        if (Shown.Target is { CanWrite: true } shown && !shown.Value)
            shown.Value = true;
        if (Entity.Target is ISyncRef reference && !ReferenceEquals(reference.Target, entry.Entity))
        {
            if (entry.Entity == null)
                reference.Clear();
            else
                reference.TrySet(entry.Entity);
        }
    }

    private static void WriteText(IField<string>? field, string value)
    {
        if (field is { CanWrite: true } && field.Value != value)
            field.Value = value;
    }
}
