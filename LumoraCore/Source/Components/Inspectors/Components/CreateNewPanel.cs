// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// rows carry the action in a synced string argument not a closure so a press works for every user -xlinka
[ComponentCategory("Utility/Inspectors")]
public sealed class CreateNewPanel : Component, IInspectorActionHandler
{
    public readonly Sync<string> CategoryPath;

    // not synced, only fires on the machine whose press made the entry -xlinka
    public Action<Slot>? OnCreated;

    private readonly SyncRef<Slot> _listContent;
    private readonly Sync<string> _builtPath;

    private const float RowHeight = InspectorUI.RowHeight;

    public CreateNewPanel()
    {
        CategoryPath = new Sync<string>(this, "");
        _listContent = new SyncRef<Slot>(this);
        _builtPath = new Sync<string>(this, "unbuilt");
    }

    public static CreateNewPanel Spawn(World world)
    {
        if (world?.RootSlot == null)
            return null!;

        using var own = world.EnterSpawnAllocation();
        var panelSlot = world.RootSlot.AddSlot("Create New");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";

        // half a millimetre a pixel like the other inspector panels, without it the canvas is a metre a pixel
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);
        return panelSlot.AttachComponent<CreateNewPanel>();
    }

    public override void OnAttach()
    {
        base.OnAttach();

        var theme = Slot.GetOrAttachComponent<UITheme>();

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(CreateNewLocale.Title);
        shell.Size.Value = new float2(520f, 900f);
        theme.ApplyTo(shell);
        shell.RebuildContent(BuildLayout);
    }

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);

        var vLayout = page.AttachComponent<VerticalLayout>();
        vLayout.Spacing.Value = 6f;
        vLayout.PaddingLeft.Value = 6f;
        vLayout.PaddingRight.Value = 6f;
        vLayout.PaddingTop.Value = 6f;
        vLayout.PaddingBottom.Value = 6f;
        vLayout.ForceExpandWidth.Value = true;
        vLayout.ForceExpandHeight.Value = false;

        var host = page.AddSlot("List");
        host.AttachComponent<RectTransform>();
        var hostLE = host.AttachComponent<LayoutElement>();
        hostLE.FlexibleHeight.Value = 1f;
        hostLE.MinHeight.Value = 200f;

        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);

        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 2f;
        contentLayout.ForceExpandWidth.Value = true;
        contentLayout.ForceExpandHeight.Value = false;
        _listContent.Target = content.Slot;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (_builtPath.Value == CategoryPath.Value)
            return;
        _builtPath.Value = CategoryPath.Value;
        RebuildList();
    }

    private void RebuildList()
    {
        var container = _listContent.Target;
        if (container == null || container.IsDestroyed)
            return;
        container.DestroyChildren();

        var node = CreateNewCatalog.GetNode(CategoryPath.Value) ?? CreateNewCatalog.Root;

        if (!string.IsNullOrEmpty(CategoryPath.Value))
            AddRow(container, "< Back", CreateNewLocale.Back, "back:", InspectorUI.MutedColor);

        foreach (var sub in node.Subcategories.Values)
            AddRow(container, sub.Name + " >", CreateNewLocale.Open(sub.Label), "cat:" + sub.Path, InspectorUI.AccentColor);

        bool inspectors = World?.AllowsWorldEditing == true;
        for (int i = 0; i < node.Entries.Count; i++)
        {
            if (node.Entries[i].OpensInspector && !inspectors)
                continue;
            AddRow(container, node.Entries[i].Name, node.Entries[i].Label, "make:" + i, InspectorUI.TextColor);
        }
    }

    private void AddRow(Slot container, string name, in LocaleText label, string action, color tint)
    {
        InspectorUI.FixedRow(container, name, RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.TextColor(tint);
        var button = InspectorUI.RelayButton(ui, this, action, in label, 0f);
        ui.PopStyle();
    }

    public void HandleInspectorAction(string action)
    {
        if (action.StartsWith("back:", StringComparison.Ordinal))
        {
            var path = CategoryPath.Value ?? "";
            int slash = path.LastIndexOf('/');
            CategoryPath.Value = slash > 0 ? path[..slash] : "";
            return;
        }

        if (action.StartsWith("cat:", StringComparison.Ordinal))
        {
            CategoryPath.Value = action[4..];
            return;
        }

        if (action.StartsWith("make:", StringComparison.Ordinal))
        {
            if (!int.TryParse(action[5..], out int index))
                return;
            var made = Build(index, out var entry);
            if (made == null || entry == null)
                return;
            ShowResult(made, entry);
            CloseAfterUse();
        }
    }

    // an Editor entry returns the slot it already dropped for its wizard, that counts as made
    private Slot? Build(int index, out CreateNewCatalog.Entry? entry)
    {
        entry = null;
        var world = World;
        var node = CreateNewCatalog.GetNode(CategoryPath.Value) ?? CreateNewCatalog.Root;
        if (world?.RootSlot == null || index < 0 || index >= node.Entries.Count)
            return null;

        entry = node.Entries[index];
        using var own = world.EnterSpawnAllocation();
        var slot = world.RootSlot.AddSlot(entry.Name);
        if (slot == null)
            return null;

        // in front of the user at chest height, not the world origin. same head-relative math the panel uses for itself
        var head = world.LocalUser?.Root?.HeadSlot;
        if (head != null && !head.IsDestroyed)
        {
            float3 forward = head.GlobalRotation * float3.Backward;
            forward.y = 0f;
            forward = forward.LengthSquared > 1e-6f ? forward.Normalized : float3.Backward;
            slot.GlobalPosition = head.GlobalPosition + forward * 0.8f + new float3(0f, -0.3f, 0f);
        }

        try
        {
            entry.Build(slot);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"CreateNewPanel: '{entry.Name}' failed to build - {ex.Message}");
            slot.Destroy();
            return null;
        }

        // spawning is undoable like any other creation, so it joins the same stack
        InspectorUndo.Record(this, SlotExistenceUndoBatch.Created(world, new[] { slot }, UndoLocale.SpawnShape));
        OnCreated?.Invoke(slot);
        return slot;
    }

    // beside the panel not the inspectors usual spot just behind the new object, there the objects gizmo would take
    // the inspectors presses
    // runs before the close while the panel pose can still be read
    private void ShowResult(Slot made, CreateNewCatalog.Entry entry)
    {
        if (!entry.OpensInspector || made.IsDestroyed || World == null || Slot == null || Slot.IsDestroyed)
            return;
        var position = Slot.GlobalPosition;
        var beside = position + Slot.GlobalRotation * new float3(1100f * InspectorUI.PanelScale, 0f, 0f);
        SceneInspectorPanel.OpenOrFocus(World, made, position, spawnAt: beside, mineOnly: true);
    }

    private void CloseAfterUse()
    {
        if (IsDestroyed || Slot == null || Slot.IsDestroyed)
            return;
        try
        {
            var shell = Slot.GetComponent<PanelShell>();
            if (shell != null)
                shell.Close();
            else
                Slot.Destroy();
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
