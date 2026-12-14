// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;

namespace Lumora.Core.Components.Interaction;

public delegate void GrabStateEvent(GrabCheck check, Grabbable carrier, User? user);

// derived not replicated, the host-arbitrated holder ref already travels so no traffic and no write race
// non-persistent, saved worlds reload with nothing held and a stored true would light every held effect on load -xlinka
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public class GrabCheck : GrabEventBehaviour, ICustomInspectorUI
{
    [NonPersistent]
    public readonly Sync<bool> IsGrabbed;

    // true while the holder is the local user
    [NonPersistent]
    public readonly Sync<bool> GrabbedByLocalUser;

    [NonPersistent]
    public readonly SyncRef<User> GrabbingUser;

    // runs on the holder's peer when the grip closes
    public readonly SyncDelegate<GrabStateEvent> GrabbedAction;

    // runs on the holder's peer when the grip opens or the object is taken
    public readonly SyncDelegate<GrabStateEvent> ReleasedAction;

    // local-only grab edge for code that isn't a world element
    public event GrabStateEvent? Grabbed;

    public event GrabStateEvent? Released;

    public GrabCheck()
    {
        IsGrabbed = new Sync<bool>(this, false);
        GrabbedByLocalUser = new Sync<bool>(this, false);
        GrabbingUser = new SyncRef<User>(this);
        GrabbedAction = new SyncDelegate<GrabStateEvent>(this);
        ReleasedAction = new SyncDelegate<GrabStateEvent>(this);
    }

    public Grabber? Holder => Carrier?.Grabber;

    // last written not Target, a silent write resolves like a remote update so reading back lags, spins the bloody write
    private User? _mirrored;

    protected override void OnBehaviourUpdate(float delta)
    {
        var holder = Holder;
        var user = holder?.OwningUser;
        bool grabbed = holder != null;
        bool local = user != null && ReferenceEquals(user, World?.LocalUser);

        if (grabbed == IsGrabbed.Value && local == GrabbedByLocalUser.Value
            && ReferenceEquals(user, _mirrored))
            return;

        _mirrored = user;
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        IsGrabbed.SetValueSilently(grabbed);
        GrabbedByLocalUser.SetValueSilently(local);
        GrabbingUser.SetValueSilently(user?.ReferenceID ?? RefID.Null);
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        // disabled check stops updating, stale values would stay on the fields and keep every held effect lit
        _mirrored = null;
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        IsGrabbed.SetValueSilently(false);
        GrabbedByLocalUser.SetValueSilently(false);
        GrabbingUser.SetValueSilently(RefID.Null);
    }

    protected override void OnGrabbed(Grabbable carrier)
    {
        var user = carrier.Grabber?.OwningUser;
        Grabbed?.Invoke(this, carrier, user);
        GrabbedAction.Target?.Invoke(this, carrier, user);
    }

    protected override void OnReleased(Grabbable carrier)
    {
        var user = carrier.Grabber?.OwningUser;
        Released?.Invoke(this, carrier, user);
        ReleasedAction.Target?.Invoke(this, carrier, user);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, GrabLocale.Carrier, Carrier?.Slot?.SlotName.Value is { } carrier ? carrier : GrabLocale.None);
        InspectorStats.AddRow(ui, GrabLocale.Holder, Holder?.Slot?.SlotName.Value is { } holder ? holder : GrabLocale.Nobody);
        InspectorStats.AddRow(ui, GrabLocale.User, GrabbingUser.Target?.UserName.Value is { } user ? user : GrabLocale.Nobody);
        InspectorStats.AddRow(ui, GrabLocale.LocalHand, GrabbedByLocalUser.Value ? GrabLocale.Yes : GrabLocale.No);
    }
}
