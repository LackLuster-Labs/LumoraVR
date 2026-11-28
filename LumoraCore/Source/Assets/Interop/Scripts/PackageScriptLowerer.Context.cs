// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageScriptLowerer
{
    private sealed class Local
    {
        public string? Alias;
        public LoomExpression? Read;
        public PackageScriptType Type = PackageScriptType.Unknown;
        public Dictionary<string, string>? Parts;

        // a local of a type nothing here holds, reading whatever was last put in it
        public bool Holder;
    }

    private sealed class Breakable
    {
        public bool IsLoop;
        public string? BreakFlag;
        public string? ContinueFlag;
        public LoomBlock? Body;
    }

    private sealed class Context
    {
        private readonly PackageScriptLowerer _owner;
        private readonly List<Dictionary<string, Local>> _scopes = new();

        public FunctionSlot? Function { get; }
        public LoomBlock Block { get; set; }
        public List<(string Port, string Local)> Outs { get; } = new();
        public List<Breakable> Breakables { get; } = new();

        public Context(PackageScriptLowerer owner, FunctionSlot? function, LoomBlock block)
        {
            _owner = owner;
            Function = function;
            Block = block;
        }

        public void Push() => _scopes.Add(new Dictionary<string, Local>(System.StringComparer.Ordinal));

        public void Pop() => _scopes.RemoveAt(_scopes.Count - 1);

        public int Depth => _scopes.Count;

        public void PopTo(int depth)
        {
            if (_scopes.Count > depth)
                _scopes.RemoveRange(depth, _scopes.Count - depth);
        }

        public void Emit(LoomStatement statement) => Block.Statements.Add(statement);

        public Local? Lookup(string name)
        {
            for (int i = _scopes.Count - 1; i >= 0; i--)
            {
                if (_scopes[i].TryGetValue(name, out var local))
                    return local;
            }
            return null;
        }

        // a C# local as a Local Value, named after its method so two methods never share one
        public Local Declare(string name, PackageScriptType type, int line)
        {
            var hint = (Function?.Name ?? "init") + "_" + name;
            if (type.Parts is { } parts)
            {
                // one Local Value per part
                var held = new Local { Type = type, Parts = new Dictionary<string, string>(System.StringComparer.Ordinal) };
                foreach (var (part, loom) in parts)
                {
                    var partAlias = _owner.Symbol(hint + "_" + part);
                    _owner._declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = loom, Name = partAlias });
                    held.Parts[part] = partAlias;
                }
                _scopes[^1][name] = held;
                return held;
            }
            var alias = _owner.Symbol(hint);
            _owner._declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = _owner.LoomTypeOf(type, line), Name = alias });
            var local = new Local { Alias = alias, Type = type };
            _scopes[^1][name] = local;
            return local;
        }

        // a name that reads an output straight, a parameter the body never writes or a loop's item
        public void Parameter(string name, LoomExpression read, PackageScriptType type)
            => _scopes[^1][name] = new Local { Read = read, Type = type };

        public Breakable? InnermostLoop()
        {
            for (int i = Breakables.Count - 1; i >= 0; i--)
            {
                if (Breakables[i].IsLoop)
                    return Breakables[i];
            }
            return null;
        }
    }
}
