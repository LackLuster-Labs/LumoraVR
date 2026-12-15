// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// scrollbars retain their graphics but have no interactive mapping - xlinka
internal static class UnityWorldUiControls
{
    private const int PointerDown = 2, PointerUp = 3, PointerClick = 4;

    private static bool Mono(UnityDocument d) => d.ClassId == UnityWorldObjects.MonoBehaviourClass && !d.Stripped;

    public static bool IsInputField(UnityDocument d) => Mono(d) && d["m_TextComponent"] != null && d["m_Placeholder"] != null && d["m_CharacterLimit"] != null;

    public static bool IsScrollView(UnityDocument d) => Mono(d) && d["m_Content"] != null && d["m_Viewport"] != null && d["m_MovementType"] != null;

    public static bool IsScrollbar(UnityDocument d) => Mono(d) && d["m_HandleRect"] != null && d["m_NumberOfSteps"] != null && d["m_MaxValue"] == null;

    public static bool IsDropdown(UnityDocument d) => Mono(d) && d["m_Template"] != null && d["m_CaptionText"] != null && d["m_Options"] != null;

    public static bool IsEventTrigger(UnityDocument d) => Mono(d) && d["m_Delegates"] is UnitySeq;

    public static bool IsControl(UnityDocument d) => IsInputField(d) || IsScrollView(d) || IsScrollbar(d) || IsDropdown(d) || IsEventTrigger(d);

    // the objects a control names by id, found once every object stands
    public static IEnumerable<long> Links(UnityDocument d)
    {
        if (IsInputField(d))
        {
            yield return d["m_TextComponent"]?.Ref.FileId ?? 0;
            yield return d["m_Placeholder"]?.Ref.FileId ?? 0;
        }
        else if (IsScrollView(d))
        {
            yield return d["m_Content"]?.Ref.FileId ?? 0;
            yield return d["m_Viewport"]?.Ref.FileId ?? 0;
        }
        else if (IsDropdown(d))
        {
            foreach (long id in UnityWorldDropdowns.Links(d))
                yield return id;
        }
    }

    public static bool NeedsLinks(UnityDocument d) => IsInputField(d) || IsScrollView(d) || IsDropdown(d);

    public static bool Add(UnityWorldNode node, UnityDocument d, Slot slot, UnityWorldStats? stats, System.Func<UnityRef, Helio.UI.Sprite?> picture)
    {
        // a control with no canvas over it, a hidden proxy for the keyboard, has nothing to be shown on
        if (!node.InUi)
        {
            if (stats == null || !IsControl(d))
                return false;
            Count(stats, "UI controls outside a canvas");
            return true;
        }
        if (IsInputField(d))
        {
            var field = slot.GetComponent<Helio.UI.TextInput>() ?? slot.AttachComponent<Helio.UI.TextInput>();
            field.Text.Value = d["m_Text"]?.Text ?? string.Empty;
            field.ReadOnly.Value = (d["m_ReadOnly"]?.Int() ?? 0) != 0;
            field.Multiline.Value = (d["m_LineType"]?.Int() ?? 0) == 2;
            field.MaxLength.Value = System.Math.Max(0, d["m_CharacterLimit"]?.Int() ?? 0);
            field.Mask.Value = (d["m_ContentType"]?.Int() ?? 0) == 7;
            field.Interactable.Value = (d["m_Interactable"]?.Int(1) ?? 1) != 0;
            return true;
        }
        // the scroll itself goes on once its viewport stands, see Link
        if (IsScrollView(d))
            return true;
        if (IsEventTrigger(d))
        {
            bool presses = false;
            foreach (var entry in ((UnitySeq)d["m_Delegates"]!).Items)
            {
                int id = entry["eventID"]?.Int(-1) ?? -1;
                if (id is PointerDown or PointerUp or PointerClick)
                    presses = true;
                else if (stats != null)
                    Count(stats, "UI pointer events other than a press");
            }
            // a picture that takes a press needs something a press lands on
            if (presses && slot.GetComponent<Helio.UI.PointerElement>() == null)
                slot.AttachComponent<Helio.UI.Button>();
            return true;
        }
        if (IsDropdown(d))
        {
            if (!UnityWorldDropdowns.IsBare(d))
                UnityWorldDropdowns.Add(node, d, slot, picture);
            else if (stats != null)
                Count(stats, "UI dropdowns with nothing to show");
            return true;
        }
        if (stats != null && IsScrollbar(d))
        {
            Count(stats, "UI scrollbars");
            return true;
        }
        return false;
    }

