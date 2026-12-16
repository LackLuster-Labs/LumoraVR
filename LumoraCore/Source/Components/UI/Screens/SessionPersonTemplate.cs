// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

// one person in the session, the arrow opens the rest under the row - xlinka
internal sealed class SessionPersonTemplate : ListingRowTemplate
{
    public const float RowHeight = 58f;
    private const float Face = 38f;
    private const float FaceLeft = 12f;
    private const float WordsLeft = FaceLeft + Face + 12f;
    private const float ButtonHeight = 32f;
    private const float Gap = 8f;
    private const float Edge = 12f;
    private const float VolumeWidth = 200f;
    private const float EarsWidth = 40f;
    // the volume moves into the opened part once the name would be squeezed by it
    private const float VolumeNeeds = 660f;
    private const float GroupWidth = 132f;
    private const float GroupBeside = 560f;
    private const float GroupLine = 20f;
    private const float FootRoom = 12f;

    private enum Deed
    {
        Consent,
        TakeBack,
        LetEdit,
        LetLook,
        StopLook,
        Mute,
        Silence,
        Respawn,
        Kick,
        Ban,
    }

    private const int DeedCount = (int)Deed.Ban + 1;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;
    private readonly SessionScreen _screen;
    private readonly List<(Deed Deed, LocaleText Word)> _scratch = new();

    public SessionPersonTemplate(Dashboard dash, SettingsFonts fonts, SessionScreen screen)
    {
        _dash = dash;
        _fonts = fonts;
        _screen = screen;
    }

    public SettingsRowFit? Fit { get; init; }

    public override float Height => RowHeight;
    public override bool Joined => true;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    private float Width => Fit is { Measured: true } ? Fit.Width : 900f;
    private bool VolumeOnRow => Width >= VolumeNeeds;

    public override float HeightFor(ListingItem item)
    {
        if (item.Tag is not User { IsDestroyed: false, IsLocal: false } user || !_screen.IsOpen(user))
            return RowHeight;
        float tall = RowHeight;
        if (!VolumeOnRow)
            tall += GroupHeight(1);
        tall += GroupHeight(Lines(Building(user)));
        int order = Lines(Order(user));
        return tall + (order > 0 ? GroupHeight(order) : 0f) + FootRoom - Gap;
    }

    // one button for letting them edit me, Let until they can and Stop after - xlinka
    private List<(Deed, LocaleText)> Building(User user)
    {
        _scratch.Clear();
        var me = user.World?.LocalUser;
        _scratch.Add((Deed.Consent, EditConsentLocale.AskLabel(SessionEditConsent.StateOf(me, user))));
        bool editsMe = SessionEditConsent.Allows(me, user);
        _scratch.Add(editsMe ? (Deed.TakeBack, EditConsentLocale.UsersTakeBack) : (Deed.LetEdit, EditConsentLocale.UsersLet));
        // looking is part of editing, so it goes once they can
        if (!editsMe)
            _scratch.Add(SessionEditConsent.ViewOnly(me, user) ? (Deed.StopLook, EditConsentLocale.UsersStopLook) : (Deed.LetLook, EditConsentLocale.UsersLetLook));
        return _scratch;
    }

    private List<(Deed, LocaleText)> Order(User user)
    {
        _scratch.Clear();
        if (_screen.CanAct(user, ModerationAct.Silence))
        {
            _scratch.Add((Deed.Mute, user.IsMuted.Value ? SessionLocale.Muted : SessionLocale.Mute));
            _scratch.Add((Deed.Silence, user.IsSilenced.Value ? SessionLocale.Silenced : SessionLocale.Silence));
        }
        if (_screen.CanAct(user, ModerationAct.Respawn))
            _scratch.Add((Deed.Respawn, SessionLocale.Respawn));
        if (_screen.CanAct(user, ModerationAct.Kick))
            _scratch.Add((Deed.Kick, PermissionLocale.Kick));
        if (_screen.CanAct(user, ModerationAct.Ban))
            _scratch.Add((Deed.Ban, SessionLocale.Ban));
        return _scratch;
    }

