// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal enum GroupAction
{
    None,
    Open,
    Join,
    AcceptInvite,
    DeclineInvite,
    Leave,
    Represent,
    Unrepresent,
    Approve,
    Deny,
    Kick,
    Ban,
    Unban,
    MakeOwner,
    Withdraw,
    Invite,
    Save,
    PostAnnouncement,
    DeleteAnnouncement,
    CreateEvent,
    DeleteEvent,
    HostEventWorld,
    JoinEventWorld,
    DeleteGroup,
    Create,
    CancelCreate,
    EvenShare,
    InviteFriend,
}

internal static class GroupMetrics
{
    public const float SplitMinWidth = 760f;
    public const float ListMinWidth = 270f;
    public const float ListMaxWidth = 340f;

    public const float RowHeight = 56f;
    public const float InviteRowHeight = 70f;
    public const float RowMark = 38f;
    public const float InvitePill = 62f;

    public const float BannerHeight = 76f;
    public const float MarkSize = 74f;
    public const float MarkRing = 4f;
    public const float MarkTop = 38f;
    public const float MarkLeft = 18f;
    public const float NameLeft = MarkLeft + MarkSize + 14f;
    public const float TagTop = 108f;
    public const float TagHeight = 18f;
    public const float ActionHeight = 30f;
    public const float Segment = 96f;
    public const float TitleHeight = 44f;
    public const float MoreWidth = 34f;

    public const float PillHeight = 26f;
    public const float PillGap = 8f;
}

internal sealed class GroupRowItem : ListingItem
{
    public string GroupId = string.Empty;
    public string Name = string.Empty;
    public string GroupTag = string.Empty;
    public string? IconHash;
    public color Tint = DashTheme.Accent;
    public color Ink = DashTheme.Text;
    public string Line = string.Empty;
    public string Chip = string.Empty;
    public color ChipTint = DashTheme.TextDim;
    public bool Invite;
    public Func<string, bool>? IsShown;

    public GroupRowItem(string key) : base(key)
    {
        Kind = GroupsScreen.KindRow;
    }
}

internal sealed class GroupMemberItem : ListingChoice
{
    public readonly string Name;
    public string UserId = string.Empty;
    public string Role = string.Empty;
    public string Line = string.Empty;
    public string? AvatarHash;
    public bool? Animated;
    public bool IsSelf;

    public bool ShowStorage;
    public long Allocated;
    public long UsedBytes;
    public long SliderMax;
    public Func<string, long>? PendingSlice;

    public bool ShowKick;
    public bool ShowBan;
    public bool ShowMakeOwner;

    public bool HasControls => ShowKick || ShowBan || ShowMakeOwner || Options.Count > 0;

    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public GroupMemberItem(string key, string name) : base(key, LocaleText.Plain(name))
    {
        Kind = GroupsScreen.KindMember;
        Name = name;
        Options = Array.Empty<string>();
        Read = static () => -1;
        Write = static _ => { };
    }
}

internal sealed class GroupNoteItem : ListingItem
{
    public color Tint = DashTheme.TextMuted;

    public GroupNoteItem(string key, LocaleText text) : base(key)
    {
        LabelText = text;
        Kind = GroupsScreen.KindNote;
    }
}

internal sealed class GroupPersonItem : ListingItem
{
    public string UserId = string.Empty;
    public string Name = string.Empty;
    public string Note = string.Empty;
    public string? AvatarHash;
    public bool? Animated;

    public string PrimaryLabel = string.Empty;
    public GroupAction Primary;
    public bool PrimaryLit;
    public bool PrimaryDanger;
    public string SecondaryLabel = string.Empty;
    public GroupAction Secondary;
    public bool SecondaryDanger;

    public GroupPersonItem(string key) : base(key)
    {
        Kind = GroupsScreen.KindPerson;
    }
}

// Host opens the Worlds create form prefilled and hosts nothing itself
// Live lights when the session browser lists a session for this group under the event's name
internal sealed class GroupEventItem : ListingItem
{
    public string EventId = string.Empty;
    public string Title = string.Empty;
    public string Meta = string.Empty;
    public string Month = string.Empty;
    public string Day = string.Empty;
    public color Tint = DashTheme.Accent;
    public bool CanDelete;
    public bool CanHost;
    public bool IsLive;

