// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// downloads use the local scripts HTTP permissions and contact events run on the touching users machine - xlinka
public sealed partial class PackageScriptLowerer
{
    private const string DownloadType = "VRC.SDK3.StringLoading.IVRCStringDownload";

    // downloads wait on a separate flow so the caller can continue
    // only HTTP 200..299 reaches the success event - xlinka
    private bool _downloads;

    private Val StringDownload(List<PackageScriptArgument> arguments, Context c, int line)
    {
        _report.Calls++;
        var asked = Convert(Expression(arguments[0].Value, c, PackageScriptType.String), PackageScriptType.String, c, line).Expr ?? Lit(string.Empty);
        var success = Method("OnStringLoadSuccess", 1);
        var error = Method("OnStringLoadError", 1);
        if (arguments.Count > 1)
            Expression(arguments[1].Value, c, null);
        if (success == null && error == null || _api.Find(DownloadType) is not { } downloadApi)
        {
            _report.CallsDropped++;
            return new Val(null, PackageScriptType.Void);
        }
        _report.CallsReal++;
        var tag = _class.Name + " download";
        c.Emit(new LoomNodeStatement { Call = Node("SendSignalWithValue", "string", ("target", Node("SelfSlot", null)), ("tag", Lit(tag)), ("value", asked)) });
        if (_downloads)
            return new Val(null, PackageScriptType.Void);
        _downloads = true;
        var heard = Symbol("e_download");
        var url = Port(new LoomNameExpression { Name = heard }, "value");
        var type = PackageScriptType.OfApi(downloadApi);
        var alias = Temp("download");
        var answer = new LoomNameExpression { Name = alias };
        var request = new LoomNodeStatement { Call = Node("HttpRequest", null, ("url", url)), Alias = alias };
        LoomBlock Answer(FunctionSlot? fn, LoomExpression result, LoomExpression problem, LoomExpression code)
        {
            var block = new LoomBlock();
            if (fn == null)
                return block;
            var info = new Val(null, type)
            {
                Parts = new Dictionary<string, LoomExpression?>(System.StringComparer.Ordinal)
                {
                    ["Result"] = result,
                    ["Error"] = problem,
                    ["ErrorCode"] = code,
                    ["Url"] = url,
                },
            };
            Inside(c, block, () => CallUser(fn, new List<PackageScriptArgument> { new() { Value = Literalised(info) } }, c, line, wantValue: false));
            return block;
        }
        var status = Port(answer, "status");
        var good = Node("And", "bool,bool", ("a", Node("GreaterOrEqual", "int,int", ("a", status), ("b", Lit(200)))),
            ("b", Node("LessThan", "int,int", ("a", status), ("b", Lit(300)))));
        var response = new LoomBlock();
        response.Statements.Add(new LoomNodeStatement
        {
            Keyword = "if",
            Call = KeywordCall("if", ("condition", good)),
            Main = Answer(success, Port(answer, "content"), Lit(string.Empty), status),
            Else = Answer(error, Port(answer, "content"), Node("Concat", "string,string", ("a", Lit("HTTP ")), ("b", Node("ToText", "int", ("value", status)))), status),
        });
        request.Exits.Add(new LoomExitBlock { Exit = "response", Block = response });
        request.Exits.Add(new LoomExitBlock { Exit = "failed", Block = Answer(error, Lit(string.Empty), Port(answer, "error"), Lit(0)) });
        request.Exits.Add(new LoomExitBlock { Exit = "denied", Block = Answer(error, Lit(string.Empty), Lit("the address is not one this world may reach"), Lit(0)) });
        var hear = new LoomCall { Name = "OnSignalWithValue", Signature = "string" };
        hear.Arguments.Add(new LoomArgument { Name = "tag", Value = Lit(tag) });
        AddEvent(hear, heard, Block(request));
        return new Val(null, PackageScriptType.Void);
    }

    // a hand touching the object's touch pad, on the machine of the person whose hand it is
    private void ContactEvents()
    {
        foreach (var (method, phase) in new[] { ("OnContactEnter", "began"), ("OnContactExit", "ended") })
        {
            var fn = Method(method, 1);
            if (fn == null || fn.Unsupported || !PartsParameter(fn.Parameters[0].Type, fn.Parameters[0].Modifier))
                continue;
            var alias = Symbol("e_" + method);
            var touch = new LoomNameExpression { Name = alias };
            var parts = new Dictionary<string, LoomExpression?>(System.StringComparer.Ordinal);
            foreach (var (part, _) in fn.Parameters[0].Type.Parts!)
            {
                parts[part] = part switch
                {
                    "contactSender" => Port(touch, "user"),
                    "contactPoint" => Node("Multiply", "float3,float3", ("a", Port(Node("ConvertPoint", "slot,slot,float3", ("to", new LoomNameExpression { Name = RootBinding() }),
                        ("point", Port(touch, "point"))), "converted")), ("b", Lanes(-1, 1, 1))),
                    _ => null,
                };
            }
            var body = new LoomBlock();
            var call = new LoomCall { Name = fn.Alias };
            foreach (var (part, _, port) in PartPorts(fn.Parameters[0].Port, fn.Parameters[0].Type))
            {
                if (parts.GetValueOrDefault(part) is { } value)
                    call.Arguments.Add(new LoomArgument { Name = port, Value = value });
            }
            body.Statements.Add(new LoomNodeStatement
            {
                Keyword = "if",
                Call = KeywordCall("if", ("condition", Port(touch, phase))),
                Main = Block(new LoomNodeStatement { Call = call }),
            });
            AddEvent(Event("OnTouched", ("source", new LoomNameExpression { Name = SelfBinding() })), alias, body);
            _report.EventsMapped++;
        }
    }

