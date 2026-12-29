// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Helio.UI;

// TODO kerning beyond the pair table -xlinka
[ComponentCategory("UI/Helio/Graphics")]
public class Text : Graphic, ILayoutElement
{
    public readonly Sync<string> Content;
    public readonly AssetRef<FontSet> Font;
    // for <sprite=name> tags, unset = sprite placeholders draw nothing -xlinka
    public readonly SyncRef<SpriteSet> Sprites;
    // for <font=name> tags, unset = <font> runs use the default Font -xlinka
    public readonly SyncRef<FontSetGroup> Fonts;
    public readonly AssetRef<MaterialAsset> Material;
    public readonly Sync<float> Size;
    public readonly Sync<color> Color;
    public readonly Sync<TextHorizontalAlignment> HorizontalAlignment;
    public readonly Sync<TextVerticalAlignment> VerticalAlignment;
    public readonly Sync<float> LineSpacing;
    public readonly Sync<bool> WordWrap;
    public readonly Sync<bool> RichText;
    // driven by TextInput. CaretPosition < 0 = no caret, not editing, SelectionStart < 0 = no selection
    // indices are into the shaped string not Content - xlinka
    public readonly Sync<int> CaretPosition;
    public readonly Sync<int> SelectionStart;
    public readonly Sync<color> CaretColor;
    public readonly Sync<color> SelectionColor;
    // shrinks to fit the rect on the enabled axes down to AutoSizeFloor, Size is the max, off by default. an auto-sized
    // axis reports no preferred size to layout, it adapts to the rect it gets - xlinka
    public readonly Sync<bool> AutoSizeHorizontal;
    public readonly Sync<bool> AutoSizeVertical;
    [OldName("AutoSizeMin")]
    public readonly Sync<float> AutoSizeFloor;
    // for clipped editors, pans the shaped text to keep the caret inside the rect
    // render only, layout, text, selection indices and wrap width are untouched - xlinka
    public readonly Sync<bool> KeepCaretVisible;
    // trims drawing to its own rect like a Mask on a parent slot would, without the extra slot. long labels get cut
    // at the edge - xlinka
    public readonly Sync<bool> ClipToRect;
    // off = never hit-tested, presses pass through to what's under it
    [OldName("InteractionTarget")]
    public readonly Sync<bool> HitTarget;
    [OldName("NullContent")]
    public readonly Sync<string> NullFallback;
    // on = each line takes the full line height incl. gap of the tallest font its glyphs came from, so a tall fallback
    // symbol grows the line. off = every line is the first fonts ascent + descent - xlinka
    public readonly Sync<bool> FullLineHeight;
    public readonly Sync<TextBlockMeasure> BlockMeasure;
    public readonly Sync<TextJustification> Justification;
    // a line past the rect ends in an ellipsis at the last glyph that fits, wrapped lines past the height go. draw
    // only, layout still measures the whole text so a row with room shows all of it. never while editing - xlinka
    public readonly Sync<bool> Ellipsis;

    // rich text tag colours come out the way they are written. off reads them lighter than typed, and old saved text and
    // everyones names stay on that so they keep the same look - xlinka
    public readonly Sync<bool> TrueTagColors;

    private string _content = string.Empty;
    private IAssetProvider<FontSet>? _font;
    private IAssetProvider<MaterialAsset>? _material;
    private float _size;
    private color _color;
    private TextHorizontalAlignment _hAlign;
    private TextVerticalAlignment _vAlign;
    private float _lineSpacing;
    private bool _wrap;
    private bool _richText;
    private bool _trueTagColors;
    private int _caretPos;
    private float _caretElapsed;
    private bool _caretVisible = true;
    private bool _drawCaret = true;

    private int _selStart;
    private color _caretColor;
    private color _selColor;
    private bool _autoH;
    private bool _autoV;
    private float _autoMin;
    private bool _searchFit;
    private bool _keepCaretVisible;
    private bool _clipToRect;
    private bool _ellipsis;
    // last ellipsis cut, keyed by its input, so an unchanged label reshapes the cut text from the shaper cache, not a
    // full shape + cut every re-mesh - xlinka
    private string? _cutFor;
    private string? _cutText;
    private float _cutSize;
    private float _cutWidth;
    private float _cutHeight;
    private bool _cutWrap;
    private int _cutGeneration;
    private float2 _editOffset;
    // what the shaper gets, raw Content or tag-stripped text in rich mode
    private string _shapedText = string.Empty;
    private readonly List<color> _colors = new();
    private readonly List<byte> _styles = new();
    private readonly List<float> _sizes = new();
    private readonly List<color> _marks = new();
    private readonly List<bool> _nobr = new();
    private readonly List<string?> _sprites = new();
    private readonly List<RichTextParser.AlignMark> _alignMarks = new();
    private readonly List<RichTextParser.LineHeightMark> _lineHeightMarks = new();
    private readonly List<RichTextParser.FontMark> _fontMarks = new();
    private readonly List<(int Index, FontSet? Font)> _resolvedFontMarks = new();
    private System.Collections.Generic.IReadOnlyList<(int Index, FontSet? Font)>? _fontMarksArg;
    private FontSetGroup? _fontGroup;
    private SpriteSet? _spriteSet;
    // sprite names resolved to (texture, uv) on main. the worker emit reads only this snapshot never the slot tree,
    // SpriteSet.Get walks child slots and thats main thread only -xlinka
    private readonly Dictionary<string, (IAssetProvider<TextureAsset> texture, Rect uv, IAssetProvider<MaterialAsset>? material)> _resolvedSprites = new();
    // w/h of each inline sprite per shaped char so wide emotes don't get squashed square. null when no sprite has a
    // known size yet - xlinka
    private readonly List<float> _spriteAspects = new();
    private IReadOnlyList<float>? _spriteAspectsArg;
    private System.Collections.Generic.IReadOnlyList<float>? _sizeArg;
    private System.Collections.Generic.IReadOnlyList<bool>? _nobrArg;
    private readonly StringBuilder _richTextBuilder = new();
    private float _layoutPreferredWidth;
    private float _layoutPreferredHeight;
    private float _layoutMinHeight;
    // font metrics snapshotted on main in PrepareMeshAsync. the worker positions glyphs from these, the font hook
    // hits godot's font server -xlinka
    private float _ascent;
    private float _lineHeight;
    private float _rawLineHeight; // font line height WITHOUT _lineSpacing, for <line-height> overrides
    private bool _perFontLines;
    private TextBlockMeasure _blockMeasure;
    private TextJustification _justification;

    private readonly TextShaper _shaper = new();
    // unwrapped shape for the natural width, per-metric canvases only
    private TextShaper? _naturalShaper;

    public Text()
    {
        Content = new Sync<string>(this, string.Empty);
        Font = new AssetRef<FontSet>(this);
        Sprites = new SyncRef<SpriteSet>(this);
        Fonts = new SyncRef<FontSetGroup>(this);
        Material = new AssetRef<MaterialAsset>(this);
        Size = new Sync<float>(this, 16f);
        Color = new Sync<color>(this, Lumora.Core.Math.color.White);
        HorizontalAlignment = new Sync<TextHorizontalAlignment>(this, TextHorizontalAlignment.Left);
        VerticalAlignment = new Sync<TextVerticalAlignment>(this, TextVerticalAlignment.Top);
        LineSpacing = new Sync<float>(this, 1f);
        WordWrap = new Sync<bool>(this, true);
        RichText = new Sync<bool>(this, false);
        CaretPosition = new Sync<int>(this, -1);
        CaretPosition.OnChanged += CaretMoved;
        SelectionStart = new Sync<int>(this, -1);
        CaretPosition.MarkUiState();
        SelectionStart.MarkUiState();
        CaretColor = new Sync<color>(this, Lumora.Core.Math.color.White);
        SelectionColor = new Sync<color>(this, new Lumora.Core.Math.color(0.25f, 0.5f, 1f, 0.4f));
        AutoSizeHorizontal = new Sync<bool>(this, false);
        AutoSizeVertical = new Sync<bool>(this, false);
        AutoSizeFloor = new Sync<float>(this, 6f);
        KeepCaretVisible = new Sync<bool>(this, false);
        ClipToRect = new Sync<bool>(this, false);
        HitTarget = new Sync<bool>(this, true);
        NullFallback = new Sync<string>(this, string.Empty);
        FullLineHeight = new Sync<bool>(this, false);
        BlockMeasure = new Sync<TextBlockMeasure>(this, TextBlockMeasure.LineBoxes);
        Justification = new Sync<TextJustification>(this, TextJustification.WordGaps);
        Ellipsis = new Sync<bool>(this, false);
        TrueTagColors = new Sync<bool>(this, false);
    }

