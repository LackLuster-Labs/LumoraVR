// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using MathRect = Lumora.Core.Math.Rect;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(FontAsset))]
public sealed class FontAssetHook : AssetHook, IFontAssetHook
{
    // THE ATLAS GROWS. -xlinka
    private const int MinAtlasSize = 512;
    private const int MaxAtlasSize = 2048;
    private const int Padding = 4;
    private int _atlasSize = MinAtlasSize;

    private int _rasterSize = 96;
    // distance-field span the MSDF was generated with, the fonts msdf_pixel_range, carried to the atlas + shader
    private int _msdfPixelRange = DistanceRange;

    // every font we draw is built to this. 16 texels of field, at 8 a pixel of far panel text spanned the whole field
    // and edges went to mush
    // 64 em keeps big heading corners square -xlinka
    private const int DistanceRange = 16;
    private const int DistanceEm = 64;
    private const float RegularWeight = 400f;
    // requested vs produced, the raw dynamic rasterizer can silently emit LA8 coverage, great, so confirm per glyph
    // _isMsdf gates the distance-field path -xlinka
    private bool _msdfIntended;
    private bool _msdfDetermined;
    private bool _isMsdf;

    private readonly Dictionary<int, GlyphEntry> _glyphs = new();
    private FontFile? _font;
    // kept so a missing glyph can name the font it's missing from -xlinka
    private string? _fontPath;
    // true only when WE made the FontFile with raw LoadDynamicFont. from ResourceLoader its a shared imported
    // resource, do NOT dispose it -xlinka
    private bool _ownsFont;
    private TextureAsset? _atlasTexture;
    private byte[]? _atlasPixels;
    private int _penX;
    private int _penY;
    private int _rowHeight;
    private int _cacheGeneration;
    private int _atlasEpoch;
    // where this fonts glyphs are kept across hooks and sessions in FontGlyphCache, null till a font loads
    private string? _glyphKey;

    // the machine's fonts stand behind every set once any font has loaded
    static FontAssetHook() => FontFallback.Source ??= SystemFontFallback.Instance;

    // A MACHINE FONT IS ONLY EVER DRAWN ON THE FALLBACK THREAD
    // the main thread never calls into it, coverage comes from its own tables, line sizes get read at load and theres
    // no kerning here. a requested glyph gets queued, drawn there, blitted here -xlinka
    private bool _machineFont;
    private System.Collections.BitArray? _coverage;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> _queued = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Drawing> _drawn = new();
    private readonly object _drawGate = new();

    public bool IsValid => _font != null;
    public TextureAsset? AtlasTexture => _atlasTexture;
    public int PixelRange => _msdfPixelRange;
    public int CacheGeneration => _cacheGeneration;
    public int AtlasEpoch => _atlasEpoch;

    // whether the font has the codepoint at all, without drawing it
    internal bool HasGlyph(int codepoint)
    {
        if (_coverage != null)
            return (uint)codepoint < (uint)_coverage.Length && _coverage[codepoint];
        return _font != null && GetGlyphIndex(codepoint, _rasterSize) != 0;
    }

    internal bool IsQueued(int codepoint) => _queued.ContainsKey(codepoint);

    public bool GlyphPending(int codepoint) => _queued.ContainsKey(codepoint);

    // GLYPHS DRAWN IN THE BACKGROUND FOR AN ORDINARY FONT
    // the same steps as RequestGlyph split in two: the font server's part on the glyph thread, the atlas part here on
    // the main thread once a frame in the same order, so a glyph comes out exactly as a drawn-now one would. a reload
    // moves _loadGen and drops whatever was drawn for the font before it -xlinka
    private enum RawKind { Missing, BlankChar, Blank, NoImage, Drawn }

    private sealed class Raw
    {
        public int Codepoint;
        public int Gen;
        public RawKind Kind;
        public Vector2 Offset;
        public float Advance;
        public float CharAdvance;
        public int Width;
        public int Height;
        public bool RegionRead;
        public byte[] Rgba = Array.Empty<byte>();
        public int RegionX;
        public int RegionY;
        public int RegionWidth;
        public int RegionHeight;
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<Raw> _raws = new();
    private int _loadGen;
    private int _landingQueued;
    private const int LandedPerFrame = 64;
    private static readonly System.Collections.Concurrent.ConcurrentQueue<FontAssetHook> Landing = new();
    private static int _pumpStarted;

    // kerning per codepoint pair at _rasterSize, the font server's answer kept so shaping doesn't wait on a glyph being
    // drawn on the glyph thread with the same font
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, float> _kerning = new();

