// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Warden;

namespace Lumora.Core.Components.Media;

// the controls are local slots and a local button only has the pressers own rights, so every write runs as a press on the
// player itself. the worlds player then works for anyone allowed to touch things and a users player acts as its owner, see
// DataModelPermissions.EnterControlUse - xlinka
internal static class MediaRights
{
    private static readonly LocaleText PersonTitle = "Controls.Refused.PersonTitle".AsLocale("Someone else's avatar");
    private static readonly LocaleText PersonText = "Controls.Refused.PersonText".AsLocale("This control reaches another person's avatar or something they hold. They have to allow your edits first.");
    private static readonly LocaleText EditTitle = "Controls.Refused.EditTitle".AsLocale("Not allowed here");
    private static readonly LocaleText EditText = "Controls.Refused.EditText".AsLocale("What this control tried to change is not yours, or its maker's, to change in this world.");

    public static PermissionEngine.ControlUseScope Use(Component player)
        => player.World?.DataModelPermissions?.EnterControlUse(player, player.World.LocalUser) ?? default;

    public static bool May(Component player, SyncElement? field)
    {
        if (field == null || field.IsDestroyed || player.IsDestroyed)
            return false;
        using (Use(player))
            return field.IsWriteAllowedQuietly();
    }

    public static bool Do(Component player, Action act, bool tell = true)
    {
        ControlRefusal refused;
        try
        {
            using var use = Use(player);
            act();
            refused = use.Refusal;
        }
        catch (UnauthorizedAccessException)
        {
            refused = ControlRefusal.Edit;
        }
        if (refused == ControlRefusal.None)
            return true;
        if (tell)
            Tell(player.World, refused == ControlRefusal.Person);
        return false;
    }

    public static void Tell(World? world, bool person = false)
        => ToolNotice.Say(world, (person ? PersonTitle : EditTitle).Resolve(), (person ? PersonText : EditText).Resolve());
}
