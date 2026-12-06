// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.InteropServices;
using Lumora.Core.Components;
using Lumora.Core.Input;

namespace Lumora.Core;

internal static class LocalUserReport
{
    private static readonly string Runtime = RuntimeInformation.FrameworkDescription;

    public static void Write(User user, InputInterface? input)
    {
        if (user.EngineVersion.Value != EngineVersion.VersionString)
            user.EngineVersion.Value = EngineVersion.VersionString;
        if (user.RuntimeVersion.Value != Runtime)
            user.RuntimeVersion.Value = Runtime;

        // VR is always first person
        var mode = input?.IsVRActive == true
            ? DesktopViewMode.FirstPerson
            : DesktopHeadDrive.ResolveMode(user.Root?.Slot?.GetComponent<UserInputState>());
        if (user.ViewMode.Value != mode)
            user.ViewMode.Value = mode;

        var hand = EngineSettings.PrimaryHand;
        if (user.PrimaryHand.Value != hand)
            user.PrimaryHand.Value = hand;

        bool live = Photos.LiveStatus.IsLive;
        if (user.IsLive.Value != live)
            user.IsLive.Value = live;

        var capture = Photos.CaptureWatch.State;
        if (user.Capture.Value != capture)
            user.Capture.Value = capture;
    }

    public static void WriteDashState(User user, InputInterface? input)
    {
        bool dash = input?.IsDashboardOpen ?? false;
        if (user.DashOpen.Value != dash)
            user.DashOpen.Value = dash;
        bool platformDash = input?.IsPlatformDashboardOpen ?? false;
        if (user.PlatformDashOpen.Value != platformDash)
            user.PlatformDashOpen.Value = platformDash;
    }
}
