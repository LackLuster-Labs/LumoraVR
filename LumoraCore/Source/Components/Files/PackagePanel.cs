// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Packages;
using Lumora.Core.Security;
using Lumora.Nexus.Packages;

namespace Lumora.Core.Components.Files;

// making a package. local panel, the key it shows goes to no other machine and is kept nowhere
[ComponentCategory("Hidden")]
public sealed class PackagePanel : Component
{
    private const string SlotName = "Make Package";
    private const float Pad = FilePanelKit.Pad;

    private const float KeyHeight = 400f;
    private static readonly float2 Size = new(600f, 556f);

    private static readonly LocaleText Title = "Package.Panel.Title".AsLocale("Make a package");
    private static readonly LocaleText SignedBy = "Package.Panel.SignedBy".AsLocale("Signed by {0}");
    private static readonly LocaleText KindAvatar = "Package.Panel.Avatar".AsLocale("Avatar");
    private static readonly LocaleText KindObject = "Package.Panel.Object".AsLocale("Object");
    private static readonly LocaleText NameLabel = "Files.SavePanel.Name".AsLocale("File name");
    private static readonly LocaleText FolderLabel = "Files.SavePanel.Folder".AsLocale("Folder");
    private static readonly LocaleText FolderHint = "Files.SavePanel.FolderHint".AsLocale("Type a folder");
    private static readonly LocaleText LockLabel = "Package.Panel.Lock".AsLocale("Lock it with a key");
    private static readonly LocaleText LockHint = "Package.Panel.Lock.Hint".AsLocale("Encrypts the file. You get a key at the end, and nobody opens it without one.");
    private static readonly LocaleText NoteOpen = "Package.Panel.Note.Open".AsLocale("Anyone who has the file can open it, use it and share it.");
    private static readonly LocaleText NoteLocked = "Package.Panel.Note.Locked".AsLocale("People with the key can use it, change it and save it. They can't package it again.");
    private static readonly LocaleText Make = "Package.Panel.Make".AsLocale("Make package");
    private static readonly LocaleText Cancel = "Files.SavePanel.Cancel".AsLocale("Cancel");
    private static readonly LocaleText Close = "Files.SavePanel.Close".AsLocale("Close");
    private static readonly LocaleText Replace = "Files.SavePanel.Replace".AsLocale("Replace it");
    private static readonly LocaleText KeepBoth = "Files.SavePanel.KeepBoth".AsLocale("Keep both");
    private static readonly LocaleText Exists = "Files.SavePanel.Exists".AsLocale("A file called {0} is already in that folder. Nothing has changed yet.");
    private static readonly LocaleText Saved = "Files.SavePanel.Saved".AsLocale("Saved to {0}");
    private static readonly LocaleText NoFolder = "Files.SavePanel.NoFolder".AsLocale("That folder doesn't exist.");
    private static readonly LocaleText FolderSilent = "Files.SavePanel.FolderSilent".AsLocale("That folder didn't answer. It may be on a drive that's offline.");
    private static readonly LocaleText Stopped = "Files.SavePanel.Cancelled".AsLocale("Stopped. Nothing was saved.");
    private static readonly LocaleText Gathering = "Package.Panel.Gathering".AsLocale("Getting its files together…");
    private static readonly LocaleText Packing = "Package.Panel.Packing".AsLocale("Packing: {0} files in");
    private static readonly LocaleText KeyTitle = "Package.Panel.Key".AsLocale("The key");
    private static readonly LocaleText KeyKeep = "Package.Panel.Key.Keep".AsLocale("Keep this somewhere safe before you close this. We don't have a copy, so a lost key can't be brought back.");
    private static readonly LocaleText Copy = "Settings.Row.Copy".AsLocale("Copy");
    private static readonly LocaleText Copied = "Settings.Row.Copied".AsLocale("Copied");

    private Slot? _thing;
    private string? _key;
    private TextInput? _nameInput, _folderInput;
    private Checkbox? _lock;
    private Text? _note, _status, _keyText;
    private Slot? _form, _done, _idleRow, _busyRow, _clashRow, _doneRow;
    private SettingsChip? _copy;
    private CancellationTokenSource? _stop;
    private bool _busy;