    public void LoadFromFile(string path, int face = 0)
    {
        lock (_drawGate)
        {
            if (_ownsFont) _font?.Dispose();
            _font = null;
            _loadGen++;
        }
        _kerning.Clear();
        _fontPath = path;
        _ownsFont = false;
        _glyphKey = null;
        _glyphs.Clear();
        ForgetClusters();
        ResetAtlas();
        _machineFont = SystemFontFallback.IsFace(path);
        _coverage = null;

        // exports strip the RAW source of imported files and res:// is only a real disk path in the EDITOR, of course
        // load the IMPORTED FontFile via ResourceLoader, it carries MSDF settings. fonts outside ResourceRoot
        // raw-load -xlinka
        string? resPath = Lumora.Core.Engine.Current?.TryGetResourcePath(path);
        bool resExists = resPath != null && ResourceLoader.Exists(resPath);
        Lumora.Core.Logging.Logger.Debug($"FontAssetHook.LoadFromFile: root='{Lumora.Core.Engine.Current?.ResourceRoot}' path='{path}' " +
                 $"resPath='{resPath}' resExists={resExists} rawExists={System.IO.File.Exists(path)}");
        if (resExists)
        {
            _font = ResourceLoader.Load<FontFile>(resPath);
            if (_font != null)
            {
                _ownsFont = false; // shared imported resource, do not dispose it
                Lumora.Core.Logging.Logger.Debug($"FontAssetHook: loaded imported FontFile from '{resPath}'");
                RequireDistanceField();
                ConfigureMsdf();
                _glyphKey = FontGlyphCache.KeyFor(resPath!, _rasterSize, _msdfPixelRange, _msdfIntended);
                WarmKeptGlyphs(resPath!);
                return;
            }
            GD.PrintErr($"FontAssetHook: ResourceLoader.Load returned null for '{resPath}'");
        }

        _font = new FontFile();
        _ownsFont = true;
        var error = _font.LoadDynamicFont(path);
        if (error != Error.Ok)
        {
            error = _font.LoadBitmapFont(path);
        }

        if (error != Error.Ok)
        {
            _font.Dispose();
            _font = null;
            _ownsFont = false;
            GD.PrintErr($"FontAssetHook: Failed to load font '{path}' ({error})");
        }
        else
        {
            // AFTER the load, the loader resets font state ffs. LA8 fallback is safe, RequestGlyph downgrades _isMsdf -xlinka
            _font.MultichannelSignedDistanceField = true;
            _font.MsdfPixelRange = DistanceRange;
            _font.MsdfSize = DistanceEm;
            if (face > 0)
                _font.SetFaceIndex(0, face);
            // a variable font loads at its own default, hairline for some of the big east asian ones
            if (_machineFont && SfntTables.WeightRange(path, face) is { } weight && weight.Default != RegularWeight)
                _font.SetVariationCoordinates(0, new global::Godot.Collections.Dictionary
                {
                    [SfntTables.WeightAxis] = System.Math.Clamp(RegularWeight, weight.Min, weight.Max),
                });
        }

        ConfigureMsdf();
        if (_font != null)
            _glyphKey = FontGlyphCache.KeyFor(path, _rasterSize, _msdfPixelRange, _msdfIntended) + (face > 0 ? $"|face {face}" : string.Empty);
        if (_machineFont && _font != null)
        {
            _coverage = SfntTables.Coverage(path, face);
            EnsureLineMetrics();
            // its cached glyphs, hundreds of kanji from earlier sessions, get read here not on the first frame that needs them
            if (_glyphKey != null)
                FontGlyphCache.TryGet(_glyphKey, 0, out _);
        }
        WarmCommonGlyphs();
    }

    // a font from the asset database arrives as bytes, its file there is sealed so the renderer never gets a path
    // dynamic fonts only, TrueType OpenType WOFF. a bitmap font is a text file plus pictures with no single blob -xlinka
    public void LoadFromData(byte[] data, string name)
    {
        lock (_drawGate)
        {
            if (_ownsFont) _font?.Dispose();
            _font = null;
            _loadGen++;
        }
        _kerning.Clear();
        _fontPath = name;
        _ownsFont = false;
        _glyphKey = null;
        _glyphs.Clear();
        ForgetClusters();
        ResetAtlas();

        if (data == null || data.Length == 0)
        {
            GD.PrintErr($"FontAssetHook: no font data for '{name}'");
            return;
        }

        _font = new FontFile();
        _ownsFont = true;
        _font.Data = data;
        if (_font.GetFaceCount() <= 0)
        {
            _font.Dispose();
            _font = null;
            _ownsFont = false;
            GD.PrintErr($"FontAssetHook: '{name}' is not a font this renderer reads");
            return;
        }

        _font.MultichannelSignedDistanceField = true;
        _font.MsdfPixelRange = DistanceRange;
        _font.MsdfSize = DistanceEm;
        ConfigureMsdf();
        _glyphKey = FontGlyphCache.KeyFor(name, _rasterSize, _msdfPixelRange, _msdfIntended);
        WarmCommonGlyphs();
    }

    // A FONT THAT ARRIVES WITH A USER IS DRAWN BEFORE IT IS USED
    // first layout otherwise builds distance fields on the main thread at a few ms a glyph, so warm on the loading
    // thread
    // only a font this hook loaded from its file, a shared imported font is in use elsewhere -xlinka
    private void WarmCommonGlyphs()
    {
        if (_font == null || !_ownsFont || SystemFontFallback.IsFace(_fontPath))
            return;
        var sizeKey = new Vector2I(_rasterSize, 0);
        for (int codepoint = 0x21; codepoint <= 0x7E; codepoint++)
        {
            if (_glyphKey != null && FontGlyphCache.TryGet(_glyphKey, codepoint, out _))
                continue;
            int glyphIndex = GetGlyphIndex(codepoint, _rasterSize);
            if (glyphIndex != 0)
                _font.RenderGlyph(0, sizeKey, glyphIndex);
        }
    }

    // the editor writes a fresh .import with distance field off, classic, forced here on a copy of the shared
    // resource -xlinka
    private void RequireDistanceField()
    {
        if (_font == null || HasDistanceField(_font))
            return;
        if (_font.Duplicate() is not FontFile copy)
            return;
        ForceDistanceField(copy);
        _font = copy;
        _ownsFont = true;
    }

    private static bool HasDistanceField(FontFile font) => font.MultichannelSignedDistanceField && font.MsdfPixelRange >= DistanceRange;

    private static void ForceDistanceField(FontFile font)
    {
        font.MultichannelSignedDistanceField = true;
        font.MsdfPixelRange = DistanceRange;
        font.MsdfSize = DistanceEm;
    }

    // A BUNDLED FONT'S COMMON GLYPHS ARE KEPT BEFORE A PANEL NEEDS THEM
    // a fresh install or a new build keeps none, and the first panel to measure its text drew every letter on the main
    // thread, about 70 ms the frame the first-run question opens. the glyph thread draws them while it has nothing
    // else, on its own load of the font so the main thread never waits on the shared one, and keeps each exactly as a
    // landed glyph is kept. once per font -xlinka
    private const int FirstCommon = 0x20;
    private const int LastCommon = 0x7E;
    private static readonly HashSet<string> Warming = new();

