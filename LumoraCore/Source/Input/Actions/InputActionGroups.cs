// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Input.Actions;

public abstract class InputActionGroup
{
    public InputActionSet Set { get; }

    protected InputActionGroup(InputActionSet set)
    {
        Set = set;
    }

    // both hands share one set of names and hints
    private string Family => Set.Side == Chirality.None ? Set.Name : "Hand";

    private LocaleText Named(string name, LocaleText label)
        => label.IsKey ? label : $"Binds.{Family}.{name}".AsLocale(label.Fallback ?? name);

    protected T Hinted<T>(T action, string hint) where T : InputAction
    {
        if (hint.Length > 0)
            action.Hint = $"Binds.{Family}.{action.Name}.Hint".AsLocale(hint);
        return action;
    }

    protected DigitalAction Digital(string name, LocaleText label, string hint = "")
        => Hinted(Set.Add(new DigitalAction(name, Named(name, label))), hint);

    protected AnalogAction Analog(string name, LocaleText label, string hint = "")
        => Hinted(Set.Add(new AnalogAction(name, Named(name, label))), hint);

    protected Analog2DAction Analog2D(string name, LocaleText label, string hint = "")
        => Hinted(Set.Add(new Analog2DAction(name, Named(name, label))), hint);
}

public sealed class LocomotionActions : InputActionGroup
{
    public readonly Analog2DAction Move;
    public readonly AnalogAction Turn;
    public readonly Analog2DAction Look;
    public readonly AnalogAction Fly;
    public readonly DigitalAction Jump;
    public readonly DigitalAction Sprint;
    public readonly DigitalAction SprintToggle;
    public readonly DigitalAction Crouch;
    public readonly DigitalAction SlowWalk;
    public readonly DigitalAction ToggleMouseCapture;
    public readonly DigitalAction FreeLook;
    public readonly AnalogAction ScaleUser;
    public readonly Analog2DAction LeftStick;
    public readonly Analog2DAction RightStick;
    public readonly DigitalAction BlinkAim;
    public readonly DigitalAction BlinkBackstep;
    public readonly DigitalAction Respawn;

    public LocomotionActions(InputActionSet set) : base(set)
    {
        Move = Analog2D("Move", "Move", "Walk and strafe");
        Turn = Analog("Turn", "Turn", "Snap or smooth turn in a headset");
        Look = Analog2D("Look", "Look", "Turns and tilts the view, like the mouse does");
        Fly = Analog("Fly", "Fly Up / Down", "Up and down while flying");
        Jump = Digital("Jump", "Jump", "Jump off the ground");
        Sprint = Digital("Sprint", "Sprint", "Hold to run");
        SprintToggle = Digital("SprintToggle", "Sprint (Click)", "Runs until you stop or crouch");
        Crouch = Digital("Crouch", "Crouch", "Hold to crouch, tap to stay down");
        SlowWalk = Digital("SlowWalk", "Slow Walk", "Walk at a quarter of the pace, press again to stop");
        ToggleMouseCapture = Digital("ToggleMouseCapture", "Release Mouse", "Frees the cursor from looking around");
        FreeLook = Digital("FreeLook", "Free Look", "Hold to look around without turning your body");
        ScaleUser = Analog("ScaleUser", "Resize Self", "Grow or shrink yourself");

        LeftStick = Analog2D("LeftStick", "Left Stick (raw)", "The whole stick, used for aiming gestures");
        RightStick = Analog2D("RightStick", "Right Stick (raw)", "The whole stick, used for aiming gestures");

        BlinkAim = Digital("BlinkAim", "Blink Aim", "Hold to aim the blink arc");
        BlinkBackstep = Digital("BlinkBackstep", "Blink Backstep", "A short hop backwards");
        Respawn = Digital("Respawn", "Respawn", "A fresh body at a spawn point");

        // pad sticks wear and rest off centre. the driver's floor takes the worst, this is Look's own ring past it
        // radial so a diagonal keeps its angle
        Look.Deadzone = 0.05f;
    }
}

public sealed class InteractionActions : InputActionGroup
{
    public Chirality Side => Set.Side;

    public readonly DigitalAction Primary;
    public readonly DigitalAction Grab;
    public readonly DigitalAction Secondary;
    public readonly DigitalAction Select;
    public readonly DigitalAction ContextMenu;
    public readonly DigitalAction HoldFreeze;
    public readonly DigitalAction HoldModifier;
    public readonly AnalogAction HoldScroll;
    public readonly Analog2DAction HoldLook;
    public readonly Analog2DAction HoldAxis;
    public readonly Analog2DAction Pointer;
    public readonly DigitalAction TouchScroll;
    public readonly DigitalAction DesktopLeftClick;
    public readonly DigitalAction DesktopRightClick;
    public readonly Analog2DAction DesktopScroll;
    public readonly Analog2DAction Stick;
    public readonly DigitalAction NextTool;
    public readonly DigitalAction PreviousTool;
    public readonly AnalogAction Strength;

    // 0 to 1, how far the use press goes in. with nothing bound its the press itself
    public float PressStrength => Strength.Bindings.Count > 0 ? Strength.Value : Primary.Held ? 1f : 0f;

