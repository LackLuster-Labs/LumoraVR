// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Market;

// the rows a store is made of, shared by the first step and the details tab. the handle is checked against the service
// once typing stops, a free one says so before the save does
internal sealed class MarketStoreFields
{
    private const float CheckAfter = 0.6f;

    public static readonly LocaleText HandleLabel = "Market.Setup.Handle".AsLocale("Handle");
    private static readonly LocaleText HandleHint = "Market.Setup.Handle.Hint".AsLocale("Your store's address. 3 to 24 small letters, digits, dashes or underscores");
    private static readonly LocaleText HandleFree = "Market.Setup.Handle.Free".AsLocale("@{0} is free");
    private static readonly LocaleText HandleMine = "Market.Setup.Handle.Mine".AsLocale("@{0} is your store's");
    private static readonly LocaleText HandleTaken = "Market.Setup.Handle.Taken".AsLocale("@{0} is taken, try another");
    private static readonly LocaleText HandleChecking = "Market.Setup.Handle.Checking".AsLocale("Looking for @{0}…");
    private static readonly LocaleText HandleBad = "Market.Setup.Handle.Bad".AsLocale("Only small letters, digits, dashes and underscores, 3 to 24 of them");
    private static readonly LocaleText HandleReserved = "Market.Setup.Handle.Reserved".AsLocale("@{0} is kept for Lumora, try another");
    private static readonly LocaleText NameLabel = "Market.Setup.Name".AsLocale("Store name");
    private static readonly LocaleText NameHint = "Market.Setup.Name.Hint".AsLocale("What people see on your store and on everything you publish");
    private static readonly LocaleText AboutLabel = "Market.Setup.About".AsLocale("About");
    private static readonly LocaleText AboutHint = "Market.Setup.About.Hint".AsLocale("What do you make? People read this on your store.");
    private static readonly LocaleText NeedsName = "Market.Setup.NeedsName".AsLocale("Give your store a name.");

    // words the service refuses as a handle, checked here too so nobody waits for a no
    private static readonly string[] Reserved = { "lumora", "staff", "admin", "support", "market", "official", "help", "mine", "new", "popular" };

    public enum Check
    {
        None,
        Bad,
        Reserved,
        Looking,
        Free,
        Mine,
        Taken,
    }

    private readonly MarketSheet _sheet;
    private readonly Func<ISheetHost> _host;
    private readonly Action _changed;
    private string _handle = string.Empty;
    private string _name = string.Empty;
    private string _about = string.Empty;
    private string? _picture;
    private string? _banner;
    private string _ownId = string.Empty;
    private string _ownHandle = string.Empty;
    private Check _check;
    private int _asked;

    public Check HandleState => _check;
    public string? PictureHash { get => _picture; set => _picture = value; }
    public string? BannerHash { get => _banner; set => _banner = value; }

    public MarketStoreFields(MarketSheet sheet, Func<ISheetHost> host, Action changed)
    {
        _sheet = sheet;
        _host = host;
        _changed = changed;
    }

    public void From(MarketStore store)
    {
        _ownId = store.Id;
        _ownHandle = _handle = store.Handle;
        _name = store.Name;
        _about = store.About;
        _picture = store.PictureHash;
        _banner = store.BannerHash;
        _check = Check.Mine;
    }

    public void Clear()
    {
        _ownId = _ownHandle = _handle = _name = _about = string.Empty;
        _picture = _banner = null;
        _check = Check.None;
        _asked++;
    }

