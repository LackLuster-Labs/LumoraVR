// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Helio.UI.Listing;
using Lumora.Core.Components.Import;
using Lumora.Core.Localization;
using Lumora.Core.Security;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// discard results for an owner no longer selected and refresh local holders after writes - xlinka
public sealed partial class SettingsScreen
{
    private const string KindCloudVariablePath = "cloudvarpath";
    private const string CloudPath = "cloudvars";
    private const string CloudEditPath = "cloudvars.edit";
    private const string CloudNewPath = "cloudvars.new";
    private const string CloudValuePath = "cloudvars.value";
    private const long CloudVariablesOrder = 1000, CloudValuesOrder = 100000, CloudEditValuesOrder = 1000;
    private const int CloudValuesShown = 100;
    private const int CloudShownChars = 48;
    private const double CloudStaleSeconds = 30;
    private const double CloudArmSeconds = 6;

    // the everyday ones first
    private static readonly string[] CloudTypes =
    {
        "string", "int", "float", "bool", "float3", "color", "string:8192", "long", "double", "float2", "float4", "floatQ",
        "colorHDR", "int2", "int3", "int4", "bool2", "bool3", "bool4", "uri", "datetime", "timespan", "guid", "byte",
        "sbyte", "short", "ushort", "uint", "ulong", "float2x2", "float3x3", "float4x4", "rect", "bounds",
    };

    private static readonly LocaleText CloudSignedOut =
        "Settings.CloudVars.SignedOut".AsLocale("Sign in to keep variables with your account.");
    private static readonly LocaleText CloudUnreachable =
        "Settings.CloudVars.Unreachable".AsLocale("The account service could not be reached. Try Refresh in a moment.");
    private static readonly LocaleText CloudCustom = "Settings.CloudVars.Custom".AsLocale("Custom");

    private enum CloudAccessKind { Read, Write, List }

    private readonly List<ListingItem> _cloudRows = new();
    private readonly List<ListingItem> _cloudEditRows = new();
    private readonly List<GroupInfo> _cloudGroups = new();
    private List<CloudVariableDefinitionInfo> _cloudDefinitions = new();
    private List<CloudVariableValueInfo> _cloudHeld = new();
    private string? _cloudOwner;
    private string? _cloudSeenAccount;
    private int _cloudAsk;
    private int _cloudEditAsk;
    private double _cloudLoadedAt = double.NegativeInfinity;
    private bool _cloudGroupsKnown;
    private bool _cloudBusy;
    private LocaleText _cloudStatus = CloudSignedOut;
    private ListingDropdown? _cloudOwnerRow;
    private ListingAction? _cloudNewRow;
    private ListingAction? _cloudRefreshRow;

    private CloudVariableDefinitionInfo? _cloudEditing;
    private LocaleText _cloudEditStatus;
    private double _cloudDeleteArmedAt = double.NegativeInfinity;
    private readonly ListingChoice?[] _cloudEditAccess = new ListingChoice?[3];

    private CloudVariableValueInfo? _cloudValue;
    private CloudVariableReadResult? _cloudValueRead;
    private LocaleText _cloudValueStatus;
    private double _cloudResetArmedAt = double.NegativeInfinity;
    private ListingTextField? _cloudValueField;
    private ListingAction? _cloudValueReset;

    private string _cloudNewName = string.Empty;
    private int _cloudNewType;
    private string _cloudNewDefault = string.Empty;
    private readonly int[] _cloudNewAccess = { CloudVariableAccess.DefaultRead, CloudVariableAccess.DefaultWrite, CloudVariableAccess.DefaultList };
    private bool _cloudNewWorlds = true;
    private LocaleText _cloudNewStatus;
    private readonly ListingChoice?[] _cloudNewAccessRows = new ListingChoice?[3];

    private static LumoraClient? CloudClient => Engine.Current?.CDNClient;

    // the account signed in here, null signed out
    private static string? CloudAccount
    {
        get
        {
            var client = CloudClient;
            if (client == null || !client.IsAuthenticated)
                return null;
            string? account = CloudVariables.Account ?? client.AccountUserId;
            return string.IsNullOrEmpty(account) ? null : account;
        }
    }

    private string? CloudOwner => CloudAccount is { } account ? _cloudOwner ?? account : null;

    // BUILD

    private void BuildCloudVariables()
    {
        Describe(CloudPath, "Settings.Page.CloudVariables.Blurb".AsLocale("Values that stay with your account, for objects and worlds to read and change"));
        CloudRow(CloudPath, new ListingLabel("cloudvars.status", "Settings.CloudVars.Status".AsLocale("Account"), () => _cloudStatus.Resolve())
        {
            Kind = KindProse,
        }, 10);
        CloudRow(CloudPath, OwnerChoice(), 20);
        CloudRow(CloudPath, new ListingToggle("cloudvars.import", PackageImportLocale.CreateCloudVariables)
        {
            DetailText = PackageImportLocale.CreateCloudVariablesHint,
            Read = () => EngineSettings.CreateCloudVariablesOnImport,
            Write = value => EngineSettings.CreateCloudVariablesOnImport = value,
        }, 25);
        _cloudNewRow = CloudRow(CloudPath, new ListingAction("cloudvars.new", "Settings.CloudVars.New".AsLocale("New Variable"))
        {
            DetailText = "Settings.CloudVars.New.Hint".AsLocale("A value kept with your account that objects and worlds can read and change"),
            ButtonLabel = "Settings.CloudVars.New.Button".AsLocale("New"),
            Invoke = OpenNewCloudVariable,
        }, 30);
        _cloudRefreshRow = CloudRow(CloudPath, new ListingAction("cloudvars.refresh", "Settings.CloudVars.Refresh".AsLocale("Refresh"))
        {
            DetailText = "Settings.CloudVars.Refresh.Hint".AsLocale("Ask your account again"),
            ButtonLabel = "Settings.CloudVars.Refresh.Button".AsLocale("Refresh"),
            Invoke = () => LoadCloudVariables(force: true),
        }, 40);
        CloudRow(CloudPath, new ListingHeader("cloudvars.h.variables", "Settings.CloudVars.Section.Variables".AsLocale("Variables")), CloudVariablesOrder);
        CloudRow(CloudPath, new ListingHeader("cloudvars.h.values", "Settings.CloudVars.Section.Values".AsLocale("Values Held")), CloudValuesOrder);
        BuildCloudEditPage();
        BuildCloudNewPage();
        BuildCloudValuePage();
        RebuildCloudRows();
    }

