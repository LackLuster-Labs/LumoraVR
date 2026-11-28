// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageScriptException : Exception
{
    public int Line { get; }

    public PackageScriptException(int line, string message) : base(message)
    {
        Line = line;
    }

    public override string ToString() => $"line {Line}: {Message}";
}
