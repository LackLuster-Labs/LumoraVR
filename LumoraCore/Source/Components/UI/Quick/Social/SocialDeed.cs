// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// Hue null = plain, Quiet = plain plate with only the word in the hue
internal readonly record struct SocialDeed(SocialAct Act, string Label, color? Hue, bool Live = true, string Tip = "", bool Quiet = false, string Icon = "");
