// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;

namespace Lumora.Server.Commands;

// a typed line as it left the console thread. World is a number or a name, resolved again when it runs on the main
// thread so a world that restarted in between is still the same world - xlinka
public sealed record ServerCommand(string Verb, IReadOnlyList<string> Args, string? World, IReadOnlySet<string> Flags,
    IReadOnlyDictionary<string, string> Options, string Line)
{
    public bool Has(string flag) => Flags.Contains(flag);

    public string? Option(string name) => Options.TryGetValue(name, out var value) ? value : null;

    public string Rest(int from) => from >= Args.Count ? string.Empty : string.Join(" ", Args.Skip(from));
}
