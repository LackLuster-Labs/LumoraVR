// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// only the owner publishes synchronized fields and receivers apply the whole snapshot before OnDeserialization
// a missing owner falls back to the host and continuous updates publish at most every 0.1 s
// network events run once on each target and immediately on the sender - xlinka
public sealed partial class PackageScriptLowerer
{
    private const string SyncComponent = "ScriptObjectSync";
    private const string PublishName = "fields";
    private const string StampKey = "~";
    private const float ContinuousSeconds = 0.1f;

    private string? _syncMode;
    private string? _syncWanted, _syncCount, _syncStamp, _syncLast, _syncNext;
    private string? _syncSend, _syncTake;

    // ---------------------------------------------------------------- the owner

    // who the object's scripts take for its owner: the one its ScriptObjectSync holds while they are here, else the host
    private LoomExpression OwnerOf(LoomExpression obj)
    {
        var held = Node("ReferenceTarget", "user", ("reference", Node("ReferenceNamed", "component,string",
            ("component", Node("FindComponent", "slot,string,bool", ("slot", obj), ("type", Lit(SyncComponent)))), ("name", Lit("Owner")))));
        return Node("Fallback", "user", ("value", held), ("fallback", Node("SessionHostUser", null)));
    }

    private LoomExpression IsLocal(LoomExpression user) => Port(Node("IsSame", "user", ("a", user), ("b", Node("MachineUser", null))), "same");

    // ---------------------------------------------------------------- the sync mode and the synced fields

    private static bool IsSyncedMember(PackageScriptMember field)
        => field.Kind == PackageScriptMemberKind.Field && !field.Is("static") && !field.Is("const") && field.HasAttribute("UdonSynced");

    // the class sync mode overrides the saved instance setting - xlinka
    private string SyncMode()
    {
        if (_syncMode != null)
            return _syncMode;
        string? declared = null;
        for (var at = _class; at != null && declared == null; at = at.Base)
        {
            foreach (var part in at.Parts)
            {
                foreach (var attribute in part.Attributes)
                {
                    if (attribute.Name is "UdonBehaviourSyncMode" or "UdonBehaviourSyncModeAttribute" || attribute.Name.EndsWith(".UdonBehaviourSyncMode", System.StringComparison.Ordinal))
                        declared = attribute.Arguments.Count > 0 ? LastName(attribute.Arguments[0].Value) : "Any";
                }
            }
        }
        _syncMode = declared switch
        {
            "None" or "NoVariableSync" => "none",
            "Continuous" => "continuous",
            "Manual" => "manual",
            _ => _instance.SyncMethod switch
            {
                1 => "none",
                2 => "continuous",
                3 => "manual",
                _ => AsksToPublish() ? "manual" : "continuous",
            },
        };
        return _syncMode;
    }

    private bool AsksToPublish()
    {
        foreach (var method in _class.AllMethods())
        {
            foreach (var body in new[] { method.Body, method.Getter, method.Setter })
            {
                if (body == null)
                    continue;
                foreach (var expression in PackageScriptWalk.Expressions(body))
                {
                    var stack = new Stack<PackageScriptExpression>();
                    stack.Push(expression);
                    while (stack.Count > 0)
                    {
                        var e = stack.Pop();
                        if (e.Kind == PackageScriptExpressionKind.Invoke && e.Target != null && LastName(e.Target) == "RequestSerialization")
                            return true;
                        foreach (var child in PackageScriptWalk.Children(e))
                            stack.Push(child);
                    }
                }
            }
        }
        return false;
    }

    private bool Publishes => SyncMode() != "none" && _class.AllFields().Any(IsSyncedMember);

    // the fields one publish carries, in the order the class lays them out
    private List<FieldSlot> SyncedFields()
    {
        var list = new List<FieldSlot>();
        if (SyncMode() == "none")
            return list;
        foreach (var member in _class.AllFields())
        {
            if (!IsSyncedMember(member) || !_fields.TryGetValue(member.Name, out var slot))
                continue;
            if (slot.Stored == null || slot.Type.Loom == null || slot.Type.IsComposite)
            {
                _report.Notes.Add($"{member.Name}: a synced {slot.Type.Name} stays on each machine");
                continue;
            }
            list.Add(slot);
        }
        return list;
    }

