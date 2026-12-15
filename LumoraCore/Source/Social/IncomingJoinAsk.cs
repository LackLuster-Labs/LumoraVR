// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Social;

// EndsAt on Environment.TickCount64, so a clock change cant stretch or kill one
public sealed record IncomingJoinAsk(JoinAskInfo Info, long EndsAt)
{
    public bool Open => Environment.TickCount64 < EndsAt;
    public TimeSpan Left => TimeSpan.FromMilliseconds(System.Math.Max(0, EndsAt - Environment.TickCount64));
}