    // blink is local, no selection or layout change and no field write every half second -xlinka
    internal void ResetCaretBlink()
    {
        _caretElapsed = 0f;
        if (_caretVisible)
            return;
        _caretVisible = true;
        RectTransform?.MarkGraphicDirty();
    }

    // only a text with a caret steps a frame, from the world's font poll. every text was a per-frame update for a caret
    // it never had, fifty thousand of them on an open converted table -xlinka
    public override void OnStart()
    {
        base.OnStart();
        if (CaretPosition.Value >= 0)
            WatchCaret(true);
    }

    private void CaretMoved(int caret)
    {
        if (caret < 0)
            ResetCaretBlink();
        WatchCaret(caret >= 0);
    }

    private void StepCaret(float delta)
    {
        if (CaretPosition.Value < 0)
        {
            ResetCaretBlink();
            WatchCaret(false);
            return;
        }
        if (!ShouldRunUpdate)
            return;
        _caretElapsed = (_caretElapsed + delta) % 1f;
        bool visible = _caretElapsed < 0.5f;
        if (visible == _caretVisible)
            return;
        _caretVisible = visible;
        RectTransform?.MarkGraphicDirty();
    }

    public override bool NeedsMeshPrep => true;

    public override bool TrimsGeometryToClip => true;

    public float? MinWidth => 0f;
    public float? PreferredWidth => _layoutPreferredWidth;
    public float? FlexibleWidth => 0f;
    public float? MinHeight => _layoutMinHeight;
    public float? PreferredHeight => _layoutPreferredHeight;
    public float? FlexibleHeight => 0f;
    public int Precedence => 0;
    public SizeMetric SizeChanges { get; private set; }

    // width the wrapped height was measured at. a layout pass at another width placed it with the old height, the
    // canvas re-measures and lays out once more - xlinka
    private float _measuredWrapWidth = -1f;

    internal bool MeasuredAtOtherWidth(float width)
        => _wrap && _layoutPreferredHeight > 0f && System.MathF.Abs((width > 0f ? width : 0f) - _measuredWrapWidth) > 0.5f;

    // hash of the layout-affecting fields at the last flag so a color-only change like a selection highlight or hover
    // tint re-meshes in place with no relayout - xlinka
    private int _layoutSignature = -1;

    private int ComputeLayoutSignature()
    {
        var hash = new System.HashCode();
        hash.Add(Content.Value);
        hash.Add(Content.Value == null ? NullFallback.Value : null);
        hash.Add(Size.Value);
        hash.Add(HorizontalAlignment.Value);
        hash.Add(VerticalAlignment.Value);
        hash.Add(LineSpacing.Value);
        hash.Add(WordWrap.Value);
        hash.Add(RichText.Value);
        hash.Add(AutoSizeHorizontal.Value);
        hash.Add(AutoSizeVertical.Value);
        hash.Add(AutoSizeFloor.Value);
        hash.Add(FullLineHeight.Value);
        hash.Add(BlockMeasure.Value);
        hash.Add(Justification.Value);
        hash.Add(Ellipsis.Value);
        hash.Add(CaretPosition.Value);
        hash.Add(SelectionStart.Value);
        hash.Add(Font.Target);
        hash.Add(Material.Target);
        return hash.ToHashCode();
    }

    // atlas glyphs rasterize async so text shaped too early bakes blank and stays invisible till a rebuild, brilliant
    // font generation captured at shape time, polled here, a moved generation re-drives once. -1 = never shaped -xlinka
    private int _appliedFontGeneration = -1;

    // armed when a compute ran with no valid font, the generation stays -1 so the poll never fires and a font loading
    // later would leave the text baked empty for good. re-drives once when the asset turns valid - xlinka
    private bool _fontRedriveArmed;

    private sealed class FontGroup
    {
        public int Generation;
        public readonly HashSet<Text> Texts = new();
    }

    private sealed class FontWatch
    {
        public ulong Frame = ulong.MaxValue;
        public float TextScale = 1f;
        public readonly Dictionary<FontSet, FontGroup> Groups = new();
        public readonly HashSet<Text> Armed = new();
        public readonly List<Text> Due = new();
        public readonly HashSet<Text> Carets = new();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, FontWatch> Watches = new();
    private FontSet? _watchedFont;
    private bool _armedWatched;
    private bool _caretWatched;

    // called from every canvas update, the first one in a world's frame does the poll
    internal static void PollFonts(World? world)
    {
        if (world == null || !Watches.TryGetValue(world, out var watch))
            return;
        ulong frame = world.Time.UpdateIndex;
        if (watch.Frame == frame)
            return;
        watch.Frame = frame;
        float scale = EngineSettings.TextScale;
        bool scaleChanged = watch.TextScale != scale;
        watch.TextScale = scale;
        watch.Due.Clear();
        foreach (var (font, group) in watch.Groups)
        {
            int generation = font.CacheGeneration;
            if (!scaleChanged && generation == group.Generation)
                continue;
            group.Generation = generation;
            watch.Due.AddRange(group.Texts);
        }
        watch.Due.AddRange(watch.Armed);
        foreach (var text in watch.Due)
        {
            if (text.IsDestroyed)
                text.Unwatch();
            else
            {
                text.PollFont();
                if (scaleChanged && text.FollowsTextScale)
                {
                    text.SizeChanges = SizeMetric.MinWidth | SizeMetric.PreferredWidth | SizeMetric.MinHeight | SizeMetric.PreferredHeight;
                    text.RectTransform?.MarkChangeDirty();
                }
            }
        }
        watch.Due.Clear();
        if (watch.Carets.Count == 0)
            return;
        watch.Due.AddRange(watch.Carets);
        float delta = world.Time.Delta;
        foreach (var text in watch.Due)
        {
            if (text.IsDestroyed)
                text.Unwatch();
            else
                text.StepCaret(delta);
        }
        watch.Due.Clear();
    }

    private void WatchCaret(bool on)
    {
        if (_caretWatched == on || World is not { } world)
            return;
        var watch = Watches.GetValue(world, static _ => new FontWatch());
        if (on)
            watch.Carets.Add(this);
        else
            watch.Carets.Remove(this);
        _caretWatched = on;
    }

    private void WatchFont(FontSet font)
    {
        if (ReferenceEquals(_watchedFont, font) || World is not { } world)
            return;
        var watch = Watches.GetValue(world, static _ => new FontWatch());
        LeaveGroup(watch);
        if (!watch.Groups.TryGetValue(font, out var group))
        {
            group = new FontGroup { Generation = font.CacheGeneration };
            watch.Groups[font] = group;
        }
        group.Texts.Add(this);
        _watchedFont = font;
    }

    private void WatchArmed(bool armed)
    {
        if (_armedWatched == armed || World is not { } world)
            return;
        var watch = Watches.GetValue(world, static _ => new FontWatch());
        if (armed)
            watch.Armed.Add(this);
        else
            watch.Armed.Remove(this);
        _armedWatched = armed;
    }

    private void LeaveGroup(FontWatch watch)
    {
        if (_watchedFont == null)
            return;
        if (watch.Groups.TryGetValue(_watchedFont, out var group))
        {
            group.Texts.Remove(this);
            if (group.Texts.Count == 0)
                watch.Groups.Remove(_watchedFont);
        }
        _watchedFont = null;
    }

    private void Unwatch()
    {
        if (World is not { } world || !Watches.TryGetValue(world, out var watch))
            return;
        LeaveGroup(watch);
        watch.Armed.Remove(this);
        _armedWatched = false;
        watch.Carets.Remove(this);
        _caretWatched = false;
    }

    public override void OnDestroying()
    {
        Unwatch();
        base.OnDestroying();
    }

    // a text going with its slot never gets OnDestroying, and once disposed it has no world to find the watch by. it
    // stayed in the font sets for good and held its card, its node and the whole view the card was in - xlinka
    public override void OnDestroy()
    {
        Unwatch();
        base.OnDestroy();
    }

    private void PollFont()
    {
        if (_fontRedriveArmed)
        {
            var pending = Font.Asset;
            if (pending == null || !pending.IsValid)
                return;
            _fontRedriveArmed = false;
            WatchArmed(false);
            SizeChanges = SizeMetric.MinWidth | SizeMetric.PreferredWidth | SizeMetric.MinHeight | SizeMetric.PreferredHeight;
            RectTransform?.MarkChangeDirty();
            return;
        }
        if (_appliedFontGeneration < 0)
            return;
        var fontSet = Font.Asset;
        if (fontSet == null || fontSet.CacheGeneration == _appliedFontGeneration)
            return;
        _appliedFontGeneration = fontSet.CacheGeneration;
        // nothing this text drew moved, see TextShaper.FoundAllStill
        if (_shaper.FoundAllStill())
            return;
        // glyph arrival changes advances and line widths so take the content-change path, layout + re-mesh, not the
        // visual-only one, so autosized rects grow when real metrics land - xlinka
        SizeChanges = SizeMetric.MinWidth | SizeMetric.PreferredWidth | SizeMetric.MinHeight | SizeMetric.PreferredHeight;
        RectTransform?.MarkChangeDirty();
    }

