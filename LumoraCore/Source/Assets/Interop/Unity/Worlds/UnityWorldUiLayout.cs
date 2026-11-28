// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Layout;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// compute fixed grid cells during import because saved child rects can be zero-sized - xlinka
internal static class UnityWorldUiLayout
{
    private const string HorizontalGuid = "30649d3a9faa99c48a7b1166b86bf2a0";
    private const string VerticalGuid = "59f8146938fff824cb5fd77236b75775";
    // the same parts from the older built in library, named by id
    private const long HorizontalId = -405508275;
    private const long VerticalId = 1297475563;

    private static bool Mono(UnityDocument d) => d.ClassId == UnityWorldObjects.MonoBehaviourClass;

    private static bool On(UnityDocument d) => (d["m_Enabled"]?.Int(1) ?? 1) != 0;

    public static bool IsRow(UnityDocument d) => Mono(d) && d["m_ChildForceExpandWidth"] != null && d["m_Spacing"] != null;

    public static bool IsGrid(UnityDocument d) => Mono(d) && d["m_CellSize"] != null && d["m_StartCorner"] != null;

    public static bool IsFitter(UnityDocument d) => Mono(d) && d["m_HorizontalFit"] != null && d["m_VerticalFit"] != null;

    public static bool IsElement(UnityDocument d) => Mono(d) && d["m_IgnoreLayout"] != null && d["m_MinWidth"] != null;

    public static bool IsAspect(UnityDocument d) => Mono(d) && d["m_AspectMode"] != null && d["m_AspectRatio"] != null;

    public static bool IsLayout(UnityDocument d) => IsRow(d) || IsGrid(d) || IsFitter(d) || IsElement(d) || IsAspect(d);

    // across or down, null when the file's part is one we cannot tell
    private static bool? Across(UnityDocument d)
    {
        var script = d["m_Script"]?.Ref ?? default;
        if (string.Equals(script.Guid, HorizontalGuid, StringComparison.OrdinalIgnoreCase) || script.FileId == HorizontalId)
            return true;
        if (string.Equals(script.Guid, VerticalGuid, StringComparison.OrdinalIgnoreCase) || script.FileId == VerticalId)
            return false;
        return null;
    }

    private static UnityDocument? Find(UnityWorldNode? node, Func<UnityDocument, bool> what)
    {
        if (node?.Components == null)
            return null;
        foreach (var d in node.Components)
            if (!d.Stripped && On(d) && what(d))
                return d;
        return null;
    }

    private static UnityDocument? RowOf(UnityWorldNode? node) => Find(node, d => IsRow(d) && Across(d) != null);

    private static bool Ignored(UnityWorldNode node) => Find(node, IsElement) is { } e && (e["m_IgnoreLayout"]?.Int() ?? 0) != 0;

    // whether the row or column over this object sizes it on this axis, false when nothing does
    public static bool Sized(UnityWorldNode node, bool horizontal)
        => RowOf(node.Parent) is { } row && (row[horizontal ? "m_ChildControlWidth" : "m_ChildControlHeight"]?.Int(1) ?? 1) != 0;

    // a layout part on slot, true when it became something of ours
    public static bool Add(UnityWorldNode node, UnityDocument d, Slot slot)
    {
        if (!On(d))
            return IsLayout(d);
        var units = UnityWorldUi.UnitsOf(node);
        if (IsRow(d))
        {
            if (Across(d) is not { } across)
                return false;
            AddRow(d, slot, across, units);
            return true;
        }
        if (IsGrid(d))
        {
            // a grid with a size of its own was laid out child by child already, one that stretches gets ours
            if (!PointAnchored(node))
                AddGrid(d, slot, units);
            return true;
        }
        if (IsFitter(d))
        {
            var fitter = slot.GetComponent<ContentSizeFitter>() ?? slot.AttachComponent<ContentSizeFitter>();
            fitter.HorizontalFit.Value = Fit(d["m_HorizontalFit"]?.Int() ?? 0);
            fitter.VerticalFit.Value = Fit(d["m_VerticalFit"]?.Int() ?? 0);
            return true;
        }
        if (IsElement(d))
        {
            AddElement(node, d, slot);
            return true;
        }
        if (IsAspect(d))
        {
            int mode = d["m_AspectMode"]?.Int() ?? 0;
            if (mode is >= 1 and <= 4)
            {
                var aspect = slot.GetComponent<AspectRatioConstraint>() ?? slot.AttachComponent<AspectRatioConstraint>();
                aspect.AspectRatio.Value = d["m_AspectRatio"]?.Float(1f) ?? 1f;
                aspect.Mode.Value = (AspectRatioConstraint.AspectMode)(mode - 1);
            }
            return true;
        }
        return false;
    }

    private static SizeFit Fit(int value) => value switch { 1 => SizeFit.MinSize, 2 => SizeFit.PreferredSize, _ => SizeFit.Disabled };

