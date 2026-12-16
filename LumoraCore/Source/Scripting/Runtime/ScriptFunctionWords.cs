// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// keep these short, they all have to fit on a card
internal static class ScriptFunctionWords
{
    public static readonly LocaleText NoFunction = "Loom.Function.None".AsLocale("no function is handed to this");
    public static readonly LocaleText NoTarget = "Loom.Function.NoTarget".AsLocale("the target is gone or not set");
    public static readonly LocaleText NotThere = "Loom.Function.NotThere".AsLocale("no function called {0} there");
    public static readonly LocaleText NotRunning = "Loom.Function.NotRunning".AsLocale("the nodes of {0} are not running");
    public static readonly LocaleText Waits = "Loom.Function.Waits".AsLocale("{0} waits, so it cannot answer here");
    public static readonly LocaleText Stopped = "Loom.Function.Stopped".AsLocale("{0} stopped: {1}");

    private static readonly LocaleText InputMissing = "Loom.Function.InputMissing".AsLocale("{0} also needs {1} ({2})");
    private static readonly LocaleText InputExtra = "Loom.Function.InputExtra".AsLocale("{0} has no input {1}");
    private static readonly LocaleText InputType = "Loom.Function.InputType".AsLocale("{1}: {0} takes {2}, this hands it {3}");
    private static readonly LocaleText OutputMissing = "Loom.Function.OutputMissing".AsLocale("{0} also gives {1} ({2})");
    private static readonly LocaleText OutputExtra = "Loom.Function.OutputExtra".AsLocale("{0} gives no {1}");
    private static readonly LocaleText OutputType = "Loom.Function.OutputType".AsLocale("{1}: {0} gives {2}, this wants {3}");

    public static LocaleText Of(string function, FunctionMisfit misfit) => misfit.Kind switch
    {
        FunctionMisfitKind.InputMissing => InputMissing.WithArgs(function, misfit.Port, misfit.Wanted),
        FunctionMisfitKind.InputExtra => InputExtra.WithArgs(function, misfit.Port),
        FunctionMisfitKind.InputType => InputType.WithArgs(function, misfit.Port, misfit.Wanted, misfit.Given),
        FunctionMisfitKind.OutputMissing => OutputMissing.WithArgs(function, misfit.Port, misfit.Given),
        FunctionMisfitKind.OutputExtra => OutputExtra.WithArgs(function, misfit.Port),
        _ => OutputType.WithArgs(function, misfit.Port, misfit.Given, misfit.Wanted),
    };
}