    private void BuildCloudEditPage()
    {
        CloudRow(CloudEditPath, CloudBackRow("cloudvars.edit.back"), 10);
        CloudRow(CloudEditPath, new ListingLabel("cloudvars.edit.path", "Settings.CloudVars.Path".AsLocale("Path"),
            () => _cloudEditing == null ? string.Empty : CloudVariablePath.Join(_cloudEditing.DefinitionOwnerId, _cloudEditing.Subpath))
        {
            Kind = KindCloudVariablePath,
            DetailText = "Settings.CloudVars.Path.Hint".AsLocale("Objects and worlds reach it by this path"),
        }, 20);
        CloudRow(CloudEditPath, new ListingLabel("cloudvars.edit.type", "Settings.CloudVars.Type".AsLocale("Type"), () => _cloudEditing?.VariableType ?? "-")
        {
            DetailText = "Settings.CloudVars.Type.Fixed".AsLocale("Set when it was made"),
        }, 30);
        CloudRow(CloudEditPath, new ListingTextField("cloudvars.edit.default", "Settings.CloudVars.Default".AsLocale("Default Value"))
        {
            DetailText = "Settings.CloudVars.Default.Hint".AsLocale("What a value reads before anyone sets it. Empty is the type's zero"),
            MaxLength = CloudVariableValues.SizedTextMax,
            Read = () => _cloudEditing?.DefaultValue ?? string.Empty,
            Write = ChangeCloudDefault,
        }, 40);
        BuildCloudAccessRows(forNew: false);
        CloudRow(CloudEditPath, new ListingToggle("cloudvars.edit.worlds", "Settings.CloudVars.Worlds".AsLocale("Usable in Worlds"))
        {
            DetailText = "Settings.CloudVars.Worlds.Hint".AsLocale("Objects and scripts in worlds can read and change it as the choices above allow. Off, only this screen can"),
            Read = () => _cloudEditing != null && CloudVariableAccess.Worlds(_cloudEditing.ReadPermissions, _cloudEditing.WritePermissions) == true,
            Write = ChangeCloudWorlds,
        }, 80);
        CloudRow(CloudEditPath, new ListingLabel("cloudvars.edit.status", "Settings.CloudVars.Result".AsLocale("Result"), () => _cloudEditStatus.Resolve())
        {
            Kind = KindProse,
        }, 90);
        CloudRow(CloudEditPath, new ListingHeader("cloudvars.edit.h.values", "Settings.CloudVars.Section.Everyone".AsLocale("Everyone's Values")), CloudEditValuesOrder);
        CloudRow(CloudEditPath, new ListingHeader("cloudvars.edit.h.remove", "Settings.CloudVars.Section.Remove".AsLocale("Remove")), 900000);
        CloudRow(CloudEditPath, new ListingAction("cloudvars.edit.delete", "Settings.CloudVars.Delete".AsLocale("Delete Variable"))
        {
            DetailText = "Settings.CloudVars.Delete.Hint".AsLocale("Removes it and every value of it, for everyone. Press twice"),
            ButtonLabel = "Settings.CloudVars.Delete.Button".AsLocale("Delete"),
            Destructive = true,
            Invoke = DeleteCloudVariable,
        }, 900001);
    }

    private void BuildCloudNewPage()
    {
        CloudRow(CloudNewPath, CloudBackRow("cloudvars.new.back"), 10);
        CloudRow(CloudNewPath, new ListingTextField("cloudvars.new.name", "Settings.CloudVars.Name".AsLocale("Name"))
        {
            DetailText = "Settings.CloudVars.Name.Hint".AsLocale("Letters, numbers, dots, dashes and underscores. Dots group names, like game.score"),
            Placeholder = "game.score",
            MaxLength = 256,
            Read = () => _cloudNewName,
            Write = text =>
            {
                _cloudNewName = (text ?? string.Empty).Trim();
                _cloudNewStatus = _cloudNewName.Length == 0 || CloudVariablePath.IsSubpath(_cloudNewName) ? LocaleText.Empty : CloudBadName;
                RefreshCloud();
            },
        }, 20);
        var details = new string[CloudTypes.Length];
        for (int i = 0; i < CloudTypes.Length; i++)
            details[i] = DescribeCloudType(CloudTypes[i]).Resolve();
        CloudRow(CloudNewPath, new ListingDropdown("cloudvars.new.type", "Settings.CloudVars.Type".AsLocale("Type"))
        {
            Options = CloudTypes,
            OptionDetails = details,
            ListHint = "Settings.CloudVars.Type.List".AsLocale("What kind of value it keeps. It can't change once values of it exist"),
            DetailText = "Settings.CloudVars.Type.Hint".AsLocale("What kind of value it keeps"),
            Read = () => _cloudNewType,
            Write = index =>
            {
                if (index >= 0 && index < CloudTypes.Length)
                    _cloudNewType = index;
                RefreshCloud();
            },
        }, 30);
        CloudRow(CloudNewPath, new ListingTextField("cloudvars.new.default", "Settings.CloudVars.Default".AsLocale("Default Value"))
        {
            DetailText = "Settings.CloudVars.Default.Hint".AsLocale("What a value reads before anyone sets it. Empty is the type's zero"),
            MaxLength = CloudVariableValues.SizedTextMax,
            Read = () => _cloudNewDefault,
            Write = text =>
            {
                _cloudNewDefault = text ?? string.Empty;
                RefreshCloud();
            },
        }, 40);
        BuildCloudAccessRows(forNew: true);
        CloudRow(CloudNewPath, new ListingToggle("cloudvars.new.worlds", "Settings.CloudVars.Worlds".AsLocale("Usable in Worlds"))
        {
            DetailText = "Settings.CloudVars.Worlds.Hint".AsLocale("Objects and scripts in worlds can read and change it as the choices above allow. Off, only this screen can"),
            Read = () => _cloudNewWorlds,
            Write = on => _cloudNewWorlds = on,
        }, 80);
        CloudRow(CloudNewPath, new ListingAction("cloudvars.new.create", "Settings.CloudVars.Create".AsLocale("Create"))
        {
            DetailText = "Settings.CloudVars.Create.Hint".AsLocale("Made for the owner picked on the first page"),
            ButtonLabel = "Settings.CloudVars.Create.Button".AsLocale("Create"),
            Invoke = CreateCloudVariable,
        }, 90);
        CloudRow(CloudNewPath, new ListingLabel("cloudvars.new.status", "Settings.CloudVars.Result".AsLocale("Result"), () => _cloudNewStatus.Resolve())
        {
            Kind = KindProse,
        }, 100);
    }

    private void BuildCloudValuePage()
    {
        CloudRow(CloudValuePath, CloudBackRow("cloudvars.value.back"), 10);
        CloudRow(CloudValuePath, new ListingLabel("cloudvars.value.path", "Settings.CloudVars.Path".AsLocale("Path"), () => _cloudValue?.Path ?? string.Empty)
        {
            Kind = KindCloudVariablePath,
            DetailText = "Settings.CloudVars.Value.Path.Hint".AsLocale("Whose variable it is, then its name"),
        }, 20);
        CloudRow(CloudValuePath, new ListingLabel("cloudvars.value.type", "Settings.CloudVars.Type".AsLocale("Type"),
            () => _cloudValueRead?.Definition?.VariableType ?? "-"), 30);
        _cloudValueField = CloudRow(CloudValuePath, new ListingTextField("cloudvars.value.text", "Settings.CloudVars.Value".AsLocale("Value"))
        {
            DetailText = "Settings.CloudVars.Value.Hint".AsLocale("Enter keeps it. Numbers take a dot, vectors and colours are split by commas"),
            MaxLength = CloudVariableValues.SizedTextMax,
            Read = () => _cloudValueRead?.Value ?? _cloudValue?.Value ?? string.Empty,
            Write = SetCloudValue,
            Interactable = false,
        }, 40);
        _cloudValueReset = CloudRow(CloudValuePath, new ListingAction("cloudvars.value.reset", "Settings.CloudVars.Reset".AsLocale("Reset to Default"))
        {
            DetailText = "Settings.CloudVars.Reset.Hint".AsLocale("Forgets the stored value, so it reads the variable's default again. Press twice"),
            ButtonLabel = "Settings.CloudVars.Reset.Button".AsLocale("Reset"),
            Destructive = true,
            Invoke = ResetCloudValue,
            Interactable = false,
        }, 50);
        CloudRow(CloudValuePath, new ListingLabel("cloudvars.value.status", "Settings.CloudVars.Result".AsLocale("Result"), () => _cloudValueStatus.Resolve())
        {
            Kind = KindProse,
        }, 60);
    }

