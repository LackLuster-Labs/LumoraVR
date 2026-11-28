// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void RestWorld()
    {
        // move feet on the users own machine and preserve facing
        // no user ends flow - xlinka
        On("SetFeetPosition", s =>
        {
            if (!s.Wired("UserRoot"))
            {
                s.OpEnds("");
                return;
            }
            string place = s.Add("PlaceFeet");
            s.In("UserRoot", place, "user");
            s.In("Position", place, "position", new[] { 0d, 0d, 0d });
            Rest.UnlessNobody(s, "UserRoot", place);
            s.Exit("Next", place, "next");
        });

        // the package fires this when its nodes load from saved data. an import is one such load so the first start
        // after import, once on any machine and stored with the object, stands in for it and our On Loaded covers
        // every load after. a plain start would fire on every bloody machine -xlinka
        On("OnLoaded", s =>
        {
            if (!s.Wired("Trigger"))
                return;
            string either = s.Add("FlowRelay");
            s.Exit("Trigger", either, "next");
            s.Flow(s.Add("OnLoaded"), "next", either);
            string start = s.Add("OnStart");
            string once = s.Add("SyncedOnce");
            s.Flow(start, "next", once);
            s.Flow(once, "next", either);
        });

        // the picture is made on a temp slot under the script, its address kept and the slot removed. the package
        // returns an asset address too
        // ours is always a PNG at the camera's texture size, the requested resolution, format and quality are ignored -xlinka
        if (TryGet("RenderToTextureAsset", out var unrendered))
        {
            On("RenderToTextureAsset", s =>
            {
                if (s.Unset("Camera"))
                {
                    unrendered(s);
                    return;
                }
                if (!s.Wired("Resolution") || Rest.ConstantLanes(s, "Resolution") is { Length: 2 } size && System.Math.Min(size[0], size[1]) <= 0)
                {
                    s.Problem("renders at no size, so it never renders, as there");
                    s.OpEnds("");
                    s.OutConstant("RenderedAssetURL", null);
                    return;
                }
                string address = s.Add("StoredValue", "uri");
                s.Out("RenderedAssetURL", address, "value");
                string self = s.Add("SelfSlot");
                string make = s.Add("CreateChild");
                s.Wire(self, "slot", make, "parent");
                s.Set(make, "name", "Picture");
                s.Op("", make);
                string holder = s.Add("StoredValue", "slot");
                string hold = s.Add("WriteValue", "slot");
                s.Set(hold, "var", holder);
                s.Wire(make, "child", hold, "value");
                s.Flow(make, "next", hold);
                string render = s.Add("RenderToTexture");
                s.In("Camera", render, "camera");
                s.Wire(holder, "value", render, "slot");
                s.Flow(hold, "next", render);
                s.Exit("OnRenderStarted", render, "next");

                string image = s.Add("FindComponent");
                s.Wire(holder, "value", image, "slot");
                s.Set(image, "type", "ImageProvider");
                string field = s.Add("FieldNamed", "uri");
                s.Wire(image, "component", field, "component");
                s.Set(field, "name", "URL");
                string read = s.Add("GetField", "uri");
                s.Wire(field, "field", read, "field");
                string keep = s.Add("WriteValue", "uri");
                s.Set(keep, "var", address);
                s.Wire(read, "result", keep, "value");
                s.Flow(render, "rendered", keep);
                string clear = s.Add("WriteValue", "uri");
                s.Set(clear, "var", address);
                s.Flow(render, "failed", clear);
                foreach (var (from, call) in new[] { (keep, "OnRendered"), (clear, "OnFailed") })
                {
                    string drop = s.Add("DestroySlot");
                    s.Wire(holder, "value", drop, "slot");
                    s.Flow(from, "next", drop);
                    s.Exit(call, drop, "next");
                }
            });
        }
    }

    private static partial class Rest
    {
        // null user stops the flow before node, like a package node that needs a user. any user goes on
        public static void UnlessNobody(PackageNodeScope s, string input, string node)
        {
            string none = s.Add("IsNull", "user");
            s.In(input, none, "value");
            string check = s.Add("If");
            s.Wire(none, "null", check, "condition");
            s.Op("", check);
            s.Flow(check, "false", node);
        }

        // lanes of a constant feeding the input, null if it isn't a constant
        public static double[]? ConstantLanes(PackageNodeScope s, string input)
        {
            if (s.Feeder(input) is not { Class: "ValueInput" or "GlobalValue" } constant)
                return null;
            return PackageGraphWriter.ToValue(constant.Stored("Value"), null) is { Kind: GraphValueKind.Numbers } value ? value.Numbers : null;
        }
    }
}
