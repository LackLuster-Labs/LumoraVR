// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Lumora.Fluids.Hooks;

namespace Lumora.Source.Modules;

// naming a module type keeps the project reference in metadata so both module assemblies load
// runs inside Godots .NET entry point before its function pointers are set, must never touch a Godot type, fragile as fuck -xlinka
internal static class FluidsLink
{
#pragma warning disable CA2255 // the game assembly is the host here, not a library someone else loads
    [ModuleInitializer]
    internal static void Boot() => FluidModule.Boot();
#pragma warning restore CA2255
}
