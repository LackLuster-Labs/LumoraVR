// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// unknown structs expand into path addressed fields, dispatch goes by member kind then value type
public static class EditorRowBuilder
{
    private const int MaxStructDepth = 2;

    public static void Build(ISyncMember member, string name, FieldInfo? fieldInfo, Slot container, Slot themeContext)
    {
        if (member is ISyncList || CollectionEditor.IsValueCollection(member))
        {
            CollectionEditor.Build(member, name, container, themeContext);
            return;
        }

        if (IsComposite(member))
        {
            BuildComposite(member, name, container, themeContext);
            return;
        }

        // texture refs get a taller row so the preview is a real THUMBNAIL block with info lines
        float rowHeight = IsTextureRef(member) ? 96f : InspectorUI.RowHeight;
        var row = InspectorUI.FixedRow(container, name, rowHeight, out var ui, themeContext);

        // the chip pulls a card for the member itself, for drive/ref targets to consume
        ReferenceGripSource? proxySource = null;
        if (member is IWorldElement memberElement)
        {
            proxySource = row.AttachComponent<ReferenceGripSource>();
            proxySource.Target.Target = memberElement;
        }

        bool driven = IsDriven(member);
        InspectorUI.MemberChip(ui, MemberKindColor(member, driven), proxySource);

        if (member is IWorldElement actionTarget)
        {
            var actions = row.AttachComponent<MemberActionsRelay>();
            actions.TargetMember.Target = actionTarget;
            Dots(ui, actions);
        }

        // FIXED label width so the editor always gets ALL the remaining row width
        ui.PushStyle();
        ui.MinWidth(InspectorUI.LabelMinWidth);
        ui.PreferredWidth(InspectorUI.LabelWidth);
        ui.FlexibleWidth(0f);
        var label = ui.Text(name, InspectorUI.FontSize, driven ? InspectorUI.DrivenColor : InspectorUI.LabelColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();

        // live drive/link state on the label, a build-time tint goes stale as drives attach/detach
        if (member is IWorldElement stateTarget)
        {
            var tint = row.AttachComponent<MemberStateTint>();
            tint.TargetMember.Target = stateTarget;
            tint.Label.Target = label;
            tint.BaseColor.Value = InspectorUI.LabelColor;
            if (proxySource?.GrabArea.Target?.GetComponent<GripPill>() is { } chip)
            {
                tint.ChipTint.Target = chip.Tint;
                tint.ChipBaseColor.Value = MemberKindColor(member, driven: false);
            }
        }

        // the address of a texture or lightmap stands for the picture, a grip on its name pulls the picture out as a
        // card. the chip still pulls the field and the text box its value - xlinka
        if (PictureAt(member) is { } picture)
        {
            var pull = label.Slot.AttachComponent<PictureSource>();
            pull.Target.Target = picture;
            pull.Area.Target = label.Slot;
        }
        else if (member is IField valueField && member is not ISyncRef && ValueCardConversion.CanCarry(valueField.ValueType))
            label.Slot.AttachComponent<ValueGripSource>().Target.Target = valueField;

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var editorArea = ui.Next("Editor");
        // single-child containers need a layout or the bloody child sits as a default 100x100 chunk
        var areaLayout = editorArea.AttachComponent<Helio.UI.Layout.HorizontalLayout>();
        areaLayout.StretchHeight.Value = true;
        ui.DescendInto(editorArea);
        BuildEditor(member, fieldInfo, ui, editorArea);
        ui.Ascend();
        ui.PopStyle();
    }

    private const float CompositeIndent = 18f;

    private static readonly ConcurrentDictionary<Type, FieldInfo[]> CompositeFieldCache = new();

    internal static bool IsComposite(ISyncMember member)
        => member is not (IField or ISyncRef or ISyncList or Lumora.Core.Components.Assets.ShaderUniformParam)
           && !CollectionEditor.IsValueCollection(member)
           && CompositeFields(member.GetType()).Length > 0;

    private static FieldInfo[] CompositeFields(Type type) => CompositeFieldCache.GetOrAdd(type, static t =>
        t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(f => typeof(ISyncMember).IsAssignableFrom(f.FieldType) && f.GetCustomAttribute<HideInInspectorAttribute>() == null)
            .ToArray());

    internal static int RowCount(ISyncMember member)
        => IsComposite(member) ? 1 + CompositeFields(member.GetType()).Length : 1;

    // the member menu, its own backing drawn as the dots so the row has no slot for them
    internal static void Dots(UIBuilder ui, MemberActionsRelay actions)
    {
        ui.PushStyle();
        ui.MinWidth(InspectorUI.ActionsWidth);
        ui.PreferredWidth(InspectorUI.ActionsWidth);
        ui.FlexibleWidth(0f);
        var slot = ui.Next("Actions");
        ui.PopStyle();
        var button = InspectorLook.MarkButton(slot, "more", 15f, InspectorLook.Dots, InspectorLook.Ink, InspectorUI.AccentColor);
        button.SetAction(actions.OnActionsPressed);
    }

    private static void BuildComposite(ISyncMember member, string name, Slot container, Slot themeContext)
    {
        var header = InspectorUI.FixedRow(container, name, InspectorUI.RowHeight, out var ui, themeContext);
        ReferenceGripSource? source = null;
        if (member is IWorldElement element)
        {
            source = header.AttachComponent<ReferenceGripSource>();
            source.Target.Target = element;
        }
        InspectorUI.MemberChip(ui, MemberKindColor(member, driven: false), source);

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var label = ui.Text(name, InspectorUI.FontSize, InspectorUI.LabelColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();

        BuildCompositeMembers(member, container, themeContext);
    }

    // member rows indented under the row naming the composite
    // a list inside one takes the normal list path, so entries can hold entries
    internal static void BuildCompositeMembers(ISyncMember composite, Slot container, Slot themeContext)
    {
        var body = container.AddSlot("Members");
        body.AttachComponent<RectTransform>();
        var layout = body.AttachComponent<Helio.UI.Layout.VerticalLayout>();
        layout.Spacing.Value = 2f;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        layout.PaddingLeft.Value = CompositeIndent;

        foreach (var field in CompositeFields(composite.GetType()))
        {
            if (field.GetValue(composite) is ISyncMember member)
                Build(member, field.Name, field, body, themeContext);
        }
    }

    // not IsDrivable, thats the fucking may-be-driven capability flag, true unless MarkNonDrivable -xlinka
    private static bool IsDriven(ISyncMember member)
        => member is ILinkable linkable && !linkable.IsDestroyed && linkable.IsDriven;

    // chip tint by member kind, driven magenta, refs purple, lists green, fields blue
    internal static color MemberKindColor(ISyncMember member, bool driven)
    {
        if (driven)
            return InspectorUI.DrivenColor;
        return member switch
        {
            ISyncRef => InspectorUI.AccentColor,
            ISyncList => InspectorUI.AxisYColor,
            IField => InspectorUI.AxisZColor,
            _ => InspectorUI.MutedColor,
        };
    }

    private static Component? PictureAt(ISyncMember member)
    {
        if (member is not Sync<Uri> || ElementInspector.OwnerOf(member as IWorldElement).Component is not { } owner
            || owner is not Lumora.Core.Assets.IUrlAssetProvider
            || owner is not (Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.TextureAsset> or Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.LightmapAsset>))
            return null;
        return ReferenceEquals(owner.TryGetField("URL"), member) ? owner : null;
    }

    private static bool IsTextureRef(ISyncMember member)
    {
        var type = member.GetType();
        return type.IsGenericType
            && type.GetGenericTypeDefinition() == typeof(Lumora.Core.Assets.AssetRef<>)
            && type.GetGenericArguments()[0] == typeof(Lumora.Core.Assets.TextureAsset);
    }

    // internal so the list editor sends each ELEMENT through the same path as a top-level member
    // ref element gets the full ref row, float element the text field
    internal static void BuildEditor(ISyncMember member, FieldInfo? fieldInfo, UIBuilder ui, Slot editorSlot)
    {
        switch (member)
        {
            case Lumora.Core.Components.Assets.ShaderUniformParam param:
                ShaderUniformParamEditor.BuildInlineEditor(param, ui, editorSlot);
                return;

            case SyncPlayback playback:
                Attach<PlaybackEditor>(editorSlot).Setup(playback, ui);
                return;

            case ISyncRef when member is IField textureField && IsTextureRef(member):
                Attach<TextureEditor>(editorSlot).Setup(textureField, "", ui);
                return;

            case ISyncRef syncRef when member is IField refField:
                Attach<ReferenceEditor>(editorSlot).Setup(refField, "", ui);
                return;

            case IField field:
                BuildFieldEditor(field, field.ValueType, "", fieldInfo, ui, editorSlot, 0);
                return;

            case ISyncList list:
                // only NESTED collections land here, an element thats itself a list, top-level ones take the section
                // path in Build
                ui.Text($"(list, {list.Count} items)", InspectorUI.FontSize, InspectorUI.MutedColor);
                return;

            default:
                ui.Text($"({member.GetType().Name})", InspectorUI.FontSize, InspectorUI.MutedColor);
                return;
        }
    }

    private static void BuildFieldEditor(IField field, Type type, string path, FieldInfo? fieldInfo, UIBuilder ui, Slot editorSlot, int depth)
    {
        if (type == typeof(bool))
        {
            Attach<BoolEditor>(editorSlot).Setup(field, path, ui);
            return;
        }
        if (type.IsEnum)
        {
            Attach<EnumEditor>(editorSlot).Setup(field, path, ui);
            return;
        }
        if (type == typeof(color) || type == typeof(colorHDR))
        {
            Attach<ColorEditor>(editorSlot).Setup(field, path, ui);
            return;
        }
        if (type == typeof(floatQ))
        {
            Attach<RotationEditor>(editorSlot).Setup(field, path, ui);
            return;
        }
        // a nullable is a has-a-value toggle plus the value's own editor, never the box's hasValue and value as rows
        if (Nullable.GetUnderlyingType(type) is { } held)
        {
            ui.HorizontalLayout(InspectorUI.ColumnSpacing);
            ui.PushStyle();
            ui.MinWidth(InspectorUI.RowHeight);
            ui.PreferredWidth(InspectorUI.RowHeight);
            ui.FlexibleWidth(0f);
            var toggleSlot = ui.Next("HasValue");
            toggleSlot.AttachComponent<Helio.UI.Layout.HorizontalLayout>();
            ui.DescendInto(toggleSlot);
            Attach<OptionalEditor>(toggleSlot).Setup(field, path, ui);
            ui.Ascend();
            ui.PopStyle();
            ui.PushStyle();
            ui.FlexibleWidth(1f);
            var valueSlot = ui.Next("Value");
            valueSlot.AttachComponent<Helio.UI.Layout.HorizontalLayout>();
            ui.DescendInto(valueSlot);
            BuildFieldEditor(field, held, string.IsNullOrEmpty(path) ? "value" : path + ".value", fieldInfo, ui, valueSlot, depth);
            ui.Ascend();
            ui.PopStyle();
            ui.Ascend();
            return;
        }
        if (IsNumeric(type) && fieldInfo?.GetCustomAttribute<RangeAttribute>() is { } range)
        {
            var slider = Attach<SliderEditor>(editorSlot);
            slider.Min.Value = range.Min;
            slider.Max.Value = range.Max;
            slider.WholeNumbers.Value = IsInteger(type);
            slider.Format.Value = range.TextFormat ?? "";
            slider.Soft.Value = range.Soft;
            slider.Setup(field, path, ui);
            return;
        }
        if (IsTextEditable(type))
        {
            Attach<PrimitiveEditor>(editorSlot).Setup(field, path, ui);
            return;
        }

        // compound struct, one leaf editor per instance field by dotted path, sharing the row width equally
        if (type.IsValueType && depth < MaxStructDepth)
        {
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (fields.Length > 0 && fields.Length <= 6)
            {
                // an empty editor slot with its own row layout takes the lanes itself, a wrapper between them is a
                // slot per row for nothing
                var lanes = ReferenceEquals(ui.Root, editorSlot) && editorSlot.ChildCount == 0
                    ? editorSlot.GetComponent<Helio.UI.Layout.HorizontalLayout>() : null;
                if (lanes != null)
                {
                    lanes.Spacing.Value = InspectorUI.ColumnSpacing;
                    lanes.StretchHeight.Value = true;
                }
                else
                {
                    ui.HorizontalLayout(InspectorUI.ColumnSpacing);
                }
                foreach (var structField in fields)
                {
                    ui.PushStyle();
                    ui.FlexibleWidth(1f);
                    var leafSlot = ui.Next(structField.Name);
                    // the leaf layout is load-bearing, without it the input slot gets no layout element and sits as
                    // the default centered chunk
                    // ballooning way past its 30px row and over the neighbours like shit -xlinka
                    leafSlot.AttachComponent<Helio.UI.Layout.HorizontalLayout>();
                    ui.DescendInto(leafSlot);
                    string leafPath = string.IsNullOrEmpty(path) ? structField.Name : path + "." + structField.Name;
                    BuildFieldEditor(field, structField.FieldType, leafPath, null, ui, leafSlot, depth + 1);
                    ui.Ascend();
                    ui.PopStyle();
                }
                if (lanes == null)
                    ui.Ascend();
                return;
            }
        }

        ui.Text($"({NiceTypeName(type)})", InspectorUI.FontSize, InspectorUI.MutedColor);
    }

    private static T Attach<T>(Slot slot) where T : Component, new() => slot.AttachComponent<T>();

    private static bool IsNumeric(Type type)
        => type == typeof(float) || type == typeof(double) || type == typeof(int) || type == typeof(uint)
        || type == typeof(long) || type == typeof(ulong) || type == typeof(short) || type == typeof(ushort)
        || type == typeof(byte) || type == typeof(sbyte) || type == typeof(decimal);

    private static bool IsInteger(Type type)
        => type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong)
        || type == typeof(short) || type == typeof(ushort) || type == typeof(byte) || type == typeof(sbyte);

    private static bool IsTextEditable(Type type)
        => type.IsPrimitive || type == typeof(string) || type == typeof(decimal) || type == typeof(Uri);

    public static string NiceTypeName(Type type) => ComponentLabels.Of(type);
}

public interface ICustomEditorRows
{
    void BuildEditorRows(UIBuilder ui);
}

public static class WorkerInspectorBuilder
{
    public static void BuildMemberRows(Worker worker, Slot container, Slot themeContext, Action<string>? beforeRow = null)
    {
        string? currentGroup = null;
        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            var fieldInfo = worker.GetSyncMemberFieldInfo(i);
            if (fieldInfo?.GetCustomAttribute<HideInInspectorAttribute>() != null)
                continue;
            var member = worker.GetSyncMember(i);
            if (member == null)
                continue;
            var group = fieldInfo?.GetCustomAttribute<GroupAttribute>();
            if (group != null && !string.Equals(group.Name, currentGroup, StringComparison.Ordinal))
            {
                InspectorUI.SectionHeader(container, group.Name.ToUpperInvariant(), themeContext);
                currentGroup = group.Name;
            }
            string name = worker.GetSyncMemberName(i);
            beforeRow?.Invoke(name);
            EditorRowBuilder.Build(member, name, fieldInfo, container, themeContext);
        }
    }