    public GroupEventItem(string key) : base(key)
    {
        Kind = GroupsScreen.KindEvent;
    }
}

internal sealed class GroupPostItem : ListingItem
{
    public string PostId = string.Empty;
    public string Text = string.Empty;
    public string Meta = string.Empty;
    public bool CanDelete;

    public GroupPostItem(string key) : base(key)
    {
        Kind = GroupsScreen.KindPost;
    }
}

// row is pooled so typing writes through the cell to the screens buffer, never to the row
internal sealed class GroupFormItem : ListingItem
{
    internal sealed class Cell
    {
        public string Label = string.Empty;
        public string Placeholder = string.Empty;
        public int MaxLength = 64;
        public float Weight = 1f;
        public int Line;
        public Func<string>? Read;
        public Action<string>? Write;
    }

    public readonly List<Cell> Cells = new();
    // Enter starts a new line, only the button sends
    public bool Multiline;
    public string PillLabel = string.Empty;
    public GroupAction Pill;
    // fired by Enter in any cell
    public Action? Submit;

    public bool Compact
    {
        get
        {
            for (int i = 0; i < Cells.Count; i++)
            {
                if (Cells[i].Line != 0 || Cells[i].Label.Length > 0)
                    return false;
            }
            return true;
        }
    }

    public int Lines
    {
        get
        {
            int lines = 1;
            for (int i = 0; i < Cells.Count; i++)
                lines = System.Math.Max(lines, Cells[i].Line + 1);
            return lines;
        }
    }

    public GroupFormItem(string key) : base(key)
    {
        Kind = GroupsScreen.KindForm;
    }

    public GroupFormItem Add(LocaleText label, LocaleText placeholder, int maxLength, Func<string> read, Action<string> write,
        float weight = 1f, int line = 0)
    {
        Cells.Add(new Cell
        {
            Label = label.IsEmpty ? string.Empty : label.Resolve(),
            Placeholder = placeholder.Resolve(),
            MaxLength = maxLength,
            Weight = weight,
            Line = line,
            Read = read,
            Write = write,
        });
        return this;
    }
}

internal sealed class GroupActionsItem : ListingItem
{
    internal readonly struct Entry
    {
        public readonly string Label;
        public readonly GroupAction Action;
        public readonly bool Danger;
        public readonly bool Lit;

        public Entry(string label, GroupAction action, bool danger, bool lit)
        {
            Label = label;
            Action = action;
            Danger = danger;
            Lit = lit;
        }
    }

    public readonly List<Entry> Buttons = new();

    public GroupActionsItem(string key) : base(key)
    {
        Kind = GroupsScreen.KindActions;
    }

    public GroupActionsItem Add(string label, GroupAction action, bool danger = false, bool lit = false)
    {
        Buttons.Add(new Entry(label, action, danger, lit));
        return this;
    }
}

internal sealed class GroupPictureItem : ListingItem
{
    public bool Banner;
    public string? Hash;
    public string Name = string.Empty;
    public string GroupTag = string.Empty;
    public color Tint = DashTheme.Accent;
    public string Status = string.Empty;

    public GroupPictureItem(string key, LocaleText label) : base(key)
    {
        LabelText = label;
        Kind = GroupsScreen.KindPicture;
    }
}

internal sealed class GroupStorageItem : ListingItem
{
    public long Used;
    public long Allocated;
    public long Quota;

    public GroupStorageItem(string key, LocaleText label) : base(key)
    {
        LabelText = label;
        Kind = GroupsScreen.KindStorage;
        Interactable = false;
    }
}

internal sealed class GroupShareItem : ListingItem
{
    public long Min;
    public long Max;
    public long Sliced;
    public Func<long>? Pending;

    public GroupShareItem(string key, LocaleText label) : base(key)
    {
        LabelText = label;
        Kind = GroupsScreen.KindShare;
    }
}
