// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Localization;

namespace Lumora.Core.Components;

public static class ShaderUniformParamEditor
{
    private static readonly string[] Leaves = { "x", "y", "z", "w" };

    public const float TextureRowHeight = 96f;
    private const float LineHeight = 28f;
    private const float LineSpacing = 2f;
    // entries past this stay reachable through graphs, a thousand rows of fields would drown the panel
    private const int MaxShownEntries = 128;

    private static readonly LocaleText MoreEntries = "Inspector.Shader.MoreEntries".AsLocale("+{0} more entries, set them from a graph");

    // row height the param needs, matrices and arrays get one line per row of numbers
    public static float Height(ShaderUniformParam param)
    {
        if (param.Type.Value == ShaderUniformType.Texture2D && param.ArraySize.Value <= 0)
            return TextureRowHeight;
        int lines = Lines(param);
        return lines <= 1 ? InspectorUI.RowHeight : lines * LineHeight + (lines - 1) * LineSpacing + 6f;
    }

    private static int LinesPerEntry(ShaderUniformType type) => System.Math.Max(1, type.MatrixSize());

    private static int ShownEntries(ShaderUniformParam param) => System.Math.Min(param.ArraySize.Value, MaxShownEntries);

    private static int Lines(ShaderUniformParam param)
    {
        var type = param.Type.Value;
        if (param.ArraySize.Value > 0)
            return ShownEntries(param) * (type.IsTexture() ? 1 : LinesPerEntry(type)) + (param.ArraySize.Value > MaxShownEntries ? 1 : 0);
        return type.MatrixSize() > 0 ? type.MatrixSize() : 1;
    }

    // the authors doc comment over the uniform, for the name's tooltip
    public static string? Doc(ShaderUniformParam param)
    {
        var owner = (param.Parent as Networking.Sync.SyncElement)?.Parent ?? param.Parent;
        return owner is CustomShaderMaterial material ? ShaderUniformDocs.Of(material.Shader.Asset?.Source, param.Name.Value) : null;
    }

    // a resting pointer on the name shows the doc comment, the label does nothing else
    public static void AttachDoc(Text label, ShaderUniformParam param)
    {
        if (Doc(param) is not { Length: > 0 } doc)
            return;
        var tip = label.Slot.AttachComponent<PointerElement>();
        tip.Tip.Value = doc;
    }

    // full inline row content for a param used as a generic list element, "name:" then the value editor
    // the caller supplies the row and its horizontal layout
    public static void BuildInlineEditor(ShaderUniformParam param, UIBuilder ui, Slot editorSlot)
    {
        string name = string.IsNullOrEmpty(param.Name.Value) ? "uniform" : param.Name.Value;

        ui.PushStyle();
        ui.MinWidth(120f);
        ui.PreferredWidth(150f);
        ui.FlexibleWidth(0f);
        var label = ui.Text($"{name}:", InspectorUI.FontSize, InspectorUI.MutedColor);
        InspectorUI.FillParent(label.RectTransform!);
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = Lines(param) > 1 ? TextVerticalAlignment.Top : TextVerticalAlignment.Middle;
        AttachDoc(label, param);
        ui.PopStyle();

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var area = ui.Next("Value");
        var areaLayout = area.AttachComponent<HorizontalLayout>();
        areaLayout.Spacing.Value = 4f;
        areaLayout.StretchHeight.Value = true;
        ui.DescendInto(area);
        BuildValueEditor(area, ui, param);
        ui.Ascend();
        ui.PopStyle();
    }