    protected override void MarkRectDirty(RectTransform rect)
    {
        int signature = ComputeLayoutSignature();
        if (signature == _layoutSignature)
        {
            // color/visual-only change, re-mesh, no relayout
            rect.MarkGraphicDirty();
            return;
        }
        _layoutSignature = signature;
        SizeChanges = SizeMetric.MinWidth | SizeMetric.PreferredWidth | SizeMetric.MinHeight | SizeMetric.PreferredHeight;
        // a number ticking in a fixed field, its size reaches no fitter and no layout and nothing can move, so only the
        // glyphs re-mesh. the row's relayout is most of a changing value's main-thread cost -xlinka
        if (!rect.MetricsRead())
        {
            rect.MarkMetricsStale();
            rect.MarkGraphicDirty();
            return;
        }
        rect.MarkChangeDirty();
    }

    // one string the shaper or the tag parser chokes on blanks this text alone. thrown up into the canvas it stopped
    // every layout and draw on it, a whole dash screen dead over one name - xlinka
    public override void SnapshotState()
    {
        try
        {
            Snapshot();
        }
        catch (System.Exception ex)
        {
            Blank(ex);
        }
    }

    public override ValueTask PrepareMeshAsync()
    {
        try
        {
            return ShapeForDraw();
        }
        catch (System.Exception ex)
        {
            Blank(ex);
            return default;
        }
    }

    public void MeasureSizes(LayoutDirection direction)
    {
        try
        {
            MeasureShaped(direction);
        }
        catch (System.Exception ex)
        {
            Blank(ex);
        }
    }

    private bool _blankLogged;

    private void Blank(System.Exception ex)
    {
        _shapedText = string.Empty;
        _shaper.Invalidate();
        _layoutPreferredWidth = 0f;
        _layoutPreferredHeight = 0f;
        _layoutMinHeight = 0f;
        if (_blankLogged)
            return;
        _blankLogged = true;
        Lumora.Core.Logging.Logger.Error($"Text on '{Slot?.Name?.Value}' could not shape what it shows and draws nothing: {ex.Message}");
    }

    // Apply the viewer preference to layout and glyphs, never to the authored Sync field.
    private bool FollowsTextScale => RectTransform?.Canvas?.FollowTextScale
        ?? (World?.IsUserspace == true || IsLocalElement);

    private void Snapshot()
    {
        _content = Content.Value ?? (CaretPosition.Value < 0 ? NullFallback.Value : null) ?? string.Empty;
        _font = Font.Target;
        _spriteSet = Sprites.Target; // snapshot on main, EmitGeometry runs on the worker
        _fontGroup = Fonts.Target;
        _material = Material.Target;
        _size = Size.Value * (FollowsTextScale ? EngineSettings.TextScale : 1f);
        _color = Color.Value;
        _hAlign = HorizontalAlignment.Value;
        _vAlign = VerticalAlignment.Value;
        _lineSpacing = LineSpacing.Value;
        _wrap = WordWrap.Value;
        _richText = RichText.Value;
        _trueTagColors = TrueTagColors.Value;
        _caretPos = CaretPosition.Value;
        _shaper.KeepLeadingSpaces = _caretPos >= 0;
        _drawCaret = _caretVisible;
        _selStart = SelectionStart.Value;
        _caretColor = CaretColor.Value;
        _selColor = SelectionColor.Value;
        _autoH = AutoSizeHorizontal.Value;
        _autoV = AutoSizeVertical.Value;
        _autoMin = AutoSizeFloor.Value;
        _perFontLines = FullLineHeight.Value;
        _blockMeasure = BlockMeasure.Value;
        _justification = Justification.Value;
        _keepCaretVisible = KeepCaretVisible.Value;
        _clipToRect = ClipToRect.Value;
        _ellipsis = Ellipsis.Value;

        // tags stripped into _shapedText plus per-char _colors so shaping and layout match plain text. plain mode
        // shapes Content directly - xlinka
        if (_richText)
        {
            RichTextParser.Parse(_content, _color, _richTextBuilder, _colors, _styles, _sizes, _marks, _sprites, _alignMarks, _lineHeightMarks, _fontMarks, _size, _trueTagColors);
            _shapedText = _richTextBuilder.ToString();
            _sizeArg = HasSizeVariation() ? _sizes : null; // null keeps the shaper cache for uniform text
            _nobrArg = BuildNoBreak() ? _nobr : null; // null keeps the shaper cache when nothing is nobr
            ResolveSprites();
            ResolveFontMarks();
        }
        else
        {
            _shapedText = _content;
            _sizeArg = null;
            _nobrArg = null;
            _fontMarksArg = null;
            _sprites.Clear();
            _resolvedSprites.Clear();
            _spriteAspects.Clear();
            _spriteAspectsArg = null;
            _alignMarks.Clear();
            _lineHeightMarks.Clear();
            _fontMarks.Clear();
            _resolvedFontMarks.Clear();
        }
    }

    private ValueTask ShapeForDraw()
    {
        var fontSet = _font?.Asset;
        if (fontSet == null || !fontSet.IsValid)
        {
            // no font bakes nothing, arm the re-drive so the font landing later re-measures and re-meshes this text
            _fontRedriveArmed = true;
            WatchArmed(true);
            _ascent = _size * 0.8f;
            _lineHeight = _size;
            _rawLineHeight = _size;
            return default;
        }
        _fontRedriveArmed = false;
        WatchArmed(false);

        var rect = RectTransform?.ArrangedRect ?? default;

        // auto-size, fit _size before rasterizing/shaping so glyphs get requested and metrics read at the final size
        // _size is reset from Size every compute so this doesnt accumulate across frames - xlinka
        if ((_autoH || _autoV) && !string.IsNullOrEmpty(_shapedText))
        {
            _searchFit = RectTransform?.Canvas is { PerMetricPriority.Value: true };
            _size = ComputeFittedSize(fontSet, rect.width, rect.height);
        }

        // request rasterization for every codepoint we're about to draw - xlinka
        _appliedFontGeneration = fontSet.CacheGeneration;
        WatchFont(fontSet);
        TextShaper.RequestGlyphs(fontSet, _shapedText, _size, _fontMarksArg);

        // shape and read font metrics on main never the worker, godots font server isnt thread safe and off-main it
        // hands back garbage metrics and text collapses or vanishes a frame or two. fucking nightmare to repro - xlinka
        float wrapWidth = _wrap && rect.width > 0f ? rect.width : 0f;
        _shaper.Shape(fontSet, _shapedText, _size, _wrap, wrapWidth, _sizeArg, _nobrArg, _fontMarksArg, _spriteAspectsArg);
        if (_ellipsis && _caretPos < 0)
            ApplyEllipsis(fontSet, rect, wrapWidth);
        MeasureLineFonts(fontSet, _size);

        _ascent = fontSet.GetAscent(_size);
        _rawLineHeight = fontSet.GetLineHeight(_size);
        _lineHeight = _rawLineHeight * _lineSpacing;
        if (_lineHeight <= 0f)
            _lineHeight = _size;
        if (_rawLineHeight <= 0f)
            _rawLineHeight = _size;

        UpdateCaretViewport(rect);

        return default;
    }

    private const char EllipsisChar = '\u2026';

