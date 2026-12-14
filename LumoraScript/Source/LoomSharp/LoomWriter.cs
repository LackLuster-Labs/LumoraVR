// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lumora.Script.LoomSharp;

// Identical syntax and width must produce identical bytes. Wrapped argument lists rely on whitespace-insensitive parsing. - xlinka
public static class LoomWriter
{
    public static string Write(LoomUnit unit) => Write(unit, 0);

    public static string Write(LoomUnit unit, int width)
    {
        var writer = new Writer(width);
        writer.Unit(unit);
        return writer.Text;
    }

    public static string Write(LoomExpression expression)
    {
        var writer = new Writer(0);
        writer.Expression(expression);
        return writer.Text;
    }

    private sealed class Writer
    {
        private readonly StringBuilder _out = new();
        private readonly int _width;
        private int _indent;
        private int _wrap;

        public Writer(int width)
        {
            _width = width;
        }

        public string Text => _out.ToString();

        public void Unit(LoomUnit unit)
        {
            _out.Append("loom ").Append(unit.Version.ToString(CultureInfo.InvariantCulture)).Append(";\n");
            if (unit.Header != null)
            {
                _out.Append('\n');
                Comments(unit.Header);
            }
            int previous = -1;
            bool previousLong = false;
            foreach (var item in unit.Items)
            {
                int group = Group(item);
                bool isLong = IsLong(item);
                if (group != previous || isLong || previousLong)
                    _out.Append('\n');
                if (item.Note != null)
                    Comments(item.Note);
                int start = _out.Length;
                Item(item);
                if (item.EndNote != null)
                    EndNote(start, item.EndNote, isLong);
                previous = group;
                previousLong = isLong;
            }
            if (unit.Footer != null)
            {
                _out.Append('\n');
                Comments(unit.Footer);
            }
            if (unit.HasLayout || unit.Layout.Count > 0)
            {
                _out.Append("\n#layout\n");
                foreach (var line in unit.Layout)
                    Layout(line);
            }
            Order("nodes", unit.NodeOrder);
            Order("data", unit.DataOrder);
            Order("flow", unit.FlowOrder);
        }

        private void Comments(string note)
        {
            foreach (var line in note.Split('\n'))
            {
                Indent();
                _out.Append("//").Append(line).Append('\n');
            }
        }

        // after the line that opens a block, else at the end of the statement, both read back onto the same node
        private void EndNote(int start, string note, bool opensBlock)
        {
            int at = -1;
            if (opensBlock)
            {
                for (int i = start; i < _out.Length; i++)
                {
                    if (_out[i] == '\n')
                    {
                        at = i;
                        break;
                    }
                }
            }
            else
            {
                for (int i = _out.Length - 1; i >= start; i--)
                {
                    if (_out[i] == '\n')
                    {
                        at = i;
                        break;
                    }
                }
            }
            if (at < 0)
                at = _out.Length;
            _out.Insert(at, " //" + note);
        }

        private static int Group(LoomItem item) => item switch
        {
            LoomRefItem => 0,
            LoomDeclarationItem => 1,
            LoomLetItem => 2,
            LoomTopItem or LoomWireItem => 4,
            _ => 3,
        };

        private static bool IsLong(LoomItem item) => item switch
        {
            LoomEventItem or LoomFunctionItem or LoomChainItem => true,
            LoomRawItem raw => raw.Exits.Count > 0,
            _ => false,
        };

        private static bool OpensBlock(LoomStatement statement) => statement is LoomNodeStatement node
            && (node.Keyword is not (null or "pulse") || node.Exits.Count > 0);

        private void Order(string what, int[]? order)
        {
            if (order == null)
                return;
            _out.Append("#order ").Append(what);
            foreach (int at in order)
                _out.Append(' ').Append(at.ToString(CultureInfo.InvariantCulture));
            _out.Append('\n');
        }

        private void Layout(LoomLayoutLine line)
        {
            _out.Append(line.Id).Append(' ').Append(line.Type);
            if (line.Position is { } at)
                _out.Append(" at ").Append(LoomSpelling.Float(at.x)).Append(' ').Append(LoomSpelling.Float(at.y)).Append(' ')
                    .Append(LoomSpelling.Float(at.z));
            if (line.Rotation is { } rot)
                _out.Append(" rot ").Append(LoomSpelling.Float(rot.x)).Append(' ').Append(LoomSpelling.Float(rot.y)).Append(' ')
                    .Append(LoomSpelling.Float(rot.z)).Append(' ').Append(LoomSpelling.Float(rot.w));
            foreach (var extra in line.Extras)
                _out.Append(' ').Append(extra);
            _out.Append('\n');
        }

