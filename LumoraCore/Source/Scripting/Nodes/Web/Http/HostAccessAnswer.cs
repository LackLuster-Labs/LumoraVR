// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// lowercase, no scheme or port. empty when the text named no host
public readonly record struct HostAccessAnswer(string Key);
