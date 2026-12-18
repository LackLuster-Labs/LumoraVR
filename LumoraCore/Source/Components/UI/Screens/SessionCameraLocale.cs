// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public static class SessionCameraLocale
{
    public static readonly LocaleText ThirdPerson = "Session.Settings.ThirdPersonCamera".AsLocale("Third person camera");
    public static readonly LocaleText ThirdPersonHint =
        "Session.Settings.ThirdPersonCamera.Hint".AsLocale("People on a desktop can see themselves from behind. Off puts everyone back in their own eyes");
    public static readonly LocaleText FreeCamera = "Session.Settings.FreeCamera".AsLocale("Free camera");
    public static readonly LocaleText FreeCameraHint =
        "Session.Settings.FreeCamera.Hint".AsLocale("People on a desktop can fly a camera away from their body, others see it with their name. Off puts everyone back in their own eyes");
}
