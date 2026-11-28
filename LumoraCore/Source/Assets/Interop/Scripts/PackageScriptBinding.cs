// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop.Scripts;

// binding keys distinguish the script object import root and referenced objects - xlinka
public sealed class PackageScriptBinding
{
    public static readonly object Self = new Marker("self");
    public static readonly object Root = new Marker("root");

    public string Name { get; init; } = string.Empty;
    public string Type { get; init; } = "slot";
    public object? Key { get; init; }

    private sealed class Marker
    {
        private readonly string _name;

        public Marker(string name) => _name = name;

        public override string ToString() => _name;
    }
}
