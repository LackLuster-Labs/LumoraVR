// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Utility/Inspectors")]
public sealed class CodeEditor : Component
{
    private const float CodeFontSize = 15f;
    private const float CodeLineHeight = 22f; // approximate FiraCode line advance at CodeFontSize
    private static readonly color CodeBackground = new(0.05f, 0.05f, 0.08f, 1f);
    private static readonly color DefaultText = new(0.84f, 0.87f, 0.94f, 1f);
    private static readonly color CaretColor = new(0.85f, 0.9f, 1f, 1f);
    private static readonly color SelectionColor = new(0.30f, 0.45f, 0.85f, 0.40f);
    private static readonly color PassColor = new(0.50f, 0.85f, 0.55f, 1f);

    private readonly SyncRef<TextInput> _input;
    private readonly SyncRef<Text> _highlight;
    private readonly SyncRef<Text> _status;
    private readonly SyncRef<RectTransform> _contentRect;
    private readonly SyncRef<CustomShaderMaterial> _material;
    // standalone only, null when embedded since auto-grow builds no inner scroll
    private readonly SyncRef<ScrollRect> _scroll;

    private Action<string>? _textHandler;

    // auto-grow when embedded in a scrolling inspector, sizes to fit ALL lines, NO inner ScrollRect
    // the parent scroll owns the block, no wheel trap, no nested scroll chunk. off = standalone with its own scroll -xlinka
    private bool _autoGrow;
    private LayoutElement? _scrollHostLE;
    private LayoutElement? _selfLE;

    public CodeEditor()
    {
        _input = new SyncRef<TextInput>(this);
        _highlight = new SyncRef<Text>(this);
        _status = new SyncRef<Text>(this);
        _contentRect = new SyncRef<RectTransform>(this);
        _material = new SyncRef<CustomShaderMaterial>(this);
        _scroll = new SyncRef<ScrollRect>(this);
    }

    public void Setup(CustomShaderMaterial material, Slot themeContext, bool autoGrow = false)
    {
        _autoGrow = autoGrow;
        _material.Target = material;
        var asset = material?.Shader.Asset;
        string source = asset?.Bundle?.EntrySource ?? asset?.Source ?? string.Empty;
        var font = themeContext.GetComponentInParent<UITheme>()?.ThemeFont;

        var col = Slot.AttachComponent<VerticalLayout>();
        col.Spacing.Value = 3f;
        col.StretchWidth.Value = true;
        col.StretchHeight.Value = false;

        // embedded reports full height to the parent layout so it takes exactly the room it needs
        if (_autoGrow)
            _selfLE = Slot.GetComponent<LayoutElement>() ?? Slot.AttachComponent<LayoutElement>();

        BuildScrollArea(source, font);
        BuildToolbar(themeContext, source);

        HookInput();
        RefreshHighlight();
    }

