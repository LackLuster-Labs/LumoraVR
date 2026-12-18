// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("UI/Context Menu")]
public class ContextMenuEntry : Component
{
    public readonly Sync<string> Label;
    // slice colour, used exactly as set. white = none, then the ring picks a steady one from the label
    public readonly Sync<colorHDR> Tint;
    public readonly AssetRef<TextureAsset> Icon;
    public readonly Sync<bool> Interactable;
    public readonly Sync<bool> CloseOnPress;
    // press opens a ring of the entries on this slot's children, or every one under it with Deep
    public readonly SyncRef<Slot> Opens;
    public readonly Sync<bool> Deep;
    // the ring adds its own Back to the branch this opens. it already leaves it off when an entry in there goes back
    // up, this is for a back the ring cant spot, a graph doing it say -xlinka
    public readonly Sync<bool> ShowBack;
    // colour of the words and of our own icons. white = auto, dark or light to read on the slice
    public readonly Sync<colorHDR> TextTint;

    public ContextMenuEntry()
    {
        Label = new Sync<string>(this, "Entry");
        Tint = new Sync<colorHDR>(this, colorHDR.White);
        Icon = new AssetRef<TextureAsset>(this);
        Interactable = new Sync<bool>(this, true);
        CloseOnPress = new Sync<bool>(this, false);
        Opens = new SyncRef<Slot>(this);
        Deep = new Sync<bool>(this, false);
        ShowBack = new Sync<bool>(this, true);
        TextTint = new Sync<colorHDR>(this, colorHDR.White);
    }

    // the ring calls Refresh on the item while its open
    public virtual ContextMenuItem ToMenuItem()
    {
        var item = new ContextMenuItem { SafeMarkup = true, Personal = true, Group = ContextMenuGroup.Self };
        Show(item);
        item.Refresh = Show;
        item.KeepsOpen = !CloseOnPress.Value || Opens.Target != null;
        item.OnButton = Press;
        return item;
    }

    private bool Show(ContextMenuItem item)
    {
        if (IsDestroyed)
            return false;
        var paint = ContextMenuPaint.Chosen(Tint.Value);
        var ink = ContextMenuPaint.Chosen(TextTint.Value);
        bool enabled = Interactable.Value;
        var icon = Icon.Target;
        var target = Opens.Target;
        bool opens = target != null;
        string label = Sanitize(Label.Value);
        if (label.Length == 0)
            label = Unlabelled(target);
        bool changed = item.Label != label || item.IsEnabled != enabled || !ReferenceEquals(item.IconAsset, icon)
            || item.Paint != paint || item.Ink != ink || item.OpensPage != opens || !ReferenceEquals(item.OpensKey, target);
        item.Label = label;
        item.OpensPage = opens;
        item.OpensKey = target;
        item.Paint = paint;
        item.Ink = ink;
        item.IsEnabled = enabled;
        item.IconAsset = icon;
        return changed;
    }

    // no label, so an entry that opens a parent page says Back and anything else shows its slot name
    private string Unlabelled(Slot? opens)
    {
        if (opens != null && !opens.IsDestroyed && Slot.IsDescendantOf(opens))
            return ContextMenuText.Cached(ContextMenuText.Back);
        string name = Plain(Slot.Name.Value).Trim();
        return name is "Slot" or "Entry" or "Button" ? string.Empty : name;
    }

