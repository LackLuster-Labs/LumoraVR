// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// Reset must remain available when the chosen inventory item is missing.
internal static class FavouriteSettingsRows
{
    private static readonly LocaleText ResetLabel = "Settings.General.FavouriteReset".AsLocale("Reset");
    private static readonly LocaleText Row = "Settings.General.FavouriteRow".AsLocale("{0}: {1}");
    private static readonly LocaleText DefaultAvatar = "Settings.General.FavouriteDefault".AsLocale("default");
    private static readonly LocaleText HomeSpace = "Settings.General.FavouriteHomeSpace".AsLocale("home space");
    private static readonly LocaleText BuiltIn = "Settings.General.FavouriteBuiltIn".AsLocale("built-in");

    public static void Build(ListingItemSource entries, string path, List<ListingItem> rows, long order)
    {
        for (int i = 0; i < rows.Count; i++)
            entries.Remove(path, rows[i].Key);
        rows.Clear();

        if (!Favourites.SignedIn)
        {
            rows.Add(entries.Add(path, new ListingLabel("favourites.signedout",
                "Settings.General.FavouritesSignedOut".AsLocale("Sign in to keep favourites"))
            {
                DetailText = "Settings.General.FavouritesSignedOut.Hint".AsLocale("Favourite items follow your account"),
                Interactable = false,
                Order = ++order,
            }));
            return;
        }

        foreach (var kind in FavouriteKinds.All)
        {
            var item = Favourites.Get(kind);
            var picked = kind;
            LocaleText now = item is { } favourite ? LocaleText.Plain(favourite.Name) : kind switch
            {
                FavouriteKind.Avatar => DefaultAvatar,
                FavouriteKind.Home => HomeSpace,
                _ => BuiltIn,
            };
            rows.Add(entries.Add(path, new ListingAction("favourites." + kind, Row.WithArgs(kind.Title(), now))
            {
                Invoke = () => Favourites.Clear(picked),
                ButtonLabel = ResetLabel,
                Interactable = item != null,
                Order = ++order,
            }));
        }
    }
}
