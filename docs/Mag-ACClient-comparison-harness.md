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

The harness works end to end, on both dat sets. `scenarios/terrain-compare.txt` of the ClassicACE Tester plugin teleports the character to five spots of landblock 0xA9B4 with the sky frozen at noon and takes a screenshot at each; with every screenshot the plugin writes `<name>.camera.json` (`CameraReader.cs`). `tools/compare_retail.py` renders our terrain from that pose and writes retail-over-ours images. A run takes about 2 minutes, the server and client included.

- **EoR (the goal).** The stock EoR `acclient.exe` on the EoR dats, against the server in EoR mode: our terrain matches the retail EoR client by eye in all five views (horizon, hills, shore line, road, the muted EoR textures). Setup is in the ac-live-test skill (`retail-client-plugin.md`, "Running the retail client on the EoR dats").
- **CustomDM.** The CustomDM client on the CustomDM dats gave the same layout with the 2005-style textures; also a match by eye. This is the reference for the second target, the hardware-accelerated pre-ToD look (lower texture resolution plus detail textures); we do not compare against a real pre-ToD client, which would not log in to ClassicACE. Our viewer does not draw the terrain detail textures yet (TerrainTex.DetailTexGID and DetailTexTiling).
- The camera offsets were confirmed in the IDA database (same build as Mattekar's notes: the function prologues at `set_viewer` 0x452C80 and `update_viewer` 0x453D80 match) and live: the cell, origin and quaternion read from `SmartBox.viewer` match where the character stood.
- The vertical field of view is `gameFov / (aspect - 0.1)`: `gameFov` reads 2.7925 (160 degrees in radians); at 2560x1080 that is 70.47 degrees, at the EoR window's 2560x1071 it is 69.86. Rendering with it lands our horizon, silhouettes, shore line and road where the retail picture has them.
- The retail picture is not terrain only (buildings, the character, the sky, the interface), so the check is by eye; a masked numeric diff is still to do.
- The terrain textures are filtered by the GPU in ours, and merged in software by the client; close to the camera both are equally blurred.

## Software merge and CustomDM results (2026-12-17)

The ground is now built the way the retail client builds it: every distinct cell surface (the terrain types and roads of its four corners) is composited on the CPU into one texture (`TerrainBuilder.GetTextures`): the base texture tiled by integer stride, then each overlay through its alpha map at its rotation with the integer blend (alpha 0 shows the overlay, `a > 128` adds 1, `>> 8`). The size is the region's `BaseTexSize` shifted down by the landscape texture detail setting (`--tex-detail 0..3`: Full, 1/2, 1/4, 1/16; at least 8 texels), 1024 for EoR and 128 for the CustomDM dats at Full. The shader then samples one texel per pixel, lights and fogs it, and optionally adds the detail texture; `--filter bilinear|trilinear` picks the mip filtering.

- At Full on EoR the merged textures give the same picture as the earlier shader blend (the textures repeat exactly, the blend arithmetic is the same to a rounding), so the numbers did not move; neither did bilinear against trilinear, nor 1/2 against Full, at the half-size pictures the diff compares. The metric cannot see texture grain at that scale; it would take full-size crops of the ground.
- The cost is memory, not computation (measured with `--verbose on`, Release build, EoR dats at 1024 px): the 9 landblocks around the camera have 137 distinct surfaces (548 MB at 4 bytes a texel), 49 landblocks 248 (992 MB), 121 landblocks 303 (1.2 GB); merging them takes 2 to 3 seconds in all (about 10 ms a surface), the rest is uploading and mip-mapping that much texture. The retail client creates the same 32-bit uncompressed texture per surface (`ImgTex::LoadCSI`, `PFID_X8R8G8B8`) but only the 3x3 landblocks around the viewer have the full 8x8 cells and full size; farther blocks use fewer cells and a texture a quarter of the size on a side (`pal_lod` 4, 1/16 of the memory), the EoR default setting (Medium) halves the size again, and a texture is created and uploaded when it is first drawn (`ImgTex::GetD3DTexture`, with its last use recorded). Ours merges and uploads everything up front at full size; it needs the same level of detail (for the geometry too), lazy upload and a cache before the interactive viewer draws more than a few landblocks.
- **CustomDM client and dats, day group 7 (read from the client), time of day 0.5, with the landscape detail texture on:** median difference 1 of 255 per channel after blurring, 3 to 6 raw, 74 to 94 % of pixels within 24, in all five views. Without the detail texture the blurred difference is 3 to 9 per channel (blue is the worst), so the detail blend, its tiling (8) and its distance fade match the client.

| Set | Ours | Median, blurred | Median, raw | Within 24 (blurred) |
|---|---|---|---|---|
| EoR | day group 19, 0.5 | 1 to 3 | 8 to 14 | 74 to 95 % |
| CustomDM | day group 7, 0.5, no detail | 3 to 9 | 5 to 8 | 77 to 94 % |
| CustomDM | day group 7, 0.5, detail on | 1 | 3 to 6 | 74 to 94 % |

## Landscape detail textures (2026-12-17)

What the retail client does (IDA, acclient_CustomDM.exe, same code as EoR):

- `LScape::SetDetailTexturing` (0x5075A0) takes the detail texture and its tiling for the landscape from the **first** terrain description of the region (`TexMerge.TerrainDesc[0].TerrainTex.DetailTexGID` and `DetailTexTiling`); entries 1, 2 and 3 are the building, environment and object details.
- `RenderDeviceD3D::DrawBlock` (0x5A28D0) attaches it only to full-detail landblocks (8x8 cells); `D3DPolyRender::DrawPolyInternal` (0x59E8D0) then draws each ground polygon a second time (or in the second texture stage when the device can) with the detail texture, alpha blended (source alpha, inverse source alpha). Its UVs are the cell's UVs times the tiling, and each vertex's alpha fades with the distance from the camera: opaque up to 10 m, linear to 0 at 50 m (`ACRender::get_alpha_for_z`, 0x6B7170, scale 1 / 40).
- In stock EoR the option is never on for the landscape (the flag passed is always 0); the CustomDM exe turns it on through the Landscape Detail Textures preference (`LandscapeDetailTextures` in `UserPreferences.ini`). EoR: detail 256x256 A8R8G8B8, tiling 4, terrain textures tiled 2 on a 1024 base. CustomDM: detail 256x256 A4R4G4B4, tiling 8, terrain textures tiled 1 on a 128 base (the lower resolution of the pre-ToD look).

Ours: `--detail on` (and `compare_retail.py --detail`) blends the detail over the ground in the shader with the same fade. Against the CustomDM client's picture the near ground gains the same kind of fine grain; the exact brightness is not matched yet (the blend and the texture-stage operations have not been traced to the last detail).

## Lighting and fog (2026-12-17)

The retail client lights the ground per vertex and fogs it per vertex; the formulas are in Dereth's notes (`world-render/src/sky.rs`, `terrain/src/land/lighting.rs`) and are ported in `SkyState` and the terrain shader:

- The sky's day group gives a list of times of day; the two around the present time are blended. The sun is a vector whose length is its brightness; each ground vertex is `min(1, sunColor * max(0, n . sun) + ambientColor * ambientLevel)`, and the vertex normal is the normalized sum of the plane normals of the polygons around it in the same landblock (so a vertex on a landblock border is lit from one side only).
- Fog is linear between the day group's min and max world fog distance, over the distance to the eye, with the day group's fog colour (when both bracketing times have fog).
- The day group is read by the plugin (`dayGroup` in the camera file; the EoR run read 19, and the offline sweep over all 20 groups had picked 18 or 19, which have the same lighting). The time of day the plugin reads from the client (`timeOfDay`) is not the one the scene was lit with after a `sky time` jump (it read 0.80 while the sweep over the time of day picked 0.50 sharply, the value the scenario set), so the comparison takes `--sky-time` (default 0.5) and the recorded group: `compare_retail.py --sky`.

## Numeric diff (2026-12-17)

`tools/diff_terrain.py` compares the pictures over the pixels that are terrain in ours (not sky), outside the retail interface and the character (fixed rectangles for the default layout). Buildings and other objects are not masked, so the medians are the figures to read. Median absolute difference per colour channel (0 to 255), blurred = after a Gaussian blur that drops the texture grain and keeps colour and blend shapes:

| Set | Ours | Median, raw | Median, blurred | Within 24 of 255 (blurred) |
|---|---|---|---|---|
| CustomDM client and dats | fixed sun, no fog | 6 to 13 | 3 to 11 | 60 to 87 % |
| EoR client and dats | fixed sun, no fog | 11 to 19 | 5 to 14 | 53 to 86 % |
| EoR client and dats | day group 19, time 0.5, retail lighting and fog | 8 to 14 | 1 to 3 | 74 to 95 % |

With the retail lighting and fog the low-frequency difference on EoR falls to 1 to 3 of 255: the colour, shading and distance haze match. What is left is texture grain (the client merges the cell textures in software at its own size, ours samples them directly), the objects and the sky. The difference images show the ground and the far hills as dark; only the buildings, the character and the horizon line stand out.
## Landscape detail textures (2026-12-17)

What the retail client does (IDA, acclient_CustomDM.exe, same code as EoR):

- `LScape::SetDetailTexturing` (0x5075A0) takes the detail texture and its tiling for the landscape from the **first** terrain description of the region (`TexMerge.TerrainDesc[0].TerrainTex.DetailTexGID` and `DetailTexTiling`); entries 1, 2 and 3 are the building, environment and object details.
- `RenderDeviceD3D::DrawBlock` (0x5A28D0) attaches it only to full-detail landblocks (8x8 cells); `D3DPolyRender::DrawPolyInternal` (0x59E8D0) then draws each ground polygon a second time (or in the second texture stage when the device can) with the detail texture, alpha blended (source alpha, inverse source alpha). Its UVs are the cell's UVs times the tiling, and each vertex's alpha fades with the distance from the camera: opaque up to 10 m, linear to 0 at 50 m (`ACRender::get_alpha_for_z`, 0x6B7170, scale 1 / 40).
- In stock EoR the option is never on for the landscape (the flag passed is always 0); the CustomDM exe turns it on through the Landscape Detail Textures preference (`LandscapeDetailTextures` in `UserPreferences.ini`). EoR: detail 256x256 A8R8G8B8, tiling 4, terrain textures tiled 2 on a 1024 base. CustomDM: detail 256x256 A4R4G4B4, tiling 8, terrain textures tiled 1 on a 128 base (the lower resolution of the pre-ToD look).

Ours: `--detail on` (and `compare_retail.py --detail`) blends the detail over the ground in the shader with the same fade. Against the CustomDM client's picture the near ground gains the same kind of fine grain; the exact brightness is not matched yet (the blend and the texture-stage operations have not been traced to the last detail).

## Numeric diff (2026-12-17)

`tools/diff_terrain.py` compares the pictures over the pixels that are terrain in ours (not sky), outside the retail interface and the character (fixed rectangles for the default layout). Buildings and other objects are not masked, so the medians are the figures to read. Median absolute difference per colour channel (0 to 255), ours without detail textures:

| Set | Views | Median difference, raw | Within 24 of 255 |
|---|---|---|---|
| CustomDM client and dats | 5 | 6 to 13 | 64 to 85 % |
| EoR client and dats | 5 | 11 to 19 | 47 to 70 % (53 to 86 % blurred) |

The difference images show the ground as dark (close), and the remaining differences in two places: the buildings and other objects, and the distant hills, where the retail picture has distance fog or haze and a sky-coloured tint that ours does not draw yet. The EoR figures are higher partly because its lighting (sun, ambient, warmer tint) is not ported: ours uses a fixed sun. Fog, lighting and the sky are the next terrain-side items.

## How the CustomDM client's terrain differs from EoR

The list of what the CustomDM client changes is `ACE.ClientPatcher/ClientPatches.md` in the ClassicACE repository (the patches are in `Patches/Data/*.json`; the terrain ones are `09-detail-textures.json`, section "Texture detail options"). Together with the dats (the CustomDM ground dat has `BaseTexSize` 128 and terrain tiling 1, EoR 1024 and 2), these are the terrain differences to reproduce as the second look, each as an option:

- **The merge size and the detail menu.** The retail client merges each cell's textures in software into a buffer of `BaseTexSize >> shift / size` texels (the landscape and environment texture detail setting, `LandTextureScale`); the CustomDM client's menu is Full, 1/2, 1/4, 1/8 (shifts 0 to 4, table 0,1,2,4; the "1/8" entry is really 1/16, 8 px of the 128 px merge, as in the 2005 client), where stock EoR has five levels and a restart notice.
- **The 2005 tile sampling** (`ImgTex::TileCSI`): when the merge buffer is smaller than tiling times the texture width it samples every n-th texel (nearest, no filtering), when larger it repeats the texture; stock EoR clips the ground at lower detail instead.
- **The overlay terrain image** (`ImgTex::MergeTexture`) is sampled across the whole texture at lower detail (stock crops it to its top-left corner).
- **Landscape detail textures** have their own checkbox, on by default (stock EoR never turns them on for the landscape); the detail texture and its tiling differ in the dats (see above).
- The environment setting also coarsens detail textures in stock EoR (`RenderTexture::DropUnwantedLevels`, 0x44C550, drops 1 to 4 top mip levels).

What this means for us: the "texture grain" difference left in the numeric diff is this software merge. The next step on the terrain is to build the merged cell textures the way the client does (per surface: tile the base texture with the above sampling, merge each overlay through its alpha map with the integer blend; Dereth's `core/terrain/src/land/merge.rs` has the algorithm, with its notes on what is still unverified), then let the GPU filter them, with the detail level, the merge size and the sampling rule as options for EoR and for the CustomDM look.
## Next

1. Mask the objects too (hide the ones the client can hide, or take a second retail picture without them), and match the texture grain (the software merge size).
2. More positions: landblock borders, steep slopes, water, roads in different directions, the same spots at other times of day.
3. Sky, lighting, fog and objects (milestone 2) have the same harness: the pose and the screenshots carry over.
### Landblock level of detail

The viewer draws landblocks in the retail rings (full detail within one block of the camera, then 4, 2 and 1 cells a side, with stitched edges and 1/4-size merged textures) unless run with `--lod off`. At radius 5 this takes the merged textures from 303 surfaces and 1212 MB to 137 full plus 154 coarse surfaces and 586 MB, and the merge and upload from 5.9 s and 7.1 s to 2.7 s and 2.9 s. The EoR comparison medians are unchanged (blurred 1-3, raw 8-14).


### Lazy texture creation

Surfaces are merged and uploaded when a block in the view first needs them (`SurfaceCache`: a fixed pool of array layers, least recently used evicted, `TextureBudgetMb` 512 a size, a slot map texture turns the vertex surface index into a layer; interactive runs merge 4 surfaces a frame, a screenshot all at once) and blocks outside the view are not drawn. Radius 5, 1024 px, camera in the middle of a block: first frame 40 of 121 blocks drawn, 104 to 127 full and 58 to 87 coarse surfaces merged (430 to 529 MB resident, 3.3 to 4.3 s with the mip levels built for every upload), against 586 MB and 5.5 s merging everything. The EoR comparison medians are unchanged.

### Exact capture conditions (EoR)

The stock EoR exe patched with the ClassicACE client patcher entries `code-space` and `borderless` runs as a borderless desktop-sized window, so the screenshot has no frame and the 3D view is the whole 2560x1080 picture (a framed window had an 11 px inset at the top of the client area and its lower rows were off screen). The plugin's camera file records the lighting (ambient, sun, minimum ambient, Always Daylight flag) and the fog the client drew with, read from `LScape` globals and the render device; `compare_retail.py --measured-light --inset-top 0` renders with exactly those. The retail fog uses the real time of day even when Always Daylight pins the lighting to time 0.5, so the test character has Always Daylight off. Result at full scale (2560x1080), six views: blurred median 0 to 1 of 255, raw median 4 to 10, 77 to 92% of the terrain pixels within 24 on the raw pictures, 86 to 98% blurred.

### Settings matched and the interface hidden

The retail client's graphics settings are read from `D:\Documents\Asheron's Call\UserPreferences.ini` (here LandscapeDetailTextures=True, LandscapeTextureDetail=High, TextureFiltering=Bilinear, LandscapeDrawDistance=Medium = 4 blocks, as Dereth's `Landscape::of` maps it) and the compare tool is run with the same: `--detail --filter bilinear --tex-detail 0 --radius 4`. The plugin scenario step `ui hide` hides the client's whole interface (`UIElement::SetVisible` on the UI manager's root element) and the plugin's own window; `ui show` or the end of the run restores them (a row of shortcut icons stays). With the borderless client, measured lighting and fog, matched settings and the interface hidden, the six views give a raw median difference of 1 to 5 of 255 and 94 to 99% of the terrain pixels within 24 (blurred median 1, blue up to 5), the rest being buildings and the character.

### Static objects, scenery and the sky (milestone 2, in progress)

The viewer draws the landblocks' placed objects and buildings and the generated scenery (`--objects on|off`); against the EoR captures the six views stay at 98 to 100% of the pixels within 24 with them drawn. The sky objects (on by default when a day group is known, `--sky-objects off` to hide them; `--weather on` adds the day group's weather layers, which the client only creates with its weather effects option on) come from the day group's `SkyObjects` and the time-of-day replacements, as `SkyDesc::GetSky` and `GameSky::UseTime` do, drawn around the camera without depth. Their materials follow the Direct3D fixed-function model (`emissive + ambient + diffuse * sun`, with `SkyObjectReplace` overriding the surface's luminosity and diffuse) and `D3DPolyRender::SetSurface` (`0x59d520`) for alpha test and blend state: when `Translucent` is combined with `Base1ClipMap` (as on the cloud layer `08000023`), alpha testing is turned off and blending resets to `SrcAlpha / OneMinusSrcAlpha`, giving soft clouds; pure `Base1ClipMap` uses the retail `200/255` threshold; opaque `Alpha` textures (the star layer) are black-keyed. Against both the EoR night capture (day group 16) and the daytime capture (day group 19, time 0.5), the sky dome and soft clouds match retail's colours; remaining sky differences are cloud UV scrolling (`TexVelocity`) and the green aurora tint in night day group 16. Characters, EnvCells (building interiors), and server-spawned objects are not drawn yet.