    private void ApplyEllipsis(FontSet fontSet, in Rect rect, float wrapWidth)
    {
        string source = _shapedText;
        int generation = fontSet.CacheGeneration;
        if (_cutFor == source && _cutSize == _size && _cutWidth == rect.width && _cutHeight == rect.height
            && _cutWrap == _wrap && _cutGeneration == generation)
        {
            if (_cutText != null)
                ShapeCut(fontSet, _cutText, wrapWidth);
            return;
        }
        _cutFor = source;
        _cutSize = _size;
        _cutWidth = rect.width;
        _cutHeight = rect.height;
        _cutWrap = _wrap;
        _cutGeneration = generation;
        _cutText = null;
        // parser adds an entry per char, only non-null ones are sprites
        // a sprite has its own char and the ellipsis would replace it, so no cut - xlinka
        if (_richText && _sprites.Exists(static sprite => sprite != null))
            return;

        float lineHeight = fontSet.GetLineHeight(_size) * _lineSpacing;
        if (lineHeight <= 0f)
            lineHeight = _size;
        string current = source;
        for (int pass = 0; pass < 6; pass++)
        {
            var lines = _shaper.Lines;
            int over = -1;
            bool dropRest = false;
            float height = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                height += lineHeight * lines[i].MaxSizeScale;
                if (_wrap && i > 0 && height > rect.height + 0.5f)
                {
                    over = i - 1;
                    dropRest = true;
                    break;
                }
                if (lines[i].Width > rect.width + 0.5f)
                {
                    over = i;
                    dropRest = _wrap;
                    break;
                }
            }
            if (over < 0)
                break;

            var line = lines[over];
            float reserve = _size;
            int end = line.Glyphs.Count;
            if (end > 0 && line.Glyphs[end - 1].Codepoint == EllipsisChar)
            {
                reserve = line.Glyphs[end - 1].Metrics.Advance;
                end--;
            }
            float budget = rect.width - reserve;
            // not even the ellipsis fits, a squeezed rect draws nothing, not the whole text
            if (budget < 0f)
            {
                current = string.Empty;
                ShapeCut(fontSet, current, wrapWidth);
                break;
            }
            int keep = 0;
            while (keep < end && line.Glyphs[keep].X + line.Glyphs[keep].Metrics.Advance <= budget)
                keep++;
            int cut;
            if (keep < end)
                cut = line.Glyphs[keep].SourceIndex;
            else if (end > 0)
                cut = line.Glyphs[end - 1].SourceIndex + (line.Glyphs[end - 1].Codepoint > 0xFFFF ? 2 : 1);
            else
                cut = line.Glyphs.Count > 0 ? line.Glyphs[0].SourceIndex : 0;
            cut = System.Math.Clamp(cut, 0, current.Length);

            string next = current.Substring(0, cut).TrimEnd() + EllipsisChar;
            if (!dropRest && !_richText)
            {
                int newline = current.IndexOf('\n', cut);
                if (newline >= 0)
                    next += current.Substring(newline);
            }
            if (next == current)
                break;
            current = next;
            ShapeCut(fontSet, current, wrapWidth);
        }
        if (!ReferenceEquals(current, source))
            _cutText = current;
    }

    // the cut text is only shaped, never stored as the text, layout keeps measuring the whole thing
    private void ShapeCut(FontSet fontSet, string text, float wrapWidth)
    {
        TextShaper.RequestGlyphs(fontSet, text, _size, _fontMarksArg);
        _shaper.Shape(fontSet, text, _size, _wrap, wrapWidth, _sizeArg, _nobrArg, _fontMarksArg, _spriteAspectsArg);
    }

    private void UpdateCaretViewport(in Rect rect)
    {
        var lines = _shaper.Lines;
        if (!_keepCaretVisible || _caretPos < 0 || lines.Count == 0 || rect.width <= 2f || rect.height <= 0f)
        {
            _editOffset = float2.Zero;
            return;
        }
        TryGetCaretPos(lines, _caretPos, out int lineIndex, out float caretX);
        float x = AlignLineStart(rect, lines[lineIndex].Width, LineAlign(lines[lineIndex])) + caretX + _editOffset.x;
        if (x > rect.xMax - 2f) _editOffset.x -= x - (rect.xMax - 2f);
        else if (x < rect.xMin) _editOffset.x += rect.xMin - x;

        float top = FirstLineTop(rect, lines);
        for (int i = 0; i < lineIndex; i++)
            top -= LineHeightFor(lines[i]) * lines[i].MaxSizeScale;
        top += _editOffset.y;
        float height = System.Math.Min(rect.height, LineHeightFor(lines[lineIndex]) * lines[lineIndex].MaxSizeScale);
        if (top > rect.yMax) _editOffset.y -= top - rect.yMax;
        else if (top - height < rect.yMin) _editOffset.y += rect.yMin - (top - height);
    }

    private Rect RenderRect(Rect rect) => Rect.FromMinMax(
        new float2(rect.xMin, rect.yMin) + _editOffset, new float2(rect.xMax, rect.yMax) + _editOffset);

    // keep in step with LayoutAndEmit, a box smaller than what gets emitted hides the label behind a panel
    // main thread, after PrepareMeshAsync has shaped -xlinka
    public override Rect? MeasureBounds()
    {
        var rectTransform = RectTransform;
        if (rectTransform == null)
            return null;

        var rect = RenderRect(rectTransform.ArrangedRect);
        var lines = _shaper.Lines;
        if (lines.Count == 0 || string.IsNullOrEmpty(_shapedText))
            return rect;

        float blockHeight = 0f;
        for (int i = 0; i < lines.Count; i++)
            blockHeight += LineHeightFor(lines[i]) * lines[i].MaxSizeScale;

        float top = FirstLineTop(rect, lines);

        // x from the rect since justify spreads to both edges, y from the text block, it can sit well inside a tall
        // row or hang out of a short one - xlinka
        float xMin = rect.xMin, xMax = rect.xMax;
        float yMin = top - blockHeight, yMax = top;

        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var align = LineAlign(line);
            float penX = align == TextHorizontalAlignment.Justify ? rect.xMin : AlignLineStart(rect, line.Width, align);
            if (penX < xMin) xMin = penX;
            if (penX + line.Width > xMax) xMax = penX + line.Width;

            float penY = top - _ascent * line.MaxSizeScale - ExtraLineHeight(line);
            for (int i = 0; i < line.Glyphs.Count; i++)
            {
                var glyph = line.Glyphs[i];
                var metrics = glyph.Metrics;
                // sprites sit on the baseline as-is, only real glyphs get the sub/superscript shift
                float baseline = GlyphBaseline(glyph);
                float gx = penX + DrawnX(glyph) + metrics.Offset.x;
                float gy = penY + baseline + metrics.Offset.y;
                if (gx < xMin) xMin = gx;
                if (gy < yMin) yMin = gy;
                if (gx + metrics.Size.x > xMax) xMax = gx + metrics.Size.x;
                if (gy + metrics.Size.y > yMax) yMax = gy + metrics.Size.y;
            }

            top -= LineHeightFor(line) * line.MaxSizeScale;
        }

        bool loose = _richText || _caretPos >= 0 || _hAlign == TextHorizontalAlignment.Justify;
        float pad = loose ? _size * 0.25f + 1f : 0f;
        return Rect.FromMinMax(new float2(xMin - pad, yMin - pad), new float2(xMax + pad, yMax + pad));
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        if (RectTransform == null) return;
        if (string.IsNullOrEmpty(_shapedText)) return;

        var fontSet = _font?.Asset;
        if (fontSet == null || !fontSet.IsValid) return;

        var mesh = renderData.Mesh;

