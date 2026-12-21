// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Lumora.Server.Config;

// walks the parsed file, every problem keeps the path it was found at - xlinka
internal sealed class ConfigReader
{
    public readonly List<ConfigProblem> Problems = new();

    public void Error(string path, string message) => Problems.Add(new ConfigProblem(path, message));

    public void Warn(string path, string message) => Problems.Add(new ConfigProblem(path, message, Warning: true));

    public static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;

    public static string Index(string path, int index) => $"{path}[{index}]";

    // false = not an object, already said so. unknown names are errors, a typo that silently does nothing is worse -
    // xlinka
    public bool Object(JsonElement element, string path, params string[] known)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            Error(path, $"should be an object {{ ... }}, found {Kind(element)}");
            return false;
        }
        foreach (var property in element.EnumerateObject())
        {
            if (Array.IndexOf(known, property.Name) < 0)
                Error(Join(path, property.Name), $"is not a setting here{Suggest(property.Name, known)}");
        }
        return true;
    }

    public static bool Has(JsonElement element, string name, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;
    }

    public string? String(JsonElement obj, string path, string name, string? fallback, int maxLength = 256)
    {
        if (!Has(obj, name, out var value))
            return fallback;
        var at = Join(path, name);
        if (value.ValueKind != JsonValueKind.String)
        {
            Error(at, $"should be text in quotes, found {Kind(value)}");
            return fallback;
        }
        var text = value.GetString() ?? string.Empty;
        if (text.Length > maxLength)
        {
            Error(at, $"is longer than {maxLength} characters");
            return fallback;
        }
        return text;
    }

    public bool Bool(JsonElement obj, string path, string name, bool fallback)
    {
        if (!Has(obj, name, out var value))
            return fallback;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return value.GetBoolean();
        Error(Join(path, name), $"should be true or false, found {Kind(value)}");
        return fallback;
    }

    public double Number(JsonElement obj, string path, string name, double fallback, double min, double max)
    {
        if (!Has(obj, name, out var value))
            return fallback;
        var at = Join(path, name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number))
        {
            Error(at, $"should be a number, found {Kind(value)}");
            return fallback;
        }
        if (number < min || number > max)
        {
            Error(at, $"should be from {Show(min)} to {Show(max)}, found {Show(number)}");
            return fallback;
        }
        return number;
    }

    public int Whole(JsonElement obj, string path, string name, int fallback, int min, int max)
    {
        if (!Has(obj, name, out var value))
            return fallback;
        var at = Join(path, name);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int number))
        {
            Error(at, $"should be a whole number, found {Kind(value)}");
            return fallback;
        }
        if (number < min || number > max)
        {
            Error(at, $"should be from {min} to {max}, found {number}");
            return fallback;
        }
        return number;
    }

    public List<string> Strings(JsonElement obj, string path, string name, int maxItems, int maxLength)
    {
        var list = new List<string>();
        if (!Has(obj, name, out var value))
            return list;
        var at = Join(path, name);
        if (value.ValueKind != JsonValueKind.Array)
        {
            Error(at, $"should be a list [ ... ], found {Kind(value)}");
            return list;
        }
        int i = 0;
        foreach (var item in value.EnumerateArray())
        {
            var itemAt = Index(at, i++);
            if (item.ValueKind != JsonValueKind.String)
            {
                Error(itemAt, $"should be text in quotes, found {Kind(item)}");
                continue;
            }
            var text = item.GetString() ?? string.Empty;
            if (text.Length > maxLength)
            {
                Error(itemAt, $"is longer than {maxLength} characters");
                continue;
            }
            list.Add(text);
        }
        if (list.Count > maxItems)
            Error(at, $"holds {list.Count}, at most {maxItems}");
        return list;
    }

    public T Choice<T>(JsonElement obj, string path, string name, T fallback, params (string Word, T Value)[] choices)
    {
        var text = String(obj, path, name, null, 64);
        if (text == null)
            return fallback;
        foreach (var (word, choice) in choices)
        {
            if (string.Equals(word, text.Trim(), StringComparison.OrdinalIgnoreCase))
                return choice;
        }
        var words = new List<string>();
        foreach (var (word, _) in choices)
            words.Add(word);
        string squeezed = text.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).Replace("_", string.Empty);
        Error(Join(path, name), $"'{text}' is not one of {string.Join(", ", words)}{Suggest(squeezed, words.ToArray())}");
        return fallback;
    }

    public static string Kind(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "a list",
        JsonValueKind.String => "text",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "true/false",
        JsonValueKind.Null => "null",
        _ => "nothing",
    };

    private static string Show(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    // one letter wrong, swapped or a case slip names the field it probably meant - xlinka
    private static string Suggest(string name, string[] known)
    {
        foreach (var candidate in known)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase) || Distance(candidate.ToLowerInvariant(), name.ToLowerInvariant()) <= 2)
                return $", did you mean \"{candidate}\"?";
        }
        return string.Empty;
    }

    private static int Distance(string a, string b)
    {
        if (System.Math.Abs(a.Length - b.Length) > 2)
            return 3;
        var row = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
            row[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int previous = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int kept = row[j];
                row[j] = System.Math.Min(System.Math.Min(row[j] + 1, row[j - 1] + 1), previous + (a[i - 1] == b[j - 1] ? 0 : 1));
                previous = kept;
            }
        }
        return row[b.Length];
    }
}
