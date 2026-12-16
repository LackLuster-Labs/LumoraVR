// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Security.Cryptography;
using System.Text;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Security;
using Lumora.Warden;

namespace Lumora.Core.Components.UI.Boards;

// the boards own Access comes first, then the same rules as a press on any control here. a board owned by the world takes
// guests, a brought one takes them while its owner is here and a sealed one only takes users its seal lets in - xlinka
public abstract partial class WritingSurface
{
    private const double AskAgain = 0.5;

    private double _asked = double.NegativeInfinity;
    private bool _mayWrite;
    private LocaleText _whyNot;

    // the account, or a hash of the machine id for users without one so the raw id never gets out - xlinka
    internal static string KeyOf(User? user)
    {
        if (user == null)
            return string.Empty;
        if (ItemSeals.AccountOf(user) is { Length: > 0 } account)
            return account;
        string machine = user.MachineID.Value ?? string.Empty;
        return machine.Length == 0 ? string.Empty
            : "pc:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("board:" + machine)))[..20];
    }

    private protected PermissionEngine.ControlUseScope UseOf(Component control)
        => World?.DataModelPermissions?.EnterControlUse(control, World.LocalUser) ?? default;

    internal bool IsOwner(User? user) => OwnerKey.Value is { Length: > 0 } key && key == KeyOf(user);

    // the board whose access rules apply, a StickyNote goes by the board it came off
    protected virtual WritingSurface Rules => this;

    public bool MayWrite
    {
        get
        {
            double now = World?.Time.TotalTime ?? 0.0;
            if (now - _asked >= AskAgain || now < _asked)
            {
                _asked = now;
                bool may = Judge(out _whyNot);
                if (may != _mayWrite)
                {
                    _mayWrite = may;
                    Dirty();
                }
            }
            return _mayWrite;
        }
    }

    internal LocaleText WhyNot => MayWrite ? LocaleText.Empty : _whyNot;

    private bool Judge(out LocaleText why)
    {
        why = LocaleText.Empty;
        var me = World?.LocalUser;
        if (me == null || IsDestroyed)
            return false;
        var rules = Rules;
        switch (rules.Access.Value)
        {
            case BoardAccess.OnlyOwner when !rules.IsOwner(me):
                why = string.IsNullOrWhiteSpace(rules.OwnerName.Value) ? BoardLocale.OnlyItsOwner : BoardLocale.OnlyOne(rules.OwnerName.Value);
                return false;
            case BoardAccess.Builders when !BuilderAccess.Allows(me) && !rules.IsOwner(me):
                why = BoardLocale.OnlyBuilders;
                return false;
        }
        if (Slot.ActiveUserRoot?.ActiveUser is { } holder && !ReferenceEquals(holder, me) && !((IPermissionActor)holder).AllowsEditsBy(me))
        {
            why = BoardLocale.Held(holder.UserName.Value ?? string.Empty);
            return false;
        }
        bool may;
        using (UseOf(this))
            may = Caption.IsWriteAllowedQuietly();
        if (!may)
            why = ItemSeals.IsCovered(Slot) ? BoardLocale.Sealed : HasLeft(this) ? BoardLocale.OwnerLeft : BoardLocale.NotYourRole;
        return may;
    }

    internal bool MayManage
    {
        get
        {
            var me = World?.LocalUser;
            if (me == null || IsDestroyed || !(me.IsHost || IsOwner(me) || me.HoldsByte(ReferenceID.GetUserByte()) && !ReferenceID.IsAuthorityID))
                return false;
            using (UseOf(this))
                return Access.IsWriteAllowedQuietly();
        }
    }

    private protected bool Allowed()
    {
        _asked = double.NegativeInfinity;
        if (MayWrite)
            return true;
        TellRefused(_whyNot);
        return false;
    }

    private protected void TellRefused(LocaleText why)
        => ToolNotice.Say(World, BoardLocale.CantWrite.Resolve(), (why.IsEmpty ? BoardLocale.NotYourRole : why).Resolve());

    internal void Manage(Action act)
    {
        if (!MayManage)
            return;
        try
        {
            using (UseOf(this))
                act();
        }
        catch (UnauthorizedAccessException)
        {
            TellRefused(BoardLocale.NotYourRole);
        }
        _asked = double.NegativeInfinity;
        Dirty();
    }

    // OnlyOwner also makes the local user the owner, a board copied from another user still has the old OwnerKey on it
    internal void LetWrite(BoardAccess who) => Manage(() =>
    {
        if (who == BoardAccess.OnlyOwner)
        {
            OwnerKey.Value = KeyOf(World!.LocalUser);
            OwnerName.Value = World.LocalUser!.UserName.Value ?? string.Empty;
        }
        Access.Value = who;
    });
}
