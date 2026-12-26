// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;

namespace Lumora.Core.Components.UI.Worlds;

// the screen a sheet stands in, the worlds window or the market
internal interface ISheetHost
{
    World World { get; }
    bool IsDestroyed { get; }
    void StartTask(Func<Task> task);
    void Redraw();
}
