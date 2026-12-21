// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Config;

// off only ever takes away, on leaves the world and its mode to decide - xlinka
public sealed record FeatureSwitches(bool Voice, bool Scripts, bool WebAccess, bool FileImport, bool AvatarChange, bool SpawnItems)
{
    public static readonly FeatureSwitches AllOn = new(true, true, true, true, true, true);
}
