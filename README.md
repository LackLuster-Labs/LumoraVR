# LumoraVR

Social VR built on Godot and C#. Build avatars, worlds and gadgets together, or join a session to hang out.

## Source

- `LumoraCore` contains the world, components, networking, assets and UI. It has no Godot dependency.
- `LumoraGodot` is the application; `LumoraHooks` connects engine components to Godot.
- The other `Lumora*` projects contain audio, maths, scripting, simulation and supporting services. Fluids have separate data and Godot projects.
- `ThirdParty` holds dependencies and engine patches. `Locale` holds translations.

## Guides

- [Build and platform setup](docs/building.md)
- [Writing a Loom node](docs/writing-nodes.md)
- [How Loom runs on WebAssembly](docs/wasm.md)
- [Writing a component](docs/writing-components.md)
- [Translations](docs/translations.md)

Report problems through issues. Contributions use the [pull request template](docs/pull_request_template.md) and [CLA](.github/CLA.md). The project's AI policy is in [AI.md](AI.md).

## Licence

LumoraVR is source-available under the [LumoraVR Source Available License v3.0](./LICENSE.md).

**Non-commercial use is free.** Build, fork, host community servers, experiment, share, as long as no money changes hands.

**Commercial use requires a paid licence.** Contact **legal@lumoravr.com**.

**What you can do for free:**
- View, study, run, and modify the source code for non-commercial purposes.
- Host community or public servers, provided access is free and no revenue is generated.
- Share or distribute non-commercial builds and modifications, clearly labelled as unofficial.
- Fork for personal non-commercial experimentation or to submit pull requests.
- Use the source code for non-commercial AI/ML research.

**What requires a commercial licence:**
- Running a paid or monetised service.
- Distributing as part of a commercial product or selling access.
- Publishing on commercial storefronts (Steam, Meta Store, App Store, Google Play, etc.).
- Building a commercial social VR or shared-presence product with this code.
- Training AI/ML models for commercial purposes.

**Forks and modifications must:**
- Use a different name: you may not call your fork "LumoraVR" or anything confusingly similar.
- Include attribution, e.g. "Based on LumoraVR" in your readme or about screen.
- Not use the LumoraVR name, logo, or branding to promote or represent your project.

**Contributions:** By submitting a pull request you grant LUMORAVR LTD a perpetual, royalty-free licence to use your contribution for any purpose, including commercially. You retain ownership subject to this licence. See [CLA](.github/CLA.md).

See [LICENSE.md](./LICENSE.md) for full terms.
