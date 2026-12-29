// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Networking.Web;
using FontFallback = Lumora.Core.Assets.FontFallback;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private const string VideoPath = "general.video";
    private const string FavouritesPath = "general.favourites";
    private const string WebPath = "general.web";

    private void BuildGeneral()
    {
        const string path = GeneralPath;
        Describe(path, "Settings.Page.General.Blurb".AsLocale("You, your language and what Lumora keeps on this device"));
        AddPage(path, VideoPath, "media-play", "Settings.Page.Video".AsLocale("Video & Storage"),
            "Settings.Page.Video.Blurb".AsLocale("How sharp videos play and how much space Lumora may use"));
        AddPage(path, FavouritesPath, "star", "Settings.General.Section.Favourites".AsLocale("Favourites"),
            "Settings.Page.Favourites.Blurb".AsLocale("Your own home, camera, mirror and more instead of the built-in ones. You pick them in your inventory"),
            card: "Settings.Page.Favourites.Card".AsLocale("Your own home, camera, mirror and more"));
        AddPage(path, WebPath, "lock", "Settings.General.Section.WebAccess".AsLocale("Web Access"),
            "Settings.Page.Web.Blurb".AsLocale("What scripts in worlds may reach from here: websites, and programs on your network"),
            card: "Settings.Page.Web.Card".AsLocale("What scripts may reach from here"));

        Header(path, "You", "Settings.General.Section.You".AsLocale("You"));
        // always metres, imperial changes the label and the slider step, never the value
        _heightRow = Slider(path, "height", "Settings.General.Height".AsLocale("Height"), SettingsCatalog.UserHeight,
            () => EngineSettings.UserHeight, v => EngineSettings.UserHeight = v, DescribeHeight);
        _heightRow.Kind = KindHeight;
        ApplyHeightStep();
        Slider(path, "armreach", "Settings.General.ArmReach".AsLocale("Arm Reach"), SettingsCatalog.ArmReach,
            () => EngineSettings.ArmReach, v => EngineSettings.ArmReach = v, v => $"{v:0.00}x").DetailText =
            "Settings.General.ArmReach.Hint".AsLocale("How far an avatar's arms may stretch so its hands stay on your controllers");
        Slider(path, "handspacing", "Settings.General.HandSpacing".AsLocale("Hand Spacing"), SettingsCatalog.HandSpacing,
            () => EngineSettings.HandSpacing, v => EngineSettings.HandSpacing = v, v => $"{v:0}°").DetailText =
            "Settings.General.HandSpacing.Hint".AsLocale("Holds your arms out so they clear a wide or round avatar, for everyone who sees you. In VR only your elbows move out");
        // lifts a seated player to the eye height above. turning it on measures the headset, so it stays off on a screen
        Toggle(path, "seatedmode", "Settings.General.SeatedMode".AsLocale("Seated Mode"),
            () => EngineSettings.SeatedMode, v => Lumora.Core.Input.SeatedMode.SetEnabled(v),
            "Settings.General.SeatedMode.Hint".AsLocale("Sit in VR, stand at full height"));

        Header(path, "Language", "Settings.General.Section.Language".AsLocale("Language & Units"));
        _entries.Add(path, BuildLanguageChoice());
        // the Height label reads it, the value stays in metres
        Toggle(path, "imperialunits", "Settings.Interface.ImperialUnits".AsLocale("Imperial Units"),
            () => EngineSettings.ImperialUnits, v => EngineSettings.ImperialUnits = v,
            "Settings.Interface.ImperialUnits.Hint".AsLocale("Feet and inches instead of metres"));

        // the page cards before the feedback rows, so the way to the team ends the page
        Cards(path, MoreLabel);
        BuildFeedbackRows(path);

        BuildVideoPage();

        BuildFavouriteRows();
        BuildWebAccessRows();
    }

    private void BuildVideoPage()
    {
        const string path = VideoPath;
        Header(path, "Video", "Settings.General.Section.Video".AsLocale("Video"));
        Slider(path, "videoheight", "Settings.General.VideoQuality".AsLocale("Video Quality"), SettingsCatalog.VideoMaxHeight,
            () => EngineSettings.VideoMaxHeight, v => EngineSettings.VideoMaxHeight = (int)v, v => $"{(int)v}p").DetailText =
            "Settings.General.VideoQuality.Hint".AsLocale("The sharpest a video loads at. Lower starts sooner and uses less internet");
        // no browser cookies are read until one is picked here. gets age-gated and member-only links but hands the
        // resolver a logged-in session, so it's opt-in
        var cookies = ListingChoice.FromEnum<CookiesBrowser>("videocookies",
            "Settings.General.VideoCookies".AsLocale("Video Cookies"),
            () => EngineSettings.VideoCookiesBrowser, v => EngineSettings.VideoCookiesBrowser = v);
        // only None gets translated, the rest are browser names
        var browsers = new List<string>(cookies.Options);
        browsers[(int)CookiesBrowser.None] = "Settings.General.VideoCookies.None".AsLocale("None").Resolve();
        _entries.Add(path, new ListingDropdown(cookies.Key, cookies.LabelText)
        {
            Options = browsers,
            Read = cookies.Read,
            Write = cookies.Write,
            DetailText = "Settings.General.VideoCookies.Hint".AsLocale("Plays age-restricted and members-only videos with your sign-in from this browser. With None nothing is read"),
        });

        Header(path, "Storage", "Settings.General.Section.Storage".AsLocale("Storage"));
        Slider(path, "assetcache", "Settings.General.AssetCache".AsLocale("Asset Cache"), SettingsCatalog.AssetCacheGigabytes,
            () => EngineSettings.AssetCacheGigabytes, v => EngineSettings.AssetCacheGigabytes = (int)v, v => $"{(int)v} GB").DetailText =
            "Settings.General.AssetCache.Hint".AsLocale("Worlds and avatars you have seen stay on this device up to this size and load faster next time");
        BuildCacheRows();
    }

    private static readonly LocaleText OffLabel = "Settings.Value.Off".AsLocale("Off");
    private static readonly LocaleText NoCapLabel = "Settings.Value.NoCap".AsLocale("No cap");
    private static string Megabytes(float v) => "Settings.Value.Megabytes".AsLocale("{0} MB", v.ToString("0")).Resolve();

    // blank = app default, out-of-range numbers clamp into range
    private static void WritePort(string text, int fallback, Action<int> set)
    {
        text = (text ?? string.Empty).Trim();
        if (text.Length == 0)
            set(fallback);
        else if (int.TryParse(text, out int port))
            set(port);
    }

    private void BuildFavouriteRows()
    {
        _favouritesVersion = Favourites.Version;
        FavouriteSettingsRows.Build(_entries, FavouritesPath, _favouriteRows, 0);
    }

    // a prompt can write from any thread so rows rebuild on the WebAccess version counter on the refresh tick - xlinka
    private void BuildWebAccessRows()
    {
        for (int i = 0; i < _webAccessRows.Count; i++)
            _entries.Remove(WebPath, _webAccessRows[i].Key);
        _webAccessRows.Clear();

        var access = WebAccess.Shared;
        _webAccessVersion = access.Version;
        var hosts = access.Entries();
        long order = 0;
        for (int i = 0; i < hosts.Count; i++)
        {
            _webAccessRows.Add(_entries.Add(WebPath,
                new ListingCustom("webaccess." + hosts[i].Host, KindWebAccess, RowLabel(hosts[i]))
                {
                    Tag = hosts[i].Host,
                    DetailText = RowDetail(hosts[i]),
                    Order = ++order,
                }));
        }

        // nothing decided yet, one dead row instead of an empty header
        if (_webAccessRows.Count == 0)
        {
            _webAccessRows.Add(_entries.Add(WebPath, new ListingLabel("webaccess.none",
                "Settings.General.WebAccessNone".AsLocale("No sites yet"))
            {
                DetailText = "Settings.General.WebAccessNone.Hint".AsLocale("Scripts ask before they reach a new site"),
                Interactable = false,
                Order = ++order,
            }));
        }
    }

    private static LocaleText RowLabel(in WebAccessEntry entry)
        => entry.Scope == AccessScope.Web
            ? entry.Shown
            : "Settings.General.WebAccessScoped".AsLocale("{0}: {1}", entry.Scope.Name.Resolve(), entry.Shown);

    private static LocaleText RowDetail(in WebAccessEntry entry)
    {
        if (!entry.Scope.PerWorld)
        {
            return entry.Reason.Length == 0
                ? LocaleText.Empty
                : "Settings.General.WebAccessReason".AsLocale("The world said: {0}", entry.Reason);
        }
        string world = entry.World.Length > 0 ? entry.World : "Settings.General.WebAccessUnnamedWorld".AsLocale("a world with no name").Resolve();
        if (entry.ForSession)
        {
            return entry.Reason.Length == 0
                ? "Settings.General.WebAccessForSession".AsLocale("Only in {0}, until you leave it", world)
                : "Settings.General.WebAccessForSessionReason".AsLocale("Only in {0}, until you leave it. The world said: {1}", world, entry.Reason);
        }
        return entry.Reason.Length == 0
            ? "Settings.General.WebAccessForWorld".AsLocale("Only in {0}", world)
            : "Settings.General.WebAccessForWorldReason".AsLocale("Only in {0}. The world said: {1}", world, entry.Reason);
    }

    internal void SetWebAccess(string host, bool allowed)
    {
        WebAccess.Shared.Set(host, allowed);
        _entryView?.RefreshValues();
    }

    internal void ForgetWebAccess(string host)
    {
        WebAccess.Shared.Remove(host);
        BuildWebAccessRows();
        _entryView?.RefreshValues();
        MarkDirty();
    }
}
