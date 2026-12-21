// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Server.Config;
using Lumora.Server.Logging;

namespace Lumora.Server.Identity;

// HOST KEY TO HOST TOKEN. -xlinka
// the key is read once from LUMORA_HOST_KEY or the key file, swapped for a short host token, and swapped again well
// before that token runs out so listed worlds never go dark. every swap publishes a fresh join key under the
// server's id. the key never reaches a log, the settings store or config.json
public sealed class HostKeySession : IHostKeySession
{
    public const int MaxKeyLength = 128;
    private const double RetryFirst = 15;
    private const double RetryMax = 300;
    private const double LiveElsewhereRetry = 30;
    private const double LiveElsewhereGiveUp = 600;
    // a few minutes before a host token runs out, it lasts an hour - xlinka
    private const double RenewBefore = 300;
    private const double ReswapGap = 30;
    private const double IneligibleRetry = 300;

    private readonly Func<LumoraClient?> _client;
    private readonly string? _keyFile;
    private readonly string _build;
    private readonly string _device;
    private readonly Action<HostTokenGrant> _granted;
    private readonly Action<ServerLogLevel, string, string> _log;

    private string? _key;
    private Task<SwapResult>? _pending;
    private double _nextTry;
    private double _retryWait = RetryFirst;
    private double _firstLiveElsewhere = -1;
    private double _renewAt = double.MaxValue;
    private bool _renewing;
    private double _lastSwap = double.MinValue;
    private volatile bool _refusedElsewhere;
    private volatile string? _listingRefusal;

    public KeyState State { get; private set; } = KeyState.SigningIn;
    public HostTokenGrant? Grant { get; private set; }
    public string? LastProblem { get; private set; }
    public DateTime? LastRenewedUtc { get; private set; }

    private sealed record SwapResult(HostKeySignIn Answer, Exception? Thrown);

    public HostKeySession(Func<LumoraClient?> client, string? keyFile, string build, string device, Action<HostTokenGrant> granted,
        Action<ServerLogLevel, string, string> log)
    {
        _client = client;
        _keyFile = keyFile;
        _build = build;
        _device = device;
        _granted = granted;
        _log = log;
    }

    public string Label
    {
        get
        {
            if (_key == null)
                return State == KeyState.NoKey ? "none" : string.Empty;
            string tail = _key.Length > 8 ? _key.Substring(_key.Length - 4) : string.Empty;
            string owner = Grant != null && Grant.OwnerName.Length > 0 ? $" ({Terminal.Ansi.OneLine(Grant.OwnerName)})" : string.Empty;
            return $"{ServerConfig.KeyPrefix}...{tail}{owner}";
        }
    }

    // null and the reason when there is no usable key - xlinka
    public static string? ReadKey(string? keyFile, Func<string, string?> environment, out string? problem)
    {
        problem = null;
        string? raw = environment(ServerConfig.KeyEnvironment);
        string from = ServerConfig.KeyEnvironment;
        if (string.IsNullOrWhiteSpace(raw) && !string.IsNullOrWhiteSpace(keyFile))
        {
            from = "the key file";
            try
            {
                if (!File.Exists(keyFile))
                {
                    problem = $"no key file at {keyFile}";
                    return null;
                }
                var info = new FileInfo(keyFile);
                if (info.Length > 4096)
                {
                    problem = $"{keyFile} is too big to be a host key";
                    return null;
                }
                raw = File.ReadAllText(keyFile);
            }
            catch (Exception ex)
            {
                problem = $"couldn't read {keyFile} ({ex.GetType().Name})";
                return null;
            }
        }
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        string key = raw.Trim();
        if (!key.StartsWith(ServerConfig.KeyPrefix, StringComparison.Ordinal) || key.Length > MaxKeyLength || key.Length < ServerConfig.KeyPrefix.Length + 16)
        {
            problem = $"what's in {from} isn't a host key, they start with {ServerConfig.KeyPrefix}";
            return null;
        }
        for (int i = ServerConfig.KeyPrefix.Length; i < key.Length; i++)
        {
            char c = key[i];
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'))
            {
                problem = $"what's in {from} isn't a host key, there is a character a key never has";
                return null;
            }
        }
        return key;
    }

