# Open divergences from retail (EoR 11.6096)

Known or suspected differences from the retail client that are not settled: they need more study, a comparison in the running retail client, or work that belongs to another area. Nothing here is approved.

- When one is settled, remove its row. If the difference stays, it moves to [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md), or to [RETAIL-BUGS.md](RETAIL-BUGS.md) when retail's behaviour is a defect.
- Differences in the ported physics and networking code are in [ACE-ISSUES.md](ACE-ISSUES.md) as candidates, such as the longest physics step (40).
- A row says **Fix** when retail's behaviour is known and ours only has to follow, and **Study** when something has to be found out first.

| # | Area | Retail behaviour | Mag-ACClient behaviour | What is left |
|---|------|------------------|------------------------|--------------|
| 5 | **Position of the sky** | The code places sun, moons, stars and clouds at the corner of the viewer's landblock, so they would jump when crossing its border. | Centred on the camera. | **Study** in the running retail client first. |
| 44 | **Black areas outside walls after a portal** | Not compared. | The field of view warp after leaving portal space can show black outside the walls in close quarters. A black strip was seen in the apartment at 0x536102EA 159 -118.5. | **Check** again: the camera passed through walls until the login's portal space had ended, which is fixed and showed this black at logout. Retail's teleport exit at the same spot has none. |
| 45 | **Map view** | Brighter, with more detail on building roofs. | Darker, roofs plainer. | **Study** what draws the difference. |
| 47 | **Painted door of a distant house** | Seen about 90 m away, the panes of the painted door are darker. | The panes are brighter. | **Study**. |
| 53 | **Colour of the sky** | In the afternoon, less than 20 minutes before night, at 0x327E001A 73 25 231 facing north, violet-blue. | More turquoise at the same place and time. | **Study**: compare the sky's layers, perhaps the auroras, in both clients at several times of the day and on several days, as the sky changes with both and may match at some of them. |