        private void Indent() => _out.Append(' ', _indent * 4);

        private void Item(LoomItem item)
        {
            switch (item)
            {
                case LoomRefItem reference:
                    _out.Append("ref ").Append(LoomSpelling.Type(reference.Type)).Append(' ');
                    Named(reference.Name, reference.Alias);
                    if (reference.Path != null)
                        _out.Append(" = ").Append(LoomSpelling.Quote(reference.Path));
                    _out.Append(";\n");
                    break;
                case LoomDeclarationItem declaration:
                    _out.Append(declaration.Kind switch
                    {
                        LoomDeclarationKind.Stored => "stored ",
                        LoomDeclarationKind.Local => "local ",
                        _ => "const ",
                    }).Append(LoomSpelling.Type(declaration.Type)).Append(' ');
                    if (declaration.Kind == LoomDeclarationKind.Const)
                        _out.Append(declaration.Alias);
                    else if (declaration.Name == null)
                        _out.Append("as ").Append(declaration.Alias);
                    else
                        Named(declaration.Name, declaration.Alias);
                    if (declaration.Initial != null)
                    {
                        _out.Append(" = ");
                        Expression(declaration.Initial);
                    }
                    _out.Append(";\n");
                    break;
                case LoomLetItem let:
                    _out.Append("let ").Append(let.Name).Append(" = ");
                    Expression(let.Value);
                    _out.Append(";\n");
                    break;
                case LoomEventItem on:
                    _out.Append("on ");
                    Call(on.Call);
                    Alias(on.Alias);
                    _out.Append(' ');
                    Block(on.Body);
                    _out.Append('\n');
                    break;
                case LoomFunctionItem function:
                    _out.Append("func ");
                    if (function.Name == null)
                        _out.Append("as ").Append(function.Alias);
                    else
                        Named(function.Name, function.Alias);
                    if (function.Parameters != null)
                    {
                        Parameters(function.Parameters);
                        if (function.Results.Count > 0)
                        {
                            _out.Append(" -> ");
                            Parameters(function.Results);
                        }
                    }
                    _out.Append(' ');
                    Block(function.Body);
                    _out.Append('\n');
                    break;
                case LoomChainItem chain:
                    _out.Append(chain.Label != null ? "chain " + chain.Label : "unreached").Append(' ');
                    Block(chain.Body);
                    _out.Append('\n');
                    break;
                case LoomRawItem raw:
                    _out.Append("node ").Append(raw.Alias).Append(" = ").Append(raw.Type);
                    if (raw.Signature != null)
                        _out.Append(LoomSpelling.Signature(raw.Signature));
                    if (raw.Version is { } version)
                        _out.Append(" v ").Append(version.ToString(CultureInfo.InvariantCulture));
                    if (raw.Arguments.Count > 0)
                    {
                        if (raw.Version != null)
                            _out.Append(' ');
                        Arguments(raw.Arguments);
                    }
                    if (raw.Exits.Count > 0)
                    {
                        _out.Append(" {\n");
                        _indent++;
                        foreach (var exit in raw.Exits)
                        {
                            Indent();
                            _out.Append(exit.Exit).Append(" -> ");
                            Target(exit.Target);
                            _out.Append(";\n");
                        }
                        _indent--;
                        Indent();
                        _out.Append('}');
                    }
                    _out.Append(";\n");
                    break;
                case LoomWireItem wire:
                    _out.Append(wire.IsFlow ? "wire flow " : "wire data ");
                    Target(wire.From);
                    _out.Append(" -> ");
                    Target(wire.To);
                    _out.Append(";\n");
                    break;
                case LoomTopItem top:
                    if (top.IsDrive)
                        _out.Append("drive ");
                    Expression(top.Value);
                    Alias(top.Alias);
                    _out.Append(";\n");
                    break;
            }
        }

        private void Named(string name, string? alias)
        {
            if (alias == null)
                _out.Append(name);
            else
                _out.Append(LoomSpelling.Quote(name)).Append(" as ").Append(alias);
        }

        private void Alias(string? alias)
        {
            if (alias != null)
                _out.Append(" as ").Append(alias);
        }

        private void Parameters(List<LoomParameter> parameters)
        {
            _out.Append('(');
            for (int i = 0; i < parameters.Count; i++)
            {
                if (i > 0)
                    _out.Append(", ");
                _out.Append(LoomSpelling.Type(parameters[i].Type)).Append(' ').Append(parameters[i].Name);
            }
            _out.Append(')');
        }

