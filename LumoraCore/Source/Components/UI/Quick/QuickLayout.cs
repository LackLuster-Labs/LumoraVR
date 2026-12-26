// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using Lumora.Core.Input;

namespace Lumora.Core.Components.UI;

// one settings value each so both follow the account and stay on the machine while signed out
// nothing is stored until something is changed, an untouched menu always gets the default of this build
// ids this build doesnt know are kept, another version may know them - xlinka
internal static class QuickLayout
{
    public const string MenuKey = "Engine.Interface.QuickMenu";
    public const string HomeKey = "Engine.Interface.BigHome";

    // the account takes 16384 characters a value and refuses the whole batch over it
    private const int LongestValue = 15000;
    private const int LongestName = 80;

    public enum Group
    {
        Go,
        Do,
    }

    private sealed class Held
    {
        public readonly List<string> Go = new();
        public readonly List<string> Do = new();
        public readonly List<QuickPins.Pin> Pins = new();
        // pins of a kind this build doesnt know, written back as they came
        public readonly List<StoredPin> Foreign = new();
        public bool Custom;

        public List<string> Of(Group group) => group == Group.Go ? Go : Do;
    }

    private sealed class Stored
    {
        public List<string>? Go { get; set; }
        public List<string>? Do { get; set; }
        public List<StoredPin>? Pins { get; set; }
    }

    private sealed class StoredPin
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Pic { get; set; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly object Gate = new();
    private static Held? _held;
    private static List<string>? _home;
    private static bool _homeCustom;
    private static bool _hooked;
    private static int _version;

    // raised on the main thread
    public static event Action? Changed;

    public static int Version => Volatile.Read(ref _version);

    public static bool Follows(string key) => key == MenuKey || key == HomeKey;

    public static readonly string[] FirstGo = { "worlds", "avatars", "social", "inventory", "market" };

    // seated mode needs a headset, desktop gets invite in that spot
    public static string[] FirstDo => new[] { "home", "respawn", "safety", SeatedMode.InHeadset ? "seated" : "invite" };

    public static bool Custom
    {
        get
        {
            lock (Gate)
                return Menu().Custom;
        }
    }

    public static void Read(Group group, List<string> into)
    {
        into.Clear();
        lock (Gate)
        {
            var held = Menu();
            if (held.Custom)
                into.AddRange(held.Of(group));
            else
                into.AddRange(group == Group.Go ? FirstGo : FirstDo);
        }
    }

    public static bool Has(string id)
    {
        lock (Gate)
        {
            var held = Menu();
            return held.Custom ? held.Go.Contains(id) || held.Do.Contains(id)
                : Array.IndexOf(FirstGo, id) >= 0 || Array.IndexOf(FirstDo, id) >= 0;
        }
    }

    public static bool Add(string id, Group group) => Edit(held =>
    {
        if (held.Go.Contains(id) || held.Do.Contains(id))
            return false;
        held.Of(group).Add(id);
        return true;
    });

    // before = the id it goes in front of, null = last. going by id keeps the ones this build doesnt show in place
    public static bool Move(string id, Group group, string? before) => Edit(held =>
    {
        if (id == before || !held.Go.Contains(id) && !held.Do.Contains(id))
            return false;
        held.Go.Remove(id);
        held.Do.Remove(id);
        var list = held.Of(group);
        int at = before == null ? -1 : list.IndexOf(before);
        if (at < 0)
            list.Add(id);
        else
            list.Insert(at, id);
        return true;
    });

    public static bool Remove(string id) => Edit(held =>
    {
        bool gone = held.Go.Remove(id) | held.Do.Remove(id);
        return gone | held.Pins.RemoveAll(p => IdOf(p) == id) > 0;
    });

    public static void StartOver()
    {
        if (Lumora.Core.Settings.HasValue(MenuKey))
            Lumora.Core.Settings.DeleteValue(MenuKey);
    }

    // raw stored text so PutBack can undo Start over, null = never customised
    public static string? Keep() => Custom ? Lumora.Core.Settings.ReadValue<string>(MenuKey, string.Empty) : null;

    public static void PutBack(string kept) => Lumora.Core.Settings.WriteValue(MenuKey, kept);

    public static string IdOf(QuickPins.Kind kind, string id) => kind switch
    {
        QuickPins.Kind.World => "w:",
        QuickPins.Kind.Avatar => "a:",
        _ => "f:",
    } + id;

    public static string IdOf(QuickPins.Pin pin) => IdOf(pin.Kind, pin.Id);

    public static QuickPins.Pin? PinOf(string id)
    {
        lock (Gate)
        {
            foreach (var pin in Menu().Pins)
            {
                if (IdOf(pin) == id)
                    return pin;
            }
        }
        return null;
    }

    public static IReadOnlyList<QuickPins.Pin> Pins
    {
        get
        {
            lock (Gate)
                return Menu().Pins.ToArray();
        }
    }

    public static bool AddPin(QuickPins.Pin pin) => Edit(held =>
    {
        string id = IdOf(pin);
        if (string.IsNullOrEmpty(pin.Id) || held.Pins.Exists(p => IdOf(p) == id))
            return false;
        string name = pin.Name ?? string.Empty;
        held.Pins.Add(pin with
        {
            Name = name.Length > LongestName ? name[..LongestName] : name,
            Picture = string.IsNullOrEmpty(pin.Picture) ? null : pin.Picture,
        });
        if (!held.Go.Contains(id) && !held.Do.Contains(id))
            held.Do.Add(id);
        return true;
    });

    public static bool HomeCustom
    {
        get
        {
            lock (Gate)
            {
                Home();
                return _homeCustom;
            }
        }
    }

    public static void ReadHome(List<string> into, IReadOnlyList<string> first)
    {
        into.Clear();
        lock (Gate)
        {
            var home = Home();
            into.AddRange(_homeCustom ? home : first);
        }
    }

    public static void WriteHome(IReadOnlyList<string> parts) => Lumora.Core.Settings.WriteValue(HomeKey, string.Join(",", parts));

    public static void StartHomeOver()
    {
        if (Lumora.Core.Settings.HasValue(HomeKey))
            Lumora.Core.Settings.DeleteValue(HomeKey);
    }

    private static bool Edit(Func<Held, bool> change)
    {
        string text;
        lock (Gate)
        {
            var now = Menu();
            var next = new Held { Custom = true };
            next.Go.AddRange(now.Custom ? now.Go : FirstGo);
            next.Do.AddRange(now.Custom ? now.Do : FirstDo);
            next.Pins.AddRange(now.Pins);
            next.Foreign.AddRange(now.Foreign);
            if (!change(next))
                return false;
            text = Format(next);
            if (text.Length > LongestValue)
                return false;
        }
        Lumora.Core.Settings.WriteValue(MenuKey, text);
        return true;
    }

    private static Held Menu()
    {
        Hook();
        return _held ??= Parse(Lumora.Core.Settings.HasValue(MenuKey) ? Lumora.Core.Settings.ReadValue<string>(MenuKey, string.Empty) : null);
    }

    private static List<string> Home()
    {
        Hook();
        if (_home != null)
            return _home;
        _homeCustom = Lumora.Core.Settings.HasValue(HomeKey);
        _home = new List<string>();
        if (_homeCustom)
        {
            foreach (var part in (Lumora.Core.Settings.ReadValue<string>(HomeKey, string.Empty) ?? string.Empty)
                         .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!_home.Contains(part))
                    _home.Add(part);
            }
        }
        return _home;
    }

