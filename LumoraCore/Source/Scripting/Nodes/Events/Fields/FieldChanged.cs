// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// ChangedBy identifies remote changes only; local writes, full state, corrections and catch-up carry no user - xlinka
public readonly record struct FieldChanged(User? ChangedBy);