    public static void BuildMethodRows(Component component, Slot container, Slot themeContext)
    {
        BuildTypeSwapRow(component, container, themeContext);

        foreach (var method in component.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (InspectorMethodButton.IsButton(method))
                BuildMethodRow(component, method, method.GetParameters(), container, themeContext);
        }
    }

    private const float ArgumentWidth = 170f;

    private static void BuildMethodRow(Component component, MethodInfo method, ParameterInfo[] parameters, Slot container, Slot themeContext)
    {
        var row = InspectorUI.FixedRow(container, method.Name, InspectorUI.RowHeight, out var ui, themeContext);
        // the chip a graph call comes out of, inspector only buttons get the plain marker
        if (method.GetCustomAttribute<InspectorOnlyAttribute>() == null)
        {
            var pull = row.AttachComponent<MethodProxySource>();
            pull.Target.Target = component;
            pull.Method.Value = method.Name;
            InspectorUI.MemberChip(ui, InspectorUI.AccentColor, pull);
        }
        else
        {
            InspectorUI.MemberChip(ui, InspectorUI.MutedColor, (ReferenceGripSource?)null);
        }
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        ui.TextColor(InspectorUI.AccentColor);
        var names = new string[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
            names[i] = parameters[i].Name ?? $"arg{i}";
        var button = ui.Button($"{method.Name}({string.Join(", ", names)})", null!);
        var relay = button.Slot.AttachComponent<InspectorMethodButton>();
        relay.Target.Target = component;
        relay.MethodName.Value = method.Name;
        button.SetAction(relay.OnPressed);
        var text = button.Slot.GetComponentInChildren<Text>();
        if (text != null)
        {
            InspectorUI.FillParent(text.RectTransform!);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            var rect = text.RectTransform;
            if (rect != null)
                rect.OffsetMin.Value = new Lumora.Core.Math.float2(10f, 0f);
        }
        ui.PopStyle();

        if (parameters.Length == 1)
        {
            ui.PushStyle();
            ui.MinWidth(ArgumentWidth);
            ui.PreferredWidth(ArgumentWidth);
            ui.FlexibleWidth(0f);
            relay.Arguments.Add(BuildArgument(parameters[0], ui));
            ui.PopStyle();
            return;
        }

        foreach (var parameter in parameters)
        {
            InspectorUI.FixedRow(container, parameter.Name ?? "Argument", InspectorUI.RowHeight, out var argumentUi, themeContext);
            argumentUi.PushStyle();
            argumentUi.MinWidth(24f);
            argumentUi.PreferredWidth(24f);
            argumentUi.FlexibleWidth(0f);
            argumentUi.Next("Indent");
            argumentUi.PopStyle();

            argumentUi.PushStyle();
            argumentUi.MinWidth(150f);
            argumentUi.PreferredWidth(166f);
            argumentUi.FlexibleWidth(0f);
            var label = argumentUi.Text($"{parameter.Name}:", InspectorUI.FontSize, InspectorUI.MutedColor);
            InspectorUI.FillParent(label.RectTransform!);
            label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            argumentUi.PopStyle();

            argumentUi.PushStyle();
            argumentUi.FlexibleWidth(1f);
            relay.Arguments.Add(BuildArgument(parameter, argumentUi));
            argumentUi.PopStyle();
        }
    }

    // the value editor gets its own slot with a layout or its input sits as the default centred chunk
    // widths reset inside it so the host's fixed width doesn't stretch every piece of the editor
    private static InspectorMethodArgument BuildArgument(ParameterInfo parameter, UIBuilder ui)
    {
        var host = ui.Next(parameter.Name ?? "Argument");
        var layout = host.AttachComponent<Helio.UI.Layout.HorizontalLayout>();
        layout.StretchHeight.Value = true;
        var argument = host.AttachComponent<InspectorMethodArgument>();
        ui.DescendInto(host);
        ui.PushStyle();
        ui.MinWidth(0f);
        ui.PreferredWidth(0f);
        ui.FlexibleWidth(1f);
        argument.Setup(parameter, ui);
        ui.PopStyle();
        ui.Ascend();
        return argument;
    }

    // only for components that HAVE siblings to swap to, no dead-end row on a one-of-a-kind component
    private static void BuildTypeSwapRow(Component component, Slot container, Slot themeContext)
    {
        if (ComponentTypeSwapUndoBatch.SwapFamily(component.GetType()) == null)
            return;

        InspectorUI.FixedRow(container, "SwapType", InspectorUI.RowHeight, out var ui, themeContext);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        ui.TextColor(InspectorUI.AccentColor);
        var button = ui.Button(InspectorLocale.SwapType, null!);
        var relay = button.Slot.AttachComponent<ComponentTypeSwapButton>();
        relay.Target.Target = component;
        button.SetAction(relay.OnPressed);
        var text = button.Slot.GetComponentInChildren<Text>();
        if (text != null)
        {
            InspectorUI.FillParent(text.RectTransform!);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            var rect = text.RectTransform;
            if (rect != null)
                rect.OffsetMin.Value = new Lumora.Core.Math.float2(10f, 0f);
        }
        ui.PopStyle();
    }
}
