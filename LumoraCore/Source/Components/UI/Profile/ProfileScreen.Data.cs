// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Social;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class ProfileScreen
{
    // error codes PUT /api/user/me/profile answers with
    public const string SupporterPerkError = "supporter-perk";
    public const string PictureCheckError = "picture-check";
    public const string LookLockedError = "look-locked";
    public const string BadgeNotYoursError = "badge-not-yours";
    public const string BadgeFixedError = "badge-fixed";
    public const string EffectLockedError = "effect-locked";

    public static readonly Uri PatreonPage = new("https://www.patreon.com/LumoraVR");

    private readonly ProfileDraft _draft = new();
    private ProfileInfo? _saved;
    private bool _seeded;
    private bool _loading;
    private bool _saving;
    private int _asks;
    private string? _notice;
    private color _noticeTint = DashTheme.Positive;
    private bool _perkShown;

    internal ProfileInfo? Saved => _saved;
    internal ProfileDraft Draft => _draft;
    internal bool Unsaved => _saved != null && _seeded && _draft.Moved(_saved);

    private async void Load()
    {
        var social = Social;
        string? self = social?.SelfId;
        if (social == null || string.IsNullOrEmpty(self))
        {
            _saved = null;
            _seeded = false;
            _paint = true;
            return;
        }
        int ask = ++_asks;
        _loading = _saved == null;
        _paint = true;
        ApiResponse<ProfileInfo>? answer = null;
        try
        {
            answer = await social.GetProfileAsync(self!);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"ProfileScreen: reading your profile failed - {ex.Message}");
        }
        World?.RunInUpdates(0, () =>
        {
            if (IsDestroyed || ask != _asks)
                return;
            _loading = false;
            if (answer is { Success: true, Data: { } profile } && profile.Id == Social?.SelfId)
            {
                bool keep = _seeded && _saved != null && _draft.Moved(_saved);
                _saved = profile;
                if (!keep)
                    Seed();
            }
            else if (_saved == null)
            {
                Say(string.IsNullOrWhiteSpace(answer?.Message) ? PeopleLocale.LoadFailed.Resolve() : answer!.Message!, DashTheme.Warning);
            }
            _paint = true;
        });
    }

    private void Seed()
    {
        if (_saved == null)
            return;
        _draft.From(_saved, Social?.OwnStatusMode);
        _seeded = true;
        if (_statusField != null && !_statusField.IsFocused)
            _statusField.Text.Value = _draft.StatusText;
        if (_bioField != null && !_bioField.IsFocused)
            _bioField.Text.Value = _draft.Bio;
        if (_pronounsField != null && !_pronounsField.IsFocused)
            _pronounsField.Text.Value = _draft.Pronouns;
    }

    // a new change makes the last thing said old news
    private void Touched()
    {
        _notice = null;
        _paint = true;
    }

    private void Say(string words, in color tint)
    {
        _notice = words;
        _noticeTint = tint;
        _paint = true;
    }

    // PAINTING, every widget from the draft and the copy the service sent

    private void Paint()
    {
        bool signedIn = !string.IsNullOrEmpty(Social?.SelfId);
        bool ready = signedIn && _saved != null && _seeded;
        ListingStyle.SetActive(_paneHost!, ready && !Picking);
        ListingStyle.SetActive(_note!, !ready && !Picking);
        if (!ready)
            ListingStyle.SetText(_noteText!, !signedIn ? ProfileLocale.SignedOut.Resolve() : _loading ? PeopleLocale.Loading.Resolve() : _notice ?? PeopleLocale.LoadFailed.Resolve());
        PaintFoot(ready);
        PaintPreview();
        if (!ready)
            return;
        PaintPictures();
        PaintColours();
        PaintEffects();
        PaintAbout();
        PaintBadges();
        _privacy?.Set(_draft.Privacy == null ? -1 : Array.IndexOf(ProfileDraft.Privacies, _draft.Privacy));
        PaintSupport();
    }

    private void PaintFoot(bool ready)
    {
        bool unsaved = ready && _draft.Moved(_saved!);
        string words;
        color tint;
        if (_saving)
            (words, tint) = (ProfileLocale.Saving.Resolve(), DashTheme.TextDim);
        else if (_notice != null)
            (words, tint) = (_notice, _noticeTint);
        else if (unsaved)
            (words, tint) = (ProfileLocale.Unsaved.Resolve(), DashTheme.Warning);
        else
            (words, tint) = (string.Empty, DashTheme.TextDim);
        ListingStyle.SetText(_footText!, words);
        ListingStyle.SetTextColor(_footText!, tint);
        ListingStyle.SetActive(_footDot!.Slot, words.Length > 0);
        SettingsUI.SetFill(_footDot, tint);
        _saveButton?.SetAvailable(ready && unsaved && !_saving);
        _cancelButton?.SetAvailable(!_saving);
    }

    private void PaintPictures()
    {
        bool moving = _saved!.AnimatedPictures;
        string name = _saved.Username;
        var tint = PeopleFormat.NameColor(ColourOfDraft());
        _editFace?.Bind(_saved.Id, name, _draft.Avatar, moving, null);
        _editBanner?.Bind(_draft.Banner, tint, moving);
        ListingStyle.SetText(_pictureState!, _draft.AvatarPicked ? (moving ? PeopleLocale.PicturePicked : PeopleLocale.AnimatedPicked).Resolve()
            : string.IsNullOrEmpty(_draft.Avatar) ? PeopleLocale.PictureNone.Resolve() : string.Empty);
        ListingStyle.SetText(_bannerState!, _draft.BannerPicked ? (moving ? PeopleLocale.PicturePicked : PeopleLocale.AnimatedPicked).Resolve()
            : string.IsNullOrEmpty(_draft.Banner) ? PeopleLocale.BannerNone.Resolve() : string.Empty);
        ListingStyle.SetActive(_perk!, _perkShown);
    }

    // the colour the draft would show, the saved one when nothing was picked
    private string? ColourOfDraft()
    {
        if (_saved == null)
            return null;
        if (_draft.NameLook != null && _saved.Looks?.Find(l => l.Key == _draft.NameLook) is { } look && look.State != NameLookStates.Locked)
            return look.Color;
        return _saved.NameColor;
    }

    private void PaintColours()
    {
        var looks = _saved!.Looks ?? new List<NameLookInfo>();
        ListingStyle.SetActive(_coloursMissing!.Slot, looks.Count == 0);
        bool grew = false;
        while (_swatches.Count < looks.Count)
        {
            _swatches.Add(new ProfileSwatch(_dashboard!, _colours!, "Swatch" + _swatches.Count, PressSwatch));
            grew = true;
        }
        string? picked = _draft.NameLook ?? FindByColour(looks, _saved.NameColor);
        for (int i = 0; i < _swatches.Count; i++)
        {
            bool used = i < looks.Count;
            if (_swatches[i].Slot.ActiveSelf.Value != used)
            {
                _swatches[i].Slot.ActiveSelf.Value = used;
                grew = true;
            }
            if (!used)
                continue;
            var look = looks[i];
            string name = look.Tier == null ? ProfileLocale.White.Resolve() : look.Name;
            _swatches[i].Bind(look, name, look.Key == picked);
        }
        if (grew)
            LayColours();
    }

    private void PaintEffects()
    {
        var effects = _saved!.Effects;
        bool any = effects != null && effects.Count > 0;
        ListingStyle.SetActive(_effectHead!.Slot, any);
        ListingStyle.SetActive(_effectRow!, any);
        ListingStyle.SetActive(_effectNote!.Slot, any);
        if (!any)
            return;
        _effectNone!.Set(ProfileLocale.EffectNone, "close", _draft.Effect.Length == 0 ? BigAction.Look.Main : BigAction.Look.Plain);
        while (_effectButtons.Count < effects!.Count)
        {
            int index = _effectButtons.Count;
            _effectButtons.Add(Button(_effectRow!, "Effect" + index, "star", ProfileLocale.EffectSnowfall, DashTheme.IconTeal, BigAction.Look.Plain, () => PressEffect(index), 150f));
        }
        bool lockedAny = false;
        for (int i = 0; i < _effectButtons.Count; i++)
        {
            bool used = i < effects.Count;
            ListingStyle.SetActive(_effectButtons[i].Slot, used);
            if (!used)
                continue;
            var effect = effects[i];
            bool owned = effect.State == NameLookStates.Owned;
            lockedAny |= !owned;
            string id = IdOfEffect(effect.Key);
            _effectButtons[i].Set(EffectWord(id, effect.Name), owned ? "star" : "lock", owned && _draft.Effect == id ? BigAction.Look.Main : BigAction.Look.Plain);
        }
        ListingStyle.SetText(_effectNote, (lockedAny ? ProfileLocale.EffectDecember : ProfileLocale.EffectNote).Resolve());
    }

    private static string IdOfEffect(string key) => key.StartsWith("effect.", StringComparison.Ordinal) ? key["effect.".Length..] : key;

    private static LocaleText EffectWord(string id, string name)
        => id == NameplateEffects.Snowfall ? ProfileLocale.EffectSnowfall : LocaleText.Plain(name);

    private void PressEffect(int index)
    {
        var effects = _saved?.Effects;
        if (effects == null || index < 0 || index >= effects.Count)
            return;
        if (effects[index].State != NameLookStates.Owned)
        {
            Say(ProfileLocale.EffectDecember.Resolve(), DashTheme.TextDim);
            return;
        }
        _draft.Effect = IdOfEffect(effects[index].Key);
        Touched();
    }

    // an account that never picked still wears a colour, ring the one it matches
    private static string? FindByColour(List<NameLookInfo> looks, string? hex)
    {
        foreach (var look in looks)
        {
            if (string.Equals(look.Color, hex, StringComparison.OrdinalIgnoreCase) && look.State != NameLookStates.Locked)
                return look.Key;
        }
        return null;
    }

    private void PaintAbout()
    {
        _modes?.Set(Array.IndexOf(ProfileDraft.Modes, _draft.Mode));
        var render = string.IsNullOrWhiteSpace(_draft.Bio) ? BioRender.Empty : BioMarkdown.Render(_draft.Bio, PeopleFormat.BioInks);
        bool any = !string.IsNullOrWhiteSpace(render.Plain);
        if (_bioReads!.RichText.Value != any)
            _bioReads.RichText.Value = any;
        ListingStyle.SetText(_bioReads, any ? render.Rich : PeopleLocale.PreviewEmpty.Resolve());
        ListingStyle.SetTextColor(_bioReads, any ? DashTheme.Text : DashTheme.TextMuted);

        for (int i = 0; i < System.Math.Max(_draft.Languages.Count, _languageChips.Count); i++)
        {
            if (i >= _languageChips.Count)
            {
                int index = i;
                var (slot, word) = LanguageChip(_languageRow!, "Language" + i, string.Empty, () => RemoveLanguage(index));
                _languageChips.Add((slot, word, string.Empty));
            }
            bool used = i < _draft.Languages.Count;
            ListingStyle.SetActive(_languageChips[i].Slot, used);
            if (!used)
                continue;
            string code = _draft.Languages[i];
            if (_languageChips[i].Code == code)
                continue;
            string label = PeopleFormat.LanguageNames(new List<string> { code }) + "  ×";
            ListingStyle.SetText(_languageChips[i].Word, label);
            var size = _languageChips[i].Slot.GetComponent<Helio.UI.Layout.LayoutElement>()!;
            size.MinWidth.Value = size.PreferredWidth.Value = BigAction.Letters(label) + 26f;
            _languageChips[i] = (_languageChips[i].Slot, _languageChips[i].Word, code);
        }
        ListingStyle.SetActive(_languageAdd!, _draft.Languages.Count < SocialLimits.LanguagesMax);
        string hint = _draft.Languages.Count >= SocialLimits.LanguagesMax ? PeopleLocale.LanguagesFull.Resolve() : string.Empty;
        ListingStyle.SetText(_languagesHint!, hint);
        ListingStyle.SetActive(_languagesHint!.Slot, hint.Length > 0);

        string? their = PeopleFormat.TheirTime(_draft.Zone);
        ListingStyle.SetText(_zoneText!, string.IsNullOrEmpty(_draft.Zone) ? PeopleLocale.FactNone.Resolve()
            : their != null ? _draft.Zone + "  (" + their + ")" : _draft.Zone);
    }

    private void PaintBadges()
    {
        var shown = _saved!.ShownBadges;
        var earned = _saved.EarnedBadges ?? new List<ProfileBadgeInfo>();
        var lumora = shown.FindAll(b => b.IsLumora);
        ListingStyle.SetActive(_lumoraHead!.Slot, lumora.Count > 0);
        ListingStyle.SetActive(_lumoraRows!, lumora.Count > 0);
        Fill(_lumoraRows!, _lumoraBadges, lumora, _ => true, open: false);

        var picks = _draft.Shown ?? ProfileDraft.ShownOf(_saved);
        bool open = picks.Count < ProfileBadgeKinds.Picked;
        Fill(_earnedRows!, _earnedBadges, earned, badge => picks.Contains(badge.Key), open);
        ListingStyle.SetActive(_earnedRows!, earned.Count > 0);
        ListingStyle.SetActive(_badgesNone!.Slot, earned.Count == 0);
        ListingStyle.SetActive(_badgesFull!.Slot, !open && earned.Count > ProfileBadgeKinds.Picked);
        ListingStyle.SetText(_pickedCount!, earned.Count == 0 ? string.Empty : ProfileLocale.BadgesCount(picks.Count, ProfileBadgeKinds.Picked).Resolve());
    }

    private void Fill(Slot rows, List<ProfileBadgeRow> made, List<ProfileBadgeInfo> badges, Func<ProfileBadgeInfo, bool> on, bool open)
    {
        while (made.Count < badges.Count)
            made.Add(new ProfileBadgeRow(_dashboard!, rows, "Badge" + made.Count, ToggleBadge));
        for (int i = 0; i < made.Count; i++)
        {
            bool used = i < badges.Count;
            ListingStyle.SetActive(made[i].Slot, used);
            if (used)
                made[i].Bind(badges[i], on(badges[i]), open);
        }
    }

    private void PaintSupport()
    {
        string? tier = _saved!.SupporterTier;
        bool supporter = !string.IsNullOrEmpty(tier);
        ListingStyle.SetText(_tierName!, supporter ? tier! : ProfileLocale.SupportNone.Resolve());
        ListingStyle.SetTextColor(_tierName!, supporter ? PeopleFormat.ParseColor(_saved.SupporterColor, DashTheme.Text) : DashTheme.TextDim);
        ListingStyle.SetText(_giveColours!, "•  " + (supporter ? ProfileLocale.SupportColours(tier!) : ProfileLocale.SupportColoursNone).Resolve());
        ListingStyle.SetText(_givePictures!, "•  " + (_saved.AnimatedPictures ? ProfileLocale.SupportPictures : ProfileLocale.SupportPicturesNone).Resolve());
        ListingStyle.SetText(_giveBadge!, supporter ? "•  " + ProfileLocale.SupportBadge(tier!).Resolve() : string.Empty);
        ListingStyle.SetActive(_giveBadge!.Slot, supporter);
        int owned = _saved.Looks?.FindAll(l => l.State == NameLookStates.Owned).Count ?? 0;
        ListingStyle.SetText(_giveOwned!, "•  " + ProfileLocale.SupportOwned(owned).Resolve());
        ListingStyle.SetActive(_giveOwned!.Slot, owned > 0);
    }

    // PRESSES

    private void PressSwatch(ProfileSwatch swatch)
    {
        if (swatch.Locked)
        {
            Say(ProfileLocale.LookNeeds(swatch.Look.Tier ?? swatch.Look.Name).Resolve(), DashTheme.TextDim);
            return;
        }
        _draft.NameLook = swatch.Look.Key;
        Touched();
    }

    private void ToggleBadge(ProfileBadgeRow row)
    {
        if (_saved == null || row.Badge.IsLumora)
            return;
        var picks = _draft.Shown ?? ProfileDraft.ShownOf(_saved);
        picks = new List<string>(picks);
        if (picks.Contains(row.Badge.Key))
            picks.Remove(row.Badge.Key);
        else if (picks.Count < ProfileBadgeKinds.Picked)
            picks.Add(row.Badge.Key);
        else
            return;
        _draft.Shown = picks;
        Touched();
    }

    private void ClearPicture(bool banner)
    {
        if (banner)
        {
            _draft.Banner = string.Empty;
            _draft.BannerPicked = false;
        }
        else
        {
            _draft.Avatar = string.Empty;
            _draft.AvatarPicked = false;
        }
        Touched();
    }

    private void RemoveLanguage(int index)
    {
        if (index >= 0 && index < _draft.Languages.Count)
            _draft.Languages.RemoveAt(index);
        Touched();
    }

    private void PickLanguage()
    {
        if (_draft.Languages.Count >= SocialLimits.LanguagesMax)
            return;
        var offered = new List<string>();
        var request = new ModalRequest
        {
            Title = PeopleLocale.PickLanguage,
            Invoker = Slot,
            SearchChoices = true,
            CloseOnChoice = true,
            CancelIndex = 0,
            ChoiceChanged = index =>
            {
                if (index < 0 || index >= offered.Count || IsDestroyed || _draft.Languages.Count >= SocialLimits.LanguagesMax)
                    return;
                if (!_draft.Languages.Contains(offered[index]))
                    _draft.Languages.Add(offered[index]);
                Touched();
            },
        };
        foreach (var (code, label) in PeopleFormat.Languages())
        {
            if (_draft.Languages.Contains(code))
                continue;
            offered.Add(code);
            request.AddChoice(label);
        }
        request.AddOption(PeopleLocale.Cancel);
        ModalHost.For(Slot)?.Open(request);
    }

    private void PickZone()
    {
        var zones = PeopleFormat.TimeZones();
        var request = new ModalRequest
        {
            Title = PeopleLocale.PickZone,
            Invoker = Slot,
            SearchChoices = true,
            CloseOnChoice = true,
            CancelIndex = 0,
            ChoiceChanged = index =>
            {
                if (index < 0 || index >= zones.Count || IsDestroyed)
                    return;
                _draft.Zone = zones[index].Id;
                Touched();
            },
        };
        for (int i = 0; i < zones.Count; i++)
        {
            request.AddChoice(zones[i].Label);
            if (string.Equals(zones[i].Id, _draft.Zone, StringComparison.Ordinal))
                request.SelectedChoice = i;
        }
        request.AddOption(PeopleLocale.Cancel);
        ModalHost.For(Slot)?.Open(request);
    }

    private void UseLocalZone()
    {
        var local = PeopleFormat.LocalZoneId();
        if (string.IsNullOrEmpty(local))
            return;
        _draft.Zone = local!;
        Touched();
    }

    // common sets plus none. a typed set stays in the box, picking one replaces it
    private void PickPronouns()
    {
        FlushTyping();
        var sets = Lumora.Core.Social.ProfilePronouns.Common;
        var request = new ModalRequest
        {
            Title = PeopleLocale.PickPronouns,
            Invoker = Slot,
            CloseOnChoice = true,
            CancelIndex = 0,
            ChoiceChanged = index =>
            {
                if (index < 0 || index > sets.Length || IsDestroyed)
                    return;
                _draft.Pronouns = index == 0 ? string.Empty : sets[index - 1];
                if (_pronounsField != null)
                    _pronounsField.Text.Value = _draft.Pronouns;
                Touched();
            },
        };
        request.AddChoice(PeopleLocale.PronounsClear.Resolve());
        for (int i = 0; i < sets.Length; i++)
        {
            request.AddChoice(sets[i]);
            if (string.Equals(sets[i], _draft.Pronouns, StringComparison.Ordinal))
                request.SelectedChoice = i + 1;
        }
        if (_draft.Pronouns.Length == 0)
            request.SelectedChoice = 0;
        request.AddOption(PeopleLocale.Cancel);
        ModalHost.For(Slot)?.Open(request);
    }

    // SAVE AND CANCEL

    private void CancelPressed()
    {
        FlushTyping();
        _notice = null;
        _perkShown = false;
        Seed();
        _paint = true;
        Close();
    }

    private async void Save()
    {
        var social = Social;
        var saved = _saved;
        if (social == null || saved == null || _saving)
            return;
        FlushTyping();
        string? pronouns = Lumora.Core.Social.ProfilePronouns.Normalize(_draft.Pronouns);
        if (pronouns == null)
        {
            Say(PeopleLocale.PronounsBad.Resolve(), DashTheme.Negative);
            return;
        }
        var update = _draft.ToUpdate(saved, pronouns);
        if (update == null)
        {
            Say(PeopleLocale.NothingChanged.Resolve(), DashTheme.TextDim);
            return;
        }

        _saving = true;
        _notice = null;
        _perkShown = false;
        _paint = true;
        var world = World;
        ApiResponse<ProfileInfo>? result = null;
        string? failure = null;
        try
        {
            result = await social.UpdateProfileAsync(update);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        world?.RunInUpdates(0, () =>
        {
            if (IsDestroyed)
                return;
            _saving = false;
            if (result is { Success: true, Data: { } profile })
            {
                _saved = profile;
                Seed();
                Say(ProfileLocale.Saved.Resolve(), DashTheme.Positive);
                return;
            }
            _perkShown = result?.Error == SupporterPerkError;
            Say(failure ?? RefusalOf(result), DashTheme.Negative);
        });
    }

    private static string RefusalOf(ApiResponse? result) => result?.Error switch
    {
        SupporterPerkError => PeopleLocale.AnimatedPerk.Resolve(),
        PictureCheckError => PeopleLocale.PictureCheck.Resolve(),
        LookLockedError => ProfileLocale.LookRefused.Resolve(),
        BadgeNotYoursError or BadgeFixedError => ProfileLocale.BadgeRefused.Resolve(),
        EffectLockedError => ProfileLocale.EffectRefused.Resolve(),
        _ => string.IsNullOrWhiteSpace(result?.Message) ? PeopleLocale.ActionFailed.Resolve() : result!.Message!,
    };
}
