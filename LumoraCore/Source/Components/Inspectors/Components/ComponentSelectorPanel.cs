// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// rows carry their action in a synced argument, never closures, so presses work for every user
[ComponentCategory("Utility/Inspectors")]
public class ComponentSelectorPanel : Component, IInspectorActionHandler
{
    public readonly SyncRef<Slot> TargetSlot;
    public readonly SyncRef<SceneInspectorPanel> Owner;
    public readonly Sync<string> CategoryPath;
    public readonly Sync<string> Query;

    public readonly SyncRef<Component> SwapTarget;

    // off for a standalone selector, which keeps taking components until closed
    public readonly Sync<bool> CloseAfterAttach;

    private readonly SyncRef<Slot> _listContent;
    private readonly SyncRef<TextInput> _searchInput;
    private readonly Sync<string> _builtPath;
    private readonly Sync<string> _builtQuery;

    // assembly-qualified name of the open generic being picked for, empty when browsing normally
    // a generic component is ONE row, choosing it drills into its type arguments instead of dumping every closed form
    // into the tree -xlinka
    public readonly Sync<string> GenericPath;
    private readonly Sync<string> _builtGeneric;

    private const float RowHeight = InspectorUI.RowHeight;
    private const int MaxSearchResults = 120;

    private static readonly LocaleText Title = "Inspector.Selector.Title".AsLocale("Add a Component");
    private static LocaleText SwapTitle(string type) => "Inspector.Selector.SwapTitle".AsLocale("Swap {0}", type);
    private static readonly LocaleText SearchHint = "Inspector.Selector.Search".AsLocale("Search components...");
    private static readonly LocaleText SwapHint = "Inspector.Selector.HintSwap".AsLocale("Double press a type to swap to it");
    private static readonly LocaleText AttachHint = "Inspector.Selector.HintAttach".AsLocale("Double press a component to add it");
    private static readonly LocaleText Back = "Inspector.Selector.Back".AsLocale("< Back");
    private static LocaleText UserspaceOnlyLabel(string type) => "Inspector.Selector.UserspaceOnly".AsLocale("{0} (Userspace only)", type);
    private static readonly LocaleText NoMatchingTypes = "Inspector.Selector.NoMatchingTypes".AsLocale("No matching types");
    private static readonly LocaleText NoTypes = "Inspector.Selector.NoTypes".AsLocale("No types available");
    private static readonly LocaleText NoMatches = "Modal.NoMatches".AsLocale("No matches");
    private static readonly LocaleText NothingReplaces = "Inspector.Selector.NothingReplaces".AsLocale("Nothing can replace this type");
    private static LocaleText MoreResults(int count) => "Inspector.Selector.More".AsLocale("{0} more, refine the search", count);

    public ComponentSelectorPanel()
    {
        TargetSlot = new SyncRef<Slot>(this);
        Owner = new SyncRef<SceneInspectorPanel>(this);
        CategoryPath = new Sync<string>(this, "");
        Query = new Sync<string>(this, "");
        _listContent = new SyncRef<Slot>(this);
        _searchInput = new SyncRef<TextInput>(this);
        _builtPath = new Sync<string>(this, "unbuilt");
        _builtQuery = new Sync<string>(this, "unbuilt");
        SwapTarget = new SyncRef<Component>(this);
        CloseAfterAttach = new Sync<bool>(this, false);
        GenericPath = new Sync<string>(this, "");
        _builtGeneric = new Sync<string>(this, "unbuilt");
    }

    private bool IsSwapMode => SwapTarget.Target is { IsDestroyed: false };

    public static ComponentSelectorPanel Spawn(SceneInspectorPanel owner, Slot target, string category = "")
    {
        var selector = Create(owner.Slot);
        selector.Owner.Target = owner;
        selector.TargetSlot.Target = target;
        if (!string.IsNullOrEmpty(category))
            selector.CategoryPath.Value = category;
        return selector;
    }

    public static ComponentSelectorPanel SpawnForSwap(Slot anchor, Component swapTarget, SceneInspectorPanel? owner)
    {
        var selector = Create(anchor);
        if (owner != null)
            selector.Owner.Target = owner;
        selector.TargetSlot.Target = swapTarget.Slot;
        selector.SwapTarget.Target = swapTarget;
        var shell = selector.Slot.GetComponent<PanelShell>();
        if (shell != null)
            shell.SetTitle(SwapTitle(EditorRowBuilder.NiceTypeName(swapTarget.GetType())));
        return selector;
    }

