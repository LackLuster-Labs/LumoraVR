// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Fluids;

// in an export this runs before godot's interop exists and before the data folder is pinned, so no godot, no engine
// instance, no log, fuck all. failures go in Problems and the boot logs those once the engine has a log -xlinka
public static class FluidModuleData
{
    private static readonly List<string> _problems = new();
    private static bool _registered;

    public static IReadOnlyList<string> Problems => _problems;

    public static void Register()
    {
        if (_registered)
            return;
        _registered = true;

        // node ports carry these and a node with an unknown port type just gets left out of the registry
        // the core's field scan only finds enums in plain Sync<> fields, FluidStickMode lives in a WearerSync and
        // FluidReleaseKind in no field at all, annoyingly
        RegisterEnum("fluidStickMode", typeof(FluidStickMode));
        RegisterEnum("fluidReleaseKind", typeof(FluidReleaseKind));
        RegisterEnum("fluidPourMode", typeof(FluidPourMode));
        RegisterEnum("fluidPreset", typeof(FluidPreset));

        ScriptEnvironment.AddNodeAssembly(typeof(FluidModuleData).Assembly);
        FluidCatalog.Register();
        FluidCoupling.Register();
        // before the store is read, so the first sign in carries the stick mode into that account's set
        FluidAccountSync.Register();
    }

    // the core's scan registers the same lower-first names later, same name same type twice is a no-op so order
    // doesnt matter
    // a clash with a different type under the same name is a proper problem
    private static void RegisterEnum(string name, Type type)
    {
        try
        {
            ScriptTypes.RegisterEnum(name, type);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _problems.Add($"Loom enum '{name}' not registered: {ex.Message}");
        }
    }
}