    public void Start(double now)
    {
        _key = ReadKey(_keyFile, Environment.GetEnvironmentVariable, out var problem);
        if (_key == null)
        {
            State = problem == null ? KeyState.NoKey : KeyState.Refused;
            LastProblem = problem;
            if (problem != null)
                Log(ServerLogLevel.Error, $"host key: {problem}");
            else
                Log(ServerLogLevel.Error, $"no host key: a server hosts nothing without one. put it in the file server.keyFile names, or in {ServerConfig.KeyEnvironment}");
            return;
        }
        State = KeyState.SigningIn;
        Log(ServerLogLevel.Info, "signing in with the host key");
        Lumora.Nexus.Cloud.BackendSessionDirectoryClient.Unauthorized += OnRefusedElsewhere;
        Lumora.Nexus.Cloud.BackendSessionDirectoryClient.HostRefused += OnListingRefused;
        Swap(now);
    }

    // the directory turned the token down: the lease went to another host or the token ran out. swap again - xlinka
    private void OnRefusedElsewhere() => _refusedElsewhere = true;

    private void OnListingRefused(string reason) => _listingRefusal = reason;

    // a clean stop hands the lease back, the next host on this key doesn't wait for it to run out - xlinka
    public Task<bool> Release()
    {
        Lumora.Nexus.Cloud.BackendSessionDirectoryClient.Unauthorized -= OnRefusedElsewhere;
        Lumora.Nexus.Cloud.BackendSessionDirectoryClient.HostRefused -= OnListingRefused;
        var client = _client();
        if (client == null || Grant == null || State != KeyState.Ready)
            return Task.FromResult(false);
        return client.ReleaseHostTokenAsync();
    }

    public void Tick(double now)
    {
        if (_pending != null)
        {
            if (!_pending.IsCompleted)
                return;
            var result = _pending.IsFaulted ? new SwapResult(Failed(), _pending.Exception?.GetBaseException())
                : _pending.Result;
            _pending = null;
            Answered(result, now);
            return;
        }
        if (_key == null || State is KeyState.Refused or KeyState.NoKey)
            return;
        if (_listingRefusal is { } listing)
        {
            _listingRefusal = null;
            if (State == KeyState.Ready)
                Ineligible(now, Explain(new HostKeySignIn(RefusalOf(listing), System.Net.HttpStatusCode.Forbidden, null, listing)));
        }
        if (State == KeyState.Ineligible)
        {
            if (now >= _nextTry)
                Swap(now);
            return;
        }
        if (State == KeyState.Ready && Grant is { } held && held.ExpiresAt != default && held.ExpiresAt.ToUniversalTime() <= DateTime.UtcNow)
        {
            State = KeyState.Retrying;
            _renewing = false;
            Log(ServerLogLevel.Error, $"the host token ran out before it could be renewed ({LastProblem ?? "no answer"}), listed worlds drop off the list until it's back");
        }
        if (State == KeyState.Retrying && now >= _nextTry)
            Swap(now);
        else if (State == KeyState.Ready && (now >= _renewAt || (_refusedElsewhere && now - _lastSwap >= ReswapGap)))
        {
            if (_refusedElsewhere && now < _renewAt)
                Log(ServerLogLevel.Warn, "the session list turned the host token down (another host took the key, or the token ran out), swapping the key again");
            _refusedElsewhere = false;
            _renewing = true;
            Swap(now);
        }
    }

    private void Swap(double now)
    {
        var client = _client();
        var key = _key!;
        _lastSwap = now;
        if (client == null)
        {
            State = KeyState.Retrying;
            LastProblem = "the account client isn't up yet";
            _nextTry = now + 5;
            return;
        }
        _pending = Task.Run(async () =>
        {
            try
            {
                var answer = await client.SignInWithHostKeyAsync(key, _build, _device, _granted).ConfigureAwait(false);
                return new SwapResult(answer, null);
            }
            catch (Exception ex)
            {
                return new SwapResult(Failed(), ex);
            }
        });
    }

