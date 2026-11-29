// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Components.Scripting;

// Type words use the matching port wire colors.
public static class ScriptTextTints
{
    public static readonly color Plain = new(0.86f, 0.88f, 0.93f, 1f);
    public static readonly color Keyword = new(0.80f, 0.56f, 1f, 1f);
    public static readonly color Literal = new(1f, 0.55f, 0.66f, 1f);
    public static readonly color Call = new(1f, 0.84f, 0.42f, 1f);
    public static readonly color Name = new(0.97f, 0.97f, 1f, 1f);
    public static readonly color String = new(0.62f, 0.88f, 0.52f, 1f);
    public static readonly color Number = new(1f, 0.64f, 0.38f, 1f);
    public static readonly color Comment = new(0.50f, 0.66f, 0.56f, 1f);
    public static readonly color Ref = new(0.44f, 0.76f, 1f, 1f);
    public static readonly color Punctuation = new(0.58f, 0.62f, 0.72f, 1f);
    public static readonly color Table = new(0.42f, 0.45f, 0.54f, 1f);
    public static readonly color TypeFallback = new(0.42f, 0.86f, 0.80f, 1f);
    public static readonly color Error = new(1f, 0.36f, 0.36f, 1f);

    public static color Of(LoomTint tint) => tint switch
    {
        LoomTint.Keyword => Keyword,
        LoomTint.Literal => Literal,
        LoomTint.Call => Call,
        LoomTint.Name => Name,
        LoomTint.String => String,
        LoomTint.Number => Number,
        LoomTint.Comment => Comment,
        LoomTint.Ref => Ref,
        LoomTint.Punctuation => Punctuation,
        LoomTint.Table => Table,
        LoomTint.Type => TypeFallback,
        _ => Plain,
    };

    // a type word by its wire colour, the plain type colour for one the build doesnt know
    public static color OfType(string word)
        => ScriptTypes.TryGet(word, out var type) ? color.Lerp(ScriptEditorStyle.Type(type), Plain, 0.15f) : TypeFallback;
}
