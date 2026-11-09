// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Localization;

namespace Lumora.Core.Networking.Web;

// allow only public HTTP(S) destinations and revalidate each redirect and resolved address
// pasted links never gain LAN access, credentials, cookies or proxy use - xlinka
public sealed class LinkFetcher
{
    public const int MaxRedirects = 5;

    public static readonly string UserAgent = $"LumoraVR/{EngineVersion.VersionString}";

    private const int ConnectionsPerServer = 4;
    private const int HeaderLimitKb = 64;

    public static readonly LocaleText NotWeb = "Links.Fetch.NotWeb".AsLocale("Only http and https links can be fetched.");
    public static readonly LocaleText NoHost = "Links.Fetch.NoHost".AsLocale("That link has no site in it.");
    public static readonly LocaleText LocalHost = "Links.Fetch.Local".AsLocale("{0} is on a local network or this computer. Only public sites are fetched.");
    public static readonly LocaleText LocalRedirect = "Links.Fetch.LocalRedirect".AsLocale("{0} sent the link on to a local network address, so it was stopped.");
    public static readonly LocaleText BadRedirect = "Links.Fetch.BadRedirect".AsLocale("{0} sent the link on to something that isn't a web address.");
    public static readonly LocaleText TooManyHops = "Links.Fetch.TooManyHops".AsLocale("{0} kept sending the link on, so it was stopped after {1} hops.");
    public static readonly LocaleText NotFound = "Links.Fetch.NotFound".AsLocale("Couldn't find {0}.");
    public static readonly LocaleText NoConnect = "Links.Fetch.NoConnect".AsLocale("Couldn't connect to {0}.");
    public static readonly LocaleText NotSecure = "Links.Fetch.NotSecure".AsLocale("Couldn't make a secure connection to {0}.");
    public static readonly LocaleText Silent = "Links.Fetch.Silent".AsLocale("{0} didn't answer in time.");
    public static readonly LocaleText Broken = "Links.Fetch.Broken".AsLocale("The connection to {0} broke off.");
    public static readonly LocaleText Stopped = "Links.Fetch.Stopped".AsLocale("Stopped.");
    public static readonly LocaleText Garbled = "Links.Fetch.Garbled".AsLocale("{0} sent back something that isn't a valid web response.");

    private static readonly Lazy<LinkFetcher> _shared = new(() => new LinkFetcher());

    public static LinkFetcher Shared => _shared.Value;

    private readonly HttpClient _http;
    private readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(10);
    private readonly TimeSpan _headersTimeout = TimeSpan.FromSeconds(20);
    private readonly TimeSpan _quietTimeout = TimeSpan.FromSeconds(30);

