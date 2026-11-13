// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// an event whose flow the node that set it off can wait on, its Delays and awaits count in the sender's wait
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class WaitedOnAttribute : Attribute
{
}
