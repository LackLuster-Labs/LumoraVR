// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Casting;
using Lumora.Core.Desktop;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the id is what a saved layout keeps, never change one
internal sealed class MenuEntry
{
    public readonly string Id;
    public readonly string Icon;
    public readonly color Hue;
    public readonly QuickLayout.Group Group;
    public readonly LocaleText Label;
    public readonly LocaleText Hint;
    // say = one line shown to the user, a refusal or how it went
    public readonly Action<QuickMenu, Action<string>> Press;

    // null = works right now, else why not
    public Func<string?>? Why;
    // false = this build or machine doesnt have it at all, it isnt offered and stays off the menu
    public Func<bool>? Offered;
    // true while its running, a press ends it then
    public Func<bool>? On;
    public LocaleText? OnLabel;
    public Func<int>? Count;
    public bool Leaves;

    public MenuEntry(string id, string icon, int colour, QuickLayout.Group group, LocaleText label, LocaleText hint,
        Action<QuickMenu, Action<string>> press)
    {
        Id = id;
        Icon = icon;
        Hue = colour < 0 ? ActionColour.Destroy : ActionColour.Of(colour);
        Group = group;
        Label = label;
        Hint = hint;
        Press = press;
    }

    public bool IsOffered => Offered == null || Offered();
    public bool IsOn => On != null && On();
}

// in the order the add panel shows it
// a new one only turns up in the add panel, saved layouts dont change for it - xlinka
internal static class MenuEntries
{
    private const QuickLayout.Group Go = QuickLayout.Group.Go;
    private const QuickLayout.Group Do = QuickLayout.Group.Do;

    public static readonly IReadOnlyList<MenuEntry> All = new[]
    {
        new MenuEntry("worlds", "worlds", ActionColour.Worlds, Go, QuickLocale.Worlds, QuickEditLocale.WorldsHint,
            (menu, _) => menu.OpenBig(QuickMenu.BigTab.Worlds)),
        new MenuEntry("avatars", "avatar", ActionColour.Avatar, Go, QuickLocale.Avatars, QuickEditLocale.AvatarsHint,
            (menu, _) => menu.OpenBig(QuickMenu.BigTab.Avatars)),
        new MenuEntry("social", "friends", ActionColour.Friends, Go, QuickEditLocale.Social, QuickEditLocale.SocialHint,
            (menu, _) => menu.OpenBig(QuickMenu.BigTab.Social)) { Count = QuickMenu.SocialBadge },
        new MenuEntry("inventory", "inventory", ActionColour.Inventory, Go, QuickLocale.Inventory, QuickEditLocale.InventoryHint,
            (menu, _) => menu.OpenBig(QuickMenu.BigTab.Inventory)),
        new MenuEntry("market", "market", ActionColour.Market, Go, MarketLocale.Title, MarketLocale.Hint,
            (menu, _) => menu.OpenBig(QuickMenu.BigTab.Market)),
        new MenuEntry("groups", "groups", ActionColour.Groups, Go, QuickLocale.Groups, QuickEditLocale.GroupsHint,
            (menu, _) => menu.OpenBig(QuickMenu.BigTab.Groups)),
        new MenuEntry("messages", "chat", ActionColour.Messages, Go, QuickLocale.Messages, QuickEditLocale.MessagesHint,
            (menu, _) => menu.OpenSocial(QuickMenu.SocialSection.Messages)) { Count = Unread },
        new MenuEntry("people", "session", ActionColour.PeopleHere, Go, QuickLocale.PeopleHere, QuickEditLocale.PeopleHint,
            (menu, _) => menu.OpenSocial(QuickMenu.SocialSection.Here)) { Why = NoWorld },
        new MenuEntry("photos", "image", ActionColour.PictureSave, Go, QuickLocale.Photos, QuickEditLocale.PhotosHint,
            (menu, _) => QuickActions.Photos(menu.Dash)) { Why = () => InventorySync.SignedIn ? null : QuickEditLocale.SignInFirst.Resolve() },
        new MenuEntry("startworld", "new-world", ActionColour.NewWorld, Go, QuickEditLocale.StartWorld, QuickEditLocale.StartWorldHint,
            (menu, _) => menu.StartWorld()),
        new MenuEntry("desktop", "desktop", ActionColour.Desktop, Go, QuickEditLocale.Desktop, QuickEditLocale.DesktopHint,
            (menu, _) => QuickActions.Open<DesktopScreen>(menu.Dash)) { Offered = HasDesktop },

        new MenuEntry("home", "home", ActionColour.GoHome, Do, QuickEditLocale.GoHome, QuickEditLocale.GoHomeHint,
            (_, _) => QuickActions.GoHome()) { Why = () => QuickActions.AtHome ? WidgetLocale.YouAreHome.Resolve() : null },
        new MenuEntry("respawn", "rotate", ActionColour.Respawn, Do, QuickLocale.Respawn, QuickEditLocale.RespawnHint,
            (_, _) => QuickActions.Respawn()) { Why = () => QuickActions.CanRespawn ? null : WidgetLocale.NoWorld.Resolve() },
        new MenuEntry("safety", "shield", ActionColour.Safety, Do, QuickLocale.Safety, QuickEditLocale.SafetyHint,
            (menu, _) => menu.ShowPage(QuickMenu.Page.Safety)),
        // turning seated mode on measures the headset, so on desktop it can only be turned off - xlinka
        new MenuEntry("seated", "seated", ActionColour.Seated, Do, QuickEditLocale.SitDown, QuickEditLocale.SitDownHint, (_, say) => Sit(say))
        {
            On = () => SeatedMode.Enabled,
            OnLabel = QuickEditLocale.StandUp,
            Why = () => SeatedMode.InHeadset || SeatedMode.Enabled ? null : "Widget.SeatedMode.HeadsetOnly".AsLocale("For playing in a headset").Resolve(),
        },
        new MenuEntry("nameplates", "nameplate", ActionColour.Nameplates, Do, QuickLocale.Nameplates, QuickEditLocale.NameplatesHint,
            (menu, _) => menu.ShowPage(QuickMenu.Page.Nameplates)),
        new MenuEntry("camera", "camera", ActionColour.Camera, Do, QuickEditLocale.Camera, QuickEditLocale.CameraHint,
            (_, _) => QuickActions.ToggleCamera()) { On = () => QuickActions.CameraActive, Why = () => QuickActions.CameraUnavailable },
        new MenuEntry("muteall", "mute", ActionColour.Volume, Do, QuickEditLocale.MuteAll, QuickEditLocale.MuteAllHint,
            (_, _) => HearNobody(!NobodyHeard)) { On = () => NobodyHeard, OnLabel = QuickEditLocale.HearAll },
        new MenuEntry("pose", "pose", ActionColour.Pose, Do, QuickEditLocale.Pose, QuickEditLocale.PoseHint, (_, say) => Pose(say))
        {
            On = () => PoseMode.Enabled,
            OnLabel = QuickEditLocale.StopPose,
            Why = () => PoseMode.Enabled || PoseMode.Refusal == PoseRefusal.None ? null : PoseModeWidgetPreset.Words(PoseMode.Refusal).Resolve(),
        },
        new MenuEntry("calibrate", "compass", ActionColour.Calibrate, Do, QuickEditLocale.Calibrate, QuickEditLocale.CalibrateHint,
            (menu, say) => QuickActions.ToggleCalibration(menu.World, failure =>
            {
                if (failure != null)
                    say(failure);
            })) { On = () => QuickActions.Calibrating, Why = () => QuickActions.CalibrationUnavailable },
        new MenuEntry("invite", "plus", ActionColour.Invite, Do, QuickLocale.Invite, QuickEditLocale.InviteHint,
            (menu, _) => QuickActions.Invite(menu.Dash)) { Why = NoWorld },
        new MenuEntry("chathere", "chat", ActionColour.Messages, Do, QuickLocale.ChatHere, QuickEditLocale.ChatHereHint,
            (_, _) => QuickActions.ChatHere()) { Why = NoWorld },
        // goes to the desktop window to pick a screen, one press must never put a screen in front of a whole room - xlinka
        new MenuEntry("share", "broadcast", ActionColour.Desktop, Do, QuickEditLocale.Share, QuickEditLocale.ShareHint, (menu, _) =>
        {
            if (ScreenCastShare.IsSharing)
                ScreenCastShare.Stop();
            else
                QuickActions.Open<DesktopScreen>(menu.Dash);
        }) { Offered = HasDesktop, On = () => ScreenCastShare.IsSharing, OnLabel = QuickEditLocale.StopShare },
        new MenuEntry("paste", "paste", ActionColour.Paste, Do, WidgetLocale.Paste, QuickEditLocale.PasteHint,
            (_, _) => QuickActions.Paste()) { Offered = () => QuickActions.PasteOffered, Why = () => QuickActions.PasteUnavailable },
        new MenuEntry("leave", "leave", -1, Do, QuickLocale.Leave, QuickEditLocale.LeaveHint, (menu, _) => QuickActions.Leave(menu.Dash))
        {
            Leaves = true,
            Why = () => NoWorld() ?? (QuickActions.CanLeave(Engine.Current?.WorldManager?.FocusedWorld) ? null : WidgetLocale.YouAreHome.Resolve()),
        },
    };

