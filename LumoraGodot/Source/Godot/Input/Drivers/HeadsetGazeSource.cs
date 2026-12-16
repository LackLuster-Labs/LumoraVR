// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Input;

namespace Lumora.Source.Godot.Input.Drivers;

internal sealed class HeadsetGazeSource : IFaceSource
{
    public FaceSourceKind Kind => FaceSourceKind.Headset;
    public int Port => 0;

    public FaceSourceState State
    {
        get
        {
            if (!EngineSettings.HeadsetEyeTracking)
                return FaceSourceState.Off;
            var input = Engine.Current?.InputInterface;
            if (input?.HeadDevice?.OwnsEyes(this) == true)
                return FaceSourceState.Receiving;
            return input?.IsVRActive == true && OpenXREyeGaze.RuledOut ? FaceSourceState.Unavailable : FaceSourceState.Waiting;
        }
    }
}
