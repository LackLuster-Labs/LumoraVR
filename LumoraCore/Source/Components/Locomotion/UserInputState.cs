// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class UserInputState : Component
{
    // desktop locomotion raises this when active, tools or freecam set it false to free the cursor for UI
    public bool MouseCaptureRequested { get; private set; }

    public void SetMouseCaptureRequested(bool value)
    {
        MouseCaptureRequested = value;
    }

    // F6 free-cam, character stays locked while the camera flies
    public bool FreeCamActive { get; private set; }

    public void SetFreeCamActive(bool value)
    {
        FreeCamActive = value;
    }

    // camera controller's flag only, other view holds go through SetViewHeld
    public bool MouseLookSuppressed { get; private set; }

    public void SetMouseLookSuppressed(bool value)
    {
        MouseLookSuppressed = value;
    }

    // true while a third-person orbit or free-cam renders. first-person overrides (head hiding) read this so the
    // avatar is whole from outside
    public bool ExternalCameraActive { get; private set; }

    public void SetExternalCameraActive(bool value)
    {
        ExternalCameraActive = value;
    }

    private readonly object _suppressionLock = new();
    private readonly HashSet<object> _suppressionRequests = new();

    public bool DesktopInputSuppressed
    {
        get
        {
            lock (_suppressionLock)
                return _suppressionRequests.Count > 0;
        }
    }

    public string DescribeHolds()
    {
        var parts = new List<string>();
        if (FreeCamActive)
            parts.Add("free camera");
        lock (_suppressionLock)
        {
            foreach (var requester in _suppressionRequests)
            {
                parts.Add(requester switch
                {
                    UI.ContextMenuSystem menu => $"context menu ({(menu.IsDestroyed ? "destroyed" : menu.IsShown ? "up" : "not up")})",
                    Component component => $"{component.GetType().Name} on '{component.Slot?.SlotName.Value}'{(component.IsDestroyed ? " (destroyed)" : "")}",
                    _ => requester.GetType().Name,
                });
            }
        }
        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }

    public void SetDesktopInputSuppressed(object requester, bool value)
    {
        if (requester == null)
            return;

        lock (_suppressionLock)
        {
            if (value)
                _suppressionRequests.Add(requester);
            else
                _suppressionRequests.Remove(requester);
        }
    }

    private readonly object _movementLock = new();
    private readonly HashSet<object> _movementRequests = new();

    public bool MovementSuppressed
    {
        get
        {
            lock (_movementLock)
                return _movementRequests.Count > 0;
        }
    }

    public object? MovementSuppressedBy
    {
        get
        {
            lock (_movementLock)
            {
                foreach (var requester in _movementRequests)
                    return requester;
                return null;
            }
        }
    }

    public bool IsMovementSuppressedBy<T>() where T : Component
    {
        lock (_movementLock)
        {
            foreach (var requester in _movementRequests)
            {
                if (requester is T holder && !holder.IsDestroyed)
                    return true;
            }
            return false;
        }
    }

    public void SetMovementSuppressed(object requester, bool value)
    {
        if (requester == null)
            return;

        lock (_movementLock)
        {
            if (value)
                _movementRequests.Add(requester);
            else
                _movementRequests.Remove(requester);
        }
    }

    public void CopyMovementHolders(List<object> into)
    {
        lock (_movementLock)
            into.AddRange(_movementRequests);
    }

    private readonly object _viewLock = new();
    private readonly HashSet<object> _viewRequests = new();

    public bool ViewHeld
    {
        get
        {
            lock (_viewLock)
                return _viewRequests.Count > 0;
        }
    }

    public void SetViewHeld(object requester, bool value)
    {
        if (requester == null)
            return;

        lock (_viewLock)
        {
            if (value)
                _viewRequests.Add(requester);
            else
                _viewRequests.Remove(requester);
        }
    }

    // the body keeps its heading and the view still looks round, pose mode holds a posed body where it was put -xlinka
    private readonly object _turnLock = new();
    private readonly HashSet<object> _turnRequests = new();

    public bool TurnHeld
    {
        get
        {
            lock (_turnLock)
                return _turnRequests.Count > 0;
        }
    }

    public void SetTurnHeld(object requester, bool value)
    {
        if (requester == null)
            return;

        lock (_turnLock)
        {
            if (value)
                _turnRequests.Add(requester);
            else
                _turnRequests.Remove(requester);
        }
    }

    // multi-requester like the suppression set. a hand tool raises it while carrying on its laser, the wheel pushes
    // the load
    // the third-person orbit leaves the wheel alone while it's up so reeling a load in doesn't also zoom -xlinka
    private readonly object _wheelCaptureLock = new();
    private readonly HashSet<object> _wheelCaptureRequests = new();

    public bool ScrollWheelCaptured
    {
        get
        {
            lock (_wheelCaptureLock)
                return _wheelCaptureRequests.Count > 0;
        }
    }

    public void SetScrollWheelCaptured(object requester, bool value)
    {
        if (requester == null)
            return;

        lock (_wheelCaptureLock)
        {
            if (value)
                _wheelCaptureRequests.Add(requester);
            else
                _wheelCaptureRequests.Remove(requester);
        }
    }

    // VR version of the wheel capture, stick click is the scale modifier during a laser carry and jump is on the same
    // click
    // raised by the carrying hand tool in VR only, jump reads rest while its up so starting a scale doesnt hop the user -xlinka
    private readonly object _stickPressCaptureLock = new();
    private readonly HashSet<object> _stickPressCaptureRequests = new();

    public bool StickPressCaptured
    {
        get
        {
            lock (_stickPressCaptureLock)
                return _stickPressCaptureRequests.Count > 0;
        }
    }

    public void SetStickPressCaptured(object requester, bool value)
    {
        if (requester == null)
            return;

        lock (_stickPressCaptureLock)
        {
            if (value)
                _stickPressCaptureRequests.Add(requester);
            else
                _stickPressCaptureRequests.Remove(requester);
        }
    }

    // capture holder owns the primary trigger, not the lasers. body calibration confirms on both triggers with beams
    // sideways, so hand tools press nothing in the world, except through a context menu open on that hand -xlinka
    private readonly object _triggerCaptureLock = new();
    private readonly HashSet<object> _triggerCaptureRequests = new();
    // every hand reads this every frame, the set only changes when something grabs or lets go of the trigger, so the
    // count is kept under the lock and read without it
    private volatile int _triggerCaptureCount;

    public bool TriggerCaptured => _triggerCaptureCount > 0;

    public void SetTriggerCaptured(object requester, bool value)
    {
        if (requester == null)
            return;

        lock (_triggerCaptureLock)
        {
            if (value)
                _triggerCaptureRequests.Add(requester);
            else
                _triggerCaptureRequests.Remove(requester);
            _triggerCaptureCount = _triggerCaptureRequests.Count;
        }
    }

    public override void OnDestroy()
    {
        lock (_suppressionLock)
            _suppressionRequests.Clear();
        lock (_viewLock)
            _viewRequests.Clear();
        lock (_movementLock)
            _movementRequests.Clear();
        lock (_turnLock)
            _turnRequests.Clear();
        lock (_wheelCaptureLock)
            _wheelCaptureRequests.Clear();
        lock (_stickPressCaptureLock)
            _stickPressCaptureRequests.Clear();
        lock (_triggerCaptureLock)
        {
            _triggerCaptureRequests.Clear();
            _triggerCaptureCount = 0;
        }

        MouseCaptureRequested = false;
        FreeCamActive = false;
        MouseLookSuppressed = false;
        ExternalCameraActive = false;

        base.OnDestroy();
    }

    // for code that has no Slot

    public static UserInputState ForFocusedLocalUser
    {
        get
        {
            var root = Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root;
            return (root?.Slot?.GetComponent<UserInputState>()) ?? null!;
        }
    }

    public static bool FocusedMouseCaptureRequested => ForFocusedLocalUser?.MouseCaptureRequested ?? false;
    public static bool FocusedFreeCamActive => ForFocusedLocalUser?.FreeCamActive ?? false;
    public static bool FocusedMouseLookSuppressed => ForFocusedLocalUser?.MouseLookSuppressed ?? false;
    public static bool FocusedDesktopInputSuppressed => ForFocusedLocalUser?.DesktopInputSuppressed ?? false;
    public static bool FocusedViewHeld => ForFocusedLocalUser?.ViewHeld ?? false;
    public static bool FocusedExternalCameraActive => ForFocusedLocalUser?.ExternalCameraActive ?? false;
    public static bool FocusedScrollWheelCaptured => ForFocusedLocalUser?.ScrollWheelCaptured ?? false;
    public static bool FocusedStickPressCaptured => ForFocusedLocalUser?.StickPressCaptured ?? false;
}
