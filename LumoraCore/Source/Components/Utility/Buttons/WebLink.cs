// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Buttons")]
public sealed class WebLink : Component, IPressReceiver
{
    private const double RepeatWindow = 5.0;
    private const int MaxShownAddress = 200;

    private static readonly LocaleText Title = "WebLink.Title".AsLocale("Open this link?");
    private static readonly LocaleText Open = "WebLink.Open".AsLocale("Open");

    public readonly Sync<Uri> URL;

    public readonly Sync<bool> OpenOnce;

    // shown under the address
    public readonly Sync<string> Reason;

    private Uri? _lastAsked;
    private double _lastAskedAt;

    public WebLink()
    {
        URL = new Sync<Uri>(this, null!);
        OpenOnce = new Sync<bool>(this, true);
        Reason = new Sync<string>(this, string.Empty);
    }

    public bool RunsOnPresser => true;

    public void OnPressed(in PressEvent press)
    {
        var world = World;
        if (world == null || (press.Actor != null && !ReferenceEquals(press.Actor, world.LocalUser)))
            return;
        Ask();
    }

    [SyncMethod]
    public bool Ask()
    {
        var url = URL.Value;
        if (url == null || !url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            return false;
        double now = World?.Time.TotalTime ?? 0.0;
        if (OpenOnce.Value && url == _lastAsked && now - _lastAskedAt < RepeatWindow)
            return false;
        _lastAsked = url;
        _lastAskedAt = now;
        return AskToOpen(url, Reason.Value ?? string.Empty);
    }

    public static bool AskToOpen(Uri? url, string reason)
    {
        if (url == null || !url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            return false;
        var dash = UserspaceDashboard.LocalInstance;
        if (dash == null || dash.IsDestroyed || dash.World == null)
            return false;
        string address = url.AbsoluteUri;
        // a mile of query string would push the reason, and the site it names, off the bottom of the dialog
        string shown = address.Length > MaxShownAddress ? address.Substring(0, MaxShownAddress) + "…" : address;
        dash.World.RunSynchronously(() =>
        {
            if (dash.IsDestroyed || dash.Dashboard is not { IsDestroyed: false } board)
                return;
            dash.Open();
            string message = reason.Length > 0 ? shown + "\n\n" + reason : shown;
            ModalHost.Confirm(board.Slot, Title, message, Open, () => Launch(url), destructive: false);
        });
        return true;
    }

    // through the platforms own browser hook, a phone has no shell to hand an address to
    internal static void Launch(Uri url)
    {
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            return;
        try
        {
            var browser = Engine.Current?.InputInterface?.Browser;
            if (browser != null)
            {
                if (!browser.Open(url))
                    Logging.Logger.Warn($"WebLink: the browser didn't take {url.IdnHost}");
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WebLink: could not open {url.IdnHost}: {ex.Message}");
        }
    }
}