    private static void AddRow(UnityDocument d, Slot slot, bool across, float2 units)
    {
        var padding = d["m_Padding"];
        float left = (padding?["m_Left"]?.Float() ?? 0f) * units.x, right = (padding?["m_Right"]?.Float() ?? 0f) * units.x;
        float top = (padding?["m_Top"]?.Float() ?? 0f) * units.y, bottom = (padding?["m_Bottom"]?.Float() ?? 0f) * units.y;
        float spacing = (d["m_Spacing"]?.Float() ?? 0f) * (across ? units.x : units.y);
        bool controlW = (d["m_ChildControlWidth"]?.Int(1) ?? 1) != 0, controlH = (d["m_ChildControlHeight"]?.Int(1) ?? 1) != 0;
        bool expandW = (d["m_ChildForceExpandWidth"]?.Int(1) ?? 1) != 0, expandH = (d["m_ChildForceExpandHeight"]?.Int(1) ?? 1) != 0;
        int alignment = d["m_ChildAlignment"]?.Int() ?? 0;
        // upper left to lower right, three to a row
        var column = (alignment % 3) switch { 1 => LayoutAlignment.Center, 2 => LayoutAlignment.End, _ => LayoutAlignment.Start };
        var row = (alignment / 3) switch { 1 => LayoutAlignment.Center, 2 => LayoutAlignment.End, _ => LayoutAlignment.Start };
        if (across)
        {
            var layout = slot.AttachComponent<HorizontalLayout>();
            layout.PaddingLeft.Value = left;
            layout.PaddingRight.Value = right;
            layout.PaddingTop.Value = top;
            layout.PaddingBottom.Value = bottom;
            layout.Spacing.Value = spacing;
            // ours stretches what it spreads, the file only stretches what it sizes
            layout.ForceExpandWidth.Value = expandW && controlW;
            layout.ForceExpandHeight.Value = expandH && controlH;
            layout.MainAlignment.Value = Main(column);
            layout.CrossAlignment.Value = row;
        }
        else
        {
            var layout = slot.AttachComponent<VerticalLayout>();
            layout.PaddingLeft.Value = left;
            layout.PaddingRight.Value = right;
            layout.PaddingTop.Value = top;
            layout.PaddingBottom.Value = bottom;
            layout.Spacing.Value = spacing;
            layout.ForceExpandWidth.Value = expandW && controlW;
            layout.ForceExpandHeight.Value = expandH && controlH;
            layout.MainAlignment.Value = Main(row);
            layout.CrossAlignment.Value = column;
        }
    }

    private static MainAxisAlignment Main(LayoutAlignment alignment) => alignment switch
    {
        LayoutAlignment.Center => MainAxisAlignment.Center,
        LayoutAlignment.End => MainAxisAlignment.End,
        _ => MainAxisAlignment.Start,
    };

    // a grid that stretches with its parent: ours takes fixed cells left to right from the top, the smaller spacing
    private static void AddGrid(UnityDocument d, Slot slot, float2 units)
    {
        var grid = slot.AttachComponent<GridLayout>();
        var cell = Vector2(d["m_CellSize"], new float2(100f, 100f));
        var spacing = Vector2(d["m_Spacing"], float2.Zero);
        var padding = d["m_Padding"];
        grid.CellSize.Value = cell * units;
        grid.Spacing.Value = MathF.Min(spacing.x * units.x, spacing.y * units.y);
        grid.PaddingLeft.Value = (padding?["m_Left"]?.Float() ?? 0f) * units.x;
        grid.PaddingRight.Value = (padding?["m_Right"]?.Float() ?? 0f) * units.x;
        grid.PaddingTop.Value = (padding?["m_Top"]?.Float() ?? 0f) * units.y;
        grid.PaddingBottom.Value = (padding?["m_Bottom"]?.Float() ?? 0f) * units.y;
    }

    // a layout element's numbers in our units. an axis the row over it does not size is left to the child's own size
    private static void AddElement(UnityWorldNode node, UnityDocument d, Slot slot)
    {
        if ((d["m_IgnoreLayout"]?.Int() ?? 0) != 0)
        {
            if (slot.GetComponent<IgnoreLayout>() == null)
                slot.AttachComponent<IgnoreLayout>();
            return;
        }
        var units = UnityWorldUi.ParentScale(node);
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        bool row = RowOf(node.Parent) != null;
        if (!row || Sized(node, true))
        {
            Set(element.MinWidth, d["m_MinWidth"], units.x);
            Set(element.PreferredWidth, d["m_PreferredWidth"], units.x);
            Set(element.FlexibleWidth, d["m_FlexibleWidth"], 1f);
        }
        if (!row || Sized(node, false))
        {
            Set(element.MinHeight, d["m_MinHeight"], units.y);
            Set(element.PreferredHeight, d["m_PreferredHeight"], units.y);
            Set(element.FlexibleHeight, d["m_FlexibleHeight"], 1f);
        }
        element.PriorityValue.Value = d["m_LayoutPriority"]?.Int(1) ?? 1;
    }