    private void WarmKeptGlyphs(string path)
    {
        if (_glyphKey is not { } key)
            return;
        lock (Warming)
        {
            if (!Warming.Add(key))
                return;
        }
        var warm = new KeptWarm(path, key, _rasterSize);
        for (int codepoint = FirstCommon; codepoint <= LastCommon; codepoint++)
            FallbackRasterizer.Warm(warm, codepoint);
    }

    internal sealed class KeptWarm
    {
        private readonly string _path;
        private readonly string _key;
        private readonly int _rasterSize;
        private int _left = LastCommon - FirstCommon + 1;
        private FontFile? _font;
        private bool _loaded;

        internal KeptWarm(string path, string key, int rasterSize)
        {
            _path = path;
            _key = key;
            _rasterSize = rasterSize;
        }

        // glyph thread only. the font is loaded the first time a glyph isn't kept yet and let go after the last
        internal void Draw(int codepoint)
        {
            try
            {
                if (FontGlyphCache.TryGet(_key, codepoint, out _))
                    return;
                if (!_loaded)
                {
                    _loaded = true;
                    _font = ResourceLoader.Load<FontFile>(_path, cacheMode: ResourceLoader.CacheMode.Ignore);
                    if (_font != null && !HasDistanceField(_font))
                        ForceDistanceField(_font);
                }
                if (_font != null && KeptFrom(DrawRaw(_font, _rasterSize, codepoint), _font, _rasterSize) is { } glyph)
                    FontGlyphCache.Put(_key, codepoint, glyph);
            }
            finally
            {
                if (--_left == 0)
                {
                    _font?.Dispose();
                    _font = null;
                }
            }
        }
    }

    private void ConfigureMsdf()
    {
        _atlasEpoch++;
        _msdfDetermined = false;
        _isMsdf = false;
        if (_font == null)
        {
            _msdfIntended = false;
            _rasterSize = 96;
            return;
        }

        _msdfIntended = _font.MultichannelSignedDistanceField;
        _msdfPixelRange = _font.MsdfPixelRange > 0 ? _font.MsdfPixelRange : DistanceRange;
        int msdfSize = _font.MsdfSize > 0 ? _font.MsdfSize : DistanceEm;
        // MSDF is resolution-independent so raster at its native msdf_size, coverage needs a bigger base to
        // downsample from -xlinka
        _rasterSize = _msdfIntended ? msdfSize : 96;
    }

    // check if the font really made a distance field, varying RGB, or coverage, flat white RGB with detail in alpha
    // the raw dynamic rasterizer can silently ignore the MSDF request, brilliant, so never run distance
    // reconstruction on coverage. once, on the first real glyph -xlinka
    private void DetermineMsdf(byte[] rgba, int width, int height)
    {
        _msdfDetermined = true;
        _isMsdf = _msdfIntended && HasVaryingRgb(rgba, width, height);

        if (_atlasTexture != null)
        {
            _atlasTexture.IsMSDF = _isMsdf;
            _atlasTexture.MsdfPixelRange = _msdfPixelRange;
        }

        Lumora.Core.Logging.Logger.Debug($"FontAssetHook: MSDF intended={_msdfIntended} produced={_isMsdf} rasterSize={_rasterSize} pixelRange={_msdfPixelRange}");
    }

    private static bool HasVaryingRgb(byte[] rgba, int w, int h)
    {
        // coverage glyphs are flat white RGB with the shape in alpha, an MSDF has per-channel distances, so any pixel
        // with differing channels or below full is a real distance field -xlinka
        int stepY = Math.Max(1, h / 8);
        int stepX = Math.Max(1, w / 8);
        for (int j = 0; j < h; j += stepY)
        {
            for (int i = 0; i < w; i += stepX)
            {
                int p = (j * w + i) * 4;
                byte r = rgba[p], g = rgba[p + 1], b = rgba[p + 2];
                if (r != g || g != b || r < 253)
                    return true;
            }
        }
        return false;
    }

    public bool TryGetGlyph(int codepoint, float displaySize, out GlyphMetrics metrics, out MathRect uvRect)
    {
        if (_glyphs.TryGetValue(codepoint, out var entry))
        {
            if (entry.Missing)
            {
                metrics = default;
                uvRect = default;
                return false;
            }

            // cached metrics are at _rasterSize, scale to the requested display size -xlinka
            float scale = displaySize / _rasterSize;
            metrics = new GlyphMetrics
            {
                Advance = entry.Metrics.Advance * scale,
                Offset = entry.Metrics.Offset * scale,
                Size = entry.Metrics.Size * scale,
            };
            uvRect = entry.UVRect;
            return true;
        }

        metrics = default;
        uvRect = default;
        return false;
    }

