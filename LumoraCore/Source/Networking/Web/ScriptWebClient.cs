// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Localization;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Networking.Web;

// enforce HTTP(S), host consent and address checks before each redirect and during connection
// local addresses require an explicitly local target; public hostnames cannot redirect or resolve into the LAN
// fail immediately at request limits and never log headers or bodies containing credentials - xlinka
public sealed class ScriptWebClient
{
    public const int MaxRequestBodyChars = 65536;
    public const int MaxRequestHeaderChars = 16384;
    public const int MaxResponseBodyChars = 1048576;
    public const int MaxResponseBodyBytes = 4 * 1024 * 1024;
    public const int MaxResponseHeaderChars = 65536;
    public const int MaxRedirects = 5;
    public const float DefaultTimeoutSeconds = 30f;
    public const float MinTimeoutSeconds = 1f;
    public const float MaxTimeoutSeconds = 60f;

    public static readonly string UserAgent = $"LumoraVR/{EngineVersion.VersionString} (script)";

    private const string DefaultContentType = "application/json; charset=utf-8";
    private const int ConnectionsPerServer = 8;
    // KiB, above the header cap on purpose so the cap below trips first with its own message
    private const int HandlerHeaderLimitKb = 128;
    private const int ReadChunk = 16 * 1024;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(3);

