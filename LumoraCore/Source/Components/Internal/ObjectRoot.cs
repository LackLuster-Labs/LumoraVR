// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

[ComponentCategory("Utility")]
public class ObjectRoot : Component
{
    public readonly Sync<string> ObjectName = new();

    public readonly Sync<bool> Grabbable = new();

    public readonly Sync<bool> Duplicatable = new();

    public readonly Sync<bool> Destroyable = new();

    public override void OnInit()
    {
        base.OnInit();

        ObjectName.Value  = string.Empty;
        Grabbable.Value   = true;
        Duplicatable.Value = true;
        Destroyable.Value = true;
    }

    public string DisplayName => string.IsNullOrEmpty(ObjectName.Value) ? Slot.Name.Value : ObjectName.Value;
}
