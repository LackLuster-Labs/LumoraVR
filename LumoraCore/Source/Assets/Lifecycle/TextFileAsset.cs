// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Files;

namespace Lumora.Core.Assets;

// cap reads even when metadata reports a smaller size and keep rich text disabled - xlinka
public sealed class TextFileAsset : LoadableAsset
{
    private string? _text;
    private int[] _pages = Array.Empty<int>();

    public string? Text => _text;
    public string Encoding { get; private set; } = string.Empty;
    public int Lines { get; private set; }
    public int PageCount => _pages.Length;
    public bool WasBinary { get; private set; }

    public string Page(int index)
    {
        var text = _text;
        if (text == null || _pages.Length == 0)
            return string.Empty;
        index = System.Math.Clamp(index, 0, _pages.Length - 1);
        int start = _pages[index];
        int end = index + 1 < _pages.Length ? _pages[index + 1] : text.Length;
        return text.Substring(start, end - start);
    }

    protected override async Task LoadSelf()
    {
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null)
        {
            FailLoad($"No text gathered for {AssetURL}");
            return;
        }
        await DecodeOffThread(() =>
        {
            var decoded = TextDecoding.Decode(bytes, System.Math.Min(bytes.Length, TextDecoding.MaxBytes));
            WasBinary = decoded.Binary;
            Encoding = decoded.Encoding;
            var text = decoded.Binary ? string.Empty : TextDecoding.Defuse(decoded.Text ?? string.Empty);
            Lines = TextDecoding.CountLines(text);
            _pages = TextDecoding.PageStarts(text);
            _text = text;
            return true;
        }).ConfigureAwait(false);
        Version++;
    }

    public override void Unload()
    {
        _text = null;
        _pages = Array.Empty<int>();
    }
}
