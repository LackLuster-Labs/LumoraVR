// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;

namespace Lumora.Core.Components;

public abstract class SmoothLocomotionBase : LocomotionModule
{
    public readonly TurnSubmodule Turn = new TurnSubmodule();

    public float MovementDeadzone { get; set; } = LocomotionInputHelper.DefaultDeadzone;
    // pace = push ^ this, 1 is linear
    public float MovementExponent { get; set; } = LocomotionInputHelper.DefaultExponent;
    public bool ExclusiveAxisMode { get; set; } = false;

    protected InputInterface InputInterface { get; private set; } = null!;
    protected IKeyboardDriver KeyboardDriver { get; private set; } = null!;

    protected override void OnActivated()
    {
        InputInterface = Engine.Current?.InputInterface!;
        KeyboardDriver = InputInterface?.GetKeyboardDriver()!;
        Turn.Activate(Owner);
    }

    protected override void OnDeactivated()
    {
        Turn.Deactivate();
        InputInterface = null!;
        KeyboardDriver = null!;
    }
}
