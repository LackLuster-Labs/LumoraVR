// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

// capture world-only JPEGs without private UI; false may mean pending render, so poll again
// the capture provider is absent when headless - xlinka
public interface IViewCapture
{
    bool TryCapture(int width, int height, out byte[] jpeg);
}
