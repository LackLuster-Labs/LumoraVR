// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// bind LocaleText on shared inspector rows resolve it into a string and everyone gets the builders bloody language - xlinka
public static class InspectorLocale
{
    public static readonly LocaleText Title = "Inspector.Title".AsLocale("Inspector");
    public static readonly LocaleText TitleDetail = "Inspector.Title.Detail".AsLocale("look at and change things");

    public static readonly LocaleText AddChild = "Inspector.Action.AddChild".AsLocale("+ Child");
    public static readonly LocaleText AddParent = "Inspector.Action.AddParent".AsLocale("+ Parent");
    public static readonly LocaleText Duplicate = "Inspector.Action.Duplicate".AsLocale("Duplicate");
    public static readonly LocaleText Focus = "Inspector.Action.Focus".AsLocale("Focus");
    public static readonly LocaleText DestroyKeepAssets = "Inspector.Action.DestroyKeepAssets".AsLocale("Destroy Keep Assets");
    public static readonly LocaleText Destroy = "Inspector.Action.Destroy".AsLocale("Destroy");
    public static readonly LocaleText Up = "Inspector.Action.Up".AsLocale("↑ Up");
    public static readonly LocaleText ObjectRoot = "Inspector.Action.ObjectRoot".AsLocale("↑ Object");
    public static readonly LocaleText Attach = "Inspector.Action.Attach".AsLocale("Attach Component...");

    public static LocaleText Root(string name) => "Inspector.Root".AsLocale("Root: {0}", name);
    public static readonly LocaleText RootNone = "Inspector.Root.None".AsLocale("Root: <none>");
    public static readonly LocaleText NothingSelected = "Inspector.Selected.Nothing".AsLocale("<i>nothing selected</i>");
    public static LocaleText InObject(string name) => "Inspector.Selected.InObject".AsLocale("in {0}", name);
    public static LocaleText Deleted(string name) => "Inspector.Selected.Deleted".AsLocale("{0} was deleted", name);
    public static readonly LocaleText TabGone = "Inspector.Tab.Gone".AsLocale("<i>gone</i>");

    public static readonly LocaleText HistoryBack = "Inspector.History.Back".AsLocale("Back");
    public static readonly LocaleText HistoryForward = "Inspector.History.Forward".AsLocale("Forward");
    public static readonly LocaleText PinToMe = "Inspector.Tool.Pin".AsLocale("Pin to me");
    public static readonly LocaleText HideFromCameras = "Inspector.Tool.HideFromCameras".AsLocale("Hide from cameras");
    public static readonly LocaleText FrameColour = "Inspector.Tool.FrameColour".AsLocale("Frame colour");
    public static readonly LocaleText LineToSelection = "Inspector.Tool.Compass".AsLocale("Line to selection");
    public static readonly LocaleText LockInPlace = "Inspector.Tool.Lock".AsLocale("Lock in place");
    // a panel on your own things shown to everyone here, view only - xlinka
    public static readonly LocaleText ShowToOthers = "Inspector.Tool.ShowOthers".AsLocale("Show to others");
    public static readonly LocaleText ShownToOthers = "Inspector.Share.Showing".AsLocale("Shown to everyone here, view only");
    public static LocaleText ShownToYou(string owner) => "Inspector.Share.Shown".AsLocale("{0} shows you this, view only", owner);

    public static readonly LocaleText JumpRoot = "Inspector.Jump.Root".AsLocale("Root");
    public static readonly LocaleText JumpPlayer = "Inspector.Jump.Player".AsLocale("Player");
    public static readonly LocaleText JumpChest = "Inspector.Jump.Chest".AsLocale("Chest");
    public static readonly LocaleText JumpHead = "Inspector.Jump.Head".AsLocale("Head");
    public static readonly LocaleText JumpLeftHand = "Inspector.Jump.LeftHand".AsLocale("L Hand");
    public static readonly LocaleText JumpRightHand = "Inspector.Jump.RightHand".AsLocale("R Hand");

