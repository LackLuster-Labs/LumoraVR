// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

internal static class MarketLocale
{
    public static readonly LocaleText Title = "Market.Title".AsLocale("Market");
    public static readonly LocaleText Hint = "Market.Hint".AsLocale("Avatars, accessories and objects people made");
    // the coins get a proper name later, everything that says coins reads this one key
    public static readonly LocaleText CoinName = "Market.Coins.Name".AsLocale("Coins");

    public static readonly LocaleText Avatars = "Market.Kind.Avatars".AsLocale("Avatars");
    public static readonly LocaleText Accessories = "Market.Kind.Accessories".AsLocale("Accessories");
    public static readonly LocaleText Objects = "Market.Kind.Objects".AsLocale("Objects");
    public static readonly LocaleText AvatarsLine = "Market.Kind.Avatars.Line".AsLocale("Avatars people made and put up for everyone");
    public static readonly LocaleText AccessoriesLine = "Market.Kind.Accessories.Line".AsLocale("Things to wear on the avatar you have on");
    public static readonly LocaleText ObjectsLine = "Market.Kind.Objects.Line".AsLocale("Things to spawn, hold and keep in your worlds");
    public static readonly LocaleText Avatar = "Market.Kind.Avatar".AsLocale("Avatar");
    public static readonly LocaleText Accessory = "Market.Kind.Accessory".AsLocale("Accessory");
    public static readonly LocaleText Object = "Market.Kind.Object".AsLocale("Object");

    public static readonly LocaleText Search = "Market.Search".AsLocale("Search the Market");
    public static readonly LocaleText Featured = "Market.Shelf.Featured".AsLocale("Featured");
    public static readonly LocaleText New = "Market.Shelf.New".AsLocale("New");
    public static readonly LocaleText Popular = "Market.Shelf.Popular".AsLocale("Popular");
    public static readonly LocaleText SeeAll = "Market.Shelf.SeeAll".AsLocale("See all");
    public static readonly LocaleText ShowMore = "Market.Shelf.More".AsLocale("Show more");
    public static readonly LocaleText FeaturedLine = "Market.Shelf.Featured.Line".AsLocale("Picked by the Lumora team");
    public static readonly LocaleText NewLine = "Market.Shelf.New.Line".AsLocale("The latest ones people put up");
    public static readonly LocaleText PopularLine = "Market.Shelf.Popular.Line".AsLocale("What people get most these days");
    public static LocaleText Results(string text) => "Market.Results".AsLocale("Results for \"{0}\"", text);
    public static readonly LocaleText ResultsLine = "Market.Results.Line".AsLocale("Looked through names, stores and tags");
    public static LocaleText NoResults(string text) => "Market.NoResults".AsLocale("Nothing matches \"{0}\".", text);

    public static readonly LocaleText Loading = "Market.Loading".AsLocale("Opening the Market...");
    public static readonly LocaleText Searching = "Market.Searching".AsLocale("Searching...");
    public static readonly LocaleText Offline = "Market.Offline".AsLocale("The Market can't be reached right now.");
    public static readonly LocaleText Again = "Market.Again".AsLocale("Try again");
    public static readonly LocaleText SignedOut = "Market.SignedOut".AsLocale("Sign in to look round the Market.");
    public static readonly LocaleText SignIn = "Market.SignIn".AsLocale("Sign in");
    public static readonly LocaleText EmptyAvatars = "Market.Empty.Avatars".AsLocale("No avatars here yet. Make one and publish it from your inventory, yours could be the first.");
    public static readonly LocaleText EmptyAccessories = "Market.Empty.Accessories".AsLocale("No accessories here yet. Publish one from your inventory and be the first.");
    public static readonly LocaleText EmptyObjects = "Market.Empty.Objects".AsLocale("No objects here yet. Publish one from your inventory and be the first.");

    public static readonly LocaleText MyStore = "Market.MyStore".AsLocale("My store");
    public static readonly LocaleText Free = "Market.Free".AsLocale("Free");
    public static readonly LocaleText Owned = "Market.Owned".AsLocale("Got it");
    public static LocaleText Gets(long count, string shown) => "Market.Gets".AsLocale("{1} {0, plural, one {person got this} other {people got this}}", count, shown);
    public static LocaleText Price(string amount, in LocaleText coins) => "Market.Price".AsLocale("{0} {1}", amount, coins);

