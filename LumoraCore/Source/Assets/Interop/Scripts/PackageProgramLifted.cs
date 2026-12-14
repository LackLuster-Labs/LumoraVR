// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// Structured counts reconstructed ifs and loops and Stepped counts numbered step loops - xlinka
public sealed class PackageProgramLifted
{
    public string ClassName { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public int Functions { get; set; }
    public int Structured { get; set; }
    public int Stepped { get; set; }
    public int Failed { get; set; }
    public int Instructions { get; set; }
    public int Fields { get; set; }
    public int Locals { get; set; }

    // lookups by class written back as the lookup itself
    public int Lookups { get; set; }
    public List<string> Problems { get; } = new();

    // the class's entry names as the program exports them, events and methods others call by name
    public List<string> Entries { get; } = new();

    // a class of only fields is still one other behaviours read and write
    public bool Usable => Text.Length > 0 && (Functions == 0 || Failed < Functions);
}
