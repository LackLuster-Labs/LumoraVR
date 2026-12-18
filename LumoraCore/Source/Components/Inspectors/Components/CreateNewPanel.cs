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

    private const float RowHeight = SelectorLook.RowHeight;

    private enum RowKind
    {
        Back,
        Folder,
        Entry,
    }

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
        vLayout.Spacing.Value = SelectorLook.Gap;
        vLayout.PaddingLeft.Value = SelectorLook.PagePad;
        vLayout.PaddingRight.Value = SelectorLook.PagePad;
        vLayout.PaddingTop.Value = SelectorLook.Gap;
        vLayout.PaddingBottom.Value = SelectorLook.PagePad;
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        var host = page.AddSlot("List");
        host.AttachComponent<RectTransform>();
        var hostLE = host.AttachComponent<LayoutElement>();
        hostLE.FlexibleHeight.Value = 1f;
        hostLE.MinHeight.Value = 200f;
        SelectorLook.Plate(host, SelectorLook.Well, SelectorLook.WellRim, SelectorLook.WellRadius);

        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, color.Transparent);
        scroll.RowsActOnRelease.Value = true;
        var viewport = scroll.Slot.GetComponent<RectTransform>()!;
        InspectorUI.FillParent(viewport);
        viewport.OffsetMin.Value = new float2(SelectorLook.WellInset, SelectorLook.WellInset);
        viewport.OffsetMax.Value = new float2(-SelectorLook.WellInset, -SelectorLook.WellInset);

        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = SelectorLook.RowGap;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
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
            AddRow(container, "< Back", CreateNewLocale.Back, "back:", RowKind.Back);

        foreach (var sub in node.Subcategories.Values)
            AddRow(container, sub.Name + " >", sub.Label, "cat:" + sub.Path, RowKind.Folder);

        bool inspectors = World?.AllowsWorldEditing == true;
        for (int i = 0; i < node.Entries.Count; i++)
        {
            if (node.Entries[i].OpensInspector && !inspectors)
                continue;
            AddRow(container, node.Entries[i].Name, node.Entries[i].Label, "make:" + i, RowKind.Entry);
        }
    }

    // the icons are drawn by the row slot itself as shares of its width, worked out from the window's own size so the
    // first build before any layout gets them right too. the window has no resize handle
    private float ListWidth()
    {
        var shell = Slot.GetComponent<PanelShell>();
        float width = (shell?.Size.Value.x ?? 520f) - (shell?.Padding.Value ?? 8f) * 2f;
        return width - SelectorLook.PagePad * 2f - SelectorLook.WellInset * 2f;
    }

    private void Glyph(Slot row, string icon, in color tint, float left, float size)
        => SelectorLook.Glyph(row, InspectorLook.Picture(row, icon), tint, left, size, ListWidth(), RowHeight);

    private void AddRow(Slot container, string name, in LocaleText label, string action, RowKind kind)
    {
        var row = SelectorLook.Row(container, name, RowHeight);
        var (rest, hover, pushed, rim) = kind switch
        {
            RowKind.Folder => (SelectorLook.FolderFill, SelectorLook.FolderHover, SelectorLook.FolderPushed, color.Transparent),
            RowKind.Back => (color.Transparent, SelectorLook.RowHover, SelectorLook.RowPushed, SelectorLook.BackRim),
            _ => (color.Transparent, SelectorLook.RowHover, SelectorLook.RowPushed, color.Transparent),
        };
        var plate = SelectorLook.Plate(row, rest, rim, SelectorLook.RowRadius);
        var button = row.AttachComponent<Button>();
        var relay = row.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = action;
        relay.Handler.Target = this;
        button.SetAction(relay.OnPressed);
        SelectorLook.Tint(button, plate, rest, hover, pushed);

        var ink = kind switch
        {
            RowKind.Folder => SelectorLook.Folder,
            RowKind.Back => SelectorLook.Dim,
            _ => SelectorLook.Body,
        };
        switch (kind)
        {
            case RowKind.Folder:
                Glyph(row, SelectorLook.Category, ink, SelectorLook.IconLeft, SelectorLook.Icon);
                Glyph(row, SelectorLook.Open, ink, -SelectorLook.RightPad, 14f);
                break;
            case RowKind.Back:
                Glyph(row, SelectorLook.Back, ink, SelectorLook.IconLeft + 2f, 16f);
                break;
            default:
                Glyph(row, "package", SelectorLook.Dim, SelectorLook.IconLeft + 1f, SelectorLook.Icon - 2f);
                break;
        }
        var font = kind == RowKind.Folder ? InspectorLook.Bold(row) : Slot.GetComponent<UITheme>()?.ThemeFont;
        var words = SelectorLook.Words(row, "Text", font, SelectorLook.Font, ink, SelectorLook.TextLeft,
            kind == RowKind.Folder ? 40f : SelectorLook.RightPad);
        LocaleTextRegistry.Bind(words, in label);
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
