// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;
using Lumora.Script;

namespace Lumora.Shading;

public sealed class ShaderProgram
{
    public string Source { get; }
    public IReadOnlyList<ShaderUniform> Uniforms { get; }

    // properties of nodes the output doesnt reach, the shader leaves them out but the material keeps them so a
    // property unwired for a moment comes back as the same property with whatever drives it
    public IReadOnlyList<ShaderUniform> Idle { get; }

    public IReadOnlyList<CompileDiagnostic> Diagnostics { get; }
    public int TextureSamples { get; }
    public int Loops { get; }

    // null for a whole material
    public string? PreviewNode { get; }
    public string? PreviewPort { get; }
    public int PreviewIndex { get; }

    public bool Succeeded => Source.Length > 0 && Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error);

    internal ShaderProgram(string source, IReadOnlyList<ShaderUniform> uniforms, IReadOnlyList<ShaderUniform> idle,
        IReadOnlyList<CompileDiagnostic> diagnostics, int textureSamples, int loops, string? previewNode, string? previewPort, int previewIndex = 0)
    {
        Source = source;
        Uniforms = uniforms;
        Idle = idle;
        Diagnostics = diagnostics;
        TextureSamples = textureSamples;
        Loops = loops;
        PreviewNode = previewNode;
        PreviewPort = previewPort;
        PreviewIndex = previewIndex;
    }
}
