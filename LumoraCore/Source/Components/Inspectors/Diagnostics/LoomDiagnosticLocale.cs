// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Local views resolve per peer. Copied diagnostic reports retain English labels.
public static class LoomDiagnosticLocale
{
    public static readonly LocaleText Title = "Loom.Diagnostic.Title".AsLocale("Loom Diagnostic · This client");

    public static readonly LocaleText TabOverview = "Loom.Diagnostic.Tab.Overview".AsLocale("Overview");
    public static readonly LocaleText TabGroups = "Loom.Diagnostic.Tab.Groups".AsLocale("Groups");
    public static readonly LocaleText TabMemory = "Loom.Diagnostic.Tab.Memory".AsLocale("Memory");
    public static readonly LocaleText TabBenchmark = "Loom.Diagnostic.Tab.Benchmark".AsLocale("Benchmark");
    public static readonly LocaleText TabSelfTest = "Loom.Diagnostic.Tab.SelfTest".AsLocale("Self-test");

    public static readonly LocaleText Measuring = "Loom.Diagnostic.Measuring".AsLocale("measuring");
    public static readonly LocaleText None = "Loom.Diagnostic.None".AsLocale("none");
    public static readonly LocaleText NotAvailable = "Loom.Diagnostic.NotAvailable".AsLocale("not available here");
    public static readonly LocaleText Gone = "Loom.Diagnostic.Gone".AsLocale("(gone)");
    public static readonly LocaleText Unnamed = "Loom.Diagnostic.Unnamed".AsLocale("(unnamed)");
    public static readonly LocaleText NotStarted = "Loom.Diagnostic.NotStarted".AsLocale("not started");
    public static readonly LocaleText Running = "Loom.Diagnostic.Running".AsLocale("running");
    public static readonly LocaleText Waiting = "Loom.Diagnostic.Waiting".AsLocale("waiting");
    public static readonly LocaleText NotRun = "Loom.Diagnostic.NotRun".AsLocale("not run");
    public static LocaleText PerSecond(string rate) => "Loom.Diagnostic.PerSecond".AsLocale("{0} a second", rate);
    public static LocaleText Milliseconds(string ms) => "Loom.Diagnostic.Milliseconds".AsLocale("{0} ms", ms);
    public static LocaleText CountLast(int count, string last) => "Loom.Diagnostic.CountLast".AsLocale("{0:N0}, last: {1}", count, last);

    public static readonly LocaleText BandStopped = "Loom.Diagnostic.Band.Stopped".AsLocale("STOPPED");
    public static readonly LocaleText BandIdle = "Loom.Diagnostic.Band.Idle".AsLocale("IDLE");
    public static readonly LocaleText BandLight = "Loom.Diagnostic.Band.Light".AsLocale("LIGHT");
    public static readonly LocaleText BandBusy = "Loom.Diagnostic.Band.Busy".AsLocale("BUSY");
    public static readonly LocaleText BandHeavy = "Loom.Diagnostic.Band.Heavy".AsLocale("HEAVY");

