// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// the atlas never repacks so cached glyph UVs stay valid till the font gains glyphs, see CacheGeneration -xlinka
public sealed class TextShaper
{
    // U+FFFC placeholder for an inline sprite, the shaper reserves a square advance and the renderer draws the sprite
    // there not a glyph -xlinka
    public const int SpriteGlyph = 0xFFFC;

    public readonly struct PositionedGlyph
    {
        public readonly FontAsset Font;
        public readonly int Codepoint;
        public readonly GlyphMetrics Metrics;
        public readonly Rect UV;
        public readonly float X;
        // index of the codepoint in the shaped string, maps a glyph back to per-char data like rich text per-char colour
        public readonly int SourceIndex;
        // where the glyph is drawn. X stays in reading order for carets, selection and cutting, an RTL run draws
        // mirrored inside its own span
        // so DrawX only differs from X there
        public readonly float DrawX;
        // set only for a joined emoji, every other glyph works its length out from its codepoint
        private readonly int _clusterLength;

        // chars of the shaped string this glyph stands for from SourceIndex, 2 for a surrogate pair and the whole run
        // for a joined emoji, whose Codepoint is the run's first
        public int SourceLength => _clusterLength != 0 ? _clusterLength : Codepoint > 0xFFFF ? 2 : 1;

        public PositionedGlyph(FontAsset font, int codepoint, in GlyphMetrics metrics, in Rect uv, float x, int sourceIndex)
            : this(font, codepoint, metrics, uv, x, sourceIndex, x)
        {
        }

        public PositionedGlyph(FontAsset font, int codepoint, in GlyphMetrics metrics, in Rect uv, float x, int sourceIndex, int clusterLength)
            : this(font, codepoint, metrics, uv, x, sourceIndex, x)
        {
            _clusterLength = clusterLength;
        }

        private PositionedGlyph(FontAsset font, int codepoint, in GlyphMetrics metrics, in Rect uv, float x, int sourceIndex, float drawX)
        {
            Font = font;
            Codepoint = codepoint;
            Metrics = metrics;
            UV = uv;
            X = x;
            SourceIndex = sourceIndex;
            DrawX = drawX;
            _clusterLength = 0;
        }

        private PositionedGlyph(in PositionedGlyph from, float x, float drawX)
        {
            this = from;
            X = x;
            DrawX = drawX;
        }

        public PositionedGlyph WithX(float x) => new(this, x, x);
        public PositionedGlyph WithDrawX(float drawX) => new(this, X, drawX);
    }

    // a space or tab, no glyph of its own. kept so a caret after one moves past it instead of waiting for the next
    // letter - xlinka
    public readonly struct Space
    {
        public readonly int SourceIndex;
        public readonly float X;
        public readonly float Width;

        public Space(int sourceIndex, float x, float width)
        {
            SourceIndex = sourceIndex;
            X = x;
            Width = width;
        }
    }

    public sealed class Line
    {
        public readonly List<PositionedGlyph> Glyphs = new();
        public readonly List<Space> Spaces = new();
        public float Width;
        public float MaxSizeScale = 1f;   // largest per-glyph size multiplier on this line
        public bool HardBreak;            // ended at an explicit newline not a wrap so justify leaves it alone
        public int BreakIndex = -1;       // source index of that newline
        public float FontHeightScale = 1f;

        // spaces at the end hang past Width, a caret after them still goes there
        public float CaretEnd
        {
            get
            {
                if (Spaces.Count == 0)
                    return Width;
                var last = Spaces[^1];
                return System.Math.Max(Width, last.X + last.Width);
            }
        }

        // x of a caret in front of source index, false when the index lies past this line
        public bool CaretAt(int sourceIndex, out float x)
        {
            int best = int.MaxValue;
            x = 0f;
            for (int i = 0; i < Glyphs.Count; i++)
            {
                if (Glyphs[i].SourceIndex < sourceIndex)
                    continue;
                best = Glyphs[i].SourceIndex;
                x = Glyphs[i].X;
                break;
            }
            for (int i = 0; i < Spaces.Count; i++)
            {
                if (Spaces[i].SourceIndex < sourceIndex)
                    continue;
                if (Spaces[i].SourceIndex < best)
                {
                    best = Spaces[i].SourceIndex;
                    x = Spaces[i].X;
                }
                break;
            }
            if (best != int.MaxValue)
                return true;
            // right before the newline is the end of this line, not the start of the next one
            if (HardBreak && sourceIndex <= BreakIndex)
            {
                x = CaretEnd;
                return true;
            }
            return false;
        }
    }

