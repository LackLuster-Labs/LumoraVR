// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Math;

namespace Lumora.Script.LoomSharp;

// Resolve names during lowering, not parsing. Every nested read must call Enter to enforce the depth cap. - xlinka
internal sealed class LoomParser
{
    private readonly string _text;
    private readonly LoomLimits _limits;
    private List<LoomToken> _tokens = null!;
    private int _at;
    private int _depth;
    private List<LoomComment> _comments = null!;
    private bool[] _claimed = null!;
    private int _lead;
    private List<LoomComment>? _firstLead;
    private int _inItem;

    private LoomParser(string text, LoomLimits limits)
    {
        _text = text;
        _limits = limits;
    }

    public static LoomUnit Parse(string text, LoomLimits limits)
    {
        var parser = new LoomParser(text, limits);
        return parser.Unit();
    }

    private LoomUnit Unit()
    {
        var lexer = new LoomLexer(_text);
        lexer.Run();
        _tokens = lexer.Tokens;
        _comments = lexer.Comments;
        _claimed = new bool[_comments.Count];
        var unit = new LoomUnit { Span = Peek.Span };
        ExpectWord("loom");
        var version = Expect(LoomTokenKind.Number, "the text version");
        if (!int.TryParse(version.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v != LoomSpelling.TextVersion)
            throw new LoomSyntaxException(version.Span, $"this build reads loom {LoomSpelling.TextVersion} text");
        unit.Version = v;
        Expect(LoomTokenKind.Semicolon, "';'");
        while (Peek.Kind != LoomTokenKind.End)
        {
            bool first = unit.Items.Count == 0;
            if (first)
                _firstLead = new List<LoomComment>();
            var item = Item();
            if (first)
                SplitHeader(unit, item);
            unit.Items.Add(item);
        }
        var rest = Join(Unclaimed());
        if (unit.Items.Count == 0)
            unit.Header = rest;
        else
            unit.Footer = rest;
        if (lexer.DirectiveAt >= 0)
            Tables(unit, lexer.DirectiveAt, lexer.DirectiveLine);
        return unit;
    }

    // ---------------------------------------------------------------- tokens

    private LoomToken Peek => _tokens[_at];

    private LoomToken PeekAt(int ahead) => _tokens[Math.Min(_at + ahead, _tokens.Count - 1)];

    private LoomToken Take() => _tokens[_at < _tokens.Count - 1 ? _at++ : _at];

    private bool IsWord(string word) => Peek.Kind == LoomTokenKind.Word && Peek.Text == word;

    private bool Accept(LoomTokenKind kind)
    {
        if (Peek.Kind != kind)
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

    private LoomToken Expect(LoomTokenKind kind, string what)
    {
        if (Peek.Kind != kind)
            throw new LoomSyntaxException(Peek.Span, $"expected {what}, found {Peek}");
        return Take();
    }

    private void ExpectWord(string word)
    {
        if (!AcceptWord(word))
            throw new LoomSyntaxException(Peek.Span, $"expected '{word}', found {Peek}");
    }

    private string Symbol(string what)
    {
        var token = Expect(LoomTokenKind.Word, what);
        if (!LoomSpelling.IsSymbol(token.Text))
            throw new LoomSyntaxException(token.Span, $"'{token.Text}' cannot be a name here");
        return token.Text;
    }

    // a port, exit or argument name, keywords welcome since a port can be called "in" or "true"
    private string Word(string what) => Expect(LoomTokenKind.Word, what).Text;

    private void Enter()
    {
        if (++_depth > _limits.MaxParseDepth)
            throw new LoomSyntaxException(Peek.Span, $"nested deeper than {_limits.MaxParseDepth}");
        LoomSyntaxException.Room(Peek.Span);
    }

    private void Leave() => _depth--;

    private string? GluedSignature(bool typeOnly = false)
    {
        if (Peek.Kind == LoomTokenKind.Signature)
            return Take().Text;
        if (Peek.Kind == LoomTokenKind.QuotedSignature)
        {
            if (typeOnly)
                throw new LoomSyntaxException(Peek.Span, "a type with other characters is written whole in quotes");
            return Take().Text;
        }
        return null;
    }

    private string TypeName()
    {
        if (Peek.Kind == LoomTokenKind.String)
            return Take().Text;
        var word = Expect(LoomTokenKind.Word, "a type");
        var arguments = GluedSignature(typeOnly: true);
        return arguments == null ? word.Text : word.Text + "<" + arguments + ">";
    }

    // ---------------------------------------------------------------- comments

    // own line comments before this token go above whatever starts at it, any end of line one nothing took yet too
    // inside an item an end of line comment is left for the statement round it, which takes it when it finishes
    private string? Leading(int token, List<LoomComment>? taken = null)
    {
        List<string>? lines = null;
        for (int i = _lead; i < _comments.Count && _comments[i].Next <= token; i++)
        {
            if (_claimed[i] || _inItem > 0 && !_comments[i].OwnLine)
                continue;
            _claimed[i] = true;
            (lines ??= new List<string>()).Add(_comments[i].Text);
            taken?.Add(_comments[i]);
        }
        while (_lead < _comments.Count && _claimed[_lead])
            _lead++;
        return lines == null ? null : string.Join("\n", lines);
    }

    // end of line comments after any token from first to last, a statement finishing takes the ones it holds that
    // nothing inside it took
    private string? Trailing(int first, int last)
    {
        string? end = null;
        for (int i = _lead; i < _comments.Count && _comments[i].Next - 1 <= last; i++)
        {
            var comment = _comments[i];
            if (_claimed[i] || comment.OwnLine || comment.Next - 1 < first)
                continue;
            _claimed[i] = true;
            end = end == null ? comment.Text : end + " //" + comment.Text;
        }
        return end;
    }

    private List<LoomComment> Unclaimed()
    {
        var rest = new List<LoomComment>();
        for (int i = 0; i < _comments.Count; i++)
        {
            if (!_claimed[i])
            {
                _claimed[i] = true;
                rest.Add(_comments[i]);
            }
        }
        return rest;
    }

    private static string? Join(List<LoomComment> comments)
    {
        if (comments.Count == 0)
            return null;
        var lines = new string[comments.Count];
        for (int i = 0; i < lines.Length; i++)
            lines[i] = comments[i].Text;
        return string.Join("\n", lines);
    }

    // comments above the first item are the file's own when a blank line parts them from it or it is a ref, else the
    // block straight above it is that item's and anything a blank line further up is the file's
    private void SplitHeader(LoomUnit unit, LoomItem item)
    {
        var lead = _firstLead!;
        _firstLead = null;
        if (lead.Count == 0)
            return;
        int split;
        if (item is LoomRefItem || item.Span.Line - lead[^1].Line > 1)
            split = lead.Count;
        else
        {
            split = 0;
            for (int i = lead.Count - 1; i > 0; i--)
            {
                if (lead[i].Line - lead[i - 1].Line > 1)
                {
                    split = i;
                    break;
                }
            }
        }
        unit.Header = Join(lead.GetRange(0, split));
        item.Note = Join(lead.GetRange(split, lead.Count - split));
    }

    // ---------------------------------------------------------------- items

    private LoomItem Item()
    {
        var start = Peek.Span;
        int firstToken = _at;
        var note = Leading(firstToken, _firstLead);
        _inItem++;
        LoomItem item;
        switch (Peek.Kind == LoomTokenKind.Word ? Peek.Text : string.Empty)
        {
            case "ref":
                item = Ref();
                break;
            case "stored":
            case "local":
            case "const":
                item = Declaration();
                break;
            case "let":
                Take();
                var name = Symbol("a name");
                Expect(LoomTokenKind.Equals, "'='");
                var value = NodeExpression();
                Expect(LoomTokenKind.Semicolon, "';'");
                item = new LoomLetItem { Name = name, Value = value };
                break;
            case "on":
                Take();
                var call = Call(allowKeyword: false);
                var alias = AcceptWord("as") ? Symbol("a name") : null;
                item = new LoomEventItem { Call = call, Alias = alias, Body = Block() };
                break;
            case "func":
                item = Function();
                break;
            case "chain":
                Take();
                var label = Symbol("a label");
                item = new LoomChainItem { Label = label, Body = Block() };
                break;
            case "unreached":
                Take();
                item = new LoomChainItem { Body = Block() };
                break;
            case "node":
                item = Raw();
                break;
            case "wire":
                Take();
                bool flow = AcceptWord("flow");
                if (!flow)
                    ExpectWord("data");
                var from = Target();
                Expect(LoomTokenKind.Arrow, "'->'");
                var to = Target();
                Expect(LoomTokenKind.Semicolon, "';'");
                item = new LoomWireItem { IsFlow = flow, From = from, To = to };
                break;
            default:
                bool drive = AcceptWord("drive");
                var top = IsWord("display") ? Call(allowKeyword: true) : NodeExpression();
                var named = AcceptWord("as") ? Symbol("a name") : null;
                Expect(LoomTokenKind.Semicolon, "';'");
                item = new LoomTopItem { IsDrive = drive, Value = top, Alias = named };
                break;
        }
        _inItem--;
        item.Span = start;
        item.Note = note;
        item.EndNote = Trailing(firstToken, _at - 1);
        return item;
    }

    private LoomRefItem Ref()
    {
        Take();
        var item = new LoomRefItem { Type = TypeName() };
        if (Peek.Kind == LoomTokenKind.String)
        {
            item.Name = Take().Text;
            ExpectWord("as");
            item.Alias = Symbol("a name");
        }
        else
        {
            item.Name = Symbol("a name");
        }
        if (Accept(LoomTokenKind.Equals))
            item.Path = Expect(LoomTokenKind.String, "a path in quotes").Text;
        Expect(LoomTokenKind.Semicolon, "';'");
        return item;
    }

    private LoomDeclarationItem Declaration()
    {
        var kind = Take().Text switch
        {
            "stored" => LoomDeclarationKind.Stored,
            "local" => LoomDeclarationKind.Local,
            _ => LoomDeclarationKind.Const,
        };
        var item = new LoomDeclarationItem { Kind = kind, Type = TypeName() };
        if (kind == LoomDeclarationKind.Const)
            item.Alias = Symbol("a name");
        else if (AcceptWord("as"))
            item.Alias = Symbol("a name");
        else if (Peek.Kind == LoomTokenKind.String)
        {
            item.Name = Take().Text;
            ExpectWord("as");
            item.Alias = Symbol("a name");
        }
        else
            item.Name = Symbol("a name");
        if (Accept(LoomTokenKind.Equals))
            item.Initial = Expression();
        Expect(LoomTokenKind.Semicolon, "';'");
        return item;
    }

    private LoomFunctionItem Function()
    {
        Take();
        var item = new LoomFunctionItem();
        if (AcceptWord("as"))
            item.Alias = Symbol("a name");
        else if (Peek.Kind == LoomTokenKind.String)
        {
            item.Name = Take().Text;
            ExpectWord("as");
            item.Alias = Symbol("a name");
        }
        else
            item.Name = Symbol("a name");
        if (Peek.Kind == LoomTokenKind.LeftParen)
        {
            item.Parameters = Parameters();
            if (Accept(LoomTokenKind.Arrow))
                item.Results.AddRange(Parameters());
        }
        item.Body = Block();
        return item;
    }

    private List<LoomParameter> Parameters()
    {
        var list = new List<LoomParameter>();
        Expect(LoomTokenKind.LeftParen, "'('");
        if (Accept(LoomTokenKind.RightParen))
            return list;
        do
        {
            var span = Peek.Span;
            var type = TypeName();
            list.Add(new LoomParameter { Type = type, Name = Word("a port name"), Span = span });
        }
        while (Accept(LoomTokenKind.Comma));
        Expect(LoomTokenKind.RightParen, "')'");
        return list;
    }

    private LoomRawItem Raw()
    {
        Take();
        var item = new LoomRawItem { Alias = Symbol("a name") };
        Expect(LoomTokenKind.Equals, "'='");
        item.Type = Word("a node type");
        item.Signature = GluedSignature();
        if (IsWord("v") && PeekAt(1).Kind == LoomTokenKind.Number)
        {
            Take();
            var number = Take();
            if (!int.TryParse(number.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int version) || version < 1 || version > 1_000_000)
                throw new LoomSyntaxException(number.Span, "a version is a whole number from 1");
            item.Version = version;
        }
        if (Peek.Kind == LoomTokenKind.LeftParen)
            Arguments(item.Arguments);
        if (Accept(LoomTokenKind.LeftBrace))
        {
            while (!Accept(LoomTokenKind.RightBrace))
            {
                var span = Peek.Span;
                var exit = Word("an exit name");
                Expect(LoomTokenKind.Arrow, "'->'");
                item.Exits.Add(new LoomRawExit { Exit = exit, Target = Target(), Span = span });
                Expect(LoomTokenKind.Semicolon, "';'");
            }
        }
        Expect(LoomTokenKind.Semicolon, "';'");
        return item;
    }

    private LoomTarget Target()
    {
        var span = Peek.Span;
        if (Peek.Kind == LoomTokenKind.NodeId)
        {
            var id = Take().Text;
            Expect(LoomTokenKind.Dot, "'.' and a port");
            return new LoomTarget { Name = id, IsNodeId = true, Port = Word("a port name"), Span = span };
        }
        var target = new LoomTarget { Name = Symbol("a label"), Span = span };
        if (Accept(LoomTokenKind.Dot))
            target.Port = Word("a port name");
        return target;
    }

    // ---------------------------------------------------------------- statements

    private LoomBlock Block()
    {
        Enter();
        var block = new LoomBlock { Span = Peek.Span };
        Expect(LoomTokenKind.LeftBrace, "'{'");
        while (!Accept(LoomTokenKind.RightBrace))
        {
            if (Peek.Kind == LoomTokenKind.End)
                throw new LoomSyntaxException(block.Span, "this { has no matching }");
            block.Statements.Add(Statement());
        }
        Leave();
        return block;
    }

    private LoomStatement Statement()
    {
        var start = Peek.Span;
        int firstToken = _at;
        var note = Leading(firstToken);
        if (Peek.Kind != LoomTokenKind.Word)
            throw new LoomSyntaxException(start, $"expected a statement, found {Peek}");
        LoomStatement statement;
        switch (Peek.Text)
        {
            case "if":
                statement = If();
                break;
            case "while":
            case "repeat":
            case "for":
            case "foreach":
                {
                    var keyword = Take().Text;
                    var call = KeywordCall(keyword, needsArguments: true);
                    var node = new LoomNodeStatement { Keyword = keyword, Call = call };
                    if (AcceptWord("as"))
                        node.Alias = Symbol("a name");
                    node.Main = Block();
                    statement = node;
                    break;
                }
            case "sequence":
            case "waiting":
                {
                    var keyword = Take().Text;
                    var call = KeywordCall(keyword, needsArguments: false);
                    var node = new LoomNodeStatement { Keyword = keyword, Call = call };
                    if (AcceptWord("as"))
                        node.Alias = Symbol("a name");
                    Enter();
                    Expect(LoomTokenKind.LeftBrace, "'{'");
                    while (!Accept(LoomTokenKind.RightBrace))
                        node.Steps.Add(Block());
                    Leave();
                    statement = node;
                    break;
                }
            case "pulse":
                {
                    Take();
                    Expect(LoomTokenKind.Semicolon, "';'");
                    statement = new LoomNodeStatement { Keyword = "pulse" };
                    break;
                }
            case "goto":
                Take();
                var target = Target();
                Expect(LoomTokenKind.Semicolon, "';'");
                statement = new LoomGotoStatement { Target = target };
                break;
            case "return":
                {
                    Take();
                    var node = new LoomReturnStatement();
                    if (Peek.Kind == LoomTokenKind.LeftParen)
                        Arguments(node.Arguments);
                    Expect(LoomTokenKind.Semicolon, "';'");
                    statement = node;
                    break;
                }
            case "var":
                {
                    Take();
                    var alias = Symbol("a name");
                    Expect(LoomTokenKind.Equals, "'='");
                    var node = CallStatement(alias);
                    node.UsesVar = true;
                    statement = node;
                    break;
                }
            default:
                statement = PeekAt(1).Kind switch
                {
                    LoomTokenKind.Equals or LoomTokenKind.PlusEquals or LoomTokenKind.MinusEquals or LoomTokenKind.PlusPlus
                        or LoomTokenKind.MinusMinus => Assign(),
                    _ => CallStatement(null),
                };
                break;
        }
        statement.Span = start;
        statement.Note = note;
        statement.EndNote = Trailing(firstToken, _at - 1);
        return statement;
    }

    private LoomCall KeywordCall(string keyword, bool needsArguments)
    {
        var call = new LoomCall { Name = keyword, Span = Peek.Span, Signature = GluedSignature() };
        if (needsArguments || Peek.Kind == LoomTokenKind.LeftParen)
            Arguments(call.Arguments);
        return call;
    }

    private LoomNodeStatement If()
    {
        Enter();
        Take();
        var node = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", needsArguments: true) };
        if (AcceptWord("as"))
            node.Alias = Symbol("a name");
        node.Main = Block();
        if (AcceptWord("else"))
        {
            if (IsWord("if"))
            {
                var span = Peek.Span;
                var nested = If();
                nested.Span = span;
                var block = new LoomBlock { Span = span };
                block.Statements.Add(nested);
                node.Else = block;
            }
            else
            {
                node.Else = Block();
            }
        }
        Leave();
        return node;
    }

    private LoomAssignStatement Assign()
    {
        var name = Symbol("a stored or local value");
        var op = Take();
        var node = new LoomAssignStatement { Name = name };
        switch (op.Kind)
        {
            case LoomTokenKind.PlusPlus:
                node.Kind = LoomAssignKind.Increment;
                break;
            case LoomTokenKind.MinusMinus:
                node.Kind = LoomAssignKind.Decrement;
                break;
            default:
                node.Kind = op.Kind == LoomTokenKind.Equals ? LoomAssignKind.Write
                    : op.Kind == LoomTokenKind.PlusEquals ? LoomAssignKind.Add : LoomAssignKind.Subtract;
                node.Value = Expression();
                break;
        }
        Expect(LoomTokenKind.Semicolon, "';'");
        return node;
    }

    private LoomNodeStatement CallStatement(string? alias)
    {
        var node = new LoomNodeStatement { Call = Call(allowKeyword: false), Alias = alias };
        if (AcceptWord("as"))
        {
            if (node.Alias != null)
                throw new LoomSyntaxException(Peek.Span, "this node already has a name from var");
            node.Alias = Symbol("a name");
        }
        if (Peek.Kind == LoomTokenKind.LeftBrace)
        {
            Enter();
            Take();
            while (!Accept(LoomTokenKind.RightBrace))
            {
                var span = Peek.Span;
                var exit = Word("an exit name");
                Expect(LoomTokenKind.Colon, "':'");
                node.Exits.Add(new LoomExitBlock { Exit = exit, Block = Block(), Span = span });
            }
            Leave();
            Accept(LoomTokenKind.Semicolon);
        }
        else
        {
            Expect(LoomTokenKind.Semicolon, "';'");
        }
        return node;
    }

    // ---------------------------------------------------------------- expressions

    // allowKeyword lets display stand as a call, the one keyword that names a node
    private LoomCall Call(bool allowKeyword)
    {
        var span = Peek.Span;
        var name = Expect(LoomTokenKind.Word, "a node or Function name");
        if (LoomSpelling.IsKeyword(name.Text) && !(allowKeyword && name.Text == "display"))
            throw new LoomSyntaxException(name.Span, $"'{name.Text}' cannot be called here");
        var call = new LoomCall { Name = name.Text, Signature = GluedSignature(), Span = span };
        Arguments(call.Arguments);
        return call;
    }

    private void Arguments(List<LoomArgument> into)
    {
        Enter();
        Expect(LoomTokenKind.LeftParen, "'('");
        if (!Accept(LoomTokenKind.RightParen))
        {
            do
            {
                var span = Peek.Span;
                var argument = new LoomArgument { Span = span };
                if (Peek.Kind == LoomTokenKind.Word && PeekAt(1).Kind == LoomTokenKind.Colon)
                {
                    argument.Name = Take().Text;
                    Take();
                }
                if (IsWord("_"))
                    Take();
                else
                    argument.Value = Expression();
                into.Add(argument);
            }
            while (Accept(LoomTokenKind.Comma));
            Expect(LoomTokenKind.RightParen, "')'");
        }
        Leave();
    }

    // a call or an operator, something that makes a node of its own
    private LoomExpression NodeExpression()
    {
        var span = Peek.Span;
        var expression = Expression();
        if (expression is not (LoomCall or LoomOperator))
            throw new LoomSyntaxException(span, "this names a node: a call or an operator");
        return expression;
    }

    // operators by precedence on two lists, no recursion per level. a run of one operator with no parentheses
    // folds into one node, a + b + c, which is how a node with three inputs reads -xlinka
    private LoomExpression Expression()
    {
        Enter();
        var operands = new List<LoomExpression> { Operand() };
        var operators = new List<(string Op, LoomSpan Span)>();
        while (BinaryOperator() is { } op)
        {
            var span = Take().Span;
            int precedence = LoomOperator.Precedence(op);
            while (operators.Count > 0 && LoomOperator.Precedence(operators[^1].Op) >= precedence)
                Reduce(operands, operators);
            operators.Add((op, span));
            operands.Add(Operand());
        }
        while (operators.Count > 0)
            Reduce(operands, operators);
        Leave();
        return operands[0];
    }

    private string? BinaryOperator() => Peek.Kind switch
    {
        LoomTokenKind.Operator when Peek.Text != "!" => Peek.Text,
        LoomTokenKind.Minus => "-",
        _ => null,
    };

    private static void Reduce(List<LoomExpression> operands, List<(string Op, LoomSpan Span)> operators)
    {
        var (op, span) = operators[^1];
        operators.RemoveAt(operators.Count - 1);
        var right = operands[^1];
        operands.RemoveAt(operands.Count - 1);
        var left = operands[^1];
        if (left is LoomOperator { Parenthesized: false, IsUnary: false } chain && chain.Op == op)
        {
            chain.Operands.Add(right);
            return;
        }
        var made = new LoomOperator { Op = op, Span = left.Span };
        made.Operands.Add(left);
        made.Operands.Add(right);
        operands[^1] = made;
    }

    // prefix ! and - then a value and its .port reads. a minus straight before a number is that number's sign
    private LoomExpression Operand()
    {
        var prefixes = new List<(string Op, LoomSpan Span)>();
        while (true)
        {
            if (Peek.Kind == LoomTokenKind.Operator && Peek.Text == "!")
                prefixes.Add(("!", Take().Span));
            else if (Peek.Kind == LoomTokenKind.Minus && PeekAt(1).Kind != LoomTokenKind.Number)
                prefixes.Add(("-", Take().Span));
            else
                break;
            Enter();
        }
        var span = Peek.Span;
        var expression = Primary();
        if (expression.Span.IsNone)
            expression.Span = span;
        while (Accept(LoomTokenKind.Dot))
            expression = new LoomMemberExpression { Target = expression, Port = Word("an output name"), Span = span };
        for (int i = prefixes.Count - 1; i >= 0; i--)
        {
            var unary = new LoomOperator { Op = prefixes[i].Op, Span = prefixes[i].Span };
            unary.Operands.Add(expression);
            expression = unary;
            Leave();
        }
        return expression;
    }

    // only a parenthesis and a call go deeper, every other value is read in its own frame so the recursive path
    // stays small
    private LoomExpression Primary()
    {
        var kind = Peek.Kind;
        if (kind == LoomTokenKind.LeftParen)
        {
            Take();
            var inner = Expression();
            Expect(LoomTokenKind.RightParen, "')'");
            if (inner is LoomOperator grouped)
                grouped.Parenthesized = true;
            return inner;
        }
        if (kind == LoomTokenKind.Word && Peek.Text != "ref"
            && PeekAt(1).Kind is LoomTokenKind.LeftParen or LoomTokenKind.Signature or LoomTokenKind.QuotedSignature)
            return Call(allowKeyword: false);
        return Leaf();
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private LoomExpression Leaf()
    {
        var token = Peek;
        switch (token.Kind)
        {
            case LoomTokenKind.Number:
                Take();
                return new LoomLiteral { Kind = LoomLiteralKind.Number, Number = Number(token, negative: false), NumberType = LoomSpelling.NumberTypeOf(token.Text) };
            case LoomTokenKind.Minus:
                Take();
                var digits = Expect(LoomTokenKind.Number, "a number after -");
                return new LoomLiteral { Kind = LoomLiteralKind.Number, Number = Number(digits, negative: true), NumberType = LoomSpelling.NumberTypeOf(digits.Text) };
            case LoomTokenKind.String:
                Take();
                return new LoomLiteral { Kind = LoomLiteralKind.String, Text = token.Text };
            case LoomTokenKind.LeftBracket:
                return Numbers();
            case LoomTokenKind.Ampersand:
                Take();
                return new LoomPointer { Name = Symbol("a name after &") };
            case LoomTokenKind.NodeId:
                Take();
                return new LoomNameExpression { Name = token.Text, IsNodeId = true };
            case LoomTokenKind.Word:
                switch (token.Text)
                {
                    case "true":
                    case "false":
                        Take();
                        return new LoomLiteral { Kind = LoomLiteralKind.Bool, Bool = token.Text == "true" };
                    case "null":
                        Take();
                        return new LoomLiteral { Kind = LoomLiteralKind.Null };
                    case "ref":
                        {
                            Take();
                            Expect(LoomTokenKind.LeftParen, "'('");
                            var slot = Expect(LoomTokenKind.Number, "a binding number");
                            if (!int.TryParse(slot.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                                throw new LoomSyntaxException(slot.Span, "a binding number is a whole number");
                            Expect(LoomTokenKind.RightParen, "')'");
                            return new LoomLiteral { Kind = LoomLiteralKind.Binding, Binding = index };
                        }
                }
                return new LoomNameExpression { Name = Symbol("a name") };
        }
        throw new LoomSyntaxException(token.Span, $"expected a value, found {token}");
    }

    private LoomLiteral Numbers()
    {
        var open = Take();
        var numbers = new List<double>();
        if (!Accept(LoomTokenKind.RightBracket))
        {
            do
            {
                bool negative = Accept(LoomTokenKind.Minus);
                numbers.Add(Number(Expect(LoomTokenKind.Number, "a number"), negative));
            }
            while (Accept(LoomTokenKind.Comma));
            Expect(LoomTokenKind.RightBracket, "']'");
        }
        if (numbers.Count == 0 || numbers.Count > GraphLimits.Default.MaxNumbersPerValue)
            throw new LoomSyntaxException(open.Span, $"a list of numbers holds 1 to {GraphLimits.Default.MaxNumbersPerValue}");
        return new LoomLiteral { Kind = LoomLiteralKind.Numbers, Numbers = numbers.ToArray() };
    }

    private static double Number(LoomToken token, bool negative)
    {
        if (!LoomSpelling.TryNumber(token.Text, out double value))
            throw new LoomSyntaxException(token.Span, $"'{token.Text}' is not a finite number");
        return negative ? -value : value;
    }

    // ---------------------------------------------------------------- layout and order

    private void Tables(LoomUnit unit, int from, int firstLine)
    {
        bool inLayout = false;
        int line = firstLine;
        int at = from;
        while (at < _text.Length)
        {
            int end = _text.IndexOf('\n', at);
            if (end < 0)
                end = _text.Length;
            var raw = _text[at..end];
            var span = new LoomSpan(at, raw.Length, line, 1);
            TableLine(unit, raw.Trim(), span, ref inLayout);
            at = end + 1;
            line++;
        }
    }

    private void TableLine(LoomUnit unit, string text, LoomSpan span, ref bool inLayout)
    {
        if (text.Length == 0 || text.StartsWith("//", StringComparison.Ordinal))
            return;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words[0] == "#layout")
        {
            if (unit.HasLayout || words.Length != 1)
                throw new LoomSyntaxException(span, "one #layout line, on its own");
            unit.HasLayout = true;
            inLayout = true;
            return;
        }
        if (words[0] == "#order")
        {
            inLayout = false;
            if (words.Length < 2)
                throw new LoomSyntaxException(span, "#order names nodes, data or flow");
            var order = new int[words.Length - 2];
            for (int i = 2; i < words.Length; i++)
            {
                if (!int.TryParse(words[i], NumberStyles.None, CultureInfo.InvariantCulture, out order[i - 2]))
                    throw new LoomSyntaxException(span, $"'{words[i]}' is not a position");
            }
            switch (words[1])
            {
                case "nodes" when unit.NodeOrder == null:
                    unit.NodeOrder = order;
                    break;
                case "data" when unit.DataOrder == null:
                    unit.DataOrder = order;
                    break;
                case "flow" when unit.FlowOrder == null:
                    unit.FlowOrder = order;
                    break;
                default:
                    throw new LoomSyntaxException(span, $"#order {words[1]} is not one of nodes, data or flow, or is given twice");
            }
            return;
        }
        if (words[0].StartsWith('#'))
            throw new LoomSyntaxException(span, $"'{words[0]}' is not a table this build reads");
        if (!inLayout)
            throw new LoomSyntaxException(span, "a layout line comes after #layout");
        if (words.Length < 2 || !GraphNode.IsValidId(words[0]) || !NodePort.IsValidName(words[1]))
            throw new LoomSyntaxException(span, "a layout line starts with a node id and its type");
        var entry = new LoomLayoutLine { Id = words[0], Type = words[1], Span = span };
        int at = 2;
        while (at < words.Length)
        {
            if (words[at] == "at" && entry.Position == null)
            {
                entry.Position = new float3(Float(words, at + 1, span), Float(words, at + 2, span), Float(words, at + 3, span));
                at += 4;
            }
            else if (words[at] == "rot" && entry.Rotation == null)
            {
                entry.Rotation = new floatQ(Float(words, at + 1, span), Float(words, at + 2, span), Float(words, at + 3, span),
                    Float(words, at + 4, span));
                at += 5;
            }
            else
            {
                entry.Extras.Add(words[at]);
                at++;
            }
        }
        unit.Layout.Add(entry);
    }

    private static float Float(string[] words, int at, LoomSpan span)
    {
        if (at >= words.Length || !LoomSpelling.TryFloat(words[at], out float value))
            throw new LoomSyntaxException(span, "at takes three numbers and rot four");
        return value;
    }
}