    public static readonly LocaleText SectionGlance = "Loom.Diagnostic.Section.Glance".AsLocale("At a glance");
    public static readonly LocaleText NodeTime = "Loom.Diagnostic.NodeTime".AsLocale("Node time");
    public static readonly LocaleText NodeTimeNone = "Loom.Diagnostic.NodeTime.None".AsLocale("no nodes have run here yet");
    public static LocaleText NodeTimeValue(string average, string peak) => "Loom.Diagnostic.NodeTime.Value".AsLocale(
        "{0} ms a frame, peak {1} ms", average, peak);
    public static readonly LocaleText Share = "Loom.Diagnostic.Share".AsLocale("Share of the update");
    public static LocaleText ShareValue(double percent, string worldMs) => "Loom.Diagnostic.Share.Value".AsLocale(
        "{0:0.#}% of this world's {1} ms update", percent, worldMs);
    public static readonly LocaleText FrameRate = "Loom.Diagnostic.FrameRate".AsLocale("Frame rate");
    public static LocaleText FrameRateValue(float fps, float ms) => "Loom.Diagnostic.FrameRate.Value".AsLocale(
        "{0:0} fps, {1:0.0} ms a frame", fps, ms);
    public static readonly LocaleText Groups = "Loom.Diagnostic.Groups".AsLocale("Groups");
    public static LocaleText GroupCount(int total, int running) => "Loom.Diagnostic.Groups.Count".AsLocale(
        "{0} in this world: {1} running here", total, running);
    public static LocaleText GroupCountStopped(int total, int running, int stopped) => "Loom.Diagnostic.Groups.CountStopped".AsLocale(
        "{0} in this world: {1} running here, {2} not running", total, running, stopped);
    public static readonly LocaleText Heaviest = "Loom.Diagnostic.Heaviest".AsLocale("Heaviest");
    public static readonly LocaleText HeaviestNone = "Loom.Diagnostic.Heaviest.None".AsLocale("nothing is busy");
    public static LocaleText HeaviestValue(string name, string ms, string band) => "Loom.Diagnostic.Heaviest.Value".AsLocale(
        "{0}, {1} ms a frame ({2})", name, ms, band);
    public static readonly LocaleText Calls = "Loom.Diagnostic.Calls".AsLocale("Calls");
    public static LocaleText CallsValue(string calls, string fuel) => "Loom.Diagnostic.Calls.Value".AsLocale(
        "{0} a second, {1} fuel a second", calls, fuel);
    public static readonly LocaleText Warnings = "Loom.Diagnostic.Warnings".AsLocale("Warnings");
    public static readonly LocaleText WarningsNone = "Loom.Diagnostic.Warnings.None".AsLocale("none from the groups running here");
    public static LocaleText WarningsValue(int total) => "Loom.Diagnostic.Warnings.Value".AsLocale(
        "{0:N0} from the groups running here; each group's own are under it", total);
    public static readonly LocaleText GroupMemory = "Loom.Diagnostic.GroupMemory".AsLocale("Group memory");
    public static LocaleText GroupMemoryValue(string bytes, int count) => "Loom.Diagnostic.GroupMemory.Value".AsLocale(
        "{0} in {1} running here", bytes, count);
    public static readonly LocaleText ProcessMemory = "Loom.Diagnostic.ProcessMemory".AsLocale("Process memory");
    public static LocaleText ProcessHeap(string heap) => "Loom.Diagnostic.ProcessMemory.Heap".AsLocale("managed heap {0}", heap);
    public static LocaleText ProcessValue(string workingSet, string heap) => "Loom.Diagnostic.ProcessMemory.Value".AsLocale(
        "{0} working set, managed heap {1}", workingSet, heap);

    public static readonly LocaleText SectionNodes = "Loom.Diagnostic.Section.Nodes".AsLocale("Nodes");
    public static readonly LocaleText Here = "Loom.Diagnostic.Here".AsLocale("Here");
    public static readonly LocaleText HereNone = "Loom.Diagnostic.Here.None".AsLocale("none in this world");
    public static LocaleText HereValue(int nodes, int groups, int cards) => "Loom.Diagnostic.Here.Value".AsLocale(
        "{0, plural, one {# node} other {# nodes}}, wired into {1, plural, one {# group} other {# groups}}, {2:N0} with cards out",
        nodes, groups, cards);
    public static readonly LocaleText Grouped = "Loom.Diagnostic.Grouped".AsLocale("Grouped");
    public static readonly LocaleText GroupedNotYet = "Loom.Diagnostic.Grouped.NotYet".AsLocale("not yet");
    public static LocaleText GroupedValue(int times, string ms) => "Loom.Diagnostic.Grouped.Value".AsLocale(
        "worked out from the wires {0:N0} times on this machine, the last in {1} ms", times, ms);

