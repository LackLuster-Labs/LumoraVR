// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Input;

public class Mouse : InputDevice
{
    public readonly Digital LeftButton = new Digital();
    public readonly Digital RightButton = new Digital();
    public readonly Digital MiddleButton = new Digital();
    public readonly Digital MouseButton4 = new Digital();
    public readonly Digital MouseButton5 = new Digital();

    public readonly Analog2D DesktopPosition = new Analog2D();      // screen coordinates
    public readonly Analog2D Position = new Analog2D();              // UI/logical coordinates
    public readonly Analog2D DirectDelta = new Analog2D();           // delta in pixels
    public readonly Analog ScrollWheelDelta = new Analog();

    // sideways scroll this frame, right positive, tilt wheel or touchpad, 0 where the platform reports none
    public readonly Analog HorizontalScrollDelta = new Analog();

    public override void Initialize(InputInterface input, int deviceIndex, string name)
    {
        base.Initialize(input, deviceIndex, name);

        RegisterProperty(LeftButton);
        RegisterProperty(RightButton);
        RegisterProperty(MiddleButton);
        RegisterProperty(MouseButton4);
        RegisterProperty(MouseButton5);
        RegisterProperty(DesktopPosition);
        RegisterProperty(Position);
        RegisterProperty(DirectDelta);
        RegisterProperty(ScrollWheelDelta);
        RegisterProperty(HorizontalScrollDelta);
    }
}
