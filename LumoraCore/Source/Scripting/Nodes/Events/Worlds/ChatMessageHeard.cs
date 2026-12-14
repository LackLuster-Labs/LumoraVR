// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Scripting;

// sender null on a world line, time is utc as it arrived on this machine
public readonly record struct ChatMessageHeard(User? Sender, string Text, DateTime Time, bool IsLocalUser, bool FromWorld);
