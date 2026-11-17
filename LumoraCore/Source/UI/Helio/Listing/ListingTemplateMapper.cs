// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;

namespace Helio.UI.Listing;

// built once per pooled instance and rebound as the list scrolls
// every handler a template wires must read this.Item at fire time, never close over the first item it saw -xlinka
public abstract class ListingRow
{
    public ListingView View { get; internal set; } = null!;
    public Slot Slot { get; internal set; } = null!;
    public ListingItem? Item { get; internal set; }
    public bool Selected { get; internal set; }

    public abstract void Bind(ListingItem item);

    public virtual void OnSelectionChanged() { }

    // drop anything that would keep the previous item alive while pooled
    public virtual void Unbind() { }
}

public abstract class ListingRowTemplate
{
    public virtual float Height => 40f;

    public virtual float HeightFor(ListingItem item) => Height;

    // false = transparent pill for section headers and separators. the BorderedImage still gets attached untinted, a
    // row needs one graphic or its chunk bakes empty
    public virtual bool UsesRowBackground => true;

    // once per pooled row before Build. default is the pill row, label left and controls right, override for stacked
    // or grid rows
    public virtual void ConfigureRow(Slot row, ListingStyle style)
    {
        var layout = row.GetComponent<Layout.HorizontalLayout>() ?? row.AttachComponent<Layout.HorizontalLayout>();
        layout.Spacing.Value = 14f;
        layout.PaddingLeft.Value = 12f;
        layout.PaddingRight.Value = 12f;
        layout.ForceExpandWidth.Value = false;
        layout.ForceExpandHeight.Value = true;
    }

    // row slot already has its RectTransform, GraphicChunkRoot and background, fill the contents
    // never write the row rect, the view anchors it and a write fights the virtual placement
    public abstract ListingRow Build(ListingView view, UIBuilder builder, Slot row);
}

public sealed class ListingTemplateMapper
{
    private readonly Dictionary<Type, ListingRowTemplate> _byType = new();
    private readonly Dictionary<string, ListingRowTemplate> _byKind = new(StringComparer.Ordinal);
    private ListingRowTemplate? _fallback;

    public float DefaultHeight { get; set; } = 40f;

    public ListingTemplateMapper Map<T>(ListingRowTemplate template) where T : ListingItem
        => Map(typeof(T), template);

    public ListingTemplateMapper Map(Type itemType, ListingRowTemplate template)
    {
        _byType[itemType] = template;
        return this;
    }

    public ListingTemplateMapper MapKind(string kind, ListingRowTemplate template)
    {
        if (!string.IsNullOrEmpty(kind))
            _byKind[kind] = template;
        return this;
    }

    public ListingTemplateMapper Fallback(ListingRowTemplate template)
    {
        _fallback = template;
        return this;
    }

    // Kind beats type so one item class can route to several looks. then exact type, then the base chain, map
    // ListingItem once to catch everything unnamed, then the fallback
    // null = the view skips the item, no blank row -xlinka
    public ListingRowTemplate? Resolve(ListingItem item)
    {
        if (item.Kind.Length > 0 && _byKind.TryGetValue(item.Kind, out var byKind))
            return byKind;

        for (var type = item.GetType(); type != null; type = type.BaseType)
        {
            if (_byType.TryGetValue(type, out var byType))
                return byType;
            if (type == typeof(ListingItem))
                break;
        }

        return _fallback;
    }

    public float HeightFor(ListingItem item) => Resolve(item)?.HeightFor(item) ?? DefaultHeight;
}
