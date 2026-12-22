# Running a Lumora server

The Lumora server is its own build of the game that runs with no window, no headset and no sound card. It hosts the
worlds named in `config.json` around the clock, takes typed commands, and shows a live view of what it is doing.
It is the same release as the game, so it only hosts for players on that release: update it whenever the game updates.

## What you need

- The server build for your system: `server-windows` (start `lumora-server.cmd`) or `server-linux` (start
  `lumora-server.sh`). It comes from the server branch on Steam.
- A host key from your account page. Keys are for supporter accounts at the required tier. A key is shown once: copy it
  into a file next to `config.json` (for example `host.key`) and point `server.keyFile` at it, or put it in the
  `LUMORA_HOST_KEY` environment variable. Never put the key itself in `config.json`; the server refuses to start if it
  finds one there.
- A `config.json` next to the launcher, or anywhere `LUMORA_SERVER_CONFIG` points.

Without a valid key the server hosts nothing, not even on a local network: it says why and exits with code 3. If the
owner stops being allowed to host while the server runs (the support lapses, the account is sanctioned), it saves,
closes its worlds, leaves the session list and tries the key again every 5 minutes; the worlds come back once the owner
may host again. A key that is revoked or rotated ends the run with code 3. Players check a server's key with the account
service before they join, on every way in, including a local network and a typed address.

## config.json

`config.example.json` comes with the server: copy it to `config.json` and change what you need. As shipped it hosts
one fresh grid anyone signed in can join, with an inventory world, a published world and a group world written out but switched off.

Comments and trailing commas are allowed. `server-config.schema.json` describes every field; editors that read a
`$schema` line will check the file as you type. People are always named by account id (`U-...`), never by display name.

```jsonc
{
  "$schema": "./server-config.schema.json",
  "server": {
    "name": "My Hangout",
    "keyFile": "host.key",
    "tickRate": 60,
    "console": { "mode": "auto", "level": "info", "levels": { "net": "warn" } }
  },
  "features": { "scripts": true, "spawnItems": true },
  "roles": { "U-1234": "Admin" },
  "bans": ["U-dead"],
  "worlds": [
    {
      "world": "item:U-1234/F-root/I-5678",
      "name": "Hangout", "access": "Public", "maxUsers": 24,
      "autosaveMinutes": 15, "saveTo": "source",
      "restart": { "everyHours": 24, "onCrash": "restart" }
    },
    { "world": "preset:Grid", "access": "Friends", "saveTo": "local" }
  ]
}
```

Worlds are numbered from 1 in the order they appear; commands use that number. A world is one of:

- `preset:Grid`, `preset:Scratch` or `preset:Shaders`
- `published:<world id>`
- `item:<owner id>/<folder id>/<item id>`, a world in an inventory. The owner is the key owner's account (`U-...`) or a
  group (`G-...`); a group's world is read with the server's key, and the group's own rules decide whether the key's
  owner may open it and save over it
- `lumora-inventory:<owner>/item/<item id>`, the link the inventory's Share gives for a world. The server finds the
  folder itself; the same owner rules apply, and a folder's link is refused because a folder isn't a world
- `file:<path>`, a saved world file, relative to `config.json`

Server fields: `name`, `keyFile`, `tickRate` (updates a second, 10 to 240, physics follows it), `dataFolder`
(default `data` next to the config), `cacheFolder`, `logFolder`, `writeLogFiles` (off by default; a service manager
usually keeps the output already), `console`, `preferredRelay` (an official node id or `auto`), `webHosts` (the only web
hosts worlds may reach, like `*.example.com`), `steam` (off by default).

Features only ever take away from what a world's mode allows: `voice`, `scripts`, `webAccess`, `avatarChange`,
`spawnItems`. `fileImport` has no world switch yet.

Per world: `enabled`, `world`, `name`, `description`, `tags`, `access` (Public, Registered, Friends, FriendsOfFriends,
Group, GroupOpen, Private, LAN), `group` (the group id for Group or GroupOpen), `maxUsers` (the server itself never
counts), `hidden`, `mode` (Builder, Social, Event), `mature`, `defaultRole`, `roles`, `awayKickMinutes`,
`awayKickExempt`, `autosaveMinutes`, `saveOnStop`, `saveTo`, `restart` (`whenEmptyMinutes`, `everyHours`, `onCrash`:
restart, exit or keepClosed), `invite`, `port`.