    private readonly List<Line> _lines = new();

    // replay glyph lookups after an atlas change to avoid reshaping unaffected text - xlinka
    private struct Lookup
    {
        public FontSet Set;
        public int Codepoint;
        public float Size;
        public bool Found;
        public FontAsset? Font;
        public TextureAsset? Atlas;
        public GlyphMetrics Metrics;
        public Rect UV;
        // a joined emoji looked up whole, Codepoint is then its first
        public string? Cluster;

        public readonly bool Find(out GlyphMetrics metrics, out Rect uv, out FontAsset? font)
            => Cluster != null
                ? Set.TryGetCluster(Cluster, Codepoint, Size, out metrics, out uv, out font, out _)
                : Set.TryGetGlyph(Codepoint, Size, out metrics, out uv, out font);
    }

    private readonly List<Lookup> _lookups = new();

    // off by default, only a caller that replays them pays for keeping them
    public bool KeepLookups { get; set; }

    // on, a word wider than the line stays whole and runs past the edge instead of breaking there. a fit that would
    // rather shrink than cut a word measures with it on - xlinka
    public bool KeepWords { get; set; }

    // on, spaces at the start of the text or after a newline take their room instead of collapsing. a field being
    // typed in wants them or a caret after them never moves - xlinka
    public bool KeepLeadingSpaces { get; set; }

    private bool _valid;
    private string? _shapedContent;
    private FontSet? _shapedFont;
    private float _shapedSize;
    private bool _shapedWrap;
    private bool _shapedKeepWords;
    // a word ran wider than the line last shape, only then does KeepWords change the lines
    private bool _wordTooWide;
    private bool _shapedKeepLeading;
    // a line started on a space last shape, only then does KeepLeadingSpaces change the lines
    private bool _leadingSpace;
    private float _shapedMaxWidth;
    private int _shapedGeneration;
    private IReadOnlyList<float>? _shapedScales;
    private IReadOnlyList<bool>? _shapedNobr;
    private IReadOnlyList<(int Index, FontSet? Font)>? _shapedFonts;

    private float _size;
    private bool _wrap;
    private IReadOnlyList<float>? _sizeScales;
    private IReadOnlyList<float>? _spriteAspects;
    private IReadOnlyList<float>? _shapedAspects;
    private IReadOnlyList<bool>? _nobr;
    // sparse (source index, FontSet) font markers, char i shapes with the last marker at or before i
    // null Font = default, null list = default font everywhere -xlinka
    private IReadOnlyList<(int Index, FontSet? Font)>? _fontMarks;

    public IReadOnlyList<Line> Lines => _lines;

