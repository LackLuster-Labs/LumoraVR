// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text;

namespace Lumora.Script.LoomSharp;

// one pass over the code, stops at the first # line, the layout and order tables after it are read by line
// comments are kept to one side with the token they sit before, the parser hands them to statements
// a < glued to a word opens a signature read as raw text to its matching >, so list<dict<string,int>> and
// a:int|r:float3 come back exactly as written -xlinka
internal sealed class LoomLexer
{
    private readonly string _text;
    private int _at;
    private int _line = 1;
    private int _lineStart;

    public List<LoomToken> Tokens { get; } = new();

    // every // comment before the first # line, in text order
    public List<LoomComment> Comments { get; } = new();

    // offset of the first # line, -1 when there is none
    public int DirectiveAt { get; private set; } = -1;
    public int DirectiveLine { get; private set; }

    public LoomLexer(string text)
    {
        _text = text;
    }

    public static bool IsSignatureChar(char c)
        => char.IsAsciiLetterOrDigit(c) || c is '_' or ',' or ':' or '|' or '*' or '.' or '<' or '>';

    public static bool IsIdChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-';

    public void Run()
    {
        while (true)
        {
            SkipSpaceAndComments();
            if (_at >= _text.Length)
                break;
            char c = _text[_at];
            if (c == '#')
            {
                if (!OnlySpaceBefore(_at))
                    throw new LoomSyntaxException(Here(1), "a # line starts at the beginning of its line");
                DirectiveAt = _lineStart;
                DirectiveLine = _line;
                break;
            }
            int start = _at;
            if (char.IsAsciiLetter(c) || c == '_')
            {
                while (_at < _text.Length && (char.IsAsciiLetterOrDigit(_text[_at]) || _text[_at] == '_'))
                    _at++;
                Add(LoomTokenKind.Word, _text[start.._at], start);
                if (_at < _text.Length && _text[_at] == '<')
                    ReadSignature();
                continue;
            }
            if (char.IsAsciiDigit(c))
            {
                ReadNumber();
                continue;
            }
            switch (c)
            {
                case '"':
                    Add(LoomTokenKind.String, ReadString(), start);
                    continue;
                case '@':
                    _at++;
                    while (_at < _text.Length && IsIdChar(_text[_at]))
                        _at++;
                    if (_at == start + 1)
                        throw new LoomSyntaxException(Span(start, 1), "@ is followed by a node id");
                    Add(LoomTokenKind.NodeId, _text[(start + 1).._at], start);
                    continue;
                case '(': Single(LoomTokenKind.LeftParen); continue;
                case ')': Single(LoomTokenKind.RightParen); continue;
                case '{': Single(LoomTokenKind.LeftBrace); continue;
                case '}': Single(LoomTokenKind.RightBrace); continue;
                case '[': Single(LoomTokenKind.LeftBracket); continue;
                case ']': Single(LoomTokenKind.RightBracket); continue;
                case ',': Single(LoomTokenKind.Comma); continue;
                case ';': Single(LoomTokenKind.Semicolon); continue;
                case ':': Single(LoomTokenKind.Colon); continue;
                case '.': Single(LoomTokenKind.Dot); continue;
                case '&':
                    if (Next('&')) { Double(LoomTokenKind.Operator); continue; }
                    Single(LoomTokenKind.Ampersand);
                    continue;
                case '|':
                    if (Next('|')) { Double(LoomTokenKind.Operator); continue; }
                    break;
                case '=':
                    if (Next('=')) { Double(LoomTokenKind.Operator); continue; }
                    Single(LoomTokenKind.Equals);
                    continue;
                case '!':
                case '<':
                case '>':
                    if (Next('=')) { Double(LoomTokenKind.Operator); continue; }
                    Single(LoomTokenKind.Operator);
                    continue;
                case '*':
                case '/':
                case '%':
                    Single(LoomTokenKind.Operator);
                    continue;
                case '+':
                    if (Next('=')) { Double(LoomTokenKind.PlusEquals); continue; }
                    if (Next('+')) { Double(LoomTokenKind.PlusPlus); continue; }
                    Single(LoomTokenKind.Operator);
                    continue;
                case '-':
                    if (Next('=')) { Double(LoomTokenKind.MinusEquals); continue; }
                    if (Next('-')) { Double(LoomTokenKind.MinusMinus); continue; }
                    if (Next('>')) { Double(LoomTokenKind.Arrow); continue; }
                    Single(LoomTokenKind.Minus);
                    continue;
            }
            throw new LoomSyntaxException(Span(start, 1), $"'{Show(c)}' has no meaning here");
        }
        Tokens.Add(new LoomToken(LoomTokenKind.End, string.Empty, Here(0)));
    }

    private bool Next(char c) => _at + 1 < _text.Length && _text[_at + 1] == c;

    private void Single(LoomTokenKind kind)
    {
        Add(kind, _text.Substring(_at, 1), _at);
        _at++;
    }

    private void Double(LoomTokenKind kind)
    {
        Add(kind, _text.Substring(_at, 2), _at);
        _at += 2;
    }

    private void Add(LoomTokenKind kind, string text, int start)
        => Tokens.Add(new LoomToken(kind, text, Span(start, _at - start)));

    private LoomSpan Span(int start, int length) => new(start, length, _line, start - _lineStart + 1);

