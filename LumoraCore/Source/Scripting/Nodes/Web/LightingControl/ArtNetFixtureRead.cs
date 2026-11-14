// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// as the fixture reports them, empty where it didn't say. Error empty once read
public readonly record struct ArtNetFixtureRead(string Label, string Model, string Manufacturer, string Error);