    public static readonly LocaleText SectionEngine = "Loom.Diagnostic.Section.Engine".AsLocale("Engine");
    public static readonly LocaleText RunsOn = "Loom.Diagnostic.RunsOn".AsLocale("Runs on");
    public static LocaleText RunsOnValue(string role) => "Loom.Diagnostic.RunsOn.Value".AsLocale(
        "{0, select, host {the host} other {a guest}}: every machine runs every group, and each event node says who fires", role);
    public static readonly LocaleText Engine = "Loom.Diagnostic.Engine".AsLocale("Engine");
    public static readonly LocaleText EngineValue = "Loom.Diagnostic.Engine.Value".AsLocale("WebAssembly interpreter over register code, fuel metered");
    public static readonly LocaleText Fuel = "Loom.Diagnostic.Fuel".AsLocale("Fuel");
    public static readonly LocaleText FuelValue = "Loom.Diagnostic.Fuel.Value".AsLocale(
        "one per instruction and 10 an engine call, counted for every call; it never runs out");
    public static readonly LocaleText Memory = "Loom.Diagnostic.Memory".AsLocale("Memory");
    public static readonly LocaleText MemoryValue = "Loom.Diagnostic.Memory.Value".AsLocale("what a group's module asks for, fixed when it starts");
    public static readonly LocaleText Stops = "Loom.Diagnostic.Stops".AsLocale("Stops");
    public static LocaleText StopsValue(double seconds, int callDepth, int jsonDepth) => "Loom.Diagnostic.Stops.Value".AsLocale(
        "a call still running after {0:0.#} s, calls {1} deep, JSON {2} deep", seconds, callDepth, jsonDepth);
    public static readonly LocaleText Nodes = "Loom.Diagnostic.Nodes".AsLocale("Nodes");
    public static LocaleText NodesAvailable(int count) => "Loom.Diagnostic.Nodes.Available".AsLocale("{0} available", count);
    public static LocaleText NodesLeftOut(int count, int problems) => "Loom.Diagnostic.Nodes.LeftOut".AsLocale(
        "{0} available, {1} left out", count, problems);
    public static readonly LocaleText WarnsAt = "Loom.Diagnostic.WarnsAt".AsLocale("Warns a group at");
    public static LocaleText WarnsAtValue(object callMs, object frameMs, object handles, object textMiB, object listMiB, object delays,
        object awaits, object queue) => "Loom.Diagnostic.WarnsAt.Value".AsLocale(
        "a call over {0:0} ms, {1:0} ms of a frame, {2:N0} handles, {3} MiB of text, {4} MiB of lists, {5:N0} delays, {6} awaits, {7} events waiting",
        callMs, frameMs, handles, textMiB, listMiB, delays, awaits, queue);
    public static readonly LocaleText WorldAt = "Loom.Diagnostic.WorldAt".AsLocale("And in the world at");
    public static LocaleText WorldAtValue(object rays, object slots) => "Loom.Diagnostic.WorldAt.Value".AsLocale(
        "{0} rays a frame, {1} slots a second", rays, slots);

    public static readonly LocaleText SectionCompiling = "Loom.Diagnostic.Section.Compiling".AsLocale("Compiling");
    public static readonly LocaleText Cache = "Loom.Diagnostic.Cache".AsLocale("Cache");
    public static LocaleText CacheValue(int held, int hits) => "Loom.Diagnostic.Cache.Value".AsLocale(
        "{0} compiled groups held, {1, plural, one {# start} other {# starts}} reused one", held, hits);
    public static readonly LocaleText CompilesHere = "Loom.Diagnostic.CompilesHere".AsLocale("Compiles here");
    public static readonly LocaleText NoneYet = "Loom.Diagnostic.NoneYet".AsLocale("none yet");
    public static LocaleText CompilesValue(int count, string total, string average) => "Loom.Diagnostic.CompilesHere.Value".AsLocale(
        "{0}, {1} ms in all, {2} ms on average", count, total, average);
    public static readonly LocaleText Slowest = "Loom.Diagnostic.Slowest".AsLocale("Slowest");
    public static readonly LocaleText OnWorkers = "Loom.Diagnostic.OnWorkers".AsLocale("On workers");
    public static readonly LocaleText OnWorkersNone = "Loom.Diagnostic.OnWorkers.None".AsLocale("none; compiles run off the world thread");
    public static LocaleText OnWorkersValue(int running, int waiting) => "Loom.Diagnostic.OnWorkers.Value".AsLocale(
        "{0} compiling, {1, plural, one {# group} other {# groups}} waiting to start", running, waiting);
    public static readonly LocaleText Last = "Loom.Diagnostic.Last".AsLocale("Last");
    public static LocaleText LastValue(string ms, int nodes, string module) => "Loom.Diagnostic.Last.Value".AsLocale(
        "{0} ms for {1} nodes, {2} module", ms, nodes, module);
    public static LocaleText LastFailed(string ms, int nodes, string module) => "Loom.Diagnostic.Last.Failed".AsLocale(
        "{0} ms for {1} nodes, {2} module, failed", ms, nodes, module);
    public static readonly LocaleText Registry = "Loom.Diagnostic.Registry".AsLocale("Node registry");
    public static LocaleText RegistryValue(string ms) => "Loom.Diagnostic.Registry.Value".AsLocale("scanned once, in {0} ms", ms);

