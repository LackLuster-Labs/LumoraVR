// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;

namespace Lumora.Godot.Helpers;

// the main RenderingDevice belongs to the render thread, updates and frees go there in order - xlinka
// already on that thread then just do it - xlinka
internal static class RenderThread
{
    public static void Run(Action work)
    {
        if (RenderingServer.IsOnRenderThread())
            work();
        else
            RenderingServer.CallOnRenderThread(Callable.From(work));
    }

    public static void Free(RenderingDevice? device, Rid texture)
    {
        if (device == null || !texture.IsValid)
            return;
        if (RenderingServer.IsOnRenderThread())
            device.FreeRid(texture);
        else
            RenderingServer.CallOnRenderThread(Callable.From(() => device.FreeRid(texture)));
    }
}
