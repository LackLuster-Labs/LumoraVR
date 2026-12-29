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
    // installed families to pick from, a file of your own through the picker, and the path row for machines with no picker - xlinka
    private void AddFontChoice(string path, bool cjk)
    {
        if (DesktopFileDialogs == null)
        {
            AddFontPath(path, cjk);
            return;
        }
        var label = cjk ? "Settings.Interface.FallbackFontCjk".AsLocale("Fallback font (CJK)")
                        : "Settings.Interface.FallbackFont".AsLocale("Fallback font");
        var hint = cjk ? "Settings.Interface.FallbackFontCjk.Hint".AsLocale("Tried first for Chinese, Japanese and Korean. Automatic picks one by itself")
                       : "Settings.Interface.FallbackFont.Hint".AsLocale("For every other missing character. Automatic uses the fonts of your system");
        var drop = new ListingDropdown(cjk ? "fallbackfontcjk" : "fallbackfont", label)
        {
            DetailText = hint,
            Options = Array.Empty<string>(),
            Read = () => 0,
            Write = _ => { },
        };
        int seen = -1, shown = -1;
        Refill();
        _entries.Add(path, drop);

        // the choice can change from the path row, a backup or another machine's settings, so the list follows the
        // selection's revision. the installed list fills in off the main thread, so it follows that too - xlinka
        void Refill()
        {
            seen = FontFallback.Selected.Revision;
            var families = Installed();
            shown = families.Count;
            string current = cjk ? FontFallback.Selected.Cjk : FontFallback.Selected.General;
            var names = new List<string> { "Settings.Interface.FontAuto".AsLocale("Automatic").Resolve() };
            var files = new List<string> { string.Empty };
            var details = new List<string> { string.Empty };
            foreach (var family in families)
            {
                string file = FontFallback.Source?.FileOf(family) ?? string.Empty;
                names.Add(family);
                files.Add(file);
                details.Add(file.Length > 0 ? System.IO.Path.GetFileName(file) : string.Empty);
            }
            int at = current.Length == 0 ? 0 : files.FindIndex(f => f.Length > 0 && SameFile(f, current));
            if (current.Length > 0 && at < 0)
            {
                names.Add(System.IO.Path.GetFileName(current));
                files.Add(current);
                details.Add(FolderOf(current));
                at = names.Count - 1;
            }
            names.Add("Settings.Interface.FontChooseFile".AsLocale("Choose a file…").Resolve());
            details.Add("Settings.Interface.FontChooseFile.Hint".AsLocale("A TTF, OTF, TTC or OTC file of your own").Resolve());
            drop.Options = names;
            drop.OptionDetails = details;
            drop.Read = () =>
            {
                if (FontFallback.Selected.Revision == seen && Installed().Count == shown)
                    return at;
                Refill();
                return drop.Read();
            };
            drop.Write = index =>
            {
                if (index == names.Count - 1)
                {
                    DesktopFileDialogs?.PickOpen(label.Resolve(), FolderOf(current), "*.ttf,*.otf,*.ttc,*.otc;Fonts", OnThisWorld(file => Take(file)));
                    return;
                }
                if (index >= 0 && index < files.Count)
                    Take(files[index]);
            };
        }

        IReadOnlyList<string> Installed() => FontFallback.Source?.InstalledFamilies(cjk) ?? Array.Empty<string>();

        void Take(string file)
        {
            drop.DetailText = FontFallback.TrySetPath(cjk, file) ? hint :
                "Settings.Interface.FontInvalid".AsLocale("Choose a readable local TTF, OTF, TTC or OTC font with outlines.");
            Refill();
            _entryView?.RefreshValues();
            MarkDirty();
        }
    }

    private static bool SameFile(string a, string b)
    {
        try
        {
            return string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void AddFontPath(string path, bool cjk)
    {
        var label = cjk ? "Settings.Interface.FallbackFontCjk".AsLocale("Fallback font (CJK)")
                        : "Settings.Interface.FallbackFont".AsLocale("Fallback font");
        var hint = cjk ? "Settings.Interface.FallbackFontCjk.Hint".AsLocale("A font file that is tried first for Chinese, Japanese and Korean. Empty picks one by itself")
                       : "Settings.Interface.FallbackFont.Hint".AsLocale("A font file for every other missing character. Empty uses the fonts of your system");
        ListingTextField field = null!;
        field = new ListingTextField(cjk ? "fallbackfontcjk" : "fallbackfont", label)
        {
            Kind = DesktopFileDialogs != null ? KindFontPath : string.Empty,
            DetailText = hint,
            MaxLength = 4096,
            Placeholder = "Settings.Interface.FontAuto".AsLocale("Automatic").Resolve(),
            Read = () => cjk ? FontFallback.Selected.Cjk : FontFallback.Selected.General,
            Write = Apply,
        };
        _entries.Add(path, field);

        void Apply(string value)
        {
            field.DetailText = FontFallback.TrySetPath(cjk, value) ? hint :
                "Settings.Interface.FontInvalid".AsLocale("Choose a readable local TTF, OTF, TTC or OTC font with outlines.");
            MarkDirty();
        }
    }

    private void BrowseFont(ListingTextField field)
    {
        if (DesktopFileDialogs?.PickOpen(field.Label, FolderOf(field.Read()), "*.ttf,*.otf,*.ttc,*.otc;Fonts",
            OnThisWorld(file =>
            {
                field.Write(file);
                _entryView?.RefreshValues();
            })) != true)
        {
            field.DetailText = "Settings.Interface.FontPickerUnavailable".AsLocale("File picker unavailable. Enter the full path to a local font.");
            _entryView?.RefreshValues();
        }
    }

    private const string InterfacePath = "interface";
    private const string PointerPath = "interface.pointer";
    private const string PeoplePath = "interface.people";
    private const string NoticesPath = "interface.notices";
    private const string PhotosPath = "interface.photos";

    private void BuildInterface()
    {
        const string path = InterfacePath;
        Describe(path, "Settings.Page.Interface.Blurb".AsLocale("The menu, how big it is and where its buttons sit"));
        AddPage(path, PointerPath, "laser", "Settings.Page.Pointer".AsLocale("Pointer & Menus"),
            "Settings.Page.Pointer.Blurb".AsLocale("The context menu, the pointer and the labels beside it"));
        AddPage(path, PeoplePath, "nameplate", "Settings.Page.PeopleChat".AsLocale("People & Chat"),
            "Settings.Page.PeopleChat.Blurb".AsLocale("What you see of other people, and the chat"),
            card: "Settings.Page.PeopleChat.Card".AsLocale("Nameplates, chat bubbles, programs that type for you"));
        AddPage(path, NoticesPath, "bell", "Settings.Interface.Section.Notifications".AsLocale("Notifications"),
            "Settings.Page.Notifications.Blurb".AsLocale("What pops up while you play and what makes a sound. The sounds follow the Interface volume"),
            card: "Settings.Page.Notifications.Card".AsLocale("What pops up and what makes a sound"));
        AddPage(path, PhotosPath, "camera", "Settings.Interface.Section.Photos".AsLocale("Photos"),
            "Settings.Page.Photos.Blurb".AsLocale("Taking photos and where they go"));

        // ahead of everything, the rows that come and go with a headset sit right under the mode
        _entries.Add(path, new ListingHeader(path + ".h.Menu", "Settings.Interface.Section.LookFeel".AsLocale("Look & Feel")) { Order = StandOrder - 2 });
        var mode = ModeChoice();
        mode.Order = StandOrder - 1;
        _entries.Add(path, mode);
        _standRows.Clear();
        _standBack = null;
        FollowStandRows();
        // screens only, in VR the panel is sized by stretching it
        if (DrawsOwnScreen)
        {
            Slider(path, "uisize", "Settings.Interface.UiSize".AsLocale("UI Size"), SettingsCatalog.UiSize,
                () => EngineSettings.UiSize, v => EngineSettings.UiSize = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Interface.UiSize.Hint".AsLocale("How big text and buttons are on this screen, 100% is where it started. It stops growing where the menu would no longer fit. Each device keeps its own");
        }
        // VR only, desktop is window-projected
        Toggle(path, "freeform", "Settings.Interface.Freeform".AsLocale("Freeform"),
            () => UserspaceDashboard.LocalInstance?.Freeform.Value ?? false,
            v => UserspaceDashboard.LocalInstance?.SetFreeform(v),
            "Settings.Interface.Freeform.Hint".AsLocale("In VR the menu stays where you put it instead of coming with you"));
        _entries.Add(path, new ListingChoice("dashtilt", "Settings.Interface.DashTilt".AsLocale("Tilt"))
        {
            Options = new[]
            {
                "Settings.Interface.DashTilt.Upright".AsLocale("Upright").Resolve(),
                "Settings.Interface.DashTilt.FollowHead".AsLocale("Follow head").Resolve(),
                "Settings.Interface.DashTilt.ByHand".AsLocale("By hand").Resolve(),
            },
            Read = () => (int)EngineSettings.DashTilt,
            Write = index => EngineSettings.DashTilt = (EngineSettings.DashLean)index,
            DetailText = "Settings.Interface.DashTilt.Hint".AsLocale("In VR, whether the menu leans back to face you when you look up or lie down. By hand keeps the lean you grip it to"),
        });
        Toggle(path, "editwidgets", "Settings.Interface.EditWidgets".AsLocale("Edit Widgets"),
            () => WidgetPanel.EditMode, v => WidgetPanel.EditMode = v,
            "Settings.Interface.EditWidgets.Hint".AsLocale("Grab widgets to move them"));
        Slider(path, "scrollspeed", "Settings.Interface.ScrollSpeed".AsLocale("Scroll Speed"), SettingsCatalog.ScrollSpeed,
            () => EngineSettings.ScrollSpeed, v => EngineSettings.ScrollSpeed = v, v => $"{v:0.00}x").DetailText =
            "Settings.Interface.ScrollSpeed.Hint".AsLocale("How far lists move for each wheel notch, stick push or swipe");
        Opens(path, "fonts", "Settings.Interface.Section.Fonts".AsLocale("Fonts"),
            "Settings.Interface.Fonts.Hint".AsLocale("For characters that Lumora's own font doesn't have"), DescribeFonts, inside =>
            {
                AddFontChoice(inside, cjk: true);
                AddFontChoice(inside, cjk: false);
            });

        Header(path, "Hotbar", "Settings.Interface.Section.Hotbar".AsLocale("Hotbar"));
        _hotbarPositionChoice = _entries.Add(path, new ListingChoice("hotbarposition", "Settings.Interface.HotbarPosition".AsLocale("Position"))
        {
            Options = Array.Empty<string>(),
            Read = () => (int)EngineSettings.HotbarPosition,
            Write = index =>
            {
                EngineSettings.HotbarPosition = (EngineSettings.HotbarEdge)index;
                RefreshHotbarChoices();
                _entryView?.RefreshValues();
            },
            DetailText = "Settings.Interface.HotbarPosition.Hint".AsLocale("The side of the menu its row of buttons sits on"),
        });
        _hotbarAlignmentChoice = _entries.Add(path, new ListingChoice("hotbaralignment", "Settings.Interface.HotbarAlignment".AsLocale("Alignment"))
        {
            Options = Array.Empty<string>(),
            Read = () => (int)EngineSettings.HotbarAlign,
            Write = index => EngineSettings.HotbarAlign = (EngineSettings.HotbarAlignment)index,
        });
        RefreshHotbarChoices(force: true);
        Slider(path, "hotbarspacing", "Settings.Interface.HotbarSpacing".AsLocale("Icon Spacing"), SettingsCatalog.HotbarSpacing,
            () => EngineSettings.HotbarSpacing, v => EngineSettings.HotbarSpacing = v, v => $"{v:0} px");

        BuildPointerPage();
        BuildPeoplePage();
        BuildNoticesPage();
        BuildPhotosPage();
    }

    private static string DescribeFonts()
    {
        var picked = FontFallback.Selected;
        string file = picked.Cjk.Length > 0 ? picked.Cjk : picked.General;
        return file.Length == 0 ? "Settings.Interface.FontAuto".AsLocale("Automatic").Resolve() : System.IO.Path.GetFileName(file);
    }

    private void BuildPointerPage()
    {
        const string path = PointerPath;
        AddPointerControls(path);
        AddTooltipControls(path);
    }

    private void AddPointerControls(string path)
    {
        Header(path, "ContextMenu", "Settings.Interface.Section.ContextMenu".AsLocale("Context Menu"));
        if (!Engine.IsStandaloneHeadset)
        {
            Slider(path, "contextmenusize", "Settings.Interface.ContextMenuSize".AsLocale("Size"), SettingsCatalog.ContextMenuSize,
                () => EngineSettings.ContextMenuSize, v => EngineSettings.ContextMenuSize = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Interface.ContextMenuSize.Hint".AsLocale("How big the menu shows on screen, the same at any field of view or zoom");
        }
        if (!Engine.IsHandheld)
        {
            Slider(path, "contextmenusizevr", "Settings.Interface.ContextMenuSizeVR".AsLocale("Size (VR)"), SettingsCatalog.ContextMenuSize,
                () => EngineSettings.ContextMenuSizeVR, v => EngineSettings.ContextMenuSizeVR = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Interface.ContextMenuSizeVR.Hint".AsLocale("How big the menu opens at your hand in a headset");
        }
        Slider(path, "contextmenuitems", "Settings.Interface.ContextMenuItems".AsLocale("Items per Page"), SettingsCatalog.ContextMenuItems,
            () => EngineSettings.ContextMenuItems, v => EngineSettings.ContextMenuItems = (int)MathF.Round(v), v => $"{(int)MathF.Round(v)}").DetailText =
            "Settings.Interface.ContextMenuItems.Hint".AsLocale("Most items on one ring before the menu splits them into pages");

        Header(path, "Reticle", "Settings.Interface.Section.Reticle".AsLocale("Reticle"));
        var reticle = ListingChoice.FromEnum<EngineSettings.ReticleShape>("reticlestyle", "Settings.Interface.ReticleStyle".AsLocale("Style"),
            () => EngineSettings.ReticleStyle, v => EngineSettings.ReticleStyle = v);
        reticle.Options = new[]
        {
            "Settings.Interface.ReticleStyle.Ring".AsLocale("Ring").Resolve(),
            "Settings.Interface.ReticleStyle.Dot".AsLocale("Dot").Resolve(),
            "Settings.Interface.ReticleStyle.Crosshair".AsLocale("Crosshair").Resolve(),
            OffLabel.Resolve(),
        };
        _entries.Add(path, reticle);
        var size = Slider(path, "reticlesize", "Settings.Interface.ReticleSize".AsLocale("Size"), SettingsCatalog.ReticleSize,
            () => EngineSettings.ReticleSize, v => EngineSettings.ReticleSize = v, v => $"{v:0} px");
        size.Tag = "reticle";
        var thickness = Slider(path, "reticlethickness", "Settings.Interface.ReticleThickness".AsLocale("Thickness"), SettingsCatalog.ReticleThickness,
            () => EngineSettings.ReticleThickness, v => EngineSettings.ReticleThickness = v, v => $"{v:0.#} px");
        thickness.Tag = "reticle";
    }

    private void AddTooltipControls(string path)
    {
        Header(path, "Tooltips", "Settings.Interface.Section.Tooltips".AsLocale("Tooltips"));
        Toggle(path, "tooltips", "Settings.Interface.Tooltips".AsLocale("Show Tooltips"),
            () => EngineSettings.Tooltips, v => EngineSettings.Tooltips = v,
            "Settings.Interface.Tooltips.Hint".AsLocale("A small label with the name of what you point at"));
        _tooltipDelayRow = Slider(path, "tooltipdelay", "Settings.Interface.TooltipDelay".AsLocale("Tooltip Delay"), SettingsCatalog.TooltipDelay,
            () => EngineSettings.TooltipDelay, v => EngineSettings.TooltipDelay = v, v => $"{v:0.0} s");

        Header(path, "Editing", "Settings.Interface.Section.Editing".AsLocale("Editing"));
        _entries.Add(path, new ListingChoice("gizmocontrols", "Settings.Interface.GizmoControls".AsLocale("Gizmo controls"))
        {
            Options = new[]
            {
                "Settings.Interface.GizmoControls.Menu".AsLocale("Context Menu").Resolve(),
                "Settings.Interface.GizmoControls.Cubes".AsLocale("Cubes").Resolve(),
                "Settings.Interface.GizmoControls.All".AsLocale("All Gizmo").Resolve(),
            },
            Read = () => (int)EngineSettings.GizmoControls,
            Write = index => EngineSettings.GizmoControls = (EngineSettings.GizmoControlStyle)index,
            DetailText = "Settings.Interface.GizmoControls.Hint".AsLocale(
                "How you pick between moving, rotating and scaling: in the menu, with floating cubes, or all handles at once"),
        });
    }

    private void BuildPeoplePage()
    {
        const string path = PeoplePath;
        Header(path, "People", "Settings.Interface.Section.People".AsLocale("People"));
        _entries.Add(path, new ListingChoice("nameplates", "Settings.Interface.Nameplates".AsLocale("Nameplates"))
        {
            Options = new[]
            {
                "Settings.Interface.Nameplates.ShowAll".AsLocale("Show All").Resolve(),
                "Settings.Interface.Nameplates.HideAll".AsLocale("Hide All").Resolve(),
                "Settings.Interface.Nameplates.HideFriends".AsLocale("Hide Friends").Resolve(),
                "Settings.Interface.Nameplates.HideNonFriends".AsLocale("Hide Non-Friends").Resolve(),
            },
            Read = () => (int)EngineSettings.Nameplates,
            Write = index => EngineSettings.Nameplates = (EngineSettings.NameplateVisibilityMode)index,
            DetailText = "Settings.Interface.Nameplates.Hint".AsLocale("Changes only your view. Chat bubbles use their own setting"),
        });
        Toggle(path, "avatararrival", "Settings.Interface.AvatarArrival".AsLocale("Avatar Arrival"),
            () => EngineSettings.AvatarArrival, v => EngineSettings.AvatarArrival = v,
            "Settings.Interface.AvatarArrival.Hint".AsLocale("Show a glowing stand-in with progress while someone's avatar loads"));

        Header(path, "Chat", "Settings.Interface.Section.Chat".AsLocale("Chat"));
        Toggle(path, "chatbubbles", "Settings.Interface.ChatBubbles".AsLocale("Show Chat Bubbles"),
            () => EngineSettings.ShowChatBubbles, v => EngineSettings.ShowChatBubbles = v,
            "Settings.Interface.ChatBubbles.Hint".AsLocale("A bubble beside someone's head while they type and after they send"));
        Toggle(path, "desktopchat", "Settings.Interface.DesktopChat".AsLocale("Show Chat Box on Desktop"),
            () => EngineSettings.ShowDesktopChat, v => EngineSettings.ShowDesktopChat = v,
            "Settings.Interface.DesktopChat.Hint".AsLocale("New lines show in the bottom left corner for a while. Off, it only shows while you type"));
        // OSC needs another program on the same machine, phones have none
        if (HasDesktopWindow)
        {
            SwitchOpens(path, "chatosc", "Settings.Interface.ChatOsc".AsLocale("Chat Over OSC"),
                "Settings.Interface.ChatOsc.Hint".AsLocale("Text to speech and helper programs on this computer can type for you and hear your lines"),
                () => EngineSettings.ChatOsc, v => EngineSettings.ChatOsc = v,
                () => $"{EngineSettings.ChatOscPort} / {EngineSettings.ChatOscReplyPort}", inside =>
                {
                    _entries.Add(inside, new ListingTextField("chatoscport", "Settings.Interface.ChatOscPort".AsLocale("Chat OSC Port"))
                    {
                        DetailText = "Settings.Interface.ChatOscPort.Hint".AsLocale("Programs send /lumora/chat/input and /lumora/chat/typing here. Only this computer is heard"),
                        Placeholder = SettingsCatalog.DefaultChatOscPort.ToString(),
                        MaxLength = 5,
                        Read = () => EngineSettings.ChatOscPort.ToString(),
                        Write = text => WritePort(text, SettingsCatalog.DefaultChatOscPort, port => EngineSettings.ChatOscPort = port),
                    });
                    _entries.Add(inside, new ListingTextField("chatoscreplyport", "Settings.Interface.ChatOscReplyPort".AsLocale("Chat OSC Reply Port"))
                    {
                        DetailText = "Settings.Interface.ChatOscReplyPort.Hint".AsLocale("Your sent lines go here on this computer, as /lumora/chat/sent"),
                        Placeholder = SettingsCatalog.DefaultChatOscReplyPort.ToString(),
                        MaxLength = 5,
                        Read = () => EngineSettings.ChatOscReplyPort.ToString(),
                        Write = text => WritePort(text, SettingsCatalog.DefaultChatOscReplyPort, port => EngineSettings.ChatOscReplyPort = port),
                    });
                });
        }
    }

    private void BuildNoticesPage()
    {
        AddNoticeControls(NoticesPath);
    }

    private void AddNoticeControls(string path)
    {
        Header(path, "Tell", "Settings.Interface.Section.TellMe".AsLocale("Tell me about"));
        Toggle(path, "noticejoins", "Settings.Interface.NoticeJoins".AsLocale("People Joining"),
            () => EngineSettings.NoticeJoins, v => EngineSettings.NoticeJoins = v,
            "Settings.Interface.NoticeJoins.Hint".AsLocale("A notice when someone comes into the world you're in"));
        Toggle(path, "noticeleaves", "Settings.Interface.NoticeLeaves".AsLocale("People Leaving"),
            () => EngineSettings.NoticeLeaves, v => EngineSettings.NoticeLeaves = v,
            "Settings.Interface.NoticeLeaves.Hint".AsLocale("A notice when someone leaves the world you're in"));
        Toggle(path, "noticefriendsonline", "Settings.Interface.NoticeFriendsOnline".AsLocale("Friends Coming Online"),
            () => EngineSettings.NoticeFriendsOnline, v => EngineSettings.NoticeFriendsOnline = v,
            "Settings.Interface.NoticeFriendsOnline.Hint".AsLocale("A notice when a friend comes online"));
        Toggle(path, "noticejoinasks", "Settings.Interface.NoticeJoinAsks".AsLocale("Friends Asking to Join"),
            () => EngineSettings.NoticeJoinAsks, v => EngineSettings.NoticeJoinAsks = v,
            "Settings.Interface.NoticeJoinAsks.Hint".AsLocale("When a friend can't get in where you are and asks you. Off, they aren't offered it"));
        // the mute key notice is a corner one, so a standalone headset never shows it
        if (!Engine.IsStandaloneHeadset)
            Toggle(path, "noticemute", "Settings.Interface.NoticeMute".AsLocale("Mute Key"),
                () => EngineSettings.NoticeMute, v => EngineSettings.NoticeMute = v,
                "Settings.Interface.NoticeMute.Hint".AsLocale("A short notice in the corner when the mute key turns your microphone off or on"));
        Toggle(path, "noticebattery", "Settings.Interface.NoticeBattery".AsLocale("Low Battery"),
            () => EngineSettings.NoticeLowBattery, v => EngineSettings.NoticeLowBattery = v,
            "Settings.Interface.NoticeBattery.Hint".AsLocale("Once, when something you wear drops to 15 percent"));

        Header(path, "Sounds", "Settings.Interface.Section.NoticeSounds".AsLocale("Sounds"));
        Toggle(path, "noticesoundmessages", "Settings.Interface.NoticeSoundMessages".AsLocale("Message Sound"),
            () => EngineSettings.NoticeSoundMessages, v => EngineSettings.NoticeSoundMessages = v,
            "Settings.Interface.NoticeSoundMessages.Hint".AsLocale("A soft chime with each message notice"));
        Toggle(path, "noticesoundinvites", "Settings.Interface.NoticeSoundInvites".AsLocale("Invite Sound"),
            () => EngineSettings.NoticeSoundInvites, v => EngineSettings.NoticeSoundInvites = v,
            "Settings.Interface.NoticeSoundInvites.Hint".AsLocale("A chime when someone invites you"));
        Toggle(path, "noticesoundjoins", "Settings.Interface.NoticeSoundJoins".AsLocale("Join and Leave Sound"),
            () => EngineSettings.NoticeSoundJoins, v => EngineSettings.NoticeSoundJoins = v,
            "Settings.Interface.NoticeSoundJoins.Hint".AsLocale("A soft rising chime when people join and a falling one when they leave"));
        Toggle(path, "noticesoundonline", "Settings.Interface.NoticeSoundOnline".AsLocale("Friend Online Sound"),
            () => EngineSettings.NoticeSoundOnline, v => EngineSettings.NoticeSoundOnline = v,
            "Settings.Interface.NoticeSoundOnline.Hint".AsLocale("A chime when a friend comes online"));
        Toggle(path, "noticesoundmute", "Settings.Interface.NoticeSoundMute".AsLocale("Mute Sound"),
            () => EngineSettings.NoticeSoundMute, v => EngineSettings.NoticeSoundMute = v,
            "Settings.Interface.NoticeSoundMute.Hint".AsLocale("A low falling tone when the mute key mutes you and a rising one when it unmutes"));

        // a headset shows notices in front of you, only a screen has corners
        if (!Engine.IsStandaloneHeadset)
        {
            Header(path, "Place", "Settings.Interface.Section.NoticePlace".AsLocale("Where they show"));
            _entries.Add(path, new ListingChoice("noticecorner", "Settings.Interface.NoticeCorner".AsLocale("Corner"))
            {
                Options = new[]
                {
                    "Settings.Interface.NoticeCorner.BottomRight".AsLocale("Bottom right").Resolve(),
                    "Settings.Interface.NoticeCorner.BottomLeft".AsLocale("Bottom left").Resolve(),
                    "Settings.Interface.NoticeCorner.TopRight".AsLocale("Top right").Resolve(),
                    "Settings.Interface.NoticeCorner.TopLeft".AsLocale("Top left").Resolve(),
                },
                Read = () => SettingsCatalog.NoticeCorner.IndexOf(EngineSettings.NoticeCorner),
                Write = index => EngineSettings.NoticeCorner = SettingsCatalog.NoticeCorner.At(index),
                DetailText = "Settings.Interface.NoticeCorner.Hint".AsLocale("Where notices stack on the screen. A headset shows them in front of you"),
            });
        }
    }

    private void BuildPhotosPage()
    {
        const string path = PhotosPath;
        Header(path, "Taking", "Settings.Photos.Section.Taking".AsLocale("Taking photos"));
        Toggle(path, "handframe", "Settings.Photos.HandFrame".AsLocale("Hand Viewfinder"),
            () => EngineSettings.HandFrame, v => EngineSettings.HandFrame = v,
            "Settings.Photos.HandFrame.Hint".AsLocale("In VR, an L with your left hand, index finger up, opens a viewfinder. The right trigger takes the photo"));
        Slider(path, "phototimer", "Settings.Photos.Timer".AsLocale("Timer"), SettingsCatalog.PhotoTimerSeconds,
            () => EngineSettings.PhotoTimerSeconds, v => EngineSettings.PhotoTimerSeconds = v, v => $"{v:0} s");
        _entries.Add(path, new ListingChoice("photosize", "Settings.Photos.Size".AsLocale("Photo Size"))
        {
            Options = new[] { "1920 x 1080", "2560 x 1440", "3840 x 2160" },
            Read = () => EngineSettings.PhotoSize,
            Write = index => EngineSettings.PhotoSize = index,
        });

        Header(path, "Keeping", "Settings.Photos.Section.Keeping".AsLocale("Keeping them"));
        _entries.Add(path, new ListingChoice("photoformat", "Settings.Photos.Format".AsLocale("Photo Format"))
        {
            Options = new[] { "WebP", "PNG", "JPG" },
            Read = () => (int)EngineSettings.PhotoEncoding,
            Write = index => EngineSettings.PhotoEncoding = (Lumora.Core.Assets.ImageEncoding)index,
        });
        Toggle(path, "photosinventory", "Settings.Photos.ToInventory".AsLocale("Save Photos to Inventory"),
            () => EngineSettings.PhotosToInventory, v => EngineSettings.PhotosToInventory = v,
            "Settings.Photos.ToInventory.Hint".AsLocale("Every photo also goes into the Photos folder of your inventory"));

        Header(path, "Recording", "Settings.Photos.Section.Recording".AsLocale("Recording"));
        Toggle(path, "showcapture", "Settings.Photos.ShowCapture".AsLocale("Show When I'm Recording"),
            () => EngineSettings.ShowCapture, v => EngineSettings.ShowCapture = v,
            "Settings.Photos.ShowCapture.Hint".AsLocale("Others see REC or LIVE over your name while OBS records or streams"));
    }

    private static ListingDropdown BuildLanguageChoice()
    {
        var available = LocaleManager.Available;
        var codes = new List<string>(available.Count);
        var names = new List<string>(available.Count);
        for (int i = 0; i < available.Count; i++)
        {
            codes.Add(available[i].Code);
            names.Add(available[i].NativeName);
        }
        return new ListingDropdown("language", "Settings.Interface.Language".AsLocale("Language"))
        {
            Options = names,
            Read = () => LocaleManager.IndexOf(LocaleManager.CurrentLocale),
            Write = index =>
            {
                if (index >= 0 && index < codes.Count)
                    LocaleManager.SetLocale(codes[index]);
            },
        };
    }

    private void RefreshHotbarChoices(bool force = false)
    {
        if (_hotbarPositionChoice == null || _hotbarAlignmentChoice == null)
            return;
        bool vertical = EngineSettings.HotbarPosition is EngineSettings.HotbarEdge.Left or EngineSettings.HotbarEdge.Right;
        if (!force && _hotbarVertical == vertical)
            return;
        _hotbarVertical = vertical;
        string left = "Settings.Interface.Hotbar.Left".AsLocale("Left").Resolve();
        string right = "Settings.Interface.Hotbar.Right".AsLocale("Right").Resolve();
        string top = "Settings.Interface.Hotbar.Top".AsLocale("Top").Resolve();
        string bottom = "Settings.Interface.Hotbar.Bottom".AsLocale("Bottom").Resolve();
        string center = "Settings.Interface.Hotbar.Center".AsLocale("Center").Resolve();
        _hotbarPositionChoice.Options = new[] { left, right, top, bottom };
        _hotbarAlignmentChoice.Options = vertical ? new[] { top, center, bottom } : new[] { left, center, right };
    }
}