    public static readonly LocaleText SectionGroups = "Loom.Diagnostic.Section.Groups".AsLocale("Groups in this world");
    public static LocaleText HeavyNote(string ms, string peak) => "Loom.Diagnostic.HeavyNote".AsLocale(
        "Heavy: over {0} ms a frame, or a frame past {1} ms.", ms, peak);
    public static readonly LocaleText SortByCost = "Loom.Diagnostic.SortByCost".AsLocale("Sort by cost");
    public static readonly LocaleText NoNodes = "Loom.Diagnostic.NoNodes".AsLocale("No nodes in this world.");
    public static LocaleText More(int count) => "Loom.Diagnostic.More".AsLocale("and {0} more, the lightest", count);
    public static LocaleText RowMs(string ms) => "Loom.Diagnostic.Row.Ms".AsLocale("{0} ms a frame", ms);
    public static LocaleText RowNodes(int count) => "Loom.Diagnostic.Row.Nodes".AsLocale("{0, plural, one {# node} other {# nodes}}", count);
    public static LocaleText RowStats(string peak, string calls, string memory, string compile) => "Loom.Diagnostic.Row.Stats".AsLocale(
        "peak {0} ms  ·  {1} calls/s  ·  {2}  ·  compile {3} ms", peak, calls, memory, compile);

