// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Variables;

// the owners machine publishes the cloud value, with no owner the host reads as its own account and can only
// publish what that account may read
[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class CloudValue<T> : CloudValueBase<T>
{
    // the account or group id whose value this is
    public readonly Sync<string> Owner;

    public readonly Sync<CloudValueWrites> Writes;

    public readonly Sync<T> Value;

    private string? _looked;
    private bool _present;

    public CloudValue()
    {
        Owner = new Sync<string>(this, "");
        Writes = new Sync<CloudValueWrites>(this, CloudValueWrites.Ignore);
        Value = new Sync<T>(this, SyncCoder.GetDefault<T>());
    }

    protected override Sync<T> TargetField => Value;

    protected override Sync<string>? OwnerField => Owner;

    protected override string? OwnerId => string.IsNullOrEmpty(Owner.Value) ? null : Owner.Value;

    protected override bool ShouldUpdate
    {
        get
        {
            string? owner = OwnerId;
            if (owner != null && owner == CloudVariables.Account)
                return true;
            if (World == null || !World.IsAuthority)
                return false;
            if (_looked != owner)
            {
                _looked = owner;
                _present = owner != null && Holds(owner);
            }
            return !_present;
        }
    }

    protected override bool WritesBack => Writes.Value switch
    {
        CloudValueWrites.Always => true,
        CloudValueWrites.OwnerOnly => OwnerId != null && OwnerId == CloudVariables.Account,
        _ => false,
    };

    public override void OnUserJoined(User user)
    {
        base.OnUserJoined(user);
        Seen(user, present: true);
    }

    // the leaving user may still be listed during OnUserLeft
    public override void OnUserLeft(User user)
    {
        base.OnUserLeft(user);
        Seen(user, present: false);
    }

    private void Seen(User user, bool present)
    {
        if (World?.IsAuthority == true && OwnerId != null && user.AccountId.Value == OwnerId)
        {
            _looked = OwnerId;
            _present = present;
            MarkChangeDirty();
        }
    }

    private bool Holds(string account)
    {
        foreach (var user in World.GetAllUsers())
        {
            if (!user.IsDestroyed && user.AccountId.Value == account)
                return true;
        }
        return false;
    }
}