    private void BuildScrollArea(string source, IAssetProvider<FontSet>? font)
    {
        var host = Slot.AddSlot("Scroll");
        host.AttachComponent<RectTransform>();
        var le = host.AttachComponent<LayoutElement>();
        // standalone flexes to fill. embedded is pinned to content height by UpdateContentHeight, nothing to scroll past -xlinka
        le.FlexibleHeight.Value = _autoGrow ? 0f : 1f;
        le.MinHeight.Value = 220f;
        _scrollHostLE = le;

        var bg = host.AttachComponent<Image>();
        bg.Tint.Value = CodeBackground;
        host.AttachComponent<Mask>().ShowShape.Value = true;
        // embedded, no inner ScrollRect. auto-grow fits every line so it cant scroll anyway
        // a ScrollRect's own SCROLL chunk viewport would ride the outer offset and a fixed material clip rect bloody
        // cant
        // without it the box mask clips as a bake trim, exact at any outer scroll position -xlinka
        if (!_autoGrow)
        {
            var scroll = host.AttachComponent<ScrollRect>();
            scroll.ScrollSensitivity.Value = new float2(1f, 1f);
            _scroll.Target = scroll;
        }

        // top pinned full width strip, HEIGHT set from the line count, scroll range standalone, block height embedded
        // explicit pin not a SizeToContent, that shit rewrites the rect the scroll owns -xlinka
        var content = host.AddSlot("Content");
        var contentRect = content.AttachComponent<RectTransform>();
        contentRect.AnchorMin.Value = new float2(0f, 1f);
        contentRect.AnchorMax.Value = new float2(1f, 1f);
        contentRect.OffsetMin.Value = new float2(0f, -300f);
        contentRect.OffsetMax.Value = float2.Zero;
        if (_scroll.Target != null)
        {
            _scroll.Target.Content.Target = contentRect;
        }
        else
        {
            // code text gets its OWN chunk anyway, a keystroke re-highlights the whole block and without a boundary
            // that re-meshes the whole panel body
            // plain chunk root, not scroll content, so it only inherits the panel's scroll offset -xlinka
            content.AttachComponent<DrawBatchRoot>();
        }
        _contentRect.Target = contentRect;

        // editable layer at the back, hit surface + TextInput, child "Text" carries caret/selection
        var editableSlot = content.AddSlot("Editable");
        FillParent(editableSlot.AttachComponent<RectTransform>());
        // has to stay transparent, an opaque fill draws over the highlight layer and hides the code -xlinka
        var hitSurface = editableSlot.AttachComponent<Image>();
        hitSurface.Tint.Value = new color(0f, 0f, 0f, 0f);
        var input = editableSlot.AttachComponent<TextInput>();
        input.Multiline.Value = true;
        _input.Target = input;

        var textSlot = editableSlot.AddSlot("Text");
        FillParent(textSlot.AttachComponent<RectTransform>());
        var editable = textSlot.AttachComponent<Text>();
        ConfigureCodeText(editable, font);
        editable.Color.Value = new color(0f, 0f, 0f, 0f); // glyphs invisible, the front layer draws the colour
        editable.CaretColor.Value = CaretColor;
        editable.SelectionColor.Value = SelectionColor;

        // highlight layer at the front, read only coloured copy
        var highlightSlot = content.AddSlot("Highlight");
        FillParent(highlightSlot.AttachComponent<RectTransform>());
        var highlight = highlightSlot.AttachComponent<Text>();
        ConfigureCodeText(highlight, font);
        highlight.Color.Value = DefaultText;
        highlight.RichText.Value = true;
        highlight.TrueTagColors.Value = true;
        _highlight.Target = highlight;

        input.Text.Value = source;
        UpdateContentHeight(source);
    }

    private static void ConfigureCodeText(Text text, IAssetProvider<FontSet>? font)
    {
        text.Size.Value = CodeFontSize;
        text.WordWrap.Value = false; // no wrap, overflow clips against the mask
        text.RichText.Value = false;
        text.LineSpacing.Value = 1f;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        if (font != null)
            text.Font.Target = font;
    }

    private void BuildToolbar(Slot themeContext, string source)
    {
        InspectorUI.FixedRow(Slot, "Toolbar", 28f, out var ui, themeContext);

        ui.PushStyle();
        ui.MinWidth(88f);
        ui.PreferredWidth(88f);
        ui.FlexibleWidth(0f);
        ui.TextColor(InspectorUI.AccentColor);
        var applyBtn = ui.Button("Inspector.Code.Apply".AsLocale("Apply"), null!);
        applyBtn.SetAction(OnApplyPressed);
        var btnText = applyBtn.Slot.GetComponentInChildren<Text>();
        if (btnText != null)
            InspectorUI.FillParent(btnText.RectTransform!);
        ui.PopStyle();

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var status = ui.Text("", InspectorUI.FontSize - 1f, InspectorUI.MutedColor);
        InspectorUI.FillParent(status.RectTransform!);
        status.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        status.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _status.Target = status;
        ui.PopStyle();

        ShowVerdict(Validate(source, _material.Target?.Shader.Asset?.Bundle));
    }

    private void HookInput()
    {
        var input = _input.Target;
        if (input == null)
            return;
        // embedded also re-grows to the new line count so the panel scroll range keeps up
        _textHandler = s => { if (!IsDestroyed) { RefreshHighlight(); if (_autoGrow) UpdateContentHeight(s); } };
        input.Text.OnChanged += _textHandler;
    }

    public override void OnDestroy()
    {
        var input = _input.Target;
        if (input != null && _textHandler != null)
            input.Text.OnChanged -= _textHandler;
        _textHandler = null;
        base.OnDestroy();
    }

    private void RefreshHighlight()
    {
        var input = _input.Target;
        var highlight = _highlight.Target;
        if (input == null || highlight == null || highlight.IsDestroyed)
            return;
        string src = input.Text.Value ?? string.Empty;
        highlight.Content.Value = GdShaderHighlighter.Highlight(src);
        UpdateContentHeight(src);
    }

