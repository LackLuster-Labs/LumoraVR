// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Web;

internal sealed class WebAddressBlockedException : Exception
{
    public WebAddressBlockedException(string message) : base(message)
    {
    }
}
