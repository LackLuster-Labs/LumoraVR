// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Source.Godot.Input.Drivers;

internal sealed class OpenXRDashboardState
{
    private bool _hadFocus;
    public bool IsOpen { get; private set; }

    // OpenXR only says focus went, not whose menu took it. presence filters out the headset coming off where its
    // supported - xlinka
    public void Update(OpenXRInterface.SessionState state, bool? userPresent)
    {
        if (userPresent == false || state is not (OpenXRInterface.SessionState.Visible or OpenXRInterface.SessionState.Focused))
        {
            Reset();
            return;
        }
        if (state == OpenXRInterface.SessionState.Focused)
            _hadFocus = true;
        IsOpen = _hadFocus && state == OpenXRInterface.SessionState.Visible;
    }

    public void Reset()
    {
        _hadFocus = false;
        IsOpen = false;
    }
}