    private LoomSpan Here(int length) => Span(_at, length);

    private bool OnlySpaceBefore(int at)
    {
        for (int i = _lineStart; i < at; i++)
        {
            if (_text[i] != ' ' && _text[i] != '\t')
                return false;
        }
        return true;
    }

    private void SkipSpaceAndComments()
    {
        while (_at < _text.Length)
        {
            char c = _text[_at];
            if (c == '\n')
            {
                _at++;
                _line++;
                _lineStart = _at;
            }
            else if (c is ' ' or '\t' or '\r')
            {
                _at++;
            }
            else if (c == '/' && Next('/'))
            {
                int start = _at;
                bool ownLine = OnlySpaceBefore(start);
                while (_at < _text.Length && _text[_at] != '\n')
                    _at++;
                Comments.Add(new LoomComment(start, _line, Tokens.Count, ownLine, _text[(start + 2).._at].TrimEnd()));
            }
            else
            {
                break;
            }
        }
    }

    // <...> glued to the word before it. a quoted one keeps any text, a bare one only what a type or sig is made of
    private void ReadSignature()
    {
        int start = _at;
        _at++;
        if (_at < _text.Length && _text[_at] == '"')
        {
            var quoted = ReadString();
            if (_at >= _text.Length || _text[_at] != '>')
                throw new LoomSyntaxException(Span(start, _at - start), "a quoted signature ends with >");
            _at++;
            Tokens.Add(new LoomToken(LoomTokenKind.QuotedSignature, quoted, Span(start, _at - start)));
            return;
        }
        int depth = 1;
        int inner = _at;
        while (_at < _text.Length)
        {
            char c = _text[_at];
            if (c == '<')
                depth++;
            else if (c == '>' && --depth == 0)
                break;
            else if (!IsSignatureChar(c))
                throw new LoomSyntaxException(Here(1), $"'{Show(c)}' cannot stand in a bare <...>; put the signature in quotes");
            _at++;
        }
        if (depth != 0)
            throw new LoomSyntaxException(Span(start, _at - start), "this < has no matching >");
        var raw = _text[inner.._at];
        _at++;
        Tokens.Add(new LoomToken(LoomTokenKind.Signature, raw, Span(start, _at - start)));
    }

    private void ReadNumber()
    {
        int start = _at;
        while (_at < _text.Length && char.IsAsciiDigit(_text[_at]))
            _at++;
        if (_at + 1 < _text.Length && _text[_at] == '.' && char.IsAsciiDigit(_text[_at + 1]))
        {
            _at++;
            while (_at < _text.Length && char.IsAsciiDigit(_text[_at]))
                _at++;
        }
        if (_at < _text.Length && (_text[_at] == 'e' || _text[_at] == 'E'))
        {
            int mark = _at;
            _at++;
            if (_at < _text.Length && (_text[_at] == '+' || _text[_at] == '-'))
                _at++;
            if (_at >= _text.Length || !char.IsAsciiDigit(_text[_at]))
                throw new LoomSyntaxException(Span(mark, _at - mark), "an exponent needs digits");
            while (_at < _text.Length && char.IsAsciiDigit(_text[_at]))
                _at++;
        }
        if (_at < _text.Length && _text[_at] is 'f' or 'F' or 'd' or 'D' or 'L')
            _at++;
        if (_at < _text.Length && (char.IsAsciiLetterOrDigit(_text[_at]) || _text[_at] == '_'))
            throw new LoomSyntaxException(Here(1), "a number runs straight into a word");
        Add(LoomTokenKind.Number, _text[start.._at], start);
    }

    private string ReadString()
    {
        int start = _at;
        _at++;
        var text = new StringBuilder();
        while (true)
        {
            if (_at >= _text.Length || _text[_at] == '\n')
                throw new LoomSyntaxException(Span(start, _at - start), "this string has no closing quote");
            char c = _text[_at++];
            if (c == '"')
                break;
            if (c != '\\')
            {
                text.Append(c);
                continue;
            }
            if (_at >= _text.Length)
                throw new LoomSyntaxException(Span(start, _at - start), "this string has no closing quote");
            char e = _text[_at++];
            switch (e)
            {
                case '\\': text.Append('\\'); break;
                case '"': text.Append('"'); break;
                case 'n': text.Append('\n'); break;
                case 'r': text.Append('\r'); break;
                case 't': text.Append('\t'); break;
                case '0': text.Append('\0'); break;
                case 'u':
                    if (_at + 4 > _text.Length)
                        throw new LoomSyntaxException(Span(_at - 2, 2), "\\u takes four hex digits");
                    int code = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        int digit = HexDigit(_text[_at + i]);
                        if (digit < 0)
                            throw new LoomSyntaxException(Span(_at - 2, 6), "\\u takes four hex digits");
                        code = code * 16 + digit;
                    }
                    _at += 4;
                    text.Append((char)code);
                    break;
                default:
                    throw new LoomSyntaxException(Span(_at - 2, 2), $"'\\{Show(e)}' is not an escape");
            }
        }
        return text.ToString();
    }

    private static int HexDigit(char c)
        => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

    private static string Show(char c) => c < ' ' || c > '~' ? $"\\u{(int)c:x4}" : c.ToString();
}
