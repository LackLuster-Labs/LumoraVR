// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Files;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class FileBrowserScreen
{
    private bool _newFolderActive;
    private bool _newFolderBusy;
    private string _newFolderName = string.Empty;
    private Slot? _newFolderSlot;
    private Text? _newFolderNameText;
    private Text? _newFolderErrorText;

    private void BuildNewFolderModal(Dashboard dash, Slot root)
    {
        _newFolderSlot = SettingsUI.Fill(root, "NewFolderModal");
        _newFolderSlot.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        _newFolderSlot.AttachComponent<PointerBlocker>();
        // runs up under the title bar where the window clips it, so only the bottom corners come out round
        SettingsUI.Panel(SettingsUI.Fill(_newFolderSlot, "Dim", 0f, 0f, 0f, -DashWindow.Corner * 2f), DashTheme.ModalScrim, color.Transparent, DashWindow.Corner);
        _newFolderSlot.ActiveSelf.Value = false;

        var middle = new float2(0.5f, 0.5f);
        var panel = SettingsUI.Child(_newFolderSlot, "Panel", middle, middle, new float2(-190f, -96f), new float2(190f, 96f));
        SettingsUI.Panel(panel, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        var top = new float2(0f, 1f);
        var title = SettingsUI.Label(panel, "Title", dash.FontBold.Target ?? _font, DashTheme.FontHeading, DashTheme.Text, TextHorizontalAlignment.Left,
            top, float2.One, new float2(20f, -44f), new float2(-20f, -18f)).Shrinks();
        LocaleTextRegistry.Bind(title, NewFolderTitle);
        var field = SettingsUI.Child(panel, "Input", top, float2.One, new float2(20f, -94f), new float2(-20f, -56f));
        SettingsUI.Panel(field, DashTheme.Field, DashTheme.Accent, DashTheme.RadiusControl);
        _newFolderNameText = SettingsUI.Label(field, "Text", _font, 14f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(12f, 0f), new float2(-12f, 0f));
        _newFolderErrorText = SettingsUI.Label(panel, "Error", _font, DashTheme.FontLabel, DashTheme.NegativeHover, TextHorizontalAlignment.Left,
            top, float2.One, new float2(21f, -120f), new float2(-20f, -98f)).Shrinks();
        var band = SettingsUI.Child(panel, "Buttons", float2.Zero, new float2(1f, 0f), new float2(20f, 18f), new float2(-20f, 18f + QuickButton.Height));
        var row = QuickCentre.Row(band, "Row", ToolGap, MainAxisAlignment.End);
        QuickButton.InRow(dash, row, "Cancel", null, NewFolderCancel, QuickButton.Look.Quiet, CloseNewFolderDialog);
        QuickButton.InRow(dash, row, "Create", "plus", NewFolderCreate, QuickButton.Look.Accent, ConfirmNewFolder);
        // each chunk draws at its own OverlayLevel, left at 0 it ends up under the bloody panel - xlinka
        foreach (var chunk in _newFolderSlot.GetComponentsInChildren<DrawBatchRoot>(false))
            chunk.OverlayLevel = 2;
    }

    private void OpenNewFolderDialog()
    {
        if (_newFolderSlot == null) return;
        if (_currentPath.Length == 0)
        {
            Say(PickDrive.Resolve(), DashTheme.Warning);
            return;
        }
        _newFolderActive = true;
        _newFolderName = string.Empty;
        if (_newFolderErrorText != null) _newFolderErrorText.Content.Value = string.Empty;
        UpdateNewFolderUI();
        _newFolderSlot.ActiveSelf.Value = true;
    }

    private void CloseNewFolderDialog()
    {
        _newFolderActive = false;
        _newFolderName = string.Empty;
        if (_newFolderSlot != null) _newFolderSlot.ActiveSelf.Value = false;
    }

    private void ConfirmNewFolder()
    {
        if (!IsExecutionAllowed || _newFolderBusy) return;
        var name = _newFolderName.Trim();
        if (string.IsNullOrWhiteSpace(name)) { ShowNewFolderError(NameEmpty.Resolve()); return; }
        if (name.Length > 255) { ShowNewFolderError(NameLong.Resolve()); return; }
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            if (name.IndexOf(ch) >= 0) { ShowNewFolderError(NameBad.Resolve()); return; }
        }

        _newFolderBusy = true;
        var fullPath = JoinPath(_currentPath, name);
        _ = Task.Run(async () =>
        {
            var made = await BlockingCall.Run(PathInput.RootOf(fullPath), FileSources.AnswerTimeout, () =>
            {
                if (Directory.Exists(fullPath))
                    return false;
                Directory.CreateDirectory(fullPath);
                return true;
            }).ConfigureAwait(false);
            _fromWorkers.Enqueue(() =>
            {
                _newFolderBusy = false;
                if (!made.Answered)
                    ShowNewFolderError(Silent.WithArgs(_currentPath).Resolve());
                else if (made.Error != null)
                    ShowNewFolderError(made.Error.Message);
                else if (!made.Value)
                    ShowNewFolderError(NameTaken.Resolve());
                else
                {
                    CloseNewFolderDialog();
                    Refresh();
                }
            });
        });
    }

    private void ShowNewFolderError(string msg)
    {
        if (_newFolderErrorText != null) _newFolderErrorText.Content.Value = msg;
    }

    private void UpdateNewFolderUI()
    {
        if (_newFolderNameText == null) return;
        if (_newFolderName.Length == 0)
        {
            _newFolderNameText.Content.Value = NewFolderHint.Resolve();
            _newFolderNameText.Color.Value = DashTheme.TextMuted;
        }
        else
        {
            _newFolderNameText.Content.Value = _newFolderName;
            _newFolderNameText.Color.Value = DashTheme.Text;
        }
    }
}