    // says why and opens nothing when it can't leave the game
    public static PackagePanel? Open(Slot thing)
    {
        var world = thing?.World;
        if (thing == null || world?.RootSlot == null)
            return null;
        if (PackageRights.Judge(thing, out var refusal) != SealVerdict.Allowed)
        {
            ToolNotice.Say(world, PackageLocale.RefusedTitle.Resolve(), refusal ?? string.Empty);
            return null;
        }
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
        slot.GlobalPosition = thing.GlobalPosition;
        slot.GlobalRotation = thing.GlobalRotation;
        InspectorSpawnPose.PlaceInFront(slot, world, InspectorUI.PanelScale, InspectorSpawnPose.BrowserDistance);
        var panel = slot.AttachComponent<PackagePanel>();
        panel._thing = thing;
        panel.Build();
        return panel;
    }

    private void Build()
    {
        var thing = _thing!;
        var shell = Slot.AttachComponent<PanelShell>();
        shell.Title.Value = Title.Resolve();
        shell.Size.Value = Size;
        shell.DrawOverWorld();
        var fonts = Slot.AddSlot("Fonts");
        var regular = FilePanelKit.Font(fonts, DashTheme.FontRegular);
        var strong = FilePanelKit.Font(fonts, DashTheme.FontSemibold);
        var mono = FilePanelKit.Font(fonts, DashTheme.FontMono);
        shell.Font.Target = strong;

        var content = shell.ContentSlot!;
        float width = Size.x - 16f - Pad * 2f;
        float y = Pad;

        var tile = FilePanelKit.Box(content, "Tile", Pad, y, 56f, 56f);
        SettingsUI.Panel(tile, DashTheme.Accent.WithAlpha(0.18f), DashTheme.Accent.WithAlpha(0.45f), DashTheme.RadiusCard);
        FilePanelKit.Icon(tile, "package", 28f, DashTheme.Accent);
        string name = Inventory.CleanName(thing.Name);
        FilePanelKit.Label(content, "Heading", strong, DashTheme.FontHeading, DashTheme.Text, Pad + 70f, y + 5f, width - 70f, 24f).Content.Value = name;
        string kind = (Inventory.ItemKindOf(thing) == Inventory.AvatarKind ? KindAvatar : KindObject).Resolve();
        FilePanelKit.Label(content, "Meta", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad + 70f, y + 30f, width - 70f, 20f).Content.Value =
            $"{kind}  ·  {SignedBy.WithArgs(World.LocalUser?.UserName.Value ?? string.Empty).Resolve()}";
        y += 72f;

        _form = SettingsUI.Fill(content, "Form");
        _done = SettingsUI.Fill(content, "Done");
        FilePanelKit.SetActive(_done, false);
        BuildForm(_form, regular, strong, name, width, y);
        BuildDone(_done, regular, strong, mono, width, y);

        _status = FilePanelKit.Lines(content, "Status", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, Size.y - 170f, width, 42f);
        BuildRows(content, strong, width);
        ShowLock();
    }