Roles from the config (Admin, Builder, Moderator, User, Spectator) apply while the server hosts the world and are never
saved into it: a saved world keeps the roles it had. Host can't be given, and a world's mode decides which roles it
offers. Roles given with the `role` command are kept like roles given in the game.

Friends access admits the key's owner and the owner's friends, and keeps the owner's blocked people out; the server
reads those lists with its key when it signs in and every minute after. FriendsOfFriends takes friends only for now.

Group and GroupOpen host for the group in `group`, or, when the world comes from a group's inventory and `group` is left
out, for that world's own group. Group means only the group's members can join, whatever the group's own default says;
GroupOpen opens the group's session to anyone. Both show the group's tag in the session lists and keep the group's bans.
The key's owner has to be Builder or above in the group, the same rule as hosting for a group in the game. If the owner
isn't Builder or above, or the group's open rule keeps the world shut for the owner's role, the world doesn't start and
the console says why. Saving back over a group's world needs the SaveItems right there; without it the save fails and
says so, and nothing is moved into the owner's own inventory.

The config's `access` wins over what a saved world was saved with. A world saved while hosted for a group moves onto
the config's group, or off its group for any other access, and the console says so. A world saved 18+ stays 18+, and a
world keeps its own description unless the config gives one.

`saveTo`: `source` saves back over the inventory item or file the world came from; `local` saves to a file in the data
folder and opens that file on the next start; `none` never saves. A preset or a published world has no source to save
back to.

## The console

The console shows what the server itself does: worlds starting, stopping and saving, the key, people joining and
leaving, moderation and answers to commands, plus warnings and errors from anywhere. The engine's own chatter (start up
details, memory and frame reports) stays off it; `log level <category> info` shows a category's engine
lines too, `log level all info` shows everything. With `writeLogFiles` on, the log file gets every line.

On a terminal the console shows log lines above a pinned input line, with history (up and down) and Tab completion.
Without a terminal (a service manager, a panel, output redirected) it prints one line per event and still reads
commands a line at a time from its input. Once every world is up it prints a line starting with
`Lumora server ready`, which panels can wait for.

Commands act on the focused world unless `-w <number|name>` names another:

| Command | Does |
|---|---|
| `help [command]` | the list, or one command in detail |
| `status`, `worlds`, `version`, `key` | what is running, the build, the host key (never the key itself) |
| `world <n>` | focus a world |
| `top` | the live view; `1`-`9` pick a world, `c` `n` `u` show components, network or people, `q` goes back |
| `start <n or preset:Grid ...>` | start a closed config world, or a new one just for this run |
| `close <n> [--nosave]`, `restart <n or all>`, `save <n or all>` | save says saved, then synced once uploaded |
| `users [n]`, `kick`, `ban`, `tempban`, `unban`, `bans`, `silence`, `unsilence` | moderation, under the same rules as in the game |
| `role <user> <role>`, `roles` | give a role, list the roles a world offers |
| `access`, `maxusers`, `name`, `description`, `hide`, `show` | change a session while it runs; `access Group` and `access GroupOpen` need the world to have a group |
| `invite <U-id>`, `say <text>` | invite someone, a chat line from the server |
| `log level <category or all> <debug, info, warn, error or reset>`, `log filter [text]` | what reaches the console |
| `reload` | read `config.json` again; live settings apply at once, others on that world's next restart |
| `stop [--nosave]` | save what saves, leave the session list, close and exit |

Ctrl+C asks for the same clean stop as `stop`; pressing it again within three seconds stops at once without saving.
On Linux SIGTERM, SIGHUP and SIGQUIT do the same. On Windows Ctrl+C and Ctrl+Break do, typed in the server's console
or sent to it by whatever runs it; closing the window gives it only a few seconds.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | a clean stop |
| 1 | an unexpected failure, or a forced stop |
| 2 | config.json has a problem, every one is printed with its place in the file |
| 3 | no host key, or the key was refused |
| 4 | a world crashed and its `onCrash` is `exit` |
| 5 | every world is closed and none will restart |

## Linux service

`lumora-server.service` is an example unit: the server tells systemd when it is ready, pings the watchdog from its
frame, and stops cleanly on SIGTERM. Exit codes 2 and 3 are not restarted, because they need a person.

## Where things go

The launcher keeps everything the engine writes (its own log, shader caches and settings) in `server-data` next to it,
or in `LUMORA_SERVER_HOME`. The server's own data (settings, bans, local saves, its log files) goes in `dataFolder`.
Nothing is written into the home folder of whoever runs it.
