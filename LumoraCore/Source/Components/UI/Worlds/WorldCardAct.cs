// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.UI;

internal sealed record WorldCardAct(string Word, string Icon, Lumora.Core.Math.color Colour, Action Press, bool Danger = false);
