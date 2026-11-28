// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
using System.Linq;

namespace Lumora.Core.Components;

// Saved with the object.
[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class InspectorComponentNote : Component
{
    public readonly SyncRef<Component> Target = new();
    public readonly Sync<string> Note = new();

    public static InspectorComponentNote? Find(Component target)
        => target.Slot.GetComponents<InspectorComponentNote>().FirstOrDefault(n => n.Target.Target == target);
}