    public void RequestGlyph(int codepoint, float displaySize)
    {
        if (_font == null)
        {
            return;
        }

        if (_glyphs.ContainsKey(codepoint))
        {
            return;
        }

        EnsureAtlas();

        if (_glyphKey != null && FontGlyphCache.TryGet(_glyphKey, codepoint, out var kept))
        {
            PlaceKeptGlyph(codepoint, kept);
            return;
        }

        if (_machineFont)
        {
            if (_queued.TryAdd(codepoint, 0))
                FallbackRasterizer.Queue(this, codepoint);
            return;
        }

        int glyphIndex = GetGlyphIndex(codepoint, _rasterSize);
        if (glyphIndex == 0 && codepoint != '?')
        {
            // text falls back to '?' for these and without this line a missing symbol is bloody untraceable. the
            // _glyphs cache makes it once per codepoint per font -xlinka
            Lumora.Core.Logging.Logger.Debug($"FontAssetHook: no glyph for U+{codepoint:X4} in '{_fontPath}'");
            StoreMissingGlyph(codepoint);
            Keep(codepoint, new FontGlyphCache.Glyph { Kind = FontGlyphCache.Missing });
            return;
        }

        if (glyphIndex == 0)
        {
            StoreBlankGlyph(codepoint);
            Keep(codepoint, new FontGlyphCache.Glyph { Kind = FontGlyphCache.Blank, Advance = _glyphs[codepoint].Metrics.Advance });
            return;
        }

        var sizeKey = new Vector2I(_rasterSize, 0);
        _font.RenderGlyph(0, sizeKey, glyphIndex);

        var glyphOffset = _font.GetGlyphOffset(0, sizeKey, glyphIndex);
        var advance = _font.GetGlyphAdvance(0, _rasterSize, glyphIndex);
        var sourceRect = _font.GetGlyphUVRect(0, sizeKey, glyphIndex);
        int textureIndex = _font.GetGlyphTextureIdx(0, sizeKey, glyphIndex);

        int width = Math.Max(0, (int)Math.Ceiling(sourceRect.Size.X));
        int height = Math.Max(0, (int)Math.Ceiling(sourceRect.Size.Y));
        if (width == 0 || height == 0)
        {
            StoreBlankGlyph(codepoint, advance.X);
            Keep(codepoint, new FontGlyphCache.Glyph { Kind = FontGlyphCache.Blank, Advance = _glyphs[codepoint].Metrics.Advance });
            return;
        }

        if (!Reserve(width, height, out int dstX, out int dstY))
        {
            StoreBlankGlyph(codepoint, advance.X);
            return;
        }

        var sourceImage = _font.GetTextureImage(0, sizeKey, textureIndex);
        if (sourceImage == null)
        {
            StoreBlankGlyph(codepoint, advance.X);
            return;
        }

        if (ReadGlyphRegion(sourceImage, sourceRect, width, height, out var rgba, out int regionX, out int regionY, out int regionWidth, out int regionHeight))
        {
            BlitGlyph(rgba, regionWidth, regionHeight, dstX + regionX, dstY + regionY);
            Keep(codepoint, new FontGlyphCache.Glyph
            {
                Kind = FontGlyphCache.Drawn,
                Advance = advance.X,
                OffsetX = glyphOffset.X,
                OffsetY = glyphOffset.Y,
                Width = width,
                Height = height,
                RegionX = regionX,
                RegionY = regionY,
                RegionWidth = regionWidth,
                RegionHeight = regionHeight,
                Pixels = rgba,
            });
        }
        ScheduleUpload();
        StoreDrawnGlyph(codepoint, advance.X, glyphOffset.X, glyphOffset.Y, width, height, dstX, dstY);
    }

    // a glyph this font has or had kept lands now, anything else is drawn on the glyph thread. the font server isn't
    // touched here, a glyph it lacks is found out there too
    public void RequestGlyphInBackground(int codepoint, float displaySize)
    {
        if (_font == null || _glyphs.ContainsKey(codepoint))
            return;
        if (_machineFont)
        {
            RequestGlyph(codepoint, displaySize);
            return;
        }
        EnsureAtlas();
        if (_glyphKey != null && FontGlyphCache.TryGet(_glyphKey, codepoint, out var kept))
        {
            PlaceKeptGlyph(codepoint, kept);
            return;
        }
        if (_queued.TryAdd(codepoint, 0))
            FallbackRasterizer.Queue(this, codepoint);
    }

    // glyph thread, RequestGlyph's font server calls for one queued glyph
    private Raw DrawRaw(int codepoint)
    {
        int gen = _loadGen;
        var raw = DrawRaw(_font, _rasterSize, codepoint);
        raw.Gen = gen;
        return raw;
    }

    private static Raw DrawRaw(FontFile? font, int rasterSize, int codepoint)
    {
        var raw = new Raw { Codepoint = codepoint };
        int glyphIndex = font == null ? 0 : GlyphOf(font, rasterSize, codepoint);
        if (font == null || glyphIndex == 0)
        {
            raw.Kind = codepoint != '?' || font == null ? RawKind.Missing : RawKind.BlankChar;
            if (font != null)
                raw.CharAdvance = CharWidth(font, codepoint, rasterSize);
            return raw;
        }
        var sizeKey = new Vector2I(rasterSize, 0);
        font.RenderGlyph(0, sizeKey, glyphIndex);
        raw.Offset = font.GetGlyphOffset(0, sizeKey, glyphIndex);
        raw.Advance = font.GetGlyphAdvance(0, rasterSize, glyphIndex).X;
        if (raw.Advance <= 0f)
            raw.CharAdvance = CharWidth(font, codepoint, rasterSize);
        var sourceRect = font.GetGlyphUVRect(0, sizeKey, glyphIndex);
        int textureIndex = font.GetGlyphTextureIdx(0, sizeKey, glyphIndex);
        raw.Width = Math.Max(0, (int)Math.Ceiling(sourceRect.Size.X));
        raw.Height = Math.Max(0, (int)Math.Ceiling(sourceRect.Size.Y));
        if (raw.Width == 0 || raw.Height == 0)
        {
            raw.Kind = RawKind.Blank;
            return raw;
        }
        var sourceImage = font.GetTextureImage(0, sizeKey, textureIndex);
        if (sourceImage == null)
        {
            raw.Kind = RawKind.NoImage;
            return raw;
        }
        raw.Kind = RawKind.Drawn;
        raw.RegionRead = ReadGlyphRegion(sourceImage, sourceRect, raw.Width, raw.Height, out raw.Rgba, out raw.RegionX, out raw.RegionY,
            out raw.RegionWidth, out raw.RegionHeight);
        return raw;
    }

    // a blank's advance as StoreBlankGlyph would work it out, read on the glyph thread so landing never calls the font
    private static float BlankAdvance(Raw raw) => raw.Advance > 0f ? raw.Advance : raw.CharAdvance;

