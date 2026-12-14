// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public enum VRPlatform
{
    None,
    DesktopOpenXR,
    MetaQuestStandalone,
    PicoStandalone,
    ViveFocusStandalone,
    SteamFrameStandalone,
}

public interface IVRDriver
{
    bool IsVRActive { get; }

    bool IsPlatformDashboardOpen => false;

    void UpdateVRDevices(VRController leftController, VRController rightController, HeadDevice headDevice);

    string VRSystemName { get; }

    // None when VR isn't active
    VRPlatform Platform { get; }

    // empty when unavailable
    string RuntimeName { get; }

    // interaction profile paths, empty when nothing is bound or the controller is idle
    string LeftInteractionProfile { get; }

    string RightInteractionProfile { get; }
}