    // the banner only once the store exists, the first step asks for as little as it can
    public void Compose(ListingItemSource rows, in LocaleText pictureLabel, in LocaleText? bannerLabel, in LocaleText choosePicture, in LocaleText? chooseBanner,
        Action? pickPicture = null, Action? pickBanner = null)
    {
        var picture = new SheetPicture("storepicture", pictureLabel) { Read = () => Entry("store-picture", _picture), Detail = pictureLabel.Resolve() };
        picture.Buttons.Add((choosePicture, "image", pickPicture ?? (() => { })));
        rows.AddRoot(picture);
        if (bannerLabel is { } banner && chooseBanner is { } choose)
        {
            var row = new SheetPicture("storebanner", banner) { Read = () => Entry("store-banner", _banner), Detail = banner.Resolve() };
            row.Buttons.Add((choose, "image", pickBanner ?? (() => { })));
            rows.AddRoot(row);
        }
        rows.AddRoot(new ListingTextField("storename", NameLabel) { Read = () => _name, Write = text => { _name = (text ?? string.Empty).Trim(); _changed(); }, Placeholder = string.Empty, MaxLength = 48, DetailText = NameHint });
        rows.AddRoot(new ListingTextField("handle", HandleLabel)
        {
            Read = () => _handle, Write = TypeHandle, Placeholder = "your-name", MaxLength = MarketLimits.HandleMax, DetailText = LocaleText.Plain(HandleLine()),
        });
        rows.AddRoot(new SheetArea("about", AboutLabel)
        {
            Read = () => _about, Write = text => _about = text ?? string.Empty, Placeholder = AboutHint, MaxLength = MarketLimits.AboutMax, Tall = 76f,
        });
    }

    private QuickWorldEntry Entry(string key, string? hash) => new() { Key = key, Name = _name.Length > 0 ? _name : _handle, PictureHash = hash, Icon = "market" };

    public string HandleLine() => _check switch
    {
        Check.Bad => HandleBad.Resolve(),
        Check.Reserved => HandleReserved.WithArgs(_handle).Resolve(),
        Check.Looking => HandleChecking.WithArgs(_handle).Resolve(),
        Check.Free => HandleFree.WithArgs(_handle).Resolve(),
        Check.Mine => HandleMine.WithArgs(_handle).Resolve(),
        Check.Taken => HandleTaken.WithArgs(_handle).Resolve(),
        _ => HandleHint.Resolve(),
    };

    public static bool GoodHandle(string handle)
        => handle.Length >= MarketLimits.HandleMin && handle.Length <= MarketLimits.HandleMax
            && handle.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    private void TypeHandle(string typed)
    {
        _handle = (typed ?? string.Empty).Trim().TrimStart('@').ToLowerInvariant();
        int asked = ++_asked;
        if (_handle.Length == 0)
            _check = Check.None;
        else if (!GoodHandle(_handle))
            _check = Check.Bad;
        else if (Reserved.Contains(_handle))
            _check = Check.Reserved;
        else if (_handle == _ownHandle && _ownId.Length > 0)
            _check = Check.Mine;
        else
        {
            _check = Check.Looking;
            var host = _host();
            string handle = _handle;
            host.World?.RunInSeconds(CheckAfter, () =>
            {
                if (asked != _asked || Engine.Current?.CDNClient is not { } client)
                    return;
                host.StartTask(async () =>
                {
                    var found = await client.GetMarketStore(handle);
                    await WorldContext.ToWorld();
                    if (asked != _asked)
                        return;
                    // a store that answers is somebody's, a 404 is free. anything else stays unknown and the save decides
                    _check = found.Success ? (found.Data?.Id == _ownId ? Check.Mine : Check.Taken)
                        : found.Status == System.Net.HttpStatusCode.NotFound ? Check.Free : Check.None;
                    _changed();
                });
            });
        }
        _changed();
    }

    // shown before the press, the service checks it all again
    public bool Valid(out string why)
    {
        why = string.Empty;
        if (_name.Length == 0)
            why = NeedsName.Resolve();
        else if (_check is Check.Bad or Check.Reserved or Check.Taken || !GoodHandle(_handle))
            why = HandleLine();
        return why.Length == 0;
    }

    public MarketStoreDraft Draft() => new()
    {
        Handle = _handle, Name = _name, About = _about.Trim(), PictureHash = _picture, BannerHash = _banner,
    };
}