    public static readonly LocaleText Get = "Market.Item.Get".AsLocale("Get it");
    public static readonly LocaleText GetNote = "Market.Item.Get.Note".AsLocale("Free. It goes into your inventory, in Market");
    public static readonly LocaleText Getting = "Market.Item.Getting".AsLocale("Getting it...");
    public static readonly LocaleText Equip = "Market.Item.Equip".AsLocale("Equip");
    public static readonly LocaleText HaveNote = "Market.Item.Have.Note".AsLocale("It's in your inventory, in Market");
    public static readonly LocaleText Update = "Market.Item.Update".AsLocale("Get the new version");
    public static LocaleText UpdateNote(int now, int have) => "Market.Item.Update.Note".AsLocale("Version {0} is out, you have version {1}", now, have);
    public static readonly LocaleText OpenInventory = "Market.Item.Inventory".AsLocale("Open inventory");
    public static readonly LocaleText Spin = "Market.Item.Spin".AsLocale("Drag to turn it");
    public static LocaleText Try(int days) => "Market.Item.Try".AsLocale("{0, plural, one {Try on for # day} other {Try on for # days}}", days);
    public static readonly LocaleText PaidLater = "Market.Item.PaidLater".AsLocale("Paid items open later");
    public static readonly LocaleText PaidLaterLine = "Market.Item.PaidLater.Line".AsLocale("Trying on and buying start once paid items open. Until then it can only be looked at.");
    public static readonly LocaleText LockedParts = "Market.Item.Lock.Parts".AsLocale("Locked: you can wear it and add your own accessories. It can't be exported.");
    public static readonly LocaleText LockedWear = "Market.Item.Lock.Wear".AsLocale("Locked: you can wear it. It can't be changed or exported.");
    public static readonly LocaleText LockedThing = "Market.Item.Lock.Thing".AsLocale("Locked: you can use it and keep it. It can't be changed or exported.");
    public static readonly LocaleText OpenLock = "Market.Item.Lock.Open".AsLocale("Open: your copy is yours to change, save and export.");
    public static LocaleText Version(int version, string when) => "Market.Item.Version".AsLocale("Version {0}, updated {1}", version, when);
    public static LocaleText Facts(string version, string size) => "Market.Item.Facts".AsLocale("{0} · {1}", version, size);
    public static readonly LocaleText Gone = "Market.Item.Gone".AsLocale("This item isn't on the Market any more.");

    public static readonly LocaleText StoreEdit = "Market.Store.Edit".AsLocale("Edit store");
    public static LocaleText StoreListed(int count) => "Market.Store.Listed".AsLocale("{0, plural, one {# item} other {# items}}", count);
    public static LocaleText StoreSince(string when) => "Market.Store.Since".AsLocale("Open since {0}", when);
    public static readonly LocaleText StoreAll = "Market.Store.All".AsLocale("All");
    public static readonly LocaleText StoreEmpty = "Market.Store.Empty".AsLocale("Nothing is listed here yet.");
    public static readonly LocaleText StoreYours = "Market.Store.Yours".AsLocale("Your store, as everyone sees it");

    public static readonly LocaleText CoinsLine = "Market.Coins.Line".AsLocale("Your balance and everything that changed it");
    public static readonly LocaleText Balance = "Market.Coins.Balance".AsLocale("Your balance");
    public static LocaleText NotYet(in LocaleText coins) => "Market.Coins.NotYet".AsLocale("{0} can't be bought yet", coins);
    public static readonly LocaleText NotYetLine = "Market.Coins.NotYet.Line".AsLocale("Once they can, they pay for paid items here. Everything on the Market is free for now.");
    public static readonly LocaleText History = "Market.Coins.History".AsLocale("History");
    public static readonly LocaleText HistoryEmpty = "Market.Coins.History.Empty".AsLocale("Nothing has come in or gone out yet.");
    public static LocaleText Tip(in LocaleText coins, string amount) => "Market.Coins.Tip".AsLocale("{0}: {1}", coins, amount);
    public static readonly LocaleText KindGrant = "Market.Coins.Kind.Grant".AsLocale("From the Lumora team");
    public static readonly LocaleText KindSpend = "Market.Coins.Kind.Spend".AsLocale("Spent");
    public static readonly LocaleText KindRefund = "Market.Coins.Kind.Refund".AsLocale("Refunded");
    public static readonly LocaleText KindPurchase = "Market.Coins.Kind.Purchase".AsLocale("Bought");
    public static readonly LocaleText KindPayout = "Market.Coins.Kind.Payout".AsLocale("Paid out");
    public static LocaleText After(string amount) => "Market.Coins.After".AsLocale("{0} after", amount);
}