        private void Block(LoomBlock block)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            if (block.Statements.Count == 0)
            {
                _out.Append("{}");
                return;
            }
            _out.Append("{\n");
            _indent++;
            foreach (var statement in block.Statements)
            {
                if (statement.Note != null)
                    Comments(statement.Note);
                Indent();
                int start = _out.Length;
                Statement(statement);
                _out.Append('\n');
                if (statement.EndNote != null)
                    EndNote(start, statement.EndNote, OpensBlock(statement));
            }
            _indent--;
            Indent();
            _out.Append('}');
        }

        private void Statement(LoomStatement statement)
        {
            switch (statement)
            {
                case LoomNodeStatement node:
                    Node(node);
                    break;
                case LoomAssignStatement assign:
                    _out.Append(assign.Name);
                    switch (assign.Kind)
                    {
                        case LoomAssignKind.Increment:
                            _out.Append("++;");
                            return;
                        case LoomAssignKind.Decrement:
                            _out.Append("--;");
                            return;
                    }
                    _out.Append(assign.Kind switch
                    {
                        LoomAssignKind.Write => " = ",
                        LoomAssignKind.Add => " += ",
                        _ => " -= ",
                    });
                    Expression(assign.Value!);
                    _out.Append(';');
                    break;
                case LoomGotoStatement jump:
                    _out.Append("goto ");
                    Target(jump.Target);
                    _out.Append(';');
                    break;
                case LoomReturnStatement back:
                    _out.Append("return");
                    if (back.Arguments.Count > 0)
                    {
                        _out.Append(' ');
                        Arguments(back.Arguments);
                    }
                    _out.Append(';');
                    break;
            }
        }

        private void Node(LoomNodeStatement node)
        {
            switch (node.Keyword)
            {
                case null:
                    if (node.UsesVar)
                        _out.Append("var ").Append(node.Alias).Append(" = ");
                    Call(node.Call!);
                    if (!node.UsesVar)
                        Alias(node.Alias);
                    if (node.Exits.Count == 0)
                    {
                        _out.Append(';');
                        return;
                    }
                    _out.Append(" {\n");
                    _indent++;
                    foreach (var exit in node.Exits)
                    {
                        Indent();
                        _out.Append(exit.Exit).Append(": ");
                        Block(exit.Block);
                        _out.Append('\n');
                    }
                    _indent--;
                    Indent();
                    _out.Append('}');
                    return;
                case "pulse":
                    _out.Append("pulse;");
                    return;
                case "if":
                    KeywordCall(node, arguments: true);
                    _out.Append(' ');
                    Block(node.Main!);
                    if (node.Else != null)
                    {
                        _out.Append(" else ");
                        // an else if has no line of its own for a comment, so one that carries any keeps its block
                        if (node.Else.Statements is [LoomNodeStatement { Keyword: "if", Note: null, EndNote: null } nested])
                            Node(nested);
                        else
                            Block(node.Else);
                    }
                    return;
                case "sequence":
                case "waiting":
                    KeywordCall(node, arguments: node.Call is { Arguments.Count: > 0 });
                    _out.Append(" {\n");
                    _indent++;
                    foreach (var step in node.Steps)
                    {
                        Indent();
                        Block(step);
                        _out.Append('\n');
                    }
                    _indent--;
                    Indent();
                    _out.Append('}');
                    return;
                default:
                    KeywordCall(node, arguments: true);
                    _out.Append(' ');
                    Block(node.Main!);
                    return;
            }
        }

        private void KeywordCall(LoomNodeStatement node, bool arguments)
        {
            _out.Append(node.Keyword);
            if (node.Call?.Signature is { } signature)
                _out.Append(LoomSpelling.Signature(signature));
            if (arguments)
            {
                _out.Append(' ');
                Arguments(node.Call?.Arguments ?? new List<LoomArgument>());
            }
            Alias(node.Alias);
        }

        private void Call(LoomCall call)
        {
            _out.Append(call.Name);
            if (call.Signature != null)
                _out.Append(LoomSpelling.Signature(call.Signature));
            Arguments(call.Arguments);
        }

        private void Arguments(List<LoomArgument> arguments)
        {
            if (Breaks(arguments))
            {
                _out.Append('(');
                _wrap++;
                for (int i = 0; i < arguments.Count; i++)
                {
                    _out.Append('\n').Append(' ', (_indent + _wrap) * 4);
                    Argument(arguments[i]);
                    if (i + 1 < arguments.Count)
                        _out.Append(',');
                }
                _wrap--;
                _out.Append(')');
                return;
            }
            _out.Append('(');
            for (int i = 0; i < arguments.Count; i++)
            {
                if (i > 0)
                    _out.Append(", ");
                Argument(arguments[i]);
            }
            _out.Append(')');
        }