    private void BuildForm(Slot form, IAssetProvider<FontSet> regular, IAssetProvider<FontSet> strong, string name, float width, float y)
    {
        FilePanelKit.Label(form, "NameLabel", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 20f).Content.Value = NameLabel.Resolve();
        y += 22f;
        _nameInput = DashTextField.Attach(FilePanelKit.Box(form, "NameField", Pad, y, width, FilePanelKit.FieldHeight), regular, DashTheme.FontBody, string.Empty, 180);
        _nameInput.Text.Value = FileNames.ForDisk(name + PackageExport.Extension);
        y += FilePanelKit.FieldHeight + 12f;

        FilePanelKit.Label(form, "FolderLabel", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 20f).Content.Value = FolderLabel.Resolve();
        y += 22f;
        _folderInput = DashTextField.Attach(FilePanelKit.Box(form, "FolderField", Pad, y, width, FilePanelKit.FieldHeight), regular, DashTheme.FontSmall, FolderHint.Resolve(), 1024);
        _folderInput.Text.Value = StoredFiles.DefaultFolder;
        y += FilePanelKit.FieldHeight + 8f;
        FilePanelKit.FolderChips(FilePanelKit.Box(form, "Chips", Pad, y, width, 30f), regular, folder =>
        {
            if (!_busy && _folderInput is { IsDestroyed: false })
                _folderInput.Text.Value = folder;
        });
        y += 44f;

        // the whole card ticks it
        var card = FilePanelKit.Box(form, "Lock", Pad, y, width, 64f);
        var plate = SettingsUI.Panel(card, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        _lock = card.AttachComponent<Checkbox>();
        _lock.ValueChanged += (_, _) => ShowLock();
        var tint = _lock.AddStateTint(plate.Color, DashTheme.Surface, TintBlend.Replace);
        tint.HoverColor.Value = DashTheme.SurfaceHover;
        tint.PushedColor.Value = DashTheme.SurfacePressed;
        var at = new float2(0f, 0.5f);
        var box = SettingsUI.Child(card, "Box", at, at, new float2(14f, -14f), new float2(42f, 14f));
        Face(box, on: false);
        var check = SettingsUI.Fill(box, "Check");
        Face(check, on: true);
        _lock.CheckMark.DriveTarget(check.ActiveSelf);
        FilePanelKit.Label(card, "Label", strong, DashTheme.FontBody, DashTheme.Text, 54f, 10f, width - 68f, 22f).Content.Value = LockLabel.Resolve();
        FilePanelKit.Label(card, "Hint", regular, DashTheme.FontSmall, DashTheme.TextDim, 54f, 33f, width - 68f, 20f).Content.Value = LockHint.Resolve();
        y += 72f;
        _note = FilePanelKit.Label(form, "Note", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 20f);
    }

    private static void Face(Slot slot, bool on)
    {
        var face = slot.AttachComponent<ToggleFace>();
        face.Shape.Value = ToggleFace.Kind.Tick;
        face.On.Value = on;
        face.Size.Value = new float2(22f, 22f);
        face.Tint.Value = on ? DashTheme.Accent : DashTheme.Field;
        face.Rim.Value = on ? DashTheme.Accent : DashTheme.TextMuted;
        face.Mark.Value = DashTheme.OnAccent;
    }

    private void BuildDone(Slot done, IAssetProvider<FontSet> regular, IAssetProvider<FontSet> strong, IAssetProvider<FontSet> mono, float width, float y)
    {
        FilePanelKit.Label(done, "KeyLabel", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 20f).Content.Value = KeyTitle.Resolve();
        y += 22f;
        const float copyWidth = 96f;
        var box = FilePanelKit.Box(done, "Key", Pad, y, width - copyWidth - 10f, 52f);
        SettingsUI.Panel(box, DashTheme.Field, DashTheme.Accent.WithAlpha(0.55f), DashTheme.RadiusControl);
        _keyText = SettingsUI.FillLabel(SettingsUI.Fill(box, "Words", 12f, 0f, 12f, 0f), "Text", mono, 17f, DashTheme.Text, TextHorizontalAlignment.Center, shrinkToFit: true);
        _copy = SettingsChip.Build(FilePanelKit.Box(done, "Copy", Pad + width - copyWidth, y, copyWidth, 52f), strong, DashTheme.FontBody, DashTheme.RadiusControl);
        _copy.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Accent, DashTheme.OnAccent);
        _copy.Text.Content.Value = Copy.Resolve();
        _copy.Button.Clicked += (_, _) => CopyKey();
        y += 64f;
        FilePanelKit.Lines(done, "Keep", regular, DashTheme.FontSmall, DashTheme.Warning, Pad, y, width, 44f).Content.Value = KeyKeep.Resolve();
    }

    private void BuildRows(Slot content, IAssetProvider<FontSet> strong, float width)
    {
        float half = (width - 10f) * 0.5f;
        _idleRow = FilePanelKit.BottomRow(content, "Idle", width);
        FilePanelKit.Bottom(_idleRow, strong, Make, 0f, half, primary: true, () => Begin(replace: false));
        FilePanelKit.Bottom(_idleRow, strong, Cancel, half + 10f, half, primary: false, () => Slot.Destroy());
        _busyRow = FilePanelKit.BottomRow(content, "Busy", width);
        FilePanelKit.Bottom(_busyRow, strong, Cancel, 0f, width, primary: false, () => _stop?.Cancel());
        float third = (width - 20f) / 3f;
        _clashRow = FilePanelKit.BottomRow(content, "Clash", width);
        FilePanelKit.Bottom(_clashRow, strong, KeepBoth, 0f, third, primary: true, () => Begin(replace: false, keepBoth: true));
        FilePanelKit.Bottom(_clashRow, strong, Replace, third + 10f, third, primary: false, () => Begin(replace: true), danger: true);
        FilePanelKit.Bottom(_clashRow, strong, Cancel, (third + 10f) * 2f, third, primary: false, () => ShowRow(_idleRow));
        _doneRow = FilePanelKit.BottomRow(content, "Finished", width);
        FilePanelKit.Bottom(_doneRow, strong, Close, 0f, width, primary: false, () => Slot.Destroy());
        ShowRow(_idleRow);
    }

    private void ShowLock()
    {
        if (_note is { IsDestroyed: false })
            _note.Content.Value = (_lock?.Checked == true ? NoteLocked : NoteOpen).Resolve();
    }

