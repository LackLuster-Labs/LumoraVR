// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Components.Files;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.Utility;
using Lumora.Core.Files;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Persistence;
using Lumora.Core.Photos;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Interaction;

// clipboard and screenshot exports both need Save a copy permission
public static class HeldPictureActions
{
    // unpacked for the clipboard a side past this is hundreds of megabytes a copy
    public const int MaxSide = 8192;

    public static readonly LocaleText SteamLabel = "Pictures.Steam".AsLocale("Save to Steam");
    public static readonly LocaleText SteamDetail = "Pictures.Steam.Detail".AsLocale("As a screenshot");
    public static readonly LocaleText FirstFrame = "Pictures.FirstFrame".AsLocale("First frame");
    public static readonly LocaleText CopyLabel = "Pictures.Copy".AsLocale("Copy to Clipboard");
    public static readonly LocaleText RefusedTitle = "Pictures.Refused.Title".AsLocale("You can't take this picture");
    public static readonly LocaleText SteamSaved = "Pictures.Steam.Saved".AsLocale("Saved to your Steam screenshots.");
    public static readonly LocaleText SteamSavedFrame = "Pictures.Steam.SavedFrame".AsLocale("Its first frame is in your Steam screenshots now.");
    public static readonly LocaleText SteamFailed = "Pictures.Steam.Failed".AsLocale("Steam didn't take it.");
    public static readonly LocaleText Copied = "Pictures.Copied".AsLocale("Copied to your clipboard.");
    public static readonly LocaleText CopiedGif = "Pictures.CopiedGif".AsLocale("Copied as a GIF file, so it keeps moving where files paste. Elsewhere it pastes as its first frame.");
    public static readonly LocaleText CopyFailed = "Pictures.CopyFailed".AsLocale("It didn't go on the clipboard.");
    public static readonly LocaleText Unreadable = "Pictures.Unreadable".AsLocale("This picture couldn't be read.");
    public static readonly LocaleText TooBig = "Pictures.TooBig".AsLocale("This picture is {0} by {1}. Up to {2} pixels a side can go.");

    private static readonly float[] SteamFill = { 0.09f, 0.20f, 0.33f, 0.92f };
    private static readonly float[] CopyFill = { 0.20f, 0.15f, 0.30f, 0.92f };
    private static readonly float[] BlockedFill = { 0.22f, 0.16f, 0.16f, 0.92f };