        private void Argument(LoomArgument argument)
        {
            if (argument.Name != null)
                _out.Append(argument.Name).Append(": ");
            if (argument.Value == null)
                _out.Append('_');
            else
                Expression(argument.Value);
        }

        // too long for what is left of the line written flat, and more than one thing to put on lines of their own
        private bool Breaks(List<LoomArgument> arguments)
        {
            if (_width <= 0 || arguments.Count < 2 && !(arguments.Count == 1 && arguments[0].Value is LoomCall or LoomOperator))
                return false;
            var flat = new Writer(0);
            flat._out.Append('(');
            for (int i = 0; i < arguments.Count; i++)
            {
                if (i > 0)
                    flat._out.Append(", ");
                flat.Argument(arguments[i]);
                if (Column() + flat._out.Length > _width)
                    return true;
            }
            return Column() + flat._out.Length + 1 > _width;
        }

        private int Column()
        {
            int column = 0;
            for (int i = _out.Length - 1; i >= 0 && _out[i] != '\n'; i--)
                column++;
            return column;
        }

        public void Expression(LoomExpression expression)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            switch (expression)
            {
                case LoomLiteral { Kind: LoomLiteralKind.Number, NumberType: { } type } typed
                    when LoomSpelling.Typed(typed.Number, type) is { } spelled:
                    _out.Append(spelled);
                    break;
                case LoomLiteral literal:
                    _out.Append(LoomSpelling.Value(literal.ToValue()));
                    break;
                case LoomOperator op:
                    Operator(op);
                    break;
                case LoomNameExpression name:
                    if (name.IsNodeId)
                        _out.Append('@');
                    _out.Append(name.Name);
                    break;
                case LoomMemberExpression member:
                    if (member.Target is LoomOperator)
                    {
                        _out.Append('(');
                        Expression(member.Target);
                        _out.Append(')');
                    }
                    else
                    {
                        Expression(member.Target);
                    }
                    _out.Append('.').Append(member.Port);
                    break;
                case LoomCall call:
                    Call(call);
                    break;
                case LoomPointer pointer:
                    _out.Append('&').Append(pointer.Name);
                    break;
            }
        }

        // parentheses only where the reading would differ: a looser operand, a right operand at the same strength,
        // and the same operator on the left, which would fold. a minus before a number or another minus too, so
        // -(2) stays a Negate and -(-x) never lexes as -- -xlinka
        private void Operator(LoomOperator op)
        {
            if (op.IsUnary)
            {
                var operand = op.Operands[0];
                bool wrap = operand is LoomOperator { IsUnary: false }
                    || op.Op == "-" && (operand is LoomLiteral || operand is LoomOperator { IsUnary: true, Op: "-" });
                _out.Append(op.Op);
                Grouped(operand, wrap);
                return;
            }
            int strength = LoomOperator.Precedence(op.Op);
            bool breaks = _width > 0 && Column() + Flat(op).Length > _width;
            for (int i = 0; i < op.Operands.Count; i++)
            {
                if (i > 0)
                {
                    if (breaks)
                        _out.Append('\n').Append(' ', (_indent + _wrap + 1) * 4).Append(op.Op).Append(' ');
                    else
                        _out.Append(' ').Append(op.Op).Append(' ');
                }
                var operand = op.Operands[i];
                bool wrap = operand is LoomOperator { IsUnary: false } child
                    && (LoomOperator.Precedence(child.Op) < strength
                        || LoomOperator.Precedence(child.Op) == strength && (i > 0 || child.Op == op.Op));
                if (breaks)
                    _wrap++;
                Grouped(operand, wrap);
                if (breaks)
                    _wrap--;
            }
        }

        private static string Flat(LoomExpression expression)
        {
            var flat = new Writer(0);
            flat.Expression(expression);
            return flat.Text;
        }

        private void Grouped(LoomExpression expression, bool wrap)
        {
            if (wrap)
                _out.Append('(');
            Expression(expression);
            if (wrap)
                _out.Append(')');
        }

        private void Target(LoomTarget target)
        {
            if (target.IsNodeId)
            {
                _out.Append('@').Append(target.Name).Append('.').Append(target.Port);
                return;
            }
            _out.Append(target.Name);
            if (target.Port != null)
                _out.Append('.').Append(target.Port);
        }
    }
}
