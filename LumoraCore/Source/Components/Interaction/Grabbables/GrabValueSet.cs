// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Utility;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Grabbables")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class GrabValueSet<T> : GrabEventBehaviour
{
    public readonly SyncRef<IField<T>> Target;

    public readonly Sync<T> GrabbedValue;

    public readonly Sync<T> ReleasedValue;

    public readonly Sync<bool> SetOnGrab;

    public readonly Sync<bool> SetOnRelease;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    public GrabValueSet()
    {
        Target = new SyncRef<IField<T>>(this);
        GrabbedValue = new Sync<T>(this, SyncCoder.GetDefault<T>());
        ReleasedValue = new Sync<T>(this, SyncCoder.GetDefault<T>());
        SetOnGrab = new Sync<bool>(this, true);
        SetOnRelease = new Sync<bool>(this, false);
    }

    protected override void OnGrabbed(Grabbable carrier)
    {
        if (SetOnGrab.Value)
            Write(GrabbedValue.Value);
    }

    protected override void OnReleased(Grabbable carrier)
    {
        if (SetOnRelease.Value)
            Write(ReleasedValue.Value);
    }

    private void Write(T value)
    {
        var target = Target.Target;
        if (target != null && target.CanWrite)
            target.Value = value;
    }
}
