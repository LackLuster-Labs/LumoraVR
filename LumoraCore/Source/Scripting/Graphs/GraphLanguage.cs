// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

public abstract class GraphLanguage
{
    public static GraphLanguage Script => ScriptGraphLanguage.Instance;

    public static GraphLanguage Shader => ShaderGraphLanguage.Instance;

    public static GraphLanguage For(GraphKind kind) => kind == GraphKind.Shader ? Shader : Script;

    public abstract GraphKind Kind { get; }

    public abstract string Noun { get; }

    public abstract NodeRegistry Registry { get; }

    public abstract bool Accepts(ScriptType wanted, ScriptType given);

    // runs on a worker, never faults
    public abstract Task<GraphCheck> CheckAsync(ScriptGraph graph);
}
