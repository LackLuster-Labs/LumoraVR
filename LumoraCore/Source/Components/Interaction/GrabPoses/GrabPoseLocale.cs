// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

internal static class GrabPoseLocale
{
    public static readonly LocaleText Title = "GrabPose.Title".AsLocale("Hand poses");

    public static readonly LocaleText Edit = "GrabPose.Edit".AsLocale("Edit hand poses");
    public static readonly LocaleText None = "GrabPose.None".AsLocale("No hand poses yet. Edit puts a hand on the item for you to shape.");
    public static readonly LocaleText Poses = "GrabPose.Poses".AsLocale("Hand poses");
    public static readonly LocaleText Groups = "GrabPose.Groups".AsLocale("Finger groups");
    public static readonly LocaleText NoGrab = "GrabPose.NoGrab".AsLocale("Nothing here can be grabbed. Add a Grabbable next to this first.");
    public static readonly LocaleText NoPoses = "GrabPose.NoPoses".AsLocale("This belongs on an item with hand poses. Add Grab Poses next to it first.");

    public static readonly LocaleText Sealed = "GrabPose.Sealed".AsLocale("This item is protected, its hand poses can't be changed.");
    public static readonly LocaleText Refused = "GrabPose.Refused".AsLocale("Your role here doesn't let you change this item.");

    public static readonly LocaleText Hands = "GrabPose.Section.Hands".AsLocale("Hands");
    public static readonly LocaleText Sliding = "GrabPose.Section.Sliding".AsLocale("Sliding");
    public static readonly LocaleText TriggerAndGroups = "GrabPose.Section.Groups".AsLocale("Trigger and groups");
    public static readonly LocaleText Speed = "GrabPose.Section.Speed".AsLocale("Speed");
    public static readonly LocaleText OnlyLeft = "GrabPose.OnlyLeft".AsLocale("Left hand only");
    public static readonly LocaleText OnlyRight = "GrabPose.OnlyRight".AsLocale("Right hand only");
    public static LocaleText MirroredBy(string way) => "GrabPose.MirroredBy".AsLocale("Mirrored: {0}").WithArgs(way);
    public static readonly LocaleText NoGroups = "GrabPose.NoGroups".AsLocale("None");
    public static readonly LocaleText MirrorNote = "GrabPose.Note.Mirror".AsLocale("The left hand takes the item like the right one in a mirror. Point at a choice to see it on the ghost hand.");
    public static readonly LocaleText SlideNote = "GrabPose.Note.Slide".AsLocale("For poles and rails: the hand takes hold anywhere along the item instead of one spot.");
    public static readonly LocaleText SlideNeedsHand = "GrabPose.Note.SlideNeedsHand".AsLocale("Only a pose that places the hand can slide. Switch Hand on above.");
    public static readonly LocaleText GroupNote = "GrabPose.Note.Group".AsLocale("Moves a finger or two while the item is held. A trigger finger goes with the trigger of the hand that holds it.");

    public static readonly LocaleText Working = "GrabPose.Row.Working".AsLocale("Working on");
    public static readonly LocaleText Pose = "GrabPose.Row.Pose".AsLocale("Pose");
    public static readonly LocaleText Step = "GrabPose.Row.Step".AsLocale("Step");
    public static readonly LocaleText For = "GrabPose.Row.For".AsLocale("Made for");
    public static readonly LocaleText Showing = "GrabPose.Row.Showing".AsLocale("Showing");
    public static readonly LocaleText Mirrored = "GrabPose.Row.Mirrored".AsLocale("Mirrored");
    public static readonly LocaleText Moves = "GrabPose.Row.Moves".AsLocale("Poses the");
    public static readonly LocaleText Slides = "GrabPose.Row.Slides".AsLocale("Slides");
    public static readonly LocaleText Turns = "GrabPose.Row.Turns".AsLocale("Turns round");
    public static readonly LocaleText When = "GrabPose.Row.When".AsLocale("Slides when");
    public static readonly LocaleText Make = "GrabPose.Row.Make".AsLocale("Add a");
    public static readonly LocaleText Follows = "GrabPose.Row.Follows".AsLocale("Follows");
    public static readonly LocaleText Closes = "GrabPose.Row.Closes".AsLocale("Closes");

