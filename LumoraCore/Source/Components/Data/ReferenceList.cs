// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Data;

[ComponentCategory("Data")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class ReferenceList<T> : Component where T : class, IWorldElement
{
    public readonly SyncRefList<T> References;

    public ReferenceList()
    {
        References = new SyncRefList<T>(this);
    }
}
