// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading;

namespace Lumora.Core;

// people's own effects are what anyone but the world and its host brought along, told apart by the byte the ids were
// made under like ItemProtection and DestroyAlongside. a held world object stays the world's. off the root slot like
// WorldCameraRules, none yet reads as allowed -xlinka
public static class WorldEffectRules
{
    private static int _version;

    // bumped when any world flips its switch, renderers look again on it instead of asking every frame
    public static int Version => Volatile.Read(ref _version);

    internal static void Flipped() => Interlocked.Increment(ref _version);

    public static bool AllowsPeoples(World? world)
        => Settings(world) is not { } settings || settings.AllowPeoplesEffects.Value;

    public static bool IsPersonal(IWorldElement? element)
    {
        if (element == null)
            return false;
        byte made = element.ReferenceID.GetUserByte();
        return IsPersonal(made, element.World?.UserHoldingByte(made) is { IsHost: true });
    }

    // authority and local ids are the world's, a user byte is the person's unless the host holds it
    public static bool IsPersonal(byte made, bool heldByHost) => RefIDConstants.IsValidUserByte(made) && !heldByHost;

    public static bool Draws(IWorldElement? element) => !IsPersonal(element) || AllowsPeoples(element?.World);

    private static WorldSettings? Settings(World? world)
        => world?.RootSlot?.GetComponent<WorldSettings>() is { IsDestroyed: false } settings ? settings : null;
}