    // BOM as preamble so a body starting with one loses it, bad bytes become U+FFFD
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: false);

    // stock replacement fallback writes "?" which reads as a real question mark, bloody useless. U+FFFD doesnt
    private static readonly DecoderFallback BadBytes = new DecoderReplacementFallback("\uFFFD");

    private static readonly Lazy<ScriptWebClient> _shared = new(() => new ScriptWebClient(WebAccess.Shared));

    public static ScriptWebClient Shared => _shared.Value;

    private readonly WebAccess _access;
    private readonly ScriptWebLimits _limits = new();
    private readonly HttpClient _http;

    private ScriptWebClient(WebAccess access)
    {
        _access = access;

        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectTimeout = ConnectTimeout,
            PooledConnectionLifetime = ConnectionLifetime,
            MaxConnectionsPerServer = ConnectionsPerServer,
            MaxResponseHeadersLength = HandlerHeaderLimitKb,
            // a proxy opens the real connection itself, past the address check
            UseProxy = false,
            Credentials = null,
            DefaultProxyCredentials = null,
            PreAuthenticate = false,
            ConnectCallback = ConnectAsync,
        };
        _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    internal int Running => _limits.Running;

    internal WebAccess Access => _access;

    // reason a host can never be reached from here, null when it might be
    internal string? Unreachable(string host) => RefuseLocal(host);

    // same connect step as every request, for a websocket handshake, resolved here and filtered
    internal ValueTask<Stream> ConnectFiltered(SocketsHttpConnectionContext context, CancellationToken token)
        => ConnectAsync(context, token);

    // never throws, a cancelled request ends Failed with "Cancelled"
    // requesterKey scopes the in-flight and start-rate limits, askerName and worldName go on the prompt
    public async Task<ScriptWebResult> SendAsync(ScriptWebRequest request, string requesterKey, string askerName,
        string worldName, CancellationToken cancel)
    {
        var url = request?.Url;
        string shown = url == null ? string.Empty : url.IsAbsoluteUri ? url.AbsoluteUri : url.OriginalString;
        if (request == null || url == null || !url.IsAbsoluteUri || !IsWebScheme(url))
            return ScriptWebResult.Failed(shown, "Only http and https URLs can be requested");
        if (request.Body != null && request.Body.Length > MaxRequestBodyChars)
            return ScriptWebResult.Failed(shown, $"The request body is longer than {MaxRequestBodyChars} characters");
        if (request.Headers != null && request.Headers.Length > MaxRequestHeaderChars)
            return ScriptWebResult.Failed(shown, $"The request headers are longer than {MaxRequestHeaderChars} characters");

        string key = requesterKey ?? string.Empty;
        var refusal = _limits.TryEnter(key);
        if (refusal != null)
            return ScriptWebResult.Failed(shown, refusal);

        ScriptWebResult result;
        try
        {
            result = await RunAsync(request, url, askerName ?? string.Empty, worldName ?? string.Empty, cancel)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            result = ScriptWebResult.Failed(shown, cancel.IsCancellationRequested ? "Cancelled" : "The request failed");
        }
        finally
        {
            _limits.Exit(key);
        }

        if (LumoraLogger.EnableDebug)
            LumoraLogger.Debug($"ScriptWebClient: {request.Method} {WebAccess.HostKey(url) ?? "?"} {result.Outcome}");
        return result;
    }

    internal static float ClampTimeout(float seconds)
    {
        if (seconds == 0f || !float.IsFinite(seconds))
            return DefaultTimeoutSeconds;
        return System.Math.Clamp(seconds, MinTimeoutSeconds, MaxTimeoutSeconds);
    }

    // one hop per pass. timeout is network time across all hops, time waiting on the user's answer doesn't count
    private async Task<ScriptWebResult> RunAsync(ScriptWebRequest request, Uri url, string askerName, string worldName,
        CancellationToken cancel)
    {
        var method = request.Method;
        var headers = ScriptWebHeaders.Parse(request.Headers);
        byte[]? body = CarriesBody(method) && !string.IsNullOrEmpty(request.Body) ? Encoding.UTF8.GetBytes(request.Body) : null;
        var timeout = TimeSpan.FromSeconds(ClampTimeout(request.TimeoutSeconds));
        var remaining = timeout;
        var current = url;
        string? cameFrom = null;

        for (int hop = 0; ; hop++)
        {
            string at = current.AbsoluteUri;
            var host = WebAccess.HostKey(current);
            if (host == null)
                return ScriptWebResult.Failed(at, "The URL has no host");
            var local = RefuseLocal(host);
            if (local != null)
                return ScriptWebResult.Failed(at, local);
            // public site cant redirect into the local network, itd reach the router behind a harmless-looking prompt
            // local service redirecting within the local network is fine -xlinka
            if (cameFrom != null && !WebAddressFilter.IsLocalHost(cameFrom) && WebAddressFilter.IsLocalHost(host))
                return ScriptWebResult.Failed(at, $"A redirect from {cameFrom} into the local network was refused");

            string reason = cameFrom == null
                ? "WebAccess.Reason.Request".AsLocale("A script wants to send a {0} request here.", method.ToString()).Resolve()
                : "WebAccess.Reason.Redirect".AsLocale("A redirect from {0} sent a script's request here.", cameFrom).Resolve();
            var answer = await _access.AskAsync(host, askerName, worldName, reason, cancel).ConfigureAwait(false);
            if (answer != WebAccessAnswer.Allowed)
            {
                return ScriptWebResult.Denied(at, answer == WebAccessAnswer.Denied
                    ? $"Web access to {host} was denied"
                    : $"Web access to {host} was not answered");
            }

            long started = Stopwatch.GetTimestamp();
            using var hopCancel = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            hopCancel.CancelAfter(remaining);

            HttpResponseMessage response;
            try
            {
                using var message = BuildMessage(method, current, headers, body);
                response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, hopCancel.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return Failure(ex, at, host, timeout, cancel, hopCancel.IsCancellationRequested);
            }

            using (response)
            {
                var location = response.Headers.Location;
                if (IsRedirect(response.StatusCode) && location != null)
                {
                    if (hop >= MaxRedirects)
                        return ScriptWebResult.Failed(at, $"Stopped after {MaxRedirects} redirects");
                    if (!Uri.TryCreate(current, location, out var next) || !IsWebScheme(next))
                        return ScriptWebResult.Failed(at, "A redirect pointed somewhere other than an http or https URL");

                    (method, body) = Redirected(response.StatusCode, method, body);
                    if (!SameOrigin(current, next))
                        DropCredentials(headers);
                    cameFrom = host;
                    current = next;
                    remaining -= Stopwatch.GetElapsedTime(started);
                    if (remaining <= TimeSpan.Zero)
                        return ScriptWebResult.Failed(current.AbsoluteUri, TimedOut(timeout));
                    continue;
                }

                try
                {
                    return await ReadAsync(response, at, method, hopCancel.Token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    return Failure(ex, at, host, timeout, cancel, hopCancel.IsCancellationRequested);
                }
            }
        }
    }

    // literal URL address checked before prompting so no prompt for one no socket can open
    // local address or this machine goes to the prompt like any host
    private string? RefuseLocal(string host)
    {
        if (IPAddress.TryParse(host, out var literal) && !Allowed(host, literal))
            return $"{host} is not an address a request can be sent to";
        return null;
    }

    // public address always, local only for a host named as local, see WebAddressFilter
    private bool Allowed(string host, IPAddress address)
        => WebAddressFilter.IsPublic(address) || (WebAddressFilter.IsLocalHost(host) && WebAddressFilter.IsReachable(address));

    // resolve here, not in the socket layer, so the filter sees every address before connecting. allowed ones are
    // tried in resolver order
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var target = context.DnsEndPoint;
        string host = target.Host;
        if (host.Length > 2 && host[0] == '[' && host[^1] == ']')
            host = host.Substring(1, host.Length - 2);

        // .localhost is this machine by definition, not every fucking resolver returns that
        IPAddress[] addresses = IPAddress.TryParse(host, out var literal)
            ? new[] { literal }
            : host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
                ? new[] { IPAddress.Loopback, IPAddress.IPv6Loopback }
                : await Dns.GetHostAddressesAsync(host, token).ConfigureAwait(false);
        if (addresses.Length == 0)
            throw new SocketException((int)SocketError.HostNotFound);

        Exception? failure = null;
        bool anyAllowed = false;
        foreach (var candidate in addresses)
        {
            if (!Allowed(host, candidate))
                continue;
            anyAllowed = true;
            var address = candidate.IsIPv4MappedToIPv6 ? candidate.MapToIPv4() : candidate;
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

        if (!anyAllowed)
            throw new WebAddressBlockedException($"{host} leads to a local network address; name the address itself or a local name such as name.local to reach it");
        throw failure ?? new SocketException((int)SocketError.HostUnreachable);
    }

    private static HttpRequestMessage BuildMessage(WebMethod method, Uri url, List<KeyValuePair<string, string>> headers,
        byte[]? body)
    {
        var message = new HttpRequestMessage(ToHttpMethod(method), url)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };

        // one content object per message with every content header on it, a second copy built after the headers went
        // on would drop them
        var content = body != null ? new ByteArrayContent(body) : null;
        bool typed = false;
        foreach (var (name, value) in headers)
        {
            if (!ScriptWebHeaders.IsContentHeader(name))
            {
                message.Headers.TryAddWithoutValidation(name, value);
                continue;
            }
            if (content == null)
                continue;
            content.Headers.TryAddWithoutValidation(name, value);
            typed |= string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase);
        }

        if (content != null)
        {
            if (!typed)
                content.Headers.TryAddWithoutValidation("Content-Type", DefaultContentType);
            message.Content = content;
        }
        return message;
    }

    private static async Task<ScriptWebResult> ReadAsync(HttpResponseMessage response, string url, WebMethod method,
        CancellationToken token)
    {
        string headers = ScriptWebHeaders.Format(response, MaxResponseHeaderChars);
        if (headers.Length > MaxResponseHeaderChars)
            return ScriptWebResult.Failed(url, $"The response headers are longer than {MaxResponseHeaderChars} characters");

        string body = string.Empty;
        if (method != WebMethod.HEAD)
        {
            if (response.Content.Headers.ContentLength > MaxResponseBodyBytes)
                return ScriptWebResult.Failed(url, TooLarge());

            // stop the moment the byte cap is crossed. with decompression on this counts decompressed bytes, the
            // number that matters
            var buffer = new MemoryStream();
            var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var chunk = new byte[ReadChunk];
                int read;
                while ((read = await stream.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false)) > 0)
                {
                    if (buffer.Length + read > MaxResponseBodyBytes)
                        return ScriptWebResult.Failed(url, TooLarge());
                    buffer.Write(chunk, 0, read);
                }
            }

            body = Decode(buffer.GetBuffer(), (int)buffer.Length, response.Content.Headers.ContentType?.CharSet);
            if (body.Length > MaxResponseBodyChars)
                return ScriptWebResult.Failed(url, $"The response body is longer than {MaxResponseBodyChars} characters");
        }

        return new ScriptWebResult(WebOutcome.Response, (int)response.StatusCode, body, headers, url, string.Empty);
    }

    private static string Decode(byte[] bytes, int length, string? charset)
    {
        var encoding = EncodingFor(charset);
        var preamble = encoding.Preamble;
        int start = preamble.Length > 0 && length >= preamble.Length && bytes.AsSpan(0, preamble.Length).SequenceEqual(preamble)
            ? preamble.Length
            : 0;
        return encoding.GetString(bytes, start, length - start);
    }

    private static Encoding EncodingFor(string? charset)
    {
        var name = charset?.Trim().Trim('"', '\'');
        if (string.IsNullOrEmpty(name))
            return Utf8;
        try
        {
            return Encoding.GetEncoding(name, EncoderFallback.ReplacementFallback, BadBytes);
        }
        catch (ArgumentException)
        {
        }
        try
        {
            var legacy = CodePagesEncodingProvider.Instance.GetEncoding(name, EncoderFallback.ReplacementFallback, BadBytes);
            if (legacy != null)
                return legacy;
        }
        catch (ArgumentException)
        {
        }
        return Utf8;
    }

    // never a stack trace or request contents. hopExpired = timeout even if a cut-off body surfaced as an IO error
    private static ScriptWebResult Failure(Exception ex, string url, string host, TimeSpan timeout, CancellationToken cancel,
        bool hopExpired)
    {
        if (cancel.IsCancellationRequested)
            return ScriptWebResult.Failed(url, "Cancelled");
        var blocked = Find<WebAddressBlockedException>(ex);
        if (blocked != null)
            return ScriptWebResult.Failed(url, blocked.Message);
        if (hopExpired)
            return ScriptWebResult.Failed(url, TimedOut(timeout));
        if (ex is OperationCanceledException)
        {
            return ScriptWebResult.Failed(url, ex.InnerException is TimeoutException
                ? $"Could not connect to {host} in time"
                : TimedOut(timeout));
        }

        var socket = Find<SocketException>(ex);
        if (socket != null)
        {
            return ScriptWebResult.Failed(url, socket.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain
                ? $"Could not find {host}"
                : $"Could not connect to {host}");
        }
        if (Find<AuthenticationException>(ex) != null)
            return ScriptWebResult.Failed(url, $"Could not make a secure connection to {host}");

        if (ex is HttpRequestException http)
        {
            switch (http.HttpRequestError)
            {
                case HttpRequestError.NameResolutionError:
                    return ScriptWebResult.Failed(url, $"Could not find {host}");
                case HttpRequestError.ConnectionError:
                    return ScriptWebResult.Failed(url, $"Could not connect to {host}");
                case HttpRequestError.SecureConnectionError:
                    return ScriptWebResult.Failed(url, $"Could not make a secure connection to {host}");
                case HttpRequestError.ConfigurationLimitExceeded:
                    return ScriptWebResult.Failed(url, $"The response headers are longer than {MaxResponseHeaderChars} characters");
                case HttpRequestError.ResponseEnded:
                    return ScriptWebResult.Failed(url, $"{host} closed the connection before the response was complete");
                case HttpRequestError.InvalidResponse:
                case HttpRequestError.HttpProtocolError:
                    return ScriptWebResult.Failed(url, $"{host} sent a response that is not valid HTTP");
            }
        }
        if (ex is IOException)
            return ScriptWebResult.Failed(url, $"The connection to {host} failed");
        return ScriptWebResult.Failed(url, $"The request to {host} failed");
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

    private static string TimedOut(TimeSpan timeout) => $"Timed out after {timeout.TotalSeconds:0.#} s";

    private static string TooLarge() => $"The response body is larger than {MaxResponseBodyBytes / (1024 * 1024)} MiB";

    private static bool IsWebScheme(Uri url)
        => url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps;

    private static bool CarriesBody(WebMethod method)
        => method is WebMethod.POST or WebMethod.PUT or WebMethod.PATCH or WebMethod.DELETE;

    private static bool IsRedirect(HttpStatusCode status)
        => (int)status is 301 or 302 or 303 or 307 or 308;

    // 301/302 turn POST into GET, 303 turns anything but GET/HEAD into GET and drops the body. 307/308 repeat the
    // request as is
    private static (WebMethod Method, byte[]? Body) Redirected(HttpStatusCode status, WebMethod method, byte[]? body)
    {
        switch ((int)status)
        {
            case 301:
            case 302:
                return method == WebMethod.POST ? (WebMethod.GET, null) : (method, body);
            case 303:
                return method is WebMethod.GET or WebMethod.HEAD ? (method, null) : (WebMethod.GET, null);
            default:
                return (method, body);
        }
    }

    private static bool SameOrigin(Uri a, Uri b)
        => string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
           && string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase)
           && a.Port == b.Port;

    // credentials for one origin never follow a redirect to another
    private static void DropCredentials(List<KeyValuePair<string, string>> headers)
    {
        headers.RemoveAll(header =>
            string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase)
            || string.Equals(header.Key, "Cookie", StringComparison.OrdinalIgnoreCase));
    }

    private static HttpMethod ToHttpMethod(WebMethod method) => method switch
    {
        WebMethod.POST => HttpMethod.Post,
        WebMethod.PUT => HttpMethod.Put,
        WebMethod.PATCH => HttpMethod.Patch,
        WebMethod.DELETE => HttpMethod.Delete,
        WebMethod.HEAD => HttpMethod.Head,
        WebMethod.OPTIONS => HttpMethod.Options,
        _ => HttpMethod.Get,
    };
}
