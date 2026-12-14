// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

[ComponentCategory("Users/Locomotion")]
public class NullLocomotionModule : LocomotionModule
{
    protected override string StockName => "None";
    public override LocomotionKind Kind => LocomotionKind.None;
    public override void OnModuleUpdate(float delta) { }
}
