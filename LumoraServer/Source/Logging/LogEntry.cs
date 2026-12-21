// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Server.Logging;

// Note marks a line the gate wrote itself, a repeat count or a suppression summary - xlinka
public readonly record struct LogEntry(DateTime Time, ServerLogLevel Level, string Category, string Text, bool Note = false);
