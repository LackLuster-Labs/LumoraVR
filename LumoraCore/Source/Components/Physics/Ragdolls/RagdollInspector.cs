// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

internal static class RagdollInspector
{
    private const string MakeIt = "ragdoll-make";
    private const string SwitchIt = "ragdoll-switch";
    private const string RemoveIt = "ragdoll-remove";

    // the panel builds the rows again when this changes
    public static string State(HumanoidRig rig)
    {
        var doll = RagdollBuilder.Of(rig.Slot);
        if (doll == null)
            return RagdollBuilder.Refusal(rig)?.Fallback ?? "none";
        return (doll.Limp.Value ? "limp " : "up ") + doll.Parts.Count;
    }

    public static void Build(UIBuilder ui, HumanoidRig rig)
    {
        Scripting.ScriptGraphReadout.Watch(ui, rig);
        var doll = RagdollBuilder.Of(rig.Slot);
        if (doll == null)
        {
            if (RagdollBuilder.Refusal(rig) is { } why)
            {
                Note(ui, why);
                return;
            }
            InspectorUI.FixedRow(ui.Root, "MakeRagdoll", InspectorUI.RowHeight, out var make, ui.Root);
            InspectorLook.Button(make, rig, MakeIt, RagdollLocale.Make, 0f, "body", size: WindowLook.ButtonSize);
            Note(ui, RagdollLocale.MakeHint);
            return;
        }
        float sum = 0f;
        foreach (var part in doll.Parts)
            sum += part?.Mass.Value ?? 0f;
        InspectorStats.AddRow(ui, RagdollLocale.Title, RagdollLocale.Parts(doll.Parts.Count, sum.ToString("0.##")));
        InspectorUI.FixedRow(ui.Root, "Ragdoll", InspectorUI.RowHeight, out var row, ui.Root);
        InspectorUI.Columns(row, "Buttons");
        InspectorLook.Button(row, rig, SwitchIt, doll.Limp.Value ? RagdollLocale.GetUp : RagdollLocale.Fall, 0f, "pose", size: WindowLook.ButtonSize);
        InspectorLook.Button(row, rig, RemoveIt, RagdollLocale.Remove, 0f, "trash", InspectorLook.Tone.Danger, WindowLook.ButtonSize);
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

    public static void Act(HumanoidRig rig, string argument)
    {
        var doll = RagdollBuilder.Of(rig.Slot);
        if (argument == MakeIt)
            RagdollActions.Make(rig);
        else if (argument == SwitchIt && doll != null)
            RagdollActions.Switch(doll);
        else if (argument == RemoveIt && doll != null)
            RagdollActions.Remove(doll);
    }
}
