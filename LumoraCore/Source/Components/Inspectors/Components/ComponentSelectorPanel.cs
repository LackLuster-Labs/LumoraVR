// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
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

    private const int MaxSearchResults = 120;
    private const string LookName = "Selector Look";
    // the scrollbar handle follows other people's scrolling this often, its own scrolling moves it at once
    private const float BarRefresh = 0.25f;

    private static readonly LocaleText Title = "Inspector.Selector.Title".AsLocale("Attach Component");
    private static LocaleText SwapTitle(string type) => "Inspector.Selector.SwapTitle".AsLocale("Swap {0}", type);
    private static readonly LocaleText SearchHint = "Inspector.Selector.Search".AsLocale("Search components...");
    private static readonly LocaleText SwapHint = "Inspector.Selector.HintSwap".AsLocale("Double press a type to swap to it");
    private static readonly LocaleText AttachHint = "Inspector.Selector.HintAttach".AsLocale("Double press a component to attach it");
    private static readonly LocaleText Back = "Inspector.Selector.Back".AsLocale("Back");
    private static readonly LocaleText PressAgain = "Inspector.Selector.PressAgain".AsLocale("press again");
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

    // one icon texture per glyph and one bold face per window, every row points at these
    private readonly Dictionary<string, IAssetProvider<TextureAsset>> _icons = new(StringComparer.Ordinal);
    private IAssetProvider<FontSet>? _bold;

    private Slot? Look(bool make)
    {
        var look = Slot.FindChild(LookName, recursive: false);
        if (look != null || !make)
            return look;
        look = Slot.AddSlot(LookName);
        var bold = look.AttachComponent<FontProvider>();
        bold.URL.Value = DashTheme.FontBold;
        bold.FallbackURLs.Add(DashTheme.FontRegular);
        foreach (var name in SelectorLook.Icons)
            look.AttachComponent<ImageProvider>().URL.Value = IconUrl(name);
        return look;
    }

    private static Uri IconUrl(string name) => new("res://Assets/Textures/Icons/" + name + ".svg");

    private IAssetProvider<TextureAsset>? Icon(string name)
    {
        if (_icons.TryGetValue(name, out var kept) && kept is Component { IsDestroyed: false })
            return kept;
        var url = IconUrl(name);
        foreach (var provider in Look(false)?.GetComponents<ImageProvider>() ?? Array.Empty<ImageProvider>())
        {
            if (provider.URL.Value == url)
                return _icons[name] = provider;
        }
        return null;
    }

    private IAssetProvider<FontSet>? Bold()
    {
        if (_bold is Component { IsDestroyed: false })
            return _bold;
        return _bold = Look(false)?.GetComponent<FontProvider>() ?? Font();
    }

    private IAssetProvider<FontSet>? Font() => Slot.GetComponent<UITheme>()?.ThemeFont;

    private float ListWidth()
    {
        float width = _listContent.Target?.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        return width > 100f ? width : SelectorLook.RowWidth;
    }

    private DashScrollbar? _bar;
    private float _barWait;

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        Look(true);

        var vLayout = page.AttachComponent<VerticalLayout>();
        vLayout.Spacing.Value = SelectorLook.Gap;
        vLayout.PaddingLeft.Value = SelectorLook.PagePad;
        vLayout.PaddingRight.Value = SelectorLook.PagePad;
        vLayout.PaddingTop.Value = SelectorLook.Gap;
        vLayout.PaddingBottom.Value = SelectorLook.PagePad;
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        BuildSearch(page);
        BuildHint(page);
        BuildList(page);
    }

    private void BuildSearch(Slot page)
    {
        float width = SelectorLook.PageWidth, height = SelectorLook.SearchHeight;
        var box = SelectorLook.Row(page, "Search", height);
        SelectorLook.Plate(box, SelectorLook.Field, SelectorLook.FieldRim, SelectorLook.SearchRadius);
        SelectorLook.Glyph(box, Icon(SelectorLook.Search), SelectorLook.Dim, 15f, 19f, width, height);
        var input = box.AttachComponent<TextInput>();
        LocaleTextRegistry.Bind(input.Placeholder, SearchHint);
        input.SetChangeAction(OnSearchChanged);
        input.SetSubmitAction(OnSearchChanged);
        // the box finds its words by the child name Text
        var text = SelectorLook.Words(box, "Text", Font(), SelectorLook.Font, SelectorLook.Faint, 46f, 46f);
        text.Ellipsis.Value = false;
        text.KeepCaretVisible.Value = true;
        text.CaretColor.Value = SelectorLook.Body;
        text.SelectionColor.Value = SelectorLook.Accent.WithAlpha(0.35f);

        var clear = SettingsUI.Child(box, "Clear", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-42f, -16f), new float2(-10f, 16f));
        clear.ActiveSelf.Value = false;
        var plate = SelectorLook.Plate(clear, color.Transparent, color.Transparent, 9f);
        var button = clear.AttachComponent<Button>();
        var relay = clear.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = "clear:";
        relay.Handler.Target = this;
        button.SetAction(relay.OnPressed);
        SelectorLook.Tint(button, plate, color.Transparent, SelectorLook.RowHover, SelectorLook.RowPushed);
        SelectorLook.Glyph(clear, Icon(SelectorLook.Clear), SelectorLook.Dim, 10f, 12f, 32f, 32f);

        box.AttachComponent<SelectorField>();
        _searchInput.Target = input;
    }

    private void BuildHint(Slot page)
    {
        var hint = SelectorLook.Row(page, "Hint", SelectorLook.HintHeight);
        SelectorLook.Glyph(hint, Icon(SelectorLook.Info), SelectorLook.Dim, 5f, 18f, SelectorLook.PageWidth, SelectorLook.HintHeight);
        var text = SelectorLook.Words(hint, "Text", Font(), 17f, SelectorLook.Dim, 32f, 4f);
        LocaleTextRegistry.Bind(text, AttachHint);
    }

    private void BuildList(Slot page)
    {
        var well = page.AddSlot("List");
        well.AttachComponent<RectTransform>();
        var wellLE = well.AttachComponent<LayoutElement>();
        wellLE.FlexibleHeight.Value = 1f;
        wellLE.MinHeight.Value = 200f;
        SelectorLook.Plate(well, SelectorLook.Well, SelectorLook.WellRim, SelectorLook.WellRadius);

        var viewport = SettingsUI.Fill(well, "Viewport", SelectorLook.WellInset, SelectorLook.WellInset,
            SelectorLook.WellInsetRight, SelectorLook.WellInset);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = float2.One;
        scroll.RowsActOnRelease.Value = true;

        // fixed-height rows stacked from the top, never stretched to share the viewport
        var content = SettingsUI.Child(viewport, "Content", new float2(0f, 1f), new float2(1f, 1f),
            new float2(0f, -100f), float2.Zero);
        var contentRect = SettingsUI.Rect(content);
        content.AttachComponent<ScrollContentSizer>();
        if (Canvas.ScrollRenderOffset)
            content.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        scroll.Content.Target = contentRect;
        var contentLayout = content.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = SelectorLook.RowGap;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _listContent.Target = content;

        // drags are closures so only the machine that built the window can drag the handle, the scroll is synced
        // and the handle follows it for everyone
        _bar = DashScrollbar.OnRightEdge(well, 3f, 8f, 8f, 0.5f);
        _bar.Paint(SelectorLook.Thumb);
        _bar.Bind(scroll, SettingsUI.Rect(viewport), contentRect);
    }

    public override void OnUpdate(float delta)
    {
        if (_bar != null && (_barWait -= delta) <= 0f)
        {
            _barWait = BarRefresh;
            _bar.Refresh();
        }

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
        // the list is about to change length, the handle catches up a few frames after the rows are laid out
        if (_bar != null)
            _barWait = MathF.Min(_barWait, 0.05f);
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

    private bool? _hintSwap;

    // the hint above the list says attach or swap, swap mode is only known once SpawnForSwap has set its target
    private void SetHint()
    {
        bool swap = IsSwapMode;
        if (_hintSwap == swap)
            return;
        var hint = Slot.GetComponent<PanelShell>()?.ContentSlot?.FindChild("Hint", recursive: true)?
            .FindChild("Text", recursive: false)?.GetComponent<Helio.UI.Text>();
        if (hint == null)
            return;
        _hintSwap = swap;
        LocaleTextRegistry.Bind(hint, swap ? SwapHint : AttachHint);
    }

    private void RebuildList()
    {
        var container = _listContent.Target;
        if (container == null || container.IsDestroyed)
            return;
        container.DestroyChildren();
        SetHint();
        // a new page starts at its top, keeping the old share of the scroll drops a long list near its end
        if (container.Parent?.GetComponent<ScrollRect>() is { } scroll)
            scroll.NormalizedPosition = float2.Zero;

        string query = (Query.Value ?? "").Trim();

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
            AddBackRow(container, "back:");

        foreach (var sub in node.Subcategories.Values)
            AddCategoryRow(container, sub);

        foreach (var type in node.Types)
            AddTypeRow(container, type, null);
    }

    private void BuildGenericArguments(Slot container, string query)
    {
        var definition = Type.GetType(GenericPath.Value);
        if (definition == null || !definition.IsGenericTypeDefinition)
        {
            GenericPath.Value = "";
            return;
        }

        AddBackRow(container, "generic:");
        AddGenericHeader(container, ComponentLabels.Of(definition));
        AddTypeArgumentRow(container);

        int shown = 0;
        foreach (var closed in GenericComponentTypes.Enumerate(definition))
        {
            var argument = closed.GetGenericArguments()[0];
            var label = ComponentLabels.Of(argument);
            if (query.Length > 0 && !label.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;
            shown++;
            AddPressRow(container, LocaleText.Plain(label), "type:" + closed.AssemblyQualifiedName, SelectorLook.TypeArgument, null);
        }

        if (shown == 0)
            AddNote(container, query.Length > 0 ? NoMatchingTypes : NoTypes);
    }

    // Type: and its box, the box takes a name and closes the generic with it
    private void AddTypeArgumentRow(Slot container)
    {
        var row = SelectorLook.Row(container, "TypeArgument", SelectorLook.RowHeight);
        var label = SettingsUI.Label(row, "Label", Font(), 16f, SelectorLook.Dim, TextHorizontalAlignment.Left,
            float2.Zero, new float2(0f, 1f), new float2(6f, 0f), new float2(70f, 0f));
        LocaleTextRegistry.Bind(label, GenericTypeArgument.Label);

        var box = SettingsUI.Fill(row, "TypeArgumentInput", 74f, 1f, 0f, 1f);
        SelectorLook.Plate(box, SelectorLook.Field, SelectorLook.FieldRim, SelectorLook.RowRadius);
        var input = box.AttachComponent<TextInput>();
        LocaleTextRegistry.Bind(input.Placeholder, GenericTypeArgument.Hint);
        input.SetSubmitAction(OnTypeArgument);
        var text = SelectorLook.Words(box, "Text", Font(), 16f, SelectorLook.Faint, 14f, 14f);
        text.Ellipsis.Value = false;
        text.KeepCaretVisible.Value = true;
        text.CaretColor.Value = SelectorLook.Body;
        text.SelectionColor.Value = SelectorLook.Accent.WithAlpha(0.35f);
        box.AttachComponent<SelectorField>();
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
        // a typed name is deliberate, it takes no second press. a submit only ends the edit so there is no second
        // one to give -xlinka
        Pick("type:" + closed.AssemblyQualifiedName, typed: true);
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
        candidates.Sort((a, b) => string.Compare(ComponentLabels.Of(a), ComponentLabels.Of(b),
            StringComparison.OrdinalIgnoreCase));

        if (candidates.Count == 0)
        {
            AddNote(container, query.Length > 0 ? NoMatches : NothingReplaces);
            return;
        }

        foreach (var type in candidates)
            AddPressRow(container, LocaleText.Plain(ComponentLabels.Of(type)), "type:" + type.AssemblyQualifiedName, SelectorLook.Part, null);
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
        if (query.Length > 0 && !ComponentLabels.Matches(type, query))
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
            AddNote(container, NoMatches);
        else if (total > shown)
            AddNote(container, MoreResults(total - shown));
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
        string? where = null;
        foreach (var type in node.Types)
        {
            if (!pathMatches && !ComponentLabels.Matches(type, query)
                && formerly?.Contains(type) != true)
                continue;
            total++;
            if (shown >= MaxSearchResults)
                continue;
            shown++;
            AddTypeRow(container, type, where ??= node.Path.Replace("/", " › "));
        }
        foreach (var sub in node.Subcategories.Values)
            CollectMatches(sub, query, formerly, container, ref shown, ref total);
    }

    // a type's name is data, a userspace only one gets the table line around it
    private static LocaleText TypeLabel(Type type)
    {
        var name = ComponentLabels.Of(type);
        return ComponentExecutionPolicy.IsUserspaceOnly(type) ? UserspaceOnlyLabel(name) : LocaleText.Plain(name);
    }

    // a component, in a category or a search. one it may not attach to here is greyed with a lock and takes no press
    private void AddTypeRow(Slot container, Type type, string? where)
    {
        var label = TypeLabel(type);
        if (!ComponentExecutionPolicy.CanAttach(type, TargetSlot.Target?.World ?? World))
        {
            var row = SelectorLook.Row(container, LocaleManager.ResolveEnglish(in label), SelectorLook.RowHeight);
            SelectorLook.Glyph(row, Icon(SelectorLook.Lock), SelectorLook.Locked, SelectorLook.IconLeft + 1f,
                SelectorLook.Icon - 2f, ListWidth(), SelectorLook.RowHeight);
            Name(row, label, Font(), SelectorLook.Dim, SelectorLook.RightPad);
            return;
        }
        AddPressRow(container, label, "type:" + type.AssemblyQualifiedName, SelectorLook.Part, where);
    }

    private Slot AddPressRow(Slot container, in LocaleText label, string action, string icon, string? where)
    {
        float width = ListWidth();
        var row = PressRow(container, LocaleManager.ResolveEnglish(in label), action, color.Transparent,
            SelectorLook.RowHover, SelectorLook.RowPushed, color.Transparent);
        bool argument = icon == SelectorLook.TypeArgument;
        SelectorLook.Glyph(row, Icon(icon), SelectorLook.Dim, SelectorLook.IconLeft + (argument ? 1f : 0f),
            SelectorLook.Icon - (argument ? 3f : 2f), width, SelectorLook.RowHeight);
        Name(row, label, Font(), SelectorLook.Body, where == null ? SelectorLook.RightPad : SelectorLook.PathWidth + 22f);
        if (where != null)
        {
            var path = SettingsUI.Label(row, "Path", Font(), SelectorLook.Small, SelectorLook.Dim, TextHorizontalAlignment.Right,
                new float2(1f, 0f), new float2(1f, 1f), new float2(-SelectorLook.RightPad - SelectorLook.PathWidth, 0f),
                new float2(-SelectorLook.RightPad, 0f));
            path.ClipToRect.Value = true;
            path.HitTarget.Value = false;
            path.Content.Value = where;
        }
        return row;
    }

    private void AddCategoryRow(Slot container, ComponentLibrary.CategoryNode sub)
    {
        float width = ListWidth();
        var row = PressRow(container, sub.Name, "cat:" + sub.Path, SelectorLook.FolderFill, SelectorLook.FolderHover,
            SelectorLook.FolderPushed, color.Transparent);
        SelectorLook.Glyph(row, Icon(SelectorLook.Category), SelectorLook.Folder, SelectorLook.IconLeft, SelectorLook.Icon,
            width, SelectorLook.RowHeight);
        SelectorLook.Glyph(row, Icon(SelectorLook.Open), SelectorLook.Folder, -SelectorLook.RightPad, 14f, width, SelectorLook.RowHeight);
        Name(row, LocaleText.Plain(sub.Name), Bold(), SelectorLook.Folder, 40f);
    }

    private void AddBackRow(Slot container, string action)
    {
        var row = PressRow(container, "Back", action, color.Transparent, SelectorLook.RowHover, SelectorLook.RowPushed,
            SelectorLook.BackRim);
        SelectorLook.Glyph(row, Icon(SelectorLook.Back), SelectorLook.Dim, SelectorLook.IconLeft + 2f, 16f, ListWidth(),
            SelectorLook.RowHeight);
        Name(row, Back, Font(), SelectorLook.Dim, SelectorLook.RightPad);
    }

    // the part being given a type, an accent card above the Type: box
    private void AddGenericHeader(Slot container, string name)
    {
        var row = SelectorLook.Row(container, "Generic", SelectorLook.HeaderRow);
        SelectorLook.Plate(row, SelectorLook.Header, SelectorLook.HeaderRim, 14f);
        SelectorLook.Glyph(row, Icon(SelectorLook.Part), SelectorLook.Lit, SelectorLook.IconLeft, 24f, ListWidth(),
            SelectorLook.HeaderRow);
        Name(row, LocaleText.Plain(name), Bold(), SelectorLook.Lit, SelectorLook.RightPad, 50f, 19f);
    }

    private void AddNote(Slot container, in LocaleText label)
    {
        var row = SelectorLook.Row(container, "Note", SelectorLook.Note);
        Name(row, label, Font(), SelectorLook.Dim, SelectorLook.RightPad, SelectorLook.IconLeft, 17f);
    }

    private Slot PressRow(Slot container, string name, string action, in color rest, in color hover, in color pushed, in color rim)
    {
        var row = SelectorLook.Row(container, name, SelectorLook.RowHeight);
        var plate = SelectorLook.Plate(row, rest, rim, SelectorLook.RowRadius);
        var button = row.AttachComponent<Button>();
        var relay = row.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = action;
        relay.Handler.Target = this;
        button.SetAction(relay.OnPressed);
        SelectorLook.Tint(button, plate, rest, hover, pushed);
        return row;
    }

    private static void Name(Slot row, in LocaleText label, IAssetProvider<FontSet>? font, in color tint, float right,
        float left = SelectorLook.TextLeft, float size = SelectorLook.Font)
    {
        var text = SelectorLook.Words(row, "Text", font, size, tint, left, right);
        LocaleTextRegistry.Bind(text, in label);
    }

    // attaching takes a second press on the same row, one stray press in a long list puts on whatever is under the laser -xlinka
    private const double AttachPressWindow = 0.5;
    private string? _armedAttach;
    private double _armedAt = double.NegativeInfinity;

    // the lit row is this machine's alone, a local slot over the row that goes when the window does
    private Slot? _armed;
    private int _armedSerial;

    // action strings: "back:", "cat:Path", "generic:", "clear:", "type:AssemblyQualifiedName"
    public void HandleInspectorAction(string action) => Pick(action, typed: false);

    private void Pick(string action, bool typed)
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
        if (action.StartsWith("clear:", StringComparison.Ordinal))
        {
            Query.Value = "";
            if (_searchInput.Target is { IsDestroyed: false } search)
                search.Text.Value = "";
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
            if (!typed && (!string.Equals(_armedAttach, action, StringComparison.Ordinal) || now - _armedAt > AttachPressWindow))
            {
                _armedAttach = action;
                _armedAt = now;
                Light(action);
                return;
            }
            _armedAttach = null;
            Unlight();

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

    private void Light(string action)
    {
        Unlight();
        var row = RowFor(action);
        if (row == null)
            return;
        _armed = SelectorLook.Armed(row, row.FindChild("Text", recursive: false)?.GetComponent<Helio.UI.Text>(),
            row.GetComponent<Image>(), PressAgain.Resolve(), Bold());
        int serial = _armedSerial;
        RunInSeconds((float)AttachPressWindow, () => Fade(serial));
    }

    // world time drives both the window and this timer, a scaled clock moves them together
    private void Fade(int serial)
    {
        if (serial != _armedSerial || IsDestroyed)
            return;
        double left = AttachPressWindow - ((World?.Time.TotalTime ?? 0.0) - _armedAt);
        if (left > 0.01)
        {
            RunInSeconds((float)left, () => Fade(serial));
            return;
        }
        Unlight();
    }

    private void Unlight()
    {
        _armedSerial++;
        if (_armed is { IsDestroyed: false } armed)
            armed.Destroy();
        _armed = null;
    }

    private Slot? RowFor(string action)
    {
        var rows = _listContent.Target?.Children;
        if (rows == null)
            return null;
        foreach (var row in rows)
        {
            if (row.GetComponent<InspectorButtonRelay>() is { } relay && string.Equals(relay.Argument.Value, action, StringComparison.Ordinal))
                return row;
        }
        return null;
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