        PrepareMesh(mesh);
        LayoutAndEmit(renderData, mesh);
    }

    public override bool HitsPoint(in float2 point)
        => HitTarget.Value && (RectTransform?.ArrangedRect.Contains(point) ?? false);

    public void ResetSizeChanges()
    {
        SizeChanges = SizeMetric.None;
    }

    private void MeasureShaped(LayoutDirection direction)
    {
        var fontSet = _font?.Asset;
        if (fontSet == null || !fontSet.IsValid || string.IsNullOrEmpty(_shapedText))
        {
            // measured before the font landed so arm a re-measure, drawing arms it too but text sized from these zeros
            // gets an empty rect, never draws and would stay zero for good - xlinka
            if (_font != null && (fontSet == null || !fontSet.IsValid))
            {
                _fontRedriveArmed = true;
                WatchArmed(true);
            }
            _layoutPreferredWidth = 0f;
            _layoutPreferredHeight = 0f;
            _layoutMinHeight = 0f;
            return;
        }

        // measured at the layout width, a RectLerp only moves where it draws
        var rect = RectTransform?.PlacedRect ?? default;
        float wrapWidth = _wrap && rect.width > 0f ? rect.width : 0f;
        _shaper.Shape(fontSet, _shapedText, _size, _wrap, wrapWidth, _sizeArg, _nobrArg, _fontMarksArg, _spriteAspectsArg);
        MeasureLineFonts(fontSet, _size);
        _measuredWrapWidth = wrapWidth;

        float lineHeight = fontSet.GetLineHeight(_size) * _lineSpacing;
        if (lineHeight <= 0f)
        {
            lineHeight = _size;
        }

        float totalHeight = 0f;
        var measuredLines = _shaper.Lines;
        for (int i = 0; i < measuredLines.Count; i++)
            totalHeight += lineHeight * measuredLines[i].MaxSizeScale * measuredLines[i].FontHeightScale;

        // an auto-sized axis reports no preferred size to layout, a natural size would fight the fit
        if (RectTransform?.Canvas is { PerMetricPriority.Value: true })
        {
            // per-metric gets the unwrapped width, a row sizing to content needs it. measuring at the current width
            // only confirms that width - xlinka
            _naturalShaper ??= new TextShaper();
            _naturalShaper.KeepLeadingSpaces = _caretPos >= 0;
            _naturalShaper.Shape(fontSet, _shapedText, _size, false, 0f, _sizeArg, _nobrArg, _fontMarksArg, _spriteAspectsArg);
            _layoutPreferredWidth = _naturalShaper.MaxLineWidth;
        }
        else
        {
            _layoutPreferredWidth = _autoH ? 0f : _shaper.MaxLineWidth;
        }
        _layoutPreferredHeight = _autoV ? 0f : totalHeight;
        _layoutMinHeight = _layoutPreferredHeight;
        if (_autoV && RectTransform?.Canvas is { PerMetricPriority.Value: true })
            _layoutPreferredHeight = totalHeight;
    }

    // largest size in [AutoSizeFloor, Size] that fits the rect on the enabled axes, the shaper caches by size. a slight
    // under-shoot helps converge when word wrap makes height non-linear in size - xlinka
    private float ComputeFittedSize(FontSet fontSet, float availW, float availH)
    {
        // words stay whole while the size is sought, so a word too wide for the line shrinks the text instead of being
        // cut. only past the smallest size does the shape after this cut it - xlinka
        _shaper.KeepWords = _wrap;
        try
        {
            return FitSize(fontSet, availW, availH);
        }
        finally
        {
            _shaper.KeepWords = false;
        }
    }

    private float FitSize(FontSet fontSet, float availW, float availH)
    {
        float baseSize = _size;
        float min = _autoMin > 0f ? _autoMin : 1f;
        if (min > baseSize)
            min = baseSize;
        if (_searchFit)
            return SearchFittedSize(fontSet, availW, availH, min, baseSize);
        float size = baseSize;

        for (int iter = 0; iter < 6; iter++)
        {
            float wrapW = _wrap && availW > 0f ? availW : 0f;
            _shaper.Shape(fontSet, _shapedText, size, _wrap, wrapW, _sizeArg, _nobrArg, _fontMarksArg);
            MeasureLineFonts(fontSet, size);

            float textW = _shaper.MaxLineWidth;
            float lh = fontSet.GetLineHeight(size) * _lineSpacing;
            if (lh <= 0f)
                lh = size;
            float textH = 0f;
            var lines = _shaper.Lines;
            for (int i = 0; i < lines.Count; i++)
                textH += lh * lines[i].MaxSizeScale * lines[i].FontHeightScale;

            // wrapped lines only run past the width on a word kept whole, that shrinks on either axis
            float ratio = 1f;
            if ((_autoH || _wrap) && availW > 0f && textW > availW)
                ratio = System.Math.Min(ratio, availW / textW);
            if (_autoV && availH > 0f && textH > availH)
                ratio = System.Math.Min(ratio, availH / textH);
            if (ratio >= 0.999f)
                break;

            float next = System.Math.Max(min, size * ratio * 0.98f);
            if (next >= size - 0.01f)
            {
                size = next;
                break;
            }
            size = next;
        }

        return System.Math.Clamp(size, min, baseSize);
    }

    // per-metric searches the largest size in [min, max] that fits, the ratio shrink above stops at the first fit and
    // with wrapping a 600 ceiling tablet label fell to its 18 floor where the file drew it near 50 - xlinka
    private float SearchFittedSize(FontSet fontSet, float availW, float availH, float min, float max)
    {
        bool Fits(float size)
        {
            float wrapW = _wrap && availW > 0f ? availW : 0f;
            _shaper.Shape(fontSet, _shapedText, size, _wrap, wrapW, _sizeArg, _nobrArg, _fontMarksArg);
            MeasureLineFonts(fontSet, size);
            float lh = fontSet.GetLineHeight(size) * _lineSpacing;
            if (lh <= 0f)
                lh = size;
            float textH = 0f;
            var lines = _shaper.Lines;
            for (int i = 0; i < lines.Count; i++)
                textH += lh * lines[i].MaxSizeScale * lines[i].FontHeightScale;
            return (!(_autoH || _wrap) || availW <= 0f || _shaper.MaxLineWidth <= availW * 1.001f)
                && (!_autoV || availH <= 0f || textH <= availH * 1.001f);
        }

        if (Fits(max))
            return max;
        if (!Fits(min))
            return min;
        float lo = min, hi = max;
        for (int iter = 0; iter < 12 && hi - lo > hi * 0.004f; iter++)
        {
            float mid = (lo + hi) * 0.5f;
            if (Fits(mid))
                lo = mid;
            else
                hi = mid;
        }
        return lo;
    }

    public SizeMetric MaskSizeChanges(SizeMetric metrics)
    {
        return metrics;
    }

    public void OnWidthArranged()
    {
        SizeChanges |= SizeMetric.MinHeight | SizeMetric.PreferredHeight;
    }

    public void OnHeightArranged()
    {
    }

    // glyph trim window, masks above plus the texts own rect when ClipToRect
    private Rect? ClipWindow(DrawBatch.RenderData renderData)
    {
        var clip = renderData.GeometryClipRect;
        if (!_clipToRect || RectTransform == null)
            return clip;
        var own = RectTransform.ArrangedRect;
        return clip.HasValue ? clip.Value.Intersection(own) : own;
    }

    private void LayoutAndEmit(DrawBatch.RenderData renderData, PhosMesh mesh)
    {
        var rect = RenderRect(RectTransform!.ArrangedRect);
        var clip = ClipWindow(renderData);
        // shaping and metrics happened on main in PrepareMeshAsync, the worker only positions shaped glyphs. no
        // font-server calls off main -xlinka
        var lines = _shaper.Lines;
        if (lines.Count == 0) return;

        float ascent = _ascent;
        float blockTop = FirstLineTop(rect, lines);

        // <mark> backgrounds, under everything else
        if (_richText)
            EmitMarkBackgrounds(renderData, rect, lines, blockTop);

        // selection draws behind the text, caret only while editing
        if (_caretPos >= 0)
            EmitEditingVisuals(renderData, rect, lines, blockTop);

        float yCursor = blockTop;
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            float lineH = LineHeightFor(line) * line.MaxSizeScale;
            var lineAlign = LineAlign(line);
            float penX = AlignLineStart(rect, line.Width, lineAlign);
            float penY = yCursor - ascent * line.MaxSizeScale - ExtraLineHeight(line);

            // justify spreads leftover width over word gaps on every line but a paragraphs last, justifyOffset adds up
            // per gap. glyph justify stretches every glyph of a line two thirds full or more by one factor - xlinka
            float justifyPerGap = 0f;
            float stretch = 1f;
            if (lineAlign == TextHorizontalAlignment.Justify && _justification == TextJustification.Glyphs)
            {
                if (line.Width > 0f && rect.width < line.Width * 1.5f)
                    stretch = rect.width / line.Width;
            }
            else if (lineAlign == TextHorizontalAlignment.Justify && _wrap && lineIndex < lines.Count - 1 && !line.HardBreak)
            {
                int gaps = CountWordGaps(line);
                float extra = rect.width - line.Width;
                if (gaps > 0 && extra > 0f)
                    justifyPerGap = extra / gaps;
            }
            float justifyOffset = 0f;

            for (int i = 0; i < line.Glyphs.Count; i++)
            {
                var glyph = line.Glyphs[i];
                float glyphX = DrawnX(glyph);
                if (justifyPerGap > 0f && i > 0 && IsWordGap(line, i))
                    justifyOffset += justifyPerGap;
                if (stretch != 1f)
                    justifyOffset = glyphX * (stretch - 1f);

                if (glyph.Codepoint == TextShaper.SpriteGlyph)
                {
                    EmitSprite(renderData, glyph, penX + glyphX + justifyOffset, penY, clip);
                    continue;
                }

                PhosTriangleSubmesh submesh;
                if (_material != null)
                {
                    submesh = renderData.GetSubmesh(_material);
                }
                else
                {
                    // keyed by atlas identity, the shared text material is made at submit on main
                    var atlas = glyph.Font.AtlasTexture;
                    if (atlas == null) continue;
                    submesh = renderData.GetSubmesh(null, atlas, DrawBatch.RenderData.TextAtlas);
                }
                byte style = GlyphStyle(glyph);
                float bold = _material == null && (style & RichTextParser.StyleBold) != 0 && glyph.Font.AtlasTexture is { IsMSDF: true } boldAtlas
                    ? 0.5f / System.Math.Max(boldAtlas.MsdfPixelRange, 1)
                    : 0f;
                EmitGlyph(renderData, submesh, mesh, penX + glyphX + justifyOffset, penY + GlyphBaseline(glyph), glyph.Metrics, glyph.UV, GlyphColor(glyph), style, GlyphSize(glyph), bold, clip);
            }

            yCursor -= lineH;
        }
    }

    // a field being typed in keeps reading order, where its caret and selection are drawn -xlinka
    private float DrawnX(in TextShaper.PositionedGlyph glyph) => _caretPos >= 0 ? glyph.X : glyph.DrawX;

    private static float AlignLineStart(in Rect rect, float lineWidth, TextHorizontalAlignment align)
    {
        return align switch
        {
            TextHorizontalAlignment.Center => rect.xMin + (rect.width - lineWidth) * 0.5f,
            TextHorizontalAlignment.Right => rect.xMax - lineWidth,
            _ => rect.xMin, // Left and Justify both start left, justify spreads the slack later
        };
    }

    private static int LineFirstSourceIndex(TextShaper.Line line)
        => line.Glyphs.Count > 0 ? line.Glyphs[0].SourceIndex : -1;

    // last <align> marker at or before the line's first char, else the Text default. markers are in source order -xlinka
    private TextHorizontalAlignment LineAlign(TextShaper.Line line)
    {
        if (_alignMarks.Count == 0)
            return _hAlign;
        int idx = LineFirstSourceIndex(line);
        byte a = 0;
        for (int i = 0; i < _alignMarks.Count && _alignMarks[i].Index <= idx; i++)
            a = _alignMarks[i].Align;
        return a > 0 ? (TextHorizontalAlignment)(a - 1) : _hAlign;
    }

    // <line-height> override as a multiplier of the raw font height, else font height x line spacing -xlinka
    private float LineHeightFor(TextShaper.Line line)
    {
        if (_lineHeightMarks.Count == 0)
            return _lineHeight * line.FontHeightScale;
        int idx = LineFirstSourceIndex(line);
        float h = 0f;
        for (int i = 0; i < _lineHeightMarks.Count && _lineHeightMarks[i].Index <= idx; i++)
            h = _lineHeightMarks[i].Height;
        return (h > 0f ? _rawLineHeight * h : _lineHeight) * line.FontHeightScale;
    }

    // extra height a taller font adds to the line, all of it above the baseline
    private float ExtraLineHeight(TextShaper.Line line)
        => line.FontHeightScale > 1f ? LineHeightFor(line) * line.MaxSizeScale * (1f - 1f / line.FontHeightScale) : 0f;

    private float FirstLineTop(in Rect rect, System.Collections.Generic.IReadOnlyList<TextShaper.Line> lines)
    {
        // block top/bottom relative to the first line's top
        float top = 0f, bottom = 0f, lineTop = 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            float lineHeight = LineHeightFor(line) * line.MaxSizeScale;
            float baseline = lineTop - _ascent * line.MaxSizeScale - ExtraLineHeight(line);
            bool first = i == 0, last = i == lines.Count - 1;
            if (_blockMeasure == TextBlockMeasure.Baselines)
            {
                if (first) top = baseline + lineHeight;
                if (last) bottom = baseline;
            }
            else if (_blockMeasure == TextBlockMeasure.Glyphs && (first || last))
            {
                float high = float.NegativeInfinity, low = float.PositiveInfinity;
                for (int g = 0; g < line.Glyphs.Count; g++)
                {
                    var glyph = line.Glyphs[g];
                    if (glyph.Metrics.Size.y <= 0f)
                        continue;
                    float y = baseline + GlyphBaseline(glyph) + glyph.Metrics.Offset.y;
                    high = System.MathF.Max(high, y + glyph.Metrics.Size.y);
                    low = System.MathF.Min(low, y);
                }
                bool drawn = high > low;
                if (first) top = drawn ? high : baseline + lineHeight * 0.75f;
                if (last) bottom = drawn ? low : baseline;
            }
            lineTop -= lineHeight;
        }
        if (_blockMeasure == TextBlockMeasure.LineBoxes)
            bottom = lineTop;

        return _vAlign switch
        {
            TextVerticalAlignment.Middle => (rect.yMin + rect.yMax - top - bottom) * 0.5f,
            TextVerticalAlignment.Bottom => rect.yMin - bottom,
            _ => rect.yMax - top,
        };
    }

    // main thread, after shaping
    private void MeasureLineFonts(FontSet fontSet, float size)
    {
        var lines = _shaper.Lines;
        float first = _perFontLines ? fontSet.GetLineHeight(size) : 0f;
        if (first <= 0f || fontSet.Fonts.Count == 0)
        {
            for (int l = 0; l < lines.Count; l++)
                lines[l].FontHeightScale = 1f;
            return;
        }
        float firstRatio = FullHeight(fontSet.Fonts[0], size) / first;
        FontAsset? last = null;
        float ratio = 1f;
        for (int l = 0; l < lines.Count; l++)
        {
            var line = lines[l];
            float scale = 0f;
            for (int i = 0; i < line.Glyphs.Count; i++)
            {
                var font = line.Glyphs[i].Font;
                if (font == null || line.Glyphs[i].Codepoint == TextShaper.SpriteGlyph)
                    continue;
                if (!ReferenceEquals(font, last))
                {
                    last = font;
                    float height = FullHeight(font, size);
                    ratio = height > 0f ? height / first : 1f;
                }
                if (ratio > scale)
                    scale = ratio;
            }
            line.FontHeightScale = scale > 0f ? scale : firstRatio > 0f ? firstRatio : 1f;
        }
    }

    private static float FullHeight(FontAsset font, float size)
    {
        float gap = FontLineGap.PerEm(font.AssetURL) * size;
        return font.GetLineHeight(size) + gap;
    }

    // word gap before glyph i = visible whitespace, the previous glyph's advance doesn't reach it
    // reads glyph spacing, not source chars, so a non-breaking space (a real glyph) gives no gap after it -xlinka
    private bool IsWordGap(TextShaper.Line line, int i)
    {
        var prev = line.Glyphs[i - 1];
        float gap = line.Glyphs[i].X - prev.X - prev.Metrics.Advance;
        return gap > _size * 0.2f;
    }

    private int CountWordGaps(TextShaper.Line line)
    {
        int gaps = 0;
        for (int i = 1; i < line.Glyphs.Count; i++)
            if (IsWordGap(line, i)) gaps++;
        return gaps;
    }

    private color GlyphColor(in TextShaper.PositionedGlyph glyph)
    {
        if (_richText && glyph.SourceIndex >= 0 && glyph.SourceIndex < _colors.Count)
            return _colors[glyph.SourceIndex];
        return _color;
    }

    private byte GlyphStyle(in TextShaper.PositionedGlyph glyph)
    {
        if (_richText && glyph.SourceIndex >= 0 && glyph.SourceIndex < _styles.Count)
            return _styles[glyph.SourceIndex];
        return 0;
    }

    private bool HasSizeVariation()
    {
        for (int i = 0; i < _sizes.Count; i++)
            if (_sizes[i] != 1f)
                return true;
        return false;
    }

    // _nobr = true for chars inside a <nobr> run so the shaper doesn't wrap at their spaces
    // false when nothing is nobr, keeps the shaper cache warm -xlinka
    private bool BuildNoBreak()
    {
        _nobr.Clear();
        bool any = false;
        for (int i = 0; i < _styles.Count; i++)
        {
            bool nb = (_styles[i] & RichTextParser.StyleNoBreak) != 0;
            _nobr.Add(nb);
            any |= nb;
        }
        return any;
    }

    // a <= 0 = no highlight
    private color GlyphMark(in TextShaper.PositionedGlyph glyph)
    {
        if (_richText && glyph.SourceIndex >= 0 && glyph.SourceIndex < _marks.Count)
            return _marks[glyph.SourceIndex];
        return default;
    }

    // canvas Y-up
    private float GlyphBaseline(in TextShaper.PositionedGlyph glyph)
    {
        if (glyph.Codepoint == TextShaper.SpriteGlyph)
            return 0f;
        byte style = GlyphStyle(glyph);
        if ((style & (RichTextParser.StyleSup | RichTextParser.StyleSub)) == 0)
            return 0f;
        float around = GlyphSize(glyph) / RichTextParser.SubSupScale;
        return (style & RichTextParser.StyleSup) != 0 ? around * RichTextParser.SupRise : -around * RichTextParser.SubDrop;
    }

    private float GlyphSize(in TextShaper.PositionedGlyph glyph)
        => _richText && glyph.SourceIndex >= 0 && glyph.SourceIndex < _sizes.Count ? _size * _sizes[glyph.SourceIndex] : _size;

    private void EmitGlyph(DrawBatch.RenderData renderData, PhosTriangleSubmesh submesh, PhosMesh mesh, float penX, float penY, in GlyphMetrics metrics, in Rect uv, in color glyphColor, byte style, float glyphSize, float boldDilate, Rect? clipRect)
    {
        float xMin = penX + metrics.Offset.x;
        float yMin = penY + metrics.Offset.y;
        float xMax = xMin + metrics.Size.x;
        float yMax = yMin + metrics.Size.y;
        float uMin = uv.xMin;
        float uMax = uv.xMax;
        float vMin = uv.yMin;
        float vMax = uv.yMax;

        if (clipRect.HasValue)
        {
            var clip = clipRect.Value;
            if (xMax <= clip.xMin || xMin >= clip.xMax || yMax <= clip.yMin || yMin >= clip.yMax)
            {
                return;
            }

            if (xMin < clip.xMin)
            {
                float t = (clip.xMin - xMin) / (xMax - xMin);
                uMin = Lerp(uMin, uMax, t);
                xMin = clip.xMin;
            }
            if (xMax > clip.xMax)
            {
                float t = (clip.xMax - xMin) / (xMax - xMin);
                uMax = Lerp(uMin, uMax, t);
                xMax = clip.xMax;
            }
            if (yMin < clip.yMin)
            {
                float t = (clip.yMin - yMin) / (yMax - yMin);
                vMax = Lerp(vMax, vMin, t);
                yMin = clip.yMin;
            }
            if (yMax > clip.yMax)
            {
                float t = (clip.yMax - yMin) / (yMax - yMin);
                vMin = Lerp(vMax, vMin, t);
                yMax = clip.yMax;
            }
        }

        // faux italic, shear x by skew*(vertexY - baseline) so the top leans right
        float skew = (style & RichTextParser.StyleItalic) != 0 ? 0.2f : 0f;
        var col = glyphColor; // local copy, cant capture an 'in' param in the local function, cheers C#

        void WriteQuad(float dx)
        {
            int v0 = mesh.VertexCount;
            mesh.IncreaseVertexCount(4);

            mesh.RawPositions[v0 + 0] = new float3(xMin + dx + skew * (yMax - penY), yMax, 0f);
            mesh.RawPositions[v0 + 1] = new float3(xMax + dx + skew * (yMax - penY), yMax, 0f);
            mesh.RawPositions[v0 + 2] = new float3(xMax + dx + skew * (yMin - penY), yMin, 0f);
            mesh.RawPositions[v0 + 3] = new float3(xMin + dx + skew * (yMin - penY), yMin, 0f);

            mesh.RawColors[v0 + 0] = col;
            mesh.RawColors[v0 + 1] = col;
            mesh.RawColors[v0 + 2] = col;
            mesh.RawColors[v0 + 3] = col;

            // godot UV is Y-down of course, V=0 at the texture top and the atlas stores uv.yMin = top row, uv.yMax =
            // bottom row, so the screen-top vertex, yMax in Y-up, needs the smaller V - xlinka
            mesh.SetUV(0, v0 + 0, new float2(uMin, vMin));
            mesh.SetUV(0, v0 + 1, new float2(uMax, vMin));
            mesh.SetUV(0, v0 + 2, new float2(uMax, vMax));
            mesh.SetUV(0, v0 + 3, new float2(uMin, vMax));

            if (boldDilate > 0f || mesh.UVChannelCount > 1)
            {
                var dilate = new float2(boldDilate, 0f);
                for (int k = 0; k < 4; k++)
                    mesh.SetUV(1, v0 + k, dilate);
            }

            submesh.AddQuadAsTriangles(v0, v0 + 1, v0 + 2, v0 + 3);
        }

        WriteQuad(0f);
        // bold on a distance-field atlas thickens in place, UV1.x pushes the edge out half a texel, advance stays
        // a coverage atlas has no distance to push so it draws a second offset copy - xlinka
        if ((style & RichTextParser.StyleBold) != 0 && boldDilate <= 0f)
            WriteQuad(glyphSize * 0.04f);

        // underline/strike are solid quads over the glyph advance, in glyph size units
        // underline 0.1 under the baseline, 0.075 thick. strike 0.3 above it, 0.1 thick - xlinka
        if ((style & (RichTextParser.StyleUnderline | RichTextParser.StyleStrike)) != 0)
        {
            float adv = metrics.Advance > 0f ? metrics.Advance : metrics.Size.x;
            float x0 = penX;
            float x1 = penX + adv;
            if ((style & RichTextParser.StyleUnderline) != 0)
                EmitSolidQuad(renderData, x0, penY - glyphSize * 0.1375f, x1, penY - glyphSize * 0.0625f, glyphColor, clipRect);
            if ((style & RichTextParser.StyleStrike) != 0)
                EmitSolidQuad(renderData, x0, penY + glyphSize * 0.25f, x1, penY + glyphSize * 0.35f, glyphColor, clipRect);
        }
    }

    private void EmitMarkBackgrounds(DrawBatch.RenderData renderData,
        in Rect rect, System.Collections.Generic.IReadOnlyList<TextShaper.Line> lines, float blockTop)
    {
        if (lines.Count == 0 || _marks.Count == 0) return;
        var clip = ClipWindow(renderData);
        float top = blockTop;
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            float lh = LineHeightFor(line) * line.MaxSizeScale;
            float ls = AlignLineStart(rect, line.Width, LineAlign(line));
            int gi = 0;
            while (gi < line.Glyphs.Count)
            {
                var mark = GlyphMark(line.Glyphs[gi]);
                if (mark.a <= 0f) { gi++; continue; }

                float startX = line.Glyphs[gi].X;
                float endX = (gi + 1 < line.Glyphs.Count) ? line.Glyphs[gi + 1].X : line.Width;
                int gj = gi + 1;
                while (gj < line.Glyphs.Count)
                {
                    var next = GlyphMark(line.Glyphs[gj]);
                    if (next.a <= 0f || !SameColor(next, mark)) break;
                    endX = (gj + 1 < line.Glyphs.Count) ? line.Glyphs[gj + 1].X : line.Width;
                    gj++;
                }
                EmitSolidQuad(renderData, ls + startX, top - lh, ls + endX, top, mark, clip);
                gi = gj;
            }
            top -= lh;
        }
    }

    private static bool SameColor(in color a, in color b)
        => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    private void EmitEditingVisuals(DrawBatch.RenderData renderData,
        in Rect rect, System.Collections.Generic.IReadOnlyList<TextShaper.Line> lines, float blockTop)
    {
        if (lines.Count == 0) return;
        var clip = ClipWindow(renderData);

        if (_selStart >= 0 && _selStart != _caretPos)
        {
            int a = _selStart < _caretPos ? _selStart : _caretPos;
            int b = _selStart < _caretPos ? _caretPos : _selStart;
            float top = blockTop;
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                float lh = LineHeightFor(line) * line.MaxSizeScale;
                float startX = -1f;
                float endX = -1f;
                for (int gi = 0; gi < line.Glyphs.Count; gi++)
                {
                    var g = line.Glyphs[gi];
                    if (g.SourceIndex >= a && g.SourceIndex < b)
                    {
                        if (startX < 0f) startX = g.X;
                        endX = (gi + 1 < line.Glyphs.Count) ? line.Glyphs[gi + 1].X : line.Width;
                    }
                }
                // spaces have no glyph, a selection of only spaces still shows
                for (int si = 0; si < line.Spaces.Count; si++)
                {
                    var s = line.Spaces[si];
                    if (s.SourceIndex < a || s.SourceIndex >= b)
                        continue;
                    if (startX < 0f || s.X < startX) startX = s.X;
                    if (s.X + s.Width > endX) endX = s.X + s.Width;
                }
                if (startX >= 0f && endX > startX)
                {
                    float ls = AlignLineStart(rect, line.Width, LineAlign(line));
                    EmitSolidQuad(renderData, ls + startX, top - lh, ls + endX, top, _selColor, clip);
                }
                top -= lh;
            }
        }

        if (!_drawCaret)
            return;
        TryGetCaretPos(lines, _caretPos, out int caretLine, out float caretX);
        float caretTop = blockTop;
        for (int li = 0; li < caretLine; li++)
            caretTop -= LineHeightFor(lines[li]) * lines[li].MaxSizeScale;
        float caretLh = LineHeightFor(lines[caretLine]) * lines[caretLine].MaxSizeScale;
        float lineStart = AlignLineStart(rect, lines[caretLine].Width, LineAlign(lines[caretLine]));
        float cx = lineStart + caretX;
        float w = _size * 0.06f;
        if (w < 1f) w = 1f;
        EmitSolidQuad(renderData, cx, caretTop - caretLh, cx + w, caretTop, _caretColor, clip);
    }

    private static void TryGetCaretPos(System.Collections.Generic.IReadOnlyList<TextShaper.Line> lines, int charIndex, out int lineIndex, out float localX)
    {
        // spaces count as well as glyphs, a caret after a typed space sat still till the next letter came - xlinka
        for (int li = 0; li < lines.Count; li++)
        {
            if (lines[li].CaretAt(charIndex, out localX))
            {
                lineIndex = li;
                return;
            }
        }
        lineIndex = lines.Count - 1;
        localX = lines[lineIndex].CaretEnd;
    }

    // line advance the last shape used, 0 before the first one
    internal float LineAdvance => _lineHeight;

    // widest line of the last shape
    internal float ShapedWidth => _shaper.MaxLineWidth;

    // middle of the carets line at that index, in this Texts own rect space and off the last shape
    // IndexAt with one line height added or taken off gives the row above or below
    internal bool TryGetCaretPoint(int index, out float2 point, out float line)
    {
        var lines = _shaper.Lines;
        point = default;
        line = 0f;
        if (lines.Count == 0 || RectTransform is not { } rectTransform)
            return false;
        TryGetCaretPos(lines, index, out int at, out float x);
        var rect = RenderRect(rectTransform.ArrangedRect);
        float top = FirstLineTop(rect, lines);
        for (int i = 0; i < at; i++)
            top -= LineHeightFor(lines[i]) * lines[i].MaxSizeScale;
        line = LineHeightFor(lines[at]) * lines[at].MaxSizeScale;
        point = new float2(AlignLineStart(rect, lines[at].Width, LineAlign(lines[at])) + x, top - line * 0.5f);
        return true;
    }

    internal int ShapedLines => _shaper.Lines.Count;

    // char index nearest a point in this texts own rect space, off the last shape on the main thread. -1 with
    // nothing shaped yet - xlinka
    internal int IndexAt(in float2 point)
    {
        var lines = _shaper.Lines;
        if (lines.Count == 0 || RectTransform is not { } rectTransform)
            return -1;
        var rect = RenderRect(rectTransform.ArrangedRect);
        float top = FirstLineTop(rect, lines);
        int at = 0;
        for (; at < lines.Count - 1; at++)
        {
            float height = LineHeightFor(lines[at]) * lines[at].MaxSizeScale;
            if (point.y >= top - height)
                break;
            top -= height;
        }
        var line = lines[at];
        float x = point.x - AlignLineStart(rect, line.Width, LineAlign(line));
        // nearest caret stop, spaces are stops too so a click lands between two of them or past the last one
        int best = -1;
        float bestGap = float.PositiveInfinity;
        int end = -1;
        for (int i = 0; i < line.Glyphs.Count; i++)
        {
            var glyph = line.Glyphs[i];
            NearerStop(glyph.SourceIndex, glyph.X, x, ref best, ref bestGap);
            end = System.Math.Max(end, glyph.SourceIndex + (glyph.Codepoint > 0xFFFF ? 2 : 1));
        }
        for (int i = 0; i < line.Spaces.Count; i++)
        {
            var space = line.Spaces[i];
            NearerStop(space.SourceIndex, space.X, x, ref best, ref bestGap);
            end = System.Math.Max(end, space.SourceIndex + 1);
        }
        if (end >= 0)
        {
            NearerStop(end, line.CaretEnd, x, ref best, ref bestGap);
            return best;
        }
        // a line with no glyphs starts right after the hard breaks above it
        int breaks = 0;
        for (int i = 0; i < at; i++)
        {
            if (lines[i].HardBreak)
                breaks++;
        }
        string text = _shapedText;
        int index = 0;
        for (int seen = 0; index < text.Length && seen < breaks; index++)
        {
            if (text[index] == '\n')
                seen++;
        }
        return index;
    }

    // a tie goes to the later index, a combining mark shares its x with the letter after it
    private static void NearerStop(int index, float stopX, float x, ref int best, ref float bestGap)
    {
        float gap = System.MathF.Abs(stopX - x);
        if (gap < bestGap || (gap == bestGap && index > best))
        {
            best = index;
            bestGap = gap;
        }
    }

    private static readonly color SpriteTint = color.White;

    // <font> names to FontSets on main since it walks the FontSetGroup's child slots, the shaper worker only reads
    // the resolved refs -xlinka
    private void ResolveFontMarks()
    {
        _resolvedFontMarks.Clear();
        for (int i = 0; i < _fontMarks.Count; i++)
        {
            var m = _fontMarks[i];
            FontSet? f = (m.Name != null && _fontGroup != null) ? _fontGroup.Get(m.Name) : null;
            _resolvedFontMarks.Add((m.Index, f));
        }
        _fontMarksArg = _resolvedFontMarks.Count > 0 ? _resolvedFontMarks : null;
    }

    // main thread, distinct names only. the worker emit never touches the slot tree -xlinka
    private void ResolveSprites()
    {
        _resolvedSprites.Clear();
        if (_spriteSet == null)
            return;
        for (int i = 0; i < _sprites.Count; i++)
        {
            var name = _sprites[i];
            if (string.IsNullOrEmpty(name) || _resolvedSprites.ContainsKey(name))
                continue;
            var sprite = _spriteSet.Get(name);
            var tex = sprite?.Texture.Target;
            if (sprite != null && tex != null)
            {
                var uv = sprite.UVRect.Value;
                // frame sheet shows one frame at a time, the material slides the window along it
                var asset = tex.Asset;
                if (asset != null && asset.AnimationFrames > 1)
                {
                    var cell = asset.AnimationFrameRect(0);
                    uv = new Rect(cell.x + uv.x * cell.width, cell.y + uv.y * cell.height, uv.width * cell.width, uv.height * cell.height);
                }
                _resolvedSprites[name] = (tex, uv, sprite.Material.Target);
            }
        }

        _spriteAspects.Clear();
        bool anyAspect = false;
        for (int i = 0; i < _sprites.Count; i++)
        {
            float aspect = 1f;
            var name = _sprites[i];
            if (!string.IsNullOrEmpty(name) && _resolvedSprites.TryGetValue(name, out var resolved))
            {
                var asset = resolved.texture.Asset;
                if (asset != null && asset.Width > 0 && asset.Height > 0)
                {
                    float w = resolved.uv.width * asset.Width;
                    float h = resolved.uv.height * asset.Height;
                    if (w > 0f && h > 0f)
                    {
                        aspect = w / h;
                        anyAspect = true;
                    }
                }
            }
            _spriteAspects.Add(aspect);
        }
        _spriteAspectsArg = anyAspect ? _spriteAspects : null;
    }

    // for a sprite texture or material that arrived after the row was laid out
    public void Refresh()
    {
        RectTransform?.MarkChangeDirty();
    }

    // quad at the reserved square from the main-thread snapshot. draws nothing for an unresolved name, no SpriteSet
    // or an unknown one -xlinka
    private void EmitSprite(DrawBatch.RenderData renderData, in TextShaper.PositionedGlyph glyph, float x, float y, Rect? clip)
    {
        if (glyph.SourceIndex < 0 || glyph.SourceIndex >= _sprites.Count)
            return;
        var name = _sprites[glyph.SourceIndex];
        if (name == null || !_resolvedSprites.TryGetValue(name, out var resolved))
            return;

        var m = glyph.Metrics;
        float x0 = x + m.Offset.x;
        float y0 = y + m.Offset.y;
        var rect = Rect.FromMinMax(new float2(x0, y0), new float2(x0 + m.Size.x, y0 + m.Size.y));
        var submesh = renderData.GetSubmesh(resolved.material, resolved.texture, DrawBatch.RenderData.ImageTexture);
        RawImage.GenerateImage(submesh.Mesh, submesh, rect, resolved.uv, null, false, in SpriteTint, clip);
        if (resolved.texture.Asset is { AnimationFrames: > 1 } sheet)
            renderData.NotePlaying(sheet.AnimationFps);
    }

    private static void EmitSolidQuad(DrawBatch.RenderData renderData, float x0, float y0, float x1, float y1, in color c, Rect? clip)
    {
        if (x1 <= x0 || y1 <= y0) return;
        var submesh = renderData.GetSubmesh(null, null, DrawBatch.RenderData.ImageTexture);
        RawImage.GenerateImage(submesh.Mesh, submesh, Rect.FromMinMax(new float2(x0, y0), new float2(x1, y1)), Rect.UnitRect, null, false, in c, clip);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static void PrepareMesh(PhosMesh mesh)
    {
        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
    }
}