    // the glyph LandRaws keeps for a raw, null where it keeps none. a blank's advance worked out as StoreBlankGlyph does
    private static FontGlyphCache.Glyph? KeptFrom(Raw raw, FontFile font, int rasterSize)
    {
        switch (raw.Kind)
        {
            case RawKind.Missing:
                return new FontGlyphCache.Glyph { Kind = FontGlyphCache.Missing };
            case RawKind.BlankChar:
            case RawKind.Blank:
                float advance = BlankAdvance(raw);
                if (advance <= 0f)
                    advance = CharWidth(font, raw.Codepoint, rasterSize);
                if (advance <= 0f)
                    advance = rasterSize * 0.5f;
                return new FontGlyphCache.Glyph { Kind = FontGlyphCache.Blank, Advance = advance };
            case RawKind.Drawn when raw.RegionRead:
                return new FontGlyphCache.Glyph
                {
                    Kind = FontGlyphCache.Drawn,
                    Advance = raw.Advance,
                    OffsetX = raw.Offset.X,
                    OffsetY = raw.Offset.Y,
                    Width = raw.Width,
                    Height = raw.Height,
                    RegionX = raw.RegionX,
                    RegionY = raw.RegionY,
                    RegionWidth = raw.RegionWidth,
                    RegionHeight = raw.RegionHeight,
                    Pixels = raw.Rgba,
                };
            default:
                return null;
        }
    }

    // main thread, RequestGlyph's atlas steps for each landed glyph in its order
    private void LandRaws(int most)
    {
        LandClusters();
        for (int i = 0; i < most && _raws.TryDequeue(out var raw); i++)
        {
            int codepoint = raw.Codepoint;
            _queued.TryRemove(codepoint, out _);
            if (raw.Gen != _loadGen || _font == null || _glyphs.ContainsKey(codepoint))
                continue;
            EnsureAtlas();
            switch (raw.Kind)
            {
                case RawKind.Missing:
                    Lumora.Core.Logging.Logger.Debug($"FontAssetHook: no glyph for U+{codepoint:X4} in '{_fontPath}'");
                    StoreMissingGlyph(codepoint);
                    Keep(codepoint, new FontGlyphCache.Glyph { Kind = FontGlyphCache.Missing });
                    break;
                case RawKind.BlankChar:
                case RawKind.Blank:
                    StoreBlankGlyph(codepoint, BlankAdvance(raw));
                    Keep(codepoint, new FontGlyphCache.Glyph { Kind = FontGlyphCache.Blank, Advance = _glyphs[codepoint].Metrics.Advance });
                    break;
                case RawKind.NoImage:
                    // drawn-now reserves its room before it finds no picture, the room stays taken the same way
                    Reserve(raw.Width, raw.Height, out _, out _);
                    StoreBlankGlyph(codepoint, BlankAdvance(raw));
                    break;
                default:
                    if (!Reserve(raw.Width, raw.Height, out int dstX, out int dstY))
                    {
                        StoreBlankGlyph(codepoint, BlankAdvance(raw));
                        break;
                    }
                    if (raw.RegionRead)
                    {
                        BlitGlyph(raw.Rgba, raw.RegionWidth, raw.RegionHeight, dstX + raw.RegionX, dstY + raw.RegionY);
                        Keep(codepoint, new FontGlyphCache.Glyph
                        {
                            Kind = FontGlyphCache.Drawn,
                            Advance = raw.Advance,
                            OffsetX = raw.Offset.X,
                            OffsetY = raw.Offset.Y,
                            Width = raw.Width,
                            Height = raw.Height,
                            RegionX = raw.RegionX,
                            RegionY = raw.RegionY,
                            RegionWidth = raw.RegionWidth,
                            RegionHeight = raw.RegionHeight,
                            Pixels = raw.Rgba,
                        });
                    }
                    ScheduleUpload();
                    StoreDrawnGlyph(codepoint, raw.Advance, raw.Offset.X, raw.Offset.Y, raw.Width, raw.Height, dstX, dstY);
                    break;
            }
        }
    }

    // glyph thread: a hook with glyphs waiting goes in the landing line once, the main thread empties it each frame
    private void NoteLanding()
    {
        if (System.Threading.Interlocked.Exchange(ref _landingQueued, 1) == 0)
            Landing.Enqueue(this);
        if (System.Threading.Interlocked.Exchange(ref _pumpStarted, 1) == 0)
            Callable.From(StartLanding).CallDeferred();
    }

    private static void StartLanding()
    {
        if (global::Godot.Engine.GetMainLoop() is SceneTree tree)
            tree.ProcessFrame += LandAll;
        else
            System.Threading.Volatile.Write(ref _pumpStarted, 0);
    }

    private static void LandAll()
    {
        int hooks = Landing.Count;
        for (int i = 0; i < hooks && Landing.TryDequeue(out var hook); i++)
        {
            System.Threading.Volatile.Write(ref hook._landingQueued, 0);
            hook.LandRaws(LandedPerFrame);
            if (!hook._raws.IsEmpty)
                hook.NoteLanding();
        }
    }

    private void Keep(int codepoint, FontGlyphCache.Glyph glyph)
    {
        if (_glyphKey != null)
            FontGlyphCache.Put(_glyphKey, codepoint, glyph);
    }

    // fallback thread, the font servers part of one queued glyph handed back in the glyph caches own format
    internal void RenderQueued(int codepoint)
    {
        if (!_machineFont)
        {
            Raw raw;
            try
            {
                lock (_drawGate)
                    raw = DrawRaw(codepoint);
            }
            catch (Exception)
            {
                raw = new Raw { Codepoint = codepoint, Gen = _loadGen, Kind = RawKind.Missing };
            }
            _raws.Enqueue(raw);
            NoteLanding();
            return;
        }
        FontGlyphCache.Glyph glyph;
        try
        {
            lock (_drawGate)
                glyph = DrawOffThread(codepoint);
        }
        catch (Exception)
        {
            glyph = new FontGlyphCache.Glyph { Kind = FontGlyphCache.Missing };
        }
        _drawn.Enqueue(new Drawing(codepoint, glyph));
    }

