// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

// Row null = the page itself
internal sealed record SettingsFind(SettingsPage Page, ListingItem? Row, SettingsOpener? Inside, BindSection? Section, string Hint);