    public InteractionActions(InputActionSet set) : base(set)
    {
        Primary = Digital("Primary", "Use / Click", "Presses buttons and uses what you hold");
        Grab = Digital("Grab", "Grab", "Picks up what you touch or point at");
        Secondary = Digital("Secondary", "Tool Secondary", "The second thing the tool in your hand can do");
        Select = Digital("Select", "Select with Gizmo", "Selects what the Dev Tool points at, or lets it go");
        ContextMenu = Digital("ContextMenu", "Context Menu", "The round menu for your tool and what you hold");
        HoldFreeze = Digital("HoldFreeze", "Manipulate Held", "Hold to turn what you carry instead of looking around");
        HoldModifier = Digital("HoldModifier", "Scale Modifier", "Held while you push or pull, it resizes instead");
        HoldScroll = Analog("HoldScroll", "Held Distance", "Pushes what you carry further or pulls it nearer");
        HoldLook = Analog2D("HoldLook", "Held Rotation", "Turns what you carry");
        HoldAxis = Analog2D("HoldAxis", "Held Axis", "Up and down for distance, sideways to twist");
        Pointer = Analog2D("Pointer", "Pointer Scroll", "Scrolls whatever the laser points at");
        TouchScroll = Digital("TouchScroll", "Touchpad Scroll", "Slide a finger on the touchpad to scroll");
        DesktopLeftClick = Digital("DesktopLeftClick", "Desktop Tab • Left Click", "A left click on your computer screen in VR");
        DesktopRightClick = Digital("DesktopRightClick", "Desktop Tab • Right Click", "A right click on your computer screen in VR");
        DesktopScroll = Analog2D("DesktopScroll", "Desktop Tab • Scroll", "Scrolls your computer screen in VR");
        Stick = Analog2D("Stick", "Menu Flick", "Push towards an item of the round menu, let go to take it");
        NextTool = Digital("NextTool", "Next Tool", "Takes out the next of the number key tools");
        PreviousTool = Digital("PreviousTool", "Previous Tool", "Takes out the number key tool before it");
        Strength = Analog("Strength", "Use Strength", "How far the trigger is pulled, for brushes and the laser");

        // distance/rotation share wheel and stick on purpose, the modifier picks the meaning, a radial cut is wrong here
        HoldAxis.PerAxisDeadzone = true;
        HoldAxis.Deadzone = 0.15f;
        Pointer.PerAxisDeadzone = true;
        Pointer.Deadzone = 0.20f;
        DesktopScroll.PerAxisDeadzone = true;
        DesktopScroll.Deadzone = Pointer.Deadzone;
        HoldLook.ClampToUnit = false;
    }
}

// menu input consumes only used controls so unused sticks retain locomotion - xlinka
public sealed class MenuActions : InputActionGroup
{
    public readonly DigitalAction ToggleDashboard;
    public readonly DigitalAction OpenChat;
    public readonly DigitalAction Click;
    public readonly DigitalAction Back;
    public readonly Analog2DAction Point;
    public readonly Analog2DAction Scroll;
    public readonly DigitalAction NextWorld;
    public readonly DigitalAction PreviousWorld;
    public readonly DigitalAction LeaveWorld;

    public MenuActions(InputActionSet set) : base(set)
    {
        ToggleDashboard = Digital("ToggleDashboard", "Dashboard", "Opens or closes the dashboard");
        OpenChat = Digital("OpenChat", "Open Chat", "Type into the world's chat");
        NextWorld = Digital("NextWorld", "Next World", "Go to your next open world");
        PreviousWorld = Digital("PreviousWorld", "Previous World", "Go to the open world before this one");
        LeaveWorld = Digital("LeaveWorld", "Leave World", "Leaves the world and takes you home");

        // pad-only dash controls, cursor, click, back, scroll. mouse and keyboard already have all four
        Click = Digital("Click", "Dash Click", "Clicks what the dash cursor is on");
        Back = Digital("Back", "Back", "Backs out of a screen, then closes the dash");
        Point = Analog2D("Point", "Dash Cursor", "Moves the cursor over the dash");
        Scroll = Analog2D("Scroll", "Dash Scroll", "Scrolls the dash under the cursor");
        Point.Deadzone = 0.05f;
        Scroll.Deadzone = 0.15f;
    }
}

public sealed class CameraActions : InputActionGroup
{
    public readonly DigitalAction ThirdPerson;
    public readonly DigitalAction FreeCam;
    public readonly Analog2DAction FlyMove;
    public readonly AnalogAction FlyVertical;
    public readonly DigitalAction FlyFast;
    public readonly AnalogAction OrbitZoom;
    public readonly DigitalAction TakePhoto;
    public readonly DigitalAction TimedPhoto;
    public readonly DigitalAction Focus;
    public readonly DigitalAction Unfocus;
    public readonly DigitalAction FocusPanel;
    public readonly DigitalAction Drag;
    public readonly DigitalAction Orbit;
    public readonly AnalogAction Zoom;
    public readonly DigitalAction ZoomView;
    public readonly AnalogAction ZoomAmount;

