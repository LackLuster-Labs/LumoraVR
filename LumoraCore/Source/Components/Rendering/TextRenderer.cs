// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Helio.UI;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class TextRenderer : ProceduralMesh, IPrimaryColorSource
{
    // no wrapping, only typed newlines break lines
    public readonly Sync<string> Text;

    // font size in metres, one em
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Size;

    // vertex colour on every glyph
    public readonly Sync<color> Color;

    // shaping and the glyph atlas come from here, no font renders NOTHING
    public readonly AssetRef<FontSet> Font;

    public readonly Sync<TextHorizontalAlignment> HorizontalAlign;
    public readonly Sync<TextVerticalAlignment> VerticalAlign;
    public readonly Sync<float> LineSpacing;

    // forwarded to the text material, transparent = no outline
    public readonly Sync<colorHDR> OutlineColor;

    // atlas texels, 0 = none. makes floating text readable over anything
    public readonly Sync<float> OutlineThickness;

    // a band of light sweeping across the letters, 0 = none. forwarded to the text material
    public readonly Sync<float> Shimmer;
    public readonly Sync<colorHDR> ShimmerColor;

    // metres, 0 = no limit. set on the child renderer as a Godot visibility range with a fade band -xlinka
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxViewDistance;

    // every page copies this materials look, tint, outline, face, culling, depth, draw order, stencil, and each page
    // keeps its own atlas
    // empty = the outline above and defaults. one style can serve any number of texts -xlinka
    public readonly SyncRef<TextMaterial> Style;

    // reads from the slots -Z side not +Z, glyphs get a half turn about the slots up axis. package text reads this way
    public readonly Sync<bool> FaceBackward;

    public readonly Sync<bool> RichText;

    // tags parsed regardless of RichText
    [OldName("NullText")]
    public readonly Sync<string> FallbackText;

    // which block the vertical alignment lines up with the slot origin
    public readonly Sync<TextBlockMeasure> BlockMeasure;

    // on = each line is as tall as the tallest full line height, line gap included, of any font its glyphs came from
    // off = every line is the first fonts ascent + descent
    public readonly Sync<bool> FullLineHeight;

    public readonly Sync<bool> TrueTagColors;

    public const float ViewDistanceFadeMargin = 3f;

    // laid-out size in local metres, set during meshing, zero with no text or font. fit backing panels to this
    public float2 RenderedSize { get; private set; }

    private readonly TextShaper _shaper = new();

    // shaped state captured on the engine thread for mesh emission
    private string _text = string.Empty;
    private float _size;
    private color _color;
    private TextHorizontalAlignment _hAlign;
    private TextVerticalAlignment _vAlign;
    private float _lineSpacing;
    private bool _faceBackward;
    private bool _richText;
    private bool _trueTagColors;
    private TextBlockMeasure _blockMeasure;
    private bool _fullLineHeight;
    private FontSet? _fontSet;

    // rich-text state per shaped character, reused every regen
    private readonly StringBuilder _richBuilder = new();
    private readonly List<color> _colors = new();
    private readonly List<byte> _styles = new();
    private readonly List<float> _sizes = new();
    private readonly List<color> _marks = new();
    private readonly List<string?> _sprites = new();
    private readonly List<bool> _nobr = new();
    private readonly List<RichTextParser.AlignMark> _alignMarks = new();
    private readonly List<RichTextParser.LineHeightMark> _lineHeightMarks = new();
    private readonly List<RichTextParser.FontMark> _fontMarks = new();
    // per line from the last regen, height and baseline drop from the top
    private readonly List<float> _lineHeights = new();
    private readonly List<float> _lineDrops = new();
    private TextMaterial? _watchedStyle;
    private Action<TextMaterial>? _onStyleChanged;

    // what the last build drew from, a font that moves only rebuilds the texts whose glyphs it moved, see FontMoved
    private FontSet? _builtFont;
    private FontAsset? _builtPrimary;
    private int _builtGeneration = -1;
    private string _builtShaped = string.Empty;
    private float _builtSize;
    private bool _builtLookups;

    // the first font every glyph of the last build came from and its atlas epoch then, null when any glyph came from
    // elsewhere or was missing. a font gaining glyphs can't change such a text, FontMoved lets it be -xlinka
    private FontAsset? _ownFont;
    private TextureAsset? _ownAtlas;
    private int _ownEpoch;

    // TextFontWatch's, which font this text follows and where it sits in that list
    private IAssetProvider<FontSet>? _watchedProvider;
    internal TextFontWatch.Group? FontWatchGroup;
    internal int FontWatchIndex = -1;

    private Slot _rendererSlot = null!;
    private MeshRenderer _renderer = null!;
    private TextMaterial _material = null!;
    private HashSet<Component>? _hiddenBy;

    // only the generated renderer changes, the authored text and slot still sync as normal - xlinka
    internal void SetHiddenBy(Component source, bool hidden)
    {
        bool changed = hidden ? (_hiddenBy ??= new()).Add(source) : _hiddenBy?.Remove(source) == true;
        if (changed && _rendererSlot is { IsDestroyed: false })
            _rendererSlot.ActiveSelf.Value = _hiddenBy == null || _hiddenBy.Count == 0;
    }

    private Slot? _sortRoot;
    private int _sortOrder;
    private float _sortSlack;

    // local, never synced. the generated renderer joins the sort group of root at this order, see
    // MeshRenderer.TransparencySortRoot and TransparencySortSlack
    public void SetTransparencySort(Slot? root, int order, float slack = 0f)
    {
        _sortRoot = root;
        _sortOrder = order;
        _sortSlack = slack;
        ApplyTransparencySort();
    }

    private void ApplyTransparencySort()
    {
        if (_renderer == null || _renderer.IsDestroyed)
            return;
        if (_renderer.SortingOrder.Value != _sortOrder)
            _renderer.SortingOrder.Value = _sortOrder;
        _renderer.TransparencySortSlack = _sortSlack;
        _renderer.TransparencySortRoot = _sortRoot;
    }

    // a material binds one atlas so one submesh + material each. pool grows to the high-water mark, reused each regen
    // submesh i = _materialPool[i] = Materials[i]. _material stays pool[0] -xlinka
    private readonly List<TextMaterial> _materialPool = new();
    private readonly Dictionary<TextureAsset, PhosTriangleSubmesh> _atlasToSubmesh = new();
    private readonly List<TextureAsset> _regenAtlases = new();

    public TextRenderer()
    {
        Text = new Sync<string>(this, string.Empty);
        Size = new Sync<float>(this, 0.1f);
        Color = new Sync<color>(this, Lumora.Core.Math.color.White);
        Font = new AssetRef<FontSet>(this);
        HorizontalAlign = new Sync<TextHorizontalAlignment>(this, TextHorizontalAlignment.Center);
        VerticalAlign = new Sync<TextVerticalAlignment>(this, TextVerticalAlignment.Middle);
        LineSpacing = new Sync<float>(this, 1f);
        OutlineColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        OutlineThickness = new Sync<float>(this, 0f);
        Shimmer = new Sync<float>(this, 0f);
        ShimmerColor = new Sync<colorHDR>(this, colorHDR.White);
        MaxViewDistance = new Sync<float>(this, 0f);
        Style = new SyncRef<TextMaterial>(this);
        FaceBackward = new Sync<bool>(this, false);
        RichText = new Sync<bool>(this, false);
        FallbackText = new Sync<string>(this, string.Empty);
        BlockMeasure = new Sync<TextBlockMeasure>(this, TextBlockMeasure.LineBoxes);
        FullLineHeight = new Sync<bool>(this, false);
        TrueTagColors = new Sync<bool>(this, false);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Text);
        SubscribeToChanges(Size);
        SubscribeToChanges(Color);
        SubscribeToChanges(HorizontalAlign);
        SubscribeToChanges(VerticalAlign);
        SubscribeToChanges(LineSpacing);
        SubscribeToChanges(FaceBackward);
        SubscribeToChanges(RichText);
        SubscribeToChanges(FallbackText);
        SubscribeToChanges(BlockMeasure);
        SubscribeToChanges(FullLineHeight);
        SubscribeToChanges(TrueTagColors);
        // outline is a material param, not geometry, forward it and don't re-mesh
        OutlineColor.OnChanged += _ => ApplyOutline();
        OutlineThickness.OnChanged += _ => ApplyOutline();
        Shimmer.OnChanged += _ => ApplyOutline();
        ShimmerColor.OnChanged += _ => ApplyOutline();
        MaxViewDistance.OnChanged += _ => ApplyViewDistance();
        Style.OnTargetChange += _ => WatchStyle();
    }

    public override void OnDestroy()
    {
        if (_watchedStyle != null && _onStyleChanged != null)
            _watchedStyle.LookChanged -= _onStyleChanged;
        _watchedStyle = null;
        TextFontWatch.Unwatch(this);
        _watchedProvider = null;
        base.OnDestroy();
    }

    // Style is a separate component, pages follow it through its change event
    private void WatchStyle()
    {
        var style = Style.Target;
        if (!ReferenceEquals(style, _watchedStyle))
        {
            _onStyleChanged ??= _ => ApplyOutline();
            if (_watchedStyle != null)
                _watchedStyle.LookChanged -= _onStyleChanged;
            _watchedStyle = style;
            if (style != null)
                style.LookChanged += _onStyleChanged;
        }
        ApplyOutline();
    }

    // outline is shared by every atlas material, push it to the whole pool, not just _material
    // an empty pool (renderer not built yet) is fine -xlinka
    private void ApplyOutline()
    {
        for (int i = 0; i < _materialPool.Count; i++)
        {
            var m = _materialPool[i];
            if (m == null || m.IsDestroyed)
                continue;
            ApplyLook(m);
        }
    }

    // page look besides its atlas, the styles, or with no style the outline here plus defaults
    private void ApplyLook(TextMaterial m)
    {
        var style = Style.Target;
        if (style != null && style.IsDestroyed)
            style = null;
        m.BaseColor.Value = style?.BaseColor.Value ?? colorHDR.White;
        m.OutlineColor.Value = style?.OutlineColor.Value ?? OutlineColor.Value;
        m.OutlineWidth.Value = style?.OutlineWidth.Value ?? OutlineThickness.Value;
        m.Weight.Value = style?.Weight.Value ?? 0f;
        m.EdgeSoftness.Value = style?.EdgeSoftness.Value ?? 0f;
        m.Shimmer.Value = style?.Shimmer.Value ?? Shimmer.Value;
        m.ShimmerColor.Value = style?.ShimmerColor.Value ?? ShimmerColor.Value;
        m.UseAlphaCutoff.Value = style?.UseAlphaCutoff.Value ?? true;
        m.AlphaCutoff.Value = style?.AlphaCutoff.Value ?? 0.5f;
        m.BlendMode.Value = style?.BlendMode.Value ?? BlendMode.Alpha;
        m.Culling.Value = style?.Culling.Value ?? Culling.None;
        m.DepthWrite.Value = style?.DepthWrite.Value ?? ZWrite.Auto;
        m.DepthTest.Value = style?.DepthTest.Value ?? ZTest.LessOrEqual;
        m.RenderQueue.Value = style?.RenderQueue.Value ?? 0;
        m.ColorWriteMask.Value = style?.ColorWriteMask.Value ?? ColorMask.RGBA;
        m.StencilCompare.Value = style?.StencilCompare.Value ?? StencilComparison.Always;
        m.StencilAction.Value = style?.StencilAction.Value ?? StencilOperation.Keep;
        m.StencilReference.Value = style?.StencilReference.Value ?? (byte)0;
        m.StencilWriteMask.Value = style?.StencilWriteMask.Value ?? byte.MaxValue;
        m.StencilReadMask.Value = style?.StencilReadMask.Value ?? byte.MaxValue;
        m.DepthOffsetSlope.Value = style?.DepthOffsetSlope.Value ?? 0f;
        m.DepthOffsetUnits.Value = style?.DepthOffsetUnits.Value ?? 0f;
        m.AutoBackground.Value = style?.AutoBackground.Value ?? true;
        m.BackgroundColor.Value = style?.BackgroundColor.Value ?? new colorHDR(0f, 0f, 0f, 0f);
    }

    public override void OnStart()
    {
        EnsureLocalRenderer();
        base.OnStart();
        // a style loaded with the text was set before anything subscribed
        WatchStyle();
        WatchFont();
    }

    // a new provider or its font landing comes through here as a change of Font, a font gaining glyphs through
    // TextFontWatch. no per frame poll, thousands of labels polling one font every frame was most of a worlds updates
    public override void OnChanges()
    {
        base.OnChanges();
        WatchFont();
        FontMoved();
    }

    private void WatchFont()
    {
        var provider = Font.Target;
        if (ReferenceEquals(provider, _watchedProvider) && (provider == null) == (FontWatchGroup == null))
            return;
        TextFontWatch.Unwatch(this);
        _watchedProvider = provider;
        if (provider != null && World != null && !IsDestroyed)
            TextFontWatch.Watch(World, this, provider);
    }

    // one new glyph bumps the shared font generation but doesnt mean every bloody label needs rebuilding
    // request pending glyphs again then rebuild only if this texts glyphs moved - xlinka
    internal void FontMoved()
    {
        if (IsDestroyed || phosMesh == null)
            return;
        var font = Font.Target?.Asset;
        if (!ReferenceEquals(font, _builtFont))
        {
            RegenerateMesh();
            return;
        }
        if (font == null)
            return;
        var primary = Primary(font);
        if (font.CacheGeneration == _builtGeneration && ReferenceEquals(primary, _builtPrimary))
            return;
        if (!_builtLookups)
        {
            RegenerateMesh();
            return;
        }
        // every glyph from the first font and none of them moved, so asking again would get the same lookups
        if (primary != null && ReferenceEquals(primary, _builtPrimary) && ReferenceEquals(primary, _ownFont)
            && primary.AtlasEpoch == _ownEpoch && ReferenceEquals(primary.AtlasTexture, _ownAtlas))
        {
            _builtGeneration = font.CacheGeneration;
            return;
        }
        TextShaper.RequestGlyphs(font, _builtShaped, _builtSize, background: true);
        if (ReferenceEquals(primary, _builtPrimary) && _shaper.LookupsStillHold())
        {
            _builtGeneration = font.CacheGeneration;
            return;
        }
        RegenerateMesh();
    }

    private static FontAsset? Primary(FontSet font) => font.Fonts.Count > 0 ? font.Fonts[0] : null;

    private void NoteBuilt(FontSet? font, string shaped, bool lookups)
    {
        _builtFont = font;
        _builtPrimary = font != null ? Primary(font) : null;
        _builtGeneration = font?.CacheGeneration ?? -1;
        _builtShaped = shaped;
        _builtSize = _size;
        _builtLookups = lookups;
        _ownFont = null;
        _ownAtlas = null;
        if (lookups && font != null && _builtPrimary is { } first)
        {
            // the epoch read either side of the check, a move in between and it doesn't count
            int epoch = first.AtlasEpoch;
            if (_shaper.AllOwnedBy(font, first) && first.AtlasEpoch == epoch)
            {
                _ownFont = first;
                _ownAtlas = first.AtlasTexture;
                _ownEpoch = epoch;
            }
        }
    }

    private void EnsureLocalRenderer()
    {
        if (_rendererSlot != null && !_rendererSlot.IsDestroyed)
            return;

        _rendererSlot = Slot.AddLocalSlot("TextRenderer");
        _rendererSlot.ActiveSelf.Value = _hiddenBy == null || _hiddenBy.Count == 0;
        _material = _rendererSlot.AttachComponent<TextMaterial>();
        _renderer = _rendererSlot.AttachComponent<MeshRenderer>();
        _renderer.Mesh.Target = this;
        _renderer.Material.Target = _material; // Materials[0] = _material, the first atlas

        // seed the pool so pool[0] == Materials[0], extra atlases attach materials lazily during meshing -xlinka
        _materialPool.Clear();
        _materialPool.Add(_material);
        ApplyOutline();

        // alpha-cut glyphs in a shadow cascade give you nothing or a solid black rectangle, plus a second pass over
        // every glyph, shite either way -xlinka
        _renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        ApplyViewDistance();
        ApplyTransparencySort();
    }

    private void ApplyViewDistance()
    {
        if (_renderer == null || _renderer.IsDestroyed)
            return;
        float distance = MathF.Max(0f, MaxViewDistance.Value);
        float margin = distance > 0f ? ViewDistanceFadeMargin : 0f;
        if (_renderer.MaxViewDistance == distance && _renderer.ViewDistanceFadeMargin == margin)
            return;
        _renderer.MaxViewDistance = distance;
        _renderer.ViewDistanceFadeMargin = margin;
        _renderer.MarkChangeDirty();
    }

    protected override void PrepareAssetUpdateData()
    {
        _text = Text.Value ?? FallbackText.Value ?? string.Empty;
        _richText = RichText.Value || Text.Value == null;
        _trueTagColors = TrueTagColors.Value;
        _blockMeasure = BlockMeasure.Value;
        _fullLineHeight = FullLineHeight.Value;
        _size = Size.Value;
        _color = Color.Value;
        _hAlign = HorizontalAlign.Value;
        _vAlign = VerticalAlign.Value;
        _lineSpacing = LineSpacing.Value;
        _faceBackward = FaceBackward.Value;
        _fontSet = Font.Target?.Asset;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        meshChanges.SetAll();

        mesh.Clear(); // also empties Submeshes, per-atlas ones are made lazily below
        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
        _atlasToSubmesh.Clear();
        _regenAtlases.Clear();

        var font = _fontSet;
        NoteBuilt(font, string.Empty, lookups: false);
        if (font == null || !font.IsValid || string.IsNullOrEmpty(_text))
        {
            RenderedSize = float2.Zero;
            return; // Clear left 0 submeshes so nothing renders
        }

        string shaped = _text;
        IReadOnlyList<float>? sizeArg = null;
        IReadOnlyList<bool>? nobrArg = null;
        bool anyBold = false;
        if (_richText)
        {
            RichTextParser.Parse(_text, _color, _richBuilder, _colors, _styles, _sizes, _marks, _sprites, _alignMarks, _lineHeightMarks, _fontMarks, _size, _trueTagColors);
            shaped = _richBuilder.ToString();
            bool sized = false, unbroken = false;
            _nobr.Clear();
            for (int i = 0; i < _styles.Count; i++)
            {
                sized |= _sizes[i] != 1f;
                bool nb = (_styles[i] & RichTextParser.StyleNoBreak) != 0;
                _nobr.Add(nb);
                unbroken |= nb;
                anyBold |= (_styles[i] & RichTextParser.StyleBold) != 0;
            }
            sizeArg = sized ? _sizes : null;
            nobrArg = unbroken ? _nobr : null;
        }
        if (string.IsNullOrEmpty(shaped))
        {
            RenderedSize = float2.Zero;
            return;
        }
        // bold glyphs push their distance-field edge out by UV1.x (Text_Unlit)
        if (anyBold)
            mesh.SetHasUV(1, true);

        // new glyphs draw on the glyph thread, an avatar's labels drew theirs here at 12-130 ms each and froze the frame
        // for up to a second. a pending one is a gap till it lands and the font watch rebuilds this text -xlinka
        TextShaper.RequestGlyphs(font, shaped, _size, background: true);
        _shaper.KeepLookups = true;
        _shaper.Shape(font, shaped, _size, wrap: false, maxWidth: 0f, sizeArg, nobrArg);
        NoteBuilt(font, shaped, lookups: true);
        var lines = _shaper.Lines;
        if (lines.Count == 0)
        {
            RenderedSize = float2.Zero;
            return; // empty mesh, nothing renders
        }

        MeasureLines(font, lines);

        float maxLineWidth = 0f;
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Width > maxLineWidth)
                maxLineWidth = lines[i].Width;
        float blockTop = FirstLineTop(lines, out float blockHeight);
        RenderedSize = new float2(maxLineWidth, blockHeight);

        // every glyph goes to its own atlas's submesh so fallback fonts (CJK, emoji, symbols) render, not drop
        // one submesh + material per distinct atlas -xlinka
        float lineTop = blockTop;
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            float penX = LineAlign(line) switch
            {
                TextHorizontalAlignment.Center => -line.Width * 0.5f,
                TextHorizontalAlignment.Right => -line.Width,
                _ => 0f,
            };
            float penY = lineTop - _lineDrops[lineIndex];

            for (int i = 0; i < line.Glyphs.Count; i++)
            {
                var glyph = line.Glyphs[i];
                var atlas = glyph.Font?.AtlasTexture;
                if (atlas == null)
                    continue; // atlas not built yet, a CacheGeneration bump re-drives this

                var submesh = GetOrCreateSubmesh(mesh, atlas);
                if (!_richText)
                {
                    EmitGlyph(mesh, submesh, penX + glyph.DrawX, penY, glyph.Metrics, glyph.UV);
                    continue;
                }
                byte style = GlyphStyle(glyph);
                float glyphSize = GlyphSize(glyph);
                float dilate = (style & RichTextParser.StyleBold) != 0 && atlas.IsMSDF ? 0.5f / System.Math.Max(atlas.MsdfPixelRange, 1) : 0f;
                EmitStyledGlyph(mesh, submesh, penX + glyph.DrawX, penY + GlyphBaseline(style, glyphSize), glyph.Metrics, glyph.UV,
                    _colors[glyph.SourceIndex], style, dilate, glyphSize);
            }
            lineTop -= _lineHeights[lineIndex];
        }

        BindAtlasMaterials();
    }

    // line height and top-to-baseline drop. height = largest glyph (<size>) times line spacing or <line-height>,
    // with FullLineHeight the tallest font its glyphs came from, line gap included
    // extra height from a taller font goes above the baseline -xlinka
    private void MeasureLines(FontSet font, IReadOnlyList<TextShaper.Line> lines)
    {
        _lineHeights.Clear();
        _lineDrops.Clear();
        float ascent = font.GetAscent(_size);
        float first = _fullLineHeight && font.Fonts.Count > 0 ? FullHeight(font.Fonts[0]) : font.GetLineHeight(_size);
        if (first <= 0f)
            first = _size;
        for (int l = 0; l < lines.Count; l++)
        {
            var line = lines[l];
            float tallest = first;
            if (_fullLineHeight)
            {
                FontAsset? last = null;
                for (int i = 0; i < line.Glyphs.Count; i++)
                {
                    var glyphFont = line.Glyphs[i].Font;
                    if (glyphFont == null || ReferenceEquals(glyphFont, last))
                        continue;
                    last = glyphFont;
                    tallest = MathF.Max(tallest, FullHeight(glyphFont));
                }
            }
            float height = tallest * LineSpacingFor(line) * line.MaxSizeScale;
            _lineHeights.Add(height);
            float extra = tallest > first ? height * (1f - first / tallest) : 0f;
            _lineDrops.Add(ascent * line.MaxSizeScale + extra);
        }
    }

    private float FullHeight(FontAsset font)
    {
        var url = font.AssetURL;
        float gap = url != null && url.IsFile ? FontLineGap.PerEm(url.LocalPath) * _size : 0f;
        return font.GetLineHeight(_size) + gap;
    }

    // <line-height> on the line, else LineSpacing
    private float LineSpacingFor(TextShaper.Line line)
    {
        if (!_richText || _lineHeightMarks.Count == 0)
            return _lineSpacing;
        int index = line.Glyphs.Count > 0 ? line.Glyphs[0].SourceIndex : -1;
        float height = 0f;
        for (int i = 0; i < _lineHeightMarks.Count && _lineHeightMarks[i].Index <= index; i++)
            height = _lineHeightMarks[i].Height;
        return height > 0f ? height : _lineSpacing;
    }

    // <align> on the line, else HorizontalAlign. unbounded text has no width to justify across
    private TextHorizontalAlignment LineAlign(TextShaper.Line line)
    {
        var align = _hAlign;
        if (_richText && _alignMarks.Count > 0)
        {
            int index = line.Glyphs.Count > 0 ? line.Glyphs[0].SourceIndex : -1;
            byte a = 0;
            for (int i = 0; i < _alignMarks.Count && _alignMarks[i].Index <= index; i++)
                a = _alignMarks[i].Align;
            if (a > 0)
                align = (TextHorizontalAlignment)(a - 1);
        }
        return align == TextHorizontalAlignment.Justify ? TextHorizontalAlignment.Left : align;
    }

    // first line top for vertical alignment about the origin, plus the aligned block height, from line boxes, drawn
    // glyphs where an empty line counts from 3/4 of a line above its baseline, or one line height above the first
    // baseline down to the last -xlinka
    private float FirstLineTop(IReadOnlyList<TextShaper.Line> lines, out float blockHeight)
    {
        float top = 0f, bottom = 0f, lineTop = 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            float baseline = lineTop - _lineDrops[i];
            bool first = i == 0, last = i == lines.Count - 1;
            if (_blockMeasure == TextBlockMeasure.Baselines)
            {
                if (first) top = baseline + _lineHeights[i];
                if (last) bottom = baseline;
            }
            else if (_blockMeasure == TextBlockMeasure.Glyphs && (first || last))
            {
                float high = float.NegativeInfinity, low = float.PositiveInfinity;
                for (int g = 0; g < line.Glyphs.Count; g++)
                {
                    var glyph = line.Glyphs[g];
                    if (glyph.Metrics.Size.y <= 0f || glyph.Codepoint == TextShaper.SpriteGlyph)
                        continue;
                    float y = baseline + (_richText ? GlyphBaseline(GlyphStyle(glyph), GlyphSize(glyph)) : 0f) + glyph.Metrics.Offset.y;
                    high = MathF.Max(high, y + glyph.Metrics.Size.y);
                    low = MathF.Min(low, y);
                }
                bool drawn = high > low;
                if (first) top = drawn ? high : baseline + _lineHeights[i] * 0.75f;
                if (last) bottom = drawn ? low : baseline;
            }
            lineTop -= _lineHeights[i];
        }
        if (_blockMeasure == TextBlockMeasure.LineBoxes)
            bottom = lineTop;

        blockHeight = top - bottom;
        return _vAlign switch
        {
            TextVerticalAlignment.Middle => -(top + bottom) * 0.5f,
            TextVerticalAlignment.Bottom => -bottom,
            _ => -top,
        };
    }

    private byte GlyphStyle(in TextShaper.PositionedGlyph glyph)
        => (uint)glyph.SourceIndex < (uint)_styles.Count ? _styles[glyph.SourceIndex] : (byte)0;

    private float GlyphSize(in TextShaper.PositionedGlyph glyph)
        => (uint)glyph.SourceIndex < (uint)_sizes.Count ? _size * _sizes[glyph.SourceIndex] : _size;

    private static float GlyphBaseline(byte style, float glyphSize)
    {
        if ((style & (RichTextParser.StyleSup | RichTextParser.StyleSub)) == 0)
            return 0f;
        float around = glyphSize / RichTextParser.SubSupScale;
        return (style & RichTextParser.StyleSup) != 0 ? around * RichTextParser.SupRise : -around * RichTextParser.SubDrop;
    }

    private void EmitGlyph(PhosMesh mesh, PhosTriangleSubmesh submesh, float penX, float penY, in GlyphMetrics metrics, in Rect uv)
        => EmitStyledGlyph(mesh, submesh, penX, penY, metrics, uv, _color, 0, 0f, _size);

    private void EmitStyledGlyph(PhosMesh mesh, PhosTriangleSubmesh submesh, float penX, float penY, in GlyphMetrics metrics, in Rect uv,
        in color glyphColor, byte style, float boldDilate, float glyphSize)
    {
        WriteGlyphQuad(mesh, submesh, penX, penY, metrics, uv, glyphColor, style, boldDilate);
        // coverage atlas has no edge to push, so bold draws the glyph twice slightly offset
        if ((style & RichTextParser.StyleBold) != 0 && boldDilate <= 0f)
            WriteGlyphQuad(mesh, submesh, penX + glyphSize * 0.04f, penY, metrics, uv, glyphColor, style, 0f);
    }

    private void WriteGlyphQuad(PhosMesh mesh, PhosTriangleSubmesh submesh, float penX, float penY, in GlyphMetrics metrics, in Rect uv,
        in color glyphColor, byte style, float boldDilate)
    {
        float xMin = penX + metrics.Offset.x;
        float yMin = penY + metrics.Offset.y;
        float xMax = xMin + metrics.Size.x;
        float yMax = yMin + metrics.Size.y;
        // italic skew, top leans right by 0.2 of the height above the baseline
        float skew = (style & RichTextParser.StyleItalic) != 0 ? 0.2f : 0f;
        float topShift = skew * (yMax - penY), bottomShift = skew * (yMin - penY);
        float x0 = xMin + topShift, x1 = xMax + topShift, x2 = xMax + bottomShift, x3 = xMin + bottomShift;
        // half turn about Y = negate X in the z = 0 plane, the winding flips with it
        if (_faceBackward)
        {
            x0 = -x0;
            x1 = -x1;
            x2 = -x2;
            x3 = -x3;
        }

        int v0 = mesh.VertexCount;
        mesh.IncreaseVertexCount(4);

        mesh.RawPositions[v0 + 0] = new float3(x0, yMax, 0f);
        mesh.RawPositions[v0 + 1] = new float3(x1, yMax, 0f);
        mesh.RawPositions[v0 + 2] = new float3(x2, yMin, 0f);
        mesh.RawPositions[v0 + 3] = new float3(x3, yMin, 0f);

        mesh.RawColors[v0 + 0] = glyphColor;
        mesh.RawColors[v0 + 1] = glyphColor;
        mesh.RawColors[v0 + 2] = glyphColor;
        mesh.RawColors[v0 + 3] = glyphColor;

        // godot UV is Y-down so the screen-TOP vertex samples the atlas-top row with the smaller V, same convention
        // as Helio Text glyph emission -xlinka
        mesh.SetUV(0, v0 + 0, new float2(uv.xMin, uv.yMin));
        mesh.SetUV(0, v0 + 1, new float2(uv.xMax, uv.yMin));
        mesh.SetUV(0, v0 + 2, new float2(uv.xMax, uv.yMax));
        mesh.SetUV(0, v0 + 3, new float2(uv.xMin, uv.yMax));

        if (mesh.HasUV1s)
        {
            var dilate = new float2(boldDilate, 0f);
            for (int k = 0; k < 4; k++)
                mesh.SetUV(1, v0 + k, dilate);
        }

        submesh.AddQuadAsTriangles(v0, v0 + 1, v0 + 2, v0 + 3);
    }

    // made on first use per regen, in first-seen order and recorded in _regenAtlases
    // so submesh i == _regenAtlases[i] == the material it binds -xlinka
    private PhosTriangleSubmesh GetOrCreateSubmesh(PhosMesh mesh, TextureAsset atlas)
    {
        if (_atlasToSubmesh.TryGetValue(atlas, out var existing))
            return existing;

        var submesh = new PhosTriangleSubmesh(mesh);
        mesh.Submeshes.Add(submesh);
        _atlasToSubmesh[atlas] = submesh;
        _regenAtlases.Add(atlas);
        return submesh;
    }

    private void BindAtlasMaterials()
    {
        // join decode can fire RegenerateMesh before OnStart with no slot or pool yet, so skip, no AttachComponent
        // mid-decode for fucks sake -xlinka
        if (_rendererSlot == null || _rendererSlot.IsDestroyed || _materialPool.Count == 0)
            return;

        for (int i = 0; i < _regenAtlases.Count; i++)
        {
            var material = AcquireMaterial(i);
            if (material == null || material.IsDestroyed)
                continue;

            var atlas = _regenAtlases[i];
            material.DirectTexture = atlas;
            // MSDF atlas, distance field in RGB with opaque alpha, needs the median branch or the coverage path fills
            // glyph quads solid
            // set per atlas since a fallback chain can mix MSDF and coverage atlases -xlinka
            material.UseMSDF.Value = atlas.IsMSDF;
            material.PixelRange.Value = atlas.MsdfPixelRange;
            ApplyLook(material);
            material.ForceUpdate();
        }
    }

    // reuses pool[i] so theres no alloc on the keystroke path, else attaches a new TextMaterial and a matching
    // Materials entry so pool[i] == Materials[i] holds -xlinka
    private TextMaterial AcquireMaterial(int index)
    {
        if (index < _materialPool.Count)
            return _materialPool[index];

        var material = _rendererSlot.AttachComponent<TextMaterial>();
        _materialPool.Add(material);
        _renderer.Materials.Add().Target = material;
        return material;
    }

    protected override void ClearMeshData()
    {
        // drop per-regen routing, keep the material pool for the next regen -xlinka
        _atlasToSubmesh.Clear();
        _regenAtlases.Clear();
    }

    public void SetText(string text)
    {
        Text.Value = text ?? string.Empty;
    }

    // glyph colour is baked into vertex colours, the child TextMaterial is a white passthrough
    // reading THAT gives white for every label, Color carries the real one -xlinka
    public bool TryGetPrimaryColor(out colorHDR color)
    {
        color = Color.Value;
        return true;
    }
}