    private static HostKeySignIn Failed() => new(HostKeyRefusal.Unreachable, System.Net.HttpStatusCode.ServiceUnavailable, null, null);

    private void Answered(SwapResult result, double now)
    {
        var answer = result.Answer;
        bool wasIneligible = State == KeyState.Ineligible;
        if (answer.Ok)
        {
            var grant = answer.Grant!;
            bool first = Grant == null;
            if (wasIneligible)
                Log(ServerLogLevel.Info, "the owner may host again, opening the worlds");
            Grant = grant;
            State = KeyState.Ready;
            LastProblem = null;
            LastRenewedUtc = DateTime.UtcNow;
            _retryWait = RetryFirst;
            _firstLiveElsewhere = -1;
            double life = (grant.ExpiresAt.ToUniversalTime() - DateTime.UtcNow).TotalSeconds;
            // a few minutes before it runs out, or at four fifths of a short one, never sooner than half a minute away
            // - xlinka
            _renewAt = now + (life > 0 ? System.Math.Max(30, System.Math.Min(life - RenewBefore, life * 0.8)) : 600);
            string until = grant.ExpiresAt == default ? "unknown" : grant.ExpiresAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
            if (first || !_renewing)
                Log(ServerLogLevel.Info, $"signed in as server {Terminal.Ansi.OneLine(grant.ServerName)} ({grant.ServerId}) for {Terminal.Ansi.OneLine(grant.OwnerName)}, token good until {until}");
            else
                Log(ServerLogLevel.Info, $"host token renewed, good until {until}, join key published again");
            _renewing = false;
            return;
        }

        string kept = LastProblem ?? string.Empty;
        LastProblem = Explain(answer);
        // waiting for the owner: only a dead key ends it, anything else is another try later - xlinka
        if (wasIneligible && answer.Refusal != HostKeyRefusal.BadKey)
        {
            Ineligible(now, answer.Refusal is HostKeyRefusal.OwnerNotSupporter or HostKeyRefusal.OwnerUnverified or HostKeyRefusal.OwnerSanctioned
                ? LastProblem : kept);
            return;
        }
        if (answer.Refusal == HostKeyRefusal.LiveElsewhere)
        {
            if (_firstLiveElsewhere < 0)
                _firstLiveElsewhere = now;
            if (now - _firstLiveElsewhere < LiveElsewhereGiveUp)
            {
                Retry(now, answer.RetryAfterSeconds > 0 ? answer.RetryAfterSeconds + 1 : LiveElsewhereRetry, ServerLogLevel.Warn);
                return;
            }
            Refuse($"{LastProblem}, still after {LiveElsewhereGiveUp / 60:0} minutes. stop the other server or rotate the key");
            return;
        }
        // a server that was hosting waits for its owner to be allowed again, one that never got going stops - xlinka
        if (Grant != null && answer.Refusal is HostKeyRefusal.OwnerNotSupporter or HostKeyRefusal.OwnerUnverified or HostKeyRefusal.OwnerSanctioned)
        {
            Ineligible(now, LastProblem);
            return;
        }
        if (answer.Final)
        {
            Refuse(LastProblem);
            return;
        }
        if (result.Thrown != null)
            LastProblem += $" ({result.Thrown.GetType().Name})";
        Retry(now, _retryWait, ServerLogLevel.Warn);
        _retryWait = System.Math.Min(RetryMax, _retryWait * 2);
    }

    private void Retry(double now, double wait, ServerLogLevel level)
    {
        // a renewal that can't get through keeps the token it has, the worlds stay up while it lasts - xlinka
        State = Grant != null && _renewing ? KeyState.Ready : KeyState.Retrying;
        _nextTry = now + wait;
        if (State == KeyState.Ready)
            _renewAt = _nextTry;
        Log(level, $"{LastProblem}, trying again in {Logging.LogGate.Span(TimeSpan.FromSeconds(wait))}");
    }

