// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public interface IInputUpdateReceiver
{
    // runs before regular updates, read tracking and set slot transforms here so other components see them
    void BeforeInputUpdate();

    void AfterInputUpdate();
}
