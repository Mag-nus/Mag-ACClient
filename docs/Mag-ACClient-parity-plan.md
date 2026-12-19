# Mag-ACClient Retail Parity Plan (Post-Milestone Attack Plan)

With Milestones 0–7 complete (`graphical-client` branch, `d5c2ceb`), the graphical layers of `Mag-ACClient` form a working end-to-end vertical slice (~12.3k LOC across 41 files in `Mag-ACClient`, `.Assets`, `.Render`, `.Physics`, `.UI`, `.Audio`). This document defines the systematic plan to close the gap between that vertical slice and a faithful **End-of-Retail (EoR)** Asheron's Call client.

Code organization and broad cleanup are deliberately deferred to **Wave 6**, once look and behaviour are close to retail and module boundaries have stabilized.

---

## Core Architectural Decisions (2026-12-18)

1. **EoR-only focus during Waves 1–5:** Every wave targets strict parity with the stock **End-of-Retail (11.6096 / Jan 2017)** client on EoR DATs.
2. **CustomDM via Harmony Mod (deferred to post-Wave 6):** Rather than maintaining dozens of server-specific flags inside core, `Mag-ACClient` will introduce a lightweight `ModManager` + `IClientMod` + `Lib.Harmony` mod loader (mirroring ClassicACE's `ACE.Server.Mods`) once Wave 6 stabilizes the class and method layout, and extract CustomDM overrides into a separate `CustomDM.ClientMod`. Existing `ClientFeatureFlags` remain dormant during Waves 1–5 (no new CustomDM flags added).
3. **Permanent core options vs. deferred options:**
   - **Borderless Window** stays permanently in core as a standard windowing option.
   - **Pre-ToD visual option** is deferred as a future decision (doing it faithfully requires multi-DAT asset support similar to Dereth).
4. **Independent upstream ACEmulator EoR server:** Live testing runs against a standalone upstream `ACEmulator/ACE` server (UDP ports **9010/9011**, `ace_auth`/`ace_shard`/`ace_world`, EoR DATs) completely independent of the ClassicACE CustomDM (UDP 9000/9001) development server.

---

## Authority & Evidence Hierarchy

Every visual, behavioural, protocol, or physics question is settled against retail truth in this order:

1. **Static binary & RE truth:**
   - `acclient-AI-RE` (`2015-10 11.6096/acclient.c`, `symbol_transplant_11.6096.tsv`, `docs/`)
   - **IDA** against the retail EoR IDB
   - Mattekar's reverse-engineering notes (`mattekar-project/re/wire/` — 236 subsystem specs — and `re/offsets/`)
2. **Live retail ground truth (`ClassicACETester` Decal plugin — preferred over debuggers):**
   - Stock EoR borderless `acclient.exe` running against `ACE-EoR` (UDP 9010) with `ClassicACETester` capturing clean screenshots + camera/lighting/fog sidecars, live UI element dumps, and Mattekar-inspired **shadow-state recordings** (inbound/outbound messages + inputs + per-tick retail physics/motion/animation/state snapshots).
   - Retail pcaps (`ac-pcap`).
   - `x64dbg` is reserved strictly as a last resort (crashes/exceptions or offline single-stepping), never for live server sessions where pausing risks disconnects.
3. **Cross-reference clients (for auditing & oracle test ideas):**
   1. `Dereth` (`dereth/testkit/src/behaviours/` — 21 domains — and `DIVERGENCES.md`)
   2. `mattekar-project` (`re/wire/`, `re/offsets/`, `datpipe/`)
   3. `webac` (`verification/scorecard.json`, `MaterialFactory.ts`)
   4. `OpenAC`, `Thwargle-ACE`, `holtburger`, `ACViewer`

---

## Four Discovery Channels

1. **Top-down subsystem audits:** Compare each domain (Dereth's 21 behaviour domains + Mattekar's `re/wire/` specs + `parity-scorecard.json`) against our current implementation to surface missing features and silent divergences before writing code.
2. **Expanded visual A/B harness:** Automated EoR captures (`ClassicACETester` + `tools/compare_retail.py` + `tools/diff_terrain.py`) covering pregame screens, outdoor day/night/water/weather, indoor EnvCells & dungeons, characters/creatures, and full HUD + dock panels across multiple resolutions.
3. **Offline shadow-state replay:** Record retail scenarios via `ClassicACETester` (messages + inputs + per-tick retail physics/motion/animation/UI snapshots) and replay them deterministically in `Mag-ACClient` tests, reporting the exact frame and field of the first divergence.
4. **Structured live-play passes:**
   - **Solo "First Hour" playthrough** against `ACE-EoR` (login → create character → portal space → starter town → NPCs → loot/equip/containers → vendor → combat/magic → death/vitae → XP spend → relog).
   - **Two-client side-by-side play** (retail EoR client + `Mag-ACClient` logged into `ACE-EoR` together) to verify remote appearance, animations, interpolation, trade, fellowship, and tells.

---

## Repeatable Fix Loop

Every parity slice follows five steps:

1. **Reproduce & capture** (screenshot pair, shadow trace, or minimal repro).
2. **Verify retail truth** (Mattekar `re/wire` → Dereth → `acclient.c` / IDA → `ClassicACETester`).
3. **Implement the minimal faithful fix** (keeping renderer free of network dependencies and upstream files minimally touched).
4. **Lock in a regression test** (unit/oracle test, shadow-replay assertion, or headless visual test).
5. **Update `docs/parity-scorecard.json`** (`missing` → `partial` → `close` → `match`, or `deliberate-divergence`) with evidence.

---

## Phased Attack Order

### Wave 0 — Parity Infrastructure & Baseline
- Maintain `docs/parity-scorecard.json` (tiered screens, flows, and subsystems) and a Deliberate Divergences list.
- Stand up the independent upstream `ACE-EoR` server on UDP `9010/9011` (`ace_auth`/`ace_shard`/`ace_world`, `Dats\EoR`).
- Expand `ClassicACETester` with EoR visual capture scenarios, UI element hierarchy/rect dumping, and shadow-state recording (inbound/outbound messages + per-tick physics/motion/animation snapshots).
- Run Wave 1 baseline subsystem audits to seed the prioritized issue backlog.

### Wave 1 — Core World, Physics, Camera & Input (Felt Every Second)
- **Collision & physics:** Outdoor static building/object/scenery collision, EnvCell portal/stair/slope transitions, water/swimming transitions, server position rollback reconciliation (`ForcePosition` / `UpdatePosition`), client `MoveTo` / `TurnTo` (approach-to-use and approach-to-attack).
- **Camera & input:** Chase / first-person (in-head) / free-look / right-drag orbit camera modes, camera collision against terrain and walls/ceilings, zoom limits, cursor states, full keybinding and hold/modifier semantics.
- **3D rendering & streaming:** EnvCell PVS/portal visibility & seamless indoor/outdoor transitions, dynamic point lights (torches, spells, dungeons), water & shorelines, weather & sky parity (cloud scrolling, day-group/aurora quirks), smooth remote entity interpolation, accurate `ObjDesc` clothing/held items/scale, animation blending/stance transitions/hooks, portal-space tunnel rendering, and mesh-accurate 3D ray picking.

### Wave 2 — Pregame, Session Lifecycle & Tier-1 HUD
- **Pregame:** Connecting/patching splash, Character Select (world announcements, delete/restore timers, clean world teardown on logoff & reliable re-login), **Character Creation** (all steps, 3D preview, heritage/profession/attribute/skill/town rules), Portal Space overlay, Disconnected/Error dialogs.
- **Core HUD:** Pixel-verified Vitals, Radar (blips, terrain/compass rotation, zoom, indoor map), Chat (multi-window/tabs, channel colors, clickable links/tells, history, slash commands), Toolbar/Target (target vitals, stack slider, shortcuts 1–9), Panels Dock, Screen Notices, Tooltips, Confirmation Dialogs, window drag/resize/snap, and `UserPreferences.ini` persistence.

### Wave 3 — Core Gameplay Loops (Interaction, Inventory, Combat, Magic)
- **World interaction:** Double-click / Use / Give / Approach on NPCs, doors, portals, lifestones, ground items, chests, and corpses (ground container panel).
- **Inventory & Paperdoll:** Full drag-and-drop (ground, packs, paperdoll, shortcuts), stack split/merge, equip/unequip & busy-state rules, accurate item icons/overlays, burden/encumbrance.
- **Combat:** Combat mode switching (Peace/Melee/Missile/Magic), combat bar (attack height, power charge/release, auto-repeat, auto-target), targeting reticle & target cycling, hit/damage feedback, death/respawn/corpse/vitae.
- **Magic:** Spellbook filters & component counts, Spellbar tabs (I–VII) & casting (windup, fizzle, cooldown, gestures, particles, projectiles, audio), Enchantments/Buffs bar with timers, spell research & component restock.
- **Examine / Appraisal:** Complete retail examine formatting for all object types.

### Wave 4 — Secondary Panels, Social, World & Audio (Tier 2)
- **Character panel & Paperdoll 3D viewport:** Attributes, vitals, skills (trained/specialized/buffed, XP spending & training), titles, augmentations, stats, and live 3D character model rendering inside the Inventory Paperdoll `UIElement_Viewport`.
- **Commerce:** Vendor buy/sell baskets, filters, pricing; Secure Trade offers, lock/reset, trade notes.
- **Social, Map & Options:** Fellowship, Allegiance, Friends, Squelch, Chat rooms; World Map + waypoints + dungeon fog-of-war map; Journal & Contracts; all Options tabs (Graphics, Audio, Character, Chat, Keyboard configuration).
- **Audio parity:** Ambient terrain/storm/portal loops, UI sounds, spatial combat/spell/footstep audio, volume sliders & mute.
- **Tracked cross-wave polish items (deferred to their owning system passes):**
  - **Movement & local player animation:** Feed local player sidestep and jump motion commands into `attachedPlayerVisual` (`MotionController`).
  - **UI engine & Pregame (`gmDataPatchUI` / `UIElement_Meter`):** Drive Connect status text (`0x10000420`) from DAT states (`1` / `0x1000003B` / `0x1000003C`), load `StringTable 0x23000002` patch strings for `0x10000421`, animate 15-frame looping `MediaType.Animation` meter bars (`0x10000422` / `0x00000002`), and support `UIElement_Meter` slide (`0x68`), frame-list (`0x6D`), and animated interpolation (`0x6A`) modes.

### Wave 5 — Long-Tail Systems & Hardening (Tier 3)
- Salvage & tinkering, Housing & Slumlord, Barber (`gmBarberUI`), Books/Inscribing, Chess minigame, PK/PvP flows.
- Remote-network resilience (packet loss, jitter, reconnects) and long-session soak tests for memory/GPU leaks.

### Wave 6 — Code Organization, Cleanup, Mod System & Upstream Split
- Decompose large hub files (`HudController.cs`, `TerrainViewer.cs`, `ObjectLayer.cs`, `LiveSessionController.cs`, `ObjectBuilder.cs`, `UiElement.cs`) along clean, stabilized module boundaries.
- Full `coding-guidelines` style cleanup and CPU/allocation/GPU profiling pass.
- Introduce `ModManager` + `IClientMod` + `Lib.Harmony` and extract CustomDM overrides from `ClientFeatureFlags` into a standalone `CustomDM.ClientMod`.
- Move stabilized `Mag-ACClient.Physics` to ClassicACE and upstream generic fixes (`ACE.DatLoader`, `ACE.Networking`, `Mag-ACClient.Core`) to `Mag-nus/Mag-ACClient`.