    private FontGlyphCache.Glyph DrawOffThread(int codepoint)
    {
        var font = _font;
        int glyphIndex = font == null ? 0 : GlyphOf(font, _rasterSize, codepoint);
        if (font == null || glyphIndex == 0)
            return new FontGlyphCache.Glyph { Kind = FontGlyphCache.Missing };

        var sizeKey = new Vector2I(_rasterSize, 0);
        font.RenderGlyph(0, sizeKey, glyphIndex);
        var offset = font.GetGlyphOffset(0, sizeKey, glyphIndex);
        float advance = font.GetGlyphAdvance(0, _rasterSize, glyphIndex).X;
        if (advance <= 0f)
            advance = CharWidth(font, codepoint, _rasterSize);
        if (advance <= 0f)
            advance = _rasterSize * 0.5f;
        var sourceRect = font.GetGlyphUVRect(0, sizeKey, glyphIndex);
        int width = Math.Max(0, (int)Math.Ceiling(sourceRect.Size.X));
        int height = Math.Max(0, (int)Math.Ceiling(sourceRect.Size.Y));
        var blank = new FontGlyphCache.Glyph { Kind = FontGlyphCache.Blank, Advance = advance };
        if (width == 0 || height == 0)
            return blank;
        var sourceImage = font.GetTextureImage(0, sizeKey, font.GetGlyphTextureIdx(0, sizeKey, glyphIndex));
        if (sourceImage == null
            || !ReadGlyphRegion(sourceImage, sourceRect, width, height, out var rgba, out int regionX, out int regionY, out int regionWidth, out int regionHeight))
            return blank;
        return new FontGlyphCache.Glyph
        {
            Kind = FontGlyphCache.Drawn,
            Advance = advance,
            OffsetX = offset.X,
            OffsetY = offset.Y,
            Width = width,
            Height = height,
            RegionX = regionX,
            RegionY = regionY,
            RegionWidth = regionWidth,
            RegionHeight = regionHeight,
            Pixels = rgba,
        };
    }

    // main thread once a frame, whatever the fallback thread finished goes into the atlas
    internal void ApplyDrawn(int most)
    {
        LandClusters();
        for (int i = 0; i < most && _drawn.TryDequeue(out var drawing); i++)
        {
            _queued.TryRemove(drawing.Codepoint, out _);
            if (_font == null || _glyphs.ContainsKey(drawing.Codepoint))
                continue;
            if (drawing.Glyph.Kind == FontGlyphCache.Missing)
                Lumora.Core.Logging.Logger.Debug($"FontAssetHook: no glyph for U+{drawing.Codepoint:X4} in '{_fontPath}'");
            EnsureAtlas();
            Keep(drawing.Codepoint, drawing.Glyph);
            PlaceKeptGlyph(drawing.Codepoint, drawing.Glyph);
        }
    }

    private readonly record struct Drawing(int Codepoint, FontGlyphCache.Glyph Glyph);

    // a glyph this font made before, this session or an earlier one, placed from its kept pixels
    private void PlaceKeptGlyph(int codepoint, FontGlyphCache.Glyph kept)
    {
        if (kept.Kind == FontGlyphCache.Missing)
        {
            StoreMissingGlyph(codepoint);
            return;
        }
        if (kept.Kind == FontGlyphCache.Blank || kept.Pixels == null
            || !Reserve(kept.Width, kept.Height, out int dstX, out int dstY))
        {
            StoreBlankGlyph(codepoint, kept.Advance);
            return;
        }
        BlitGlyph(kept.Pixels, kept.RegionWidth, kept.RegionHeight, dstX + kept.RegionX, dstY + kept.RegionY);
        ScheduleUpload();
        StoreDrawnGlyph(codepoint, kept.Advance, kept.OffsetX, kept.OffsetY, kept.Width, kept.Height, dstX, dstY);
    }

    private void StoreDrawnGlyph(int codepoint, float advance, float offsetX, float offsetY, int width, int height, int dstX, int dstY)
    {
        // metrics are in _rasterSize coords, TryGetGlyph scales on read. quad size matches the atlas region so
        // UV-to-quad is 1:1 -xlinka
        var metrics = new GlyphMetrics
        {
            Advance = advance,
            Offset = new float2(offsetX, -offsetY - height),
            Size = new float2(width, height)
        };

        var uv = new MathRect(
            dstX / (float)_atlasSize,
            dstY / (float)_atlasSize,
            width / (float)_atlasSize,
            height / (float)_atlasSize
        );

        Store(codepoint, new GlyphEntry(metrics, uv, Missing: false));
    }

    // a glyph the atlas already drew coming back different moves the epoch, a new one doesn't -xlinka
    private void Store(int codepoint, GlyphEntry entry)
    {
        if (_glyphs.TryGetValue(codepoint, out var was) && !was.Missing)
            _atlasEpoch++;
        _glyphs[codepoint] = entry;
        _cacheGeneration++;
    }

    private float _rawHeight = float.NaN, _rawAscent = float.NaN, _rawDescent = float.NaN;
    private FontFile? _metricsFont;
    private int _metricsSize;

    private void EnsureLineMetrics()
    {
        if (ReferenceEquals(_metricsFont, _font) && _metricsSize == _rasterSize && !float.IsNaN(_rawHeight))
            return;
        _metricsFont = _font;
        _metricsSize = _rasterSize;
        _rawHeight = _font!.GetHeight(_rasterSize);
        _rawAscent = _font.GetAscent(_rasterSize);
        _rawDescent = _font.GetDescent(_rasterSize);
    }

