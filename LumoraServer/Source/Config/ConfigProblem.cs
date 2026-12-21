// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Config;

// path like worlds[0].restart.onCrash, empty for the file as a whole - xlinka
public readonly record struct ConfigProblem(string Path, string Message, bool Warning = false)
{
    public override string ToString() => Path.Length == 0 ? Message : $"{Path}: {Message}";
}