    private static ComponentSelectorPanel Create(Slot anchor)
    {
        var panelSlot = anchor.Parent?.AddSlot("Component Picker") ?? anchor.World.RootSlot.AddSlot("Component Picker");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        // half the inspector, half the picker and a gap, in the anchor's own units so a resized panel is cleared
        panelSlot.GlobalPosition = anchor.GlobalPosition + anchor.GlobalRotation * new float3(1100f * anchor.GlobalScale.x, 0f, 0f);
        panelSlot.GlobalRotation = anchor.GlobalRotation;
        panelSlot.LocalScale.Value = anchor.LocalScale.Value;
        return panelSlot.AttachComponent<ComponentSelectorPanel>();
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var theme = Slot.GetOrAttachComponent<UITheme>();

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(Title);
        shell.Size.Value = new float2(620f, 1100f);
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
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        InspectorUI.FixedRow(page, "SearchRow", 38f, out var searchUi, Slot);
        searchUi.PushStyle();
        searchUi.FlexibleWidth(1f);
        var input = InspectorUI.CreateTextInput(searchUi, "Search");
        LocaleTextRegistry.Bind(input.Placeholder, SearchHint);
        input.SetChangeAction(OnSearchChanged);
        input.SetSubmitAction(OnSearchChanged);
        _searchInput.Target = input;
        searchUi.PopStyle();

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

        // fixed-height rows stacked from the top, never stretched to share the viewport
        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 2f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _listContent.Target = content.Slot;
    }

