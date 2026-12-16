// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// parked state of a tab that isn't showing. the panel's own Root/Selected/expansion fields ARE the live tab
[HideInInspector]
[ComponentCategory("Hidden")]
public sealed class InspectorTab : Component
{
    public readonly SyncRef<Slot> Root = new();
    public readonly SyncRef<Slot> Selected = new();
    public readonly SyncFieldList<ulong> ExpandedSlots = new();
    public readonly SyncFieldList<ulong> ExpandedComponents = new();
    public readonly Sync<float2> TreeScroll = new();
    public readonly Sync<float2> ComponentScroll = new();
    public readonly Sync<float> HierarchyWidth = new(SceneInspectorPanel.DefaultHierarchyWidth);
    // roots and slots this tab has shown, oldest first. HistoryAt = the one showing now
    public readonly SyncFieldList<ulong> HistoryRoots = new();
    public readonly SyncFieldList<ulong> HistorySlots = new();
    public readonly Sync<int> HistoryAt = new(-1);

    public override void OnAwake()
    {
        base.OnAwake();
        Root.MarkUiState();
        Selected.MarkUiState();
        ExpandedSlots.MarkUiState();
        ExpandedComponents.MarkUiState();
        TreeScroll.MarkUiState();
        ComponentScroll.MarkUiState();
        HierarchyWidth.MarkUiState();
        HistoryRoots.MarkUiState();
        HistorySlots.MarkUiState();
        HistoryAt.MarkUiState();
    }
}
