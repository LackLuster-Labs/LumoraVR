// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// names as the device reported them. Error empty once done
public readonly record struct ArtNetDeviceChanged(string ShortName, string LongName, string Error);
