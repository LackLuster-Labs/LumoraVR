// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Networking.Web;
using FontFallback = Lumora.Core.Assets.FontFallback;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private const string MovementPath = "movement";
    private const string LookingPath = "movement.looking";

    private void BuildMovement()
    {
        const string path = MovementPath;
        Describe(path, "Settings.Page.Movement.Blurb".AsLocale("How you walk, fly and turn"));
        // a standalone headset has no mouse but it still has a laser
        if (DrawsOwnScreen)
            AddPage(path, LookingPath, "compass", "Settings.Page.Looking".AsLocale("Looking & Pointing"),
                "Settings.Page.Looking.Blurb".AsLocale("How your mouse moves the view and how steady your laser is"));
        else
            AddPage(path, LookingPath, "laser", "Settings.Page.Pointing".AsLocale("Pointing"),
                "Settings.Page.Pointing.Blurb".AsLocale("How steady your laser is"));
        BuildLookingPage();

        Header(path, "Walking", "Settings.Movement.Section.Walking".AsLocale("Walking & Flying"));
        _entries.Add(path, new ListingCustom("locomotion", KindLocomotion, "Settings.Movement.Mode".AsLocale("Mode"))
        {
            DetailText = "Settings.Movement.Mode.Hint".AsLocale("Your pick for every world. The context menu changes it only for the one you are in"),
        });
        // read live by walk and noclip. desktop only has the view direction and ignores it
        var direction = ListingChoice.FromEnum<MovementDirection>("movedirection", "Settings.Movement.Direction".AsLocale("Direction"),
            () => EngineSettings.MovementDirection, v => EngineSettings.MovementDirection = v);
        direction.Options = new[]
        {
            "Settings.Movement.Direction.Head".AsLocale("Head").Resolve(),
            "Settings.Movement.Direction.Hand".AsLocale("Hand").Resolve(),
        };
        direction.DetailText = "Settings.Movement.Direction.Hint".AsLocale("In VR, move where you look or where the hand on the move stick points");
        _entries.Add(path, direction);
        // written straight into the stick's own bindings so these rows and the controls screen never disagree
        // a stick bound to something else there shows no option picked
        StickRow(path, "leftstick", "Settings.Movement.LeftStick".AsLocale("Left Stick"), Input.Chirality.Left,
            "Settings.Movement.LeftStick.Hint".AsLocale("Walk with either stick or both. Walk and Turn turns when the stick goes sideways"));
        StickRow(path, "rightstick", "Settings.Movement.RightStick".AsLocale("Right Stick"), Input.Chirality.Right,
            "Settings.Movement.RightStick.Hint".AsLocale("Turn Only flies up and down with forward and back unless you turn that off below"));
        _entries.Add(path, new ListingToggle("stickflies", "Settings.Movement.StickFlies".AsLocale("Fly Up and Down with the Stick"))
        {
            Read = () => Engine.Current?.InputInterface?.Actions?.StickFlies() ?? EngineSettings.StickFlies,
            Write = on =>
            {
                EngineSettings.StickFlies = on;
                Engine.Current?.InputInterface?.Actions?.SetStickFlies(on);
                PersistBindings();
            },
            DetailText = "Settings.Movement.StickFlies.Hint".AsLocale("Forward and back on a Turn Only stick climb and sink. Off, you fly where you look"),
        });
        Opens(path, "handsbusy", "Settings.Movement.HandsBusy".AsLocale("Sticks While You Hold Something"),
            "Settings.Movement.HandsBusy.Hint".AsLocale("What the sticks do in VR while a hand holds something with its laser or uses a tool with Secondary"), null, inside =>
            {
                Toggle(inside, "freehandtank", "Settings.Movement.FreeHandTankControls".AsLocale("Tank controls with one free hand"),
                    () => EngineSettings.FreeHandTankControls, v => EngineSettings.FreeHandTankControls = v,
                    "Settings.Movement.FreeHandTankControls.Hint".AsLocale("With one hand busy, the other stick walks forward and back and turns. Let that stick go to the middle once to start"));
                Toggle(inside, "busyhandsstill", "Settings.Movement.StillWithBothHandsBusy".AsLocale("No stick movement with both hands busy"),
                    () => EngineSettings.StillWithBothHandsBusy, v => EngineSettings.StillWithBothHandsBusy = v,
                    "Settings.Movement.StillWithBothHandsBusy.Hint".AsLocale("With both hands busy, neither stick walks, turns or flies"));
            });
        Slider(path, "noclip", "Settings.Movement.NoclipSpeed".AsLocale("Noclip Speed"), SettingsCatalog.NoclipSpeed,
            () => EngineSettings.NoclipSpeed, v => EngineSettings.NoclipSpeed = v, v => $"{v:0.#} m/s");

        Header(path, "Turning", "Settings.Movement.Section.Turning".AsLocale("Turning"));
        var turning = ListingChoice.FromEnum<EngineSettings.TurnStyle>("turnmode", "Settings.Movement.TurnStyle".AsLocale("Turn Style"),
            () => EngineSettings.TurnMode, v => EngineSettings.TurnMode = v);
        turning.Options = new[] { "Quick.Turn.Snap".AsLocale("Snap").Resolve(), "Quick.Turn.Smooth".AsLocale("Smooth").Resolve() };
        _entries.Add(path, turning);
        // only one of these two is live at a time, the idle one greys out so the list doesn't reflow
        var snap = Slider(path, "snapangle", "Settings.Movement.SnapAngle".AsLocale("Snap Angle"), SettingsCatalog.SnapTurnAngle,
            () => EngineSettings.SnapTurnAngle, v => EngineSettings.SnapTurnAngle = v, v => $"{v:0}°");
        snap.Tag = EngineSettings.TurnStyle.Snap;
        var smooth = Slider(path, "smoothspeed", "Settings.Movement.SmoothTurnSpeed".AsLocale("Smooth Turn Speed"), SettingsCatalog.SmoothTurnSpeed,
            () => EngineSettings.SmoothTurnSpeed, v => EngineSettings.SmoothTurnSpeed = v, v => $"{v:0}°/s");
        smooth.Tag = EngineSettings.TurnStyle.Smooth;
    }

    private void BuildLookingPage()
    {
        const string path = LookingPath;
        if (DrawsOwnScreen)
        {
            Header(path, "Mouse", "Settings.Movement.Section.Mouse".AsLocale("Mouse"));
            Slider(path, "mousesens", "Settings.Movement.MouseSensitivity".AsLocale("Mouse Sensitivity"), SettingsCatalog.MouseSensitivity,
                () => EngineSettings.MouseSensitivity, v => EngineSettings.MouseSensitivity = v, v => $"{v:0.00}x");
            Slider(path, "mousesmooth", "Settings.Movement.MouseSmoothing".AsLocale("Mouse Smoothing"), SettingsCatalog.MouseSmoothing,
                () => EngineSettings.MouseSmoothing, v => EngineSettings.MouseSmoothing = v,
                v => v <= 0.001f ? OffLabel.Resolve() : $"{v:0.00}").DetailText =
                "Settings.Movement.MouseSmoothing.Hint".AsLocale("Evens out the view, which then follows the mouse a little later");
            // only hold or toggle, the key itself is bound on the controls page - xlinka
            _entries.Add(path, new ListingChoice("freelookkey", "Settings.Movement.FreeLookKey".AsLocale("Free Look Key"))
            {
                Options = new[]
                {
                    "Settings.Movement.FreeLookKey.Hold".AsLocale("Hold").Resolve(),
                    "Settings.Movement.FreeLookKey.Toggle".AsLocale("Toggle").Resolve(),
                },
                Read = () => EngineSettings.FreeLookToggles ? 1 : 0,
                Write = index => EngineSettings.FreeLookToggles = index == 1,
                DetailText = "Settings.Movement.FreeLookKey.Hint".AsLocale("The mouse turns only your head, your body keeps facing the same way. Hold while the key is down, Toggle until you press it again"),
            });
        }
        Header(path, "Laser", "Settings.Movement.Section.Laser".AsLocale("Laser"));
        // read by every VR laser on cast, off = raw controller ray
        Slider(path, "lasersmooth", "Settings.Movement.LaserSmoothing".AsLocale("Laser Smoothing"), SettingsCatalog.LaserSmoothing,
            () => EngineSettings.LaserSmoothing, v => EngineSettings.LaserSmoothing = v,
            v => v <= 0.001f ? OffLabel.Resolve() : $"{v:0.00}").DetailText =
            "Settings.Movement.LaserSmoothing.Hint".AsLocale("Steadies the laser in VR, which then follows your hand a little later");
    }

    private static readonly StickRole[] StickRoleOrder =
        { StickRole.WalkAndStrafe, StickRole.WalkAndTurn, StickRole.TurnOnly, StickRole.WalkOnly };

    private void StickRow(string path, string key, LocaleText label, Input.Chirality side, LocaleText hint)
    {
        _entries.Add(path, new ListingChoice(key, label)
        {
            Options = new[]
            {
                "Settings.Movement.Stick.WalkAndStrafe".AsLocale("Walk and Strafe").Resolve(),
                "Settings.Movement.Stick.WalkAndTurn".AsLocale("Walk and Turn").Resolve(),
                "Settings.Movement.Stick.TurnOnly".AsLocale("Turn Only").Resolve(),
                "Settings.Movement.Stick.WalkOnly".AsLocale("Walk Only").Resolve(),
            },
            Read = () => Engine.Current?.InputInterface?.Actions is { } map
                ? Array.IndexOf(StickRoleOrder, map.ReadStickRole(side))
                : -1,
            Write = index =>
            {
                var map = Engine.Current?.InputInterface?.Actions;
                if (map == null || index < 0 || index >= StickRoleOrder.Length)
                    return;
                map.SetStickRole(side, StickRoleOrder[index]);
                PersistBindings();
                _entryView?.RefreshValues();
            },
            DetailText = hint,
        });
    }
}
