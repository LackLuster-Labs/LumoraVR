// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Assets.Interop.Scripts;

// untrusted script text needs a nesting limit
// unsupported syntax stays local to its statement or member - xlinka
public sealed class PackageScriptParser
{
    private const int MaxDepth = 200;

    private static readonly HashSet<string> Predefined = new(StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "long", "ulong", "short", "ushort",
        "object", "string", "void",
    };

    private static readonly HashSet<string> ModifierWords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "readonly", "const", "abstract", "virtual", "override",
        "sealed", "new", "extern", "partial", "unsafe", "volatile", "async",
    };

    private static readonly HashSet<string> AssignOps = new(StringComparer.Ordinal)
    {
        "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", "??=",
    };

    private readonly List<PackageScriptToken> _tokens;
    private int _at;
    private int _depth;

    private PackageScriptParser(List<PackageScriptToken> tokens)
    {
        _tokens = tokens;
    }

    public static PackageScriptFile Parse(string path, string text, IEnumerable<string>? defines = null)
    {
        var tokens = PackageScriptLexer.Read(text, out int dropped, defines);
        var parser = new PackageScriptParser(tokens);
        var file = new PackageScriptFile { Path = path, DroppedLines = dropped };
        parser.Unit(file);
        return file;
    }

    // one expression from text, for a hole in an interpolated string
    private static PackageScriptExpression ParseHole(string text, int line)
    {
        var tokens = PackageScriptLexer.Read(text, out _);
        var fixedTokens = new List<PackageScriptToken>(tokens.Count);
        foreach (var t in tokens)
            fixedTokens.Add(t with { Line = line });
        var parser = new PackageScriptParser(fixedTokens);
        var value = parser.Expression();
        if (parser.Peek.Kind != PackageScriptTokenKind.End)
            throw new PackageScriptException(line, $"unexpected {parser.Peek} in an interpolated string");
        return value;
    }

    // ---------------------------------------------------------------- tokens

    private PackageScriptToken Peek => _tokens[_at];

    private PackageScriptToken PeekAt(int ahead) => _tokens[System.Math.Min(_at + ahead, _tokens.Count - 1)];

    private PackageScriptToken Take() => _tokens[_at < _tokens.Count - 1 ? _at++ : _at];

    private bool Is(string symbol) => Peek.Is(symbol);

    private bool IsWord(string word) => Peek.IsWord(word);

    private bool Accept(string symbol)
    {
        if (!Is(symbol))
            return false;
        Take();
        return true;
    }

    private bool AcceptWord(string word)
    {
        if (!IsWord(word))
            return false;
        Take();
        return true;
    }

    private PackageScriptException Error(string message) => new(Peek.Line, message);

    private void Expect(string symbol)
    {
        if (!Accept(symbol))
            throw Error($"expected '{symbol}', found {Peek}");
    }

    private string Identifier()
    {
        if (Peek.Kind != PackageScriptTokenKind.Word)
            throw Error($"expected a name, found {Peek}");
        return Take().Text;
    }

    private void Enter()
    {
        if (++_depth > MaxDepth)
            throw Error($"nested deeper than {MaxDepth}");
    }

    private void Leave() => _depth--;

    // skips to the end of the current construct: past a balanced {...} or to the next ; at this level
    private void SkipMember()
    {
        int depth = 0;
        while (Peek.Kind != PackageScriptTokenKind.End)
        {
            var t = Take();
            if (t.Is("{") || t.Is("(") || t.Is("["))
                depth++;
            else if (t.Is("}") || t.Is(")") || t.Is("]"))
            {
                depth--;
                if (depth <= 0 && t.Is("}"))
                {
                    Accept(";");
                    return;
                }
            }
            else if (t.Is(";") && depth <= 0)
                return;
        }
    }

    // ---------------------------------------------------------------- the file

    private void Unit(PackageScriptFile file)
    {
        Declarations(file, string.Empty, null, topLevel: true);
        if (Peek.Kind != PackageScriptTokenKind.End)
            throw Error($"unexpected {Peek}");
    }

    private void Declarations(PackageScriptFile file, string space, PackageScriptTypeDeclaration? outer, bool topLevel)
    {
        while (Peek.Kind != PackageScriptTokenKind.End && !Is("}"))
        {
            if (IsWord("using") && topLevel)
            {
                Take();
                AcceptWord("static");
                if (PeekAt(1).Is("="))
                {
                    var alias = Identifier();
                    Take();
                    file.Aliases[alias] = QualifiedName();
                }
                else
                {
                    file.Usings.Add(QualifiedName());
                }
                Expect(";");
                continue;
            }
            if (IsWord("namespace"))
            {
                Take();
                var name = QualifiedName();
                var inner = space.Length > 0 ? space + "." + name : name;
                if (Accept(";"))
                {
                    Declarations(file, inner, outer, topLevel);
                    return;
                }
                Expect("{");
                Declarations(file, inner, outer, topLevel);
                Expect("}");
                Accept(";");
                continue;
            }
            if (Is(";"))
            {
                Take();
                continue;
            }
            var attributes = Attributes();
            var modifiers = Modifiers();
            if (IsWord("class") || IsWord("struct") || IsWord("interface") || IsWord("enum") || IsWord("record"))
            {
                var type = TypeDeclaration(file, space, outer, modifiers, attributes);
                file.Types.Add(type);
                continue;
            }
            if (IsWord("delegate"))
            {
                SkipMember();
                continue;
            }
            // [assembly: ...] lines on their own
            if (attributes.Count > 0 && modifiers.Count == 0)
                continue;
            throw Error($"expected a type declaration, found {Peek}");
        }
    }

    private string QualifiedName()
    {
        var text = new StringBuilder(Identifier());
        while (Is(".") || Is("::"))
        {
            Take();
            text.Append('.').Append(Identifier());
        }
        return text.ToString();
    }

    private List<PackageScriptAttribute> Attributes()
    {
        var list = new List<PackageScriptAttribute>();
        while (Is("["))
        {
            Take();
            if (Peek.Kind == PackageScriptTokenKind.Word && PeekAt(1).Is(":"))
            {
                Take();
                Take();
            }
            do
            {
                if (Is("]"))
                    break;
                var attribute = new PackageScriptAttribute { Name = QualifiedName() };
                if (Is("("))
                    Arguments(attribute.Arguments, ")");
                list.Add(attribute);
            }
            while (Accept(","));
            Expect("]");
        }
        return list;
    }

    private HashSet<string> Modifiers()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        while (Peek.Kind == PackageScriptTokenKind.Word && ModifierWords.Contains(Peek.Text))
        {
            // partial and async only count as modifiers in front of something
            if (Peek.Text is "partial" or "async" && PeekAt(1).Is("("))
                break;
            set.Add(Take().Text);
        }
        return set;
    }

    private PackageScriptTypeDeclaration TypeDeclaration(PackageScriptFile file, string space, PackageScriptTypeDeclaration? outer,
        HashSet<string> modifiers, List<PackageScriptAttribute> attributes)
    {
        var type = new PackageScriptTypeDeclaration { Kind = Take().Text, Namespace = space, Outer = outer, File = file.Path, Line = Peek.Line, Source = file };
        type.Modifiers.UnionWith(modifiers);
        type.Attributes.AddRange(attributes);
        if (type.Kind == "record" && (IsWord("class") || IsWord("struct")))
            Take();
        type.Name = Identifier();
        if (Is("<"))
            TypeParameterList(new List<string>());
        if (type.Kind == "enum")
        {
            if (Accept(":"))
                TypeName();
            Expect("{");
            while (!Accept("}"))
            {
                Attributes();
                var name = Identifier();
                PackageScriptExpression? value = null;
                if (Accept("="))
                    value = Expression();
                type.EnumValues.Add((name, value));
                if (!Accept(","))
                {
                    Expect("}");
                    break;
                }
            }
            Accept(";");
            return type;
        }
        if (Is("("))
            SkipParens();
        if (Accept(":"))
        {
            do
                type.BaseTypes.Add(TypeName());
            while (Accept(","));
        }
        while (IsWord("where"))
        {
            while (!Is("{") && Peek.Kind != PackageScriptTokenKind.End)
                Take();
        }
        if (Accept(";"))
            return type;
        Expect("{");
        while (!Accept("}"))
        {
            if (Peek.Kind == PackageScriptTokenKind.End)
                throw Error($"{type.Name} is never closed");
            Member(file, type);
        }
        Accept(";");
        return type;
    }

    private void SkipParens()
    {
        int depth = 0;
        do
        {
            var t = Take();
            if (t.Is("("))
                depth++;
            else if (t.Is(")"))
                depth--;
        }
        while (depth > 0 && Peek.Kind != PackageScriptTokenKind.End);
    }

    private void TypeParameterList(List<string> into)
    {
        Expect("<");
        do
        {
            Attributes();
            AcceptWord("in");
            AcceptWord("out");
            into.Add(Identifier());
        }
        while (Accept(","));
        Expect(">");
    }

    private void Member(PackageScriptFile file, PackageScriptTypeDeclaration type)
    {
        int line = Peek.Line;
        var attributes = Attributes();
        var modifiers = Modifiers();
        if (IsWord("class") || IsWord("struct") || IsWord("interface") || IsWord("enum") || IsWord("record"))
        {
            var nested = TypeDeclaration(file, type.Namespace, type, modifiers, attributes);
            type.Nested.Add(nested);
            return;
        }
        if (Is(";"))
        {
            Take();
            return;
        }
        if (Is("~") || IsWord("event") || IsWord("delegate") || IsWord("implicit") || IsWord("explicit"))
        {
            SkipMember();
            return;
        }
        var member = new PackageScriptMember { Line = line, Owner = type };
        member.Attributes.AddRange(attributes);
        member.Modifiers.UnionWith(modifiers);
        if (Peek.Kind == PackageScriptTokenKind.Word && Peek.Text == type.Name && PeekAt(1).Is("("))
        {
            Take();
            member.Kind = PackageScriptMemberKind.Constructor;
            member.Name = type.Name;
            member.Type = new PackageScriptTypeName { Name = "void" };
            Parameters(member.Parameters);
            if (Accept(":"))
            {
                Identifier();
                SkipParens();
            }
            MethodBody(member);
            type.Members.Add(member);
            return;
        }
        bool isConst = modifiers.Contains("const");
        var memberType = TypeName();
        if (IsWord("operator") || IsWord("this"))
        {
            SkipMember();
            return;
        }
        member.Type = memberType;
        // explicit interface members, I.Name
        var name = Identifier();
        while (Is(".") && PeekAt(1).Kind == PackageScriptTokenKind.Word)
        {
            Take();
            name = Identifier();
        }
        member.Name = name;
        if (Is("(") || Is("<"))
        {
            member.Kind = PackageScriptMemberKind.Method;
            if (Is("<"))
                TypeParameterList(member.TypeParameters);
            Parameters(member.Parameters);
            while (IsWord("where"))
            {
                while (!Is("{") && !Is(";") && !Is("=>") && Peek.Kind != PackageScriptTokenKind.End)
                    Take();
            }
            MethodBody(member);
            type.Members.Add(member);
            return;
        }
        if (Is("{") || Is("=>"))
        {
            member.Kind = PackageScriptMemberKind.Property;
            Property(member);
            type.Members.Add(member);
            return;
        }
        // fields, maybe several in one line
        member.Kind = isConst ? PackageScriptMemberKind.Const : PackageScriptMemberKind.Field;
        if (Accept("="))
            member.Initializer = VariableInitializer();
        type.Members.Add(member);
        while (Accept(","))
        {
            var more = new PackageScriptMember { Line = Peek.Line, Kind = member.Kind, Type = memberType, Owner = type };
            more.Attributes.AddRange(attributes);
            more.Modifiers.UnionWith(modifiers);
            more.Name = Identifier();
            if (Accept("="))
                more.Initializer = VariableInitializer();
            type.Members.Add(more);
        }
        Expect(";");
    }

    private PackageScriptExpression VariableInitializer()
    {
        if (Is("{"))
            return ArrayInitializer();
        return Expression();
    }

    private PackageScriptExpression ArrayInitializer()
    {
        Enter();
        var expression = new PackageScriptExpression { Kind = PackageScriptExpressionKind.ArrayInitializer, Line = Peek.Line };
        Expect("{");
        while (!Accept("}"))
        {
            expression.Items.Add(VariableInitializer());
            if (!Accept(","))
            {
                Expect("}");
                break;
            }
        }
        Leave();
        return expression;
    }

    private void Property(PackageScriptMember member)
    {
        if (Accept("=>"))
        {
            member.HasGetter = true;
            member.GetterExpression = Expression();
            Expect(";");
            return;
        }
        Expect("{");
        while (!Accept("}"))
        {
            Attributes();
            Modifiers();
            var accessor = Identifier();
            PackageScriptStatement? body = null;
            PackageScriptExpression? expression = null;
            if (Accept("=>"))
            {
                expression = Expression();
                Expect(";");
            }
            else if (Is("{"))
            {
                body = Block();
            }
            else
            {
                Expect(";");
            }
            if (accessor == "get")
            {
                member.HasGetter = true;
                member.Getter = body;
                member.GetterExpression = expression;
            }
            else if (accessor is "set" or "init")
            {
                member.HasSetter = true;
                member.Setter = body;
                member.SetterExpression = expression;
            }
        }
        if (Accept("="))
        {
            member.Initializer = VariableInitializer();
            Expect(";");
        }
    }

    private void MethodBody(PackageScriptMember member)
    {
        if (Accept("=>"))
        {
            member.ExpressionBody = Expression();
            Expect(";");
            return;
        }
        if (Accept(";"))
            return;
        member.Body = Block();
    }

    private void Parameters(List<PackageScriptParameter> into)
    {
        Expect("(");
        if (Accept(")"))
            return;
        do
        {
            Attributes();
            var parameter = new PackageScriptParameter();
            if (IsWord("out") || IsWord("ref") || IsWord("in") || IsWord("params") || IsWord("this"))
                parameter.Modifier = Take().Text;
            parameter.Type = TypeName();
            parameter.Name = Identifier();
            if (Accept("="))
                parameter.Default = Expression();
            into.Add(parameter);
        }
        while (Accept(","));
        Expect(")");
    }

    // ---------------------------------------------------------------- types

    private PackageScriptTypeName TypeName()
    {
        var type = TryTypeName() ?? throw Error($"expected a type, found {Peek}");
        return type;
    }

    // restore the token position when no type parses - xlinka
    private PackageScriptTypeName? TryTypeName()
    {
        int start = _at;
        if (Peek.Kind != PackageScriptTokenKind.Word)
            return null;
        Enter();
        try
        {
            var type = new PackageScriptTypeName();
            var name = new StringBuilder(Take().Text);
            if (Is("<"))
            {
                if (!TryTypeArguments(type.Arguments))
                {
                    _at = start;
                    return null;
                }
            }
            while ((Is(".") || Is("::")) && PeekAt(1).Kind == PackageScriptTokenKind.Word)
            {
                Take();
                name.Append('.').Append(Take().Text);
                if (Is("<"))
                {
                    type.Arguments.Clear();
                    if (!TryTypeArguments(type.Arguments))
                    {
                        _at = start;
                        return null;
                    }
                }
            }
            type.Name = name.ToString();
            if (Is("?") && !(PeekAt(1).Kind is PackageScriptTokenKind.Word or PackageScriptTokenKind.Integer or PackageScriptTokenKind.Real
                    or PackageScriptTokenKind.String or PackageScriptTokenKind.Char || PeekAt(1).Is("(") || PeekAt(1).Is("!") || PeekAt(1).Is("-")))
            {
                Take();
                type.Nullable = true;
            }
            while (Is("[") && (PeekAt(1).Is("]") || PeekAt(1).Is(",")))
            {
                Take();
                while (Accept(","))
                    type.Rank++;
                Expect("]");
                type.Rank++;
            }
            return type;
        }
        finally
        {
            Leave();
        }
    }

    private bool TryTypeArguments(List<PackageScriptTypeName> into)
    {
        int start = _at;
        Take();
        do
        {
            var argument = TryTypeName();
            if (argument == null)
            {
                _at = start;
                return false;
            }
            into.Add(argument);
        }
        while (Accept(","));
        if (!Accept(">"))
        {
            _at = start;
            into.Clear();
            return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- statements

    private PackageScriptStatement Block()
    {
        Enter();
        var block = new PackageScriptStatement { Kind = PackageScriptStatementKind.Block, Line = Peek.Line };
        Expect("{");
        while (!Accept("}"))
        {
            if (Peek.Kind == PackageScriptTokenKind.End)
                throw Error("a { is never closed");
            block.Body.Add(Statement());
        }
        Leave();
        return block;
    }

    private PackageScriptStatement Statement()
    {
        Enter();
        try
        {
            return StatementInner();
        }
        finally
        {
            Leave();
        }
    }

    private PackageScriptStatement StatementInner()
    {
        int line = Peek.Line;
        if (Is("{"))
            return Block();
        if (Accept(";"))
            return new PackageScriptStatement { Kind = PackageScriptStatementKind.Empty, Line = line };
        if (Peek.Kind == PackageScriptTokenKind.Word)
        {
            switch (Peek.Text)
            {
                case "if":
                    {
                        Take();
                        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.If, Line = line };
                        Expect("(");
                        statement.Expression = Expression();
                        Expect(")");
                        statement.Then = Statement();
                        if (AcceptWord("else"))
                            statement.Else = Statement();
                        return statement;
                    }
                case "while":
                    {
                        Take();
                        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.While, Line = line };
                        Expect("(");
                        statement.Expression = Expression();
                        Expect(")");
                        statement.Body.Add(Statement());
                        return statement;
                    }
                case "do":
                    {
                        Take();
                        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.Do, Line = line };
                        statement.Body.Add(Statement());
                        if (!AcceptWord("while"))
                            throw Error("a do loop ends with while");
                        Expect("(");
                        statement.Expression = Expression();
                        Expect(")");
                        Expect(";");
                        return statement;
                    }
                case "for":
                    {
                        Take();
                        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.For, Line = line };
                        Expect("(");
                        if (!Is(";"))
                        {
                            if (TryLocalDeclaration() is { } declaration)
                                statement.Initializers.Add(declaration);
                            else
                            {
                                do
                                    statement.Initializers.Add(new PackageScriptStatement { Kind = PackageScriptStatementKind.Expression, Line = line, Expression = Expression() });
                                while (Accept(","));
                            }
                        }
                        Expect(";");
                        if (!Is(";"))
                            statement.Expression = Expression();
                        Expect(";");
                        if (!Is(")"))
                        {
                            do
                                statement.Increments.Add(Expression());
                            while (Accept(","));
                        }
                        Expect(")");
                        statement.Body.Add(Statement());
                        return statement;
                    }
                case "foreach":
                    {
                        Take();
                        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.Foreach, Line = line };
                        Expect("(");
                        statement.Type = TypeName();
                        statement.Name = Identifier();
                        if (!AcceptWord("in"))
                            throw Error("foreach takes in");
                        statement.Expression = Expression();
                        Expect(")");
                        statement.Body.Add(Statement());
                        return statement;
                    }
                case "switch":
                    return Switch();
                case "break":
                    Take();
                    Expect(";");
                    return new PackageScriptStatement { Kind = PackageScriptStatementKind.Break, Line = line };
                case "continue":
                    Take();
                    Expect(";");
                    return new PackageScriptStatement { Kind = PackageScriptStatementKind.Continue, Line = line };
                case "return":
                    {
                        Take();
                        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.Return, Line = line };
                        if (!Is(";"))
                            statement.Expression = Expression();
                        Expect(";");
                        return statement;
                    }
                case "throw":
                    {
                        Take();
                        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.Throw, Line = line };
                        if (!Is(";"))
                            statement.Expression = Expression();
                        Expect(";");
                        return statement;
                    }
                case "try":
                case "lock":
                case "using":
                case "fixed":
                case "unsafe":
                case "checked":
                case "unchecked":
                case "goto":
                case "yield":
                    if (Peek.Text is "checked" or "unchecked" && PeekAt(1).Is("("))
                        break;
                    return Unsupported(line, Peek.Text);
            }
            // a label, name:
            if (PeekAt(1).Is(":") && !PeekAt(2).Is(":"))
                return Unsupported(line, "label");
        }
        if (TryLocalDeclaration() is { } local)
        {
            Expect(";");
            return local;
        }
        var expression = Expression();
        Expect(";");
        return new PackageScriptStatement { Kind = PackageScriptStatementKind.Expression, Line = line, Expression = expression };
    }

    // reads past a construct outside the subset so the rest of the method still reads
    private PackageScriptStatement Unsupported(int line, string what)
    {
        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.Unsupported, Line = line, Unsupported = what };
        Take();
        if (Is("("))
            SkipParens();
        if (what == "label")
        {
            Take();
            return statement;
        }
        if (Is("{"))
        {
            Block();
            while (IsWord("catch") || IsWord("finally"))
            {
                Take();
                if (Is("("))
                    SkipParens();
                if (IsWord("when"))
                {
                    Take();
                    SkipParens();
                }
                Block();
            }
            return statement;
        }
        if (what is "lock" or "using" or "fixed")
        {
            Statement();
            return statement;
        }
        while (!Is(";") && Peek.Kind != PackageScriptTokenKind.End)
            Take();
        Accept(";");
        return statement;
    }

    private PackageScriptStatement Switch()
    {
        int line = Peek.Line;
        Take();
        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.Switch, Line = line };
        Expect("(");
        statement.Expression = Expression();
        Expect(")");
        Expect("{");
        PackageScriptSwitchSection? section = null;
        while (!Accept("}"))
        {
            if (IsWord("case") || (IsWord("default") && PeekAt(1).Is(":")))
            {
                if (section == null || section.Statements.Count > 0)
                {
                    section = new PackageScriptSwitchSection();
                    statement.Sections.Add(section);
                }
                if (AcceptWord("default"))
                {
                    section.Labels.Add(null);
                }
                else
                {
                    Take();
                    section.Labels.Add(Expression());
                    if (IsWord("when"))
                        throw Error("case guards are not in the subset");
                }
                Expect(":");
                continue;
            }
            if (section == null)
                throw Error("a switch statement before its first case");
            section.Statements.Add(Statement());
        }
        return statement;
    }

    // Type name = value, ...; or var name = value; or const ... when the tokens read that way, else nothing taken
    private PackageScriptStatement? TryLocalDeclaration()
    {
        int start = _at;
        int line = Peek.Line;
        bool isConst = AcceptWord("const");
        if (Peek.Kind != PackageScriptTokenKind.Word)
        {
            _at = start;
            return null;
        }
        var type = TryTypeName();
        if (type == null || Peek.Kind != PackageScriptTokenKind.Word || !(PeekAt(1).Is("=") || PeekAt(1).Is(";") || PeekAt(1).Is(",")))
        {
            _at = start;
            return null;
        }
        var statement = new PackageScriptStatement { Kind = PackageScriptStatementKind.Local, Line = line, Type = type, IsConst = isConst };
        do
        {
            var name = Identifier();
            PackageScriptExpression? value = null;
            if (Accept("="))
                value = VariableInitializer();
            statement.Declarations.Add((name, value));
        }
        while (Accept(","));
        return statement;
    }

    // ---------------------------------------------------------------- expressions

    private PackageScriptExpression Expression()
    {
        Enter();
        try
        {
            return Assignment();
        }
        finally
        {
            Leave();
        }
    }

    private string? AssignmentOperator()
    {
        if (Peek.Kind != PackageScriptTokenKind.Symbol)
            return null;
        if (AssignOps.Contains(Peek.Text))
            return Peek.Text;
        // >>= arrives as > > =
        if (Peek.Is(">") && PeekAt(1).Is(">") && PeekAt(1).Glued && PeekAt(2).Is("=") && PeekAt(2).Glued)
            return ">>=";
        return null;
    }

    private PackageScriptExpression Assignment()
    {
        if (IsLambdaStart())
            throw Error("lambdas are not in the subset");
        var left = Conditional();
        var op = AssignmentOperator();
        if (op == null)
            return left;
        int line = Peek.Line;
        if (op == ">>=")
        {
            Take();
            Take();
        }
        Take();
        var right = Is("{") ? ArrayInitializer() : Expression();
        return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Assign, Text = op, Left = left, Right = right, Line = line };
    }

    private bool IsLambdaStart()
    {
        if (Peek.Kind == PackageScriptTokenKind.Word && PeekAt(1).Is("=>"))
            return true;
        if (!Is("("))
            return false;
        int depth = 0;
        for (int i = 0; i < 64; i++)
        {
            var t = PeekAt(i);
            if (t.Kind == PackageScriptTokenKind.End)
                return false;
            if (t.Is("("))
                depth++;
            else if (t.Is(")"))
            {
                depth--;
                if (depth == 0)
                    return PeekAt(i + 1).Is("=>");
            }
        }
        return false;
    }

    private PackageScriptExpression Conditional()
    {
        var condition = Coalesce();
        if (!Is("?"))
            return condition;
        int line = Peek.Line;
        Take();
        var whenTrue = Expression();
        Expect(":");
        var whenFalse = Expression();
        return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Conditional, Target = condition, Left = whenTrue, Right = whenFalse, Line = line };
    }

    private PackageScriptExpression Coalesce()
    {
        var left = Binary(0);
        if (!Is("??"))
            return left;
        int line = Peek.Line;
        Take();
        var right = Coalesce();
        return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Binary, Text = "??", Left = left, Right = right, Line = line };
    }

    private static readonly string[][] Levels =
    {
        new[] { "||" },
        new[] { "&&" },
        new[] { "|" },
        new[] { "^" },
        new[] { "&" },
        new[] { "==", "!=" },
        new[] { "<", ">", "<=", ">=", "is", "as" },
        new[] { "<<", ">>" },
        new[] { "+", "-" },
        new[] { "*", "/", "%" },
    };

    // the operator at this level the tokens spell here, >= and >> come in as two tokens glued together
    private (string Op, int Width)? OperatorAt(int level)
    {
        var t = Peek;
        string? op = null;
        int width = 1;
        if (t.Kind == PackageScriptTokenKind.Symbol)
        {
            op = t.Text;
            if (op == ">" && PeekAt(1).Glued)
            {
                if (PeekAt(1).Is("="))
                {
                    op = ">=";
                    width = 2;
                }
                else if (PeekAt(1).Is(">"))
                {
                    if (PeekAt(2).Is("=") && PeekAt(2).Glued)
                        return null;
                    op = ">>";
                    width = 2;
                }
            }
        }
        else if (t.Kind == PackageScriptTokenKind.Word && t.Text is "is" or "as")
        {
            op = t.Text;
        }
        if (op == null)
            return null;
        foreach (var candidate in Levels[level])
        {
            if (candidate == op)
                return (op, width);
        }
        return null;
    }

    private PackageScriptExpression Binary(int level)
    {
        if (level >= Levels.Length)
            return Unary();
        Enter();
        var left = Binary(level + 1);
        while (OperatorAt(level) is { } found)
        {
            int line = Peek.Line;
            for (int i = 0; i < found.Width; i++)
                Take();
            if (found.Op is "is" or "as")
            {
                var type = TypeName();
                if (found.Op == "is" && Peek.Kind == PackageScriptTokenKind.Word && !IsWord("and") && !IsWord("or"))
                    Take();
                left = new PackageScriptExpression
                {
                    Kind = found.Op == "is" ? PackageScriptExpressionKind.Is : PackageScriptExpressionKind.As,
                    Left = left,
                    Type = type,
                    Line = line,
                };
                continue;
            }
            var right = Binary(level + 1);
            left = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Binary, Text = found.Op, Left = left, Right = right, Line = line };
        }
        Leave();
        return left;
    }

    private PackageScriptExpression Unary()
    {
        Enter();
        try
        {
            int line = Peek.Line;
            if (Is("+") || Is("-") || Is("!") || Is("~") || Is("++") || Is("--"))
            {
                var op = Take().Text;
                var operand = Unary();
                return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Unary, Text = op, Left = operand, Line = line };
            }
            if (Is("(") && TryCast() is { } cast)
                return cast;
            return Postfix(Primary());
        }
        finally
        {
            Leave();
        }
    }

    // (Type)operand when the tokens can only mean a cast
    private PackageScriptExpression? TryCast()
    {
        int start = _at;
        int line = Peek.Line;
        Take();
        var type = TryTypeName();
        if (type == null || !Accept(")"))
        {
            _at = start;
            return null;
        }
        bool predefined = Predefined.Contains(type.Name) && type.Arguments.Count == 0;
        var next = Peek;
        bool startsOperand = next.Kind is PackageScriptTokenKind.Word or PackageScriptTokenKind.Integer or PackageScriptTokenKind.Real
            or PackageScriptTokenKind.String or PackageScriptTokenKind.Char or PackageScriptTokenKind.Interpolated
            || next.Is("(") || next.Is("!") || next.Is("~");
        if (next.Kind == PackageScriptTokenKind.Word && next.Text is "is" or "as")
            startsOperand = false;
        if (!(startsOperand || (predefined && (next.Is("-") || next.Is("+") || next.Is("++") || next.Is("--")))))
        {
            _at = start;
            return null;
        }
        var operand = Unary();
        return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Cast, Type = type, Left = operand, Line = line };
    }

    private PackageScriptExpression Primary()
    {
        var t = Peek;
        int line = t.Line;
        switch (t.Kind)
        {
            case PackageScriptTokenKind.Integer:
            case PackageScriptTokenKind.Real:
            case PackageScriptTokenKind.String:
            case PackageScriptTokenKind.Char:
                Take();
                return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Literal, LiteralKind = t.Kind, Text = t.Text, Line = line };
            case PackageScriptTokenKind.Interpolated:
                Take();
                return Interpolated(t.Text, line);
            case PackageScriptTokenKind.Symbol:
                if (t.Is("("))
                {
                    Take();
                    var inner = Expression();
                    Expect(")");
                    return inner;
                }
                throw Error($"expected a value, found {t}");
            case PackageScriptTokenKind.Word:
                break;
            default:
                throw Error($"expected a value, found {t}");
        }
        switch (t.Text)
        {
            case "true":
            case "false":
            case "null":
                Take();
                return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Literal, LiteralKind = PackageScriptTokenKind.Word, Text = t.Text, Line = line };
            case "this":
                Take();
                return new PackageScriptExpression { Kind = PackageScriptExpressionKind.This, Line = line };
            case "base":
                Take();
                return new PackageScriptExpression { Kind = PackageScriptExpressionKind.Base, Line = line };
            case "new":
                return New();
            case "typeof":
                {
                    Take();
                    Expect("(");
                    var type = TypeName();
                    Expect(")");
                    return new PackageScriptExpression { Kind = PackageScriptExpressionKind.TypeOf, Type = type, Line = line };
                }
            case "nameof":
                {
                    Take();
                    Expect("(");
                    var inner = Expression();
                    Expect(")");
                    return new PackageScriptExpression { Kind = PackageScriptExpressionKind.NameOf, Left = inner, Line = line };
                }
            case "default":
                {
                    Take();
                    var expression = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Default, Line = line };
                    if (Accept("("))
                    {
                        expression.Type = TypeName();
                        Expect(")");
                    }
                    return expression;
                }
            case "checked":
            case "unchecked":
                {
                    Take();
                    Expect("(");
                    var inner = Expression();
                    Expect(")");
                    return inner;
                }
            case "delegate":
                throw Error("anonymous methods are not in the subset");
            case "out":
            case "ref":
                throw Error($"'{t.Text}' only stands in front of an argument");
        }
        if (Predefined.Contains(t.Text))
        {
            Take();
            return new PackageScriptExpression { Kind = PackageScriptExpressionKind.PredefinedType, Text = t.Text, Line = line };
        }
        Take();
        var name = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = t.Text, Line = line };
        if (Is("<"))
            TryGenericArguments(name);
        return name;
    }

    // Name<T> only when what follows reads as the end of a generic name, else < is less than
    private void TryGenericArguments(PackageScriptExpression into)
    {
        int start = _at;
        var arguments = new List<PackageScriptTypeName>();
        if (!TryTypeArguments(arguments))
        {
            _at = start;
            return;
        }
        var next = Peek;
        bool generic = next.Is("(") || next.Is(")") || next.Is("]") || next.Is("}") || next.Is(":") || next.Is(";") || next.Is(",")
            || next.Is(".") || next.Is("?") || next.Is("==") || next.Is("!=") || next.Is("|") || next.Is("^") || next.Is("&&")
            || next.Is("||") || next.Is("&") || next.Is("[") || next.Kind == PackageScriptTokenKind.End;
        if (!generic)
        {
            _at = start;
            return;
        }
        into.TypeArguments.AddRange(arguments);
    }

    private PackageScriptExpression New()
    {
        int line = Peek.Line;
        Take();
        if (Is("["))
        {
            Take();
            Expect("]");
            var implicitArray = new PackageScriptExpression { Kind = PackageScriptExpressionKind.NewArray, Line = line };
            implicitArray.Items.AddRange(ArrayInitializer().Items);
            return implicitArray;
        }
        if (Is("("))
            throw Error("target-typed new is not in the subset");
        // the element type without its [] so new T[n] reads its size
        var start = _at;
        var type = new PackageScriptTypeName();
        var name = new StringBuilder(Identifier());
        if (Is("<"))
            TryTypeArguments(type.Arguments);
        while ((Is(".") || Is("::")) && PeekAt(1).Kind == PackageScriptTokenKind.Word)
        {
            Take();
            name.Append('.').Append(Identifier());
            if (Is("<"))
            {
                type.Arguments.Clear();
                TryTypeArguments(type.Arguments);
            }
        }
        type.Name = name.ToString();
        if (Is("["))
        {
            var array = new PackageScriptExpression { Kind = PackageScriptExpressionKind.NewArray, Line = line };
            Take();
            if (!Is("]"))
            {
                do
                    array.Arguments.Add(new PackageScriptArgument { Value = Expression() });
                while (Accept(","));
            }
            Expect("]");
            int rank = 1;
            while (Is("[") && PeekAt(1).Is("]"))
            {
                Take();
                Take();
                rank++;
            }
            type.Rank = rank;
            array.Type = type;
            if (Is("{"))
                array.Items.AddRange(ArrayInitializer().Items);
            return array;
        }
        var made = new PackageScriptExpression { Kind = PackageScriptExpressionKind.New, Type = type, Line = line };
        if (Is("("))
            Arguments(made.Arguments, ")");
        if (Is("{"))
            throw Error("object initialisers are not in the subset");
        _ = start;
        return made;
    }

    private PackageScriptExpression Postfix(PackageScriptExpression expression)
    {
        while (true)
        {
            int line = Peek.Line;
            if (Is(".") || Is("?."))
            {
                bool conditional = Take().Text == "?.";
                if (conditional)
                    throw Error("?. is not in the subset");
                var member = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Member, Target = expression, Text = Identifier(), Line = line };
                if (Is("<"))
                    TryGenericArguments(member);
                expression = member;
                continue;
            }
            if (Is("("))
            {
                var call = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Invoke, Target = expression, Line = line };
                Arguments(call.Arguments, ")");
                expression = call;
                continue;
            }
            if (Is("["))
            {
                var index = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Index, Target = expression, Line = line };
                Take();
                do
                    index.Arguments.Add(new PackageScriptArgument { Value = Expression() });
                while (Accept(","));
                Expect("]");
                expression = index;
                continue;
            }
            if (Is("++") || Is("--"))
            {
                expression = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Postfix, Text = Take().Text, Left = expression, Line = line };
                continue;
            }
            return expression;
        }
    }

    private void Arguments(List<PackageScriptArgument> into, string close)
    {
        Enter();
        Expect("(");
        if (!Accept(close))
        {
            do
            {
                var argument = new PackageScriptArgument();
                if (Peek.Kind == PackageScriptTokenKind.Word && PeekAt(1).Is(":") && !PeekAt(2).Is(":"))
                {
                    argument.Name = Take().Text;
                    Take();
                }
                if (IsWord("out") || IsWord("ref") || IsWord("in"))
                {
                    argument.Modifier = Take().Text;
                    // out var x and out Type x declare x right there
                    if (argument.Modifier == "out" && Peek.Kind == PackageScriptTokenKind.Word)
                    {
                        int start = _at;
                        int line = Peek.Line;
                        var type = TryTypeName();
                        if (type != null && Peek.Kind == PackageScriptTokenKind.Word && (PeekAt(1).Is(",") || PeekAt(1).Is(")")))
                        {
                            argument.Value = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Declaration, Type = type, Text = Identifier(), Line = line };
                            into.Add(argument);
                            continue;
                        }
                        _at = start;
                    }
                }
                argument.Value = Expression();
                into.Add(argument);
            }
            while (Accept(","));
            Expect(close);
        }
        Leave();
    }

    // $"..." text with escapes worked out, each {hole[,alignment][:format]} read as an expression
    private static PackageScriptExpression Interpolated(string raw, int line)
    {
        bool verbatim = raw.StartsWith('@');
        if (verbatim)
            raw = raw[1..];
        var expression = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Interpolated, Line = line };
        var text = new StringBuilder();
        int at = 0;
        while (at < raw.Length)
        {
            char c = raw[at];
            if (c == '{')
            {
                if (at + 1 < raw.Length && raw[at + 1] == '{')
                {
                    text.Append('{');
                    at += 2;
                    continue;
                }
                if (text.Length > 0)
                {
                    expression.Parts.Add(new PackageScriptInterpolation { Text = text.ToString() });
                    text.Clear();
                }
                int end = HoleEnd(raw, at + 1, out int formatAt, out int alignAt);
                if (end < 0)
                    throw new PackageScriptException(line, "an interpolated string hole is never closed");
                int valueEnd = alignAt >= 0 ? alignAt : formatAt >= 0 ? formatAt : end;
                var part = new PackageScriptInterpolation { Value = ParseHole(raw[(at + 1)..valueEnd], line) };
                if (formatAt >= 0)
                    part.Format = raw[(formatAt + 1)..end];
                expression.Parts.Add(part);
                at = end + 1;
                continue;
            }
            if (c == '}' && at + 1 < raw.Length && raw[at + 1] == '}')
            {
                text.Append('}');
                at += 2;
                continue;
            }
            if (c == '\\' && !verbatim && at + 1 < raw.Length)
            {
                char e = raw[at + 1];
                text.Append(e switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', _ => e });
                at += 2;
                continue;
            }
            if (c == '"' && verbatim && at + 1 < raw.Length && raw[at + 1] == '"')
            {
                text.Append('"');
                at += 2;
                continue;
            }
            text.Append(c);
            at++;
        }
        if (text.Length > 0)
            expression.Parts.Add(new PackageScriptInterpolation { Text = text.ToString() });
        return expression;
    }

    private static int HoleEnd(string raw, int at, out int formatAt, out int alignAt)
    {
        formatAt = -1;
        alignAt = -1;
        int depth = 0;
        while (at < raw.Length)
        {
            char c = raw[at];
            if (c == '"')
            {
                at++;
                while (at < raw.Length && raw[at] != '"')
                    at += raw[at] == '\\' ? 2 : 1;
                at++;
                continue;
            }
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']')
                depth--;
            else if (c == '}')
            {
                if (depth == 0)
                    return at;
                depth--;
            }
            else if (depth == 0 && formatAt < 0 && c == ':')
                formatAt = at;
            else if (depth == 0 && formatAt < 0 && alignAt < 0 && c == ',')
                alignAt = at;
            at++;
        }
        return -1;
    }
}