    // who reads, who changes, who lists, one strip each with the picked choice spelled out under it
    private void BuildCloudAccessRows(bool forNew)
    {
        string path = forNew ? CloudNewPath : CloudEditPath;
        var rows = forNew ? _cloudNewAccessRows : _cloudEditAccess;
        bool group = forNew ? CloudVariableAccess.IsGroup(CloudOwner) : CloudVariableAccess.IsGroup(_cloudEditing?.DefinitionOwnerId);
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] != null)
                _entries.Remove(path, rows[i]!.Key);
            var kind = (CloudAccessKind)i;
            var choices = CloudChoices(kind, group);
            var names = new string[choices.Count];
            for (int c = 0; c < choices.Count; c++)
                names[c] = choices[c].Label.Resolve();
            rows[i] = CloudRow(path, new ListingChoice(path + ".access." + i, CloudAccessLabel(kind))
            {
                Options = names,
                Read = () => forNew ? _cloudNewAccess[(int)kind] : CloudEditIndex(kind),
                Write = index =>
                {
                    if (forNew)
                    {
                        if (index >= 0 && index < CloudChoices(kind, CloudVariableAccess.IsGroup(CloudOwner)).Count)
                            _cloudNewAccess[(int)kind] = index;
                        RefreshCloudAccessHints();
                    }
                    else
                    {
                        ChangeCloudAccess(kind, index);
                    }
                },
            }, 50 + i * 10);
        }
        RefreshCloudAccessHints();
    }

    private static LocaleText CloudAccessLabel(CloudAccessKind kind) => kind switch
    {
        CloudAccessKind.Read => "Settings.CloudVars.WhoReads".AsLocale("Who Can Read"),
        CloudAccessKind.Write => "Settings.CloudVars.WhoChanges".AsLocale("Who Can Change"),
        _ => "Settings.CloudVars.WhoLists".AsLocale("Who Sees Every Value"),
    };

    private static IReadOnlyList<CloudVariableAccess.Choice> CloudChoices(CloudAccessKind kind, bool group) => kind switch
    {
        CloudAccessKind.Read => CloudVariableAccess.Read(group),
        CloudAccessKind.Write => CloudVariableAccess.Write(group),
        _ => CloudVariableAccess.List(group),
    };

    private int CloudEditIndex(CloudAccessKind kind)
    {
        var editing = _cloudEditing;
        if (editing == null)
            return -1;
        var choices = CloudChoices(kind, CloudVariableAccess.IsGroup(editing.DefinitionOwnerId));
        return kind switch
        {
            CloudAccessKind.Read => CloudVariableAccess.Find(choices, editing.ReadPermissions),
            CloudAccessKind.Write => CloudVariableAccess.Find(choices, editing.WritePermissions),
            _ => CloudVariableAccess.FindExact(choices, editing.ListPermissions),
        };
    }

    // a list matching none of the choices shows its words, so nothing set elsewhere is hidden
    private void RefreshCloudAccessHints()
    {
        bool newGroup = CloudVariableAccess.IsGroup(CloudOwner);
        bool editGroup = CloudVariableAccess.IsGroup(_cloudEditing?.DefinitionOwnerId);
        for (int i = 0; i < 3; i++)
        {
            var kind = (CloudAccessKind)i;
            if (_cloudNewAccessRows[i] is { } fresh)
                fresh.DetailText = CloudChoiceHint(CloudChoices(kind, newGroup), _cloudNewAccess[i], null);
            if (_cloudEditAccess[i] is { } edit)
            {
                var words = _cloudEditing == null ? null : kind switch
                {
                    CloudAccessKind.Read => _cloudEditing.ReadPermissions,
                    CloudAccessKind.Write => _cloudEditing.WritePermissions,
                    _ => _cloudEditing.ListPermissions,
                };
                edit.DetailText = CloudChoiceHint(CloudChoices(kind, editGroup), CloudEditIndex(kind), words);
            }
        }
        RefreshCloud();
    }

    private static LocaleText CloudChoiceHint(IReadOnlyList<CloudVariableAccess.Choice> choices, int index, IReadOnlyList<string>? words)
    {
        if (index >= 0 && index < choices.Count)
            return choices[index].Detail;
        if (words == null || words.Count == 0)
            return LocaleText.Empty;
        return "Settings.CloudVars.CustomWords".AsLocale("Set some other way: {0}. Picking a choice replaces it", string.Join(", ", words));
    }

    private ListingAction CloudBackRow(string key)
        => new(key, "Settings.CloudVars.Back".AsLocale("All Variables"))
        {
            ButtonLabel = "Settings.CloudVars.Back.Button".AsLocale("Back"),
            Invoke = ShowCloudList,
        };

    private ListingDropdown OwnerChoice()
    {
        var names = new List<string> { "Settings.CloudVars.Owner.You".AsLocale("You").Resolve() };
        var details = new List<string> { "Settings.CloudVars.Owner.You.Hint".AsLocale("Your own account").Resolve() };
        foreach (var group in _cloudGroups)
        {
            names.Add(group.Name);
            details.Add("Settings.CloudVars.Owner.Group.Hint".AsLocale("A group you run, as {0}", group.MyRole ?? string.Empty).Resolve());
        }
        _cloudOwnerRow = new ListingDropdown("cloudvars.owner", "Settings.CloudVars.Owner".AsLocale("Owner"))
        {
            Options = names,
            OptionDetails = details,
            ListHint = "Settings.CloudVars.Owner.List".AsLocale("Whose variables to manage"),
            DetailText = "Settings.CloudVars.Owner.Hint".AsLocale("You, or a group you own or are an admin of"),
            Read = () => _cloudOwner == null ? 0 : 1 + _cloudGroups.FindIndex(g => g.Id == _cloudOwner),
            Write = index => PickCloudOwner(index > 0 && index <= _cloudGroups.Count ? _cloudGroups[index - 1].Id : null),
            Interactable = CloudAccount != null,
        };
        return _cloudOwnerRow;
    }

    private void RebuildOwnerChoice()
    {
        _entries.Remove(CloudPath, "cloudvars.owner");
        CloudRow(CloudPath, OwnerChoice(), 20);
    }

    private T CloudRow<T>(string path, T item, long order) where T : ListingItem
    {
        item.Order = order;
        return _entries.Add(path, item);
    }

    // PAGES

    private void ShowCloudPage(string path, string title)
    {
        _activeCategory = path;
        TitlePage(title);
        // folded, the list page is the cloud row opened in the one list
        if (Folded && path == CloudPath && _fold != null)
        {
            _fold.Open = CloudPath;
            _entryView?.SetPath(SettingsFoldSource.Path);
            MarkDirty();
            return;
        }
        _entryView?.SetPath(path);
        MarkDirty();
    }

    private void ShowCloudList()
    {
        _cloudDeleteArmedAt = double.NegativeInfinity;
        _cloudResetArmedAt = double.NegativeInfinity;
        ShowCloudPage(CloudPath, "Settings.Category.CloudVariables".AsLocale("Cloud Variables").Resolve());
        LoadCloudVariables(force: false);
    }

    private void OpenNewCloudVariable()
    {
        if (CloudOwner == null)
        {
            SetCloudStatus(CloudSignedOut);
            return;
        }
        _cloudNewStatus = AccountEmail.Known && !AccountEmail.Verified ? CloudVerifyEmail : LocaleText.Empty;
        // the strips name the owners side, "only you" for an account and "members" for a group
        BuildCloudAccessRows(forNew: true);
        ShowCloudPage(CloudNewPath, "Settings.CloudVars.NewTitle".AsLocale("New Variable").Resolve());
    }

    private void OpenCloudVariable(CloudVariableDefinitionInfo definition)
    {
        bool kindChanged = CloudVariableAccess.IsGroup(definition.DefinitionOwnerId) != CloudVariableAccess.IsGroup(_cloudEditing?.DefinitionOwnerId)
            || _cloudEditing == null;
        _cloudEditing = definition;
        _cloudEditStatus = AccountEmail.Known && !AccountEmail.Verified ? CloudVerifyEmail : LocaleText.Empty;
        _cloudDeleteArmedAt = double.NegativeInfinity;
        if (kindChanged)
            BuildCloudAccessRows(forNew: false);
        else
            RefreshCloudAccessHints();
        ClearCloudEditValues();
        ShowCloudPage(CloudEditPath, definition.Subpath);
        LoadCloudEditValues(definition);
    }

    private void OpenCloudValue(CloudVariableValueInfo value)
    {
        _cloudValue = value;
        _cloudValueRead = null;
        _cloudResetArmedAt = double.NegativeInfinity;
        _cloudValueStatus = "Settings.CloudVars.Asking".AsLocale("Asking your account");
        SetCloudValueInteractable(false);
        ShowCloudPage(CloudValuePath, value.Path);
        ReadCloudValue(value.OwnerId, value.Path, LocaleText.Empty);
    }

    // LOADING

    // the refresh tick, an account signing in or out here starts the page over
    private void CloudTick()
    {
        string? account = CloudAccount;
        if (string.Equals(account, _cloudSeenAccount, StringComparison.Ordinal))
            return;
        _cloudSeenAccount = account;
        _cloudOwner = null;
        _cloudGroups.Clear();
        _cloudGroupsKnown = false;
        _cloudLoadedAt = double.NegativeInfinity;
        RebuildOwnerChoice();
        if (!_activeCategory.StartsWith(CloudPath, StringComparison.Ordinal))
        {
            _cloudDefinitions = new();
            _cloudHeld = new();
            SetCloudStatus(account == null ? CloudSignedOut : LocaleText.Empty);
            RebuildCloudRows();
            return;
        }
        if (_activeCategory != CloudPath)
            ShowCloudList();
        else
            LoadCloudVariables(force: true);
    }

    private void LoadCloudVariables(bool force)
    {
        var client = CloudClient;
        string? owner = CloudOwner;
        if (client == null || owner == null)
        {
            _cloudAsk++;
            _cloudDefinitions = new();
            _cloudHeld = new();
            SetCloudStatus(CloudSignedOut);
            RebuildCloudRows();
            return;
        }
        double now = World?.Time.TotalTime ?? 0.0;
        if (!force && now - _cloudLoadedAt < CloudStaleSeconds)
            return;
        _cloudLoadedAt = now;
        int ask = ++_cloudAsk;
        bool askGroups = force || !_cloudGroupsKnown;
        SetCloudStatus("Settings.CloudVars.Asking".AsLocale("Asking your account"));
        _ = Task.Run(async () =>
        {
            ApiResponse<List<CloudVariableDefinitionInfo>>? definitions = null;
            ApiResponse<List<CloudVariableValueInfo>>? held = null;
            ApiResponse<List<GroupInfo>>? groups = null;
            try
            {
                definitions = await client.ListCloudVariableDefinitions(owner).ConfigureAwait(false);
                held = await client.ListHeldCloudVariables(owner, 0, CloudValuesShown).ConfigureAwait(false);
                if (askGroups)
                    groups = await client.GetMyGroups().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: cloud variables for {owner} could not be read: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                if (ask != _cloudAsk)
                    return;
                if (groups is { Success: true })
                {
                    _cloudGroups.Clear();
                    foreach (var group in groups.Data ?? new List<GroupInfo>())
                    {
                        if (CanDefineFor(group))
                            _cloudGroups.Add(group);
                    }
                    _cloudGroupsKnown = true;
                    RebuildOwnerChoice();
                }
                _cloudDefinitions = definitions is { Success: true } ? definitions.Data ?? new() : new();
                _cloudDefinitions.Sort((a, b) => string.CompareOrdinal(a.Subpath, b.Subpath));
                _cloudHeld = held is { Success: true } ? held.Data ?? new() : new();
                _cloudHeld.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
                SetCloudStatus(definitions == null ? CloudUnreachable : definitions.Success ? CloudSummary() : CloudExplain(definitions));
                RebuildCloudRows();
            });
        });
    }

    // the service lets an owner or admin change a group's definitions. the library keeps none, the service refuses it
    private static bool CanDefineFor(GroupInfo group)
        => group.Id != LumoraClient.InventoryLibrary
            && (string.Equals(group.MyRole, "Owner", StringComparison.OrdinalIgnoreCase) || string.Equals(group.MyRole, "Admin", StringComparison.OrdinalIgnoreCase));

    private void PickCloudOwner(string? owner)
    {
        if (owner == _cloudOwner)
            return;
        _cloudOwner = owner;
        _cloudDefinitions = new();
        _cloudHeld = new();
        RebuildCloudRows();
        LoadCloudVariables(force: true);
    }

    private void LoadCloudEditValues(CloudVariableDefinitionInfo definition)
    {
        var client = CloudClient;
        if (client == null)
            return;
        int ask = ++_cloudEditAsk;
        string owner = definition.DefinitionOwnerId, subpath = definition.Subpath;
        _ = Task.Run(async () =>
        {
            ApiResponse<List<CloudVariableValueInfo>>? values = null;
            try
            {
                values = await client.ListCloudVariableValues(owner, subpath, 0, CloudValuesShown).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: values of {owner}.{subpath} could not be read: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                if (ask != _cloudEditAsk)
                    return;
                ClearCloudEditValues();
                long order = CloudEditValuesOrder;
                if (values is not { Success: true })
                {
                    _cloudEditRows.Add(CloudRow(CloudEditPath, new ListingLabel("cloudvars.edit.values.none",
                        "Settings.CloudVars.Values.Unread".AsLocale("Not shown"))
                    {
                        DetailText = values == null ? CloudUnreachable : CloudExplain(values),
                        Interactable = false,
                    }, ++order));
                    RefreshCloud();
                    return;
                }
                var list = values.Data ?? new List<CloudVariableValueInfo>();
                foreach (var value in list)
                {
                    string who = value.OwnerId;
                    _cloudEditRows.Add(CloudRow(CloudEditPath, new ListingLabel("cloudvars.edit.value." + who, CloudNameOf(who),
                        () => CloudShown(value.Value))
                    {
                        DetailText = "Settings.CloudVars.Value.Set".AsLocale("Set {0}", PeopleFormat.Ago(value.Timestamp)),
                        Tag = who,
                    }, ++order));
                }
                if (list.Count == 0)
                {
                    _cloudEditRows.Add(CloudRow(CloudEditPath, new ListingLabel("cloudvars.edit.values.none",
                        "Settings.CloudVars.Values.None".AsLocale("Nobody has set one yet"))
                    {
                        DetailText = "Settings.CloudVars.Values.None.Hint".AsLocale("Everyone reads the default until they do"),
                        Interactable = false,
                    }, ++order));
                }
                else if (list.Count >= CloudValuesShown)
                {
                    _cloudEditRows.Add(CloudRow(CloudEditPath, new ListingLabel("cloudvars.edit.values.more",
                        "Settings.CloudVars.Values.More".AsLocale("The newest {0}", CloudValuesShown))
                    {
                        Interactable = false,
                    }, ++order));
                }
                RefreshCloud();
            });
        });
    }

    private void ClearCloudEditValues()
    {
        foreach (var row in _cloudEditRows)
            _entries.Remove(CloudEditPath, row.Key);
        _cloudEditRows.Clear();
    }

    private void ReadCloudValue(string owner, string path, LocaleText after)
    {
        var client = CloudClient;
        if (client == null || CloudAccount == null)
        {
            _cloudValueStatus = CloudSignedOut;
            RefreshCloud();
            return;
        }
        int ask = ++_cloudEditAsk;
        _ = Task.Run(async () =>
        {
            ApiResponse<CloudVariableReadResult>? read = null;
            try
            {
                read = await client.GetCloudVariable(owner, path).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: cloud value {owner} {path} could not be read: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                if (ask != _cloudEditAsk || _cloudValue == null || _cloudValue.OwnerId != owner || _cloudValue.Path != path)
                    return;
                if (read is { Success: true, Data: { } answer })
                {
                    _cloudValueRead = answer;
                    // this screen is the local user's own space, so the plain words count too
                    bool write = answer.Access?.Write == true;
                    SetCloudValueInteractable(write);
                    _cloudValueStatus = !after.IsEmpty ? after
                        : write ? LocaleText.Empty
                        : "Settings.CloudVars.Value.ReadOnly".AsLocale("You can read this value but not change it");
                }
                else
                {
                    SetCloudValueInteractable(false);
                    _cloudValueStatus = read == null ? CloudUnreachable : CloudExplain(read);
                }
                RefreshCloud();
            });
        });
    }

    // CHANGES

    private void ChangeCloudDefault(string text)
    {
        var editing = _cloudEditing;
        if (editing == null)
            return;
        string? value = string.IsNullOrEmpty(text) ? null : text;
        if (string.Equals(value, editing.DefaultValue, StringComparison.Ordinal))
            return;
        if (value != null && !CloudVariableValues.Accepts(editing.VariableType, value))
        {
            _cloudEditStatus = CloudNotA(editing.VariableType);
            RefreshCloud();
            return;
        }
        SaveCloudDefinition(editing, Draft(editing, value, editing.ReadPermissions, editing.WritePermissions, editing.ListPermissions),
            "Settings.CloudVars.Saved.Default".AsLocale("The default is saved"));
    }

    private void ChangeCloudAccess(CloudAccessKind kind, int index)
    {
        var editing = _cloudEditing;
        if (editing == null)
            return;
        var choices = CloudChoices(kind, CloudVariableAccess.IsGroup(editing.DefinitionOwnerId));
        if (index < 0 || index >= choices.Count || index == CloudEditIndex(kind))
            return;
        bool worlds = CloudVariableAccess.Worlds(editing.ReadPermissions, editing.WritePermissions) ?? true;
        var read = editing.ReadPermissions;
        var write = editing.WritePermissions;
        var list = editing.ListPermissions;
        if (kind == CloudAccessKind.Read)
            read = CloudVariableAccess.Words(choices[index], worlds);
        else if (kind == CloudAccessKind.Write)
            write = CloudVariableAccess.Words(choices[index], worlds);
        else
            list = new List<string>(choices[index].Words);
        SaveCloudDefinition(editing, Draft(editing, editing.DefaultValue, read, write, list),
            "Settings.CloudVars.Saved.Access".AsLocale("Saved. Worlds holding it see the change in a few seconds"));
    }

    private void ChangeCloudWorlds(bool on)
    {
        var editing = _cloudEditing;
        if (editing == null || CloudVariableAccess.Worlds(editing.ReadPermissions, editing.WritePermissions) == on)
            return;
        SaveCloudDefinition(editing, Draft(editing, editing.DefaultValue,
                CloudVariableAccess.WithWorlds(editing.ReadPermissions, on), CloudVariableAccess.WithWorlds(editing.WritePermissions, on),
                editing.ListPermissions),
            on ? "Settings.CloudVars.Saved.WorldsOn".AsLocale("Worlds can use it now")
               : "Settings.CloudVars.Saved.WorldsOff".AsLocale("Only this screen can use it now"));
    }

    private static CloudVariableDefinitionDraft Draft(CloudVariableDefinitionInfo editing, string? defaultValue,
        IReadOnlyList<string> read, IReadOnlyList<string> write, IReadOnlyList<string> list)
        => new(editing.VariableType, defaultValue, read, write, list, editing.Subpath);

    private void SaveCloudDefinition(CloudVariableDefinitionInfo editing, CloudVariableDefinitionDraft draft, LocaleText done)
    {
        var client = CloudClient;
        if (client == null || CloudAccount == null)
        {
            _cloudEditStatus = CloudSignedOut;
            RefreshCloud();
            return;
        }
        if (_cloudBusy)
        {
            _cloudEditStatus = CloudStillSaving;
            RefreshCloud();
            return;
        }
        _cloudBusy = true;
        _cloudEditStatus = "Settings.CloudVars.Saving".AsLocale("Saving");
        RefreshCloud();
        string owner = editing.DefinitionOwnerId, subpath = editing.Subpath;
        _ = Task.Run(async () =>
        {
            ApiResponse<CloudVariableDefinitionInfo>? answer = null;
            try
            {
                answer = await client.DefineCloudVariable(owner, subpath, draft).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: cloud variable {owner}.{subpath} was not saved: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                _cloudBusy = false;
                if (answer is { Success: true, Data: { } saved })
                {
                    if (_cloudEditing != null && _cloudEditing.DefinitionOwnerId == owner && _cloudEditing.Subpath == subpath)
                        _cloudEditing = saved;
                    ReplaceCloudDefinition(saved);
                    CloudVariables.Cache?.RefreshPath(CloudVariablePath.Join(owner, subpath));
                    _cloudEditStatus = done;
                    RebuildCloudRows();
                }
                else
                {
                    _cloudEditStatus = answer == null ? CloudUnreachable : CloudExplain(answer);
                }
                RefreshCloudAccessHints();
            });
        });
    }

    private void ReplaceCloudDefinition(CloudVariableDefinitionInfo saved)
    {
        int at = _cloudDefinitions.FindIndex(d => d.DefinitionOwnerId == saved.DefinitionOwnerId && d.Subpath == saved.Subpath);
        if (at >= 0)
            _cloudDefinitions[at] = saved;
        else if (saved.DefinitionOwnerId == CloudOwner)
        {
            _cloudDefinitions.Add(saved);
            _cloudDefinitions.Sort((a, b) => string.CompareOrdinal(a.Subpath, b.Subpath));
        }
    }

    private void CreateCloudVariable()
    {
        var client = CloudClient;
        string? owner = CloudOwner;
        if (client == null || owner == null)
        {
            _cloudNewStatus = CloudSignedOut;
            RefreshCloud();
            return;
        }
        string name = _cloudNewName.Trim();
        if (!CloudVariablePath.IsSubpath(name))
        {
            _cloudNewStatus = name.Length == 0 ? "Settings.CloudVars.Name.Missing".AsLocale("Give it a name first") : CloudBadName;
            RefreshCloud();
            return;
        }
        string type = CloudTypes[System.Math.Clamp(_cloudNewType, 0, CloudTypes.Length - 1)];
        string? defaultValue = _cloudNewDefault.Length == 0 ? null : _cloudNewDefault;
        if (defaultValue != null && !CloudVariableValues.Accepts(type, defaultValue))
        {
            _cloudNewStatus = CloudNotA(type);
            RefreshCloud();
            return;
        }
        if (_cloudBusy)
        {
            _cloudNewStatus = CloudStillSaving;
            RefreshCloud();
            return;
        }
        bool group = CloudVariableAccess.IsGroup(owner);
        var draft = new CloudVariableDefinitionDraft(type, defaultValue,
            CloudVariableAccess.Words(CloudChoices(CloudAccessKind.Read, group)[Clamp(_cloudNewAccess[0], CloudAccessKind.Read, group)], _cloudNewWorlds),
            CloudVariableAccess.Words(CloudChoices(CloudAccessKind.Write, group)[Clamp(_cloudNewAccess[1], CloudAccessKind.Write, group)], _cloudNewWorlds),
            new List<string>(CloudChoices(CloudAccessKind.List, group)[Clamp(_cloudNewAccess[2], CloudAccessKind.List, group)].Words),
            name);
        _cloudBusy = true;
        _cloudNewStatus = "Settings.CloudVars.Making".AsLocale("Making it");
        RefreshCloud();
        _ = Task.Run(async () =>
        {
            ApiResponse<List<CloudVariableEnsureResult>>? answer = null;
            try
            {
                // ensure never define, a taken name gets reported, never overwritten
                answer = await client.EnsureCloudVariableDefinitions(owner, new[] { draft }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: cloud variable {owner}.{name} was not made: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                _cloudBusy = false;
                var made = answer is { Success: true, Data.Count: > 0 } ? answer.Data[0] : null;
                if (answer == null)
                    _cloudNewStatus = CloudUnreachable;
                else if (!answer.Success)
                    _cloudNewStatus = CloudExplain(answer);
                else if (made == null)
                    _cloudNewStatus = CloudUnreachable;
                else if (made.Error != null)
                    _cloudNewStatus = CloudExplainCode(made.Error, null);
                else if (!made.Created)
                    _cloudNewStatus = "Settings.CloudVars.Taken".AsLocale("There is a variable called {0} already. Open it from the list to change it", name);
                else if (made.Definition != null)
                {
                    ReplaceCloudDefinition(made.Definition);
                    RebuildCloudRows();
                    _cloudNewName = string.Empty;
                    _cloudNewDefault = string.Empty;
                    _cloudNewStatus = LocaleText.Empty;
                    OpenCloudVariable(made.Definition);
                    _cloudEditStatus = "Settings.CloudVars.Made".AsLocale("Made. Objects and worlds can use it by the path above");
                    RefreshCloud();
                    return;
                }
                RefreshCloud();
            });
        });
    }

    private static int Clamp(int index, CloudAccessKind kind, bool group)
        => System.Math.Clamp(index, 0, CloudChoices(kind, group).Count - 1);

    private void DeleteCloudVariable()
    {
        var editing = _cloudEditing;
        var client = CloudClient;
        if (editing == null || client == null || CloudAccount == null)
            return;
        double now = World?.Time.TotalTime ?? 0.0;
        if (now - _cloudDeleteArmedAt > CloudArmSeconds)
        {
            _cloudDeleteArmedAt = now;
            _cloudEditStatus = "Settings.CloudVars.Delete.Again".AsLocale("Press Delete again to remove {0} and every value of it", editing.Subpath);
            RefreshCloud();
            return;
        }
        _cloudDeleteArmedAt = double.NegativeInfinity;
        if (_cloudBusy)
        {
            _cloudEditStatus = CloudStillSaving;
            RefreshCloud();
            return;
        }
        _cloudBusy = true;
        string owner = editing.DefinitionOwnerId, subpath = editing.Subpath;
        _cloudEditStatus = "Settings.CloudVars.Deleting".AsLocale("Deleting");
        RefreshCloud();
        _ = Task.Run(async () =>
        {
            ApiResponse<System.Text.Json.JsonElement>? answer = null;
            try
            {
                answer = await client.DeleteCloudVariableDefinition(owner, subpath).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: cloud variable {owner}.{subpath} was not deleted: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                _cloudBusy = false;
                if (answer is { Success: true } || answer?.Error == "no_definition")
                {
                    _cloudDefinitions.RemoveAll(d => d.DefinitionOwnerId == owner && d.Subpath == subpath);
                    _cloudHeld.RemoveAll(v => v.Path == CloudVariablePath.Join(owner, subpath));
                    CloudVariables.Cache?.RefreshPath(CloudVariablePath.Join(owner, subpath));
                    if (_cloudEditing != null && _cloudEditing.DefinitionOwnerId == owner && _cloudEditing.Subpath == subpath)
                        _cloudEditing = null;
                    RebuildCloudRows();
                    ShowCloudPage(CloudPath, "Settings.Category.CloudVariables".AsLocale("Cloud Variables").Resolve());
                    SetCloudStatus("Settings.CloudVars.Deleted".AsLocale("{0} and every value of it are gone", subpath));
                    return;
                }
                _cloudEditStatus = answer == null ? CloudUnreachable : CloudExplain(answer);
                RefreshCloud();
            });
        });
    }

    private void SetCloudValue(string text)
    {
        var value = _cloudValue;
        var read = _cloudValueRead;
        var client = CloudClient;
        if (value == null || read?.Definition == null || client == null || CloudAccount == null)
            return;
        string type = read.Definition.VariableType;
        bool textual = type == CloudVariableValues.Text || type.StartsWith("string:", StringComparison.Ordinal) || type == CloudVariableValues.Address;
        string? next = textual ? text ?? string.Empty : (text ?? string.Empty).Trim();
        if (!textual && next.Length == 0)
        {
            _cloudValueStatus = "Settings.CloudVars.Value.Empty".AsLocale("Type a value, or use Reset to go back to the default");
            RefreshCloud();
            return;
        }
        if (string.Equals(next, read.Value, StringComparison.Ordinal))
            return;
        if (!CloudVariableValues.Accepts(type, next))
        {
            _cloudValueStatus = CloudNotA(type);
            RefreshCloud();
            return;
        }
        if (_cloudBusy)
        {
            _cloudValueStatus = CloudStillSaving;
            RefreshCloud();
            return;
        }
        _cloudBusy = true;
        _cloudValueStatus = "Settings.CloudVars.Saving".AsLocale("Saving");
        RefreshCloud();
        string owner = value.OwnerId, path = value.Path;
        _ = Task.Run(async () =>
        {
            ApiResponse<CloudVariableValueInfo>? answer = null;
            try
            {
                answer = await client.SetCloudVariable(owner, path, next).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: cloud value {owner} {path} was not saved: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                _cloudBusy = false;
                if (answer is { Success: true, Data: { } saved })
                {
                    if (_cloudValueRead != null && _cloudValue?.OwnerId == owner && _cloudValue.Path == path)
                        _cloudValueRead.Value = saved.Value;
                    int at = _cloudHeld.FindIndex(v => v.OwnerId == owner && v.Path == path);
                    if (at >= 0)
                        _cloudHeld[at] = saved;
                    CloudVariables.Cache?.RefreshPath(path, owner);
                    _cloudValueStatus = "Settings.CloudVars.Saved.Value".AsLocale("Saved. Worlds holding it see it in a few seconds");
                    RebuildCloudRows();
                }
                else
                {
                    _cloudValueStatus = answer == null ? CloudUnreachable : CloudExplain(answer);
                }
                RefreshCloud();
            });
        });
    }

    private void ResetCloudValue()
    {
        var value = _cloudValue;
        var client = CloudClient;
        if (value == null || client == null || CloudAccount == null)
            return;
        double now = World?.Time.TotalTime ?? 0.0;
        if (now - _cloudResetArmedAt > CloudArmSeconds)
        {
            _cloudResetArmedAt = now;
            _cloudValueStatus = "Settings.CloudVars.Reset.Again".AsLocale("Press Reset again to forget this value");
            RefreshCloud();
            return;
        }
        _cloudResetArmedAt = double.NegativeInfinity;
        if (_cloudBusy)
        {
            _cloudValueStatus = CloudStillSaving;
            RefreshCloud();
            return;
        }
        _cloudBusy = true;
        string owner = value.OwnerId, path = value.Path;
        _cloudValueStatus = "Settings.CloudVars.Resetting".AsLocale("Resetting");
        RefreshCloud();
        _ = Task.Run(async () =>
        {
            ApiResponse<System.Text.Json.JsonElement>? answer = null;
            try
            {
                answer = await client.ResetCloudVariable(owner, path).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: cloud value {owner} {path} was not reset: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                _cloudBusy = false;
                if (answer is { Success: true })
                {
                    _cloudHeld.RemoveAll(v => v.OwnerId == owner && v.Path == path);
                    CloudVariables.Cache?.RefreshPath(path, owner);
                    RebuildCloudRows();
                    ReadCloudValue(owner, path, "Settings.CloudVars.Reset.Done".AsLocale("Back to the default"));
                    return;
                }
                _cloudValueStatus = answer == null ? CloudUnreachable : CloudExplain(answer);
                RefreshCloud();
            });
        });
    }

    // ROWS

    private void RebuildCloudRows()
    {
        foreach (var row in _cloudRows)
            _entries.Remove(CloudPath, row.Key);
        _cloudRows.Clear();
        bool signedIn = CloudOwner != null;
        if (_cloudNewRow != null)
            _cloudNewRow.Interactable = signedIn;
        if (_cloudRefreshRow != null)
            _cloudRefreshRow.Interactable = signedIn;
        if (_cloudOwnerRow != null)
            _cloudOwnerRow.Interactable = signedIn;

        long order = CloudVariablesOrder;
        foreach (var definition in _cloudDefinitions)
        {
            var shown = definition;
            _cloudRows.Add(CloudRow(CloudPath, new ListingAction("cloudvars.def." + shown.Subpath, shown.Subpath)
            {
                DetailText = DescribeCloudDefinition(shown),
                ButtonLabel = "Settings.CloudVars.Edit".AsLocale("Edit"),
                Invoke = () => OpenCloudVariable(shown),
            }, ++order));
        }
        if (_cloudDefinitions.Count == 0 && signedIn)
        {
            _cloudRows.Add(CloudRow(CloudPath, new ListingLabel("cloudvars.def.none", "Settings.CloudVars.None".AsLocale("No variables yet"))
            {
                DetailText = "Settings.CloudVars.None.Hint".AsLocale("Make one with New Variable. Imported objects that keep values make theirs here too"),
                Interactable = false,
            }, ++order));
        }

        order = CloudValuesOrder;
        foreach (var value in _cloudHeld)
        {
            var shown = value;
            _cloudRows.Add(CloudRow(CloudPath, new ListingAction("cloudvars.val." + shown.Path, shown.Path)
            {
                DetailText = "Settings.CloudVars.Value.Describe".AsLocale("{0}, set {1}", CloudShown(shown.Value), PeopleFormat.Ago(shown.Timestamp)),
                ButtonLabel = "Settings.CloudVars.Open".AsLocale("Open"),
                Invoke = () => OpenCloudValue(shown),
            }, ++order));
        }
        if (_cloudHeld.Count == 0 && signedIn)
        {
            _cloudRows.Add(CloudRow(CloudPath, new ListingLabel("cloudvars.val.none", "Settings.CloudVars.Values.NoneHeld".AsLocale("No values held"))
            {
                DetailText = "Settings.CloudVars.Values.NoneHeld.Hint".AsLocale("A value shows here once something sets one"),
                Interactable = false,
            }, ++order));
        }
        RefreshCloud();
    }

    private void SetCloudValueInteractable(bool on)
    {
        if (_cloudValueField != null)
            _cloudValueField.Interactable = on;
        if (_cloudValueReset != null)
            _cloudValueReset.Interactable = on;
    }

    private void SetCloudStatus(LocaleText status)
    {
        _cloudStatus = status;
        RefreshCloud();
    }

    private void RefreshCloud()
    {
        _entryView?.RefreshValues();
        MarkDirty();
    }

    private void OnCloudWorld(Action action)
    {
        var world = World;
        if (world == null || world.IsDisposed)
            return;
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                action();
        });
    }

    private void CloudLocaleChanged()
    {
        RebuildOwnerChoice();
        BuildCloudAccessRows(forNew: true);
        BuildCloudAccessRows(forNew: false);
        RebuildCloudRows();
    }

    // TEXT

    private static readonly LocaleText CloudBadName =
        "Settings.CloudVars.Name.Bad".AsLocale("A name takes letters, numbers, dots, dashes and underscores, and can't start or end with a dot");
    private static readonly LocaleText CloudStillSaving =
        "Settings.CloudVars.StillSaving".AsLocale("Still saving the last change. Try again in a moment");
    private static readonly LocaleText CloudVerifyEmail =
        "Settings.CloudVars.VerifyEmail".AsLocale("Verify your email to make or change variables. Reading them works without it");

    private static LocaleText CloudNotA(string type)
        => "Settings.CloudVars.NotA".AsLocale("That isn't a value of type {0}", type);

    private LocaleText CloudSummary()
    {
        var count = "Settings.CloudVars.Summary".AsLocale("{0} variables, {1} values held", _cloudDefinitions.Count, _cloudHeld.Count);
        return AccountEmail.Known && !AccountEmail.Verified
            ? "Settings.CloudVars.SummaryVerify".AsLocale("{0}. Verify your email to make or change variables", count.Resolve())
            : count;
    }

    private string DescribeCloudDefinition(CloudVariableDefinitionInfo definition)
    {
        bool group = CloudVariableAccess.IsGroup(definition.DefinitionOwnerId);
        var readChoices = CloudVariableAccess.Read(group);
        var writeChoices = CloudVariableAccess.Write(group);
        int read = CloudVariableAccess.Find(readChoices, definition.ReadPermissions);
        int write = CloudVariableAccess.Find(writeChoices, definition.WritePermissions);
        return "Settings.CloudVars.Describe".AsLocale("{0}. Read: {1}. Change: {2}", definition.VariableType,
            read >= 0 ? readChoices[read].Label.Resolve() : CloudCustom.Resolve(),
            write >= 0 ? writeChoices[write].Label.Resolve() : CloudCustom.Resolve()).Resolve();
    }

    private static string CloudShown(string? text)
    {
        if (text == null)
            return "Settings.CloudVars.Nothing".AsLocale("nothing").Resolve();
        if (text.Length == 0)
            return "Settings.CloudVars.EmptyText".AsLocale("empty text").Resolve();
        return text.Length <= CloudShownChars ? text : text[..CloudShownChars] + "...";
    }

    // user name once known, otherwise the id, same for groups we dont run
    private string CloudNameOf(string ownerId)
    {
        if (ownerId == CloudAccount)
            return "Settings.CloudVars.Owner.You".AsLocale("You").Resolve();
        if (CloudVariablePath.IsGroup(ownerId))
            return _cloudGroups.Find(g => g.Id == ownerId)?.Name ?? ownerId;
        return SealCloud.Directory?.NameOf(ownerId, _ => OnCloudWorld(RenameCloudEditRows)) ?? ownerId;
    }

    private void RenameCloudEditRows()
    {
        foreach (var row in _cloudEditRows)
        {
            if (row.Tag is string ownerId)
                row.LabelText = CloudNameOf(ownerId);
        }
        RefreshCloud();
    }

    private static LocaleText DescribeCloudType(string type) => type switch
    {
        "string" => "Settings.CloudVars.TypeHint.String".AsLocale("Text, up to 256 characters"),
        "string:8192" => "Settings.CloudVars.TypeHint.LongString".AsLocale("Long text, up to 8192 characters"),
        "int" => "Settings.CloudVars.TypeHint.Int".AsLocale("A whole number"),
        "long" => "Settings.CloudVars.TypeHint.Long".AsLocale("A big whole number"),
        "float" => "Settings.CloudVars.TypeHint.Float".AsLocale("A number with a fraction"),
        "double" => "Settings.CloudVars.TypeHint.Double".AsLocale("A precise number with a fraction"),
        "bool" => "Settings.CloudVars.TypeHint.Bool".AsLocale("On or off"),
        "float3" => "Settings.CloudVars.TypeHint.Float3".AsLocale("Three numbers, like a position"),
        "color" => "Settings.CloudVars.TypeHint.Color".AsLocale("A colour"),
        "colorHDR" => "Settings.CloudVars.TypeHint.ColorHDR".AsLocale("A colour that can glow brighter than white"),
        "floatQ" => "Settings.CloudVars.TypeHint.FloatQ".AsLocale("A rotation"),
        "uri" => "Settings.CloudVars.TypeHint.Uri".AsLocale("A web address"),
        "datetime" => "Settings.CloudVars.TypeHint.DateTime".AsLocale("A date and time"),
        "timespan" => "Settings.CloudVars.TypeHint.TimeSpan".AsLocale("A length of time"),
        "guid" => "Settings.CloudVars.TypeHint.Guid".AsLocale("A unique id"),
        _ => LocaleText.Empty,
    };

    private static LocaleText CloudExplain(ApiResponse answer)
    {
        if (answer.Error is { Length: > 0 } code)
            return CloudExplainCode(code, answer.Message);
        if (answer.Status == HttpStatusCode.NotFound)
            return "Settings.CloudVars.NoService".AsLocale("The account service doesn't keep cloud variables yet");
        if ((int)answer.Status == 429)
            return "Settings.CloudVars.TooFast".AsLocale("Too many asks at once. Try again in a moment");
        if (answer.Status == 0)
            return CloudUnreachable;
        return "Settings.CloudVars.Failed".AsLocale("That didn't work ({0}). {1}", (int)answer.Status, answer.Message ?? string.Empty);
    }

    private static LocaleText CloudExplainCode(string code, string? message) => code switch
    {
        "not_owner" => "Settings.CloudVars.Error.NotOwner".AsLocale("Only a member of the group can see its variables"),
        "not_definition_owner" => "Settings.CloudVars.Error.NotDefinitionOwner".AsLocale("Only its owner, or a group's owners and admins, can change it"),
        "email_not_verified" => CloudVerifyEmail,
        "type_change_with_values" => "Settings.CloudVars.Error.TypeChange".AsLocale("The type can't change while values of it exist"),
        "type_mismatch" => "Settings.CloudVars.Error.TypeMismatch".AsLocale("There is one of that name already, of another type"),
        "definition_limit" => "Settings.CloudVars.Error.DefinitionLimit".AsLocale("There's no room for more variables on this owner"),
        "value_limit" => "Settings.CloudVars.Error.ValueLimit".AsLocale("Too many values held already"),
        "bad_path" => CloudBadName,
        "bad_type" => "Settings.CloudVars.Error.BadType".AsLocale("That type isn't one a variable can be"),
        "bad_default" => "Settings.CloudVars.Error.BadDefault".AsLocale("The default isn't a value of the type"),
        "bad_value" => "Settings.CloudVars.Error.BadValue".AsLocale("That isn't a value of the type"),
        "bad_permissions" => "Settings.CloudVars.Error.BadPermissions".AsLocale("Those choices don't go together: {0}", message ?? string.Empty),
        "write_denied" => "Settings.CloudVars.Error.WriteDenied".AsLocale("You can't change this value"),
        "read_denied" => "Settings.CloudVars.Error.ReadDenied".AsLocale("You can't read this value"),
        "list_denied" => "Settings.CloudVars.Error.ListDenied".AsLocale("Only some people can see everyone's values of it"),
        "no_definition" => "Settings.CloudVars.Error.NoDefinition".AsLocale("That variable doesn't exist any more"),
        "unknown_owner" => "Settings.CloudVars.Error.UnknownOwner".AsLocale("No such account or group"),
        _ => "Settings.CloudVars.Error.Other".AsLocale("Refused: {0}", message ?? code),
    };
}
