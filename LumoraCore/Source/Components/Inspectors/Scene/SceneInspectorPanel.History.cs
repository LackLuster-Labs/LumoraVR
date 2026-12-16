// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
using System;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the authority records history from the synced view, so picks from scripts, the
// dev tool and other users are all in it
// a press moves the index together with the view so the two stay in step - xlinka
public partial class SceneInspectorPanel
{
    private const string HistoryBack = "history:back";
    private const string HistoryForward = "history:forward";
    private const float HistoryButton = 32f;
    private const int HistoryKept = 100;
    private const float HistoryDim = 0.3f;

    private void BuildHistoryButtons(UIBuilder ui)
    {
        AddHistoryButton(ui, HistoryBack, "back", InspectorLocale.HistoryBack);
        AddHistoryButton(ui, HistoryForward, "forward", InspectorLocale.HistoryForward);
    }

    private void AddHistoryButton(UIBuilder ui, string action, string icon, in LocaleText hint)
    {
        ui.PushStyle().BackgroundColor(color.Transparent);
        var button = InspectorUI.RelayButton(ui, this, action, "", HistoryButton);
        ui.PopStyle();
        SetChipColors(button, color.Transparent);
        AddIcon(button.Slot, icon, ToolIconSize, InspectorUI.MutedColor.WithAlpha(HistoryDim));
        AddHint(button.Slot, in hint);
        _tools.Add(button);
    }

    private void StyleHistoryButton(Button button, int step)
    {
        bool open = ActiveTab.Target is { IsDestroyed: false } tab && HistoryStep(tab, step, null) >= 0;
        if (button.Interactable.Value != open)
            button.Interactable.Value = open;
        if (button.Slot.FindChild("Icon", recursive: false)?.GetComponent<Image>() is { } icon)
            SetColor(icon.Tint, open ? InspectorUI.TextColor : InspectorUI.MutedColor.WithAlpha(HistoryDim));
    }

    // authority only, call after every update of the synced view
    private void KeepHistory()
    {
        if (ActiveTab.Target is not { IsDestroyed: false } tab || Root.Target is not { IsDestroyed: false } root)
            return;
        ulong rootId = root.ReferenceID.RawValue;
        ulong slotId = (Selected.Target is { IsDestroyed: false } selected ? selected : root).ReferenceID.RawValue;
        int count = System.Math.Min(tab.HistoryRoots.Count, tab.HistorySlots.Count);
        int at = tab.HistoryAt.Value;
        if (at >= 0 && at < count)
        {
            bool sameSlot = tab.HistorySlots[at] == slotId;
            if (sameSlot && tab.HistoryRoots[at] == rootId)
                return;
            // the shown slot was deleted and the view fell back. overwrite this entry so the forward history survives
            if (HistorySlot(tab.HistorySlots[at], null) == null)
            {
                tab.HistoryRoots[at] = rootId;
                tab.HistorySlots[at] = slotId;
                return;
            }
            // stepping the root up several times is one history entry, not one per press
            if (sameSlot && at > 0 && at == count - 1 && tab.HistorySlots[at - 1] == slotId)
            {
                tab.HistoryRoots[at] = rootId;
                return;
            }
        }
        else
        {
            at = count - 1;
        }
        while (tab.HistorySlots.Count > at + 1)
            tab.HistorySlots.RemoveAt(tab.HistorySlots.Count - 1);
        while (tab.HistoryRoots.Count > at + 1)
            tab.HistoryRoots.RemoveAt(tab.HistoryRoots.Count - 1);
        tab.HistoryRoots.Add(rootId);
        tab.HistorySlots.Add(slotId);
        while (tab.HistorySlots.Count > HistoryKept)
        {
            tab.HistoryRoots.RemoveAt(0);
            tab.HistorySlots.RemoveAt(0);
        }
        tab.HistoryAt.Value = tab.HistorySlots.Count - 1;
    }

    private void StepHistory(int step, User? actor)
    {
        if (ActiveTab.Target is not { IsDestroyed: false } tab)
            return;
        int to = HistoryStep(tab, step, actor);
        if (to < 0 || HistorySlot(tab.HistorySlots[to], actor) is not { } slot)
            return;
        var root = HistoryRoot(tab.HistoryRoots[to], slot, actor);
        tab.HistoryRoots[to] = root.ReferenceID.RawValue;
        tab.HistoryAt.Value = to;
        SetRef(Root, root);
        SetRef(Selected, slot);
        RunApplyChangesSafe();
    }

    // next history index in that direction that still exists and differs from the current view, -1 for none
    private int HistoryStep(InspectorTab tab, int step, User? actor)
    {
        int count = System.Math.Min(tab.HistoryRoots.Count, tab.HistorySlots.Count);
        for (int i = tab.HistoryAt.Value + step; i >= 0 && i < count; i += step)
        {
            var slot = HistorySlot(tab.HistorySlots[i], actor);
            if (slot == null)
                continue;
            if (ReferenceEquals(slot, Selected.Target) && ReferenceEquals(HistoryRoot(tab.HistoryRoots[i], slot, actor), Root.Target))
                continue;
            return i;
        }
        return -1;
    }

    private Slot? HistorySlot(ulong id, User? actor)
        => World?.ReferenceController?.GetObjectOrNull(new RefID(id)) is Slot slot && Stays(slot) && (actor == null || Looks(slot, actor))
            ? slot : null;

    // the stored root while it still contains the slot, else the slots own object root
    private Slot HistoryRoot(ulong id, Slot slot, User? actor)
    {
        if (HistorySlot(id, actor) is { } root && (ReferenceEquals(root, slot) || slot.IsDescendantOf(root)))
            return root;
        return ObjectRootOf(slot) is { } held && Stays(held) && (actor == null || Looks(held, actor)) ? held : slot;
    }

    private static void CopyHistory(InspectorTab from, InspectorTab to)
    {
        CopyExpansion(from.HistoryRoots, to.HistoryRoots);
        CopyExpansion(from.HistorySlots, to.HistorySlots);
        SetValue(to.HistoryAt, from.HistoryAt.Value);
    }
}