    public static readonly LocaleText Hold = "GrabPose.Hold".AsLocale("Holding it");
    public static LocaleText Group(int number) => "GrabPose.Group".AsLocale("Group {0}").WithArgs(number);
    public static readonly LocaleText AddGroup = "GrabPose.AddGroup".AsLocale("New group");
    public static readonly LocaleText First = "GrabPose.First".AsLocale("Add a hand");
    public static readonly LocaleText Another = "GrabPose.Another".AsLocale("Add another pose");
    public static readonly LocaleText TriggerFinger = "GrabPose.TriggerFinger".AsLocale("Trigger finger");
    public static readonly LocaleText Nothing = "GrabPose.Follow.Nothing".AsLocale("Nothing");
    public static readonly LocaleText Trigger = "GrabPose.Follow.Trigger".AsLocale("Trigger");
    public static readonly LocaleText Grip = "GrabPose.Follow.Grip".AsLocale("Grip");
    public static readonly LocaleText New = "GrabPose.New".AsLocale("New");
    public static readonly LocaleText Delete = "GrabPose.Delete".AsLocale("Delete");
    public static readonly LocaleText Play = "GrabPose.Play".AsLocale("Play");
    public static readonly LocaleText Both = "GrabPose.Both".AsLocale("Both hands");
    public static readonly LocaleText Left = "GrabPose.Left".AsLocale("Left hand");
    public static readonly LocaleText Right = "GrabPose.Right".AsLocale("Right hand");
    public static readonly LocaleText AcrossLeftRight = "GrabPose.Across.LeftRight".AsLocale("Left to right");
    public static readonly LocaleText AcrossUpDown = "GrabPose.Across.UpDown".AsLocale("Top to bottom");
    public static readonly LocaleText AcrossFrontBack = "GrabPose.Across.FrontBack".AsLocale("Front to back");
    public static readonly LocaleText Close = "GrabPose.Close".AsLocale("Close fingers");
    public static readonly LocaleText Open = "GrabPose.Open".AsLocale("Open hand");
    public static readonly LocaleText CopyMine = "GrabPose.CopyMine".AsLocale("Copy my hand");
    public static readonly LocaleText Hand = "GrabPose.Hand".AsLocale("Hand");
    public static readonly LocaleText Thumb = "GrabPose.Thumb".AsLocale("Thumb");
    public static readonly LocaleText Index = "GrabPose.Index".AsLocale("Index");
    public static readonly LocaleText Middle = "GrabPose.Middle".AsLocale("Middle");
    public static readonly LocaleText Ring = "GrabPose.Ring".AsLocale("Ring");
    public static readonly LocaleText Little = "GrabPose.Little".AsLocale("Little");
    public static readonly LocaleText No = "GrabPose.No".AsLocale("No");
    public static readonly LocaleText SlideUp = "GrabPose.Slide.Up".AsLocale("Up and down");
    public static readonly LocaleText SlideSide = "GrabPose.Slide.Side".AsLocale("Side to side");
    public static readonly LocaleText SlideDeep = "GrabPose.Slide.Deep".AsLocale("Back and forth");
    public static readonly LocaleText TurnHalf = "GrabPose.Turn.Half".AsLocale("Half way");
    public static readonly LocaleText TurnFull = "GrabPose.Turn.Full".AsLocale("All the way");
    public static readonly LocaleText WhenAlways = "GrabPose.When.Always".AsLocale("While held");
    public static readonly LocaleText WhenLight = "GrabPose.When.Light".AsLocale("Held lightly");
    public static readonly LocaleText WhenGrabbed = "GrabPose.When.Grabbed".AsLocale("Only on grab");
    public static readonly LocaleText SpeedNow = "GrabPose.Speed.Now".AsLocale("At once");
    public static readonly LocaleText SpeedQuick = "GrabPose.Speed.Quick".AsLocale("Quickly");
    public static readonly LocaleText SpeedSlow = "GrabPose.Speed.Slow".AsLocale("Slowly");
    public static readonly LocaleText Undo = "GrabPose.Undo".AsLocale("Undo");
    public static readonly LocaleText Done = "GrabPose.Done".AsLocale("Done");

