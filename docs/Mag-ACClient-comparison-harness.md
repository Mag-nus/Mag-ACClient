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

## Steps

1. Done: pose input and window size on the viewer.
2. Confirm the camera offsets in IDA and in a live client (read-only).
3. Plugin: a `camerapose` step (new file, no change to the shared scenario runner beyond registering the step).
4. Diff tool, with a mask for the interface.
5. Capture a first set of positions (open ground, a road, a shore, a slope, a landblock border) and fix what the diff shows.

## Needs the user's say

- Starting the ClassicACE test server and the retail client touches the shared server claim and the plugin repository; the plugin repository currently has another session's uncommitted edits (`PluginCore.cs`, `ScenarioRunner.cs`, `ScenarioRunner.Live.cs`, `mainView.xml`), so a new step goes into new files and the runner's step registration is added only after that work is committed or the user agrees.