    public float MaxLineWidth
    {
        get
        {
            float width = 0f;
            for (int i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].Width > width)
                    width = _lines[i].Width;
            }
            return width;
        }
    }

    // no-op when every input matches the cached shape, true when it reshaped
    public bool Shape(FontSet font, string content, float size, bool wrap, float maxWidth, IReadOnlyList<float>? sizeScales = null, IReadOnlyList<bool>? nobr = null,
        IReadOnlyList<(int Index, FontSet? Font)>? fontMarks = null, IReadOnlyList<float>? spriteAspects = null)
    {
        int generation = font.CacheGeneration;
        // size scales, nobr flags and font marks can change behind the same list reference, sneaky, so any of them
        // skips the cache
        // uniform text still caches
        if (sizeScales == null
            && nobr == null
            && fontMarks == null
            && spriteAspects == null
            && _valid
            && _shapedScales == null
            && _shapedNobr == null
            && _shapedFonts == null
            && _shapedAspects == null
            && ReferenceEquals(_shapedFont, font)
            && _shapedContent == content
            && _shapedSize == size
            && _shapedWrap == wrap
            && (_shapedKeepWords == KeepWords || !_wordTooWide)
            && (_shapedKeepLeading == KeepLeadingSpaces || !_leadingSpace)
            && _shapedMaxWidth == maxWidth
            && _shapedGeneration == generation)
        {
            return false;
        }

        _size = size;
        _wrap = wrap;
        _sizeScales = sizeScales;
        _nobr = nobr;
        _fontMarks = fontMarks;
        _spriteAspects = spriteAspects;
        BuildLines(font, ArabicForms.Shape(HangulSyllables.Compose(content)), maxWidth);
        for (int i = 0; i < _lines.Count; i++)
            BidiOrder.Apply(_lines[i]);

        _shapedFont = font;
        _shapedContent = content;
        _shapedSize = size;
        _shapedWrap = wrap;
        _shapedKeepWords = KeepWords;
        _shapedKeepLeading = KeepLeadingSpaces;
        _shapedMaxWidth = maxWidth;
        _shapedGeneration = generation;
        _shapedScales = sizeScales;
        _shapedNobr = nobr;
        _shapedFonts = fontMarks;
        _shapedAspects = spriteAspects;
        _valid = true;
        return true;
    }

    public void Invalidate()
    {
        _valid = false;
    }

    // call before Shape when the content may hold new glyphs
    // background: new glyphs are drawn on the glyph thread and land a frame or more later, for text that rebuilds when
    // its font moves. measuring callers keep it off, they read widths straight back
    public static void RequestGlyphs(FontSet font, string content, float size, IReadOnlyList<(int Index, FontSet? Font)>? fontMarks = null,
        bool background = false)
    {
        if (font == null || string.IsNullOrEmpty(content))
            return;

        content = ArabicForms.Shape(HangulSyllables.Compose(content));
        if (EmojiClusters.MayHold(content))
        {
            RequestWithClusters(font, content, size, fontMarks, background);
            return;
        }
        for (int i = 0; i < content.Length; i++)
        {
            int cp = CodepointAt(content, i);
            if (cp > 0xFFFF) i++;
            if (cp == '\r' || cp == '\n' || cp == '\t' || cp == SpriteGlyph) continue;
            ResolveFont(fontMarks, i, font).RequestGlyph(cp, size, background);
        }
    }

    // the same asks plus each emoji cluster whole. its codepoints still get asked for one by one, they draw it until the
    // joined glyph lands or when the font has none
    private static void RequestWithClusters(FontSet font, string content, float size, IReadOnlyList<(int Index, FontSet? Font)>? fontMarks,
        bool background)
    {
        int clusterEnd = 0;
        for (int i = 0; i < content.Length; i++)
        {
            int start = i;
            int cp = CodepointAt(content, i);
            if (cp > 0xFFFF) i++;
            if (cp == '\r' || cp == '\n' || cp == '\t' || cp == SpriteGlyph) continue;
            var set = ResolveFont(fontMarks, i, font);
            set.RequestGlyph(cp, size, background);
            if (start >= clusterEnd && EmojiClusters.LengthAt(content, start) is int length and > 0)
            {
                set.RequestCluster(content.Substring(start, length), cp, size, background);
                clusterEnd = start + length;
            }
        }
    }

    // a half pair, a name cut through the middle of an emoji, reads as the replacement mark. ConvertToUtf32 throws on
    // one and that took the whole canvas drawing it down - xlinka
    private static int CodepointAt(string content, int index)
    {
        char c = content[index];
        if (char.IsHighSurrogate(c) && index + 1 < content.Length && char.IsLowSurrogate(content[index + 1]))
            return char.ConvertToUtf32(c, content[index + 1]);
        return char.IsSurrogate(c) ? 0xFFFD : c;
    }

    // shared by RequestGlyphs and the instance path. a char uses the last marker at or before it, null Font = default -xlinka
    private static FontSet ResolveFont(IReadOnlyList<(int Index, FontSet? Font)>? marks, int sourceIndex, FontSet defaultFont)
    {
        if (marks == null)
            return defaultFont;
        FontSet? f = null;
        for (int i = 0; i < marks.Count && marks[i].Index <= sourceIndex; i++)
            f = marks[i].Font;
        return f ?? defaultFont;
    }

    // true when every lookup the last shape made still gets the same glyph, font, atlas, metrics and uv, so the same
    // inputs would shape exactly the same lines. false with nothing kept
    public bool LookupsStillHold()
    {
        if (!KeepLookups || !_valid)
            return false;
        for (int i = 0; i < _lookups.Count; i++)
        {
            var kept = _lookups[i];
            bool found = kept.Find(out var metrics, out var uv, out var glyphFont);
            if (found != kept.Found || !ReferenceEquals(glyphFont, kept.Font))
                return false;
            if (!found)
                continue;
            if (!ReferenceEquals(glyphFont?.AtlasTexture, kept.Atlas) || !uv.Equals(kept.UV)
                || metrics.Advance != kept.Metrics.Advance || metrics.Offset != kept.Metrics.Offset || metrics.Size != kept.Metrics.Size)
                return false;
        }
        return true;
    }

    // every lookup of the last shape came from the set's first font, which holds the glyph itself with the same uv and
    // metrics right now: no machine font, no stand-in '?', nothing missing. while that font's AtlasEpoch holds, nothing
    // another font gains can change what these lookups get -xlinka
    public bool AllOwnedBy(FontSet set, FontAsset first)
    {
        if (!KeepLookups || !_valid)
            return false;
        for (int i = 0; i < _lookups.Count; i++)
        {
            var kept = _lookups[i];
            if (!kept.Found || kept.Cluster != null || !ReferenceEquals(kept.Set, set) || !ReferenceEquals(kept.Font, first)
                || !ReferenceEquals(first.AtlasTexture, kept.Atlas))
                return false;
            if (!first.TryGetGlyph(kept.Codepoint, kept.Size, out var metrics, out var uv) || !uv.Equals(kept.UV)
                || metrics.Advance != kept.Metrics.Advance || metrics.Offset != kept.Metrics.Offset || metrics.Size != kept.Metrics.Size)
                return false;
        }
        return true;
    }

    // missing glyphs can change this layout when a font grows
    // otherwise one cached glyph per font catches the bloody atlas moving - xlinka
    private bool _missed;
    private readonly List<Lookup> _probes = new();

    // true when the last shape found every glyph and none of it has moved since
    public bool FoundAllStill()
    {
        if (!_valid || _missed)
            return false;
        for (int i = 0; i < _probes.Count; i++)
        {
            var probe = _probes[i];
            if (!probe.Find(out var metrics, out var uv, out var font)
                || !ReferenceEquals(font, probe.Font) || !ReferenceEquals(font?.AtlasTexture, probe.Atlas) || !uv.Equals(probe.UV)
                || metrics.Advance != probe.Metrics.Advance || metrics.Size != probe.Metrics.Size)
                return false;
        }
        return true;
    }

    private void Probe(FontSet set, int codepoint, float size, FontAsset? font, in GlyphMetrics metrics, in Rect uv, string? cluster = null)
    {
        for (int i = 0; i < _probes.Count; i++)
        {
            if (ReferenceEquals(_probes[i].Font, font))
                return;
        }
        _probes.Add(new Lookup { Set = set, Codepoint = codepoint, Size = size, Found = true, Font = font, Atlas = font?.AtlasTexture, Metrics = metrics, UV = uv,
            Cluster = cluster });
    }

    // a cluster the font can't join is no miss, the codepoints draw it. one still being worked out is
    private bool LookUpCluster(FontSet set, string cluster, int first, float size, out GlyphMetrics metrics, out Rect uv, out FontAsset? glyphFont)
    {
        bool found = set.TryGetCluster(cluster, first, size, out metrics, out uv, out glyphFont, out bool pending);
        if (found)
            Probe(set, first, size, glyphFont, metrics, uv, cluster);
        else if (pending)
            _missed = true;
        if (KeepLookups)
        {
            _lookups.Add(new Lookup
            {
                Set = set,
                Codepoint = first,
                Size = size,
                Found = found,
                Font = glyphFont,
                Atlas = found ? glyphFont?.AtlasTexture : null,
                Metrics = metrics,
                UV = uv,
                Cluster = cluster,
            });
        }
        return found && glyphFont != null;
    }

    private bool LookUp(FontSet set, int codepoint, float size, out GlyphMetrics metrics, out Rect uv, out FontAsset? glyphFont)
    {
        bool found = set.TryGetGlyph(codepoint, size, out metrics, out uv, out glyphFont);
        if (!found)
            _missed = true;
        else
            Probe(set, codepoint, size, glyphFont, metrics, uv);
        if (KeepLookups)
        {
            _lookups.Add(new Lookup
            {
                Set = set,
                Codepoint = codepoint,
                Size = size,
                Found = found,
                Font = glyphFont,
                Atlas = found ? glyphFont?.AtlasTexture : null,
                Metrics = metrics,
                UV = uv,
            });
        }
        return found;
    }

    private void BuildLines(FontSet font, string content, float maxWidth)
    {
        _lines.Clear();
        _lookups.Clear();
        _probes.Clear();
        _missed = false;
        _wordTooWide = false;
        _leadingSpace = false;
        if (string.IsNullOrEmpty(content))
            return;

        var line = new Line();
        var word = new Line();
        float pendingWhitespace = 0f;
        int prevWordCodepoint = 0;
        FontAsset? prevWordFont = null;
        int lastInWord = 0;
        bool clusters = EmojiClusters.MayHold(content);
        int clusterEnd = 0;

        for (int i = 0; i < content.Length; i++)
        {
            int start = i;
            int cp = CodepointAt(content, i);
            if (cp > 0xFFFF) i++;
            if (cp == '\r') continue;

            if (cp == '\n')
            {
                FlushWord(ref line, ref word, ref pendingWhitespace, maxWidth);
                line.HardBreak = true;
                line.BreakIndex = start;
                _lines.Add(line);
                line = new Line();
                pendingWhitespace = 0f;
                prevWordCodepoint = 0;
                prevWordFont = null;
                lastInWord = 0;
                continue;
            }

            if (IsCollapsibleWhitespace(cp))
            {
                if (IsNoBreak(start))
                {
                    // nbsp inside a <nobr> run stays IN the current word so wrap can't split there, the whole run
                    // flushes as one unit -xlinka
                    AppendCodepoint(font, word, cp, start, ref prevWordCodepoint, ref prevWordFont);
                    lastInWord = cp;
                    continue;
                }
                lastInWord = 0;

                FlushWord(ref line, ref word, ref pendingWhitespace, maxWidth);
                if (line.Width > 0f)
                {
                    float advance = MeasureWhitespace(font, cp);
                    line.Spaces.Add(new Space(start, line.Width + pendingWhitespace, advance));
                    pendingWhitespace += advance;
                }
                else
                {
                    // only the start of the text or a line after a newline gets here, a wrapped line starts on its word
                    _leadingSpace = true;
                    float advance = KeepLeadingSpaces ? MeasureWhitespace(font, cp) : 0f;
                    line.Spaces.Add(new Space(start, line.Width, advance));
                    line.Width += advance;
                }

                prevWordCodepoint = 0;
                prevWordFont = null;
                continue;
            }

            // chinese and japanese have no spaces, a line may break between any two of their characters but never before
            // closing punctuation or after an opening bracket. hangul isn't in it, korean breaks at its spaces -xlinka
            if (_wrap && word.Glyphs.Count > 0 && lastInWord != 0 && !IsNoBreak(start) && CjkBreakBetween(lastInWord, cp))
            {
                FlushWord(ref line, ref word, ref pendingWhitespace, maxWidth);
                prevWordCodepoint = 0;
                prevWordFont = null;
            }

            // a word wider than the line breaks at the edge, like long links or one key held down, a nobr run stays whole -xlinka
            if (_wrap && maxWidth > 0f && word.Glyphs.Count > 0 && !IsNoBreak(start)
                && word.Width + AdvanceOf(font, cp, start) > maxWidth)
            {
                _wordTooWide = true;
                if (!KeepWords)
                {
                    FlushWord(ref line, ref word, ref pendingWhitespace, maxWidth);
                    prevWordCodepoint = 0;
                    prevWordFont = null;
                }
            }

            if (clusters && start >= clusterEnd)
            {
                int taken = AppendCluster(font, word, content, start, ref prevWordCodepoint, ref prevWordFont);
                if (taken > 0)
                {
                    i = start + taken - 1;
                    lastInWord = cp;
                    continue;
                }
                // one that didn't join goes codepoint by codepoint to its end, no smaller cluster out of its tail
                clusterEnd = start - taken;
            }

            AppendCodepoint(font, word, cp, start, ref prevWordCodepoint, ref prevWordFont);
            lastInWord = cp;
        }

        FlushWord(ref line, ref word, ref pendingWhitespace, maxWidth);
        _lines.Add(line);
    }

    // a joined emoji as one glyph standing for its whole run, the rest of the run draws nothing. 0 when no cluster
    // starts here, minus its length when its font doesn't join it, then the codepoints go one by one as ever
    private int AppendCluster(FontSet font, Line target, string content, int start, ref int prevCodepoint, ref FontAsset? prevFont)
    {
        int length = EmojiClusters.LengthAt(content, start);
        if (length == 0)
            return 0;
        float scale = 1f;
        if (_sizeScales != null && (uint)start < (uint)_sizeScales.Count)
            scale = _sizeScales[start];
        float gsize = _size * scale;
        int first = CodepointAt(content, start);
        if (!LookUpCluster(ResolveFont(start, font), content.Substring(start, length), first, gsize, out var metrics, out var uv, out var glyphFont))
            return -length;
        if (scale > target.MaxSizeScale)
            target.MaxSizeScale = scale;
        target.Glyphs.Add(new PositionedGlyph(glyphFont!, first, metrics, uv, target.Width, start, length));
        target.Width += metrics.Advance;
        prevCodepoint = 0;
        prevFont = null;
        return length;
    }

    private float AdvanceOf(FontSet font, int codepoint, int sourceIndex)
    {
        float scale = _sizeScales != null && (uint)sourceIndex < (uint)_sizeScales.Count ? _sizeScales[sourceIndex] : 1f;
        float gsize = _size * scale;
        if (codepoint == SpriteGlyph)
            return gsize;
        return LookUp(ResolveFont(sourceIndex, font), codepoint, gsize, out var metrics, out _, out _) ? metrics.Advance : 0f;
    }

    private void FlushWord(ref Line line, ref Line word, ref float pendingWhitespace, float maxWidth)
    {
        if (word.Width <= 0f && word.Glyphs.Count == 0) return;

        float spacer = line.Width > 0f ? pendingWhitespace : 0f;
        if (_wrap && maxWidth > 0f && line.Width > 0f && line.Width + spacer + word.Width > maxWidth)
        {
            _lines.Add(line);
            line = new Line();
            spacer = 0f;
        }

        AppendLayout(line, word, line.Width + spacer);
        word = new Line();
        pendingWhitespace = 0f;
    }

    private static bool IsCollapsibleWhitespace(int codepoint)
        => codepoint == ' ' || codepoint == '\t';

    // the usual line start and line end rules: no closing mark, small kana or long vowel mark starts a line, no opening
    // bracket or currency sign ends one
    private const string NoLineStart = "、。，．：；！？）］｝〕〉》」』】〙〗〟’”…‥・ーヽヾゝゞ々〻ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶ゠〜～％‰°℃—)]}!,.:;?%";
    private const string NoLineEnd = "（［｛〔〈《「『【〘〖〝‘“＄￥＃([{$£¥";

    private static bool CjkBreakBetween(int before, int after)
    {
        if (!BreaksAnywhere(before) && !BreaksAnywhere(after))
            return false;
        if (after <= 0xFFFF && NoLineStart.IndexOf((char)after) >= 0)
            return false;
        return !(before <= 0xFFFF && NoLineEnd.IndexOf((char)before) >= 0);
    }

    private static bool BreaksAnywhere(int c)
        => c is >= 0x2E80 and <= 0x303F       // radicals, ideographic description, cjk symbols and punctuation
            or >= 0x3040 and <= 0x312F        // kana, bopomofo
            or >= 0x3190 and <= 0x31FF        // kanbun, cjk strokes, small kana. hangul jamo sits between and stays out
            or >= 0x3400 and <= 0x4DBF
            or >= 0x4E00 and <= 0x9FFF
            or >= 0xF900 and <= 0xFAFF
            or >= 0xFE30 and <= 0xFE4F        // vertical and compatibility forms
            or >= 0xFF00 and <= 0xFF60        // fullwidth forms
            or >= 0xFFE0 and <= 0xFFE6
            or >= 0x20000 and <= 0x3FFFF;

    private bool IsNoBreak(int sourceIndex)
        => _nobr != null && (uint)sourceIndex < (uint)_nobr.Count && _nobr[sourceIndex];

    private FontSet ResolveFont(int sourceIndex, FontSet defaultFont) => ResolveFont(_fontMarks, sourceIndex, defaultFont);

    private float MeasureWhitespace(FontSet font, int codepoint)
    {
        if (codepoint == '\t')
        {
            return _size * 2f;
        }

        return LookUp(font, ' ', _size, out var metrics, out _, out _)
            ? metrics.Advance
            : _size * 0.5f;
    }

    private void AppendCodepoint(FontSet font, Line target, int codepoint, int sourceIndex, ref int prevCodepoint, ref FontAsset? prevFont)
    {
        float scale = 1f;
        if (_sizeScales != null && (uint)sourceIndex < (uint)_sizeScales.Count)
            scale = _sizeScales[sourceIndex];
        float gsize = _size * scale;
        if (scale > target.MaxSizeScale)
            target.MaxSizeScale = scale;

        if (codepoint == SpriteGlyph)
        {
            // inline sprite, reserve an em advance and a fontless placeholder glyph
            // the renderer spots this codepoint and draws the sprite texture there -xlinka
            float aspect = 1f;
            if (_spriteAspects != null && (uint)sourceIndex < (uint)_spriteAspects.Count)
                aspect = _spriteAspects[sourceIndex];
            if (!(aspect > 0.05f) || aspect > 8f) aspect = 1f;
            float spriteWidth = gsize * aspect;
            var spriteMetrics = new GlyphMetrics { Advance = spriteWidth, Offset = new float2(0f, -gsize * 0.1f), Size = new float2(spriteWidth, gsize) };
            target.Glyphs.Add(new PositionedGlyph(null!, codepoint, spriteMetrics, Rect.Zero, target.Width, sourceIndex));
            target.Width += spriteWidth;
            prevCodepoint = 0;
            prevFont = null;
            return;
        }

        float kerning = 0f;
        float advance;

        // <font=...> runs shape from another FontSet. kerning stops at the boundary cos prevFont, the FontAsset, wont
        // match the runs glyph font -xlinka
        FontSet runFont = ResolveFont(sourceIndex, font);
        if (LookUp(runFont, codepoint, gsize, out var metrics, out var uv, out var glyphFont) && glyphFont != null)
        {
            if (prevCodepoint != 0 && ReferenceEquals(prevFont, glyphFont))
            {
                kerning = runFont.GetKerning(glyphFont, prevCodepoint, codepoint, gsize);
            }

            target.Glyphs.Add(new PositionedGlyph(glyphFont, codepoint, metrics, uv, target.Width + kerning, sourceIndex));
            advance = metrics.Advance;
            prevCodepoint = codepoint;
            prevFont = glyphFont;
        }
        else
        {
            advance = FontFallback.IsInvisible(codepoint) ? 0f : gsize * 0.5f;
            prevCodepoint = 0;
            prevFont = null;
        }

        target.Width += kerning + advance;
    }

    private static void AppendLayout(Line target, Line source, float startX)
    {
        for (int i = 0; i < source.Glyphs.Count; i++)
        {
            var glyph = source.Glyphs[i];
            target.Glyphs.Add(glyph.WithX(startX + glyph.X));
        }

        target.Width = startX + source.Width;
        if (source.MaxSizeScale > target.MaxSizeScale)
            target.MaxSizeScale = source.MaxSizeScale;
    }
}
