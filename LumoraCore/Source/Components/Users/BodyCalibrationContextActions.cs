// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class BodyCalibrationContextActions : ContextMenuOffer
{
    private static readonly float[] CalibrateFill = { 0.10f, 0.22f, 0.30f, 0.92f };
    private static readonly float[] CancelFill = { 0.32f, 0.10f, 0.10f, 0.92f };

    private static readonly LocaleText Topic = "Menu.Self.Calibration".AsLocale("Calibration");
    private static readonly LocaleText TopicDetail = "Menu.Self.Calibration.Detail".AsLocale("Calibrate or reset your trackers");

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        if (Slot?.ActiveUserRoot?.ActiveUser != World?.LocalUser)
            return;

        var userRoot = Slot?.ActiveUserRoot;
        if (userRoot == null || World == null)
            return;

        var world = World;

        // Cancel stays reachable if the headset or last tracker drops out mid-calibration, or the user is stuck
        // frozen in the pose. one press on the first ring, the way out of the pose never hides in a page
        if (TrackerCalibration.FindActive(world) != null)
        {
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Self,
                Colour = RingColour.Calibrate,
                Label = UsersLocale.CancelCalibration.Resolve(),
                IconPath = "close",
                FillColor = CancelFill,
                KeepsOpen = true,
                OnPressed = _ =>
                {
                    TrackerCalibration.FindActive(world)?.Cancel();
                    userRoot.ContextMenu?.Close();
                },
            });
            return;
        }

        if (!TrackerCalibration.TrackersReady(out _))
            return;

        // a page of its own so a stray press on the first ring never t-poses anyone or wipes a good calibration,
        // the ring puts its two entries on opposite sides -xlinka
        var calibration = new ContextMenuPage(Topic.Resolve());

        // kept open so a refusal shows on the hub, a start closes the ring itself
        calibration.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Self,
            Colour = RingColour.Calibrate,
            Label = UsersLocale.Calibrate.Resolve(),
            Hint = RingHints.Calibrate.Resolve(),
            IconPath = "pose",
            FillColor = CalibrateFill,
            KeepsOpen = true,
            OnPressed = item =>
            {
                if (!TrackerCalibration.TryBeginForLocalUser(world, out string reason))
                {
                    item.Detail = reason;
                    return;
                }
                userRoot.ContextMenu?.Close();
            },
        });

        // while there is a calibration to forget, so a bad one can be undone and done again
        if (TrackerCalibration.HasStored())
        {
            calibration.AddItem(new ContextMenuItem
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

        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Self,
            Colour = RingColour.Calibrate,
            Label = Topic.Resolve(),
            Hint = TopicDetail.Resolve(),
            IconPath = "pose",
            FillColor = CalibrateFill,
            SubPage = calibration,
        });
    }
}
