// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.Variables;

// Local drive reads the signed-in account unless Owner is set. WriteBack appears on the field after the cloud value accepts it.
[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class CloudValueDriver<T> : CloudVariableLink<T>
{
    public readonly HoldingFieldDrive<T> Target;

    public readonly Sync<bool> WriteBack;

    // what the target shows while the variable cannot be read here
    public readonly Sync<T> Fallback;

    // account or group id, empty = the account signed in on each machine
    public readonly Sync<string> Owner;

    public CloudValueDriver()
    {
        Target = new HoldingFieldDrive<T>(this) { LocalValueOnly = true };
        WriteBack = new Sync<bool>(this, true);
        Fallback = new Sync<T>(this, SyncCoder.GetDefault<T>());
        Owner = new Sync<string>(this, "");
        Target.Holds = () => WriteBack.Value;
        Target.SetupValueSetHook((_, value) =>
        {
            if (WriteBack.Value && Push(value))
                Target.SetValue(value);
        });
    }

    // the variable is read on this machine and drives the target
    public bool Linked { get; private set; }

    protected override Sync<string>? OwnerField => Owner;

    protected override string? OwnerId => string.IsNullOrEmpty(Owner.Value) ? CloudVariables.Account : Owner.Value;

    protected override bool ShouldUpdate => true;

    protected override void ValueUpdated(in CloudVariableView view)
    {
        Target.SetValue(CloudVariableValues.Read<T>(view.Definition!.VariableType, view.Text));
        Linked = true;
    }

    protected override void ValueReset(bool soft)
    {
        if (!soft)
            Target.SetValue(Fallback.Value);
        Linked = false;
    }
}
