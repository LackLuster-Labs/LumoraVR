// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// reads the To Text form plus looser ones like "1 2 3" for an int3, "5 ft 3 in" for a distance, "90s" for a span
// parsed false and the default when the text isnt one
[Node("Strings/Parse", Description = "Reads text as the selected value type and reports whether parsing succeeded.",
    Keywords = "from text, from string, read value, convert, to int, text to int, string to integer, to number, text to float, string to number")]
[FormerName("ParseInt", Signature = "int", Ports = "ok=parsed")]
public sealed class Parse<T> : ValueNode where T : struct
{
    private static readonly ScriptType Type = ScriptTypes.Get(typeof(T));

    [return: Port("value")]
    public static T Run(string? text, out bool parsed)
    {
        parsed = ScriptTextForm.TryParse(Type, text, out var value) && value is T
            && (!typeof(T).IsEnum || NamesOne(text!, value!));
        return parsed ? (T)value! : default;
    }

    // the enum reader accepts any number that fits and comma lists of names, saved cards may need that
    // for Parse, 99 is no channel and Red,Green is invalid on a non-flags enum
    private static bool NamesOne(string text, object value)
        => typeof(T).IsDefined(typeof(System.FlagsAttribute), false)
            || (!text.Contains(',') && System.Enum.IsDefined(typeof(T), value));
}
