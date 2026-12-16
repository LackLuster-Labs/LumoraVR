// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

internal static class GrabPosesInspector
{
    private const string EditIt = "grab-poses-edit";

    // the panel builds the rows again when this changes
    public static string State(GrabPoses poses)
        => $"{poses.Poses.Count}/{poses.Groups.Count}/{Holdable(poses.Slot)}";

    public static void Build(UIBuilder ui, GrabPoses poses)
    {
        Scripting.ScriptGraphReadout.Watch(ui, poses);
        InspectorUI.FixedRow(ui.Root, "EditPoses", InspectorUI.RowHeight, out var edit, ui.Root);
        InspectorUI.RelayButton(edit, poses, EditIt, GrabPoseLocale.Edit, 0f);
        if (!Holdable(poses.Slot))
            Note(ui, GrabPoseLocale.NoGrab);
        if (poses.Poses.Count == 0)
        {
            Note(ui, GrabPoseLocale.None);
            return;
        }
        InspectorStats.AddRow(ui, GrabPoseLocale.Poses, LocaleText.Plain(poses.Poses.Count.ToString()));
        if (poses.Groups.Count > 0)
            InspectorStats.AddRow(ui, GrabPoseLocale.Groups, LocaleText.Plain(poses.Groups.Count.ToString()));
    }

    public static void Build(UIBuilder ui, GrabPoseGroup group)
    {
        if (group.Slot.GetComponent<GrabPoses>() == null)
        {
            Note(ui, GrabPoseLocale.NoPoses);
            return;
        }
        InspectorUI.FixedRow(ui.Root, "EditPoses", InspectorUI.RowHeight, out var edit, ui.Root);
        InspectorUI.RelayButton(edit, group, EditIt, GrabPoseLocale.Edit, 0f);
    }

    private static bool Holdable(Slot slot)
    {
        foreach (var component in slot.Components)
        {
            if (component is IGrabbable or ToolItem)
                return true;
        }
        return false;
    }

    private static void Note(UIBuilder ui, in LocaleText text)
    {
        InspectorUI.FixedRow(ui.Root, "Note", InspectorStats.RowHeight * 2f, out var row, ui.Root);
        row.PushStyle();
        row.FlexibleWidth(1f);
        var line = row.Text(in text, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(line.RectTransform!);
        line.WordWrap.Value = true;
        line.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        line.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        row.PopStyle();
    }

    public static void Act(GrabPoses poses, string argument)
    {
        if (argument == EditIt)
            GrabPoseEditor.Begin(poses);
    }

    public static void Act(GrabPoseGroup group, string argument)
    {
        if (argument == EditIt && group.Slot.GetComponent<GrabPoses>() is { } poses)
            GrabPoseEditor.Begin(poses)?.Select(group, 0);
    }
}