    // a refused picture keeps its items, a press puts the refusal on a notice which outlasts the closed menu
    public static void AddItems(ContextMenuPage page, Grabber grabber, World world)
    {
        var picture = HeldPicture(grabber);
        var image = picture == null ? null : Inventory.PictureOf(picture);
        if (picture == null || image == null || !StoredFiles.IsStoreAddress(image.URL.Value))
            return;

        bool moving = picture.GetComponent<TextureFramePlayer>() != null || image.Asset?.AnimationFrames > 1;
        string? refused = CarriedFile.MayTake(picture, world.LocalUser, out _, out _) ? null : ShortRefusal(picture, world);

        if (PhotoLibrary.Screenshots != null)
        {
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Held,
                Colour = RingColour.PictureSave,
                IconPath = "image",
                Label = SteamLabel.Resolve(),
                Detail = refused ?? (moving ? FirstFrame : SteamDetail).Resolve(),
                FillColor = refused != null ? BlockedFill : SteamFill,
                OnPressed = _ => Take(picture, toClipboard: false),
            });
        }

        if (Engine.Current?.InputInterface?.ClipboardImage is { } clipboard)
        {
            var unavailable = clipboard.Unavailable;
            page.AddItem(new ContextMenuItem
            {
                Group = ContextMenuGroup.Held,
                Colour = RingColour.PictureCopy,
                IconPath = "paste",
                Label = CopyLabel.Resolve(),
                Detail = unavailable ?? refused,
                IsEnabled = unavailable == null,
                FillColor = unavailable != null || refused != null ? BlockedFill : CopyFill,
                OnPressed = unavailable == null ? _ => Take(picture, toClipboard: true) : null,
            });
        }
    }

    // first held picture as Inventory files one, image on a flat quad on the slot itself
    public static Slot? HeldPicture(Grabber grabber)
    {
        foreach (var held in grabber.GrabbedObjects)
        {
            if (held is Component { Slot: { IsDestroyed: false } slot } && Inventory.PictureOf(slot) != null)
                return slot;
        }
        return null;
    }

    internal static string ShortRefusal(Slot picture, World world)
    {
        if (ItemSeals.Refuses(picture, SealRule.Export, out _) || ItemSeals.Refuses(picture, SealRule.SaveCopy, out _))
            return ProtectionLocale.MenuProtected.Resolve();
        return PublishedWorldCopies.StateOf(world) == PublishedWorldCopies.State.Checking
            ? PublishedWorldCopies.CheckingShort.Resolve()
            : PublishedWorldCopies.RefusedShort.Resolve();
    }

    private static void Take(Slot picture, bool toClipboard)
    {
        var world = picture.World;
        if (picture.IsDestroyed || world == null)
            return;
        string title = (toClipboard ? CopyLabel : SteamLabel).Resolve();
        if (!CarriedFile.MayTake(picture, world.LocalUser, out var refusal, out var reason))
        {
            Logging.Logger.Log($"Pictures: '{picture.Name.Value}' refused here: {reason}");
            ToolNotice.Say(world, RefusedTitle.Resolve(), refusal ?? string.Empty);
            return;
        }
        var url = Inventory.PictureOf(picture)?.URL.Value;
        if (url == null || !StoredFiles.IsStoreAddress(url))
        {
            ToolNotice.Say(world, title, StoredFiles.BadAddress.Resolve());
            return;
        }
        var library = PhotoLibrary.Screenshots;
        var clipboard = Engine.Current?.InputInterface?.ClipboardImage;
        if (toClipboard ? clipboard == null : library == null)
            return;

        string name = FileNames.Clean(Inventory.CleanName(picture.Name.Value, "Picture"));
        _ = Task.Run(async () =>
        {
            string? problem;
            try
            {
                problem = toClipboard
                    ? await CopyAsync(url, name, clipboard!, world).ConfigureAwait(false)
                    : await ScreenshotAsync(url, name, library!, world).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                problem = ex.Message;
            }
            if (problem != null)
            {
                Logging.Logger.Log($"Pictures: '{name}' didn't go: {problem}");
                world.RunSynchronously(() => ToolNotice.Say(world, title, problem));
            }
        });
    }

    private static async Task<string?> ScreenshotAsync(Uri url, string name, IScreenshotLibrary library, World world)
    {
        var (source, problem) = await StoredFiles.ReadAllAsync(url, StoredFiles.HostKeepBytes, default).ConfigureAwait(false);
        if (source == null)
            return problem;
        var shot = ForScreenshot(source, out bool firstFrame, out problem);
        if (shot == null)
            return problem;
        library.Add(shot.Value.Bytes, shot.Value.Encoding, ok => world.RunSynchronously(() =>
            ToolNotice.Say(world, name, (ok ? firstFrame ? SteamSavedFrame : SteamSaved : SteamFailed).Resolve(), ok ? DashTheme.Positive : DashTheme.Warning)));
        return null;
    }

    private static async Task<string?> CopyAsync(Uri url, string name, IClipboardImage clipboard, World world)
    {
        var (source, problem) = await StoredFiles.ReadAllAsync(url, StoredFiles.HostKeepBytes, default).ConfigureAwait(false);
        if (source == null)
            return problem;
        var picture = ForClipboard(source, name, out problem);
        if (picture == null)
            return problem;
        if (!clipboard.Copy(picture, out problem))
        {
            DropOwn(picture.AnimatedFile);
            return problem ?? CopyFailed.Resolve();
        }
        DropOthers(picture.AnimatedFile);
        world.RunSynchronously(() => ToolNotice.Say(world, name, (picture.AnimatedFile != null ? CopiedGif : Copied).Resolve(), DashTheme.Positive));
        return null;
    }

    // screenshot library decodes PNG/JPEG/WebP itself and bins alpha so transparent pixels get flattened here first,
    // the colour under them can be any old shit
    // animated pictures give their first frame -xlinka
    public static (byte[] Bytes, ImageEncoding Encoding)? ForScreenshot(byte[] source, out bool firstFrame, out string? problem)
    {
        firstFrame = FrameSheet.IsAnimatedSource(source);
        var rgba = Still(source, out int width, out int height, out problem);
        if (rgba == null)
            return null;
        bool clear = PictureBytes.HasClear(rgba);
        if (!clear && !firstFrame)
        {
            if (PictureBytes.IsJpeg(source))
                return (source, ImageEncoding.Jpg);
            if (PictureBytes.IsPng(source))
                return (source, ImageEncoding.Png);
            if (PictureBytes.IsWebp(source))
                return (source, ImageEncoding.Webp);
        }
        return (PhotoEncoder.Png(clear ? PictureBytes.OnWhite(rgba) : rgba, width, height), ImageEncoding.Png);
    }

    // animated GIF also goes on as the raw file, pasted as a file it stays animated
    public static ClipboardPicture? ForClipboard(byte[] source, string name, out string? problem)
    {
        var rgba = Still(source, out int width, out int height, out problem);
        if (rgba == null)
            return null;
        string? file = GifDecoder.IsGif(source) && GifDecoder.CountFrames(source, 2) >= 2 ? WriteTemp(source, name) : null;
        return new ClipboardPicture(rgba, width, height, PhotoEncoder.Png(rgba, width, height), file);
    }

    private static byte[]? Still(byte[] source, out int width, out int height, out string? problem)
    {
        byte[]? rgba;
        try
        {
            rgba = PictureBytes.Still(source, out width, out height);
        }
        catch (Exception)
        {
            // a decoder throws on bytes it doesn't know instead of returning null
            rgba = null;
            width = height = 0;
        }
        if (rgba != null && (width > MaxSide || height > MaxSide))
        {
            problem = TooBig.WithArgs(width, height, MaxSide).Resolve();
            return null;
        }
        if (rgba == null || width <= 0 || height <= 0 || rgba.Length < width * height * 4)
        {
            problem = Unreadable.Resolve();
            return null;
        }
        problem = null;
        return rgba;
    }

    private static string TempRoot => PathResolver.Resolve("tmp", "clipboard");

    // one folder per copy so the file keeps the picture's name
    private static string WriteTemp(byte[] gif, string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        var folder = Path.Combine(TempRoot, Guid.NewGuid().ToString("N").Substring(0, 12));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, (string.IsNullOrWhiteSpace(stem) ? "Picture" : stem) + ".gif");
        File.WriteAllBytes(path, gif);
        return path;
    }

    // failed copy deletes only its own file, the previous one may still be on the clipboard
    private static void DropOwn(string? file)
    {
        try
        {
            if (file != null && Path.GetDirectoryName(file) is { } own && Directory.Exists(own))
                Directory.Delete(own, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // clipboard holds one thing, once a copy lands every earlier file can go
    private static void DropOthers(string? keep)
    {
        try
        {
            if (!Directory.Exists(TempRoot))
                return;
            string? kept = keep == null ? null : Path.GetDirectoryName(Path.GetFullPath(keep));
            foreach (var folder in Directory.GetDirectories(TempRoot))
            {
                if (kept == null || !string.Equals(Path.GetFullPath(folder), kept, StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
