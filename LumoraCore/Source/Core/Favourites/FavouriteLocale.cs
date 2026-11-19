// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

public static class FavouriteLocale
{
    public static LocaleText InspectorPicked(string name)
        => "Favourites.Inspector.Picked".AsLocale("\"{0}\" is your favourite inspector. Every inspector you open is this one.", name);

    public static LocaleText KeyboardPicked(string name)
        => "Favourites.Keyboard.Picked".AsLocale("\"{0}\" is your favourite keyboard. It comes up when you type in VR.", name);

    public static LocaleText InspectorDidNotLoad(string name, string why)
        => "Favourites.Inspector.DidNotLoad".AsLocale("Your favourite inspector \"{0}\" did not load: {1}", name, why);

    public static LocaleText InspectorNoLists(string name)
        => "Favourites.Inspector.NoLists".AsLocale("Your favourite inspector \"{0}\" has neither its tree nor its component list any more.", name);

    public static LocaleText KeyboardDidNotLoad(string name, string why)
        => "Favourites.Keyboard.DidNotLoad".AsLocale("Your favourite keyboard \"{0}\" did not load: {1}", name, why);

    public static LocaleText KeyboardNoKeys(string name)
        => "Favourites.Keyboard.NoKeys".AsLocale("Your favourite keyboard \"{0}\" has no keys in it.", name);

    public static LocaleText KeyboardTooBig(string name, int parts, int most)
        => "Favourites.Keyboard.TooBig".AsLocale("Your favourite keyboard \"{0}\" has {1} parts, more than the {2} a keyboard may.", name, parts, most);

    public static readonly LocaleText KeyboardLeftOutTitle = "Favourites.Keyboard.LeftOut.Title".AsLocale("Your keyboard, with less");

    // kind picks the noun, the English noun is what shows for a kind the line doesn't know
    public static LocaleText Gone(FavouriteKind kind, string name)
        => "Favourites.Fetch.Gone".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} \"{2}\" is no longer in your inventory.",
            kind.ToString(), kind.Noun(), name);

    public static LocaleText NotFetched(FavouriteKind kind, string name, string why)
        => "Favourites.Fetch.NotFetched".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} \"{2}\" could not be fetched: {3}",
            kind.ToString(), kind.Noun(), name, why);

    public static readonly LocaleText NoReason = "Favourites.Fetch.NoReason".AsLocale("no reason given");

    public static LocaleText Unreadable(FavouriteKind kind, string name)
        => "Favourites.Fetch.Unreadable".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} \"{2}\" could not be read.",
            kind.ToString(), kind.Noun(), name);

    public static LocaleText UnreadableWhy(FavouriteKind kind, string name, string why)
        => "Favourites.Fetch.UnreadableWhy".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} \"{2}\" could not be read: {3}",
            kind.ToString(), kind.Noun(), name, why);

    public static LocaleText Emptied(FavouriteKind kind, string name)
        => "Favourites.Fetch.Emptied".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} \"{2}\" has no {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} in it any more.",
            kind.ToString(), kind.Noun(), name);

    public static LocaleText KindNotFetched(FavouriteKind kind, string why)
        => "Favourites.Fetch.KindNotFetched".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} could not be fetched: {2}",
            kind.ToString(), kind.Noun(), why);

    public static LocaleText KindUnreadable(FavouriteKind kind)
        => "Favourites.Fetch.KindUnreadable".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} could not be read.",
            kind.ToString(), kind.Noun());

    public static LocaleText DidNotLoad(FavouriteKind kind, string name)
        => "Favourites.Spawn.DidNotLoad".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} \"{2}\" did not load.",
            kind.ToString(), kind.Noun(), name);

    public static LocaleText DidNotLoadWhy(FavouriteKind kind, string name, string why)
        => "Favourites.Spawn.DidNotLoadWhy".AsLocale("Your favourite {0, select, Avatar {avatar} Home {home} VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}} \"{2}\" did not load: {3}",
            kind.ToString(), kind.Noun(), name, why);

    public static readonly LocaleText DefaultAvatar = "Favourites.BuiltIn.Avatar".AsLocale("Wearing the default avatar");
    public static readonly LocaleText HomeSpace = "Favourites.BuiltIn.Home".AsLocale("Staying in your home space");

    public static LocaleText BuiltIn(FavouriteKind kind)
        => "Favourites.BuiltIn.Other".AsLocale("Built-in {0, select, VideoPlayer {video player} AudioPlayer {audio player} Portal {portal} WorldOrb {world orb} Camera {camera} Mirror {mirror} Inspector {inspector} Keyboard {keyboard} other {{1}}}",
            kind.ToString(), kind.Noun());

    public static LocaleText AvatarNotFetched(string why) => "Favourites.Avatar.NotFetched".AsLocale("Your favourite avatar could not be fetched: {0}", why);
    public static readonly LocaleText AvatarDidNotLoad = "Favourites.Avatar.DidNotLoad".AsLocale("Your favourite avatar did not load.");
    public static LocaleText AvatarWouldNotGoOn(string name) => "Favourites.Avatar.WouldNotGoOn".AsLocale("Your favourite avatar \"{0}\" would not go on.", name);
    public static LocaleText HomeNotFetched(string why) => "Favourites.Home.NotFetched".AsLocale("Your favourite home could not be fetched: {0}", why);
    public static readonly LocaleText HomeNotOpened = "Favourites.Home.NotOpened".AsLocale("Your favourite home could not be opened.");
    public static LocaleText HomeNamedNotOpened(string name) => "Favourites.Home.NamedNotOpened".AsLocale("Your favourite home \"{0}\" could not be opened.", name);

    public static LocaleText KeyboardLeftOut(string name, string parts)
        => "Favourites.Keyboard.LeftOut.Text".AsLocale("Only looks and keys come into your own space, so \"{0}\" types without: {1}.", name, parts);
}