    public static readonly LocaleText Reset = "Inspector.Slot.Reset".AsLocale("Reset:");
    public static readonly LocaleText ResetPosition = "Inspector.Slot.ResetPosition".AsLocale("Position");
    public static readonly LocaleText ResetRotation = "Inspector.Slot.ResetRotation".AsLocale("Rotation");
    public static readonly LocaleText ResetScale = "Inspector.Slot.ResetScale".AsLocale("Scale");
    public static readonly LocaleText ResetAll = "Inspector.Slot.ResetAll".AsLocale("Reset All");
    public static readonly LocaleText CreatePivot = "Inspector.Slot.CreatePivot".AsLocale("Create Pivot At Center");
    public static readonly LocaleText JumpTo = "Inspector.Slot.GoThere".AsLocale("Go there");
    public static readonly LocaleText BringTo = "Inspector.Slot.BringHere".AsLocale("Bring here");
    public static readonly LocaleText ParentUnder = "Inspector.Slot.ParentUnder".AsLocale("Parent under:");
    public static readonly LocaleText ParentUser = "Inspector.Slot.ParentUser".AsLocale("Local User Space");
    public static readonly LocaleText ParentRoot = "Inspector.Slot.ParentRoot".AsLocale("World Root");
    public static readonly LocaleText Components = "Inspector.Slot.Components".AsLocale("Components:");
    public static readonly LocaleText ExpandAll = "Inspector.Slot.ExpandAll".AsLocale("Expand All");
    public static readonly LocaleText CollapseAll = "Inspector.Slot.CollapseAll".AsLocale("Collapse All");

    public static LocaleText ConfirmDestroy(string name) => "Inspector.Confirm.Destroy".AsLocale("Destroy {0}?", name);
    public static LocaleText ConfirmDestroyKeepAssets(string name) => "Inspector.Confirm.DestroyKeepAssets".AsLocale("Destroy {0}, keep assets?", name);
    public static readonly LocaleText UnnamedSlot = "Inspector.Confirm.UnnamedSlot".AsLocale("slot");
    public static readonly LocaleText UnknownComponent = "Inspector.Confirm.UnknownComponent".AsLocale("component");

    public static readonly LocaleText UndoParentUser = "Undo.Step.ParentUnderUser".AsLocale("Parent Under Local User Space");
    public static readonly LocaleText UndoParentRoot = "Undo.Step.ParentUnderRoot".AsLocale("Parent Under World Root");

    public static readonly LocaleText SectionGizmo = "Inspector.Section.Gizmo".AsLocale("Giz");
    public static readonly LocaleText SectionDuplicate = "Inspector.Section.Duplicate".AsLocale("Dup");
    public static readonly LocaleText ComponentStays = "Inspector.Section.Stays".AsLocale("Stays");
    public static readonly LocaleText OwnMenuStays = "Inspector.Section.OwnMenuStays".AsLocale("This user's own context menu. It stays, their ring and every Destroy question open on it");

    public static readonly LocaleText SwapType = "Inspector.Member.SwapType".AsLocale("Swap Type...");
    public static readonly LocaleText ResetDefault = "Inspector.Member.ResetDefault".AsLocale("Reset Default");
    public static readonly LocaleText BreakDrive = "Inspector.Member.BreakDrive".AsLocale("Break Drive");
    public static readonly LocaleText BreakLink = "Inspector.Member.BreakLink".AsLocale("Break Link");
    public static readonly LocaleText MenuCancel = "Inspector.Member.Cancel".AsLocale("Cancel");
    public static readonly LocaleText Normalize = "Inspector.Member.Normalise".AsLocale("Normalise");
    public static readonly LocaleText SetAllAverage = "Inspector.Member.SetAllAverage".AsLocale("Set All Avg");
    public static LocaleText SetAllTo(string axis) => "Inspector.Member.SetAllTo".AsLocale("All = {0}", axis);
    public static readonly LocaleText MemberFallback = "Inspector.Member.Fallback".AsLocale("Member");

    public static readonly LocaleText ListAdd = "Inspector.List.Add".AsLocale("Add");
    public static readonly LocaleText ListCurve = "Inspector.List.Curve".AsLocale("Curve");
    public static LocaleText ListShow(int count) => "Inspector.List.Show".AsLocale("{0, plural, one {show # item} other {show # items}}", count);
    public static LocaleText ListMore(int count) => "Inspector.List.More".AsLocale("{0} more...", count);
    public static readonly LocaleText ListHostConfigured = "Inspector.List.HostConfigured".AsLocale("host-configured - edit in Session");
}
