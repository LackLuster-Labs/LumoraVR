// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Packages;

// the message is for the person, already in their language
public sealed class PackageException : Exception
{
    public PackageException(LocaleText text, Exception? inner = null) : base(text.Resolve(), inner)
    {
    }

    public PackageException(string text) : base(text)
    {
    }
}
