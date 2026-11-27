// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class LodGroupStats
{
    public static void AddLiveLevelRow(UIBuilder ui, LodGroup group)
    {
        var first = Describe(group);
        var text = InspectorStats.AddRow(ui, RenderingLocale.LodViewer, LocaleText.Plain(LocaleManager.ResolveEnglish(in first)));
        if (text?.Slot == null)
            return;

        var readout = text.Slot.AttachComponent<LodGroupLevelReadout>();
        readout.Persistent = false;
        readout.Group.Target = group;
        readout.Label.Target = text;
        readout.Shown.DriveTarget(text.Content);
    }

    internal static LocaleText Describe(LodGroup group)
    {
        var head = group?.World?.LocalUser?.Root;
        if (group == null || head == null)
            return RenderingLocale.LodNoViewer;

        int level = group.LevelAt(head.HeadPosition);
        string distance = (head.HeadPosition - group.Slot.GlobalPosition).Length.ToString("0.0");
        return level < 0
            ? RenderingLocale.LodCulled(distance)
            : RenderingLocale.LodAtLevel(level, distance);
    }
}
