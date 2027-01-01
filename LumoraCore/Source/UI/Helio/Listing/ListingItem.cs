// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Helio.UI.Listing;

public enum ListingChange
{
    Added,
    Updated,
    Removed,
    // whole path changed, nothing in the old set is valid. cheaper for a source than tracking every add/remove when a
    // category is rebuilt from scratch
    Reset,
}

public readonly struct ListingChangeEvent
{
    public readonly ListingChange Change;
    public readonly ListingItem? Item;
    public readonly IReadOnlyList<string>? Path;

    public ListingChangeEvent(ListingChange change, ListingItem? item = null, IReadOnlyList<string>? path = null)
    {
        Change = change;
        Item = item;
        Path = path;
    }
}

// items carry accessors, never widgets. a row instance is recycled across items as the list scrolls, anything pinned
// to a slot leaks into the next item on that row -xlinka
public abstract class ListingItem
{
    // stable within its path, unique per path. selection, template caching and the reconcile key off it
    public string Key { get; }

    public LocaleText LabelText { get; set; }

    public string Label
    {
        get => LabelText.Resolve();
        set => LabelText = value;
    }

    // secondary text next to the label like units, current binding, status
    public LocaleText DetailText { get; set; }

    public string Detail
    {
        get => DetailText.Resolve();
        set => DetailText = value;
    }

    public string Kind { get; set; } = string.Empty;

    public bool Interactable { get; set; } = true;

    // fits in half a line, a list can put two of these side by side when there is room
    public bool Half { get; set; }

    // sort key within the path, ties keep source order
    public long Order { get; set; }

    public object? Tag { get; set; }

    protected ListingItem(string key)
    {
        Key = string.IsNullOrEmpty(key) ? Guid.NewGuid().ToString("N") : key;
    }

    internal virtual void SwapLines(Dictionary<string, string> keys)
    {
        LabelText = LocaleLines.Swap(LabelText, keys);
        DetailText = LocaleLines.Swap(DetailText, keys);
    }

    public override string ToString() => $"{GetType().Name}:{Key}";
}

// Read-only row; Value is displayed in the right-hand text column.
public class ListingLabel : ListingItem
{
    public Func<string>? Read;

    public ListingLabel(string key, LocaleText label, Func<string>? read = null) : base(key)
    {
        LabelText = label;
        Read = read;
    }

    public string Value => Read?.Invoke() ?? Detail;
}

// Key is also the category path segment.
public class ListingCategory : ListingItem
{
    public Func<int>? EntryCount;

    public ListingCategory(string key, LocaleText label) : base(key)
    {
        LabelText = label;
    }
}

public class ListingToggle : ListingItem
{
    public required Func<bool> Read;
    public required Action<bool> Write;

    public ListingToggle(string key, LocaleText label) : base(key)
    {
        LabelText = label;
    }
}

public class ListingSlider : ListingItem
{
    public float Min;
    public float Max = 1f;
    // 0 = raw drag value, else the write snaps to a multiple of Step so texture-cap or fps drags land on values that exist
    public float Step;
    public required Func<float> Read;
    public required Action<float> Write;
    // drags only update the shown value; Write waits for the pointer to let go
    public bool ApplyOnRelease;
    public Func<float, string>? Format;
    // a typed value may go past the slider's ends up to these, null = the slider's own end - xlinka
    public float? TypedMin;
    public float? TypedMax;

    public ListingSlider(string key, LocaleText label) : base(key)
    {
        LabelText = label;
    }

    public float Snap(float value)
    {
        if (Step > 0f)
            value = MathF.Round(value / Step) * Step;
        if (value < Min) value = Min;
        if (value > Max) value = Max;
        return value;
    }

    public string Describe(float value) => Format?.Invoke(value) ?? value.ToString("0.##");
}

public class ListingChoice : ListingItem
{
    public required IReadOnlyList<string> Options;
    public required Func<int> Read;
    public required Action<int> Write;

    public ListingChoice(string key, LocaleText label) : base(key)
    {
        LabelText = label;
    }

    internal override void SwapLines(Dictionary<string, string> keys)
    {
        base.SwapLines(keys);
        Options = LocaleLines.Swap(Options, keys);
    }

    public static ListingChoice FromEnum<T>(string key, LocaleText label, Func<T> read, Action<T> write)
        where T : struct, Enum
    {
        var values = (T[])Enum.GetValues(typeof(T));
        var names = new string[values.Length];
        for (int i = 0; i < values.Length; i++)
            names[i] = values[i].ToString();
        return new ListingChoice(key, label)
        {
            Options = names,
            Read = () => Array.IndexOf(values, read()),
            Write = index =>
            {
                if (index >= 0 && index < values.Length)
                    write(values[index]);
            },
        };
    }
}

// Uses a searchable list instead of allocating one button per option.
public sealed class ListingDropdown : ListingChoice
{
    public IReadOnlyList<string> OptionDetails = Array.Empty<string>();
    public LocaleText ListHint;

    public ListingDropdown(string key, LocaleText label) : base(key, label) { }

    internal override void SwapLines(Dictionary<string, string> keys)
    {
        base.SwapLines(keys);
        OptionDetails = LocaleLines.Swap(OptionDetails, keys);
        ListHint = LocaleLines.Swap(in ListHint, keys);
    }
}

public class ListingAction : ListingItem
{
    public required Action Invoke;
    public LocaleText ButtonLabel = ListingLocale.Apply;
    // warning fill, not the neutral one
    public bool Destructive;

    public ListingAction(string key, LocaleText label) : base(key)
    {
        LabelText = label;
    }
}

// Write gets the typed text when the edit is kept, Enter or click away
// Read is shown otherwise so a refused or trimmed write shows what really stuck
public class ListingTextField : ListingItem
{
    public required Func<string> Read;
    public required Action<string> Write;
    public string Placeholder = string.Empty;
    public int MaxLength;

    public ListingTextField(string key, LocaleText label) : base(key)
    {
        LabelText = label;
    }

    internal override void SwapLines(Dictionary<string, string> keys)
    {
        base.SwapLines(keys);
        Placeholder = LocaleLines.Swap(Placeholder, keys);
    }
}

// Custom templates dispatch by Kind and read Tag.
public class ListingCustom : ListingItem
{
    public ListingCustom(string key, string kind, LocaleText label = default) : base(key)
    {
        Kind = kind;
        LabelText = label;
    }
}