    private static void Set(Sync<float> field, UnityNode? value, float scale)
    {
        float v = value?.Float(-1f) ?? -1f;
        if (v >= 0f)
            field.Value = v * scale;
    }

    // under a row or a column, the size on an axis it leaves alone is the size the child has
    public static void Place(UnityWorldNode node, Slot slot, float2 size)
    {
        if (RowOf(node.Parent) == null || Ignored(node))
            return;
        bool keepW = !Sized(node, true), keepH = !Sized(node, false);
        if (!keepW && !keepH)
            return;
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        if (keepW)
        {
            element.MinWidth.Value = size.x;
            element.PreferredWidth.Value = size.x;
            element.FlexibleWidth.Value = 0f;
        }
        if (keepH)
        {
            element.MinHeight.Value = size.y;
            element.PreferredHeight.Value = size.y;
            element.FlexibleHeight.Value = 0f;
        }
    }

    private static bool PointAnchored(UnityWorldNode node)
        => node.Rect is { } r && Vector2(r["m_AnchorMin"], float2.Zero) == Vector2(r["m_AnchorMax"], float2.Zero);

    // the cell a grid with a size of its own puts this child in, as a rect from its top left corner in the grid's
    // units: the active children that take part, counted in order, filled from the start corner along the start axis
    public static (float2 Position, float2 Size)? Cell(UnityWorldNode node)
    {
        var parent = node.Parent;
        if (parent == null || Find(parent, IsGrid) is not { } grid || !PointAnchored(parent) || Ignored(node))
            return null;
        int index = -1, count = 0;
        foreach (var child in parent.Children)
        {
            if (!child.Active || child.Rect == null || Ignored(child))
                continue;
            if (ReferenceEquals(child, node))
                index = count;
            count++;
        }
        if (index < 0)
            return null;
        var area = Vector2(parent.Rect!["m_SizeDelta"], float2.Zero);
        var cell = Vector2(grid["m_CellSize"], new float2(100f, 100f));
        var spacing = Vector2(grid["m_Spacing"], float2.Zero);
        var padding = grid["m_Padding"];
        float left = padding?["m_Left"]?.Float() ?? 0f, right = padding?["m_Right"]?.Float() ?? 0f;
        float top = padding?["m_Top"]?.Float() ?? 0f, bottom = padding?["m_Bottom"]?.Float() ?? 0f;
        int constraint = grid["m_Constraint"]?.Int() ?? 0, fixedCount = System.Math.Max(1, grid["m_ConstraintCount"]?.Int(2) ?? 2);
        int across = 1, down = 1;
        if (constraint == 1)
        {
            across = fixedCount;
            down = count > across ? (count + across - 1) / across : 1;
        }
        else if (constraint == 2)
        {
            down = fixedCount;
            across = count > down ? (count + down - 1) / down : 1;
        }
        else
        {
            across = cell.x + spacing.x <= 0f ? int.MaxValue : System.Math.Max(1, (int)MathF.Floor((area.x - left - right + spacing.x + 0.001f) / (cell.x + spacing.x)));
            down = cell.y + spacing.y <= 0f ? int.MaxValue : System.Math.Max(1, (int)MathF.Floor((area.y - top - bottom + spacing.y + 0.001f) / (cell.y + spacing.y)));
        }
        bool horizontalFirst = (grid["m_StartAxis"]?.Int() ?? 0) == 0;
        int perLine = horizontalFirst ? across : down;
        int usedAcross = horizontalFirst ? System.Math.Clamp(across, 1, count) : System.Math.Clamp(across, 1, (count + perLine - 1) / perLine);
        int usedDown = horizontalFirst ? System.Math.Clamp(down, 1, (count + perLine - 1) / perLine) : System.Math.Clamp(down, 1, count);
        int x = horizontalFirst ? index % perLine : index / perLine;
        int y = horizontalFirst ? index / perLine : index % perLine;
        int corner = grid["m_StartCorner"]?.Int() ?? 0;
        if (corner % 2 == 1)
            x = usedAcross - 1 - x;
        if (corner / 2 == 1)
            y = usedDown - 1 - y;
        // the whole block sits in the grid by the child alignment, upper left to lower right
        int alignment = grid["m_ChildAlignment"]?.Int() ?? 0;
        float needX = usedAcross * cell.x + (usedAcross - 1) * spacing.x + left + right;
        float needY = usedDown * cell.y + (usedDown - 1) * spacing.y + top + bottom;
        float startX = left + (area.x - needX) * (alignment % 3) * 0.5f;
        float startY = top + (area.y - needY) * (alignment / 3) * 0.5f;
        return (new float2(startX + (cell.x + spacing.x) * x, startY + (cell.y + spacing.y) * y), cell);
    }

    private static float2 Vector2(UnityNode? v, float2 fallback)
        => v == null ? fallback : new float2(v["x"]?.Float(fallback.x) ?? fallback.x, v["y"]?.Float(fallback.y) ?? fallback.y);
}
