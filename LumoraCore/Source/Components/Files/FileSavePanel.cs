// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Files;

// local panel, its paths reach no other machine and nothing is written until Save is pressed
[ComponentCategory("Hidden")]
public sealed class FileSavePanel : Component
{
    private const string SlotName = "Save File";
    private const float Pad = 18f;
    private const float FieldHeight = 40f;
    private const long QuietMs = 8000;

    private static readonly float2 Size = new(600f, 560f);

    private static readonly LocaleText Title = "Files.SavePanel.Title".AsLocale("Save a copy to this computer");
    private static readonly LocaleText Trust = "Files.SavePanel.Trust".AsLocale("{0}. It came from someone else, so only open it if you trust them. Lumora never opens or runs it.");
    private static readonly LocaleText NameLabel = "Files.SavePanel.Name".AsLocale("File name");
    private static readonly LocaleText FolderLabel = "Files.SavePanel.Folder".AsLocale("Folder");
    private static readonly LocaleText FolderHint = "Files.SavePanel.FolderHint".AsLocale("Type a folder");
    private static readonly LocaleText Save = "Files.SavePanel.Save".AsLocale("Save");
    private static readonly LocaleText Cancel = "Files.SavePanel.Cancel".AsLocale("Cancel");
    private static readonly LocaleText Close = "Files.SavePanel.Close".AsLocale("Close");
    private static readonly LocaleText Replace = "Files.SavePanel.Replace".AsLocale("Replace it");
    private static readonly LocaleText KeepBoth = "Files.SavePanel.KeepBoth".AsLocale("Keep both");
    private static readonly LocaleText Exists = "Files.SavePanel.Exists".AsLocale("A file called {0} is already in that folder. Nothing has changed yet.");
    private static readonly LocaleText Saved = "Files.SavePanel.Saved".AsLocale("Saved to {0}");
    private static readonly LocaleText Fetching = "Files.SavePanel.Fetching".AsLocale("Fetching from the session: {0} of {1}");
    private static readonly LocaleText FetchingPlain = "Files.SavePanel.FetchingPlain".AsLocale("Asking the session for the file…");
    private static readonly LocaleText OwnerAway = "Files.SavePanel.OwnerAway".AsLocale("Still waiting for the file. The person who brought it may have left, so this waits a while in case they come back.");
    private static readonly LocaleText Writing = "Files.SavePanel.Writing".AsLocale("Writing: {0} of {1}");
    private static readonly LocaleText NoFolder = "Files.SavePanel.NoFolder".AsLocale("That folder doesn't exist.");
    private static readonly LocaleText FolderSilent = "Files.SavePanel.FolderSilent".AsLocale("That folder didn't answer. It may be on a drive that's offline.");
    private static readonly LocaleText Disguised = "Files.SavePanel.Disguised".AsLocale("Named like something else, but it holds a {0}");
    private static readonly LocaleText Runs = "Files.SavePanel.Runs".AsLocale("Files of this kind can run programs");
    private static readonly LocaleText ChipStandard = "Files.SavePanel.Lumora".AsLocale("Documents/Lumora");
    private static readonly LocaleText ChipDocuments = "Files.SavePanel.Documents".AsLocale("Documents");
    private static readonly LocaleText ChipDesktop = "Files.SavePanel.Desktop".AsLocale("Desktop");
    private static readonly LocaleText ChipDownloads = "Files.SavePanel.Downloads".AsLocale("Downloads");
    private static readonly LocaleText CancelledLine = "Files.SavePanel.Cancelled".AsLocale("Stopped. Nothing was saved.");

    private CarriedFile? _file;
    private string? _startFolder;
    private TextInput? _nameInput, _folderInput;
    private Text? _status;
    private Slot? _idleRow, _clashRow, _doneRow, _busyRow;
    private RoundedPanel? _barFill;
    private RectTransform? _barRect;
    private Slot? _bar;
    private CancellationTokenSource? _stop;
    private bool _busy;
    private bool _writing;
    private long _lastProgress;
    private string _lastTarget = string.Empty;

