# Open divergences from retail (EoR 11.6096)

Known or suspected differences from the retail client that are not settled: they need more study, a comparison in the running retail client, or work that belongs to another area. Nothing here is approved.

- When one is settled, remove its row. If the difference stays, it moves to [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md), or to [RETAIL-BUGS.md](RETAIL-BUGS.md) when retail's behaviour is a defect.
- Differences in the ported physics and networking code are in [ACE-ISSUES.md](ACE-ISSUES.md) as candidates, such as the longest physics step (24) and the walk/run threshold (25).
- A row says **Fix** when retail's behaviour is known and ours only has to follow, and **Study** when something has to be found out first.

| # | Area | Retail behaviour | Mag-ACClient behaviour | What is left |
|---|------|------------------|------------------------|--------------|
| 1 | **Items during an attack** | Refuses to use or move items only from the server's word that a blow begins (`ACCWeenieObject::attackInProgress`) until it is done. | Refuses from the moment the attack is sent, so also during the approach (`Combat.IsAttackInProgress`). | **Fix**, with the item work. Scripts and mods use the same property, so check them too. |
| 2 | **Windows open when the character dies** | The handler for the victim's message only prints its text. | Also closes the vendor, trade, salvage, barber, slumlord and ground container windows, and drops the attack. | **Study** whether retail closes them somewhere else. |
| 3 | **Server failure messages** | `ClientCommunicationSystem::HandleFailureEvent` has a fixed text for each code, and prints nothing for the codes it doesn't list. | Many codes print a text made from the enum's name, also where retail is silent. | **Fix**: copy the whole table. |
| 4 | **Alt + turn key sidesteps** | Alt+A, Alt+D, Alt+Left and Alt+Right are default key bindings and can be changed. | Alt is fixed in code for whatever keys turn the character, and isn't shown on the keyboard page. | **Fix**: add the bindings, then remove the fixed key. |
| 5 | **Position of the sky** | The code places sun, moons, stars and clouds at the corner of the viewer's landblock, so they would jump when crossing its border. | Centred on the camera. | **Study** in the running retail client first. |
| 6 | **Edges of leaves and fences** | Blends clip-mapped surfaces with `ONE / INVSRCALPHA`. | Blends with `SRCALPHA / INVSRCALPHA`, which makes the edges darker. | **Fix**, then compare by eye. |
| 7 | **Fellowship experience share** | May show 44% for 6 fellows and 34% for 8, from cutting off a fraction. It depends on the floating point precision retail runs with. | Not compared at those sizes. | **Study** in the running retail client. |
| 8 | **Chess rules** | `CChessLogic` | Start squares of king and queen, castling and en passant were not compared line by line. | **Study**. |
| 9 | **Turn keys of the camera in first person** | Num4 and Num6, and the arrows in the alternate camera mode, send `TurnToHeading` 8 degrees on, at walking speed. | Holds the turn key, which runs when the run key is down. | **Fix**. |
| 10 | **Mouse turning in first person** | The code turns the other way round from third person. | Ported as read. | **Study** in the running retail client. |
| 11 | **Cycling fellows** | Walks the fellowship itself, so a fellow out of sight can be selected, in the order of its hash table. | Skips fellows the client has no object for. | **Study**: the selection can't yet hold an unknown object. |
| 12 | **Double click in the windows** | Not compared. The world view asks Windows for the time and area. | The inventory and spell lists use 0.35 s. | **Study**. |
| 13 | **Keys for toolbar and item actions** | `0` makes a shortcut, Alt+1 to Alt+9 use quick slots 10 to 18, and there are actions to give, drop, move to the main pack and select a quick slot. | Not there. | **Fix**, with the item work. |
