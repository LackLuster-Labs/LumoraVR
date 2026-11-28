// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components;

// Generated rows are rebuilt and never saved. PanelShell fields own persistent shell styling.
public partial class SceneInspectorPanel
{
    private bool _fromSave;

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        _fromSave = true;
    }

    // opened runs once the panel exists, returns null while the favourite's first fetch is pending
    // a caller that can't wait gets the built-in
    private static SceneInspectorPanel? Fill(Slot panelSlot, Slot rootTarget, Action<SceneInspectorPanel>? opened, bool wait = true)
    {
        var world = panelSlot.World;
        if (!FavouriteSpawn.Wanted(world, FavouriteKind.Inspector))
            return Opened(BuiltIn(panelSlot, rootTarget), opened);

        switch (FavouriteTrees.Peek(FavouriteKind.Inspector, out var tree, out var problem))
        {
            case FavouriteTrees.State.Kept:
                return Opened(FromFavourite(ref panelSlot, tree!, rootTarget) ?? BuiltIn(panelSlot, rootTarget), opened);
            case FavouriteTrees.State.Fetching when wait:
                FavouriteTrees.WhenFetched(FavouriteKind.Inspector, fetched => world.RunSynchronously(() =>
                {
                    if (panelSlot.IsDestroyed)
                        return;
                    if (rootTarget.IsDestroyed)
                    {
                        panelSlot.Destroy();
                        return;
                    }
                    var slot = panelSlot;
                    var panel = fetched?.Tree is { } kept ? FromFavourite(ref slot, kept, rootTarget) : null;
                    if (panel == null && fetched?.Problem != null)
                        Tell(slot, fetched.Problem);
                    Opened(panel ?? BuiltIn(slot, rootTarget), opened);
                }));
                return null;
            case FavouriteTrees.State.Failed:
                Tell(panelSlot, problem);
                break;
        }
        return Opened(BuiltIn(panelSlot, rootTarget), opened);
    }

    private static SceneInspectorPanel Opened(SceneInspectorPanel panel, Action<SceneInspectorPanel>? opened)
    {
        opened?.Invoke(panel);
        return panel;
    }

    private static SceneInspectorPanel BuiltIn(Slot panelSlot, Slot rootTarget)
    {
        var panel = panelSlot.AttachComponent<SceneInspectorPanel>();
        panel.Root.Target = rootTarget;
        panel.Selected.Target = rootTarget;
        return panel;
    }

    // once per failure, not every open
    private static void Tell(Slot near, string? problem)
    {
        if (problem != null && FavouriteTrees.Tell(FavouriteKind.Inspector))
            FavouriteNotice.Show(near.World, near, FavouriteSpawn.BuiltIn(FavouriteKind.Inspector), problem);
    }

    // loads the favourite into the built-in's slot, keeping its position, rotation, scale, name and keeping it out of
    // world saves
    // null when it isn't an inspector or won't load, slot then swapped for a clean one in the same place for the built-in
    private static SceneInspectorPanel? FromFavourite(ref Slot slot, DataTreeDictionary tree, Slot rootTarget)
    {
        var world = slot.World;
        var position = slot.LocalPosition.Value;
        var rotation = slot.LocalRotation.Value;
        var scale = slot.LocalScale.Value;
        string? problem = null;
        // dependencies load beside the object at the world root, they belong to this panel and go with it
        bool dependencies = tree.TryGetList("Dependencies") is { Count: > 0 };
        var before = dependencies ? new HashSet<Slot>(world.RootSlot.Children) : null;
        try
        {
            slot.LoadObject(tree, assetsRoot: slot);
        }
        catch (Exception ex)
        {
            problem = ex.Message;
        }
        if (before != null)
        {
            foreach (var child in new List<Slot>(world.RootSlot.Children))
            {
                if (!before.Contains(child) && !ReferenceEquals(child, slot))
                    child.SetParent(slot, preserveGlobalTransform: false);
            }
        }
        slot.LocalPosition.Value = position;
        slot.LocalRotation.Value = rotation;
        slot.LocalScale.Value = scale;
        slot.Name.Value = "Inspector";
        slot.Persistent.Value = false;
        slot.Tag.Value = "Developer";

        var panel = problem == null ? slot.GetComponent<SceneInspectorPanel>() : null;
        if (panel != null && (panel._hierarchyContent.Target is { IsDestroyed: false } || panel._componentsContent.Target is { IsDestroyed: false }))
        {
            panel.TakeLoaded(rootTarget);
            return panel;
        }

        string name = Favourites.Get(FavouriteKind.Inspector)?.Name ?? "";
        string why = (problem != null ? FavouriteLocale.InspectorDidNotLoad(name, problem) : FavouriteLocale.InspectorNoLists(name)).Resolve();
        Logging.Logger.Warn($"SceneInspectorPanel: {why}");
        FavouriteTrees.Refuse(FavouriteKind.Inspector, why);
        Tell(slot, why);
        var fresh = slot.Parent.AddSlot("Inspector");
        fresh.LocalPosition.Value = position;
        fresh.LocalRotation.Value = rotation;
        fresh.LocalScale.Value = scale;
        fresh.Persistent.Value = false;
        fresh.Tag.Value = "Developer";
        slot.Destroy();
        slot = fresh;
        return null;
    }

    // panel from a saved copy, its tabs, open branches and pin mean nothing here since branch ids are from that
    // world, start clean on root
    private void TakeLoaded(Slot root)
    {
        _fromSave = false;
        foreach (var tab in new List<InspectorTab>(Slot.GetComponents<InspectorTab>()))
            tab.Destroy();
        Tabs.Clear();
        ActiveTab.Target = null!;
        ExpandedSlots.Clear();
        ExpandedComponents.Clear();
        if (Slot.GetComponent<PanelWorkspace>() is { } workspace)
        {
            workspace.PinnedUser.Target = null!;
            workspace.OriginalParent.Target = null!;
        }
        foreach (var list in new[] { _hierarchyContent.Target, _componentsContent.Target, _tabStrip.Target })
        {
            if (list is { IsDestroyed: false })
                list.DestroyChildren();
        }
        Root.Target = root;
        Selected.Target = root;
        ForgetSections();
        _hierarchyDirty = _componentsDirty = _paneRebuild = true;
        MarkChangeDirty();
    }

    // scrollbar drags are closures and no save or replica carries them, so a loaded panel retakes them from its parts
    // only after the load restores references, retried from the refresh. other machines copies go without
    private bool _localPartsTaken;

    private void AdoptLocalParts()
    {
        if (_localPartsTaken || World == null || Slot == null)
            return;
        if (_scrollbars.Count > 0 || !MintedHere(World, Slot))
        {
            _localPartsTaken = true;
            return;
        }
        if (_treeScroll.Target == null && _componentScroll.Target == null)
            return;
        _localPartsTaken = true;
        AdoptScroll(_treeScroll.Target, _hierarchyContent.Target);
        AdoptScroll(_componentScroll.Target, _componentsContent.Target);
    }

    private void AdoptScroll(ScrollRect? scroll, Slot? content)
    {
        var host = scroll is { IsDestroyed: false } ? scroll.Slot?.Parent : null;
        var contentRect = content is { IsDestroyed: false } ? content.GetComponent<RectTransform>() : null;
        // from the slot, a loaded ScrollRect only gets its own rect once it starts
        var viewport = scroll is { IsDestroyed: false } ? scroll.Slot?.GetComponent<RectTransform>() : null;
        if (host == null || contentRect == null || viewport == null)
            return;
        if (DashScrollbar.Adopt(host.FindChild("Scrollbar", recursive: false)) is { } bar)
        {
            bar.Bind(scroll, viewport, contentRect);
            _scrollbars.Add(bar);
        }
        if (host.FindChild("Top", recursive: false) is { } top && host.FindChild("Bottom", recursive: false) is { } bottom)
            _quickScrolls.Add(new QuickScroll { Viewport = viewport, Content = contentRect, Top = top, Bottom = bottom });
    }

    // code-drawn rows stay out of a saved copy, a saved inspector is only its frame
    // gated, after the first pass over a list this only reads
    private void LeaveRowsUnsaved()
    {
        LeaveUnsaved(_hierarchyContent.Target);
        LeaveUnsaved(_componentsContent.Target);
        LeaveUnsaved(_tabStrip.Target);
    }

    private static void LeaveUnsaved(Slot? list)
    {
        if (list == null || list.IsDestroyed)
            return;
        foreach (var row in list.Children)
        {
            if (row.Persistent.Value)
                row.Persistent.Value = false;
        }
    }
}