    private static void Hook()
    {
        if (_hooked)
            return;
        _hooked = true;
        Lumora.Core.Settings.Changed += OnSetting;
    }

    // changes that come from the account arrive off the main thread - xlinka
    private static void OnSetting(string key, bool fromAccount)
    {
        if (!Follows(key))
            return;
        lock (Gate)
        {
            if (key == MenuKey)
                _held = null;
            else
                _home = null;
        }
        Interlocked.Increment(ref _version);
        if (!fromAccount)
        {
            Changed?.Invoke();
            return;
        }
        var world = Engine.Current?.WorldManager?.UserspaceWorld;
        if (world != null)
            world.RunSynchronously(() => Changed?.Invoke());
        else
            Changed?.Invoke();
    }

    private static string Format(Held held)
    {
        var stored = new Stored { Go = held.Go, Do = held.Do };
        if (held.Pins.Count + held.Foreign.Count > 0)
        {
            stored.Pins = new List<StoredPin>();
            foreach (var pin in held.Pins)
                stored.Pins.Add(new StoredPin { Id = IdOf(pin), Name = pin.Name, Pic = pin.Picture });
            stored.Pins.AddRange(held.Foreign);
        }
        return JsonSerializer.Serialize(stored, Json);
    }

    private static Held Parse(string? text)
    {
        var held = new Held();
        if (string.IsNullOrEmpty(text))
            return held;
        Stored? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Stored>(text, Json);
        }
        catch (JsonException)
        {
            return held;
        }
        if (stored?.Go == null && stored?.Do == null)
            return held;
        held.Custom = true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Take(stored.Go, held.Go, seen);
        Take(stored.Do, held.Do, seen);
        foreach (var pin in stored.Pins ?? new List<StoredPin>())
        {
            if (pin?.Id is not { Length: > 2 } id || id[1] != ':' || held.Pins.Exists(p => IdOf(p) == id))
                continue;
            QuickPins.Kind? kind = id[0] switch { 'w' => QuickPins.Kind.World, 'a' => QuickPins.Kind.Avatar, 'f' => QuickPins.Kind.Friend, _ => null };
            if (kind == null)
            {
                held.Foreign.Add(pin);
                continue;
            }
            held.Pins.Add(new QuickPins.Pin(kind.Value, id[2..], pin.Name ?? string.Empty, string.IsNullOrEmpty(pin.Pic) ? null : pin.Pic));
            if (seen.Add(id))
                held.Do.Add(id);
        }
        return held;
    }

    private static void Take(List<string>? from, List<string> into, HashSet<string> seen)
    {
        if (from == null)
            return;
        foreach (var id in from)
        {
            if (!string.IsNullOrEmpty(id) && seen.Add(id))
                into.Add(id);
        }
    }
}
