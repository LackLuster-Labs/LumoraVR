// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.Variables;

internal interface ICloudVariableLink
{
    Sync<string> PathField { get; }

    // null when the owner isnt a field, like the wearer or the signed in account
    Sync<string>? OwnerField { get; }

    Type ValueType { get; }
}