    public static LocaleText Selected(string name) => "Loom.Diagnostic.Selected".AsLocale("Selected: {0}", name);
    public static LocaleText SelectedPacked(int nodes) => "Loom.Diagnostic.Selected.Packed".AsLocale(
        "{0, plural, one {# node} other {# nodes}}, packed", nodes);
    public static LocaleText SelectedCards(int nodes, int cards) => "Loom.Diagnostic.Selected.Cards".AsLocale(
        "{0, plural, one {# node} other {# nodes}}, {1} with cards out", nodes, cards);
    public static readonly LocaleText Object = "Loom.Diagnostic.Object".AsLocale("Object");
    public static readonly LocaleText Status = "Loom.Diagnostic.Status".AsLocale("Status");
    public static readonly LocaleText Cost = "Loom.Diagnostic.Cost".AsLocale("Cost");
    public static LocaleText CostValue(string ms, string peak, string slowest) => "Loom.Diagnostic.Cost.Value".AsLocale(
        "{0} ms a frame, peak frame {1} ms, slowest call {2} ms", ms, peak, slowest);
    public static readonly LocaleText NotMeasured = "Loom.Diagnostic.Cost.NotMeasured".AsLocale("not measured on this machine");
    public static LocaleText CallsSince(string rate, long calls) => "Loom.Diagnostic.Calls.Since".AsLocale(
        "{0} a second, {1:N0} since it started", rate, calls);
    public static LocaleText FuelMost(string rate, long most) => "Loom.Diagnostic.Fuel.Most".AsLocale(
        "{0} a second, most in one call {1:N0}", rate, most);
    public static readonly LocaleText Faults = "Loom.Diagnostic.Faults".AsLocale("Faults");
    public static LocaleText Traps(long count) => "Loom.Diagnostic.Faults.Traps".AsLocale("{0, plural, one {# trap} other {# traps}}", count);
    public static LocaleText OutOfTime(long count, double seconds) => "Loom.Diagnostic.Faults.OutOfTime".AsLocale(
        "{0} stopped after {1:0.#} s", count, seconds);
    public static LocaleText OutOfFuel(long count) => "Loom.Diagnostic.Faults.OutOfFuel".AsLocale("{0} out of fuel", count);
    public static readonly LocaleText Events = "Loom.Diagnostic.Events".AsLocale("Events");
    public static LocaleText EventsWaiting(int count) => "Loom.Diagnostic.Events.Waiting".AsLocale("{0} waiting", count);
    public static LocaleText MemoryHeld(string bytes, int handles) => "Loom.Diagnostic.Memory.Held".AsLocale(
        "{0} working memory, {1} handles", bytes, handles);
    public static readonly LocaleText Compile = "Loom.Diagnostic.Compile".AsLocale("Compile");
    public static LocaleText CompileLoaded(string compile, string load) => "Loom.Diagnostic.Compile.Loaded".AsLocale(
        "{0} ms; loaded in {1} ms", compile, load);
    public static LocaleText CompileCached(string compile, string load) => "Loom.Diagnostic.Compile.Cached".AsLocale(
        "{0} ms, reused from the cache; loaded in {1} ms", compile, load);
    public static readonly LocaleText RunsAs = "Loom.Diagnostic.RunsAs".AsLocale("Runs as");
    public static readonly LocaleText RunsNative = "Loom.Diagnostic.RunsAs.Native".AsLocale("native code");
    public static LocaleText RunsRefused(string why) => "Loom.Diagnostic.RunsAs.Refused".AsLocale("the interpreter: {0}", why);
    public static readonly LocaleText RunsComing = "Loom.Diagnostic.RunsAs.Coming".AsLocale("the interpreter, native code on its way");
    public static readonly LocaleText RunsInterpreter = "Loom.Diagnostic.RunsAs.Interpreter".AsLocale("the interpreter");
    public static readonly LocaleText Compiled = "Loom.Diagnostic.Compiled".AsLocale("Compiled");
    public static LocaleText CompiledValue(int nodes, string module, int events, int delays, int values) => "Loom.Diagnostic.Compiled.Value".AsLocale(
        "{0} nodes, {1} module, {2} events, {3} delays, {4} stored values", nodes, module, events, delays, values);
    public static readonly LocaleText RefusedWrites = "Loom.Diagnostic.RefusedWrites".AsLocale("Refused writes");
    public static readonly LocaleText RunningFor = "Loom.Diagnostic.RunningFor".AsLocale("Running for");
    public static readonly LocaleText JumpTo = "Loom.Diagnostic.JumpTo".AsLocale("Jump to it");
    public static readonly LocaleText RecompileOne = "Loom.Diagnostic.RecompileOne".AsLocale("Recompile here");
    public static readonly LocaleText Close = "Loom.Diagnostic.Close".AsLocale("Close");

    public static readonly LocaleText SectionMachine = "Loom.Diagnostic.Section.Machine".AsLocale("This machine");
    public static readonly LocaleText WorkingSet = "Loom.Diagnostic.WorkingSet".AsLocale("Working set");
    public static readonly LocaleText PrivateMemory = "Loom.Diagnostic.PrivateMemory".AsLocale("Private memory");
    public static readonly LocaleText ManagedHeap = "Loom.Diagnostic.ManagedHeap".AsLocale("Managed heap");
    public static LocaleText ManagedHeapValue(string inUse, string afterCollection, string fragmented) => "Loom.Diagnostic.ManagedHeap.Value".AsLocale(
        "{0} in use, {1} after the last collection, {2} fragmented", inUse, afterCollection, fragmented);
    public static readonly LocaleText Allocating = "Loom.Diagnostic.Allocating".AsLocale("Allocating");
    public static readonly LocaleText Collections = "Loom.Diagnostic.Collections".AsLocale("Collections");
    public static LocaleText CollectionsValue(int young, int middle, int full) => "Loom.Diagnostic.Collections.Value".AsLocale(
        "{0} young, {1} middle, {2} full since this panel opened", young, middle, full);
    public static readonly LocaleText GcPauses = "Loom.Diagnostic.GcPauses".AsLocale("GC pauses");
    public static LocaleText GcPausesValue(double percent) => "Loom.Diagnostic.GcPauses.Value".AsLocale("{0:0.##}% of the time", percent);
    public static readonly LocaleText Cpu = "Loom.Diagnostic.Cpu".AsLocale("CPU");
    public static LocaleText CpuValue(double percent, int cores) => "Loom.Diagnostic.Cpu.Value".AsLocale("{0:0.#}% of {1} cores", percent, cores);
    public static readonly LocaleText Threads = "Loom.Diagnostic.Threads".AsLocale("Threads");
    public static readonly LocaleText UpFor = "Loom.Diagnostic.UpFor".AsLocale("Up for");
    public static readonly LocaleText Runtime = "Loom.Diagnostic.Runtime".AsLocale("Runtime");
    public static LocaleText RuntimeValue(string framework, string kind, string latency) => "Loom.Diagnostic.Runtime.Value".AsLocale(
        "{0}, {1, select, server {server} other {workstation}} GC, {2}", framework, kind, latency);
    public static readonly LocaleText System = "Loom.Diagnostic.System".AsLocale("System");