    // pinned to the line count so the ScrollRect reaches the last line
    private void UpdateContentHeight(string src)
    {
        var rect = _contentRect.Target;
        if (rect == null || rect.IsDestroyed)
            return;
        int lines = 1;
        for (int i = 0; i < src.Length; i++)
            if (src[i] == '\n') lines++;
        float height = (lines + 1) * CodeLineHeight + 12f;
        if (height < 80f)
            height = 80f;
        rect.OffsetMin.Value = new float2(0f, -height);
        rect.OffsetMax.Value = float2.Zero;

        if (_autoGrow)
        {
            // box sized to the text, whole block height reported to the parent so the outer panel scrolls it as one -xlinka
            if (_scrollHostLE != null && !_scrollHostLE.IsDestroyed)
            {
                _scrollHostLE.MinHeight.Value = height;
                _scrollHostLE.PreferredHeight.Value = height;
            }
            if (_selfLE != null && !_selfLE.IsDestroyed)
            {
                float full = height + 28f + 3f; // toolbar row 28 + column spacing 3
                _selfLE.MinHeight.Value = full;
                _selfLE.PreferredHeight.Value = full;
            }
        }
    }

    [SyncMethod]
    public void OnApplyPressed(Button button, UIInteractionContext context) => Apply();

    public void Apply()
    {
        var input = _input.Target;
        var material = _material.Target;
        if (input == null || material == null || material.IsDestroyed)
            return;

        string src = input.Text.Value ?? string.Empty;
        var bundle = material.Shader.Asset?.Bundle;
        ShowVerdict(Validate(src, bundle));
        // store + repoint even when rejected, same as import. a rejected shader never compiles but the stored source
        // lets the inspector show the report -xlinka
        _ = ApplyAsync(material, src, bundle);
    }

    private static ShaderSourceValidator.Result Validate(string source, ShaderBundleInfo? bundle)
        => ShaderSourceValidator.Validate(bundle?.IncludeSources is { } files ? ShaderBundle.Inline(source, files) : source);

    private async Task ApplyAsync(CustomShaderMaterial material, string src, ShaderBundleInfo? bundle)
    {
        var db = Engine.Current?.LocalDB;
        if (db == null)
        {
            SetStatusOnWorld("Inspector.Code.NoDatabase".AsLocale("no local asset database"), InspectorUI.DangerColor);
            return;
        }

        string uri;
        try
        {
            uri = bundle?.IncludeSources is { } files
                ? await db.SaveAssetAsync(ShaderBundle.Build(bundle.Name, src, files), ShaderBundle.Extension).ConfigureAwait(false)
                : await db.SaveAssetAsync(Encoding.UTF8.GetBytes(src), ".gdshader").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"CodeEditor: failed to store edited shader: {ex.Message}");
            SetStatusOnWorld(SaveFailed, InspectorUI.DangerColor);
            return;
        }

        if (string.IsNullOrEmpty(uri))
        {
            SetStatusOnWorld(SaveFailed, InspectorUI.DangerColor);
            return;
        }

        // datamodel writes on the world thread. repointing the URL reloads the provider and the material re-runs
        // UpdateMaterial, sandbox gate + uniform reparse -xlinka
        RunSynchronously(() =>
        {
            if (material.IsDestroyed)
                return;
            var provider = GetOrCreateProvider(material);
            if (provider != null)
                provider.URL.Value = new Uri(uri);
        });
    }

    private static ShaderSourceProvider? GetOrCreateProvider(CustomShaderMaterial material)
    {
        if (material.Shader.Target is ShaderSourceProvider existing && !existing.IsDestroyed)
            return existing;
        var slot = material.Slot;
        if (slot == null)
            return null;
        var provider = slot.AttachComponent<ShaderSourceProvider>();
        material.Shader.Target = provider;
        return provider;
    }

    private void ShowVerdict(ShaderSourceValidator.Result verdict)
    {
        if (verdict.IsValid)
            SetStatus("Inspector.Code.Passed".AsLocale("sandbox: passed ({0}, {1, plural, one {# uniform} other {# uniforms}})",
                string.IsNullOrEmpty(verdict.ShaderType) ? "?" : verdict.ShaderType, verdict.UniformCount), PassColor);
        else
            SetStatus("Inspector.Code.Rejected".AsLocale("sandbox: REJECTED - {0}", verdict.Errors[0]), InspectorUI.DangerColor);
    }

    private static readonly LocaleText SaveFailed = "Inspector.Code.SaveFailed".AsLocale("save failed");

    private void SetStatus(in LocaleText text, color tint)
    {
        var status = _status.Target;
        if (status == null || status.IsDestroyed)
            return;
        LocaleTextRegistry.Bind(status, in text);
        status.Color.Value = tint;
    }

    // world thread hop, called from the async save continuation
    private void SetStatusOnWorld(LocaleText text, color tint)
        => RunSynchronously(() => SetStatus(text, tint));

    private static void FillParent(RectTransform rect) => InspectorUI.FillParent(rect);
}
