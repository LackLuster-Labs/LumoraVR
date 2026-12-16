// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

internal sealed class PermUserRowTemplate : ListingRowTemplate
{
    private const float RowHeight = 56f;
    private const float Face = 36f;
    private const float FaceLeft = 12f;
    private const float WordsLeft = FaceLeft + Face + 12f;
    private const float ButtonHeight = 32f;
    private const float Edge = 14f;
    private const float Gap = 8f;
    private const float FieldWidth = 190f;
    private const float FieldNarrow = 150f;
    private const float IconWidth = 40f;
    private const float NarrowUnder = 640f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;
    private readonly SessionPermissionsPanel _panel;
    private readonly GroupFaces _faces = new();

    public PermUserRowTemplate(Dashboard dash, SettingsFonts fonts, SessionPermissionsPanel panel)
    {
        _dash = dash;
        _fonts = fonts;
        _panel = panel;
    }

    public SettingsRowFit? Fit { get; init; }

    public override float Height => RowHeight;
    public override bool Joined => true;
    public override bool UsesRowBackground => false;
    public override void ConfigureRow(Slot row, ListingStyle style) { }

    private float Width => Fit is { Measured: true } ? Fit.Width : 900f;

    public bool FacesMoved() => _faces.Tick();

    private (string? Hash, bool Moving) FaceOf(User user)
    {
        string? account = user.IsLocal ? Engine.Current?.Social?.SelfId : user.AccountId?.Value;
        if (string.IsNullOrEmpty(account))
            return default;
        var look = _faces.Of(account!, null, null);
        return (look.Hash, look.Animated);
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => new UserRow(this, row);

    internal sealed class UserRow : ListingRow
    {
        private readonly PermUserRowTemplate _owner;
        private readonly QuickFace _face;
        private readonly Text _name;
        private readonly ProfileLink _link;
        private readonly Text _line;
        private readonly SettingsDropButton _role;
        private readonly BigAction _kick;
        private readonly BigAction _ban;

        public string NameShown => _name.Content.Value;
        public string LineShown => _line.Content.Value;
        public SettingsDropButton Role => _role;
        public BigAction Kick => _kick;
        public BigAction Ban => _ban;

        public UserRow(PermUserRowTemplate owner, Slot row)
        {
            _owner = owner;
            SettingsUI.Card(row);
            _face = new QuickFace(owner._dash, SettingsUI.Child(row, "Face", float2.Zero, float2.Zero, float2.Zero, float2.Zero), Face, dot: false, behind: BigPaint.Card);
            SettingsUI.Place(_face.Slot, FaceLeft, (RowHeight - Face) * 0.5f, Face, Face);
            _name = Words(row, "Name", owner._fonts.Medium, SettingsMetrics.LabelSize, DashTheme.Text);
            _link = ProfileLink.On(_name);
            _link.Add(_face.Slot);
            _line = Words(row, "Line", owner._fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph);
            _line.HitTarget.Value = false;
            _role = SettingsDropButton.Build(SettingsUI.Child(row, "Role", float2.Zero, float2.Zero, float2.Zero, float2.Zero), owner._fonts.Medium, () =>
            {
                if (Item is ListingChoice choice)
                    SettingsDropButton.Open(View, Slot, choice);
            });
            _kick = Press(row, "Kick", "leave", PermissionLocale.Kick, user => owner._panel.RequestKick(user));
            _ban = Press(row, "Ban", "lock", PermissionLocale.TempBan, user => owner._panel.RequestTempBan(user));
        }

        private static Text Words(Slot row, string name, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.FontSet>? font, float size, in color ink)
            => SettingsUI.Label(row, name, font, size, ink, TextHorizontalAlignment.Left, float2.Zero, float2.Zero, float2.Zero, float2.Zero).Shrinks();

        private BigAction Press(Slot row, string name, string icon, LocaleText word, Action<User> press)
            => new(_owner._dash, SettingsUI.Child(row, name, float2.Zero, float2.Zero, float2.Zero, float2.Zero), icon, word, DashTheme.Negative, BigAction.Look.Danger, () =>
            {
                if (Item?.Tag is User { IsDestroyed: false } user)
                    press(user);
            });

        public override void Bind(ListingItem item)
        {
            var panel = _owner._panel;
            var user = item.Tag is User { IsDestroyed: false } there ? there : null;
            string name = user != null ? SessionPermissionsPanel.DisplayName(user) : item.Label;
            ListingStyle.SetText(_name, name);
            _link.Bind(user);
            var (hash, moving) = user != null ? _owner.FaceOf(user) : default;
            _face.Bind(user?.AccountId?.Value is { Length: > 0 } account ? account : name, name, hash, moving, null);

            bool isHost = user != null && panel.IsHostUser(user);
            bool controls = user != null && !isHost && panel.HasControls(user);
            bool roles = controls && panel.MayGiveRoles(user);
            bool kick = controls && panel.MayAct(user, ModerationAct.Kick);
            bool ban = controls && panel.MayAct(user, ModerationAct.TempBan);
            ListingStyle.SetText(_line, user == null ? string.Empty : Line(user, isHost, roles));
            ListingStyle.SetActive(_line.Slot, _line.Content.Value.Length > 0);

            float width = _owner.Width, right = Edge;
            bool narrow = width < NarrowUnder;
            right = Beside(_ban, ban, PermissionLocale.TempBan, narrow, width, right);
            right = Beside(_kick, kick, PermissionLocale.Kick, narrow, width, right);
            ListingStyle.SetActive(_role.Slot, roles);
            if (roles)
            {
                float field = narrow ? FieldNarrow : FieldWidth;
                SettingsUI.Place(_role.Slot, width - right - field, (RowHeight - SettingsMetrics.ControlHeight) * 0.5f, field, SettingsMetrics.ControlHeight);
                right += field + 12f;
                if (item is ListingChoice choice)
                    _role.Show(choice);
            }
            float words = MathF.Max(60f, width - right - WordsLeft);
            bool lined = _line.Content.Value.Length > 0;
            SettingsUI.Place(_name.Slot, WordsLeft, lined ? 9f : (RowHeight - 20f) * 0.5f, MathF.Min(words, BigAction.Letters(name) * 1.1f + 8f), 20f);
            SettingsUI.Place(_line.Slot, WordsLeft, 30f, words, 17f);
        }

        private string Line(User user, bool isHost, bool picks)
        {
            string line = isHost ? PermissionLocale.RoleHost.Resolve() : string.Empty;
            if (!isHost && !picks && (user.IsLocal || SessionModeration.SeesRoles(user.World, user.World?.LocalUser)))
                line = RoleLabels.Of(_owner._panel.RoleOf(user));
            if (user.IsLocal)
                line = line.Length == 0 ? PermissionLocale.You.Resolve() : line + " · " + SessionLocale.You.Resolve();
            if (!isHost && _owner._panel.IsGroupActor(user))
                line = line.Length == 0 ? PermissionLocale.GroupMark.Resolve() : line + " · " + PermissionLocale.GroupMark.Resolve();
            return line;
        }

        private static float Beside(BigAction button, bool shown, in LocaleText word, bool narrow, float width, float right)
        {
            ListingStyle.SetActive(button.Slot, shown);
            if (!shown)
                return right;
            button.Set(narrow ? LocaleText.Empty : word);
            string tip = narrow ? word.Resolve() : string.Empty;
            if (button.Button.Tip.Value != tip)
                button.Button.Tip.Value = tip;
            float wide = narrow ? IconWidth : BigAction.WidthFor(button.Word);
            SettingsUI.Place(button.Slot, width - right - wide, (RowHeight - ButtonHeight) * 0.5f, wide, ButtonHeight);
            return right + wide + Gap;
        }

        public override void Unbind() => _face.Clear();
    }
}
