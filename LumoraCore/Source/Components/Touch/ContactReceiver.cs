// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Touch;

[ComponentCategory("Interaction/Touch")]
[DefaultUpdateOrder(2100)]
public class ContactReceiver : ContactVolume
{
    public readonly Sync<ContactReceiverMode> Mode;
    public readonly Sync<bool> AllowSelf;
    public readonly Sync<bool> AllowOthers;

    public readonly Sync<bool> FromAvatars;
    public readonly Sync<bool> FromWorld;

    // Enter only, minimum arrival speed in m/s
    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MinVelocity;

    // also reports into that receiver, its Value becomes the larger of the two
    public readonly SyncRef<ContactReceiver> ReportTo;

    [NonPersistent]
    public readonly Sync<float> Value;

    [NonPersistent]
    public readonly Sync<bool> Touching;

    private ContactManager? _manager;

    internal float Raw;
    internal bool RawTouching;
    internal bool WasTouching;

    public ContactReceiver()
    {
        Mode = new Sync<ContactReceiverMode>(this, ContactReceiverMode.Constant);
        AllowSelf = new Sync<bool>(this, true);
        AllowOthers = new Sync<bool>(this, true);
        FromAvatars = new Sync<bool>(this, true);
        FromWorld = new Sync<bool>(this, true);
        MinVelocity = new Sync<float>(this, 0.05f);
        ReportTo = new SyncRef<ContactReceiver>(this);
        Value = new Sync<float>(this, 0f);
        Touching = new Sync<bool>(this, false);
    }

    public override void OnStart()
    {
        base.OnStart();
        _manager = ContactManager.For(World);
        _manager?.Register(this);
    }

    public override void OnDestroy()
    {
        _manager?.Unregister(this);
        _manager = null;
        base.OnDestroy();
    }

    // first receiver to update each frame runs the whole world's contact pass
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (IsDestroyed)
            return;
        _manager ??= ContactManager.For(World);
        _manager?.Tick();
    }

    // disabled reads nothing immediately, whether or not another receiver is left to run the pass
    public override void OnDisabled()
    {
        base.OnDisabled();
        WasTouching = false;
        if (IsDestroyed || World == null)
            return;
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        Publish(0f, false);
    }

    internal void Publish(float value, bool touching)
    {
        Value.SetValueSilently(value);
        Touching.SetValueSilently(touching);
    }
}