    // the calls an event trigger makes on a press
    public static IEnumerable<UnityNode> PressCalls(UnityDocument d)
    {
        if (d["m_Delegates"] is not UnitySeq entries)
            yield break;
        foreach (var entry in entries.Items)
        {
            if ((entry["eventID"]?.Int(-1) ?? -1) is not (PointerDown or PointerUp or PointerClick))
                continue;
            if (entry["callback"]?["m_PersistentCalls"]?["m_Calls"] is UnitySeq calls)
                foreach (var call in calls.Items)
                    yield return call;
        }
    }

    public static IEnumerable<UnityNode> FieldCalls(UnityDocument d)
    {
        foreach (var key in new[] { "m_OnEndEdit", "m_OnDidEndEdit", "m_OnSubmit", "m_OnValueChanged", "m_OnValueChange" })
            if (d[key]?["m_PersistentCalls"]?["m_Calls"] is UnitySeq calls)
                foreach (var call in calls.Items)
                    yield return call;
    }

    public static void Link(UnityDocument d, Slot slot, System.Func<long, Slot?> slotOf, System.Func<long, UnityWorldNode?> nodeOf)
    {
        if (IsDropdown(d))
            UnityWorldDropdowns.Link(d, slot, nodeOf);
        if (IsInputField(d) && slot.GetComponent<Helio.UI.TextInput>() is { } field)
        {
            if (slotOf(d["m_TextComponent"]?.Ref.FileId ?? 0)?.GetComponent<Helio.UI.Text>() is { } shown)
                field.ContentDrive.DriveTarget(shown.Content);
            // ours shows the hint in the text itself while nothing is typed, the file's own hint object goes
            if (slotOf(d["m_Placeholder"]?.Ref.FileId ?? 0) is { } hint)
            {
                field.Placeholder.Value = hint.GetComponent<Helio.UI.Text>()?.Content.Value ?? string.Empty;
                hint.ActiveSelf.Value = false;
            }
        }
        // ours sits on the frame it scrolls in and moves its content, so it goes on the file's viewport, the scroll
        // view itself when there is none or the viewport already takes presses -xlinka
        if (IsScrollView(d) && slotOf(d["m_Content"]?.Ref.FileId ?? 0)?.GetComponent<Helio.UI.RectTransform>() is { } content)
        {
            var frame = slotOf(d["m_Viewport"]?.Ref.FileId ?? 0);
            if (frame?.GetComponent<Helio.UI.RectTransform>() == null || frame.GetComponent<Helio.UI.PointerElement>() is { } taken && taken is not Helio.UI.ScrollRect)
                frame = slot;
            var scroll = frame.GetComponent<Helio.UI.ScrollRect>() ?? frame.AttachComponent<Helio.UI.ScrollRect>();
            scroll.ScrollSensitivity.Value = new Lumora.Core.Math.float2((d["m_Horizontal"]?.Int(1) ?? 1) != 0 ? 1f : 0f, (d["m_Vertical"]?.Int(1) ?? 1) != 0 ? 1f : 0f);
            scroll.Content.Target = content;
        }
    }

    private static void Count(UnityWorldStats stats, string name) => stats.Inert[name] = stats.Inert.GetValueOrDefault(name) + 1;
}