    // only the value editor for the type, built into an area that already has a horizontal layout. the material panel
    // uses it too
    public static void BuildValueEditor(Slot editorArea, UIBuilder ui, ShaderUniformParam param)
    {
        var type = param.Type.Value;
        if (param.ArraySize.Value > 0)
        {
            BuildArray(ui, param);
            return;
        }
        switch (type)
        {
            case ShaderUniformType.Texture2D:
                editorArea.AttachComponent<TextureEditor>().Setup(param.Texture, "", ui);
                return;

            case ShaderUniformType.TextureCube:
                editorArea.AttachComponent<ReferenceEditor>().Setup(param.Cubemap, "", ui);
                return;

            case ShaderUniformType.Float:
            case ShaderUniformType.Int:
            case ShaderUniformType.UInt:
                if (param.HasRange.Value)
                {
                    var slider = editorArea.AttachComponent<SliderEditor>();
                    slider.Min.Value = param.Range.Value.x;
                    slider.Max.Value = param.Range.Value.y;
                    slider.WholeNumbers.Value = type != ShaderUniformType.Float;
                    slider.Setup(param.Value, "x", ui);
                }
                else
                {
                    editorArea.AttachComponent<PrimitiveEditor>().Setup(param.Value, "x", ui);
                }
                return;

            // flags sit in the lanes as 0 or 1, a box per flag reads and writes them as such
            case ShaderUniformType.Bool:
            case ShaderUniformType.Bool2:
            case ShaderUniformType.Bool3:
            case ShaderUniformType.Bool4:
                BuildLanes(ui, param.Value, type.Lanes(), flags: true);
                return;

            case ShaderUniformType.Vec2:
            case ShaderUniformType.Int2:
            case ShaderUniformType.UInt2:
            case ShaderUniformType.Int3:
            case ShaderUniformType.UInt3:
            case ShaderUniformType.Int4:
            case ShaderUniformType.UInt4:
                BuildLanes(ui, param.Value, type.Lanes(), flags: false);
                return;
            case ShaderUniformType.Vec3:
            case ShaderUniformType.Vec4:
                BuildLanes(ui, param.Value, type.Lanes(), flags: false);
                if (param.IsColor.Value)
                    BuildSwatch(ui, param);
                return;

            case ShaderUniformType.Mat2:
            case ShaderUniformType.Mat3:
            case ShaderUniformType.Mat4:
                BuildLines(ui, LinesPerEntry(type), (lineUi, row) => BuildMatrixRow(lineUi, param, 0, row));
                return;
        }
    }

