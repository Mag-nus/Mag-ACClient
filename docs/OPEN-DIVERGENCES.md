# Open divergences from retail (EoR 11.6096)

Known or suspected differences from the retail client that are not settled: they need more study, a comparison in the running retail client, or work that belongs to another area. Nothing here is approved.

- When one is settled, remove its row. If the difference stays, it moves to [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md), or to [RETAIL-BUGS.md](RETAIL-BUGS.md) when retail's behaviour is a defect.
- Differences in the ported physics and networking code are in [ACE-ISSUES.md](ACE-ISSUES.md) as candidates, such as the longest physics step (40).
- A row says **Fix** when retail's behaviour is known and ours only has to follow, and **Study** when something has to be found out first.

| # | Area | Retail behaviour | Mag-ACClient behaviour | What is left |
|---|------|------------------|------------------------|--------------|
| 5 | **Position of the sky** | The code places sun, moons, stars and clouds at the corner of the viewer's landblock, so they would jump when crossing its border. | Centred on the camera. | **Study** in the running retail client first. |
| 40 | **Order of translucent surfaces** | Two lists, clip-mapped before translucent, filled by landblock, then cell (both far to near), then the parts of the cell far to near. An object in several cells is drawn with the first of them. The lists are drawn before each building, at the end of a cell once either holds 2250, and at the end (`RenderDeviceD3D::DrawBlock`, `DrawBuilding`, `D3DPolyRender::FlushAlphaList`). | The same two lists, for everything outdoors and for each interior, by the distance of each part alone. | **Fix**. |
| 44 | **Black areas outside walls after a portal** | Not compared. | The field of view warp after leaving portal space can show black outside the walls in close quarters. A black strip was seen in the apartment at 0x536102EA 159 -118.5. | **Check** again: the camera passed through walls until the login's portal space had ended, which is fixed and showed this black at logout. Retail's teleport exit at the same spot has none. |
| 45 | **Map view** | Brighter, with more detail on building roofs. | Darker, roofs plainer. | **Study** what draws the difference. |
| 47 | **Painted door of a distant house** | Seen about 90 m away, the panes of the painted door are darker. | The panes are brighter. | **Study**. |
| 53 | **Colour of the sky** | In the afternoon, less than 20 minutes before night, at 0x327E001A 73 25 231 facing north, violet-blue. | More turquoise at the same place and time. | **Study**: compare the sky's layers, perhaps the auroras, in both clients at several times of the day and on several days, as the sky changes with both and may match at some of them. |
| 56 | **Depth test of surfaces in one plane** | Meshes are drawn with `D3DCMP_LESS` (read at 0x821E2C in the running client), so of two surfaces at the same depth the first drawn stays. | Surfaces drawn at once use `LEQUAL`, so the last drawn stays. Only the deferred lists use `LESS`. | **Fix**, with 40: which of two objects is drawn first decides the result. Within one model it does not matter: a scan of the custom dats found one model in 10969 with such surfaces (`0x01000598`, 0.03 m²) and no cell shape. |
