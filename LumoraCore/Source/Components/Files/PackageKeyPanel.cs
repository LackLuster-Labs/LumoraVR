// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Packages;
using Lumora.Nexus.Packages;

namespace Lumora.Core.Components.Files;

// asks for the key of a locked package. local panel, what is typed stays on this machine
[ComponentCategory("Hidden")]
public sealed class PackageKeyPanel : Component
{
    private const float Pad = FilePanelKit.Pad;

    private static readonly float2 Size = new(560f, 344f);

    private static readonly LocaleText Title = "Package.KeyPanel.Title".AsLocale("Locked package");
    private static readonly LocaleText SaysBy = "Package.KeyPanel.SaysBy".AsLocale("Says it's by {0}");
    private static readonly LocaleText KeyLabel = "Package.KeyPanel.Key".AsLocale("Key");
    private static readonly LocaleText KeyHint = "Package.KeyPanel.Key.Hint".AsLocale("Paste or type the key you were given");
    private static readonly LocaleText OpenWord = "Package.KeyPanel.Open".AsLocale("Open");
    private static readonly LocaleText Cancel = "Files.SavePanel.Cancel".AsLocale("Cancel");
    private static readonly LocaleText Opening = "Package.KeyPanel.Opening".AsLocale("Opening: {0}%");

    private PackageReader? _package;
    private Action<PackageContents>? _opened;
    private TextInput? _input;
    private Text? _status;
    private CancellationTokenSource? _stop;
    private bool _busy;

    // takes the reader over. opened runs on the world thread
    public static PackageKeyPanel? Open(World world, PackageReader package, in float3 position, in floatQ rotation, Action<PackageContents> opened)
    {
        if (world?.RootSlot == null)
        {
            package.Dispose();
            return null;
        }
        var slot = world.RootSlot.AddLocalSlot("Package Key");
        slot.Persistent.Value = false;
        slot.GlobalPosition = position;
        slot.GlobalRotation = rotation;
        InspectorSpawnPose.PlaceInFront(slot, world, InspectorUI.PanelScale, InspectorSpawnPose.BrowserDistance);
        var panel = slot.AttachComponent<PackageKeyPanel>();
        panel._package = package;
        panel._opened = opened;
        panel.Build();
        return panel;
    }

    private void Build()
    {
        var card = _package!.Card;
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
        var tile = FilePanelKit.Box(content, "Tile", Pad, y, 72f, 72f);
        SettingsUI.Panel(tile, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusCard);
        FilePanelKit.Icon(tile, "lock", 30f, DashTheme.TextDim);
        if (card.Picture is { Length: > 0 } picture)
            ShowPicture(tile, picture);
        FilePanelKit.Label(content, "Heading", strong, DashTheme.FontHeading, DashTheme.Text, Pad + 88f, y + 2f, width - 88f, 24f).Content.Value =
            FileNames.Clean(card.Name);
        FilePanelKit.Label(content, "Maker", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad + 88f, y + 27f, width - 88f, 20f).Content.Value =
            SaysBy.WithArgs(FileNames.Clean(card.MakerName)).Resolve();
        FilePanelKit.Label(content, "Size", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad + 88f, y + 48f, width - 88f, 20f).Content.Value =
            FileNames.FormatBytes(card.Size);
        y += 88f;

        FilePanelKit.Label(content, "KeyLabel", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 20f).Content.Value = KeyLabel.Resolve();
        y += 22f;
        _input = DashTextField.Attach(FilePanelKit.Box(content, "KeyField", Pad, y, width, 44f), mono, DashTheme.FontBody, KeyHint.Resolve(), 64);
        y += 52f;
        _status = FilePanelKit.Lines(content, "Status", regular, DashTheme.FontSmall, DashTheme.TextDim, Pad, y, width, 38f);

        float half = (width - 10f) * 0.5f;
        var row = FilePanelKit.BottomRow(content, "Row", width);
        FilePanelKit.Bottom(row, strong, OpenWord, 0f, half, primary: true, Begin);
        FilePanelKit.Bottom(row, strong, Cancel, half + 10f, half, primary: false, () => Slot.Destroy());
    }

    private void ShowPicture(Slot tile, byte[] picture)
    {
        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            var uri = Engine.Current?.LocalDB is { } db ? await db.SaveAssetAsync(picture, ".jpg", received: true) : null;
            await WorldContext.ToWorld();
            if (uri == null || tile.IsDestroyed)
                return;
            var frame = SettingsUI.Fill(tile, "Picture", 3f, 3f, 3f, 3f);
            var provider = frame.AttachComponent<ImageProvider>();
            provider.GenerateMipmaps.Value = false;
            provider.URL.Value = new Uri(uri);
            var image = frame.AttachComponent<Image>();
            image.Texture.Target = provider;
            image.PreserveAspect.Value = true;
        });
    }

    private void Say(string text, in color tint)
    {
        if (_status is not { IsDestroyed: false })
            return;
        _status.Content.Value = text;
        _status.Color.Value = tint;
    }

    private void Begin()
    {
        if (_busy || _package is not { } package)
            return;
        string typed = _input?.Text.Value ?? string.Empty;
        if (!PackageKey.TryRead(typed, out _))
        {
            Say(PackageLocale.Mistyped.Resolve(), DashTheme.Negative);
            return;
        }
        if (!package.TryUnlock(typed))
        {
            Say(PackageLocale.WrongKey.Resolve(), DashTheme.Negative);
            return;
        }
        _busy = true;
        Say(Opening.WithArgs(0).Resolve(), DashTheme.TextDim);
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        var world = World;
        var progress = new Progress<float>(share => world.RunSynchronously(() =>
        {
            if (_busy && !IsDestroyed)
                Say(Opening.WithArgs((int)(share * 100f)).Resolve(), DashTheme.TextDim);
        }));
        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            PackageContents? contents = null;
            string problem = string.Empty;
            try
            {
                contents = await PackageOpening.ReadAsync(package, progress, token);
            }
            catch (PackageException ex)
            {
                problem = ex.Message;
            }
            catch (OperationCanceledException)
            {
            }
            await WorldContext.ToWorld();
            _busy = false;
            if (contents == null)
            {
                Say(problem, DashTheme.Negative);
                return;
            }
            _opened?.Invoke(contents);
            Slot.Destroy();
        });
    }

    public override void OnDestroy()
    {
        _stop?.Cancel();
        _package?.Dispose();
        _package = null;
        base.OnDestroy();
    }
}
