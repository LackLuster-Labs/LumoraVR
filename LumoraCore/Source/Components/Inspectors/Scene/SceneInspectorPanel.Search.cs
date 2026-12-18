// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

public partial class SceneInspectorPanel
{
    private readonly SyncRef<TextInput> _treeSearch = new();
    private readonly SyncRef<User> _searchBy = new();
    private readonly Sync<string> _treeQuery = new(string.Empty);
    private readonly SyncFieldList<ulong> _searchCollapsed = new();
    private readonly SyncFieldList<ulong> _searchPages = new();
    private HashSet<ulong> _searchPath = new();
    private HashSet<ulong> _previousSearchPath = new();
    private bool _refreshSearchDue;
    private float _refreshSearchIn;
    private int _searchRevision;
    private bool Searching => !string.IsNullOrEmpty(_treeQuery.Value);
    private SyncFieldList<ulong> VisiblePages => Searching ? _searchPages : TreePages;

    private void BuildTreeSearch(Slot column)
    {
        // one dark box, the magnifier, the words and the clear cross inside it
        var row = InspectorUI.FixedRow(column, "TreeSearch", 34f, out var ui, Slot);
        var box = row.AttachComponent<LookPlate>();
        box.Tint.Value = InspectorUI.RowColor;
        box.CornerRadius.Value = InspectorLook.Radius;
        var rowLayout = row.GetComponent<Helio.UI.Layout.HorizontalLayout>()!;
        rowLayout.PaddingLeft.Value = 10f;
        rowLayout.Spacing.Value = 2f;
        ui.PushStyle().MinWidth(18f).PreferredWidth(18f).FlexibleWidth(0f);
        var lens = ui.Next("Lens");
        ui.PopStyle();
        InspectorLook.Mark(lens, "magnifier", 16f, InspectorLook.Hint);
        ui.PushStyle().FlexibleWidth(1f);
        var input = InspectorUI.CreateTextInput(ui, "Search");
        ui.PopStyle();
        if (input.Slot.GetComponent<Image>() is { } inputPlate)
            inputPlate.Tint.Value = color.Transparent;
        input.MaxLength.Value = 96;
        input.SubmitOnEnter.Value = true;
        input.Text.MarkUiState();
        LocaleTextRegistry.Bind(input.Placeholder, "Inspector.Tree.Search".AsLocale("Search by name or tag"));
        input.SetChangeAction(OnTreeSearchChanged);
        input.SetSubmitAction(OnTreeSearchSubmitted);
        _treeSearch.Target = input;
        InspectorLook.IconButton(ui, this, "clearsearch", "close", 30f, InspectorLook.Hint, 11f);
    }

    [SyncMethod]
    public void OnTreeSearchChanged(TextInput input, string text)
    {
        if (input != _treeSearch.Target)
            return;
        int revision = ++_searchRevision;
        var actor = InspectorAccessView.Actor(World);
        if (string.IsNullOrWhiteSpace(text))
        {
            SetTreeQuery(string.Empty, actor);
            return;
        }
        World.RunInUpdates(8, () =>
        {
            if (!IsDestroyed && revision == _searchRevision && !input.IsDestroyed && input.Text.Value == text)
                SetTreeQuery(text, actor);
        });
    }

    [SyncMethod]
    public void OnTreeSearchSubmitted(TextInput input, string text)
    {
        if (input != _treeSearch.Target)
            return;
        ++_searchRevision;
        SetTreeQuery(text, InspectorAccessView.Actor(World));
    }

    private void SetTreeQuery(string text, User? actor)
    {
        if (actor == null || actor.IsDestroyed || !Looks(Root.Target, actor) || !Looks(Selected.Target, actor))
            return;
        _searchBy.Target = actor;
        _treeQuery.Value = text.Trim();
    }

    private void RefreshTreeSearchSoon()
    {
        if (Searching && World?.IsAuthority == true && _refreshSearchIn <= 0f)
            _refreshSearchIn = 0.2f;
    }

    private void BuildSearchPath(Slot? root)
    {
        (_searchPath, _previousSearchPath) = (_previousSearchPath, _searchPath);
        _searchPath.Clear();
        _refreshSearchIn = 0f;
        if (!Searching || root == null || root.IsDestroyed || _searchBy.Target is not { IsDestroyed: false } actor)
            return;

        string term = _treeQuery.Value;
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        bool tagOnly = term.StartsWith("tag:", comparison);
        bool nameOnly = term.StartsWith("name:", comparison);
        if (tagOnly || nameOnly)
            term = term[(tagOnly ? 4 : 5)..].Trim();
        if (term.Length == 0)
            return;

        // Search the slots, including branches that have never had a row or page built.
        var pending = new Stack<Slot>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (node.IsDestroyed || (!node.IsRootSlot && IsHiddenFromTree(node)) || !Looks(node, actor))
                continue;
            if ((!tagOnly && node.SlotName.Value?.Contains(term, comparison) == true)
                || (!nameOnly && node.Tag.Value?.Contains(term, comparison) == true))
            {
                for (var at = node; at != null && _searchPath.Add(at.ReferenceID.RawValue); at = at.Parent)
                    if (at == root)
                        break;
            }
            // The inspector's own generated rows must never become results.
            if (node.GetComponent<SceneInspectorPanel>() != null)
                continue;
            foreach (var child in node.Children)
                pending.Push(child);
        }
    }

    private bool ShowTreeChild(Slot slot)
        => !IsHiddenFromTree(slot) && (!Searching || _searchPath.Contains(slot.ReferenceID.RawValue));

    private bool ShowBranch(HierarchyRow row)
        => row.Depth == 0 || (Searching ? !IsExpanded(_searchCollapsed, row.TargetId) : IsExpanded(ExpandedSlots, row.TargetId));
}
