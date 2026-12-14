// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// value edited on the node, never wired. keeps its parameter name and position so saved values and overload
// signatures still resolve
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class SettingAttribute : Attribute
{
    // what a card placed now starts with, while a saved card with no value keeps the parameter's default. how a node
    // gains a behaviour old graphs never had without changing them -xlinka
    public object? NewCards { get; set; }
}
