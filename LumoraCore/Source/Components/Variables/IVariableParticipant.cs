// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Variables;

// declaration holds the value, field binding borrows one, driver only consumes it
public interface IVariableParticipant : IWorldElement
{
    // "Scope/Name" or just "Name"
    string? VariablePath { get; }

    // re-resolve the scope next changes pass. called when the hierarchy above moved or a scope was renamed or removed
    void MarkScopeDirty();

    bool RefreshBinding();
}

// readable participants supply the value and take writes back, write-only ones like drivers only receive it
public interface IVariableParticipant<T> : IVariableParticipant
{
    // write-only ones don't count as readable, a variable with only drivers is absent and every driver falls back to its default
    bool IsWriteOnly { get; }

    // true replaces the scope's existing value for this identity on bind, false adopts it
    bool OverridesOnBind { get; }

    // false for a field binding whose target is read-only or already driven
    bool AcceptsWrites { get; }

    // the manager broadcasts through the setter
    T VariableValue { get; set; }
}