    public float GetLineHeight(float displaySize)
    {
        if (_font == null) return displaySize;
        EnsureLineMetrics();
        return _rawHeight * displaySize / _rasterSize;
    }

    public float GetAscent(float displaySize)
    {
        if (_font == null) return displaySize * 0.8f;
        EnsureLineMetrics();
        return _rawAscent * displaySize / _rasterSize;
    }

    public float GetDescent(float displaySize)
    {
        if (_font == null) return displaySize * 0.2f;
        EnsureLineMetrics();
        return _rawDescent * displaySize / _rasterSize;
    }

    public float GetKerning(int leftCodepoint, int rightCodepoint, float displaySize)
    {
        if (_font == null || _machineFont)
        {
            return 0f;
        }

        long pair = ((long)leftCodepoint << 32) | (uint)rightCodepoint;
        if (!_kerning.TryGetValue(pair, out float kern))
        {
            int left = GetGlyphIndex(leftCodepoint, _rasterSize);
            int right = GetGlyphIndex(rightCodepoint, _rasterSize);
            // kerning is queried at _rasterSize and scaled like metrics but comes back in 26.6 fixed point, 64ths of a
            // pixel, not pixels like the advances, typical
            // monospace fonts have no kern table, only proportional faces show it -xlinka
            kern = left == 0 || right == 0 ? 0f : _font.GetKerning(0, _rasterSize, new Vector2I(left, right)).X / 64f;
            _kerning[pair] = kern;
        }
        return kern * displaySize / _rasterSize;
    }

    public override void Unload()
    {
        lock (_drawGate)
        {
            if (_ownsFont) _font?.Dispose();
            _font = null;
            _loadGen++;
        }
        _queued.Clear();
        _kerning.Clear();
        ForgetClusters();
        _ownsFont = false;
        _atlasTexture?.Unload();
        _atlasTexture = null;
        _atlasPixels = null;
        _glyphs.Clear();
        _atlasEpoch++;
    }

    private int GetGlyphIndex(int codepoint, int pixelSize)
    {
        if (_font == null)
        {
            return 0;
        }

        return GlyphOf(_font, pixelSize, codepoint);
    }

    // a cluster key carries the glyph id as -1 - id, see TryGetCluster
    private static int GlyphOf(FontFile font, int pixelSize, int key) => key < 0 ? -1 - key : font.GetGlyphIndex(pixelSize, key, 0);

    private static float CharWidth(FontFile font, int key, int pixelSize) => key < 0 ? 0f : font.GetCharSize(key, pixelSize).X;

    private void StoreBlankGlyph(int codepoint, float advance = 0f)
    {
        if (_font != null && advance <= 0f)
        {
            advance = CharWidth(_font, codepoint, _rasterSize);
        }

        if (advance <= 0f)
        {
            advance = _rasterSize * 0.5f;
        }

        Store(codepoint, new GlyphEntry(
            new GlyphMetrics { Advance = advance, Offset = float2.Zero, Size = float2.Zero },
            MathRect.Zero,
            Missing: false
        ));
    }

    private void StoreMissingGlyph(int codepoint)
    {
        Store(codepoint, new GlyphEntry(default, MathRect.Zero, Missing: true));
    }

    private void EnsureAtlas()
    {
        if (_atlasTexture != null && _atlasPixels != null)
        {
            return;
        }

        _atlasTexture = new TextureAsset();
        _atlasTexture.InitializeDynamic();
        ResetAtlas();
    }

    private void ResetAtlas()
    {
        _atlasSize = MinAtlasSize;
        _atlasPixels = new byte[_atlasSize * _atlasSize * 4];
        _penX = Padding;
        _penY = Padding;
        _rowHeight = 0;
        _cacheGeneration++;
        _atlasEpoch++;
        UploadAtlas();
    }

    private bool Reserve(int width, int height, out int x, out int y)
    {
        if (_penX + width + Padding > _atlasSize)
        {
            _penX = Padding;
            _penY += _rowHeight + Padding;
            _rowHeight = 0;
        }

        while (_penY + height + Padding > _atlasSize || width + 2 * Padding > _atlasSize)
        {
            if (_atlasSize >= MaxAtlasSize)
            {
                x = 0;
                y = 0;
                return false;
            }
            Grow();
        }

        x = _penX;
        y = _penY;
        _penX += width + Padding;
        _rowHeight = Math.Max(_rowHeight, height);
        return true;
    }

    // doubles the atlas. the pens current shelf gets longer and the space right of the rows above goes unused, at
    // most the old atlas size wasted
    private void Grow()
    {
        if (_atlasPixels == null)
            return;
        int old = _atlasSize;
        int size = old * 2;
        var pixels = new byte[size * size * 4];
        for (int row = 0; row < old; row++)
            Buffer.BlockCopy(_atlasPixels, row * old * 4, pixels, row * size * 4, old * 4);
        _atlasPixels = pixels;
        _atlasSize = size;

        float scale = old / (float)size;
        var codepoints = new List<int>(_glyphs.Keys);
        foreach (int codepoint in codepoints)
        {
            var entry = _glyphs[codepoint];
            var uv = entry.UVRect;
            _glyphs[codepoint] = entry with { UVRect = new MathRect(uv.x * scale, uv.y * scale, uv.width * scale, uv.height * scale) };
        }
        _cacheGeneration++;
        _atlasEpoch++;
        ScheduleUpload();
        Lumora.Core.Logging.Logger.Debug($"FontAssetHook: atlas for '{_fontPath}' grew to {size} ({_glyphs.Count} glyphs)");
    }