    public CameraActions(InputActionSet set) : base(set)
    {
        ThirdPerson = Digital("ThirdPerson", "Third Person", "See yourself from behind");
        FreeCam = Digital("FreeCam", "Free Camera", "A camera that flies off on its own");
        FlyMove = Analog2D("FlyMove", "Camera Move", "Moves the free camera");
        FlyVertical = Analog("FlyVertical", "Camera Up / Down", "Moves the free camera up and down");
        FlyFast = Digital("FlyFast", "Camera Boost", "Hold for a faster free camera");
        OrbitZoom = Analog("OrbitZoom", "Orbit Zoom", "How far behind you the third person camera is");
        TakePhoto = Digital("TakePhoto", "Photo", "Hold to frame a photo, let go to take it");
        TimedPhoto = Digital("TimedPhoto", "Timed Photo", "Hold to frame a photo, let go to start the timer");
        Focus = Digital("Focus", "Focus", "Flies the free camera to what you point at");
        Unfocus = Digital("Unfocus", "Unfocus", "Lets go of what the camera is framing");
        FocusPanel = Digital("FocusPanel", "Focus Panel", "Squares the view on the panel you point at");
        Drag = Digital("Drag", "Camera Drag", "Hold to look with the free camera or pan a panel");
        Orbit = Digital("Orbit", "Camera Orbit", "Hold to swing round what the camera is on");
        Zoom = Analog("Zoom", "Camera Zoom", "Nearer to or further from what the camera is on");
        ZoomView = Digital("ZoomView", "Zoom View", "Hold to look closer");
        ZoomAmount = Analog("ZoomAmount", "Zoom Amount", "Closer or wider while you are zoomed in");
    }
}

public sealed class EditingActions : InputActionGroup
{
    public readonly DigitalAction Paste;
    public readonly DigitalAction Copy;
    public readonly DigitalAction Undo;
    public readonly DigitalAction Redo;
    public readonly DigitalAction DeleteHeld;
    public readonly DigitalAction Inspect;
    public readonly DigitalAction DuplicateHeld;

    public EditingActions(InputActionSet set) : base(set)
    {
        Paste = Digital("Paste", "Paste", "Puts what is on the clipboard into the world");
        Copy = Digital("Copy", "Copy", "Copies the held or selected object");
        Undo = Digital("Undo", "Undo", "Takes back your last edit");
        Redo = Digital("Redo", "Redo", "Brings back the edit you undid");
        DeleteHeld = Digital("DeleteHeld", "Delete Held", "Deletes what your hand is carrying");
        Inspect = Digital("Inspect", "Open Inspector", "Shows everything about what is selected");
        DuplicateHeld = Digital("DuplicateHeld", "Duplicate Held", "Makes a second one of what your hand is carrying");
    }
}

public sealed class VoiceActions : InputActionGroup
{
    public readonly DigitalAction Talk;
    public readonly DigitalAction ToggleMute;

    public VoiceActions(InputActionSet set) : base(set)
    {
        Talk = Digital("Talk", "Push to Talk", "Hold to talk when the microphone is on push to talk");
        ToggleMute = Digital("ToggleMute", "Mute Microphone", "Turns your microphone off and on");
    }
}

public sealed class ToolActions : InputActionGroup
{
    public readonly DigitalAction Glue;
    public readonly DigitalAction PutAway;
    public readonly DigitalAction DevTool;
    public readonly DigitalAction NodeGraph;
    public readonly DigitalAction Material;
    public readonly DigitalAction Shape;
    public readonly DigitalAction Light;
    public readonly DigitalAction Microphone;
    public readonly DigitalAction MeshCollider;
    public readonly DigitalAction Meter;

    // stock number key order, 0 first. HandTool's tool table is indexed the same
    public IReadOnlyList<DigitalAction> ByKey { get; }

    public ToolActions(InputActionSet set) : base(set)
    {
        Glue = Digital("Glue", "Glue Tool", "Takes out the tool that sticks objects together");
        PutAway = Digital("PutAway", "Put Tool Away", "Empties your hand again");
        DevTool = Digital("DevTool", "Dev Tool", "Takes out the tool for selecting and moving objects");
        NodeGraph = Digital("NodeGraph", "Node Graph Tool", "Takes out the tool for building Loom graphs");
        Material = Digital("Material", "Material Tool", "Takes out the tool for picking and applying materials");
        Shape = Digital("Shape", "Shape Tool", "Takes out the tool for making basic shapes");
        Light = Digital("Light", "Light Tool", "Takes out the tool for placing lights");
        Microphone = Digital("Microphone", "Microphone Tool", "Takes out the tool that records your voice into a clip");
        MeshCollider = Digital("MeshCollider", "Mesh Collider Tool", "Takes out the tool that gives meshes a collider");
        Meter = Digital("Meter", "Meter Tool", "Takes out the tool for measuring");
        ByKey = new[] { Glue, PutAway, DevTool, NodeGraph, Material, Shape, Light, Microphone, MeshCollider, Meter };
    }
}