    private LinkFetcher()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectTimeout = _connectTimeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = ConnectionsPerServer,
            MaxResponseHeadersLength = HeaderLimitKb,
            // a proxy makes the real connection itself, past the address check
            UseProxy = false,
            Credentials = null,
            DefaultProxyCredentials = null,
            PreAuthenticate = false,
            ConnectCallback = ConnectAsync,
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _http.DefaultRequestHeaders.Accept.ParseAdd("*/*");
    }

    public static bool IsWebAddress(Uri? url)
        => url != null && url.IsAbsoluteUri && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

    // why this host never gets a request, null when it might. a literal address has to be public, a LAN-only name
    // like nas, printer.local or localhost is refused without asking DNS
    public static string? Refusal(Uri? url)
    {
        if (!IsWebAddress(url))
            return NotWeb.Resolve();
        string host = url!.Host;
        if (host.Length > 2 && host[0] == '[' && host[^1] == ']')
            host = host.Substring(1, host.Length - 2);
        if (string.IsNullOrEmpty(host))
            return NoHost.Resolve();
        if (IPAddress.TryParse(host, out var literal))
            return WebAddressFilter.IsPublic(literal) ? null : LocalHost.WithArgs(host).Resolve();
        return WebAddressFilter.IsLocalHost(host) ? LocalHost.WithArgs(host).Resolve() : null;
    }

    // a name in the link like https://bank.com@evil.example/ is only there to fool someone reading it, and the client
    // would never send it as credentials anyway
    public static Uri WithoutUserInfo(Uri url)
    {
        if (string.IsNullOrEmpty(url.UserInfo))
            return url;
        var builder = new UriBuilder(url) { UserName = string.Empty, Password = string.Empty };
        return builder.Uri;
    }

    // validate each redirect before opening and leave body reads to the callers size cap
    // return failures through Problem rather than throwing - xlinka
    public async Task<LinkAnswer> OpenAsync(Uri url, CancellationToken cancel)
    {
        var current = WithoutUserInfo(url);
        var first = Refusal(current);
        if (first != null)
            return LinkAnswer.Refused(current, first);

        for (int hop = 0; ; hop++)
        {
            string host = current.IdnHost;
            HttpResponseMessage response;
            using var headers = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            headers.CancelAfter(_headersTimeout);
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, current)
                {
                    Version = HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
                };
                response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return Failure(ex, current, host, cancel);
            }

            int status = (int)response.StatusCode;
            if ((status is 301 or 302 or 303 or 307 or 308) && response.Headers.Location is { } location)
            {
                response.Dispose();
                if (hop >= MaxRedirects)
                    return LinkAnswer.Failed(current, TooManyHops.WithArgs(host, MaxRedirects).Resolve());
                if (!Uri.TryCreate(current, location, out var next) || !IsWebAddress(next))
                    return LinkAnswer.Refused(current, BadRedirect.WithArgs(host).Resolve());
                next = WithoutUserInfo(next);
                if (Refusal(next) != null)
                    return LinkAnswer.Refused(next, LocalRedirect.WithArgs(host).Resolve());
                current = next;
                continue;
            }
            return LinkAnswer.Opened(current, response, this);
        }
    }

    // one read off the body, cancelled if the site goes quiet for too long
    internal async Task<int> ReadAsync(Stream body, Memory<byte> buffer, string host, CancellationToken cancel)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        quiet.CancelAfter(_quietTimeout);
        try
        {
            return await body.ReadAsync(buffer, quiet.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new LinkFetchException(Silent.WithArgs(host).Resolve());
        }
        // a read after a cancelled one finds the connection already gone and throws disposed, same thing
        catch (Exception ex) when (ex is IOException or HttpRequestException or ObjectDisposedException)
        {
            if (cancel.IsCancellationRequested)
                throw new OperationCanceledException(cancel);
            throw new LinkFetchException(Broken.WithArgs(host).Resolve());
        }
    }

    // resolved here not in the socket layer so every address is judged before a connect, only public ones are tried
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var target = context.DnsEndPoint;
        string host = target.Host;
        if (host.Length > 2 && host[0] == '[' && host[^1] == ']')
            host = host.Substring(1, host.Length - 2);

        IPAddress[] addresses = IPAddress.TryParse(host, out var literal)
            ? new[] { literal }
            : await Dns.GetHostAddressesAsync(host, token).ConfigureAwait(false);
        if (addresses.Length == 0)
            throw new SocketException((int)SocketError.HostNotFound);

        Exception? failure = null;
        bool anyPublic = false;
        foreach (var candidate in addresses)
        {
            var address = candidate.IsIPv4MappedToIPv6 ? candidate.MapToIPv4() : candidate;
            if (!WebAddressFilter.IsPublic(address))
                continue;
            anyPublic = true;
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, target.Port), token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                if (token.IsCancellationRequested)
                    throw;
                failure = ex;
            }
        }

        if (!anyPublic)
            throw new WebAddressBlockedException(LocalHost.WithArgs(host).Resolve());
        throw failure ?? new SocketException((int)SocketError.HostUnreachable);
    }

    private static LinkAnswer Failure(Exception ex, Uri url, string host, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested)
            return LinkAnswer.Failed(url, Stopped.Resolve());
        var blocked = Find<WebAddressBlockedException>(ex);
        if (blocked != null)
            return LinkAnswer.Refused(url, blocked.Message);
        if (ex is OperationCanceledException)
            return LinkAnswer.Failed(url, (ex.InnerException is TimeoutException ? NoConnect : Silent).WithArgs(host).Resolve());
        var socket = Find<SocketException>(ex);
        if (socket != null)
        {
            return LinkAnswer.Failed(url, (socket.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain
                ? NotFound : NoConnect).WithArgs(host).Resolve());
        }
        if (Find<AuthenticationException>(ex) != null)
            return LinkAnswer.Failed(url, NotSecure.WithArgs(host).Resolve());
        if (ex is HttpRequestException http)
        {
            switch (http.HttpRequestError)
            {
                case HttpRequestError.NameResolutionError:
                    return LinkAnswer.Failed(url, NotFound.WithArgs(host).Resolve());
                case HttpRequestError.SecureConnectionError:
                    return LinkAnswer.Failed(url, NotSecure.WithArgs(host).Resolve());
                case HttpRequestError.ResponseEnded:
                    return LinkAnswer.Failed(url, Broken.WithArgs(host).Resolve());
                case HttpRequestError.InvalidResponse:
                case HttpRequestError.HttpProtocolError:
                case HttpRequestError.ConfigurationLimitExceeded:
                    return LinkAnswer.Failed(url, Garbled.WithArgs(host).Resolve());
            }
        }
        return LinkAnswer.Failed(url, NoConnect.WithArgs(host).Resolve());
    }

    private static T? Find<T>(Exception? ex) where T : Exception
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current is T match)
                return match;
        }
        return null;
    }
}

