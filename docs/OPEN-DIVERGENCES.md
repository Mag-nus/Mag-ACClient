# Open divergences from retail (EoR 11.6096)

Known or suspected differences from the retail client that are not settled: they need more study, a comparison in the running retail client, or work that belongs to another area. Nothing here is approved.

- When one is settled, remove its row. If the difference stays, it moves to [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md), or to [RETAIL-BUGS.md](RETAIL-BUGS.md) when retail's behaviour is a defect.
- Differences in the ported physics and networking code are in [ACE-ISSUES.md](ACE-ISSUES.md) as candidates, such as the longest physics step (24) and the walk/run threshold (25).
- A row says **Fix** when retail's behaviour is known and ours only has to follow, and **Study** when something has to be found out first.

| # | Area | Retail behaviour | Mag-ACClient behaviour | What is left |
|---|------|------------------|------------------------|--------------|
| 2 | **Windows open when the character dies** | The handler for the victim's message only prints its text. | Also closes the vendor, trade, salvage, barber, slumlord and ground container windows, and drops the attack. | **Study** whether retail closes them somewhere else. |
| 4 | **Alt + turn key sidesteps** | Alt+A, Alt+D, Alt+Left and Alt+Right are default key bindings and can be changed. | Alt is fixed in code for whatever keys turn the character, and isn't shown on the keyboard page. | **Fix**: add the bindings, then remove the fixed key. |
| 5 | **Position of the sky** | The code places sun, moons, stars and clouds at the corner of the viewer's landblock, so they would jump when crossing its border. | Centred on the camera. | **Study** in the running retail client first. |
| 6 | **Edges of leaves and fences** | Blends clip-mapped surfaces with `ONE / INVSRCALPHA`. | Blends with `SRCALPHA / INVSRCALPHA`, which makes the edges darker. | **Fix**, then compare by eye. |
| 7 | **Fellowship experience share** | May show 44% for 6 fellows and 34% for 8, from cutting off a fraction. It depends on the floating point precision retail runs with. | Not compared at those sizes. | **Study** in the running retail client. |
| 8 | **Chess rules** | `CChessLogic` | Start squares of king and queen, castling and en passant were not compared line by line. | **Study**. |
| 9 | **Turn keys of the camera in first person** | Num4 and Num6, and the arrows in the alternate camera mode, send `TurnToHeading` 8 degrees on, at walking speed. | Holds the turn key, which runs when the run key is down. | **Fix**. |
| 10 | **Mouse turning in first person** | The code turns the other way round from third person. | Ported as read. | **Study** in the running retail client. |
| 11 | **Cycling fellows** | Walks the fellowship itself, so a fellow out of sight can be selected, in the order of its hash table. | Skips fellows the client has no object for. | **Study**: the selection can't yet hold an unknown object. |
| 13 | **Pending moves** | A move the server has not answered shows a placeholder in the target slot, and a second one into it says "Already attempting to place %s here". | No placeholder and no text. | **Fix**. |
| 14 | **Effects and component panels** | Built from dat row templates (component header 0x10000466, row 0x10000467; effect icon 0x10000129, label 0x1000012A, value 0x1000012B), with the component table's icon. A spell examine lists component names in its text and marks missing ones on an icon row. | Drawn by hand, with our own row height and colours and the item's icon; the spell examine marks missing components by a red list. | **Fix**. |
| 15 | **Magic keys** | Every magic command is an input action of the key map. | 0, - and = (quick slots 10 to 12) and Ctrl+Insert, Page Up, Delete and Page Down are tested before the key map, so they can't be rebound. | **Fix**, after comparing with the dat's default keys. |
| 16 | **Dropping a spell on a bar's empty space** | Seems to do nothing unless the mouse is over a slot or the panel background. | Appends the spell. | **Study** in the running retail client. |
| 17 | **/fillcomps order** | Walks the desired components in its hash table's order, which decides what is left out when the money limit is reached. | Walks them in our table's order. | **Study**. |
| 18 | **Keys in text dialogs** | A dialog with a text field is answered only by its buttons. | Enter and Escape answer it too. | **Fix**, unless kept as a convenience. |
| 19 | **Page Up and Page Down in text fields** | Puts the caret at the top left of the new view. | Moves the caret by one view. | **Fix**. |
| 20 | **Raising panels on a click** | Only an element with attribute 0x33 comes to the front. | Every panel does. | **Fix**. |
| 21 | **Escape in the stack size and component number fields** | Not read yet. | Drops the typed number. | **Study**. |
| 22 | **Tooltips without an owner's box** | `SmartBox` names an element for things in the world. | Uses 0x10000395 for all of them. | **Study** which element it is. |
| 23 | **Tooltips while a dialog is open** | Not compared. | No tooltip shows anywhere while any dialog is open, also one that doesn't block clicks. | **Study**. |
| 24 | **Cell dat patches** | A cell iteration purges the changed records, and each landblock is downloaded again when the world needs it. | The cell dat is left as it is, so changed landblocks stay the old ones and the server offers the iteration again at every login. | **Fix**: request a missing landblock, info or cell record in the world and write it to the dat. |
| 25 | **Window while a patch is written** | The patch screen keeps drawing. | The dats are rewritten on the window's thread, so it stops drawing until they are written. | **Fix**, unless a few seconds is acceptable. |
| 26 | **Chat window settings** | Filter, position, size, visibility and title of each window, and both opacities, are character options saved on the server. | Filters and opacities are kept in the ini file, titles are not kept. | **Fix**. |
| 27 | **Inscriptions by administrators and on hooks** | A character flagged as sentinel or above can change any inscription and sees the writer's account name; a hooked item follows the item on the hook. | Only the writer of an owned item can edit, and a hook follows its own flag. | **Fix** when administration or housing is next worked on. |
| 28 | **Overpower lines of an examined item** | The format strings are "Overpower% %d" and "Overpower Reduction% %d", whose "% %" may print wrong. | Prints "Overpower% N". | **Study** what retail shows. |
| 29 | **Nether resistance augmentation** | Looks up a sentence that the dat does not have. | Says nothing about it on the Character Information page. | **Study** what retail shows. |
| 30 | **Examined creature lists and title list** | The creature list is built from the dat templates 0x1000012A and 0x1000012B; the title list has its own row template. | Both are drawn by the client; the title rows' look was not compared. | **Study**, then fix what differs. |
| 31 | **Window positions and sizes** | Stored on the server as character options (0x10000086 to 0x10000089 in the gameplay options), restored at login unless a layout file places the window. The automatic layout file is written only by the save-UI commands. | Kept only in the layout file, which is written after every drag or resize. The server's options are passed over. | **Fix**, with the chat window settings of row 26, which are in the same options. |
| 32 | **World map refresh** | Updates the date, the coordinates and the markers every 5 s. | Updates them continuously. | **Fix**, unless it is kept as an improvement. |
| 33 | **Shift while resizing** | The decompiled code snaps the left and bottom coordinates whichever edge is dragged. | Snaps the dragged edge. | **Study** in the retail client. |
| 34 | **Press on a vitals drag bar** | Not settled whether it switches between numbers and icons. | It doesn't. | **Study** in the retail client. |
| 35 | **Moving textures** | `CPhysics::AddGfxVelocity` keeps the speed with the graphic, so every object that uses it scrolls. | Kept with the object whose script set it. Eleven scripts of the dat use it. | **Fix**, low value. |
| 37 | **Level of detail of static objects** | Goes by the sort centre near the viewer, and by the object's place further off. | Goes by the object's place. Moving objects already follow retail. | **Fix**, low value. |
| 38 | **Setup's motion table** | A description without a motion table leaves the object without one. | The drawn object falls back to its setup's table. | **Study** whether any object shows it. |
