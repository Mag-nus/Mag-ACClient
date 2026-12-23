# Open divergences from retail (EoR 11.6096)

Known or suspected differences from the retail client that are not settled: they need more study, a comparison in the running retail client, or work that belongs to another area. Nothing here is approved.

- When one is settled, remove its row. If the difference stays, it moves to [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md), or to [RETAIL-BUGS.md](RETAIL-BUGS.md) when retail's behaviour is a defect.
- Differences in the ported physics and networking code are in [ACE-ISSUES.md](ACE-ISSUES.md) as candidates, such as the longest physics step (24) and the walk/run threshold (25).
- A row says **Fix** when retail's behaviour is known and ours only has to follow, and **Study** when something has to be found out first.

| # | Area | Retail behaviour | Mag-ACClient behaviour | What is left |
|---|------|------------------|------------------------|--------------|
| 1 | **Items during an attack** | Refuses to use or move items only from the server's word that a blow begins (`ACCWeenieObject::attackInProgress`) until it is done. | Refuses from the moment the attack is sent, so also during the approach (`Combat.IsAttackInProgress`). | **Fix**, with the item work. Scripts and mods use the same property, so check them too. |
| 2 | **Windows open when the character dies** | The handler for the victim's message only prints its text. | Also closes the vendor, trade, salvage, barber, slumlord and ground container windows, and drops the attack. | **Study** whether retail closes them somewhere else. |
| 3 | **Select last attacker key** | Not compared. | Selects the attacker only when it is visible, in the world and within selection range. | **Study** retail's conditions. |
| 4 | **Server failure messages** | `ClientCommunicationSystem::HandleFailureEvent` has a fixed text for each code, and prints nothing for the codes it doesn't list. | Many codes print a text made from the enum's name, also where retail is silent. | **Fix**: copy the whole table. |
| 5 | **Alt + turn key sidesteps** | Alt+A, Alt+D, Alt+Left and Alt+Right are default key bindings and can be changed. | Alt is fixed in code for whatever keys turn the character, and isn't shown on the keyboard page. | **Fix**: add the bindings, then remove the fixed key. |
| 6 | **Position of the sky** | The code places sun, moons, stars and clouds at the corner of the viewer's landblock, so they would jump when crossing its border. | Centred on the camera. | **Study** in the running retail client first. |
| 7 | **Edges of leaves and fences** | Blends clip-mapped surfaces with `ONE / INVSRCALPHA`. | Blends with `SRCALPHA / INVSRCALPHA`, which makes the edges darker. | **Fix**, then compare by eye. |
| 8 | **Fellowship experience share** | May show 44% for 6 fellows and 34% for 8, from cutting off a fraction. It depends on the floating point precision retail runs with. | Not compared at those sizes. | **Study** in the running retail client. |
| 9 | **Chess rules** | `CChessLogic` | Start squares of king and queen, castling and en passant were not compared line by line. | **Study**. |
