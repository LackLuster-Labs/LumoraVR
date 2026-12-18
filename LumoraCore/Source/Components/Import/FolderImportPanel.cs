// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

[ComponentCategory("Assets/Import")]
public sealed class FolderImportPanel : Component, IPaneScrolls
{
    public string Path { get; set; } = string.Empty;

    public World? TargetWorld { get; set; }

    public readonly SyncRef<User> ImportingUser = new();

    private bool _attachedHere;
    private PanelShell? _panel;
    private FontProvider? _fontProvider;

    private bool CanInteract => IsExecutionAllowed && ImportPanel.MayUse(ImportingUser, World);

    public void SetLocalUserAsImporting()
    {
        if (!ImportingUser.Value.IsNull)
            throw new InvalidOperationException("This dialog has its importer already");
        ImportingUser.Target = World.LocalUser;
    }

    public override void OnAttach()
    {
        base.OnAttach();
        _attachedHere = true;
    }

    // built and run by the machine that made it, like ImportPanel. one from another machine only shows what its maker built
    public override void OnStart()
    {
        base.OnStart();
        if (_attachedHere || IsMintedHere)
        {
            if (!_attachedHere || ImportingUser.Value.IsNull)
                ImportingUser.Target = World.LocalUser;
            EnsureBuilt(copied: !_attachedHere);
        }
    }

    public override void OnUserLeft(User user) => ImportPanel.TakeDownForLeaver(this, ImportingUser, user);

    PaneScrollWatch IPaneScrolls.Scrolls => _scrolls;
    private readonly PaneScrollWatch _scrolls = new();

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        _scrolls.Tick();
    }

    private void EnsureBuilt(bool copied)
    {
        if (_panel != null) return;

        var canvasSize = new float2(460f, 520f);
        var canvasScale = 0.5f / canvasSize.y;
        Slot.LocalScale.Value = new float3(canvasScale, canvasScale, canvasScale);

        _panel = Slot.GetComponent<PanelShell>() ?? Slot.AttachComponent<PanelShell>();
        _panel.SetTitle(ImportLocale.FolderTitle);
        _panel.Size.Value = canvasSize;
        _panel.BackgroundColor.Value = DashTheme.Panel;
        if (copied)
        {
            Slot.FindChild("DialogFont", recursive: false)?.Destroy();
            Slot.FindChild(PaneIcons.HolderName, recursive: false)?.Destroy();
            _panel.ClearContent();
        }

        var fontUrl = ImportPanel.ResolveFontUrl(World);
        if (fontUrl != null)
        {
            var fontSlot = Slot.AddSlot("DialogFont");
            _fontProvider = fontSlot.AttachComponent<FontProvider>();
            _fontProvider.URL.Value = fontUrl;
            _fontProvider.FallbackURLs.Add(fontUrl);
            _panel.Font.Target = _fontProvider;
        }

        var content = _panel.ContentSlot!;
        ImportPanel.ClaimCanvas(content, ImportingUser);
        var layout = content.GetComponent<VerticalLayout>() ?? content.AttachComponent<VerticalLayout>();
        layout.PaddingLeft.Value = ImportPanel.GridPadding;
        layout.PaddingRight.Value = ImportPanel.GridPadding;
        layout.PaddingTop.Value = ImportPanel.GridPadding;
        layout.PaddingBottom.Value = ImportPanel.GridPadding;
        layout.StretchHeight.Value = false;
        var ui = new UIBuilder(content);
        if (_fontProvider != null) ui.Font(_fontProvider);
        ui.FontSize(DashTheme.FontBody);
        ui = ImportPanel.ScrollContent(ui);

        if (ImportPanel.SpawnRefusalLine(TargetWorld ?? World) is { } refusal)
        {
            ShowRefusal(ui, refusal);
            return;
        }

        var importers = FolderImportRegistry.FolderImporters;
        for (int i = 0; i < importers.Count; i++)
        {
            int captured = i;
            ImportPanel.ActionButton(ui, importers[captured].Name, () => RunImport(captured), icon: "files");
            if (importers[captured].Description.IsEmpty)
                continue;
            // a wrapped hint gets no height from its text, without this its second line runs under the next button
            var words = importers[captured].Description;
            float height = HintLines(System.Math.Max(LocaleManager.ResolveEnglish(in words).Length, words.Resolve().Length)) * 17f + 6f;
            ui.PushStyle().MinHeight(height).PreferredHeight(height).FlexibleHeight(0f);
            var hint = ui.Text(importers[captured].Description, DashTheme.FontSmall, DashTheme.TextDim);
            ui.PopStyle();
            hint.WordWrap.Value = true;
            hint.VerticalAlignment.Value = TextVerticalAlignment.Top;
        }
    }

    // the height is synced, so it takes the longer of the English and this machines words
    private static int HintLines(int chars) => System.Math.Max(1, (chars + 59) / 60);

    private void ShowRefusal(UIBuilder ui, LocaleText refusal)
    {
        var text = ui.Text(refusal, 14f, ImportPanel.ButtonText);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = true;
        ImportPanel.ActionButton(ui, ImportLocale.Close, () => { if (CanInteract) Slot.Destroy(); }, icon: "close");
    }

    private void RunImport(int index)
    {
        if (!CanInteract) return;
        if (ImportPanel.SpawnRefusalLine(TargetWorld ?? World) is { } refusal)
        {
            Logger.Warn($"FolderImportPanel: {LocaleManager.ResolveEnglish(in refusal)} '{Path}' not imported.");
            _panel?.ClearContent();
            var content = _panel?.ContentSlot;
            if (content != null)
            {
                var ui = new UIBuilder(content);
                if (_fontProvider != null) ui.Font(_fontProvider);
                ShowRefusal(ImportPanel.ScrollContent(ui.FontSize(DashTheme.FontBody)), refusal);
            }
            return;
        }
        var info = FolderImportRegistry.FolderImporters[index];
        var folderPath = Path;

        if (string.IsNullOrEmpty(folderPath))
        {
            Logger.Warn("FolderImportPanel: no path");
            return;
        }

        // off the main thread cos this folder can be on a drive thats just gone away
        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var there = await Lumora.Core.Files.BlockingCall.Run(Lumora.Core.Files.PathInput.RootOf(folderPath), Lumora.Core.Files.FileSources.AnswerTimeout, () => Directory.Exists(folderPath));
            await WorldContext.ToWorld();
            if (there.Answered && there.Value)
                RunImportThere(info, folderPath);
            else
            {
                Logger.Warn($"FolderImportPanel: '{folderPath}' isn't reachable");
                Slot.Destroy();
            }
        });
    }

    private void RunImportThere(FolderImportEntry info, string folderPath)
    {
        var parent = (TargetWorld ?? World).RootSlot;
        var spawnName = System.IO.Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(spawnName)) spawnName = folderPath;
        var spawnSlot = parent.World.AddSpawnSlot(parent, spawnName);
        spawnSlot.GlobalPosition = Slot.GlobalPosition;
        spawnSlot.GlobalRotation = Slot.GlobalRotation;
        spawnSlot.GlobalScale = Slot.GlobalScale;

        try
        {
            info.ImportMethod(spawnSlot, folderPath);
        }
        catch (Exception ex)
        {
            Logger.Error($"FolderImportPanel: importer '{info.Name}' threw: {ex}");
        }

        Slot.Destroy();
    }
}