    // the fonts image is shared with the font server so only convert the rectangles copy, never the image itself
    private static bool ReadGlyphRegion(Image source, Rect2 sourceRect, int width, int height, out byte[] rgba,
        out int regionX, out int regionY, out int regionWidth, out int regionHeight)
    {
        rgba = Array.Empty<byte>();
        int srcX = (int)Math.Floor(sourceRect.Position.X);
        int srcY = (int)Math.Floor(sourceRect.Position.Y);
        int x0 = Math.Max(0, srcX);
        int y0 = Math.Max(0, srcY);
        int x1 = Math.Min(source.GetWidth(), srcX + width);
        int y1 = Math.Min(source.GetHeight(), srcY + height);
        regionX = x0 - srcX;
        regionY = y0 - srcY;
        regionWidth = x1 - x0;
        regionHeight = y1 - y0;
        if (x1 <= x0 || y1 <= y0)
            return false;

        using (var region = source.GetRegion(new Rect2I(x0, y0, regionWidth, regionHeight)))
        {
            if (region.GetFormat() != Image.Format.Rgba8)
                region.Convert(Image.Format.Rgba8);
            rgba = region.GetData();
        }
        return rgba.Length >= regionWidth * regionHeight * 4;
    }

    private void BlitGlyph(byte[] rgba, int w, int h, int atlasX, int atlasY)
    {
        if (_atlasPixels == null)
        {
            return;
        }

        if (!_msdfDetermined)
        {
            DetermineMsdf(rgba, w, h);
        }

        for (int y = 0; y < h; y++)
        {
            int src = y * w * 4;
            int dst = ((atlasY + y) * _atlasSize + atlasX) * 4;
            for (int x = 0; x < w; x++, src += 4, dst += 4)
            {
                if (_isMsdf)
                {
                    // keep the 3-channel distance field in RGB, the shader rebuilds the glyph from their median
                    // alpha carries no shape so leave it opaque -xlinka
                    _atlasPixels[dst + 0] = rgba[src + 0];
                    _atlasPixels[dst + 1] = rgba[src + 1];
                    _atlasPixels[dst + 2] = rgba[src + 2];
                    _atlasPixels[dst + 3] = 255;
                }
                else
                {
                    // coverage path, the rasterizer outputs LA8, flat white RGB with coverage in alpha. that goes in
                    // our atlas alpha and the shader does fwidth AA on it -xlinka
                    _atlasPixels[dst + 0] = 255;
                    _atlasPixels[dst + 1] = 255;
                    _atlasPixels[dst + 2] = 255;
                    _atlasPixels[dst + 3] = rgba[src + 3];
                }
            }
        }
    }

    private bool _uploadPending;

    private void ScheduleUpload()
    {
        if (_uploadPending)
            return;
        _uploadPending = true;
        Callable.From(FlushAtlasUpload).CallDeferred();
    }

    private void FlushAtlasUpload()
    {
        _uploadPending = false;
        UploadAtlas();
    }

    private void UploadAtlas()
    {
        if (_atlasTexture != null && _atlasPixels != null)
        {
            _atlasTexture.SetImageData(_atlasPixels, _atlasSize, _atlasSize, true);
        }
    }

    private readonly record struct GlyphEntry(GlyphMetrics Metrics, MathRect UVRect, bool Missing);

    // EMOJI CLUSTERS
    // shaped by the font server on the glyph thread like a machine font's glyphs, the answer lands on the main thread.
    // 0 = this font doesn't make one glyph of it. the glyph itself then goes through the usual glyph steps under its
    // key, -1 - glyph id -xlinka
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _clusters = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _shaping = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Cluster, int Glyph, int Gen)> _shaped = new();

    public bool TryGetCluster(string cluster, out int key)
    {
        if (_clusters.TryGetValue(cluster, out int glyph) && glyph > 0)
        {
            key = -1 - glyph;
            return true;
        }
        key = 0;
        return false;
    }

    public bool ClusterPending(string cluster) => _shaping.ContainsKey(cluster);

    public void RequestCluster(string cluster)
    {
        if (_font == null || _clusters.ContainsKey(cluster) || !_shaping.TryAdd(cluster, 0))
            return;
        FallbackRasterizer.QueueCluster(this, cluster);
    }

    // glyph thread
    internal void ShapeQueued(string cluster)
    {
        int gen = _loadGen;
        int glyph;
        try
        {
            lock (_drawGate)
                glyph = ShapeCluster(_font, _rasterSize, cluster);
        }
        catch (Exception)
        {
            glyph = 0;
        }
        _shaped.Enqueue((cluster, glyph, gen));
        if (!_machineFont)
            NoteLanding();
    }

    // one glyph only when the whole cluster shapes into a single glyph of this font with width. joiners and
    // variation selectors come out zero wide and don't count, a missing glyph or a second one with width fails it
    private static int ShapeCluster(FontFile? font, int size, string cluster)
    {
        if (font == null)
            return 0;
        var server = TextServerManager.GetPrimaryInterface();
        if (server == null || !server.HasFeature(TextServer.Feature.Shaping))
            return 0;
        var shaped = server.CreateShapedText();
        try
        {
            if (!server.ShapedTextAddString(shaped, cluster, font.GetRids(), size) || !server.ShapedTextShape(shaped))
                return 0;
            int found = 0;
            foreach (var entry in server.ShapedTextGetGlyphs(shaped))
            {
                if (entry["advance"].AsSingle() <= 0f)
                    continue;
                int index = entry["index"].AsInt32();
                if (index == 0 || found != 0)
                    return 0;
                found = index;
            }
            return found;
        }
        finally
        {
            server.FreeRid(shaped);
        }
    }

    // main thread, a landed answer bumps the generation so the texts waiting on it look again
    private void LandClusters()
    {
        while (_shaped.TryDequeue(out var done))
        {
            _shaping.TryRemove(done.Cluster, out _);
            if (done.Gen != _loadGen || _font == null)
                continue;
            _clusters[done.Cluster] = done.Glyph;
            _cacheGeneration++;
        }
    }

    private void ForgetClusters()
    {
        _clusters.Clear();
        _shaping.Clear();
    }
}
