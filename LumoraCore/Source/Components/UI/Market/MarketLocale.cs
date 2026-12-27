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
    public static readonly LocaleText Shaders = "Market.Kind.Shaders".AsLocale("Shaders");
    public static readonly LocaleText Materials = "Market.Kind.Materials".AsLocale("Materials");
    public static readonly LocaleText Tools = "Market.Kind.Tools".AsLocale("Tools");
    public static readonly LocaleText Scripts = "Market.Kind.Scripts".AsLocale("Scripts");
    public static readonly LocaleText Audio = "Market.Kind.Audio".AsLocale("Audio");
    public static readonly LocaleText ShadersLine = "Market.Kind.Shaders.Line".AsLocale("Material orbs, each with a shader of its own");
    public static readonly LocaleText MaterialsLine = "Market.Kind.Materials.Line".AsLocale("Material orbs to paint your things with");
    public static readonly LocaleText ToolsLine = "Market.Kind.Tools.Line".AsLocale("Things to equip and use");
    public static readonly LocaleText ScriptsLine = "Market.Kind.Scripts.Line".AsLocale("Packed Loom graphs that make things happen");
    public static readonly LocaleText AudioLine = "Market.Kind.Audio.Line".AsLocale("Sounds and music on audio orbs");
    public static readonly LocaleText Shader = "Market.Kind.Shader".AsLocale("Shader");
    public static readonly LocaleText Material = "Market.Kind.Material".AsLocale("Material");
    public static readonly LocaleText Tool = "Market.Kind.Tool".AsLocale("Tool");
    public static readonly LocaleText Script = "Market.Kind.Script".AsLocale("Script");
    public static LocaleText AudioOne => Audio;

    public static readonly LocaleText SearchAt = "Market.Search.At".AsLocale("Search the Market, @ for stores");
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
    public static readonly LocaleText EmptyShaders = "Market.Empty.Shaders".AsLocale("No shaders here yet. Publish one from your inventory and be the first.");
    public static readonly LocaleText EmptyMaterials = "Market.Empty.Materials".AsLocale("No materials here yet. Publish one from your inventory and be the first.");
    public static readonly LocaleText EmptyTools = "Market.Empty.Tools".AsLocale("No tools here yet. Publish one from your inventory and be the first.");
    public static readonly LocaleText EmptyScripts = "Market.Empty.Scripts".AsLocale("No scripts here yet. Publish one from your inventory and be the first.");
    public static readonly LocaleText EmptyAudio = "Market.Empty.Audio".AsLocale("No audio here yet. Publish some from your inventory and be the first.");

    public static readonly LocaleText Stores = "Market.Stores".AsLocale("Stores");
    public static readonly LocaleText StoresLine = "Market.Stores.Line".AsLocale("Everyone who has something up on the Market");
    public static readonly LocaleText StoresSearch = "Market.Stores.Search".AsLocale("Search stores");
    public static readonly LocaleText StoresNewest = "Market.Stores.Sort.New".AsLocale("Newest");
    public static readonly LocaleText StoresPopular = "Market.Stores.Sort.Popular".AsLocale("Popular");
    public static readonly LocaleText StoresName = "Market.Stores.Sort.Name".AsLocale("A to Z");
    public static readonly LocaleText StoresFound = "Market.Stores.Found.Line".AsLocale("Looked through store names and handles");
    public static LocaleText StoresNone(string text) => "Market.Stores.None".AsLocale("No store matches \"{0}\".", text);
    public static readonly LocaleText StoresEmpty = "Market.Stores.Empty".AsLocale("No store has anything up yet.");
    public static LocaleText StoreGets(long count, string shown) => "Market.Stores.Gets".AsLocale("{1} {0, plural, one {get} other {gets}}", count, shown);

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
    public static readonly LocaleText StoreSearch = "Market.Store.Search".AsLocale("Search this store");
    public static LocaleText StoreNoResults(string text) => "Market.Store.NoResults".AsLocale("Nothing in this store matches \"{0}\".", text);

    public static readonly LocaleText ReviewWaiting = "Market.Review.Waiting".AsLocale("Waiting for review");
    public static readonly LocaleText ReviewLive = "Market.Review.Live".AsLocale("Live");
    public static readonly LocaleText ReviewChanges = "Market.Review.Changes".AsLocale("Live, changes waiting");
    public static readonly LocaleText ReviewRejected = "Market.Review.Rejected".AsLocale("Not approved");
    public static readonly LocaleText ReviewWithdrawn = "Market.Review.Withdrawn".AsLocale("Withdrawn");
    public static LocaleText ReviewWaitingLine(string ago) => "Market.Review.Waiting.Line".AsLocale("Sent {0}. It goes up once a moderator has looked at it.", ago);
    public static LocaleText ReviewChangesLine(string ago) => "Market.Review.Changes.Line".AsLocale("Changes sent {0}. Everyone sees what's up now until a moderator has looked at them.", ago);
    public static LocaleText ReviewWithdrawnLine(string ago) => "Market.Review.Withdrawn.Line".AsLocale("You took it back {0}. Nobody sees it until it's sent again.", ago);
    public static readonly LocaleText ReviewChangesRejected = "Market.Review.Changes.Rejected".AsLocale("Changes not approved");
    public static LocaleText ReviewChangesWhy(string why) => "Market.Review.Changes.Why".AsLocale("Changes not approved. {0}", why);
    public static readonly LocaleText ReviewKept = "Market.Review.Changes.Kept".AsLocale("Everyone still sees what was up before.");
    public static LocaleText ReviewNote(string note) => "Market.Review.Note".AsLocale("From the moderator: {0}", note);
    public static readonly LocaleText ReasonRules = "Market.Review.Reason.Rules".AsLocale("It breaks the Market rules.");
    public static readonly LocaleText ReasonStolen = "Market.Review.Reason.Stolen".AsLocale("It isn't yours to share.");
    public static readonly LocaleText ReasonMature = "Market.Review.Reason.Mature".AsLocale("It's mature but isn't marked Mature.");
    public static readonly LocaleText ReasonBroken = "Market.Review.Reason.Broken".AsLocale("It doesn't work or won't load.");
    public static readonly LocaleText ReasonMisleading = "Market.Review.Reason.Misleading".AsLocale("The picture or words don't match it.");
    public static readonly LocaleText ReasonOther = "Market.Review.Reason.Other".AsLocale("Something else, nothing more was said.");
    public static readonly LocaleText Withdraw = "Market.Review.Withdraw".AsLocale("Withdraw");
    public static LocaleText Withdrawn(string name) => "Market.Review.DidWithdraw".AsLocale("\"{0}\" is taken back from review.", name);
    public static readonly LocaleText ReviewWaitingCard = "Market.Review.Waiting.Card".AsLocale("It goes up once a moderator has looked at it. Until then only you can open this page.");
    public static readonly LocaleText ReviewChangesCard = "Market.Review.Changes.Card".AsLocale("Your changes go up once a moderator has looked at them. Until then everyone sees what's up now.");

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