    public static readonly LocaleText HintEmpty = "GrabPose.Hint.Empty".AsLocale("Nobody has shown hands how to hold this yet. Add a hand, put it on the item and close its fingers.");
    public static readonly LocaleText HintHeadset = "GrabPose.Hint.Headset".AsLocale("Grab the hand to move it. Pull a ball and that finger follows. Grab the item itself to try it.");
    public static LocaleText HintScreen(string key) => "GrabPose.Hint.Screen".AsLocale("Grab the hand to move it and hold {0} to turn it. Pull a ball and that finger follows. Grab the item itself to try it.").WithArgs(key);
    public static readonly LocaleText HintGroup = "GrabPose.Hint.Group".AsLocale("Pose each step. Blend on the group goes from the first at 0 to the last at 1, set it by hand or let Loom drive it.");
    public static readonly LocaleText HintTrigger = "GrabPose.Hint.Trigger".AsLocale("Step 1 is the finger at rest, the last step the trigger pulled all the way. Pose both, Play shows them in turn.");
    public static readonly LocaleText HintGrip = "GrabPose.Hint.Grip".AsLocale("Step 1 is just holding on, the last step the hardest squeeze. Pose both, Play shows them in turn.");
    public static LocaleText Touching(int touching, int of) => "GrabPose.Touching".AsLocale("{0} of {1} fingers touch the item.").WithArgs(touching, of);
    public static readonly LocaleText NothingNear = "GrabPose.NothingNear".AsLocale("The fingers reach nothing. Move the hand closer and press again.");
    public static LocaleText PutLeft(int seconds) => "GrabPose.Put.Left".AsLocale("Hold your left hand on the item the way you want it: {0}").WithArgs(seconds);
    public static LocaleText PutRight(int seconds) => "GrabPose.Put.Right".AsLocale("Hold your right hand on the item the way you want it: {0}").WithArgs(seconds);
    public static readonly LocaleText Copied = "GrabPose.Copied".AsLocale("That is your hand. Pull a ball to change a finger.");
    public static readonly LocaleText NotTracked = "GrabPose.NotTracked".AsLocale("Your hand isn't tracked right now.");
    public static readonly LocaleText NeedsHeadset = "GrabPose.NeedsHeadset".AsLocale("Copying your own hand needs a headset.");

    public static readonly LocaleText StepMove = "GrabPose.Undo.Move".AsLocale("Move hand pose");
    public static readonly LocaleText StepFinger = "GrabPose.Undo.Finger".AsLocale("Bend finger");
    public static readonly LocaleText StepClose = "GrabPose.Undo.Close".AsLocale("Close fingers");
    public static readonly LocaleText StepOpen = "GrabPose.Undo.Open".AsLocale("Open hand");
    public static readonly LocaleText StepCopy = "GrabPose.Undo.Copy".AsLocale("Copy my hand");
    public static readonly LocaleText StepChange = "GrabPose.Undo.Change".AsLocale("Change hand pose");
    public static readonly LocaleText StepNew = "GrabPose.Undo.New".AsLocale("New hand pose");
    public static readonly LocaleText StepDelete = "GrabPose.Undo.Delete".AsLocale("Delete hand pose");
    public static readonly LocaleText StepFollow = "GrabPose.Undo.Follow".AsLocale("Change what a group follows");
    public static readonly LocaleText StepGroup = "GrabPose.Undo.Group".AsLocale("New finger group");
    public static readonly LocaleText StepNoGroup = "GrabPose.Undo.NoGroup".AsLocale("Delete finger group");
}