    // order is receivers on this slot, then listening graphs, then the press, same as a panel button
    // one the world spawned presses as a world control, anything its author didnt put on it runs as the presser -xlinka
    private void Press(ContextMenuSystem menu, Button button, UIInteractionContext context)
    {
        if (IsDestroyed || !Enabled.Value || !Interactable.Value)
            return;
        var slot = Slot;
        var world = World;
        var presser = context.Actor ?? world?.LocalUser;
        using (world?.DataModelPermissions?.EnterGivenControlUse(this, presser) ?? default)
        {
            foreach (var component in slot.GetComponents<Component>())
            {
                if (component is not IButtonPressReceiver receiver || component.IsDestroyed || !component.Enabled.Value)
                    continue;
                try
                {
                    using (Interaction.PressEvent.SameMaker(this, component) ? default : Lumora.Warden.PermissionEngine.PauseControlUse())
                        receiver.OnButtonPressed(button, in context);
                }
                catch (Exception ex)
                {
                    Logging.Logger.Error($"ContextMenuEntry: a press receiver threw: {ex.Message}");
                }
            }
            if (world is { ScriptsIfAny: { } scripts } && !slot.IsDestroyed
                && world.DataModelPermissions?.AllowsDomain(presser, DataModelPermissionDomain.Touch) != false)
            {
                using (Lumora.Warden.PermissionEngine.PauseControlUse())
                    scripts.Groups.Pressed(slot, presser, context.WorldPoint);
            }
            if (!IsDestroyed && !slot.IsDestroyed)
                new Interaction.PressEvent(this, context.Actor, context.WorldPoint).Send(slot);
        }
        if (Branch() is { } page)
            menu.OpenBranch(page);
    }

    public ContextMenuPage? Branch()
    {
        var root = Opens.Target;
        if (root == null || root.IsDestroyed)
            return null;
        var page = new ContextMenuPage(Plain(Label.Value)) { Key = root, ShowsBack = ShowBack.Value };
        var found = new List<ContextMenuEntry>();
        if (Deep.Value)
            Collect(root, found);
        else
        {
            foreach (var child in root.Children)
            {
                foreach (var component in child.Components)
                {
                    if (component is ContextMenuEntry entry && entry.Enabled.Value)
                    {
                        found.Add(entry);
                        break;
                    }
                }
            }
        }
        var local = World?.LocalUser;
        foreach (var entry in found)
        {
            if (entry.Slot.ActiveUserRoot is { } owner && !ReferenceEquals(owner.ActiveUser, local))
                continue;
            page.AddItem(entry.ToMenuItem());
        }
        return page.Items.Count > 0 ? page : null;
    }

    private static void Collect(Slot slot, List<ContextMenuEntry> into)
    {
        foreach (var component in slot.Components)
        {
            if (component is ContextMenuEntry entry && entry.Enabled.Value)
                into.Add(entry);
        }
        foreach (var child in slot.Children)
            Collect(child, into);
    }

    private static readonly HashSet<string> KeptTags = new(StringComparer.OrdinalIgnoreCase) { "color", "alpha", "b", "i", "u", "s" };

    // world text keeps only colour and emphasis tags on the ring, no sizes, images or tags reaching past the label
    // a dotted palette colour name keeps its last part
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var result = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            int close = c == '<' ? text.IndexOf('>', i + 1) : -1;
            if (close < 0)
            {
                result.Append(c);
                i++;
                continue;
            }
            string inner = text.Substring(i + 1, close - i - 1).Trim();
            bool ending = inner.StartsWith('/');
            string body = ending ? inner[1..].Trim() : inner;
            int equals = body.IndexOf('=');
            string name = (equals >= 0 ? body[..equals] : body).Trim();
            if (name.Length > 0 && IsWord(name))
            {
                if (KeptTags.Contains(name))
                {
                    if (ending || equals < 0)
                        result.Append('<').Append(ending ? "/" : "").Append(name.ToLowerInvariant()).Append('>');
                    else
                    {
                        string value = body[(equals + 1)..].Trim().Trim('"', '\'');
                        if (!value.StartsWith('#') && value.LastIndexOf('.') is int dot and >= 0)
                            value = value[(dot + 1)..];
                        result.Append('<').Append(name.ToLowerInvariant()).Append('=').Append(value).Append('>');
                    }
                }
                i = close + 1;
                continue;
            }
            result.Append(c);
            i++;
        }
        return result.ToString();
    }

    // all tags stripped, for a ring title
    public static string Plain(string? text)
    {
        string kept = Sanitize(text);
        var result = new StringBuilder(kept.Length);
        bool inTag = false;
        foreach (char c in kept)
        {
            if (c == '<')
                inTag = true;
            else if (c == '>' && inTag)
                inTag = false;
            else if (!inTag)
                result.Append(c);
        }
        return result.ToString();
    }

    private static bool IsWord(string name)
    {
        foreach (char c in name)
        {
            if (!char.IsLetter(c))
                return false;
        }
        return true;
    }
}
