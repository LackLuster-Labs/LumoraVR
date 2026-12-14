// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
namespace Lumora.Core.Components;

// inspector-only component order, saved with the object
// nothing else reads it, update order stays attach order
[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class InspectorComponentOrder : Component
{
    public readonly SyncRefList<Component> Items = new();
}
