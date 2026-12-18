// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.UI;

// a volume row's mute, kept apart from its level so unmuting brings the same level back - xlinka
internal sealed record SliderMute(Func<bool> Read, Action<bool> Write);
