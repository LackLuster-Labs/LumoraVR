# AI disclosure

We Have used AI tools during development, mainly Claude Code and previously GitHub Copilot in the past. This includes documentation, code comments, debugging, tests, workflow scripts and coding ideas.
Mostly was used for test workflows.

Some changes use AI feedback on code a contributor wrote. Others include AI-written code. Maintainers and contributors still make the design decisions and are responsible for reviewing, testing and maintaining what they submit. This is the project-wide disclosure; individual files and commits aren't labelled.

## Testing

AI helps write and run test harnesses for the audio engine, Loom nodes and multiplayer behaviour. These run engine code without a game window and check specific inputs and results.

They don't replace testing in the game. Audio needs listening tests, VR needs headset testing, and shared behaviour needs more than one client. A passing test only covers the case it checks.

## What ships

LumoraVR has no generative AI features and none are planned. The client and server don't call generative AI services or send player voice, movement or text to them for processing or training.

RNNoise removes microphone background noise locally. It sends nothing to an AI service. Loom scripts can make web requests only to sites approved by the person on the sending machine.

We don't use AI generators for the project's art, images, audio, video or 3D assets, and don't accept generated assets in contributions.

## Contributions

AI-assisted contributions are welcome. You're responsible for the whole change, including any code an AI tool wrote. You need to understand it, explain it in review and fix bugs it introduces. Stay within what you could write and maintain yourself.

Before opening a PR:

- Read every change. Check for invented APIs, incomplete work and leftover chat text.
- Build with `dotnet build LumoraGodot/Lumora.sln` and format with `dotnet format LumoraGodot/Lumora.sln`.
- Try the change in its intended desktop or VR mode. Test shared world behaviour with a host and another client.
- Check permissions, thread ownership and project boundaries. LumoraCore and the libraries below it must stay independent of Godot.
- Check real behaviour in tests. Don't change an expected result just to make a failing test pass.
- Read and sign the [CLA](.github/CLA.md).

Keep PRs focused on one problem. Avoid unrelated renames or formatting. Comments should explain non-obvious constraints; docs should be short enough to maintain.

Bug reports need real observations, reproduction steps and logs. Don't invent or reconstruct evidence. Only submit code you have the right to use, and don't paste credentials, private data or other people's information into AI tools.

A short note in the PR is appreciated when AI wrote a substantial part of it. Disclosure per PR is optional and won't count against you. Maintainers may ask you to explain or simplify a change; code that can't be explained won't be merged.
