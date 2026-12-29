// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Templates;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class CreatePage : WorldSheet
{
    public static readonly LocaleText Line = "Worlds.Create.Hint.Start".AsLocale("Pick a template, name it, then start the session.");
    private static readonly LocaleText NameLabel = "Worlds.Create.Name".AsLocale("Name");
    private static readonly LocaleText ModeLabel = "Worlds.HostAs.Mode".AsLocale("Mode");
    private static readonly LocaleText StartLabel = "Worlds.Sheet.Start".AsLocale("Start session");
    private static readonly LocaleText SectionWorld = "Worlds.Sheet.Section.World".AsLocale("The world");

    public readonly SessionOptionsForm Options;
    public Action<string>? Hosted;

    private readonly BigAction _start;
    private readonly List<HostGroupOption> _groups = new();
    private string _template = "LocalHome";
    private WorldMode _mode;
    private string _name = string.Empty;
    private int _group = -1;
    private bool _membersOnly = true;
    private bool _groupsReading;
    private bool _groupsRead;
    private ListingChoice? _modeRow;
    private WorldMode[] _modes = Array.Empty<WorldMode>();

    public string Template => _template;
    public WorldMode Mode => _mode;
    public HostGroupOption? Group => _group >= 0 && _group < _groups.Count ? _groups[_group] : null;
    public BigAction StartButton => _start;

    public CreatePage(WorldsScreen screen, Dashboard dash, Slot host) : base(screen, dash, host, "Create")
    {
        Options = new SessionOptionsForm(Reread);
        if (WorldTemplates.AvailableTemplates.Count > 0)
            _template = WorldTemplates.AvailableTemplates[0];
        _mode = WorldTemplates.DefaultMode(_template);
        _start = AddButton("plus", StartLabel, ActionColour.Of(ActionColour.Host), BigAction.Look.Main, Host);
    }

    public void Open()
    {
        ReadGroups();
        Options.Open();
        _name = string.Empty;
        Hush();
        Show();
    }

    public void OpenFor(GroupHosting hosting, string groupName, string worldName, WorldMode mode)
    {
        _group = _groups.FindIndex(g => string.Equals(g.Id, hosting.GroupId, StringComparison.Ordinal));
        if (_group < 0)
        {
            _groups.Add(new HostGroupOption(hosting.GroupId, hosting.GroupTag, groupName, hosting.MembersOnly));
            _group = _groups.Count - 1;
        }
        _membersOnly = hosting.MembersOnly;
        foreach (var allowed in WorldTemplates.AllowedModes(_template))
        {
            if (allowed == mode)
                _mode = mode;
        }
        Open();
        _name = worldName ?? string.Empty;
        Rebuild();
    }

    public override void Tick()
    {
        base.Tick();
        Options.Tick();
    }

    private string DefaultName()
        => Group is { Name.Length: > 0 } picked ? HostForGroups.DefaultWorldName(picked.Name).Resolve() : WorldsLocale.Template(_template).Resolve();

    protected override void Compose()
    {
        var templates = new List<(string, string, string, string)>();
        foreach (var template in WorldTemplates.AvailableTemplates)
            templates.Add((template, WorldsLocale.Template(template).Resolve(), QuickWorldWords.TemplateLine(template), QuickWorldWords.TemplateIcon(template)));
        Section("template", WorldsLocale.CreateTemplate);
        Rows.AddRoot(new SheetTiles("templates") { Options = templates, Read = () => _template, Write = PickTemplate });

        Section("world", SectionWorld);
        Rows.AddRoot(new ListingTextField("name", NameLabel)
        {
            Read = () => _name,
            Write = text => _name = text ?? string.Empty,
            Placeholder = DefaultName(),
            MaxLength = DashTextField.WorldNameLength,
        });
        _modes = new List<WorldMode>(WorldTemplates.AllowedModes(_template)).ToArray();
        _modeRow = Rows.AddRoot(new ListingChoice("mode", ModeLabel)
        {
            Options = Array.ConvertAll(_modes, m => WorldsLocale.Mode(m).Resolve()),
            Read = () => Array.IndexOf(_modes, _mode),
            Write = index => PickMode(_modes[index]),
            DetailText = WorldsLocale.ModeHint(_mode),
        });
        if (_groups.Count > 0)
        {
            var names = new List<string> { HostForGroups.Nobody.Resolve() };
            foreach (var group in _groups)
                names.Add(group.Name);
            Rows.AddRoot(new ListingDropdown("group", HostForGroups.Label) { Options = names, Read = () => _group + 1, Write = index => PickGroup(index - 1) });
        }
        // members plus friends matches the same people as members only while there are no contacts, so its not offered - xlinka
        if (Group != null)
        {
            Rows.AddRoot(new ListingChoice("groupaccess", WorldsLocale.CreateAccess)
            {
                Options = new[] { AccessLabels.GroupLabel(true).Resolve(), AccessLabels.GroupLabel(false).Resolve() },
                Read = () => _membersOnly ? 0 : 1,
                Write = index => _membersOnly = index == 0,
            });
        }
        Options.AddRows(Rows, access: Group == null);
    }

    public void PickTemplate(string template)
    {
        if (_template == template)
            return;
        _template = template;
        // templates can be social-only, the mode list follows the template and preselects its default
        var allowed = new List<WorldMode>(WorldTemplates.AllowedModes(template));
        if (!allowed.Contains(_mode))
            _mode = WorldTemplates.DefaultMode(template);
        Rebuild();
    }

    public void PickMode(WorldMode mode)
    {
        _mode = mode;
        if (_modeRow != null)
            _modeRow.DetailText = WorldsLocale.ModeHint(mode);
        Reread();
    }

    public void PickGroup(int index)
    {
        _group = index;
        if (Group is { } picked)
            _membersOnly = picked.MembersOnly;
        Rebuild();
    }

    // only names for the picker, a join is checked against the HOST's roster and never this - xlinka
    private void ReadGroups()
    {
        if (_groupsReading || _groupsRead || !HostForGroups.SignedIn)
            return;
        _groupsReading = true;
        Screen.StartTask(async () =>
        {
            var options = await HostForGroups.FetchAsync();
            await WorldContext.ToWorld();
            _groupsReading = false;
            if (Screen.IsDestroyed)
                return;
            _groupsRead = true;
            string? picked = Group?.Id;
            _groups.Clear();
            _groups.AddRange(options);
            _group = picked == null ? -1 : _groups.FindIndex(g => g.Id == picked);
            if (Root.ActiveSelf.Value)
                Rebuild();
        });
    }

    private void Host()
    {
        var manager = Engine.Current?.WorldManager;
        if (manager == null)
        {
            Say(WorldsLocale.NoManager, DashTheme.Warning);
            return;
        }
        string typed = _name.Trim();
        string name = typed.Length > 0 ? typed : DefaultName();
        var hosting = Group is { } picked ? new GroupHosting(picked.Id, picked.Tag, _membersOnly) : null;
        Say(WorldsLocale.Hosting(name), DashTheme.TextDim);
        // SetHostRegion only counts for sessions started after it, so it goes before HostNewWorld
        WorldDirectory.SetHostRegion(Options.Region);
        var world = manager.HostNewWorld(_template, name, Options.Access, Options.MaxUsers, _mode, hosting, mature: Options.Mature);
        if (world == null)
        {
            Say(WorldsLocale.HostFailed, DashTheme.Negative);
            return;
        }
        WorldDirectory.SetListing(world, Options.Listing(name));
        Options.Remember();
        _name = string.Empty;
        Hosted?.Invoke(WorldsLocale.Hosted(name, WorldsLocale.Mode(_mode)).Resolve());
    }
}
