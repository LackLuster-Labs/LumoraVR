// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class BodyCalibrationContextActions : ContextMenuOffer
{
    private static readonly float[] CalibrateFill = { 0.10f, 0.22f, 0.30f, 0.92f };
    private static readonly float[] CancelFill = { 0.32f, 0.10f, 0.10f, 0.92f };

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        var userRoot = Slot?.ActiveUserRoot;
        if (userRoot == null || World == null)
            return;

        var world = World;
        bool cancels = TrackerCalibration.FindActive(world) != null;

        // Cancel stays reachable if the headset or last tracker drops out mid-calibration, or the user is stuck
        // frozen in the pose
        if (!cancels && !TrackerCalibration.TrackersReady(out _))
            return;

        // kept open so a refusal shows on the hub, a start closes the ring itself
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Self,
            Colour = RingColour.Calibrate,
            Label = (cancels ? UsersLocale.CancelCalibration : UsersLocale.Calibrate).Resolve(),
            Hint = cancels ? null : RingHints.Calibrate.Resolve(),
            IconPath = cancels ? "close" : "pose",
            FillColor = cancels ? CancelFill : CalibrateFill,
            KeepsOpen = true,
            OnPressed = item =>
            {
                if (cancels)
                {
                    TrackerCalibration.FindActive(world)?.Cancel();
                    userRoot.ContextMenu?.Close();
                    return;
                }

                if (!TrackerCalibration.TryBeginForLocalUser(world, out string reason))
                {
                    item.Detail = reason;
                    return;
                }
                userRoot.ContextMenu?.Close();
            },
        });

        // beside Calibrate while there is a calibration to forget, so a bad one can be undone and done again
        if (cancels || !TrackerCalibration.HasStored())
            return;
        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Self,
            Label = UsersLocale.ResetCalibration.Resolve(),
            Hint = RingHints.ForgetCalibration.Resolve(),
            IconPath = "refresh",
            Destructive = true,
            OnPressed = _ =>
            {
                TrackerCalibration.ResetStored(world);
                userRoot.ContextMenu?.Close();
            },
        });
    }
}
