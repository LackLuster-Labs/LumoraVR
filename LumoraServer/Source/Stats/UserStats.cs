// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Server.Stats;

public sealed record UserStats(string Name, string AccountId, string Role, int PingMs, bool Relayed, DateTime JoinedAt, float LossPercent,
    bool Present, bool Silenced);
