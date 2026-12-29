// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal enum PeopleAction
{
    None,
    AddFriend,
    Accept,
    LoadOlder,
}

internal static class PeopleMetrics
{
    public const float LinkRowHeight = 40f;
    public const float NoteHeight = 26f;

    public const float ActionHeight = 30f;
    public const float TitleHeight = 44f;
    public const float ComposeHeight = 84f;

    public const float PillGap = 8f;
    public const float ActionWidth = 104f;

    public const float FactHeight = 30f;
    public const float DayHeight = 28f;
    public const float ItemCardHeight = 86f;
    public const float ItemCardWidth = 300f;
    public const float InviteCardWidth = 320f;
    public const float InviteCardHeight = 214f;
    public const float InvitePictureHeight = 120f;
    public const float ActionsHeight = 40f;
    public const float FieldHeight = 68f;
    public const float BioHeight = 168f;
    public const float SegmentHeight = 68f;
    public const float TileHeight = 150f;
    public const float TileMinWidth = 132f;
    public const float TileGap = 10f;
    public const int TileMaxColumns = 6;

    public static float BubbleFont => DashTheme.FontBody * EngineSettings.TextScale;
    public const float BubblePadX = 12f;
    public const float BubblePadY = 8f;
    public const float BubbleMetaHeight = 14f;
    public const float ReplyBarHeight = 30f;
    // the quote box at the top of a reply's bubble, with the gap under it
    public const float ReplyQuoteHeight = 22f;
    public const float ReplyQuoteGap = 4f;
    public const float BubbleShare = 0.74f;
    public const float GlyphWidth = 0.46f;
    public const float LineHeight = 1.2f;
    public const float TypingHeight = 30f;
}

internal sealed class PeopleNoteItem : ListingItem
{
    public color Tint = DashTheme.TextMuted;
    public bool Centered;
    public float Height = PeopleMetrics.NoteHeight;
    public bool Wrap;

    public PeopleNoteItem(string key, LocaleText text) : base(key)
    {
        LabelText = text;
        Kind = PeopleScreen.KindNote;
        Interactable = false;
    }
}

internal sealed class PeopleLinkItem : ListingItem
{
    public string Count = string.Empty;
    public bool Lit;
    public PeopleAction Action;

    public PeopleLinkItem(string key, LocaleText label) : base(key)
    {
        LabelText = label;
        Kind = PeopleScreen.KindLink;
    }
}

internal sealed class PeopleProseItem : ListingItem
{
    public string Text = string.Empty;
    public float Height = 40f;
    public bool Muted;
    // true = Text is rich text already escaped like the rendered bio, false shows it as written
    public bool Rich;

    public PeopleProseItem(string key) : base(key)
    {
        Kind = PeopleScreen.KindProse;
        Interactable = false;
    }
}

internal sealed class PeopleFactItem : ListingItem
{
    public string Value = string.Empty;

    public PeopleFactItem(string key, LocaleText label, string value) : base(key)
    {
        LabelText = label;
        Value = value;
        Kind = PeopleScreen.KindFact;
        Interactable = false;
    }
}

internal sealed class PeopleDayItem : ListingItem
{
    public PeopleDayItem(string key, string label) : base(key)
    {
        LabelText = label;
        Kind = PeopleScreen.KindDay;
        Interactable = false;
    }
}

internal sealed class PeopleMessageItem : ListingItem
{
    public ChatMessageInfo Message = new();
    public bool Mine;
    public string Text = string.Empty;
    // the first line's quote, of a message replied to or quoted by hand. empty when there is none
    public string Quote = string.Empty;
    public string Meta = string.Empty;
    public float Height = 40f;
    public float BubbleWidth = 120f;
    // ours, still on its way to the service / turned back by it. pressing the bubble sends it again
    public bool Sending;
    public bool Failed;

    public PeopleMessageItem(string key) : base(key)
    {
        Kind = PeopleScreen.KindMessage;
    }
}

internal sealed class PeopleItemMessageItem : ListingItem
{
    public ChatMessageInfo Message = new();
    public bool Mine;
    public string Meta = string.Empty;
    public bool Expired;
    public bool IsWorld;
    // kept into the inventory from here this run
    public bool Kept;
    public bool Sending;
    public bool Failed;

    public PeopleItemMessageItem(string key) : base(key)
    {
        Kind = PeopleScreen.KindItemMessage;
    }
}

internal enum InviteCardState
{
    // also covers no status yet, shown as live
    Live,
    Ended,
    Expired,
}

internal sealed class PeopleInviteMessageItem : ListingItem
{
    public ChatMessageInfo Message = new();
    public bool Mine;
    public string FromName = string.Empty;
    public string Meta = string.Empty;
    public InviteCardState State;
    public int Users;
    public int MaxUsers;
    // already open on this machine, so Join goes there instead
    public bool Here;

    public PeopleInviteMessageItem(string key) : base(key)
    {
        Kind = PeopleScreen.KindInviteMessage;
    }
}

internal sealed class PeopleTypingItem : ListingItem
{
    public PeopleTypingItem(string key) : base(key)
    {
        Kind = PeopleScreen.KindTyping;
        Interactable = false;
    }
}

internal sealed class PeopleActionsItem : ListingItem
{
    internal readonly struct Entry
    {
        public readonly string Label;
        public readonly PeopleAction Action;
        public readonly bool Lit;
        public readonly bool Danger;
        public readonly float Width;

        public Entry(string label, PeopleAction action, bool lit, bool danger, float width)
        {
            Label = label;
            Action = action;
            Lit = lit;
            Danger = danger;
            Width = width;
        }
    }

    public readonly List<Entry> Buttons = new();

    public PeopleActionsItem(string key) : base(key)
    {
        Kind = PeopleScreen.KindActions;
    }

    public PeopleActionsItem Add(string label, PeopleAction action, bool lit = false, bool danger = false,
        float width = PeopleMetrics.ActionWidth)
    {
        Buttons.Add(new Entry(label, action, lit, danger, width));
        return this;
    }
}

// row is pooled, so it writes through the item, never to itself
internal sealed class PeopleFieldItem : ListingItem
{
    public string Placeholder = string.Empty;
    public int MaxLength = 64;
    public bool Multiline;
    public Func<string>? Read;
    public Action<string>? Write;

    public PeopleFieldItem(string key, LocaleText label) : base(key)
    {
        LabelText = label;
        Kind = PeopleScreen.KindField;
    }
}
