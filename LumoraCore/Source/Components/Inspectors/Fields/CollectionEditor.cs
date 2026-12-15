// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class CollectionEditor : Component, IInspectorActionHandler
{
    public readonly SyncRef<IWorldElement> TargetList;
    public readonly Sync<bool> Expanded;
    public readonly Sync<string> MemberName;

    private readonly SyncRef<Slot> _body;

    private const int MaxRows = 512;
    // lists at or under this render inline, bigger ones start folded
    private const int AutoCollapseThreshold = 20;
    private const int WeightsPerPage = 16;
    private readonly Sync<int> _weightPage = new();
    private readonly Sync<string> _weightQuery = new("");
    private readonly SyncRef<TextInput> _weightSearch = new();
    private int _queryRevision;

    private bool _hooked;
    private bool _listDirty;
    private bool _builtOnce;
    private bool _lastBuiltExpanded;
    private int _builtCount;

    public CollectionEditor()
    {
        TargetList = new SyncRef<IWorldElement>(this);
        Expanded = new Sync<bool>(this, false);
        MemberName = new Sync<string>(this, "");
        _body = new SyncRef<Slot>(this);
        Expanded.MarkUiState();
        _weightPage.MarkUiState();
        _weightQuery.MarkUiState();
    }

    private ISyncList? List => TargetList.Target as ISyncList;

    // editable only when values parse from text and the field is public component data, not internal state
    private ISyncArray? EditableArray => TargetList.Target is ISyncArray array && ArrayValueEditor.CanEdit(array.ElementType)
        && ResolveFieldInfo() is { IsPublic: true } ? array : null;

    // declaring field so elements inherit its editor attributes
    // resolved from the worker's member table by identity, never by name
    private FieldInfo? ResolveFieldInfo()
    {
        if (TargetList.Target is not SyncElement element || element.Parent is not Worker worker)
            return null;
        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            if (ReferenceEquals(worker.GetSyncMember(i), element))
                return worker.GetSyncMemberFieldInfo(i);
        }
        return null;
    }

    // owning worker, only if it names its elements
    private ICustomMemberNameSource? ResolveNameSource()
    {
        IWorldElement? node = (TargetList.Target as SyncElement)?.Parent;
        while (node is SyncElement element)
            node = element.Parent;
        return node as ICustomMemberNameSource;
    }

    private bool IsLocked => TargetList.Target is SyncElement { IsConfigLocked: true };

    public static bool IsValueCollection(ISyncMember member)
    {
        for (var type = member.GetType(); type != null; type = type.BaseType)
        {
            if (!type.IsGenericType)
                continue;
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(SyncArray<>) || definition == typeof(SyncValueDictionary<,>) || definition == typeof(SyncBag<>))
                return true;
        }
        return false;
    }

    public static void Build(ISyncMember member, string name, Slot container, Slot themeContext)
    {
        if (member is not IWorldElement listElement)
            return;

        var wrapper = container.AddSlot(name);
        wrapper.AttachComponent<RectTransform>();
        var wrapperLayout = wrapper.AttachComponent<VerticalLayout>();
        wrapperLayout.Spacing.Value = 2f;
        wrapperLayout.StretchWidth.Value = true;
        wrapperLayout.StretchHeight.Value = false;

        var editor = wrapper.AttachComponent<CollectionEditor>();
        editor.TargetList.Target = listElement;
        editor.MemberName.Value = name;

        var header = InspectorUI.FixedRow(wrapper, "Header", InspectorUI.RowHeight, out var ui, themeContext);
        var headerSource = header.AttachComponent<ReferenceGripSource>();
        headerSource.Target.Target = listElement;

        InspectorUI.MemberChip(ui, EditorRowBuilder.MemberKindColor(member, driven: false), headerSource);

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var label = ui.Text($"{name} (list):", InspectorUI.FontSize, InspectorUI.TextColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();

        if (member is SyncElement { Parent: SkinnedMeshRenderer renderer }
            && ReferenceEquals(member, renderer.BlendShapeWeights))
            editor.BuildWeightSearch(ui);

        // a list that's really a curve opens as a curve too
        if (member is SyncElement { Parent: Component owner } && CurveSources.CurveMemberFor(owner, member) != null)
        {
            ui.PushStyle();
            ui.TextColor(InspectorUI.AccentColor);
            InspectorUI.RelayButton(ui, editor, "curve", InspectorLocale.ListCurve, 72f);
            ui.PopStyle();
        }

        var body = wrapper.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        var bodyLayout = body.AttachComponent<VerticalLayout>();
        bodyLayout.Spacing.Value = 2f;
        bodyLayout.StretchWidth.Value = true;
        bodyLayout.StretchHeight.Value = false;
        editor._body.Target = body;

        editor.HookListEvents();
    }

    public override void OnStart()
    {
        base.OnStart();
        HookListEvents();
    }

    public override void OnDestroy()
    {
        UnhookListEvents();
        base.OnDestroy();
    }

    private void HookListEvents()
    {
        if (_hooked)
            return;
        var target = TargetList.Target;
        if (target == null)
            return;
        _hooked = true;
        if (target is ISyncList list)
        {
            list.ElementsAdded += OnListElements;
            list.ElementsRemoved += OnListElements;
            list.ListCleared += OnListCleared;
        }
        else if (target is ISyncArray array)
        {
            array.ArrayChanged += OnArrayChanged;
        }
        else if (target is IChangeable changeable)
        {
            changeable.Changed += OnCollectionChanged;
        }
    }

    private void UnhookListEvents()
    {
        if (!_hooked)
            return;
        _hooked = false;
        var target = TargetList.Target;
        if (target is ISyncList list)
        {
            list.ElementsAdded -= OnListElements;
            list.ElementsRemoved -= OnListElements;
            list.ListCleared -= OnListCleared;
        }
        else if (target is ISyncArray array)
        {
            array.ArrayChanged -= OnArrayChanged;
        }
        else if (target is IChangeable changeable)
        {
            changeable.Changed -= OnCollectionChanged;
        }
    }

    // list events fire mid-mutation, flag here and rebuild in OnChanges
    private void OnListElements(ISyncList list, int index, int count)
    {
        _listDirty = true;
        MarkChangeDirty();
    }

    private void OnListCleared(ISyncList list)
    {
        _listDirty = true;
        MarkChangeDirty();
    }

    // a row with an editor shows new values itself, rebuilding would yank the text field mid-typing
    // read-only rows have nothing else to follow the value
    private void OnArrayChanged(ISyncArray array)
    {
        if (EditableArray != null && array.Count == _builtCount)
            return;
        _listDirty = true;
        MarkChangeDirty();
    }

    private void OnCollectionChanged(IChangeable changeable)
    {
        _listDirty = true;
        MarkChangeDirty();
    }

    // small lists ignore the fold state, only big ones use it
    private bool EffectiveExpanded()
        => CollectionCount() <= AutoCollapseThreshold || Expanded.Value;

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);

        var body = _body.Target;
        if (body == null || body.IsDestroyed)
            return;

        bool expanded = EffectiveExpanded();
        bool pageChanged = _weightPage.GetWasChangedAndClear() | _weightQuery.GetWasChangedAndClear();
        if (!_builtOnce || _listDirty || expanded != _lastBuiltExpanded || pageChanged)
        {
            _builtOnce = true;
            _listDirty = false;
            _lastBuiltExpanded = expanded;
            RebuildBody(body, expanded);
        }
    }

    private int CollectionCount()
    {
        var target = TargetList.Target;
        if (target is ISyncList list)
            return list.Count;
        if (target == null)
            return 0;
        // flat value collections have Count but no shared interface
        var property = target.GetType().GetProperty("Count");
        return property?.GetValue(target) is int n ? n : 0;
    }

    private void RebuildBody(Slot body, bool expanded)
    {
        body.DestroyChildren();

        var target = TargetList.Target;
        if (target == null)
            return;

        int total = CollectionCount();
        _builtCount = total;

        bool locked = IsLocked;
        var names = ResolveNameSource();
        bool fixedShape = target is ISyncMember collection && names?.OwnsCollectionShape(collection) == true;
        var fieldInfo = ResolveFieldInfo();

        if (!expanded)
        {
            BuildActionRow(body, "ShowRow", InspectorLocale.ListShow(total), "toggle");
            if ((target is ISyncList || EditableArray is { CanResize: true }) && !locked && !fixedShape)
                BuildActionRow(body, "AddRow", InspectorLocale.ListAdd, "add");
            return;
        }

        if (target is ISyncList list)
        {
            if (fixedShape && names is SkinnedMeshRenderer renderer && (total > AutoCollapseThreshold || !string.IsNullOrEmpty(_weightQuery.Value)))
            {
                BuildWeightPage(body, list, renderer, fieldInfo);
                return;
            }
            // cap counts rows not entries, an entry with several members takes a row per member
            int shown = 0;
            for (int rows = 0; shown < total && rows < MaxRows; shown++)
            {
                var element = list.GetElement(shown);
                BuildElementRow(body, shown, element, locked || fixedShape, fieldInfo, names?.GetMemberName(element));
                rows += EditorRowBuilder.RowCount(element);
            }
            if (total > shown)
                BuildNoteRow(body, InspectorLocale.ListMore(total - shown));
            if (locked)
                BuildNoteRow(body, InspectorLocale.ListHostConfigured);
            else if (!fixedShape)
                BuildActionRow(body, "AddRow", InspectorLocale.ListAdd, "add");
            return;
        }

        if (EditableArray is { } array)
        {
            int shown = System.Math.Min(total, MaxRows);
            bool fixedRows = locked || fixedShape || !array.CanResize;
            for (int i = 0; i < shown; i++)
                BuildArrayRow(body, i, array, fixedRows);
            if (total > shown)
                BuildNoteRow(body, InspectorLocale.ListMore(total - shown));
            if (!fixedRows)
                BuildActionRow(body, "AddRow", InspectorLocale.ListAdd, "add");
            return;
        }

        if (target is IEnumerable enumerable)
        {
            int index = 0;
            foreach (var value in enumerable)
            {
                if (index >= MaxRows)
                    break;
                BuildValueRow(body, index, value);
                index++;
            }
            if (total > MaxRows)
                BuildNoteRow(body, InspectorLocale.ListMore(total - MaxRows));
        }
    }

    private void BuildWeightSearch(UIBuilder ui)
    {
        ui.PushStyle().FlexibleWidth(1f);
        var input = InspectorUI.CreateTextInput(ui, "ShapeSearch");
        ui.PopStyle();
        input.Text.MarkUiState();
        input.MaxLength.Value = 96;
        input.SubmitOnEnter.Value = true;
        LocaleTextRegistry.Bind(input.Placeholder, "Inspector.Shapes.Search".AsLocale("Find blendshape"));
        input.SetChangeAction(OnWeightSearch);
        input.SetSubmitAction(OnWeightSearch);
        _weightSearch.Target = input;
        InspectorUI.RelayButton(ui, this, "clearweights", "×", 34f);
    }

    [SyncMethod]
    public void OnWeightSearch(TextInput input, string text)
    {
        if (input != _weightSearch.Target || input == null)
            return;
        int revision = ++_queryRevision;
        var actor = InspectorAccessView.Actor(World);
        World.RunInUpdates(8, () =>
        {
            if (IsDestroyed || revision != _queryRevision || input.IsDestroyed || input.Text.Value != text
                || actor == null || actor.IsDestroyed || InspectorAccessView.Refuses(TargetList.Target, actor))
                return;
            _weightQuery.Value = text?.Trim() ?? "";
            _weightPage.Value = 0;
            Expanded.Value = true;
        });
    }

    // Only the visible page subscribes to live face weights. Keep the mesh index for edits, drives and undo.
    private void BuildWeightPage(Slot body, ISyncList weights, SkinnedMeshRenderer renderer, FieldInfo? fieldInfo)
    {
        string query = _weightQuery.Value ?? "";
        List<int>? matches = null;
        if (query.Length > 0)
        {
            matches = new List<int>();
            for (int i = 0; i < weights.Count; i++)
                if (renderer.BlendShapeName(i)?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                    matches.Add(i);
        }

        int count = matches?.Count ?? weights.Count;
        int pages = System.Math.Max(1, (count + WeightsPerPage - 1) / WeightsPerPage);
        int page = System.Math.Clamp(_weightPage.Value, 0, pages - 1);
        int first = page * WeightsPerPage;
        int end = System.Math.Min(first + WeightsPerPage, count);
        InspectorUI.FixedRow(body, "WeightPage", InspectorUI.RowHeight, out var ui, Slot);
        if (pages > 1)
            InspectorUI.RelayButton(ui, this, $"weights:{(page + pages - 1) % pages}", "<", 44f);
        ui.PushStyle().FlexibleWidth(1f);
        var range = count == 0
            ? "Inspector.Shapes.Empty".AsLocale("No matching blendshapes")
            : LocaleText.Plain($"{first + 1}–{end} / {count}");
        var label = ui.Text(range, InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        if (pages > 1)
            InspectorUI.RelayButton(ui, this, $"weights:{(page + 1) % pages}", ">", 44f);
        if (weights.Count > AutoCollapseThreshold)
            InspectorUI.RelayButton(ui, this, "toggle", "Inspector.Shapes.Fold".AsLocale("Fold"), 72f);
        for (int i = first; i < end; i++)
        {
            int index = matches == null ? i : matches[i];
            BuildElementRow(body, index, weights.GetElement(index), true, fieldInfo, renderer.BlendShapeName(index));
        }
    }

    private void BuildElementRow(Slot body, int index, ISyncMember element, bool fixedControls, FieldInfo? fieldInfo, string? name)
    {
        if (EditorRowBuilder.IsComposite(element))
        {
            BuildCompositeRow(body, index, element, fixedControls, name);
            return;
        }

        // a shader property with a picture, a matrix or an array needs more than one line
        float height = element is Lumora.Core.Components.Assets.ShaderUniformParam param
            ? ShaderUniformParamEditor.Height(param) : InspectorUI.RowHeight;
        var row = InspectorUI.FixedRow(body, $"E{index}", height, out var ui, Slot);
        // a meshs own shape weight can be held by a face part or a drive so it gets the member rows menu and driven tint
        // the tint goes on before the editor, the editor binds its box to it while building - xlinka
        var shape = element is IWorldElement held && TargetList.Target is ISyncMember shapes
            && ResolveNameSource()?.OwnsCollectionShape(shapes) == true ? held : null;
        if (shape != null)
            BuildRowActions(ui, row, shape);
        var label = string.IsNullOrEmpty(name) ? BuildIndexLabel(ui, index) : BuildNameLabel(ui, name);
        // the label is the element's pull spot, plain text so a press on the editor next to it never pops a card
        if (element is IWorldElement elementRef)
        {
            var source = row.AttachComponent<ReferenceGripSource>();
            source.Target.Target = elementRef;
            source.GrabArea.Target = label;
        }
        if (shape != null)
        {
            var tint = row.AttachComponent<MemberStateTint>();
            tint.TargetMember.Target = shape;
            tint.Label.Target = label.GetComponent<Text>();
            tint.BaseColor.Value = InspectorUI.MutedColor;
        }

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var editorArea = ui.Next("Editor");
        var areaLayout = editorArea.AttachComponent<HorizontalLayout>();
        areaLayout.Spacing.Value = 4f;
        areaLayout.StretchHeight.Value = true;
        ui.DescendInto(editorArea);
        EditorRowBuilder.BuildEditor(element, fieldInfo, ui, editorArea);
        ui.Ascend();
        ui.PopStyle();

        if (!fixedControls)
            BuildElementControls(ui, index);
    }

    private static void BuildRowActions(UIBuilder ui, Slot row, IWorldElement element)
    {
        var actions = row.AttachComponent<MemberActionsRelay>();
        actions.TargetMember.Target = element;
        ui.PushStyle();
        ui.MinWidth(InspectorUI.ActionsWidth);
        ui.PreferredWidth(InspectorUI.ActionsWidth);
        ui.FlexibleWidth(0f);
        ui.TextColor(InspectorUI.MutedColor);
        ui.Button("…", actions.OnActionsPressed);
        ui.PopStyle();
    }

    private void BuildCompositeRow(Slot body, int index, ISyncMember element, bool fixedControls, string? name)
    {
        var row = InspectorUI.FixedRow(body, $"E{index}", InspectorUI.RowHeight, out var ui, Slot);
        var label = string.IsNullOrEmpty(name) ? BuildIndexLabel(ui, index) : BuildNameLabel(ui, name);
        if (element is IWorldElement elementRef)
        {
            var source = row.AttachComponent<ReferenceGripSource>();
            source.Target.Target = elementRef;
            source.GrabArea.Target = label;
        }

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var kind = ui.Text(EditorRowBuilder.NiceTypeName(element.GetType()), InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(kind.RectTransform!);
        kind.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        kind.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();

        if (!fixedControls)
            BuildElementControls(ui, index);

        EditorRowBuilder.BuildCompositeMembers(element, body, Slot);
    }

    private void BuildArrayRow(Slot body, int index, ISyncArray array, bool fixedControls)
    {
        InspectorUI.FixedRow(body, $"V{index}", InspectorUI.RowHeight, out var ui, Slot);
        BuildIndexLabel(ui, index);

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var editorArea = ui.Next("Editor");
        var areaLayout = editorArea.AttachComponent<HorizontalLayout>();
        areaLayout.StretchHeight.Value = true;
        ui.DescendInto(editorArea);
        editorArea.AttachComponent<ArrayValueEditor>().Setup(array, index, ui);
        ui.Ascend();
        ui.PopStyle();

        if (!fixedControls)
            BuildElementControls(ui, index);
    }

    private void BuildElementControls(UIBuilder ui, int index)
    {
        ui.PushStyle();
        ui.TextColor(InspectorUI.AccentColor);
        InspectorUI.RelayButton(ui, this, $"up:{index}", "↑", 24f);
        InspectorUI.RelayButton(ui, this, $"down:{index}", "↓", 24f);
        ui.PopStyle();

        ui.PushStyle();
        ui.TextColor(InspectorUI.DangerColor);
        InspectorUI.RelayButton(ui, this, $"remove:{index}", "X", 26f);
        ui.PopStyle();
    }

    private void BuildValueRow(Slot body, int index, object? value)
    {
        InspectorUI.FixedRow(body, $"V{index}", InspectorUI.RowHeight, out var ui, Slot);

        BuildIndexLabel(ui, index);

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(PrimitiveEditor.FormatValue(value), InspectorUI.FontSize, InspectorUI.TextColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    // same fixed label column as a member row so sliders line up with the rows around it
    private static Slot BuildNameLabel(UIBuilder ui, string name)
    {
        ui.PushStyle();
        ui.MinWidth(150f);
        ui.PreferredWidth(190f);
        ui.FlexibleWidth(0f);
        var label = ui.Text($"{name}:", InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        return label.Slot;
    }

    private static Slot BuildIndexLabel(UIBuilder ui, int index)
    {
        ui.PushStyle();
        ui.MinWidth(34f);
        ui.PreferredWidth(34f);
        ui.FlexibleWidth(0f);
        var indexLabel = ui.Text($"{index}:", InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(indexLabel.RectTransform!);
        indexLabel.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
        indexLabel.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        return indexLabel.Slot;
    }

    private void BuildActionRow(Slot body, string rowName, in Lumora.Core.Localization.LocaleText label, string action)
    {
        InspectorUI.FixedRow(body, rowName, InspectorUI.RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.TextColor(InspectorUI.AccentColor);
        InspectorUI.RelayButton(ui, this, action, label, 0f);
        ui.PopStyle();
    }

    private void BuildNoteRow(Slot body, in Lumora.Core.Localization.LocaleText note)
    {
        InspectorUI.FixedRow(body, "Note", 24f, out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(in note, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    // action strings: "toggle" (unfold a big list), "add", "remove:<index>", "up:<index>"/"down:<index>" (reorder)
    // structural edits are one undo step each, element VALUE edits undo through the normal editor paths
    public void HandleInspectorAction(string argument)
    {
        if (InspectorAccessView.Refuses(TargetList.Target, InspectorAccessView.Actor(World)))
            return;
        if (argument == "toggle")
        {
            Expanded.Value = !Expanded.Value;
            return;
        }
        if (_weightSearch.Target is { IsDestroyed: false } search)
        {
            if (argument == "clearweights")
            {
                ++_queryRevision;
                search.Text.Value = _weightQuery.Value = "";
                _weightPage.Value = 0;
                return;
            }
            if (argument.StartsWith("weights:", StringComparison.Ordinal)
                && int.TryParse(argument.AsSpan(8), out int page) && page >= 0 && page < CollectionCount())
            {
                _weightPage.Value = page;
                return;
            }
        }
        if (argument == "curve")
        {
            if (TargetList.Target is SyncElement { Parent: Component owner } element
                && CurveSources.CurveMemberFor(owner, element) is { } curveMember)
                CurveStudioPanel.Open(owner, curveMember);
            return;
        }
        // rows are gone, only reached by a relay that outlived a mid-session lock or was built before the owner
        // started naming the list
        if (IsLocked || (TargetList.Target is ISyncMember collection && ResolveNameSource()?.OwnsCollectionShape(collection) == true))
            return;
        if (EditableArray is { } array)
        {
            HandleArrayAction(array, argument);
            return;
        }
        if (argument == "add")
        {
            InspectorUndo.Record(this, ListElementUndoBatch.Add(List, out _, MarkListDirty));
            return;
        }
        if (argument.StartsWith("remove:", StringComparison.Ordinal) && int.TryParse(argument[7..], out int index))
        {
            InspectorUndo.Record(this, ListElementUndoBatch.Remove(List, index, MarkListDirty));
            return;
        }
        if (argument.StartsWith("up:", StringComparison.Ordinal) && int.TryParse(argument[3..], out int upIndex))
        {
            MoveElement(upIndex, upIndex - 1);
            return;
        }
        if (argument.StartsWith("down:", StringComparison.Ordinal) && int.TryParse(argument[5..], out int downIndex))
        {
            MoveElement(downIndex, downIndex + 1);
        }
    }

    // array values are plain data, no element identity to keep or restore on undo
    private void HandleArrayAction(ISyncArray array, string argument)
    {
        if (argument == "add")
        {
            if (array.CanResize)
                array.AddDefault();
        }
        else if (argument.StartsWith("remove:", StringComparison.Ordinal) && int.TryParse(argument[7..], out int removeIndex))
        {
            if (array.CanResize && removeIndex >= 0 && removeIndex < array.Count)
                array.RemoveAt(removeIndex);
        }
        else if (argument.StartsWith("up:", StringComparison.Ordinal) && int.TryParse(argument[3..], out int upIndex))
        {
            array.Swap(upIndex, upIndex - 1);
        }
        else if (argument.StartsWith("down:", StringComparison.Ordinal) && int.TryParse(argument[5..], out int downIndex))
        {
            array.Swap(downIndex, downIndex + 1);
        }
        MarkListDirty();
    }

    private void MoveElement(int from, int to)
    {
        var batch = ListElementUndoBatch.Move(List, from, to, MarkListDirty);
        if (batch == null)
            return;
        InspectorUndo.Record(this, batch);
        MarkListDirty();
    }

    // a value-swap reorder fires no list event and a focused TextInput later commits stale text over the swap, ffs
    // the rebuild tears the focused editor down
    internal void MarkListDirty()
    {
        if (IsDestroyed)
            return;
        _listDirty = true;
        MarkChangeDirty();
    }
}
