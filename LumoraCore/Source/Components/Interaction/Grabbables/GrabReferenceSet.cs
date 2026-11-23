// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Utility;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Grabbables")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class GrabReferenceSet<T> : GrabEventBehaviour where T : class, IWorldElement
{
    public readonly SyncRef<SyncRef<T>> Target;

    // empty clears the field
    public readonly SyncRef<T> GrabbedTarget;

    // empty clears the field
    public readonly SyncRef<T> ReleasedTarget;

    public readonly Sync<bool> SetOnGrab;

    public readonly Sync<bool> SetOnRelease;

    public GrabReferenceSet()
    {
        Target = new SyncRef<SyncRef<T>>(this);
        GrabbedTarget = new SyncRef<T>(this);
        ReleasedTarget = new SyncRef<T>(this);
        SetOnGrab = new Sync<bool>(this, true);
        SetOnRelease = new Sync<bool>(this, false);
    }

    protected override void OnGrabbed(Grabbable carrier)
    {
        if (SetOnGrab.Value)
            Write(GrabbedTarget.Target);
    }

    protected override void OnReleased(Grabbable carrier)
    {
        if (SetOnRelease.Value)
            Write(ReleasedTarget.Target);
    }

    private void Write(T? value)
    {
        var target = Target.Target;
        if (target != null && target.CanWrite)
            target.Target = value!;
    }
}
