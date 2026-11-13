// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// an action whose next and failed wait for the flows it set off when its bool setting of this name is on. off, it
// runs like any action, so a card saved before the setting existed is unchanged
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WaitsForAttribute : Attribute
{
    public WaitsForAttribute(string setting) => Setting = setting;

    public string Setting { get; }
}
