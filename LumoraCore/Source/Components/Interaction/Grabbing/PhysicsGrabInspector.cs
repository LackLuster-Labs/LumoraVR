// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Interaction;

internal static class PhysicsGrabInspector
{
    public static LocaleText Says(Grabbable item)
    {
        if (PhysicsGrab.Missing(item) is { } why)
            return why;
        float fall = item.World?.Physics.Gravity.Length ?? 0f;
        float mass = PhysicsGrab.BodyOf(item)!.Mass.Value;
        float most = item.GrabForce.Value / (fall > 0.01f ? fall : 9.81f);
        return mass <= most ? PhysicsGrabLocale.Lifts(Figure(most), Figure(mass)) : PhysicsGrabLocale.TooHeavy(Figure(most), Figure(mass));
    }

    // rebuilt when this changes
    public static string State(Grabbable item)
    {
        if (item.WhenGrabbed.Value != GrabMotion.UsePhysics)
            return "";
        var says = Says(item);
        return says.Key + (says.Args != null ? " " + string.Join(" ", says.Args) : "");
    }

    private static string Figure(float value) => BodyMass.Round(value).ToString("0.##");

    public static void Build(UIBuilder ui, Grabbable item)
    {
        Scripting.ScriptGraphReadout.Watch(ui, item);
        if (item.WhenGrabbed.Value != GrabMotion.UsePhysics)
            return;
        InspectorUI.FixedRow(ui.Root, "Note", InspectorStats.RowHeight * 2f, out var row, ui.Root);
        row.PushStyle();
        row.FlexibleWidth(1f);
        var line = row.Text(Says(item), InspectorUI.FontSize - 1f, PhysicsGrab.Missing(item) == null ? InspectorUI.MutedColor : InspectorUI.TextColor);
        InspectorUI.FillParent(line.RectTransform!);
        line.WordWrap.Value = true;
        line.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        line.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        row.PopStyle();
    }
}
