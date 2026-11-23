// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal static class SpawnLocale
{
    public static readonly LocaleText Spawning = "Inventory.Readout.Spawning".AsLocale("Spawning");
    public static readonly LocaleText Spawned = "Inventory.Readout.Spawned".AsLocale("Spawned");
    public static readonly LocaleText InFront = "Inventory.Readout.InFront".AsLocale("In front of you");
    public static readonly LocaleText PuttingOn = "Inventory.Readout.PuttingOn".AsLocale("Putting on");
    public static readonly LocaleText PutOn = "Inventory.Readout.PutOn".AsLocale("Wearing it");
    public static readonly LocaleText Wearing = "Inventory.Readout.Wearing".AsLocale("It shows as soon as it has loaded");
    public static readonly LocaleText WouldNotEquip = "Inventory.Readout.WouldNotEquip".AsLocale("In front of you, but it would not go on");
}
