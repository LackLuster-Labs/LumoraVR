// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void DataUtility()
    {
        Map("RandomGUID", "NewGuid", null, outs: "=guid");
        Map("EmptyGUID", "EmptyGuid", null, outs: "=guid");
        On("ParseGUID", s =>
        {
            string parse = s.Add("Parse", "guid");
            s.In("Str", parse, "text");
            s.Out("Value", parse, "value");
            s.Out("Parsed", parse, "parsed");
        });

        // null or empty text comes out as empty text here, as itself in the package
        Map("EscapeUriDataString", "EscapeUrlText", null, ins: "String=text", outs: "=result");
        Map("UnescapeUriDataString", "UnescapeUrlText", null, ins: "String=text", outs: "=result");

        // text is culture invariant here, so the culture nodes output null and nodes taking one ignore it
        Same(s => s.OutConstant("", null), "CurrentCulture", "InvariantCulture");

        // holds FireOnTypeChange's last value, nothing reads it as a node
        On("TypeProxy", _ => { });

        // no nullable value types here. packed = the value, or nothing when HasValue is off or unwired as the package
        // defaults. unpacked always has its value -xlinka
        On("PackNullable", s =>
        {
            if (!s.Wired("HasValue") || (s.Feeder("HasValue") is { Class: "ValueInput" } has && has.Value("Value") is false))
            {
                s.OutConstant("", null);
                return;
            }
            s.OutThrough("", "Value");
            if (!(s.Feeder("HasValue") is { Class: "ValueInput" } on && on.Value("Value") is true))
                s.Problem("a nullable has no counterpart here; it passes its value on whatever HasValue says as it runs");
        });
        On("UnpackNullable", s =>
        {
            s.OutThrough("Value", "Nullable");
            s.OutConstant("HasValue", true);
            s.Problem("a nullable has no counterpart here; HasValue always reads true");
        });

        // each chain waits for the one before it to finish its waits, a Waiting Sequence
        On("AsyncSequence", s => FamilyC.Sequence(s, "WaitingSequence"));
    }
}
