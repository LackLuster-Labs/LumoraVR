// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Touch;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Interaction/Touch")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class TouchSetReference<T> : TouchResponder where T : class, IWorldElement
{
    public readonly SyncRef<SyncRef<T>> TargetReference;

    // empty clears the target
    public readonly SyncRef<T> Value;

    public TouchSetReference()
    {
        TargetReference = new SyncRef<SyncRef<T>>(this);
        Value = new SyncRef<T>(this);
    }

    protected override void Fire(TouchContact contact, User? actor)
    {
        var target = TargetReference.Target;
        if (target != null && target.CanWrite)
            target.Target = Value.Target;
    }
}
