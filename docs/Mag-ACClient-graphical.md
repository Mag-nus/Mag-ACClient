# Graphical client plan

Plan for `Mag-ACClient`, the graphical client: a faithful replica of the retail client in C#, cross-platform, with no 3D engine, built on Silk.NET. Customizations that differ from retail (CustomDM and others) are added later as toggles, off by default.

Two looks are targets: the end-of-retail (EoR) client, and as an option the hardware-accelerated pre-Throne-of-Destiny look that CustomDM tries to replicate: like EoR, but with much lower texture resolutions and detail textures overlaid to add detail, and some other subtle differences. The CustomDM client is the reference for that option, which should get most of the way there; the rest is worked out when we are there, since the real older client is hard to boot (it is not compatible with ClassicACE). The software, palette-shifted land surface of the oldest client is a possible third option, not planned.

This work lives on the `graphical-client` branch of `Mag-nus/Mag-ACClient`. The `main` branch tracks the core libraries, cli, and tui clients; keep changes to `main`'s files small so merges stay cheap.

## Principles

- Retail defines behavior ([design principle](../README.md#design-principle)). Where a reference client and retail disagree, retail wins; the evidence is acclient-AI-RE, the IDA databases and retail captures.
- Share code with ACE wherever the client and the server do the same thing: dat codecs, enums, positions, and above all **physics and motion**. A client that runs the server's collision and transition code agrees with the server by construction.
- No Windows-only APIs and no 3D engine. Windowing, input, OpenGL and OpenAL come from Silk.NET. Keep the renderer behind an interface so a later backend (Vulkan, WebGPU) stays possible.
- The renderer never reads the network and the network never touches the GPU: `Mag-ACClient.Core` holds the state, the graphical project draws it.
- Toggles: every non-retail behavior sits behind one named option with retail as the default.
- Code style matches the ClassicACE server (same formatting and comment rules), so server and client code read alike.

## Rendering stack decision (2026-12-17)

Checked against NuGet and GitHub: Silk.NET 2.23.0 (2026-01-23) is stable but releases rarely (14 months between 2.22 and 2.23) and its 3.0 rewrite has no preview yet; OpenTK 4.9.4 is stable with 5.0 in pre-release; `ppy.SDL3-CS` is actively maintained by the osu! team; Veldrid is dormant; Vortice is Windows-only. Retail is a D3D7/9-era, mostly fixed-function renderer, so OpenGL 3.3 core is enough and SDL_GPU or WebGPU would add shader cross-compilation for no gain.

- Windowing, input, the GL context, audio and rendering sit behind our own small interfaces, so the library can change cheaply.
- Silk.NET 2.23: `OpenGL` and `OpenAL`. Windowing for milestone 0: Silk.NET windowing (GLFW).
- The spike also tries `ppy.SDL3-CS` as an alternative window and input backend and checks that `Silk.NET.OpenGL` runs on a context created by SDL3. SDL3 is preferred if it behaves better (IME, controllers, high DPI, Linux/Wayland).
- Not used: Veldrid, Vortice. SDL_GPU and WebGPU are revisited only if a concrete need appears.

## Milestone 0 results (2026-12-17)

Done on a GTX 750 Ti (OpenGL 3.3 core), headless screenshot mode; the free-fly window mode compiles but was not tried by hand.

- Landblock terrain draws from the dats: heights, the retail triangle split of each cell, and the retail surface selection (base type, up to three terrain overlays, road overlays, rotated alpha maps) blended in a shader. 9 landblocks load and draw in under 2 s including opening the dats; 169 blocks take about the same.
- Texture decoding to raw RGBA without System.Drawing covers DXT1/3/5 and the uncompressed and palette formats; JPEG textures are not decoded yet.
- `Silk.NET.OpenGL` runs on a context created by SDL3 (`ppy.SDL3-CS`): GL 3.3 core, clear and read-back verified. The window backend therefore stays swappable; Silk.NET's GLFW windowing is used for now. IME, controllers, high DPI and Linux/Wayland were not tested, so the choice between them is open.
- Findings: alpha-map textures are only in `client_highres.dat` (a surface texture lists one image per resolution, the high-res dat has priority); opening dats needs the code-page encoding provider; the CustomDM dats make `DatManager.Initialize` throw, so the client runs on the end-of-retail dats.
- Not verified against retail yet: the road extent and overlay choice are from the ported algorithm only; the retail comparison harness (milestone 1) will check them. The alpha-map variant hash uses 32-bit wraparound (as the retail integer code does), where ACE's C# port promotes to 64-bit.

## Project layout (proposed)

| Project | Contents | Depends on |
|---|---|---|
| `Mag-ACClient.Render` | Renderer interface, GL backend (Silk.NET.OpenGL), texture/mesh upload, camera, passes | ACE.DatLoader, ACE.Entity |
| `Mag-ACClient.Assets` | Dat to GPU-ready data: textures (raw pixels, no `System.Drawing`), GfxObj meshes, Setup, landblock terrain, EnvCell | ACE.DatLoader |
| `Mag-ACClient.Physics` | Shared with the server later; first a port of ACE's physics | ACE.Entity |
| `Mag-ACClient.UI` | Retail UI from dat layouts: toolkit, fonts, panels | Assets, Render |
| `Mag-ACClient.Audio` | Sound tables, music, OpenAL (Silk.NET.OpenAL) | ACE.DatLoader |
| `Mag-ACClient` | Window, input, main loop; wires Core to Render and UI | all of the above |

## Reference clients

Studied for behavior and structure, copied only where the licence allows (this project is AGPL-3.0; MIT code can be used with its notice, GPL-2.0-only code cannot be). See [REFERENCES.md](REFERENCES.md).

| Reference | Use |
|---|---|
| acclient-AI-RE, retail IDA databases | Truth for behavior |
| Dereth (Rust, MIT) | Most complete spec: physics, animation, terrain, UI, with a retail behavior registry and tests tied to evidence |
| OpenAC (Rust, MIT) | Second implementation to cross-check; its older C# version is on its `deprecated` branch |
| ACViewer (C#, MonoGame) | Dat-driven terrain, cells, models, animation: closest to a direct port |
| AC2D, bzr (C++, GPL-2.0) | Read for OpenGL structure; not copied |

## Milestones

Each milestone ends with something that runs and a retail comparison. Durations assume one person directing agents; they are guesses to revise after milestone 0.

0. **Spike (2–4 weeks).** Silk.NET window; decode textures to raw pixels; draw a landblock's terrain from `client_cell_1.dat` and `client_portal.dat`; free-fly camera. Exit test: screenshots match retail for the same position. Decide here whether the stack and workflow are fast enough.
1. **Comparison harness.** Capture retail screenshots at fixed positions (Decal plugin, from the retail client) and diff them against ours; physics traces compared against ACE. Everything later is measured by this.
2. **Static world.** Buildings, EnvCells (interiors), static objects, portals, sky, fog, lighting, day/night.
3. **Characters.** Setup, skeletons, animations, motion tables, ObjDesc clothing and palettes, interpolation between server updates.
4. **Movement.** Shared physics library, input, camera, movement sent to ACE; checked against ACE's physics.
5. **UI.** Toolkit, fonts, then chat, vitals, radar, inventory, paperdoll, spellbook, vendor, trade, and the rest, from retail layouts.
6. **Gameplay.** Spellcasting, missile combat, effects and particles, audio.
7. **Parity pass.** Walk the retail feature list; fix differences found by the harness.

Decision gate after milestone 4: continue to parity, or narrow the scope.

## Pre-existing items from the TODO this covers

- Rendering stack: Silk.NET, OpenGL 3.3 core first.
- Texture decoding to raw pixels, without `System.Drawing`. Offer upstream as a change to ACE.DatLoader where generic.
- Terrain and buildings, models and animations, UI.

## Working with upstream

- Remotes: `origin` is the fork, `upstream` is Mag-nus's repository. Merge `upstream/main` regularly.
- Generic fixes (decoding, protocol bugs, ACE issues in `ACE-ISSUES.md`) are sent upstream as small commits; graphical code stays in the new projects.

## Open questions

- Shared physics: ends up in the ClassicACE repository. While ClassicACE is under active development, the physics is developed here (`Mag-ACClient.Physics`, a port of ACE's) with no changes to ClassicACE; it moves over once stable.
- How the retail screenshot capture is automated (the Decal plugin in `Decal Plugins/ClassicACETester` is the likely route).
- Rendering fidelity target for milestone 0: the retail renderer's exact look versus a close approximation to refine later.