    private bool Beside => Width >= GroupBeside;
    private float GroupLeft => Beside ? WordsLeft + GroupWidth : WordsLeft;
    private float GroupRoom => Width - GroupLeft - Edge;

    private float GroupHeight(int lines) => (Beside ? 0f : GroupLine) + lines * ButtonHeight + (lines - 1) * Gap + Gap + 2f;

    private int Lines(List<(Deed Deed, LocaleText Word)> deeds)
    {
        int lines = deeds.Count == 0 ? 0 : 1;
        float used = 0f;
        foreach (var (_, word) in deeds)
        {
            float width = BigAction.WidthFor(word.Resolve());
            if (used > 0f && used + Gap + width > GroupRoom)
            {
                lines++;
                used = 0f;
            }
            used += (used > 0f ? Gap : 0f) + width;
        }
        return lines;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new PersonRow(this, builder, row);

    internal sealed class PersonRow : ListingRow
    {
        private readonly SessionPersonTemplate _owner;
        private readonly SessionScreen _screen;
        private readonly CardRow _card;
        private readonly Button _open;
        private readonly QuickFace _face;
        private readonly Text _name;
        private readonly ProfileLink _link;
        private readonly Text _line;
        private readonly Slot _volume;
        private readonly BigAction _ears;
        private readonly Slider _slider;
        private readonly Text _percent;
        private readonly BigAction _jump;
        private readonly BigAction _respawn;
        private readonly Slot _arrow;
        private readonly Image _arrowGlyph;
        private readonly Text[] _groups = new Text[3];
        private readonly BigAction[] _deeds = new BigAction[DeedCount];
        private bool _hovered;
        private bool _binding;

        public User? Person => Item?.Tag as User;
        public string NameShown => _name.Content.Value;
        public string LineShown => _line.Content.Value;
        public QuickFace Picture => _face;
        public BigAction Jump => _jump;
        public BigAction OwnRespawn => _respawn;
        public BigAction MuteForMe => _ears;
        public Slider Volume => _slider;
        public Slot ArrowSlot => _arrow;
        public IReadOnlyList<BigAction> Deeds => _deeds;

        public PersonRow(SessionPersonTemplate owner, UIBuilder builder, Slot row)
        {
            _owner = owner;
            _screen = owner._screen;
            var dash = owner._dash;
            var fonts = owner._fonts;
            _card = SettingsUI.Card(row);
            _open = row.AttachComponent<Button>();
            _open.Clicked += (_, _) => Toggle();
            _open.HoverEntered += _ => { _hovered = true; Repaint(); };
            _open.HoverExited += _ => { _hovered = false; Repaint(); };

            _face = new QuickFace(dash, Top(row, "Face"), Face, dot: false, behind: BigPaint.Card);
            SettingsUI.Place(_face.Slot, FaceLeft, (RowHeight - Face) * 0.5f, Face, Face);
            _name = SettingsUI.Label(row, "Name", fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero).Shrinks();
            _link = ProfileLink.On(_name);
            _link.Add(_face.Slot);
            _line = SettingsUI.Label(row, "Line", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left,
                new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero).Shrinks();
            _line.HitTarget.Value = false;

            _volume = Top(row, "Volume");
            _ears = new BigAction(dash, SettingsUI.Child(_volume, "MuteForMe", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(EarsWidth, 0f)),
                "volume", LocaleText.Empty, ActionColour.Of(ActionColour.Volume), BigAction.Look.Plain, () => On(_screen.ToggleMutedForMe));
            var bar = SettingsUI.Child(_volume, "Bar", new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(EarsWidth + 2f, -SettingsMetrics.SliderBand * 0.5f), new float2(-44f, SettingsMetrics.SliderBand * 0.5f));
            builder.PushStyle();
            builder.ForegroundColor(ActionColour.Of(ActionColour.Volume));
            builder.DescendInto(bar);
            _slider = builder.Slider(1f, 0f, User.MaxLocalVolume, null, DashTheme.Field);
            builder.Ascend();
            builder.PopStyle();
            // Slider() sizes itself for a layout cell, this row anchors, so pin it to the host
            SettingsUI.SetAnchors(SettingsUI.Rect(_slider.Slot), float2.Zero, float2.One);
            SettingsUI.SetOffsets(SettingsUI.Rect(_slider.Slot), float2.Zero, float2.Zero);
            if (_slider.Slot.FindChild("HandleArea", recursive: false)?.FindChild("Handle", recursive: false)?.GetComponent<ArcSegment>() is { } handle)
                _slider.AddStateTint(handle.Tint, DashTheme.OnAccent);
            _percent = SettingsUI.Label(_volume, "Percent", fonts.Body, SettingsMetrics.HintSize, DashTheme.TextDim, TextHorizontalAlignment.Right,
                new float2(1f, 0f), float2.One, new float2(-42f, 0f), float2.Zero);
            _percent.HitTarget.Value = false;
            // reads the row's CURRENT user, this instance is recycled across the roster
            _slider.ValueChanged += (_, value) =>
            {
                if (_binding || Person is not { IsDestroyed: false, IsLocal: false } user)
                    return;
                user.LocalVolume = value;
                ListingStyle.SetText(_percent, SessionLocale.Percent(user.LocalVolume));
            };

            _jump = new BigAction(dash, Top(row, "Jump"), "location", JumpLocale.Jump, SessionScreen.Hue, BigAction.Look.Plain, () => On(_screen.JumpTo));
            _respawn = new BigAction(dash, Top(row, "OwnRespawn"), "refresh", SessionLocale.Respawn, SessionScreen.Hue, BigAction.Look.Plain, () => On(_screen.Respawn));
            _arrow = Top(row, "Arrow");
            _arrowGlyph = SettingsUI.Child(_arrow, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-7f, -7f), new float2(7f, 7f)).AttachComponent<Image>();
            _arrowGlyph.PreserveAspect.Value = true;
            _arrowGlyph.HitTarget.Value = false;
            _arrowGlyph.Tint.Value = DashTheme.TextDim;
            _arrow.AttachComponent<Button>().Clicked += (_, _) => Toggle();

            for (int i = 0; i < _groups.Length; i++)
            {
                _groups[i] = SettingsUI.Label(row, "Group" + i, fonts.Body, SettingsMetrics.HintSize, DashTheme.TextMuted, TextHorizontalAlignment.Left,
                    new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero).Shrinks();
                _groups[i].HitTarget.Value = false;
            }
            Make(Deed.Consent, "pencil", BigAction.Look.Plain, _screen.AskToEdit);
            Make(Deed.TakeBack, "close", BigAction.Look.Danger, _screen.TakeBackEdits);
            Make(Deed.LetEdit, "pencil", BigAction.Look.Plain, _screen.LetEdit);
            Make(Deed.LetLook, "eye", BigAction.Look.Plain, _screen.LetLook);
            Make(Deed.StopLook, "close", BigAction.Look.Danger, _screen.StopLook);
            Make(Deed.Mute, "mute", BigAction.Look.Plain, _screen.ToggleMuted);
            Make(Deed.Silence, "chat", BigAction.Look.Plain, _screen.ToggleSilenced);
            Make(Deed.Respawn, "refresh", BigAction.Look.Plain, _screen.Respawn);
            Make(Deed.Kick, "leave", BigAction.Look.Danger, _screen.RequestKick);
            Make(Deed.Ban, "lock", BigAction.Look.Danger, _screen.RequestBan);
        }

        private static Slot Top(Slot row, string name) => SettingsUI.Child(row, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);

        private void Make(Deed deed, string icon, BigAction.Look look, Action<User> press)
            => _deeds[(int)deed] = new BigAction(_owner._dash, Top(_card.Slot, deed.ToString()), icon, LocaleText.Empty, SessionScreen.Hue, look, () => On(press));

        private void On(Action<User> press)
        {
            if (Person is { IsDestroyed: false } user)
                press(user);
        }

        private void Toggle()
        {
            if (Person is { IsDestroyed: false, IsLocal: false } user)
                _screen.ToggleOpen(user);
        }

        private void Repaint() => SettingsUI.SetCard(_card, _hovered && Person is { IsLocal: false } ? DashTheme.Surface : BigPaint.Card, BigPaint.CardRim);

        public override void Bind(ListingItem item)
        {
            var user = Person is { IsDestroyed: false } there ? there : null;
            // the live name since signing in or out mid session renames a user without changing who is here
            string name = user != null ? SessionPermissionsPanel.DisplayName(user) : item.Label;
            ListingStyle.SetText(_name, name);
            _link.Bind(user);
            var (hash, moving) = user != null ? _screen.FaceOf(user) : default;
            _face.Bind(user?.AccountId?.Value is { Length: > 0 } account ? account : name, name, hash, moving, null);
            bool other = user is { IsLocal: false };
            bool open = other && _screen.IsOpen(user);
            ListingStyle.SetText(_line, user != null ? Describe(user) : string.Empty);

            float width = _owner.Width, right = Edge;
            float top = (RowHeight - ButtonHeight) * 0.5f;
            Show(_arrow, other);
            if (other)
            {
                SettingsUI.Place(_arrow, width - right - ButtonHeight, top, ButtonHeight, ButtonHeight);
                right += ButtonHeight + 2f;
                var icon = _owner._dash.IconProvider(open ? "chevron-down" : "forward");
                if (!ReferenceEquals(_arrowGlyph.Texture.Target, icon))
                    _arrowGlyph.Texture.Target = icon;
            }
            // respawn works alone too, its how you get out of a wall
            Show(_respawn.Slot, user is { IsLocal: true });
            if (user is { IsLocal: true })
                right = Beside(_respawn, width, right, top);
            bool jumps = other && PersonJump.Offered(user!);
            Show(_jump.Slot, jumps);
            if (jumps)
            {
                PaintJump(_screen.JumpState(user!));
                right = Beside(_jump, width, right, top);
            }
            bool ears = other && (_owner.VolumeOnRow || open);
            Show(_volume, ears);
            if (ears)
            {
                bool muted = user!.IsAudioLocallyBlocked;
                _ears.Set(LocaleText.Empty, muted ? "mute" : "volume", muted ? BigAction.Look.Danger : BigAction.Look.Plain);
                string tip = (muted ? SessionLocale.MutedForMe : SessionLocale.MuteForMe).Resolve();
                if (_ears.Button.Tip.Value != tip)
                    _ears.Button.Tip.Value = tip;
                _binding = true;
                ListingStyle.SetSlider(_slider, 0f, User.MaxLocalVolume, user.LocalVolume);
                _binding = false;
                ListingStyle.SetInteractable(_slider, !muted);
                ListingStyle.SetText(_percent, SessionLocale.Percent(user.LocalVolume));
                ListingStyle.SetTextColor(_percent, muted ? DashTheme.TextMuted : DashTheme.TextDim);
                if (_owner.VolumeOnRow)
                {
                    SettingsUI.Place(_volume, width - right - VolumeWidth, top, VolumeWidth, ButtonHeight);
                    right += VolumeWidth + 14f;
                }
            }
            float words = MathF.Max(60f, width - right - WordsLeft);
            // only as wide as the name, a press beside it has to open the row and not the profile
            SettingsUI.Place(_name.Slot, WordsLeft, 10f, MathF.Min(words, BigAction.Letters(name) * 1.1f + 8f), 20f);
            SettingsUI.Place(_line.Slot, WordsLeft, 31f, words, 17f);

            foreach (var deed in _deeds)
                Show(deed.Slot, false);
            foreach (var group in _groups)
                Show(group.Slot, false);
            if (open)
                Opened(user!);
            Repaint();
        }

        private static float Beside(BigAction button, float width, float right, float top)
        {
            float wide = BigAction.WidthFor(button.Word);
            SettingsUI.Place(button.Slot, width - right - wide, top, wide, ButtonHeight);
            return right + wide + 10f;
        }

        private static void Show(Slot slot, bool shown) => ListingStyle.SetActive(slot, shown);

        private string Describe(User user)
        {
            string line = _screen.DescribeUser(user, _screen.IsHostUser(user));
            if (user.IsLocal)
                return line;
            if (user.IsMuted.Value)
                line = Join(line, SessionLocale.Muted.Resolve());
            if (user.IsSilenced.Value)
                line = Join(line, SessionLocale.Silenced.Resolve());
            if (user.IsAudioLocallyBlocked)
                line = Join(line, SessionLocale.MutedForMe.Resolve());
            if (SessionEditConsent.Allows(user.World?.LocalUser, user))
                line = Join(line, SessionLocale.EditsYou.Resolve());
            return line;
        }

        private static string Join(string line, string more) => line.Length == 0 ? more : line + " · " + more;

        private void Opened(User user)
        {
            float y = RowHeight;
            if (!_owner.VolumeOnRow)
            {
                Heading(0, SessionLocale.GroupEars, y);
                SettingsUI.Place(_volume, _owner.GroupLeft, y + (_owner.Beside ? 0f : GroupLine), MathF.Min(260f, _owner.GroupRoom), ButtonHeight);
                y += _owner.GroupHeight(1);
            }
            y = Flow(1, SessionLocale.GroupBuilding, _owner.Building(user), user, y);
            var order = _owner.Order(user);
            if (order.Count > 0)
                Flow(2, SessionLocale.GroupOrder, order, user, y);
        }

        private void Heading(int group, in LocaleText words, float y)
        {
            Show(_groups[group].Slot, true);
            LocaleTextRegistry.Bind(_groups[group], words);
            SettingsUI.Place(_groups[group].Slot, WordsLeft, y, _owner.Beside ? GroupWidth - 10f : _owner.GroupRoom, _owner.Beside ? ButtonHeight : GroupLine - 2f);
        }

        private float Flow(int group, in LocaleText heading, List<(Deed Deed, LocaleText Word)> deeds, User user, float y)
        {
            Heading(group, heading, y);
            float top = y + (_owner.Beside ? 0f : GroupLine), x = 0f;
            foreach (var (deed, word) in deeds)
            {
                var button = _deeds[(int)deed];
                Show(button.Slot, true);
                bool on = deed == Deed.Mute && user.IsMuted.Value || deed == Deed.Silence && user.IsSilenced.Value;
                if (deed == Deed.Consent)
                {
                    var state = SessionEditConsent.StateOf(user.World?.LocalUser, user);
                    button.Set(word, look: state is EditAskState.Granted or EditAskState.Viewing ? BigAction.Look.Main : BigAction.Look.Plain);
                    button.SetAvailable(state is EditAskState.None or EditAskState.Granted or EditAskState.Viewing);
                    button.SetStill(state != EditAskState.None);
                }
                else if (deed is Deed.Mute or Deed.Silence)
                    button.Set(word, look: on ? BigAction.Look.Main : BigAction.Look.Plain);
                else
                    button.Set(word);
                float wide = BigAction.WidthFor(button.Word);
                if (x > 0f && x + wide > _owner.GroupRoom)
                {
                    x = 0f;
                    top += ButtonHeight + Gap;
                }
                SettingsUI.Place(button.Slot, _owner.GroupLeft + x, top, wide, ButtonHeight);
                x += wide + Gap;
            }
            return top + ButtonHeight + Gap + 2f;
        }

        // greyed with the reason in the tip while it cant jump, a refusal found on the press shows on the button
        private void PaintJump(JumpBar bar)
        {
            bool refused = bar is JumpBar.NoGround or JumpBar.NoLanding;
            _jump.Set(refused ? JumpLocale.Refused : JumpLocale.Jump);
            _jump.SetAvailable(bar == JumpBar.None, JumpLocale.Why(bar).Resolve());
        }

        public override void Unbind() => _face.Clear();
    }
}