    private void SyncSymbols()
    {
        if (_syncWanted != null)
            return;
        _syncWanted = Symbol("syncWanted");
        _syncCount = Symbol("syncCount");
        _syncStamp = Symbol("syncStamp");
        _syncLast = Symbol("syncLast");
        _syncNext = Symbol("syncNext");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "bool", Name = _syncWanted });
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "int", Name = _syncCount });
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "string", Name = _syncStamp });
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "string", Name = _syncLast });
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = "double", Name = _syncNext });
    }

    // RequestSerialization, this script's own or one another script calls on it: publish at the end of the frame
    private void DeclareSyncRequest()
    {
        if (!Publishes)
            return;
        var member = new PackageScriptMember { Kind = PackageScriptMemberKind.Method, Name = "RequestSerialization" };
        var slot = new FunctionSlot { Member = member, Kind = "sync request" };
        slot.Name = slot.Alias = FunctionName("RequestSerialization");
        _functions[slot] = slot;
    }

    private void LowerSyncRequest(Context c)
    {
        SyncSymbols();
        c.Emit(Write(_syncWanted!, Lit(true)));
    }

    private FunctionSlot? SyncRequestOf(PackageScriptLowerer face) => face._functions.Values.FirstOrDefault(f => f.Kind == "sync request");

    private Val RequestSync(Val target, Context c, int line)
    {
        if (target.IsThis)
        {
            if (SyncRequestOf(this) is { } own)
                return CallUser(own, new List<PackageScriptArgument>(), c, line, wantValue: false);
            // a script that syncs nothing asks for nothing
            _report.Calls++;
            _report.CallsDropped++;
            return new Val(null, PackageScriptType.Void);
        }
        if (target.Type.Kind == PackageScriptTypeKind.Behaviour && SyncRequestOf(FaceOf(target.Type.Class!)) is { } other)
            return RunOther(target, other, new List<PackageScriptArgument>(), c, line, wantValue: false);
        _report.Calls++;
        _report.CallsDropped++;
        return new Val(null, PackageScriptType.Void);
    }

    // ---------------------------------------------------------------- publish and take

    private void NetworkEvents(LoomBlock start, LoomBlock frame)
    {
        OwnershipEvent();
        var fields = SyncedFields();
        if (fields.Count == 0)
            return;
        SyncSymbols();
        var self = new LoomNameExpression { Name = SelfBinding() };
        _syncSend = Symbol("SyncSend");
        _syncTake = Symbol("SyncTake");
        _functionNames.Add(_syncSend);
        _functionNames.Add(_syncTake);

        // the owner's publish: every field in one synced value, stamped with who sent it and how many it has sent
        var send = new LoomFunctionItem { Name = _syncSend, Parameters = new List<LoomParameter> { new() { Type = "bool", Name = "force" } } };
        var inside = new LoomBlock();
        if (Method("OnPreSerialization") is { } pre)
            inside.Statements.Add(CallStatement(pre.Alias));
        var json = Symbol("syncJson");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = "jsonobject", Name = json });
        inside.Statements.Add(Write(json, Node("JsonEmptyObject", null)));
        foreach (var field in fields)
        {
            inside.Statements.Add(Write(json, Port(Node("JsonSet", field.Type.Loom, ("object", new LoomNameExpression { Name = json }),
                ("key", Lit(field.Member.Name)), ("value", new LoomNameExpression { Name = field.Stored! })), "result")));
        }
        var textLocal = Symbol("syncText");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = "string", Name = textLocal });
        inside.Statements.Add(Write(textLocal, Node("JsonToText", null, ("json", new LoomNameExpression { Name = json }))));
        var text = new LoomNameExpression { Name = textLocal };
        var stamp = Share(Node("Concat", "string,string,string", ("a", Node("ToText", "int", ("value", Node("UserSessionNumber", "user", ("user", Node("MachineUser", null)))))),
            ("b", Lit(":")), ("c", Node("ToText", "int", ("value", new LoomNameExpression { Name = _syncCount! })))), "syncStampText");
        var publish = new LoomBlock();
        publish.Statements.Add(Write(_syncLast!, text));
        publish.Statements.Add(new LoomAssignStatement { Name = _syncCount!, Kind = LoomAssignKind.Increment });
        publish.Statements.Add(new LoomNodeStatement
        {
            Call = Node("WriteSynced", "string", ("name", Lit(PublishName)), ("value", Node("JsonToText", null, ("json", Port(Node("JsonSet", "string",
                ("object", new LoomNameExpression { Name = json }), ("key", Lit(StampKey)), ("value", stamp)), "result"))))),
        });
        publish.Statements.Add(Write(_syncStamp!, stamp));
        if (Method("OnPostSerialization") is { } post)
            publish.Statements.Add(CallStatement(post.Alias));
        var changed = Node("Or", "bool,bool", ("a", Port(new LoomNameExpression { Name = _syncSend }, "force")),
            ("b", Node("NotEqual", "string,string", ("a", text), ("b", new LoomNameExpression { Name = _syncLast! }))));
        inside.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", changed)), Main = publish });
        send.Body.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", IsLocal(OwnerOf(self)))), Main = inside });
        _functionItems.Add(send);

        // a publish that landed from another machine: every field taken, then OnDeserialization, once per stamp
        var take = new LoomFunctionItem { Name = _syncTake, Parameters = new List<LoomParameter>() };
        var took = Symbol("syncTook");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = "jsonobject", Name = took });
        take.Body.Statements.Add(Write(took, Port(Node("JsonParseObject", null, ("text", Port(Node("ReadSynced", "string", ("target", Node("SelfSlot", null)),
            ("name", Lit(PublishName))), "value"))), "object")));
        var theirs = Share(Node("JsonGet", "string", ("object", new LoomNameExpression { Name = took }), ("key", Lit(StampKey))), "syncTheirs");
        var apply = new LoomBlock();
        apply.Statements.Add(Write(_syncStamp!, Port(theirs, "value")));
        foreach (var field in fields)
        {
            var landed = Port(Node("JsonGet", field.Type.Loom, ("object", new LoomNameExpression { Name = took }), ("key", Lit(field.Member.Name))), "value");
            // a field with a change entry runs it as its new value lands
            var context = new Context(this, null, apply);
            context.Push();
            if (!Watched(field.Member.Name, landed, context))
                apply.Statements.Add(Write(field.Stored!, landed));
            context.Pop();
        }
        if (Method("OnDeserialization") is { } deserialized)
        {
            apply.Statements.Add(CallStatement(deserialized.Alias));
            _report.EventsMapped++;
        }
        var fresh = Node("And", "bool,bool", ("a", Port(theirs, "found")), ("b", Node("NotEqual", "string,string", ("a", Port(theirs, "value")), ("b", new LoomNameExpression { Name = _syncStamp! }))));
        take.Body.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", fresh)), Main = apply });
        _functionItems.Add(take);

        var heard = Symbol("e_synced");
        AddEvent(Event("OnSyncedChanged"), heard, Block(new LoomNodeStatement
        {
            Keyword = "if",
            Call = KeywordCall("if", ("condition", Node("IsEqual", "string,string", ("a", Port(new LoomNameExpression { Name = heard }, "name")), ("b", Lit(PublishName))))),
            Main = Block(CallStatement(_syncTake)),
        }));

        // a late joiner, or a world loaded from a save, takes what is there after its own start. the first owner puts
        // up what it starts with so a joiner always finds something
        start.Statements.Add(CallStatement(_syncTake));
        start.Statements.Add(new LoomNodeStatement
        {
            Keyword = "if",
            Call = KeywordCall("if", ("condition", Node("Not", "bool", ("value", Port(Node("ReadSynced", "string", ("target", Node("SelfSlot", null)), ("name", Lit(PublishName))), "found"))))),
            Main = Block(Write(_syncWanted!, Lit(true))),
        });

        var flush = new LoomBlock();
        flush.Statements.Add(Write(_syncWanted!, Lit(false)));
        flush.Statements.Add(SendCall(true));
        frame.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", new LoomNameExpression { Name = _syncWanted! })), Main = flush });
        if (SyncMode() == "continuous")
        {
            var now = Port(Node("WorldTime", null), "seconds");
            var tick = new LoomBlock();
            tick.Statements.Add(Write(_syncNext!, Node("Add", "double,double", ("a", now), ("b", LitDouble(ContinuousSeconds)))));
            tick.Statements.Add(SendCall(false));
            frame.Statements.Add(new LoomNodeStatement
            {
                Keyword = "if",
                Call = KeywordCall("if", ("condition", Node("GreaterOrEqual", "double,double", ("a", now), ("b", new LoomNameExpression { Name = _syncNext! })))),
                Main = tick,
            });
        }
    }

    private LoomNodeStatement SendCall(bool force)
    {
        var call = new LoomCall { Name = _syncSend! };
        call.Arguments.Add(new LoomArgument { Name = "force", Value = Lit(force) });
        return new LoomNodeStatement { Call = call };
    }

    // the owner changing, by a write or by the one holding it leaving, every machine sees it the frame after
    private void OwnershipEvent()
    {
        var fn = Method("OnOwnershipTransferred", 1) ?? Method("OnOwnershipTransferred");
        if (fn == null)
            return;
        var self = new LoomNameExpression { Name = SelfBinding() };
        var hear = new LoomCall { Name = "WhenChanged", Signature = "user" };
        hear.Arguments.Add(new LoomArgument { Name = "value", Value = OwnerOf(self) });
        var call = new LoomCall { Name = fn.Alias };
        if (fn.Parameters.Count == 1)
            call.Arguments.Add(new LoomArgument { Name = fn.Parameters[0].Port, Value = OwnerOf(self) });
        AddEvent(hear, null, Block(new LoomNodeStatement { Call = call }));
        _report.EventsMapped++;
    }

    // ---------------------------------------------------------------- events for other machines


    // SendCustomNetworkEvent: all 0, owner 1, others 2, self 3. a name starting with an underscore is a script's own and
    // is never sent: the call does nothing, here or anywhere
    private Val NetworkEvent(Val target, List<PackageScriptArgument> arguments, Context c, int line)
    {
        var who = Convert(Expression(arguments[0].Value, c, PackageScriptType.Int), PackageScriptType.Int, c, line);
        var nameExpression = arguments[1].Value;
        var named = Convert(Expression(nameExpression, c, PackageScriptType.String), PackageScriptType.String, c, line).Expr ?? Lit(string.Empty);
        var constant = ConstantName(nameExpression, c);
        if (!target.IsThis && target.Expr == null || constant != null && (constant.Length == 0 || constant[0] == '_'))
        {
            _report.Calls++;
            _report.CallsDropped++;
            return new Val(null, PackageScriptType.Void);
        }
        _report.Calls++;
        _report.CallsReal++;
        if (constant != null)
        {
            SendNamed(target, who, nameExpression, named, c, line);
            return new Val(null, PackageScriptType.Void);
        }
        var open = new LoomNodeStatement
        {
            Keyword = "if",
            Call = KeywordCall("if", ("condition", Node("Not", "bool", ("value", Node("StartsWith", null, ("text", named), ("start", Lit("_"))))))),
            Main = new LoomBlock(),
        };
        c.Emit(open);
        Inside(c, open.Main, () => SendNamed(target, who, nameExpression, named, c, line));
        return new Val(null, PackageScriptType.Void);
    }

    private void SendNamed(Val target, Val who, PackageScriptExpression nameExpression, LoomExpression named, Context c, int line)
    {
        var home = target.IsThis ? Node("SelfSlot", null) : target.Expr!;
        var obj = ObjectOf(target)!;
        var sync = Share(Node("FindComponent", "slot,string,bool", ("slot", obj), ("type", Lit(SyncComponent))), "objectSync");
        void Send(LoomExpression to)
        {
            c.Emit(new LoomNodeStatement
            {
                Call = Node("CallComponentMethod", "receiver:slot,named:string,who:int|sent:bool", ("component", sync), ("method", Lit("Send")),
                    ("receiver", home), ("named", named), ("who", to)),
            });
        }
        void Here() => SendByName(target, nameExpression, c, line, wantValue: false);
        var ownerHere = IsLocal(OwnerOf(obj));
        if (who.Expr is LoomLiteral { Kind: LoomLiteralKind.Number } literal)
        {
            switch ((int)literal.Number)
            {
                case 3:
                    Here();
                    break;
                case 1:
                    {
                        var branch = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", ownerHere)), Main = new LoomBlock(), Else = new LoomBlock() };
                        c.Emit(branch);
                        Inside(c, branch.Main, Here);
                        Inside(c, branch.Else, () => Send(Lit(1)));
                        break;
                    }
                case 2:
                    Send(Lit(2));
                    break;
                default:
                    Send(Lit(0));
                    Here();
                    break;
            }
            return;
        }
        var held = Share(who.Expr ?? Lit(0), "who");
        LoomExpression Is(int value) => Node("IsEqual", "int,int", ("a", held), ("b", Lit(value)));
        var self = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", Is(3))), Main = new LoomBlock(), Else = new LoomBlock() };
        c.Emit(self);
        Inside(c, self.Main, Here);
        Inside(c, self.Else, () =>
        {
            var mine = Node("And", "bool,bool", ("a", Is(1)), ("b", ownerHere));
            var owner = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", mine)), Main = new LoomBlock(), Else = new LoomBlock() };
            c.Emit(owner);
            Inside(c, owner.Main, Here);
            Inside(c, owner.Else, () =>
            {
                Send(held);
                var all = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", Is(0))), Main = new LoomBlock() };
                c.Emit(all);
                Inside(c, all.Main, Here);
            });
        });
    }
}