    // one line per entry, a matrix entry one line per row with the index on its first
    private static void BuildArray(UIBuilder ui, ShaderUniformParam param)
    {
        var type = param.Type.Value;
        int shown = ShownEntries(param);
        int perEntry = type.IsTexture() ? 1 : LinesPerEntry(type);
        int hidden = param.ArraySize.Value - shown;
        BuildLines(ui, shown * perEntry + (hidden > 0 ? 1 : 0), (lineUi, line) =>
        {
            int entry = line / perEntry;
            int row = line % perEntry;
            if (entry >= shown)
            {
                var more = lineUi.Text(MoreEntries.WithArgs(hidden), InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
                InspectorUI.FillParent(more.RectTransform!);
                more.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
                more.VerticalAlignment.Value = TextVerticalAlignment.Middle;
                return;
            }
            BuildIndex(lineUi, row == 0 ? $"[{entry}]" : string.Empty);
            if (type == ShaderUniformType.Texture2D)
            {
                if (entry < param.Textures.Count)
                    lineUi.Root.AttachComponent<ReferenceEditor>().Setup(param.Textures.GetElement(entry), "", lineUi);
                return;
            }
            if (type.MatrixSize() > 0)
            {
                BuildMatrixRow(lineUi, param, entry, row);
                return;
            }
            if (entry < param.Elements.Count)
                BuildLanes(lineUi, param.Elements.GetField(entry), type.Lanes(), flags: type.IsBool());
        });
    }

    // row r of a matrix, the numbers across its columns. Mat2 keeps both columns in one float4, the bigger ones one
    // float4 per column
    private static void BuildMatrixRow(UIBuilder ui, ShaderUniformParam param, int entry, int row)
    {
        var type = param.Type.Value;
        int size = type.MatrixSize();
        for (int column = 0; column < size; column++)
        {
            IField? field;
            string leaf;
            if (type == ShaderUniformType.Mat2)
            {
                field = param.ArraySize.Value > 0
                    ? entry < param.Elements.Count ? param.Elements.GetField(entry) : null
                    : param.Value;
                leaf = Leaves[column * 2 + row];
            }
            else
            {
                int at = entry * type.Columns() + column;
                field = at < param.Elements.Count ? param.Elements.GetField(at) : null;
                leaf = Leaves[row];
            }
            if (field == null)
                continue;
            BuildLeaf(ui, field, leaf, flag: false);
        }
    }

    private static void BuildLanes(UIBuilder ui, IField field, int lanes, bool flags)
    {
        for (int i = 0; i < lanes; i++)
            BuildLeaf(ui, field, Leaves[i], flags);
    }

    private static void BuildLeaf(UIBuilder ui, IField field, string leaf, bool flag)
    {
        ui.PushStyle();
        if (flag)
        {
            ui.MinWidth(InspectorUI.RowHeight);
            ui.PreferredWidth(InspectorUI.RowHeight);
            ui.FlexibleWidth(0f);
        }
        else
            ui.FlexibleWidth(1f);
        var leafSlot = ui.Next(leaf);
        leafSlot.AttachComponent<HorizontalLayout>();
        ui.DescendInto(leafSlot);
        if (flag)
            leafSlot.AttachComponent<FloatToggleEditor>().Setup(field, leaf, ui);
        else
            leafSlot.AttachComponent<PrimitiveEditor>().Setup(field, leaf, ui);
        ui.Ascend();
        ui.PopStyle();
    }

    private static void BuildIndex(UIBuilder ui, string text)
    {
        ui.PushStyle();
        ui.MinWidth(34f);
        ui.PreferredWidth(34f);
        ui.FlexibleWidth(0f);
        var index = ui.Text(text, InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(index.RectTransform!);
        index.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        index.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
    }

    // a column of lines inside the editor area, each line laid out left to right
    private static void BuildLines(UIBuilder ui, int lines, Action<UIBuilder, int> line)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var column = ui.Next("Lines");
        var stack = column.AttachComponent<VerticalLayout>();
        stack.Spacing.Value = LineSpacing;
        stack.StretchWidth.Value = true;
        stack.StretchHeight.Value = false;
        ui.DescendInto(column);
        for (int i = 0; i < lines; i++)
        {
            ui.PushStyle();
            ui.MinHeight(LineHeight);
            ui.PreferredHeight(LineHeight);
            ui.FlexibleHeight(0f);
            var lineSlot = ui.Next("Line" + i);
            var across = lineSlot.AttachComponent<HorizontalLayout>();
            across.Spacing.Value = 4f;
            across.StretchHeight.Value = true;
            across.StretchWidth.Value = false;
            ui.DescendInto(lineSlot);
            line(ui, i);
            ui.Ascend();
            ui.PopStyle();
        }
        ui.Ascend();
        ui.PopStyle();
    }

    private static void BuildSwatch(UIBuilder ui, ShaderUniformParam param)
    {
        ui.PushStyle();
        ui.MinWidth(InspectorUI.RowHeight);
        ui.PreferredWidth(InspectorUI.RowHeight);
        ui.FlexibleWidth(0f);
        var swatchSlot = ui.Next("Swatch");
        var swatch = swatchSlot.AttachComponent<Image>();
        var initial = param.Value.Value;
        swatch.Tint.Value = new Lumora.Core.Math.color(initial.x, initial.y, initial.z, 1f);
        var driver = swatchSlot.AttachComponent<ShaderUniformSwatchDriver>();
        driver.Swatch.Target = swatch;
        driver.Param.Target = param;
        ui.PopStyle();
    }
}