    private void ShowRow(Slot? row)
    {
        foreach (var other in new[] { _idleRow, _busyRow, _clashRow, _doneRow })
            FilePanelKit.SetActive(other, ReferenceEquals(other, row));
    }

    private void Say(string text, in color tint)
    {
        if (_status is not { IsDestroyed: false })
            return;
        _status.Content.Value = text;
        _status.Color.Value = tint;
    }

    private void Begin(bool replace, bool keepBoth = false)
    {
        if (_busy || _thing == null)
            return;
        string name = FileNames.ForDisk(_nameInput?.Text.Value);
        if (!name.EndsWith(PackageExport.Extension, StringComparison.OrdinalIgnoreCase))
            name += PackageExport.Extension;
        var typed = PathInput.Normalize(_folderInput?.Text.Value, string.Empty, OperatingSystem.IsWindows());
        if (!typed.Ok || typed.ServerOnly)
        {
            Say(typed.Ok ? NoFolder.Resolve() : typed.Problem.Resolve(), DashTheme.Negative);
            return;
        }
        string folder = typed.Path!;
        bool standard = string.Equals(folder.TrimEnd('\\', '/'), StoredFiles.StandardFolder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        string? key = _lock?.Checked == true ? PackageKey.New() : null;
        _busy = true;
        ShowRow(_busyRow);
        Say(Gathering.Resolve(), DashTheme.TextDim);
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        var world = World;

        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var ready = await BlockingCall.Run(PathInput.RootOf(folder), FileSources.AnswerTimeout, () =>
            {
                if (standard)
                    Directory.CreateDirectory(folder);
                return Directory.Exists(folder);
            });
            string target = keepBoth ? await FilePanelKit.FreeName(folder, name) : Path.Combine(folder, name);
            await WorldContext.ToWorld();
            if (!ready.Answered || ready.Error != null || !ready.Value)
            {
                Finish(!ready.Answered ? FolderSilent.Resolve() : ready.Error?.Message ?? NoFolder.Resolve(), DashTheme.Negative, _idleRow);
                return;
            }
            PackageExport.Outcome outcome;
            try
            {
                var writing = PackageExport.WriteAsync(_thing, Path.GetFileNameWithoutExtension(name), target, replace, key,
                    count => world.RunSynchronously(() => { if (_busy && !IsDestroyed) Say(Packing.WithArgs(count).Resolve(), DashTheme.TextDim); }), token);
                await WorldContext.ToBackground();
                outcome = await writing;
            }
            catch (OperationCanceledException)
            {
                await WorldContext.ToWorld();
                Finish(Stopped.Resolve(), DashTheme.TextDim, _idleRow);
                return;
            }
            await WorldContext.ToWorld();
            if (outcome.Exists)
            {
                Finish(Exists.WithArgs(name).Resolve(), DashTheme.Warning, _clashRow);
                return;
            }
            if (!outcome.Ok)
            {
                Finish(outcome.Message, DashTheme.Negative, _idleRow);
                return;
            }
            StoredFiles.RememberFolder(folder);
            ShowKey(key);
            Finish(Saved.WithArgs(outcome.Message).Resolve(), DashTheme.Positive, _doneRow);
        });
    }

    private void ShowKey(string? key)
    {
        _key = key;
        if (key == null)
            return;
        FilePanelKit.SetActive(_form, false);
        FilePanelKit.SetActive(_done, true);
        // nothing to fill in any more, the panel closes up round the key
        if (Slot.GetComponent<PanelShell>() is { } shell)
            shell.Size.Value = new float2(Size.x, KeyHeight);
        if (_status is { IsDestroyed: false })
            SettingsUI.Place(_status.Slot, Pad, 228f, Size.x - 16f - Pad * 2f, 42f);
        if (_keyText is { IsDestroyed: false })
            _keyText.Content.Value = key;
    }

    private void CopyKey()
    {
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (string.IsNullOrEmpty(_key) || clipboard == null || _copy == null)
            return;
        try
        {
            clipboard.SetText(_key);
            _copy.Text.Content.Value = Copied.Resolve();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Package: the key could not be copied: {ex.GetType().Name}");
        }
    }

    private void Finish(string text, in color tint, Slot? row)
    {
        _busy = false;
        _stop?.Dispose();
        _stop = null;
        if (IsDestroyed)
            return;
        Say(text, tint);
        ShowRow(row);
    }

    public override void OnDestroy()
    {
        _stop?.Cancel();
        _key = null;
        base.OnDestroy();
    }
}
