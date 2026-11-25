// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Variables;

[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class ValueVariable<T> : VariableBase<T>
{
    public readonly Sync<T> Value;

    // false adopts the existing value under the same identity on bind and is the default, true replaces it with this one
    public readonly Sync<bool> OverrideOnBind;

    public ValueVariable()
    {
        Value = new Sync<T>(this, SyncCoder.GetDefault<T>());
        OverrideOnBind = new Sync<bool>(this, false);
    }

    public static bool IsValidGenericType => Variables.IsSupportedValueType(typeof(T));

    public override bool IsWriteOnly => false;

    public override bool OverridesOnBind => OverrideOnBind.Value;

    // a driven Value loses the write on the drive's next pass, so report it refused, unless the drive takes it
    public override bool AcceptsWrites => Variables.TakesWrites(Value);

    protected override bool HasLocalValue => true;

    protected override T LocalValue
    {
        get => Value.Value;
        set => Value.Value = value;
    }
}