    public static readonly LocaleText SectionMachineGroups = "Loom.Diagnostic.Section.MachineGroups".AsLocale("Groups on this machine");
    public static readonly LocaleText WorkingMemory = "Loom.Diagnostic.WorkingMemory".AsLocale("Working memory");
    public static readonly LocaleText WorkingMemoryNone = "Loom.Diagnostic.WorkingMemory.None".AsLocale("no groups running here");
    public static LocaleText WorkingMemoryValue(string total, int count, string largest, string largestBytes) => "Loom.Diagnostic.WorkingMemory.Value".AsLocale(
        "{0} in {1} groups, largest {2} at {3}", total, count, largest, largestBytes);
    public static readonly LocaleText Handles = "Loom.Diagnostic.Handles".AsLocale("Handles");
    public static LocaleText HandlesValue(int total, int most) => "Loom.Diagnostic.Handles.Value".AsLocale(
        "{0:N0} held, most in one group {1:N0}", total, most);
    public static readonly LocaleText Modules = "Loom.Diagnostic.Modules".AsLocale("Modules");
    public static LocaleText ModulesValue(string bytes, int cached) => "Loom.Diagnostic.Modules.Value".AsLocale(
        "{0} of code across running groups, {1} compiled groups cached", bytes, cached);

    public static readonly LocaleText RunBenchmark = "Loom.Diagnostic.Bench.Run".AsLocale("Run benchmark");
    public static readonly LocaleText BenchNote = "Loom.Diagnostic.Bench.Note".AsLocale(
        "Each case is a few nodes on slots only this machine has. Nothing they do leaves this machine.");
    public static LocaleText BenchPerChild(string name) => "Loom.Diagnostic.Bench.PerChild".AsLocale("{0}, a child", name);
    public static LocaleText BenchPerPerson(string name) => "Loom.Diagnostic.Bench.PerPerson".AsLocale("{0}, a person", name);
    public static LocaleText BenchResult(string each, string rate, string fuel, string detail) => "Loom.Diagnostic.Bench.Result".AsLocale(
        "{0} µs each, {1} a second, {2} fuel ({3})", each, rate, fuel, detail);
    public static LocaleText BenchFails(string detail) => "Loom.Diagnostic.Bench.Fails".AsLocale("FAILS: {0}", detail);
    public static LocaleText BenchRunning(int step, int count) => "Loom.Diagnostic.Bench.Running".AsLocale("Running case {0} of {1}...", step, count);
    public static readonly LocaleText BenchNotRun = "Loom.Diagnostic.Bench.NotRun".AsLocale(
        "Not run yet. Takes a frame a case, and the frame rate dips while it runs.");
    public static LocaleText BenchLast(string when, int ok, int count, string ms, int people) => "Loom.Diagnostic.Bench.Last".AsLocale(
        "Last run {0}: {1} of {2} ran, {3} ms timed, {4, plural, one {# person} other {# people}} here", when, ok, count, ms, people);

