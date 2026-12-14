// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
#if GODOT_PC
using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core.Assets;
using Lumora.Core.Photos;
using Steamworks;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

public static class SteamPhotoLibrary
{
    private static Callback<ScreenshotReady_t>? _ready;
    private static Callback<ScreenshotRequested_t>? _requested;
    private static readonly Dictionary<ScreenshotHandle, Action<bool>?> Pending = new();
    private static readonly Library Shared = new();

    // Steams screenshot key defaults to F12, same as the photo key, so unhooked one press makes two bloody shots
    // hooked the key requests a photo and a press the photo keys already handled makes no second one -xlinka
    public static void Initialize()
    {
        if (_ready != null)
            return;
        _ready = Callback<ScreenshotReady_t>.Create(OnReady);
        _requested = Callback<ScreenshotRequested_t>.Create(OnRequested);
        SteamScreenshots.HookScreenshots(true);
        PhotoLibrary.PhotoTaken += OnPhoto;
        PhotoLibrary.Screenshots = Shared;
    }

    public static void Shutdown()
    {
        if (ReferenceEquals(PhotoLibrary.Screenshots, Shared))
            PhotoLibrary.Screenshots = null;
        PhotoLibrary.PhotoTaken -= OnPhoto;
        if (_requested != null)
            SteamScreenshots.HookScreenshots(false);
        _ready?.Dispose();
        _ready = null;
        _requested?.Dispose();
        _requested = null;
        Pending.Clear();
    }

    private static void OnRequested(ScreenshotRequested_t request)
        => Lumora.Core.Components.HandViewfinder.AskForPhoto();

    private static void OnPhoto(byte[] bytes, ImageEncoding encoding) => Queue(bytes, encoding, null);

    // photo completion runs off-thread, Steam calls and callback bookkeeping stay on main
    private static void Queue(byte[] bytes, ImageEncoding encoding, Action<bool>? done)
        => Callable.From(() => Register(bytes, encoding, done)).CallDeferred();

    private static void Register(byte[] bytes, ImageEncoding encoding, Action<bool>? done)
    {
        if (!SteamManager.Initialized || _ready == null)
        {
            done?.Invoke(false);
            return;
        }
        try
        {
            var (rgb, width, height) = DecodeRgb(bytes, encoding);
            // WriteScreenshot takes raw RGB so WebP photos work too, the file API rejects them
            var handle = SteamScreenshots.WriteScreenshot(rgb, (uint)rgb.Length, width, height);
            if (handle == ScreenshotHandle.Invalid)
            {
                LumoraLogger.Warn("Photos: Steam rejected the screenshot");
                done?.Invoke(false);
            }
            else
                Pending[handle] = done;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Photos: could not add Steam screenshot: {ex.Message}");
            done?.Invoke(false);
        }
    }

    internal static (byte[] Rgb, int Width, int Height) DecodeRgb(byte[] bytes, ImageEncoding encoding)
    {
        using var image = new Image();
        var error = encoding switch
        {
            ImageEncoding.Png => image.LoadPngFromBuffer(bytes),
            ImageEncoding.Jpg => image.LoadJpgFromBuffer(bytes),
            _ => image.LoadWebpFromBuffer(bytes),
        };
        if (error != Error.Ok || image.IsEmpty())
            throw new InvalidOperationException($"Could not decode photo ({error})");
        image.Convert(Image.Format.Rgb8);
        return (image.GetData(), image.GetWidth(), image.GetHeight());
    }

    private static void OnReady(ScreenshotReady_t result)
    {
        if (!Pending.Remove(result.m_hLocal, out var done))
            return;
        bool ok = result.m_eResult == EResult.k_EResultOK;
        if (ok)
            LumoraLogger.Debug("Photos: added to Steam screenshots");
        else
            LumoraLogger.Warn($"Photos: Steam screenshot save failed: {result.m_eResult}");
        done?.Invoke(ok);
    }

    // held pictures go through the same queue as photos
    private sealed class Library : IScreenshotLibrary
    {
        public void Add(byte[] image, ImageEncoding encoding, Action<bool>? done) => Queue(image, encoding, done);
    }
}
#endif
