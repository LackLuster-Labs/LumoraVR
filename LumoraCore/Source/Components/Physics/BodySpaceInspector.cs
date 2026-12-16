// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class BodySpaceLocale
{
    public static LocaleText Goes(string space, string parent)
        => "Inspector.Physics.Space.Goes".AsLocale("Goes with “{0}” while its physics runs. Moving “{1}” doesn't move it.", space, parent);
    public static LocaleText Waits(string space, string parent)
        => "Inspector.Physics.Space.Waits".AsLocale("Goes with “{1}” for now, its physics isn't running. Once it does it goes with “{0}”.", space, parent);
    public static LocaleText Loop(string space)
        => "Inspector.Physics.Space.Loop".AsLocale("“{0}” is part of this object or goes with it, so it can't be its SimulationSpace. It goes with its parent instead.", space);
    public static LocaleText Nothing(string space)
        => "Inspector.Physics.Space.Nothing".AsLocale("SpacePosition, SpaceRotation and SpaceScale are all off, so nothing of it goes with “{0}”.", space);
}

internal static class BodySpaceInspector
{
    private static LocaleText? Says(RigidBody body)
    {
        if (body.SimulationSpace.Target is not { IsDestroyed: false } space)
            return null;
        string name = Name(space), parent = Name(body.Slot.Parent);
        if (BodySpace.Refused(body) != null)
            return BodySpaceLocale.Loop(name);
        if (!body.SpacePosition.Value && !body.SpaceRotation.Value && !body.SpaceScale.Value)
            return BodySpaceLocale.Nothing(name);
        return body.SpaceNow.Target != null ? BodySpaceLocale.Goes(name, parent) : BodySpaceLocale.Waits(name, parent);
    }

    private static string Name(Slot? slot) => slot?.SlotName.Value ?? "";

    public static string State(RigidBody body)
        => Says(body) is { } says ? says.Key + " " + string.Join(" ", says.Args ?? System.Array.Empty<object>()) : "";

    public static void Build(UIBuilder ui, RigidBody body)
    {
        Scripting.ScriptGraphReadout.Watch(ui, body);
        if (Says(body) is not { } says)
            return;
        InspectorUI.FixedRow(ui.Root, "Note", InspectorStats.RowHeight * 2f, out var row, ui.Root);
        row.PushStyle();
        row.FlexibleWidth(1f);
        var line = row.Text(in says, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(line.RectTransform!);
        line.WordWrap.Value = true;
        line.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        line.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        row.PopStyle();
    }
}