    public static readonly LocaleText RunSelfTest = "Loom.Diagnostic.Test.Run".AsLocale("Run self-test");
    public static readonly LocaleText RecompileAll = "Loom.Diagnostic.Test.RecompileAll".AsLocale("Recompile every group");
    public static readonly LocaleText CopyReport = "Loom.Diagnostic.Test.Copy".AsLocale("Copy report");
    public static readonly LocaleText SectionEngineTest = "Loom.Diagnostic.Section.EngineTest".AsLocale("Engine and compiler on this machine");
    public static LocaleText Pass(string detail) => "Loom.Diagnostic.Test.Pass".AsLocale("PASS  {0}", detail);
    public static LocaleText Fail(string detail) => "Loom.Diagnostic.Test.Fail".AsLocale("FAIL  {0}", detail);
    public static readonly LocaleText SectionCompiledHere = "Loom.Diagnostic.Section.CompiledHere".AsLocale("Every group in this world, compiled here");
    public static LocaleText CompiledOk(string name, string detail) => "Loom.Diagnostic.Test.CompiledOk".AsLocale("ok  {0}: {1}", name, detail);
    public static LocaleText CompiledFails(string name, string detail) => "Loom.Diagnostic.Test.CompiledFails".AsLocale("FAILS  {0}: {1}", name, detail);
    public static LocaleText TestRunning(int step, int count) => "Loom.Diagnostic.Test.Running".AsLocale("Running step {0} of {1}...", step, count);
    public static LocaleText TestCompiling(int done, int total) => "Loom.Diagnostic.Test.Compiling".AsLocale(
        "Compiling groups, {0} of {1} done...", done, total);
    public static readonly LocaleText TestNotRun = "Loom.Diagnostic.Test.NotRun".AsLocale("Not run yet. Runs here, on this machine, in a few frames.");
    public static LocaleText TestCompiledAt(string when) => "Loom.Diagnostic.Test.CompiledAt".AsLocale("Groups compiled {0}.", when);
    public static LocaleText TestLast(string when, int passed, int failed, string ms) => "Loom.Diagnostic.Test.Last".AsLocale(
        "Last run {0}: {1} passed, {2} failed, {3} ms of tests", when, passed, failed, ms);
    public static readonly LocaleText SummaryNotRun = "Loom.Diagnostic.Summary.NotRun".AsLocale("Not run yet.");
    public static LocaleText SummaryToCompile(int count) => "Loom.Diagnostic.Summary.ToCompile".AsLocale("{0} to compile", count);
    public static LocaleText SummaryValue(int ok, int count, string total, string slowest, string slowestMs) => "Loom.Diagnostic.Summary.Value".AsLocale(
        "{0} of {1} compile, {2} ms in all, slowest {3} at {4} ms", ok, count, total, slowest, slowestMs);
    public static readonly LocaleText RecompileGone = "Loom.Diagnostic.Recompile.Gone".AsLocale("gone");
    public static readonly LocaleText RecompileUnread = "Loom.Diagnostic.Recompile.Unread".AsLocale("not read here yet");
    public static LocaleText RecompileDone(string ms, int nodes, string bytes) => "Loom.Diagnostic.Recompile.Done".AsLocale(
        "{0} ms, {1} nodes, {2}", ms, nodes, bytes);
    public static LocaleText RecompileNewer(string message) => "Loom.Diagnostic.Recompile.Newer".AsLocale("needs a newer build: {0}", message);
    public static LocaleText CompiledHere(string detail) => "Loom.Diagnostic.Notice.Compiled".AsLocale("Compiled here: {0}", detail);
    public static LocaleText NotCompiledHere(string detail) => "Loom.Diagnostic.Notice.NotCompiled".AsLocale("Does not compile here: {0}", detail);
    public static readonly LocaleText Copied = "Loom.Diagnostic.Notice.Copied".AsLocale("Report copied to the clipboard.");
    public static readonly LocaleText NoClipboard = "Loom.Diagnostic.Notice.NoClipboard".AsLocale("No clipboard here; the report is in the log.");
}
