// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public class FontAsset : ImplementableAsset<IFontAssetHook>
{
    public bool IsValid => Hook?.IsValid ?? false;

    // atlas for all glyphs at the sizes currently resident -xlinka
    public TextureAsset? AtlasTexture => Hook?.AtlasTexture;

    // bumps whenever the atlas gains a glyph, text shaping caches against it -xlinka
    public int CacheGeneration => Hook?.CacheGeneration ?? 0;

    // a text whose glyphs all come from this font only has to look again when this moves -xlinka
    public int AtlasEpoch => Hook?.AtlasEpoch ?? 0;

    // shipped fonts and fonts the user points at on disk load from the file
    // fonts in the asset database are sealed there, so read the bytes through the db and hand them over in memory
    protected override async Task LoadSelf()
    {
        if (AssetURL == null)
        {
            FailLoad("FontAsset has no address");
            return;
        }

        if (AssetURL.IsFile)
        {
            Hook?.LoadFromFile(AssetURL.LocalPath, FontFaceVariant.IndexOf(this));
            Version++;
            return;
        }

        if (AssetURL.Scheme != "local")
        {
            FailLoad($"FontAsset cannot load a {AssetURL.Scheme} address");
            return;
        }

        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            FailLoad($"No font data gathered for {AssetURL}");
            return;
        }
        Hook?.LoadFromData(bytes, AssetURL.OriginalString);
        Version++;
    }

    public virtual bool TryGetGlyph(int codepoint, float size, out GlyphMetrics metrics, out Rect uvRect)
    {
        if (Hook != null && Hook.TryGetGlyph(codepoint, size, out metrics, out uvRect))
        {
            return true;
        }

        metrics = default;
        uvRect = default;
        return false;
    }

    public virtual void RequestGlyph(int codepoint, float size) => Hook?.RequestGlyph(codepoint, size);

    // drawn off the game's threads, see IFontAssetHook.RequestGlyphInBackground
    public virtual void RequestGlyphInBackground(int codepoint, float size) => Hook?.RequestGlyphInBackground(codepoint, size);

    public bool GlyphPending(int codepoint) => Hook?.GlyphPending(codepoint) ?? false;

    // see IFontAssetHook.TryGetCluster, the key then goes to TryGetGlyph and RequestGlyph like a codepoint
    public bool TryGetCluster(string cluster, out int key)
    {
        if (Hook != null)
            return Hook.TryGetCluster(cluster, out key);
        key = 0;
        return false;
    }

    public bool ClusterPending(string cluster) => Hook?.ClusterPending(cluster) ?? false;

    public void RequestCluster(string cluster) => Hook?.RequestCluster(cluster);

    public virtual float GetLineHeight(float size) => Hook?.GetLineHeight(size) ?? size;
    public virtual float GetAscent(float size) => Hook?.GetAscent(size) ?? size * 0.8f;
    public virtual float GetDescent(float size) => Hook?.GetDescent(size) ?? size * 0.2f;
    public virtual int PixelRange => Hook?.PixelRange ?? 4;

    public virtual float GetKerning(int leftCodepoint, int rightCodepoint, float size)
        => Hook?.GetKerning(leftCodepoint, rightCodepoint, size) ?? 0f;
}