    private static readonly Dictionary<string, MenuEntry> ById = Index();

    private static Dictionary<string, MenuEntry> Index()
    {
        var byId = new Dictionary<string, MenuEntry>(StringComparer.Ordinal);
        foreach (var button in All)
            byId.Add(button.Id, button);
        return byId;
    }

    public static MenuEntry? Find(string id) => ById.GetValueOrDefault(id);

    private static string? NoWorld() => QuickActions.CanRespawn ? null : WidgetLocale.NoWorld.Resolve();

    private static bool HasDesktop() => DesktopPlatform.IsSupported && DesktopPlatform.Backend != null;

    private static int Unread()
    {
        var social = Engine.Current?.Social;
        return social is { IsReady: true } ? social.UnreadTotal : 0;
    }

    private static void Sit(Action<string> say)
    {
        if (!SeatedMode.SetEnabled(!SeatedMode.Enabled))
            say("Widget.SeatedMode.SitThenTurnOn".AsLocale("Sit as you play, then turn on").Resolve());
    }

    // closes the menu because it would stand right in front of the body being posed
    private static void Pose(Action<string> say)
    {
        bool on = !PoseMode.Enabled;
        PoseMode.SetEnabled(on);
        if (!on)
            return;
        if (PoseMode.Enabled)
            QuickActions.CloseDash();
        else if (PoseMode.Refusal != PoseRefusal.None)
            say(PoseModeWidgetPreset.Words(PoseMode.Refusal).Resolve());
    }

    // mute everyone is the voice mute from Settings > Audio, the level stays put and anyone muted one by one stays
    // muted after. a voice level of 0 from before the mute existed still counts as nobody heard - xlinka
    private static bool NobodyHeard => EngineSettings.VoiceMuted || EngineSettings.VoiceVolume <= 0f;

    private static void HearNobody(bool nobody)
    {
        EngineSettings.VoiceMuted = nobody;
        // someone who left it at 0 the old way needs a level to come back to - xlinka
        if (!nobody && EngineSettings.VoiceVolume <= 0f)
            EngineSettings.VoiceVolume = SettingsCatalog.VoiceVolume.Max;
    }
}
