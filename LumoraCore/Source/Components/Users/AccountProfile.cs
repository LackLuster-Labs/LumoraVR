// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Threading.Tasks;
using Lumora.Core.Components.UI;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components;

// the host fetches shared profile values and none persist in saves
// Loaded and IsFriend remain viewer-local - xlinka
[ComponentCategory("Users")]
public sealed class AccountProfile : Component
{
    private const double RetrySeconds = 30.0;
    private const double FriendLookSeconds = 1.0;

    public readonly Sync<string> UserId;

    [NonPersistent]
    public readonly Sync<bool> Loaded;
    [NonPersistent]
    public readonly Sync<string> Username;
    [NonPersistent]
    public readonly Sync<string> Pronouns;
    [NonPersistent]
    public readonly Sync<Uri> PictureURL;
    [NonPersistent]
    public readonly Sync<Uri> BannerURL;
    [NonPersistent]
    public readonly Sync<DateTime> RegistrationDate;
    [NonPersistent]
    public readonly Sync<bool> IsFriend;

    // the account the values above belong to, written with them, so a new User Id reads not loaded straight away
    [NonPersistent, DontCopy, HideInInspector]
    private readonly Sync<string> _profileOf;

    private string? _asked;
    private int _generation;
    private double _retryAt = -1.0;
    private double _nextFriendLook;

    public AccountProfile()
    {
        UserId = new Sync<string>(this, string.Empty);
        Loaded = new Sync<bool>(this, false);
        Username = new Sync<string>(this, string.Empty);
        Pronouns = new Sync<string>(this, string.Empty);
        PictureURL = new Sync<Uri>(this, null!);
        BannerURL = new Sync<Uri>(this, null!);
        RegistrationDate = new Sync<DateTime>(this, default);
        IsFriend = new Sync<bool>(this, false);
        _profileOf = new Sync<string>(this, string.Empty);
    }

    private string Id => (UserId.Value ?? string.Empty).Trim();

    public override void OnChanges()
    {
        base.OnChanges();
        Settle(Id);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var world = World;
        if (world == null)
            return;
        string id = Id;
        double now = world.Time.TotalTime;
        // checked every update so a machine that becomes host fetches too
        if (world.IsAuthority && (id != _asked || (_retryAt >= 0.0 && now >= _retryAt)))
            Ask(world, id, now);
        if (now >= _nextFriendLook)
        {
            _nextFriendLook = now + FriendLookSeconds;
            Settle(id);
        }
    }

    public override void OnDestroy()
    {
        _generation++;
        base.OnDestroy();
    }

    private void Ask(World world, string id, double now)
    {
        _asked = id;
        _retryAt = -1.0;
        int generation = ++_generation;
        if (id.Length == 0)
        {
            Fill(null, id);
            return;
        }
        var social = Engine.Current?.Social;
        if (social == null)
        {
            _retryAt = now + RetrySeconds;
            return;
        }
        Task<ApiResponse<ProfileInfo>> task;
        try
        {
            task = social.GetProfileAsync(id);
        }
        catch (Exception)
        {
            _retryAt = now + RetrySeconds;
            return;
        }
        task.ContinueWith(done => world.RunSynchronously(() => Landed(generation, id, done)), TaskScheduler.Default);
    }

    private void Landed(int generation, string id, Task<ApiResponse<ProfileInfo>> done)
    {
        if (IsDestroyed || World == null || generation != _generation)
            return;
        var answer = done.IsCompletedSuccessfully ? done.Result : null;
        if (answer is { Success: true, Data: not null })
        {
            Fill(answer.Data, id);
            return;
        }
        Fill(null, string.Empty);
        // no such account stays empty, anything else is the server or the link and gets another go
        if (answer?.Status is not (HttpStatusCode.NotFound or HttpStatusCode.BadRequest))
            _retryAt = World.Time.TotalTime + RetrySeconds;
    }

    private void Fill(ProfileInfo? profile, string id)
    {
        Username.Value = profile?.Username ?? string.Empty;
        Pronouns.Value = profile?.Pronouns ?? string.Empty;
        PictureURL.Value = Content(profile?.AvatarHash)!;
        BannerURL.Value = Content(profile?.BannerHash)!;
        RegistrationDate.Value = profile?.RegistrationDate ?? default;
        _profileOf.Value = profile != null ? id : string.Empty;
        Settle(Id);
    }

    private static Uri? Content(string? hash)
    {
        if (!PeopleFormat.IsHash(hash))
            return null;
        try
        {
            return new Uri(ServiceConfig.Current.GetContentUrl(hash!));
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    // this machine's own view, written locally like a driven value so nobody's answer overwrites anyone else's
    private void Settle(string id)
    {
        Loaded.SetValueSilently(id.Length > 0 && _profileOf.Value == id);
        IsFriend.SetValueSilently(id.Length > 0 && Engine.Current?.Social?.IsFriend(id) == true);
    }
}
