// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Script;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// Bindings follows graph slot order and Graph stays null after parse failure - xlinka
public sealed class PackageScriptConversion
{
    public string ClassName { get; init; } = string.Empty;
    public LoomUnit Unit { get; init; } = null!;
    public string Text { get; init; } = string.Empty;
    public ScriptGraph? Graph { get; set; }
    public List<PackageScriptBinding> Bindings { get; } = new();
    public PackageScriptReport Report { get; init; } = new();
    public List<string> Problems { get; } = new();

    // entry points by name, the Functions other things can run
    public List<string> Entries { get; } = new();

    // it listens for people or things inside its object's colliders, so those have to stay as triggers
    public bool UsesTriggers { get; set; }

    // it listens for a click on its object
    public bool UsesInteract { get; set; }

    // it listens for its object being picked up, let go or used while held, so the object has to be one a hand can take
    public bool UsesPickup { get; set; }
}