    private void Ineligible(double now, string why)
    {
        bool fresh = State != KeyState.Ineligible;
        State = KeyState.Ineligible;
        LastProblem = why;
        _renewing = true;
        _nextTry = now + IneligibleRetry;
        if (fresh)
            Log(ServerLogLevel.Error, $"{why}. closing the worlds and leaving the list, the key is tried again every {IneligibleRetry / 60:0} minutes");
        else
            Log(ServerLogLevel.Info, $"still not allowed to host, next try in {IneligibleRetry / 60:0} minutes");
    }

    private static HostKeyRefusal RefusalOf(string reason) => reason switch
    {
        "not_supporter" => HostKeyRefusal.OwnerNotSupporter,
        "unverified" => HostKeyRefusal.OwnerUnverified,
        "sanctioned" => HostKeyRefusal.OwnerSanctioned,
        _ => HostKeyRefusal.Forbidden,
    };

    private void Refuse(string why)
    {
        bool hadToken = Grant != null;
        State = KeyState.Refused;
        _renewing = false;
        Log(ServerLogLevel.Error, hadToken
            ? $"{why}. running worlds stay up but leave the list when the current token runs out"
            : why);
    }

    public static string Explain(HostKeySignIn answer) => answer.Refusal switch
    {
        HostKeyRefusal.BadKey => "host key refused: it is wrong or was revoked. make a new one on the account page and put it in the key file",
        HostKeyRefusal.OwnerUnverified => "host key refused: the owner's email address isn't verified, verify it on the account page",
        HostKeyRefusal.OwnerNotSupporter => "host key refused: hosting needs an active supporter tier on the owner's account, it works again once the support is back",
        HostKeyRefusal.OwnerSanctioned => "host key refused: the owner's account is under a sanction, hosting is off until it's lifted",
        HostKeyRefusal.Forbidden => $"host key refused ({answer.Reason ?? "no reason given"})",
        HostKeyRefusal.LiveElsewhere => "another server is live on this host key (seen in the last 2 minutes)",
        HostKeyRefusal.BadAnswer => "the account service gave an answer this build doesn't understand",
        HostKeyRefusal.Unreachable => $"couldn't reach the account service ({(int)answer.Status})",
        _ => $"the account service said no ({(int)answer.Status}{(answer.Reason != null ? " " + answer.Reason : string.Empty)})",
    };

    public string Describe(double now)
    {
        switch (State)
        {
            case KeyState.NoKey:
                return $"no host key, nothing can be hosted (set {ServerConfig.KeyEnvironment} or server.keyFile)";
            case KeyState.SigningIn:
                return "signing in with the host key";
            case KeyState.Ineligible:
                return $"not allowed to host right now: {LastProblem}. next try in {Logging.LogGate.Span(TimeSpan.FromSeconds(System.Math.Max(0, _nextTry - now)))}";
            case KeyState.Refused:
                return $"refused: {LastProblem}";
        }
        var grant = Grant;
        string head = grant == null
            ? $"key {Label}, not signed in yet: {LastProblem}"
            : $"key {Label}, server {Terminal.Ansi.OneLine(grant.ServerName)} ({grant.ServerId}), key id {grant.KeyId}, owner {Terminal.Ansi.OneLine(grant.OwnerName)} ({grant.OwnerId})";
        if (grant == null)
            return head;
        string expires = grant.ExpiresAt == default ? "unknown" : grant.ExpiresAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        string renew = _renewAt == double.MaxValue ? "-" : Logging.LogGate.Span(TimeSpan.FromSeconds(System.Math.Max(0, _renewAt - now)));
        string problem = LastProblem != null ? $", last try: {LastProblem}" : string.Empty;
        return $"{head}\ntoken good until {expires}, renews in {renew}{problem}";
    }

    private void Log(ServerLogLevel level, string text) => _log(level, LogCategories.Key, text);
}
