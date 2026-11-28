// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void Web()
    {
        // the client imports as a component, HandlingUser does not. no user handles it until a Connect runs, which
        // still needs an allow
        On("WebsocketTextMessageReceiver", s =>
        {
            if (s.WorldOf("Client") is not WebSocketClient client)
            {
                s.Fail("listens to a websocket client that did not come across");
                return;
            }
            string heard = s.Add("OnWebSocketClientText");
            s.Bind(heard, "source", client, "websocketClient");
            s.Out("Data", heard, "text");
            s.Exit("OnReceived", heard, "next");
        });

        On("WebsocketConnectionEvents", s =>
        {
            if (s.WorldOf("Client") is not WebSocketClient client)
            {
                s.Fail("listens to a websocket client that did not come across");
                return;
            }
            string connected = s.Add("OnWebSocketClientConnected");
            s.Bind(connected, "source", client, "websocketClient");
            s.Exit("OnConnected", connected, "next");
            string closed = s.Add("OnWebSocketClientClosed");
            s.Bind(closed, "source", client, "websocketClient");
            s.Exit("OnDisconnected", closed, "next");
        });

        Map("WebsocketConnect", "ConnectWebSocketClient", null, ins: "Client=client URL=url HandlingUser=handlingUser", ops: "=in", exits: "Next=next");
        Map("WebsocketTextMessageSender", "SendWebSocketText", "websocketClient,string", ins: "Client=client Data=text", ops: "=in",
            exits: "OnSendStart=next OnSent=sent OnSendError=failed");

        Same(s =>
        {
            bool post = s.Node.Class == "POST_String";
            string request = s.Add("HttpRequest");
            string address = s.Add("UrlToText");
            s.In("URL", address, "url");
            s.Wire(address, "text", request, "url");
            s.Set(request, "method", post ? "POST" : "GET");
            if (post)
            {
                s.In("String", request, "body", string.Empty);
                if (!s.Wired("MediaType"))
                    s.Set(request, "headers", "Content-Type: application/json");
                else if (s.Index.ConstantText(s.Node.Ref("MediaType")) is { Length: > 0 } media)
                    s.Set(request, "headers", "Content-Type: " + media);
                else
                {
                    string header = s.Add("Concat", "string,string");
                    s.Set(header, "a", "Content-Type: ");
                    s.In("MediaType", header, "b");
                    s.Wire(header, "result", request, "headers");
                }
            }
            s.Op("", request);
            s.Exit("OnSent", request, "next");
            s.Exit("OnResponse", request, "response");
            s.Exit("OnError", request, "failed");
            s.Exit("OnDenied", request, "denied");
            s.Out("Content", request, "content");
            s.Out("StatusCode", request, "status");
        }, "GET_String", "POST_String");

        // site allow decisions are per host, any port. OSC has its own, per address and port
        On("IsHostAccessAllowed", s =>
        {
            string allowed = s.Add("WebHostAllowed", "string");
            s.In("Host", allowed, "host");
            s.Out("", allowed, "allowed");
        });
        On("RequestHostAccess", s =>
        {
            string ask = s.Add("AskWebHost");
            s.In("Host", ask, "host");
            s.Op("", ask);
            s.Exit("OnGranted", ask, "allowed");
            s.Exit("OnDenied", ask, "denied");
            s.Exit("OnIgnored", ask, "ignored");
        });
    }

}
