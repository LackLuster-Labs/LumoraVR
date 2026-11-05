// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Shading;

// Binding identifies the graph slot supplying a texture uniform; -1 means no slot binding. - xlinka
public sealed record ShaderUniform(string Name, ShaderType Type, string Hints, string? Default, int Binding, string? NodeId)
{
    public string Declaration
    {
        get
        {
            var text = $"uniform {ShaderTypes.GlslName(Type)} {Name}";
            if (Hints.Length > 0)
                text += " : " + Hints;
            if (Default != null)
                text += " = " + Default;
            return text + ";";
        }
    }
}
