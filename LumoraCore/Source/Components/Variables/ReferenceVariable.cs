// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Variables;

[ComponentCategory("Data/Variables")]
// any component's list goes in one list type, the one graphs read lists through -xlinka
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Networking.Sync.ISyncList))]
public class ReferenceVariable<T> : VariableBase<T> where T : class, IWorldElement
{
    public readonly SyncRef<T> Reference;

    // false adopts the identity's existing target on bind, true replaces it with this one
    public readonly Sync<bool> OverrideOnBind;

    public ReferenceVariable()
    {
        Reference = new SyncRef<T>(this);
        OverrideOnBind = new Sync<bool>(this, false);
    }

    public override bool IsWriteOnly => false;

    public override bool OverridesOnBind => OverrideOnBind.Value;

    // a driven Reference loses the write on the drive's next pass, so report it refused, unless the drive takes it
    public override bool AcceptsWrites => Variables.TakesWrites(Reference);

    protected override bool HasLocalValue => true;

    protected override T LocalValue
    {
        get => Reference.Target;
        // drop destroyed elements, the ref reads back null anyway and a dead RefID makes the variable look bound when it isn't
        set => Reference.Target = (value is { IsDestroyed: false } ? value : null)!;
    }
}