    // ---------------------------------------------------------------- what the world keeps for each person

    private string? _storePath;

    // one cloud variable per import, a per-person value made on the importer's account the first time it is named,
    // empty when nobody is signed in to own it and every read and write of it then fails as it runs
    private string StorePath()
    {
        if (_storePath != null)
            return _storePath;
        var account = Lumora.Core.CloudVariables.Account;
        var clean = new System.Text.StringBuilder();
        foreach (char ch in _program.StoreKey ?? "package")
            clean.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        var subpath = "worlds." + (clean.Length > 0 ? clean.ToString(0, System.Math.Min(clean.Length, 64)) : "package") + ".playerdata";
        _storePath = account != null && Lumora.Nexus.Cloud.Cdn.CloudVariablePath.IsOwner(account) ? Lumora.Nexus.Cloud.Cdn.CloudVariablePath.Join(account, subpath) : string.Empty;
        if (_storePath.Length > 0)
            Lumora.Core.Assets.Interop.PackageCloudPaths.Need(_program, account!, _storePath, Lumora.Core.Assets.Interop.PackageCloudPaths.DefinitionType("string"), _program.CreateCloudVariables);
        return _storePath;
    }

    // a person's keys go to the store from a flow of its own: the write waits on the store, the method that set them
    // carries straight on, so a method another script runs by name never becomes one that waits
    private bool _keeps;

    private LoomCall Keep(LoomExpression json)
    {
        var tag = _class.Name + " keep";
        if (!_keeps)
        {
            _keeps = true;
            var alias = Symbol("e_keep");
            var hear = new LoomCall { Name = "OnSignalWithValue", Signature = "string" };
            hear.Arguments.Add(new LoomArgument { Name = "tag", Value = Lit(tag) });
            var write = Node("WriteCloudVariable", "string", ("path", Lit(StorePath())), ("value", Port(new LoomNameExpression { Name = alias }, "value")));
            AddEvent(hear, alias, Block(new LoomNodeStatement { Call = write }));
        }
        return Node("SendSignalWithValue", "string", ("target", Node("SelfSlot", null)), ("tag", Lit(tag)), ("value", json));
    }

    // raise the local restored event after either successful loading or failure - xlinka
    private void RestoredEvent()
    {
        var fn = Method("OnPlayerRestored", 1);
        if (fn == null || fn.Unsupported)
            return;
        var request = new LoomNodeStatement { Call = Node("ReadCloudVariable", null, ("path", Lit(StorePath()))) };
        foreach (var exit in new[] { "done", "failed" })
        {
            var call = new LoomCall { Name = fn.Alias };
            call.Arguments.Add(new LoomArgument { Name = fn.Parameters[0].Port, Value = Node("MachineUser", null) });
            request.Exits.Add(new LoomExitBlock { Exit = exit, Block = Block(new LoomNodeStatement { Call = call }) });
        }
        AddEvent(Event("OnStart"), null, Block(request));
        _report.EventsMapped++;
    }

    // a field of another script by a name worked out as it runs: its getter or setter Function by that name, the way a
    // name written out finds it
    private Val? VariableByName(Val target, PackageScriptExpression nameExpression, PackageScriptExpression? value, PackageScriptType? wanted, Context c, int line)
    {
        if (target.IsThis || target.Expr == null)
            return null;
        var name = Convert(Expression(nameExpression, c, PackageScriptType.String), PackageScriptType.String, c, line).Expr ?? Lit(string.Empty);
        if (value == null)
        {
            if (wanted?.Loom == null || wanted.IsComposite)
                return null;
            _report.Calls++;
            _report.CallsReal++;
            var read = new LoomCall { Name = ScriptRun, Signature = Lumora.Script.FunctionSignature.Bar + "result:" + wanted.Loom };
            read.Arguments.Add(new LoomArgument { Name = Lumora.Script.NodeRegistry.ScriptRunTargetPort, Value = target.Expr });
            read.Arguments.Add(new LoomArgument { Name = Lumora.Script.NodeRegistry.ScriptRunFunctionPort, Value = Node("Concat", "string,string", ("a", Lit("get_")), ("b", name)) });
            return new Val(Hoist(read, "result", c, "variable"), wanted);
        }
        var given = Expression(value, c, null);
        if (given.Type.Loom == null || given.Type.IsComposite || given.Expr == null)
            return null;
        _report.Calls++;
        _report.CallsReal++;
        var write = new LoomCall { Name = ScriptRun, Signature = "value:" + given.Type.Loom + Lumora.Script.FunctionSignature.Bar };
        write.Arguments.Add(new LoomArgument { Name = Lumora.Script.NodeRegistry.ScriptRunTargetPort, Value = target.Expr });
        write.Arguments.Add(new LoomArgument { Name = Lumora.Script.NodeRegistry.ScriptRunFunctionPort, Value = Node("Concat", "string,string", ("a", Lit("set_")), ("b", name)) });
        write.Arguments.Add(new LoomArgument { Name = "value", Value = given.Expr });
        c.Emit(new LoomNodeStatement { Call = write });
        return new Val(null, PackageScriptType.Void);
    }
}
