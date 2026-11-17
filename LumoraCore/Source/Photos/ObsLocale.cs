// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Photos;

public static class ObsLocale
{
    public static readonly LocaleText Disposed = "Camera.Obs.Disposed".AsLocale("This OBS link has been disposed");
    public static LocaleText NotAnAddress(string where) => "Camera.Obs.NotAnAddress".AsLocale("Not an OBS address: {0}", where);
    public static readonly LocaleText Cancelled = "Camera.Obs.Cancelled".AsLocale("Connecting to OBS was cancelled");
    public static LocaleText NotHello(string where) => "Camera.Obs.NotHello".AsLocale("{0} answered, but not with an obs-websocket v5 hello", where);
    public static readonly LocaleText NoChallenge = "Camera.Obs.NoChallenge".AsLocale("OBS asked for authentication without a challenge and salt");
    public static readonly LocaleText NeedsPassword = "Camera.Obs.NeedsPassword".AsLocale(
        "OBS needs a password: authentication is on in its WebSocket Server Settings");
    public static readonly LocaleText NotIdentified = "Camera.Obs.NotIdentified".AsLocale("OBS did not confirm the identify");
    public static LocaleText NoAnswer(string where, string seconds) => "Camera.Obs.NoAnswer".AsLocale(
        "OBS at {0} did not answer within {1} s", where, seconds);
    public static LocaleText Unreachable(string where, string why) => "Camera.Obs.Unreachable".AsLocale(
        "Could not reach OBS at {0}: {1} Is the WebSocket server on in OBS (Tools, WebSocket Server Settings)?", where, why);
    public static LocaleText NotJson(string where) => "Camera.Obs.NotJson".AsLocale("OBS at {0} sent something that is not JSON", where);
    public static LocaleText CouldNotConnect(string where, string why) => "Camera.Obs.CouldNotConnect".AsLocale(
        "Could not connect to OBS at {0}: {1}", where, why);
    public static LocaleText Lost(string why) => "Camera.Obs.Lost".AsLocale("Lost the connection to OBS: {0}", why);
    public static readonly LocaleText ObsClosed = "Camera.Obs.ObsClosed".AsLocale("OBS was closed");
    public static readonly LocaleText TheRequest = "Camera.Obs.TheRequest".AsLocale("the request");
    public static LocaleText Refused(object request, object reason, int code) => "Camera.Obs.Refused".AsLocale(
        "OBS refused {0}: {1} (code {2})", request, reason, code);
    public static LocaleText RequestTimedOut(object request, string seconds) => "Camera.Obs.RequestTimedOut".AsLocale(
        "OBS did not answer {0} within {1} s", request, seconds);
    public static readonly LocaleText NotConnected = "Camera.Obs.NotConnected".AsLocale("Not connected to OBS");
    public static readonly LocaleText ConnectionClosed = "Camera.Obs.ConnectionClosed".AsLocale("The connection to OBS closed");

    public static readonly LocaleText BadPassword = "Camera.Obs.Close.BadPassword".AsLocale("OBS rejected the password (authentication failed)");
    public static readonly LocaleText BadVersion = "Camera.Obs.Close.BadVersion".AsLocale("OBS does not speak this RPC version");
    public static readonly LocaleText SessionEnded = "Camera.Obs.Close.SessionEnded".AsLocale("OBS ended the session");
    public static readonly LocaleText NoFeature = "Camera.Obs.Close.NoFeature".AsLocale("OBS does not support a feature this link asked for");
    public static readonly LocaleText Closed = "Camera.Obs.Close.Closed".AsLocale("OBS closed the connection");
    public static LocaleText ClosedCode(int code) => "Camera.Obs.Close.Code".AsLocale("OBS closed the connection (code {0})", code);
    public static LocaleText WithDetail(object text, string detail) => "Camera.Obs.Close.Detail".AsLocale("{0}: {1}", text, detail);

    public static readonly LocaleText UnknownRequest = "Camera.Obs.Code.UnknownRequest".AsLocale("unknown request type");
    public static readonly LocaleText NotReady = "Camera.Obs.Code.NotReady".AsLocale("OBS is not ready yet");
    public static readonly LocaleText AlreadyRunning = "Camera.Obs.Code.AlreadyRunning".AsLocale("the output is already running");
    public static readonly LocaleText NotRunning = "Camera.Obs.Code.NotRunning".AsLocale("the output is not running");
    public static readonly LocaleText NotFound = "Camera.Obs.Code.NotFound".AsLocale("not found");
    public static readonly LocaleText NoReason = "Camera.Obs.Code.NoReason".AsLocale("no reason given");
}
