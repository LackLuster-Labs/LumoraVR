// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Variables;

[ComponentCategory("Data/Variables")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements)]
public class ReferenceVariableReset<T> : VariableResetBase<T> where T : class, IWorldElement
{
    // empty clears the variable
    public readonly SyncRef<T> ResetTarget;

    public ReferenceVariableReset()
    {
        ResetTarget = new SyncRef<T>(this);
    }

    protected override T ResetVariableValue => ResetTarget.Target;
}
