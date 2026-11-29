// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

// Cards are local, so handles use plain references rather than synced members.
[ComponentCategory("Hidden")]
public sealed class ScriptCardHandle : Component
{
    public ScriptGraphNode? Node { get; set; }
    public string Port { get; set; } = string.Empty;
    public ScriptCardHandleKind Kind { get; set; }

    public bool IsPort => Kind is not (ScriptCardHandleKind.Header or ScriptCardHandleKind.Material);

    public static ScriptCardHandle? Find(Slot? slot)
    {
        for (var current = slot; current != null; current = current.Parent)
        {
            var handle = current.GetComponent<ScriptCardHandle>();
            if (handle != null)
                return handle;
        }
        return null;
    }
}