    public override void OnUpdate(float delta)
    {
        // close the husk when the target slot or the owning inspector dies
        if (InspectorLock.Holds(this) || World?.IsAuthority != true)
            return;
        if (TargetSlot.RawTarget is { IsDestroyed: true } || SwapTarget.RawTarget is { IsDestroyed: true }
            || Owner.RawTarget is { IsDestroyed: true } || Owner.RawTarget is { Slot: { } owner } && UndoGraveyard.Holds(owner))
        {
            using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
            Slot.Destroy();
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (InspectorLock.Holds(this) || World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (_builtPath.Value == CategoryPath.Value && _builtQuery.Value == Query.Value
            && _builtGeneric.Value == GenericPath.Value)
            return;
        _builtPath.Value = CategoryPath.Value;
        _builtQuery.Value = Query.Value;
        _builtGeneric.Value = GenericPath.Value;
        RebuildList();
    }

    // every keystroke updates the synced query, which rebuilds the list
    [SyncMethod]
    public void OnSearchChanged(TextInput input, string text)
    {
        Query.Value = text ?? "";
    }

    private void RebuildList()
    {
        var container = _listContent.Target;
        if (container == null || container.IsDestroyed)
            return;
        container.DestroyChildren();

        string query = (Query.Value ?? "").Trim();
        AddLabelRow(container, IsSwapMode ? SwapHint : AttachHint, InspectorUI.MutedColor);

        if (IsSwapMode)
        {
            BuildSwapCandidates(container, query);
            return;
        }

        if (GenericPath.Value.Length > 0)
        {
            BuildGenericArguments(container, query);
            return;
        }

        if (query.Length > 0)
        {
            BuildSearchResults(container, query);
            return;
        }

        var node = ComponentLibrary.GetNode(CategoryPath.Value) ?? ComponentLibrary.Root;

        if (!string.IsNullOrEmpty(CategoryPath.Value))
            AddRow(container, Back, "back:", InspectorUI.MutedColor);

        foreach (var sub in node.Subcategories.Values)
            AddRow(container, sub.Name + " >", "cat:" + sub.Path, InspectorUI.AccentColor);

        foreach (var type in node.Types)
        {
            var label = TypeLabel(type);
            if (!ComponentExecutionPolicy.CanAttach(type, TargetSlot.Target?.World ?? World))
                AddLabelRow(container, label, InspectorUI.MutedColor);
            else
                AddRow(container, label, "type:" + type.AssemblyQualifiedName, InspectorUI.TextColor);
        }
    }

    private void BuildGenericArguments(Slot container, string query)
    {
        var definition = Type.GetType(GenericPath.Value);
        if (definition == null || !definition.IsGenericTypeDefinition)
        {
            GenericPath.Value = "";
            return;
        }

        AddRow(container, Back, "generic:", InspectorUI.MutedColor);
        AddLabelRow(container, ComponentLibrary.DisplayName(definition), InspectorUI.AccentColor);
        AddTypeArgumentRow(container);

        int shown = 0;
        foreach (var closed in GenericComponentTypes.Enumerate(definition))
        {
            var argument = closed.GetGenericArguments()[0];
            var label = ComponentLibrary.DisplayName(argument);
            if (query.Length > 0 && !label.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;
            shown++;
            AddRow(container, label, "type:" + closed.AssemblyQualifiedName, InspectorUI.TextColor);
        }

        if (shown == 0)
            AddLabelRow(container, query.Length > 0 ? NoMatchingTypes : NoTypes,
                InspectorUI.MutedColor);
    }

    private void AddTypeArgumentRow(Slot container)
    {
        InspectorUI.FixedRow(container, "TypeArgument", RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.MinWidth(70f);
        ui.PreferredWidth(70f);
        ui.FlexibleWidth(0f);
        var label = ui.Text(GenericTypeArgument.Label, InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var input = InspectorUI.CreateTextInput(ui, "TypeArgumentInput");
        LocaleTextRegistry.Bind(input.Placeholder, GenericTypeArgument.Hint);
        input.SetSubmitAction(OnTypeArgument);
        ui.PopStyle();
    }

    [SyncMethod]
    public void OnTypeArgument(TextInput input, string text)
    {
        var definition = Type.GetType(GenericPath.Value ?? "");
        if (string.IsNullOrWhiteSpace(text))
            return;
        if (!GenericTypeArgument.TryClose(definition, text, out var closed, out var refusal) || closed == null)
        {
            if (!refusal.IsEmpty && input != null && !input.IsDestroyed)
                FieldHint.Show(input, text, refusal.Resolve(), () => { });
            return;
        }
        HandleInspectorAction("type:" + closed.AssemblyQualifiedName);
    }

    // swap mode, one flat list of types that can replace the target. a family is small enough that walking the
    // category tree for siblings is just a pain
    private void BuildSwapCandidates(Slot container, string query)
    {
        var source = SwapTarget.Target;
        if (source == null)
            return;
        var sourceType = source.GetType();

        var candidates = new List<Type>();
        CollectSwapCandidates(ComponentLibrary.Root, sourceType, query, candidates);
        candidates.Sort((a, b) => string.Compare(ComponentLibrary.DisplayName(a), ComponentLibrary.DisplayName(b),
            StringComparison.OrdinalIgnoreCase));

        if (candidates.Count == 0)
        {
            AddLabelRow(container, query.Length > 0 ? NoMatches : NothingReplaces,
                InspectorUI.MutedColor);
            return;
        }

        foreach (var type in candidates)
            AddRow(container, ComponentLibrary.DisplayName(type), "type:" + type.AssemblyQualifiedName, InspectorUI.TextColor);
    }

    private static void CollectSwapCandidates(ComponentLibrary.CategoryNode node, Type sourceType, string query,
        List<Type> output)
    {
        foreach (var type in node.Types)
        {
            // cant swap a component for an open generic so expand to closed forms here -xlinka
            if (type.IsGenericTypeDefinition)
            {
                foreach (var closed in GenericComponentTypes.Enumerate(type))
                    Consider(closed, sourceType, query, output);
                continue;
            }
            Consider(type, sourceType, query, output);
        }
        foreach (var sub in node.Subcategories.Values)
            CollectSwapCandidates(sub, sourceType, query, output);
    }

    private static void Consider(Type type, Type sourceType, string query, List<Type> output)
    {
        if (!ComponentTypeSwapUndoBatch.IsCompatible(sourceType, type))
            return;
        if (query.Length > 0 && !ComponentLibrary.DisplayName(type).Contains(query, StringComparison.OrdinalIgnoreCase))
            return;
        if (!output.Contains(type))
            output.Add(type);
    }

    // flattened matches across every category, type name OR category path substring, case-insensitive
    private void BuildSearchResults(Slot container, string query)
    {
        int shown = 0;
        int total = 0;
        CollectMatches(ComponentLibrary.Root, query, FormerlyNamed(query), container, ref shown, ref total);
        if (total == 0)
            AddLabelRow(container, NoMatches, InspectorUI.MutedColor);
        else if (total > shown)
            AddLabelRow(container, MoreResults(total - shown), InspectorUI.MutedColor);
    }

    // a renamed component still turns up for the whole name people knew it by, never for part of it -xlinka
    private static HashSet<Type>? FormerlyNamed(string query)
    {
        HashSet<Type>? found = null;
        foreach (var (old, current) in WorkerManager.RenamedTypeNames())
        {
            var stem = old[(old.LastIndexOfAny(new[] { '.', '+' }) + 1)..];
            int tick = stem.IndexOf('`');
            if (tick >= 0)
                stem = stem[..tick];
            if (string.Equals(stem, query, StringComparison.OrdinalIgnoreCase) && WorkerManager.TryGetType(current, out var type))
                (found ??= new HashSet<Type>()).Add(type);
        }
        return found;
    }

    private void CollectMatches(ComponentLibrary.CategoryNode node, string query, HashSet<Type>? formerly, Slot container, ref int shown, ref int total)
    {
        bool pathMatches = node.Path.Contains(query, StringComparison.OrdinalIgnoreCase);
        foreach (var type in node.Types)
        {
            if (!pathMatches && !ComponentLibrary.DisplayName(type).Contains(query, StringComparison.OrdinalIgnoreCase)
                && formerly?.Contains(type) != true)
                continue;
            total++;
            if (shown >= MaxSearchResults)
                continue;
            shown++;
            AddSearchRow(container, type, node.Path);
        }
        foreach (var sub in node.Subcategories.Values)
            CollectMatches(sub, query, formerly, container, ref shown, ref total);
    }

    // search hit, type name button plus a muted category path, one 30px row
    private void AddSearchRow(Slot container, Type type, string categoryPath)
    {
        var label = TypeLabel(type);
        if (!ComponentExecutionPolicy.CanAttach(type, TargetSlot.Target?.World ?? World))
        {
            AddLabelRow(container, label, InspectorUI.MutedColor);
            return;
        }
        InspectorUI.FixedRow(container, LocaleManager.ResolveEnglish(in label), RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var button = InspectorUI.RelayButton(ui, this, "type:" + type.AssemblyQualifiedName, in label, 0f);
        AlignButtonTextLeft(button);
        ui.PopStyle();

        ui.PushStyle();
        ui.MinWidth(200f);
        ui.PreferredWidth(220f);
        ui.FlexibleWidth(0f);
        var path = ui.Text(categoryPath, InspectorUI.FontSize - 2f, InspectorUI.MutedColor);
        InspectorUI.FillParent(path.RectTransform!);
        path.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
        path.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        path.WordWrap.Value = false;
        path.ClipToRect.Value = true;
        path.Ellipsis.Value = true;
        ui.PopStyle();
    }

    // a type's name is data, a userspace only one gets the table line around it
    private static LocaleText TypeLabel(Type type)
    {
        var name = ComponentLibrary.DisplayName(type);
        return ComponentExecutionPolicy.IsUserspaceOnly(type) ? UserspaceOnlyLabel(name) : LocaleText.Plain(name);
    }

    private void AddRow(Slot container, in LocaleText label, string action, color tint)
    {
        InspectorUI.FixedRow(container, LocaleManager.ResolveEnglish(in label), RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.TextColor(tint);
        var button = InspectorUI.RelayButton(ui, this, action, in label, 0f);
        AlignButtonTextLeft(button);
        ui.PopStyle();
    }

    private void AddLabelRow(Slot container, in LocaleText label, color tint)
    {
        InspectorUI.FixedRow(container, "Note", RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(in label, InspectorUI.FontSize, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    // browser rows read better ragged-left than centered
    private static void AlignButtonTextLeft(Button button)
    {
        var text = button.Slot.GetComponentInChildren<Text>();
        if (text == null)
            return;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        text.ClipToRect.Value = true;
        text.Ellipsis.Value = true;
        var rect = text.RectTransform;
        if (rect != null)
        {
            rect.OffsetMin.Value = new float2(10f, 0f);
            rect.OffsetMax.Value = new float2(-10f, 0f);
        }
    }

    // attaching takes a second press on the same row, one stray press in a long list puts on whatever is under the laser -xlinka
    private const double AttachPressWindow = 0.5;
    private string? _armedAttach;
    private double _armedAt = double.NegativeInfinity;

    // action strings: "back:", "cat:Path", "type:AssemblyQualifiedName"
    public void HandleInspectorAction(string action)
    {
        if (action.StartsWith("back:", StringComparison.Ordinal))
        {
            var path = CategoryPath.Value ?? "";
            int slash = path.LastIndexOf('/');
            CategoryPath.Value = slash > 0 ? path[..slash] : "";
            GenericPath.Value = "";
            return;
        }
        if (action.StartsWith("cat:", StringComparison.Ordinal))
        {
            CategoryPath.Value = action[4..];
            GenericPath.Value = "";
            return;
        }
        if (action.StartsWith("generic:", StringComparison.Ordinal))
        {
            // empty payload is the back row out of the picker
            GenericPath.Value = action[8..];
            return;
        }
        if (action.StartsWith("type:", StringComparison.Ordinal))
        {
            var type = Type.GetType(action[5..]);

            // an open generic cant be attached so picking one opens its argument list
            // swap mode never gets here with an open generic, its candidates are closed forms only
            if (type != null && type.IsGenericTypeDefinition && !IsSwapMode)
            {
                // clear the search box as well as the query or it keeps showing the term that found the component
                // while the list is unfiltered
                // the picker filters on the same field so whatevers typed next narrows the ARGUMENTS
                Query.Value = "";
                var input = _searchInput.Target;
                if (input != null && !input.IsDestroyed)
                    input.Text.Value = "";
                GenericPath.Value = type.AssemblyQualifiedName ?? "";
                return;
            }

            // the first press only arms the row, a second on the same row inside the window attaches or swaps
            double now = World?.Time.TotalTime ?? 0.0;
            if (!string.Equals(_armedAttach, action, StringComparison.Ordinal) || now - _armedAt > AttachPressWindow)
            {
                _armedAttach = action;
                _armedAt = now;
                return;
            }
            _armedAttach = null;

            var swapTarget = SwapTarget.Target;
            if (type != null && !ComponentExecutionPolicy.CanAttach(type, swapTarget?.World ?? TargetSlot.Target?.World ?? World))
                return;
            if (swapTarget != null && !swapTarget.IsDestroyed
                && !WorldConfigLock.IsConfigComponentType(type)
                && !WorldConfigLock.IsConfigComponent(swapTarget))
            {
                var batch = ComponentTypeSwapUndoBatch.Swap(swapTarget, type);
                if (batch != null)
                    InspectorUndo.Record(this, batch);
                Owner.Target?.MarkListsDirty();
                Slot.Destroy();
                return;
            }

            var target = TargetSlot.Target;
            // the browser is built from ComponentLibrary which skips the Hidden category these two are in
            // so this backstops a relay argument naming the type directly -xlinka
            if (target != null && type != null && typeof(Component).IsAssignableFrom(type)
                && !WorldConfigLock.IsConfigComponentType(type))
            {
                var attached = Helio.UI.BuilderDefaults.AttachByHand(target, type);
                ComponentUndo.RecordAttach(this, attached);
                var owner = Owner.Target;
                owner?.MarkListsDirty();
                // keep browsing the same category after an attach unless the author opted into closing. the close
                // button is always there -xlinka
                bool close = CloseAfterAttach.Value;
                if (close)
                {
                    owner?.RememberSelectorCategory(CategoryPath.Value);
                    ClosePanel();
                }
                ShowAttached(owner, attached);
                if (IsDestroyed || Slot == null || Slot.IsDestroyed)
                    return;
            }
            // a picked generic argument goes back to the list the generic was found in -xlinka
            if (GenericPath.Value.Length > 0)
                GenericPath.Value = "";
        }
    }

    private void ClosePanel()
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

    private static void ShowAttached(SceneInspectorPanel? owner, Component attached)
    {
        if (owner == null || owner.IsDestroyed || attached.IsDestroyed)
            return;
        ulong id = attached.ReferenceID.RawValue;
        try
        {
            if (!SceneInspectorPanel.IsExpanded(owner.ExpandedComponents, id))
                owner.ExpandedComponents.Add(id);
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
