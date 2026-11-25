// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Import;
using Lumora.Core.Input;
using Lumora.Core.Logging;
using System;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

[ComponentCategory("Assets/Import")]
[UserspaceOnly]
public class ClipboardImporter : Component
{
    private bool _warnedNoBridge;
    private SavedGraph? _copiedObject;
    private string? _copyToken;
    private float3 _copiedScale;
    private floatQ _copiedRotation;

    private static readonly LocaleText NotCopied = "Clipboard.NotCopied".AsLocale("Not copied");
    private static readonly LocaleText NotPasted = "Clipboard.NotPasted".AsLocale("Not pasted");

    // this machines, for the dashs paste button. same paste as ctrl+V, a copied object first -xlinka
    public static ClipboardImporter? Local { get; private set; }

    public override void OnAwake()
    {
        base.OnAwake();
        Local = this;
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(Local, this))
            Local = null;
        base.OnDestroy();
    }

    public void Paste() => HandleClipboardPaste();

    // a key or a button with nothing else to show for it, so a refusal gets said where it happened not only logged
    private static void Tell(World? world, LocaleText title, string? reason)
    {
        Logger.Log($"Clipboard: {title.Resolve()}: {reason}");
        ToolNotice.Say(world, title.Resolve(), reason ?? string.Empty);
    }

    private bool CanImport
    {
        get
        {
            if (!IsExecutionAllowed || Engine.Current?.WorldManager?.FocusedWorld is not { IsDestroyed: false } focused)
                return false;

            if (focused.State != World.WorldState.Running)
                return false;

            return true;
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (!CanImport || TextInput.Focused != null || DashWindowPanel.TakesKeys)
            return;

        var actions = Engine.Current?.InputInterface?.Actions;
        if (actions?.TextFocusHeld == true) return;
        if (actions?.Editing.Copy.Pressed == true) CopyObject();

        // focused text field takes the keyboard out of play first so ctrl+V in a name box never reaches the importer
        if (Engine.Current?.InputInterface?.Actions?.Editing.Paste.Pressed == true)
        {
            HandleClipboardPaste();
        }
    }

    private void HandleClipboardPaste()
    {
        if (PasteObject()) return;
        var bridge = ImportHandlers.Clipboard;
        if (bridge == null)
        {
            if (!_warnedNoBridge)
            {
                Logger.Warn("ClipboardImporter: no platform clipboard bridge registered; Ctrl+V paste is unavailable.");
                _warnedNoBridge = true;
            }
            return;
        }

        Logger.Debug("ClipboardImporter: routing Ctrl+V to platform clipboard");
        bridge.Paste();
    }

    private void CopyObject()
    {
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        var root = world?.LocalUser?.Root?.Slot;
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (root == null || clipboard == null) return;
        Slot? selected = null;
        foreach (var hand in OwnParts.Components<HandTool>(root))
        {
            if (hand.Side.Value != Chirality.Right) continue;
            if (hand.Grabber is { } grabber)
                foreach (var held in grabber.GrabbedObjects)
                    if (held is Component component) { selected = component.Slot; break; }
            selected ??= (hand.ActiveToolItem.Target as DevToolItem)?.SelectedSlot.Target;
        }
        if (selected == null || selected.IsDestroyed || selected == world!.RootSlot
            || selected.GetComponent<UserRoot>() != null || selected.GetComponent<ToolItem>() is { IsEquipped: true }
            || DuplicateBlock.Blocks(selected)) return;
        // a clipboard copy is a copy, an accounts seal keeps it to its owner
        if (Lumora.Core.Security.ItemSeals.RefusesHere(selected, Lumora.Core.Security.SealRule.SaveCopy)) return;
        if (PublishedWorldCopies.RefusesObject(selected, null, out var copyRefusal))
        {
            Tell(world, NotCopied, copyRefusal);
            return;
        }
        // pastes as the paster's own, so a file takes the rule a copy on disk would
        if (OwnParts.Component<Lumora.Core.Components.Files.CarriedFile>(selected) is { } file && !file.MayTake(out var fileRefusal))
        {
            Tell(world, NotCopied, fileRefusal);
            return;
        }
        try
        {
            // snapshot so moving or deleting the original cant change the copy. assets travel with it, local file
            // paths and private UI services never enter the clipboard
            var graph = selected.SaveObject(DependencyHandling.CollectAssets, saveNonPersistent: true);
            string token = "lumora-clipboard://object/" + Guid.NewGuid().ToString("N");
            clipboard.SetText(token);
            _copiedObject = graph;
            _copyToken = token;
            _copiedScale = selected.GlobalScale;
            _copiedRotation = selected.GlobalRotation;
        }
        catch (UnauthorizedAccessException refused) { Tell(world, NotCopied, refused.Message); }
        catch (Exception ex) { Logger.Warn($"Clipboard: object copy failed: {ex.Message}"); }
    }

    private bool PasteObject()
    {
        if (_copiedObject == null || _copyToken == null
            || Engine.Current?.InputInterface?.ClipboardText?.GetText() != _copyToken) return false;
        var world = Engine.Current?.WorldManager?.FocusedWorld;
        if (ImportDialog.SpawnRefusal(world) is { } refusal) { Tell(world, NotPasted, refusal); return true; }
        // this runs in userspace, the paste goes in on the focused worlds own update or its sync thread can be
        // holding it and the write gets refused -xlinka
        var into = world!;
        var copied = _copiedObject;
        var rotation = _copiedRotation;
        var scale = _copiedScale;
        into.RunSynchronously(() => PasteInto(into, copied, rotation, scale));
        return true;
    }

    private static void PasteInto(World into, SavedGraph copied, floatQ rotation, float3 scale)
    {
        if (into.IsDestroyed)
            return;
        Slot? slot = null;
        try
        {
            slot = into.AddSpawnSlot(into.RootSlot, "Pasted object");
            // a big paste loads over several frames with Slot.LoadObjectStaged, placed as soon as it has a place
            var pasted = slot;
            slot.LoadObjectStaged(copied.Root, null, placed =>
            {
                var head = into.LocalUser?.Root?.HeadSlot;
                placed.GlobalPosition = head != null ? head.GlobalPosition + head.Forward * -1.5f : float3.Zero;
                placed.GlobalRotation = rotation;
                placed.GlobalScale = scale;
            }, loaded =>
            {
                // not a cloud record, another accounts sealed things in it dont come in this way
                if (loaded != null)
                    Lumora.Core.Security.ItemSeals.DropForeignOnLoad(loaded);
                if (loaded != null && !loaded.IsDestroyed)
                    UndoManager.ForLocalUser(into)?.Record(SlotExistenceUndoBatch.Created(into, new[] { loaded }, UndoLocale.Duplicate));
                else if (!pasted.IsDestroyed)
                    pasted.Destroy();
            });
        }
        catch (Exception ex)
        {
            slot?.Destroy();
            Logger.Warn($"Clipboard: object paste failed: {ex.Message}");
        }
    }
}
