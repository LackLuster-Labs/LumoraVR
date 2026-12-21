// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Nexus.Packages;

public sealed class PackageVersionException : IOException
{
    public PackageVersionException(int version) : base($"The package is version {version}, newer than this build reads.")
    {
    }
}
