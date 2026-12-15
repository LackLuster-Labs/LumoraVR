// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Management;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Social;

// service forgets a report after 2.5 minutes so send one every minute plus one soon after a change
// built on the update where the world can be read, sent off it -xlinka
public sealed class PresenceReporter : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Floor = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan AfterFailure = TimeSpan.FromSeconds(15);

    private const string UnfindableWorld = "Private";

    private readonly ISocialBackend _backend;
    private readonly Func<PresenceReportBody> _build;
    private readonly Action<Action> _post;
    private readonly object _gate = new();
    private Timer? _timer;
    private int _run;
    private int _looking;
    private bool _sending;
    private bool _sendAgain;
    private bool _quietFailure;
    private PresenceReportBody? _sent;
    private DateTime _sentAt = DateTime.MinValue;
    private DateTime _failedAt = DateTime.MinValue;

    // build runs on the update, post queues an action onto it
    public PresenceReporter(ISocialBackend backend, Func<PresenceReportBody> build, Action<Action> post)
    {
        _backend = backend;
        _build = build;
        _post = post;
    }

    // last report the service accepted, null before the first one lands
    public PresenceReportBody? LastSent
    {
        get
        {
            lock (_gate)
                return _sent;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_timer != null)
                return;
            _run++;
            _sent = null;
            _sentAt = DateTime.MinValue;
            _failedAt = DateTime.MinValue;
            _timer = new Timer(_ => Look(), null, TimeSpan.Zero, LookEvery);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _run++;
            _sent = null;
        }
    }

    public void Poke() => Look();

    // forces the next report even if unchanged. for when the service dropped ours cos the live link went down and the
    // server cleared us, or an input moved like the accounts status mode
    public void Resend()
    {
        lock (_gate)
        {
            _sent = null;
            _sendAgain = _sending;
        }
        Look();
    }

    public void Dispose() => Stop();

    private void Look()
    {
        int run;
        lock (_gate)
        {
            if (_timer == null)
                return;
            run = _run;
        }
        if (Interlocked.Exchange(ref _looking, 1) == 1)
            return;
        _post(() =>
        {
            Interlocked.Exchange(ref _looking, 0);
            PresenceReportBody body;
            try
            {
                body = _build();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"PresenceReporter: could not read where we are: {ex.Message}");
                return;
            }
            Decide(body, run);
        });
    }

    private void Decide(PresenceReportBody body, int run)
    {
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (run != _run || _sending)
                return;
            bool changed = _sent == null || !_sent.Equals(body);
            if (!changed && now - _sentAt < Every)
                return;
            if (now - _sentAt < Floor || now - _failedAt < AfterFailure)
                return;
            _sending = true;
        }
        _ = SendAsync(body, run);
    }

    private async Task SendAsync(PresenceReportBody body, int run)
    {
        ApiResponse answer;
        try
        {
            answer = await _backend.ReportPresenceAsync(body).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            answer = ApiResponse.FromException(ex);
        }

        bool warn;
        lock (_gate)
        {
            _sending = false;
            bool again = _sendAgain;
            _sendAgain = false;
            if (run != _run)
                return;
            if (answer.Success)
            {
                _sent = again ? null : body;
                _sentAt = DateTime.UtcNow;
                _quietFailure = false;
                return;
            }
            _failedAt = DateTime.UtcNow;
            warn = !_quietFailure;
            _quietFailure = true;
        }
        // warn once until it works again, a down service fails every report
        if (warn)
            LumoraLogger.Warn($"PresenceReporter: could not report where we are: {answer.Message ?? answer.Status.ToString()}");
    }

    public static PresenceReportBody Build(World? world, string platform)
    {
        if (world == null || world.IsDestroyed || world.IsDisposed || world.IsUserspace)
        {
            return new PresenceReportBody
            {
                AccessLevel = SessionVisibility.Private.ToString(),
                Platform = platform,
            };
        }

        var settings = world.RootSlot?.GetComponent<WorldSettings>();
        var level = settings?.AccessLevel.Value ?? World.WorldAccessLevel.Private;
        bool forGroup = !string.IsNullOrEmpty(settings?.HostGroupId.Value);
        var visibility = WorldSettings.ToVisibility(level, forGroup);
        bool hidden = settings?.HideFromSessionLists.Value == true;
        bool findable = !hidden && (visibility == SessionVisibility.Public || visibility == SessionVisibility.Contacts);

        var session = world.Session;
        string? sessionId = session != null && !session.IsDisposed ? session.SessionId : null;
        if (sessionId != null && !SessionIdentifier.IsValid(sessionId))
            sessionId = null;

        bool membersOnly = forGroup && level == World.WorldAccessLevel.GroupMembers;
        // the host reports the second its world opens but the directory takes a few more to list it, without this friends
        // get told it ended till the next report a whole bloody minute on. flips once its listed and that sends another
        // at once - xlinka
        bool listed = !world.IsAuthority || session?.IsListed == true;
        bool joinable = findable && listed && sessionId != null && settings != null && !membersOnly
            && settings.AllowJoin.Value && world.UserCount < System.Math.Max(1, settings.MaxUsers.Value);

        return new PresenceReportBody
        {
            SessionId = findable ? sessionId : null,
            WorldName = findable ? DisplayName(world) : WorldManager.IsLocalHome(world) ? null : UnfindableWorld,
            AccessLevel = (hidden ? SessionVisibility.Private : visibility).ToString(),
            Joinable = joinable,
            TakesAsks = joinable && EngineSettings.NoticeJoinAsks,
            Platform = platform,
        };
    }

    private static string DisplayName(World world)
    {
        if (WorldManager.IsLocalHome(world))
            return "Local";
        var name = world.WorldName?.Value;
        return string.IsNullOrWhiteSpace(name) ? world.Name : name.Trim();
    }
}
