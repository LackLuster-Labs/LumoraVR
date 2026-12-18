// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class FaceWords
{
    public static string NameOf(FaceSourceKind kind) => kind switch
    {
        FaceSourceKind.Babble => "Babble",
        FaceSourceKind.SteamLink => "Steam Link",
        FaceSourceKind.VrcFaceTracking => "VRCFaceTracking",
        FaceSourceKind.Pimax => "Pimax Dream Air",
        FaceSourceKind.Vive => "VIVE",
        FaceSourceKind.VirtualDesktop => "Virtual Desktop",
        _ => "Settings.Devices.Face.YourHeadset".AsLocale("your headset").Resolve(),
    };

    // a source can be coming in and still feed nothing, another one got there first
    public static string Receiving(IFaceSource source, int port)
    {
        var input = Engine.Current?.InputInterface;
        bool eyes = input?.HeadDevice?.OwnsEyes(source) == true;
        bool mouth = input?.MouthDevice?.OwnsMouth(source) == true;
        string what = (eyes && mouth ? "Settings.Devices.Face.Both".AsLocale("eyes and mouth")
            : eyes ? "Settings.Devices.Face.Eyes".AsLocale("eyes")
            : mouth ? "Settings.Devices.Face.Mouth".AsLocale("mouth")
            : "Settings.Devices.Face.Spare".AsLocale("not used, another tracker is ahead of it")).Resolve();
        return (port > 0
            ? "Settings.Devices.Face.Receiving".AsLocale("Receiving on port {0}: {1}", port, what)
            : "Settings.Devices.Face.ReceivingPlain".AsLocale("Coming in: {0}", what)).Resolve();
    }
}
