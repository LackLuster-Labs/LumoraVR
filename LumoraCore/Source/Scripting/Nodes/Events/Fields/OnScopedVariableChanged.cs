// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Variables/Scoped/On Scoped Variable Changed", Description = "A named variable the source can reach changed value, came, or went: in the nearest scope that takes unnamed variables and the nearest scope of each name above it.")]
[SourcedEvent]
public sealed class OnScopedVariableChanged : EventNode<ScopedVariableChanged>
{
}
