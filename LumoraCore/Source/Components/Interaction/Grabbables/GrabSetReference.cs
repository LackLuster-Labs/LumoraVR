// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Utility;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Grabbables")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class GrabSetReference<T> : GrabEventBehaviour where T : class, IWorldElement
{
    public readonly SyncRef<SyncRef<T>> Target;

    // empty clears the field
    [OldName("GrabbedTarget")]
    public readonly SyncRef<T> HeldReference;

    // empty clears the field
    [OldName("ReleasedTarget")]
    public readonly SyncRef<T> DroppedReference;

    public readonly Sync<bool> SetOnGrab;

    public readonly Sync<bool> SetOnRelease;

    public GrabSetReference()
    {
        Target = new SyncRef<SyncRef<T>>(this);
        HeldReference = new SyncRef<T>(this);
        DroppedReference = new SyncRef<T>(this);
        SetOnGrab = new Sync<bool>(this, true);
        SetOnRelease = new Sync<bool>(this, false);
    }

    protected override void OnGrabbed(Grabbable carrier)
    {
        if (SetOnGrab.Value)
            Write(HeldReference.Target);
    }

    protected override void OnReleased(Grabbable carrier)
    {
        if (SetOnRelease.Value)
            Write(DroppedReference.Target);
    }

    private void Write(T? value)
    {
        var target = Target.Target;
        if (target != null && target.CanWrite)
            target.Target = value!;
    }
}
