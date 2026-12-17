# Retail comparison harness (milestone 1)

Every later milestone is measured against the retail client, so this comes first. The first target is terrain: our picture of a landblock against the retail picture from the same camera.

## Approach

1. **Retail camera pose.** The retail client keeps its camera in `SmartBox.viewer`, a `Position` (72 bytes: vtable, `objcell_id` at +4, `Frame` at +8 with the quaternion w x y z, the rotation matrix, then the origin at +60). The 2013/2015 `acclient.exe` has a fixed load address, and the `SmartBox` global is at RVA `0x43DA58`; the field offsets (`viewer` +0x08, `viewer_cell` +0x50, `viewer_sought_position` +0x58, `camera_manager` +0xA0, `m_fGameFOV` +0xC0) come from Mattekar's reverse-engineering notes (`re/offsets/camera.md`, `client-functions.md`) and must be confirmed in our IDA database and live before they are trusted. The vertical field of view and the aspect follow from the projection (`fovY = 2 atan(1 / proj._22)`, `aspect = proj._22 / proj._11`).
2. **Retail screenshot.** The ClassicACE Tester Decal plugin already logs the retail client in, teleports the character (`/teleloc`), waits for a landblock and saves a screenshot from inside the game process (`screenshot <name>`, the `dat-tour` scenario). A new scenario step would write the camera pose and the window size next to each screenshot as a small JSON file.
3. **Our picture.** `Mag-ACClient --cell <viewer cell> --origin x,y,z --quat w,x,y,z --fov <deg> --size WxH --screenshot out.png` renders the terrain from that pose headless (done).
4. **Diff.** A tool compares the two PNGs over the pixels that are only terrain: it masks the user interface, the sky and any object, and reports the mean error and the share of pixels past a threshold, with a side-by-side and a difference image.

## What will differ, and how it is handled

- **Time of day, sun and weather.** Retail lights the terrain from the sky state; ours has a fixed sun. The test server's time and weather are set before capture (the plugin has `SkyControl`); until the lighting is ported, the comparison looks at texture selection and blend shape (edges, roads, shorelines), not brightness.
- **Objects, water animation, user interface.** Masked, or hidden if the client allows it.
- **Texture filtering.** Retail merges each cell's textures in software at a texture size set by the client's detail option, then the driver filters; ours blends in a shader. Small differences at cell edges are expected; whole-cell differences are bugs.

## Results (2026-12-17)

The harness works end to end, **against the CustomDM client and dats, not the end-of-retail (EoR) client**: it shows that our terrain code reproduces what that client draws from those dats, and says nothing yet about EoR parity. `scenarios/terrain-compare.txt` of the ClassicACE Tester plugin teleports the character to five spots of landblock 0xA9B4 with the sky frozen at noon and takes a screenshot at each; with every screenshot the plugin now writes `<name>.camera.json` (`CameraReader.cs`). `tools/compare_retail.py` renders our terrain from that pose and writes retail-over-ours images. A run takes about 2 minutes, the server and client included.

- The camera offsets were confirmed in the IDA database (same build as Mattekar's notes: the function prologues at `set_viewer` 0x452C80 and `update_viewer` 0x453D80 match) and live: the cell, origin and quaternion read from `SmartBox.viewer` match where the character stood.
- The vertical field of view is `gameFov / (aspect - 0.1)`: `gameFov` reads 2.7925 (160 degrees in radians) and the window is 2560x1080, which gives 70.47 degrees. Rendering with it makes our horizon, hill silhouettes, shore line, road and cobbles land where the retail picture has them, in all five views.
- The retail picture is not terrain only (buildings, the character, the sky, the interface), so the first check is by eye; a masked numeric diff is still to do.
- The client runs the CustomDM dats from the game folder, so the comparison uses those (`--dats "D:\Games\Asheron's Call"`); the textures are the 2005-style ones. The terrain pipeline is the same code for the end-of-retail dats, but EoR parity, which is the goal, is not shown: it needs the same client (`acclient_CustomDM.exe` is the same size as the EoR `acclient.exe`, so it is a patched copy) started on the EoR dats (`ACEmulator\Dats\EoR`), from a separate copy of the game folder so that the user's own dats stay untouched, with the plugin working there.
- The terrain textures are filtered by the GPU in ours, and merged in software by the client; close to the camera both are equally blurred.

## Next

1. A numeric diff over terrain-only pixels (mask the interface from the screenshot's layout, the sky above the horizon and, for now, the objects by colour or by hiding the ones the client can hide).
2. More positions: landblock borders, steep slopes, water, roads in different directions, the same spots at other times of day.
3. Sky, lighting and objects (milestone 2) have the same harness: the pose and the screenshots carry over.