    public string Status => _status?.Content.Value ?? string.Empty;
    public string LastTarget => _lastTarget;

    public static FileSavePanel? Open(CarriedFile file, string? folder)
    {
        var world = file.World;
        if (world?.RootSlot == null)
            return null;

        foreach (var old in world.RootSlot.LocalChildren)
        {
            if (old.Name.Value == SlotName && !old.IsDestroyed)
            {
                old.Destroy();
                break;
            }
        }

        var slot = world.RootSlot.AddLocalSlot(SlotName);
        slot.Persistent.Value = false;
        slot.GlobalPosition = file.Slot.GlobalPosition;
        slot.GlobalRotation = file.Slot.GlobalRotation;
        InspectorSpawnPose.PlaceInFront(slot, world, InspectorUI.PanelScale, InspectorSpawnPose.BrowserDistance);

        var panel = slot.AttachComponent<FileSavePanel>();
        panel._file = file;
        panel._startFolder = folder;
        panel.Build();
        return panel;
    }

    private void Build()
    {
        var file = _file!;
        var shell = Slot.AttachComponent<PanelShell>();
        shell.Title.Value = Title.Resolve();
        shell.Size.Value = Size;
        shell.DrawOverWorld();

        var fonts = Slot.AddSlot("Fonts");
        var regular = Font(fonts, DashTheme.FontRegular);
        var strong = Font(fonts, DashTheme.FontSemibold);
        shell.Font.Target = strong;

        var content = shell.ContentSlot!;
        float width = Size.x - 16f - Pad * 2f;
        float y = Pad;

        var tile = Box(content, "Tile", Pad, y, 64f, 64f);
        SettingsUI.Panel(tile, (file.RunsPrograms ? DashTheme.Negative : FileTints.For(file.SafeName) ?? DashTheme.TextDim).WithAlpha(0.9f), color.Transparent, DashTheme.RadiusCard);
        var badge = SettingsUI.FillLabel(tile, "Badge", strong, DashTheme.FontBody, DashTheme.Backdrop, TextHorizontalAlignment.Center, shrinkToFit: true);
        badge.Content.Value = FileNames.Badge(file.SafeName);

        float x = Pad + 76f;
        var heading = Label(content, "Heading", strong, DashTheme.FontHeading, DashTheme.Text, x, y, width - 76f, 26f);
        heading.Content.Value = file.SafeName;
        var meta = Label(content, "Meta", regular, DashTheme.FontSmall, DashTheme.TextDim, x, y + 26f, width - 76f, 20f);
        meta.Content.Value = $"{file.SizeLabel}  ·  {file.KindLabel}";
        var from = Label(content, "From", regular, DashTheme.FontSmall, DashTheme.TextDim, x, y + 46f, width - 76f, 20f);
        from.Content.Value = file.FromLine;
        y += 74f;

        var trust = Label(content, "Trust", regular, DashTheme.FontSmall, file.RunsPrograms ? DashTheme.Warning : DashTheme.TextDim, Pad, y, width, 40f);
        trust.WordWrap.Value = true;
        trust.VerticalAlignment.Value = TextVerticalAlignment.Top;
        string lead = file.Disguised
            ? Disguised.WithArgs(file.KindLabel).Resolve()
            : file.RunsPrograms ? Runs.Resolve() : file.KindLabel;
        trust.Content.Value = Trust.WithArgs(lead).Resolve();
        y += 46f;

        Label(content, "NameLabel", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 20f).Content.Value = NameLabel.Resolve();
        y += 20f;
        var nameSlot = Box(content, "NameField", Pad, y, width, FieldHeight);
        _nameInput = DashTextField.Attach(nameSlot, regular, DashTheme.FontBody, string.Empty, 180);
        _nameInput.Text.Value = FileNames.ForDisk(file.FileName.Value);
        y += FieldHeight + 8f;

        Label(content, "FolderLabel", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 20f).Content.Value = FolderLabel.Resolve();
        y += 20f;
        var folderSlot = Box(content, "FolderField", Pad, y, width, FieldHeight);
        _folderInput = DashTextField.Attach(folderSlot, regular, DashTheme.FontSmall, FolderHint.Resolve(), 1024);
        _folderInput.Text.Value = _startFolder ?? StoredFiles.DefaultFolder;
        y += FieldHeight + 6f;

        var chips = Box(content, "Chips", Pad, y, width, 30f);
        float chipX = 0f;
        Chip(chips, regular, ChipStandard, 150f, ref chipX, StoredFiles.StandardFolder);
        Chip(chips, regular, ChipDocuments, 110f, ref chipX, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Chip(chips, regular, ChipDesktop, 96f, ref chipX, Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Chip(chips, regular, ChipDownloads, 110f, ref chipX, string.IsNullOrEmpty(home) ? string.Empty : Path.Combine(home, "Downloads"));
        y += 40f;

        _status = Label(content, "Status", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 40f);
        _status.WordWrap.Value = true;
        _status.VerticalAlignment.Value = TextVerticalAlignment.Top;
        y += 42f;

        _bar = Box(content, "Bar", Pad, y, width, 6f);
        SettingsUI.Panel(_bar, DashTheme.Field, color.Transparent, 3f);
        var fill = SettingsUI.Child(_bar, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _barRect = fill.GetComponent<RectTransform>();
        _barFill = SettingsUI.Panel(fill, DashTheme.Accent, color.Transparent, 3f);
        SetActive(_bar, false);

        float half = (width - 10f) * 0.5f;
        _idleRow = BottomRow(content, "Idle", width);
        Bottom(_idleRow, strong, Save, 0f, half, primary: true, () => Begin(replace: false));
        Bottom(_idleRow, strong, Cancel, half + 10f, half, primary: false, () => Slot.Destroy());

        _busyRow = BottomRow(content, "Busy", width);
        Bottom(_busyRow, strong, Cancel, 0f, width, primary: false, StopSaving);
        SetActive(_busyRow, false);

        float third = (width - 20f) / 3f;
        _clashRow = BottomRow(content, "Clash", width);
        Bottom(_clashRow, strong, KeepBoth, 0f, third, primary: true, () => Begin(replace: false, keepBoth: true));
        Bottom(_clashRow, strong, Replace, third + 10f, third, primary: false, () => Begin(replace: true), danger: true);
        Bottom(_clashRow, strong, Cancel, (third + 10f) * 2f, third, primary: false, () => ShowRow(_idleRow));
        SetActive(_clashRow, false);

        _doneRow = BottomRow(content, "Done", width);
        Bottom(_doneRow, strong, Close, 0f, width, primary: false, () => Slot.Destroy());
        SetActive(_doneRow, false);
    }

    private static Slot BottomRow(Slot parent, string name, float width)
    {
        return SettingsUI.Child(parent, name, float2.Zero, float2.Zero,
            new float2(Pad, Pad - 6f), new float2(Pad + width, Pad - 6f + 44f));
    }

    // replacing throws the old file away, so it gets the red of the destroy buttons
    private void Bottom(Slot row, IAssetProvider<FontSet>? font, LocaleText label, float x, float width, bool primary, Action onClick, bool danger = false)
    {
        var slot = SettingsUI.Child(row, label.Fallback ?? "Button", float2.Zero, new float2(0f, 1f), new float2(x, 0f), new float2(x + width, 0f));
        var fill = primary ? DashTheme.Accent : danger ? DashTheme.Negative.WithAlpha(0.14f) : DashTheme.Surface;
        var plate = SettingsUI.Panel(slot, fill, danger ? DashTheme.Negative.WithAlpha(0.45f) : DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => onClick();
        var driver = button.AddStateTint(plate.Color, fill, TintBlend.Replace);
        driver.HoverColor.Value = primary ? DashTheme.AccentHover : danger ? DashTheme.Negative.WithAlpha(0.24f) : DashTheme.SurfaceHover;
        driver.PushedColor.Value = primary ? DashTheme.AccentPressed : danger ? DashTheme.Negative.WithAlpha(0.32f) : DashTheme.SurfacePressed;
        var ink = primary ? DashTheme.OnAccent : danger ? DashTheme.NegativeHover : DashTheme.Text;
        var text = SettingsUI.FillLabel(slot, "Label", font, DashTheme.FontSmall, ink, TextHorizontalAlignment.Center, shrinkToFit: true);
        text.Content.Value = label.Resolve();
    }

    private void Chip(Slot row, IAssetProvider<FontSet>? font, LocaleText label, float width, ref float x, string folder)
    {
        if (string.IsNullOrEmpty(folder))
            return;
        var slot = SettingsUI.Child(row, label.Fallback ?? "Chip", new float2(0f, 0f), new float2(0f, 1f), new float2(x, 0f), new float2(x + width, 0f));
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusChip);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) =>
        {
            if (!_busy && _folderInput is { IsDestroyed: false })
                _folderInput.Text.Value = folder;
        };
        var driver = button.AddStateTint(plate.Color, DashTheme.Surface, TintBlend.Replace);
        driver.HoverColor.Value = DashTheme.SurfaceHover;
        driver.PushedColor.Value = DashTheme.SurfacePressed;
        var text = SettingsUI.FillLabel(slot, "Label", font, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Center, shrinkToFit: true);
        text.Content.Value = label.Resolve();
        x += width + 6f;
    }

    private static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    private static Slot Box(Slot parent, string name, float x, float top, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    private static Text Label(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint, float x, float top, float width, float height)
        => SettingsUI.Label(parent, name, font, size, tint, TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    private static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    private void ShowRow(Slot? row)
    {
        SetActive(_idleRow, ReferenceEquals(row, _idleRow));
        SetActive(_busyRow, ReferenceEquals(row, _busyRow));
        SetActive(_clashRow, ReferenceEquals(row, _clashRow));
        SetActive(_doneRow, ReferenceEquals(row, _doneRow));
    }

    private void Say(string text, in color tint)
    {
        if (_status == null || _status.IsDestroyed)
            return;
        _status.Content.Value = text;
        _status.Color.Value = tint;
    }

    private void Progress(float? share)
    {
        SetActive(_bar, share.HasValue);
        if (share is { } value && _barRect is { IsDestroyed: false })
            _barRect.AnchorMax.Value = new float2(System.Math.Clamp(value, 0f, 1f), 1f);
    }

    private void StopSaving()
    {
        _stop?.Cancel();
    }

    private void Begin(bool replace, bool keepBoth = false)
    {
        if (_busy || _file is not { IsDestroyed: false } file)
            return;
        // checked again here, the role, the seal or the world can have changed while the panel was up
        if (!file.MayTake(out var refusal))
        {
            Say(refusal ?? string.Empty, DashTheme.Negative);
            return;
        }
        if (file.URL.Value is not { } url)
        {
            Say(StoredFiles.BadAddress.Resolve(), DashTheme.Negative);
            return;
        }

        string typedName = _nameInput?.Text.Value ?? string.Empty;
        string name = FileNames.ForDisk(typedName);
        var folderPath = PathInput.Normalize(_folderInput?.Text.Value, string.Empty, OperatingSystem.IsWindows());
        if (!folderPath.Ok || folderPath.ServerOnly)
        {
            Say(folderPath.Ok ? NoFolder.Resolve() : folderPath.Problem.Resolve(), DashTheme.Negative);
            return;
        }
        string folder = folderPath.Path!;
        bool standard = string.Equals(folder.TrimEnd('\\', '/'), StoredFiles.StandardFolder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        _busy = true;
        _writing = false;
        _lastProgress = Environment.TickCount64;
        ShowRow(_busyRow);
        Say(FetchingPlain.Resolve(), DashTheme.TextDim);
        Progress(0f);
        _stop = new CancellationTokenSource();
        var token = _stop.Token;

        StartTask(async () =>
        {
            await WorldContext.ToBackground();

            var ready = await BlockingCall.Run(PathInput.RootOf(folder), FileSources.AnswerTimeout, () =>
            {
                if (standard)
                    Directory.CreateDirectory(folder);
                return Directory.Exists(folder);
            });
            if (!ready.Answered || ready.Error != null || !ready.Value)
            {
                var problem = !ready.Answered ? FolderSilent.Resolve() : ready.Error?.Message ?? NoFolder.Resolve();
                await WorldContext.ToWorld();
                Finish(problem, DashTheme.Negative, _idleRow);
                return;
            }

            string target = keepBoth ? await FreeName(folder, name) : Path.Combine(folder, name);
            StoredFiles.SaveOutcome outcome;
            try
            {
                outcome = await StoredFiles.SaveCopyAsync(url, target, replace, Report, token);
            }
            catch (OperationCanceledException)
            {
                await WorldContext.ToWorld();
                Finish(CancelledLine.Resolve(), DashTheme.TextDim, _idleRow);
                return;
            }

            await WorldContext.ToWorld();
            if (outcome.AlreadyThere)
            {
                Finish(Exists.WithArgs(name).Resolve(), DashTheme.Warning, _clashRow);
                return;
            }
            if (!outcome.Saved)
            {
                Finish(outcome.Message, DashTheme.Negative, _idleRow);
                return;
            }
            StoredFiles.RememberFolder(folder);
            _lastTarget = outcome.Message;
            Finish(Saved.WithArgs(outcome.Message).Resolve(), DashTheme.Positive, _doneRow);
        });
    }

    private static async Task<string> FreeName(string folder, string name)
    {
        var free = await BlockingCall.Run(PathInput.RootOf(folder), FileSources.AnswerTimeout, () =>
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            for (int i = 2; i < 10000; i++)
            {
                string candidate = Path.Combine(folder, $"{stem} ({i}){ext}");
                if (!File.Exists(candidate))
                    return candidate;
            }
            return Path.Combine(folder, $"{stem} ({Guid.NewGuid():N}){ext}");
        });
        return free.Value ?? Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({Guid.NewGuid():N}){Path.GetExtension(name)}");
    }

    private void Report(StoredFiles.SaveProgress progress)
    {
        var world = World;
        if (world == null)
            return;
        world.RunSynchronously(() =>
        {
            if (IsDestroyed || !_busy)
                return;
            _lastProgress = Environment.TickCount64;
            _writing = progress.State == StoredFiles.SaveState.Writing;
            string done = FileNames.FormatBytes(progress.Done);
            string total = progress.Total > 0 ? FileNames.FormatBytes(progress.Total) : "?";
            float? share = progress.Total > 0 ? (float)progress.Done / progress.Total : 0f;
            if (progress.State == StoredFiles.SaveState.Fetching)
            {
                Say(progress.Total > 0 ? Fetching.WithArgs(done, total).Resolve() : FetchingPlain.Resolve(), DashTheme.TextDim);
                Progress(share);
            }
            else
            {
                Say(Writing.WithArgs(done, total).Resolve(), DashTheme.TextDim);
                Progress(share);
            }
        });
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_busy && !_writing && Environment.TickCount64 - _lastProgress > QuietMs && _status?.Content.Value != OwnerAway.Resolve())
            Say(OwnerAway.Resolve(), DashTheme.Warning);
    }

    private void Finish(string text, in color tint, Slot? row)
    {
        _busy = false;
        _stop?.Dispose();
        _stop = null;
        if (IsDestroyed)
            return;
        Say(text, tint);
        Progress(null);
        ShowRow(row);
    }

    public override void OnDestroy()
    {
        _stop?.Cancel();
        base.OnDestroy();
    }
}
