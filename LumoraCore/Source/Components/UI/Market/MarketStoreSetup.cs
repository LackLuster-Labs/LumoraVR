// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Market;

// the first step before anything can be published: a handle and a name, the rest can wait
internal sealed class MarketStoreSetup : MarketSheet
{
    public static readonly LocaleText MadeWord = "Market.Setup.Made".AsLocale("{0} is open. Everything you publish goes on it.");
    private static readonly LocaleText Intro = "Market.Setup.Intro".AsLocale("Your store holds everything you publish. People reach it from your profile and from each item. You can change all of this later.");
    private static readonly LocaleText PictureLabel = "Market.Setup.Picture".AsLocale("Store picture, optional");
    private static readonly LocaleText Make = "Market.Setup.Button".AsLocale("Make my store");
    private static readonly LocaleText Making = "Market.Setup.Making".AsLocale("Making your store…");

    public Action<MarketStore>? Made;

    private readonly BigAction _make;
    private readonly MarketStoreFields _fields;
    private bool _busy;
    private int _ticket;

    public MarketStoreFields Fields => _fields;

    public MarketStoreSetup(MarketScreen screen, Dashboard dash, Slot host) : base(screen, dash, host, "MarketSetup")
    {
        _make = AddButton("market", Make, Hue, BigAction.Look.Main, MakePressed);
        _fields = new MarketStoreFields(this, () => Screen, RebuildSoon);
    }

    public void Open()
    {
        _ticket++;
        _busy = false;
        _fields.Clear();
        Hush();
        if (!Root.ActiveSelf.Value)
            Show();
        Rebuild();
    }

    protected override void Compose()
    {
        Rows.AddRoot(new MarketNotice("intro", Intro) { Icon = "market", Ink = Hue });
        _fields.Compose(Rows, PictureLabel, null, ChoosePicture, null, () => PickPicture(hash => _fields.PictureHash = hash));
        ComposePicker();
    }

    private void MakePressed()
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        if (!_fields.Valid(out var why))
        {
            Say(why, DashTheme.Warning);
            return;
        }
        _busy = true;
        Say(Making, DashTheme.TextDim);
        int ticket = _ticket;
        var draft = _fields.Draft();
        Screen.StartTask(async () =>
        {
            var made = await client.SaveMyMarketStore(draft);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _busy = false;
            if (made.Failed || made.Data == null)
            {
                Say(MarketWords.Problem(made.Error, made.Message), DashTheme.Warning);
                return;
            }
            Made?.Invoke(made.Data);
        });
    }
}