public sealed class LinkFetchException : Exception
{
    public LinkFetchException(string message) : base(message)
    {
    }
}

// dispose Opened responses to release the live request - xlinka
public sealed class LinkAnswer : IDisposable
{
    public Uri Address { get; }
    public string? Problem { get; }

    // a local address somewhere along the way, never retried and never turned into a link either
    public bool WasRefused { get; }
    public int Status { get; }
    public string? MediaType { get; }
    public string? Charset { get; }
    public string? FileName { get; }
    public long? Length { get; }

    private readonly HttpResponseMessage? _response;
    private readonly LinkFetcher? _fetcher;
    private Stream? _body;

    private LinkAnswer(Uri address, string? problem, bool refused, HttpResponseMessage? response, LinkFetcher? fetcher)
    {
        Address = address;
        Problem = problem;
        WasRefused = refused;
        _response = response;
        _fetcher = fetcher;
        if (response == null)
            return;
        Status = (int)response.StatusCode;
        var content = response.Content.Headers;
        MediaType = content.ContentType?.MediaType?.Trim().ToLowerInvariant();
        Charset = content.ContentType?.CharSet?.Trim().Trim('"', '\'');
        Length = content.ContentLength;
        var disposition = content.ContentDisposition;
        string? named = disposition?.FileNameStar ?? disposition?.FileName;
        FileName = string.IsNullOrWhiteSpace(named) ? null : named.Trim().Trim('"', '\'');
    }

    internal static LinkAnswer Opened(Uri address, HttpResponseMessage response, LinkFetcher fetcher)
        => new(address, null, false, response, fetcher);

    internal static LinkAnswer Failed(Uri address, string problem) => new(address, problem, false, null, null);

    internal static LinkAnswer Refused(Uri address, string problem) => new(address, problem, true, null, null);

    public bool IsOpen => _response != null;

    public bool Succeeded => Status is >= 200 and < 300;

    // the next bytes of the body, 0 at its end. throws LinkFetchException when the site stalls or breaks off
    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel)
    {
        if (_response == null || _fetcher == null)
            return 0;
        _body ??= await _response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        return await _fetcher.ReadAsync(_body, buffer, Address.IdnHost, cancel).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _body?.Dispose();
        _response?.Dispose();
    }
}
