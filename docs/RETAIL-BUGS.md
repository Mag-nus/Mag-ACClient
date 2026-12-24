# Known retail bugs

Defects found in the retail client itself, and what `Mag-ACClient` does about each one. A bug marked **Fixed** is an approved difference from retail. Deliberate differences that are not about a retail bug are in [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md).

- **Fixed**: ours behaves correctly, so it differs from retail.
- **Left alone**: ours behaves as retail does, bug included.

| # | Area | Retail behaviour | Status | Mag-ACClient behaviour |
|---|------|------------------|--------|------------------------|
| 1 | **Heritage on the character creation summary** | `gmCGSummaryPage` has names only for Aluvian, Gharu'ndim, Sho and Viamontian. Any other heritage shows `Heritage:` with nothing after it. Read from the 11.4186 code, with no change listed for 11.6096. | Fixed | Shows the name from the dat for every heritage. |
| 2 | **Interface Sounds volume slider** | The slider does nothing: its value is registered as a preference but never read. Interface sounds follow the Sound Effects slider instead; only the Interface Sounds checkbox works. Read from the 11.4186 code and checked in the 11.6096 executable. | Fixed | The slider sets the volume of interface sounds, separately from Sound Effects. |
| 3 | **Society channel after Default on the chat options page** | The Default button turns the Society channel off in the main chat window, although it is on at first run. Read from the 11.4186 code. | Fixed | Default keeps the Society channel on, as at first run. |
| 4 | **Raise by 10 button for Health, Stamina and Mana** | The button is enabled when the character can afford a single point, so it can be pressed without enough experience for 10. Attributes and skills check the cost of 10. Read from the 11.4186 code. | Fixed | The button is enabled only when the cost of 10 is affordable, for vitals too. |
| 5 | **Attack key held while leaving combat** | Leaving melee or missile mode with an attack key held keeps the attack request open, and the key's release no longer reaches it. Read from the 11.4186 code, not seen in game. | Fixed | Leaving melee or missile mode drops the request. |
| 6 | **Mouse released away from an attack button** | Pressing High, Medium or Low on the combat panel and releasing the mouse elsewhere neither attacks nor cancels: the attack stays held with the power bar full, until the next click on one of the buttons. Read from the 11.4186 code, not seen in game. | Left alone | The same. |
| 7 | **Armor dropped on one armor slot** | In the slots view, a piece that covers several places (a hauberk) dropped on one armor slot is sent to that slot alone. A use of the item, or a drop on the doll figure, sends every place it covers. Read from the 11.4186 code, not seen in game. | Fixed | Every way of putting it on sends all the places it covers. |
| 8 | **Message for the generic enter game error** | The dat's text of `ID_CHAR_ERROR_ENTER_GAME_GENERIC` is another error's identifier, `ID_CHAR_ERROR_ENTER_GAME_OLD_CHARACTER`, which is what the dialog shows. | Fixed | Says that the character could not be entered. |
| 9 | **Chess mate by a pawn that can be taken en passant** | The mate test only looks for a capture on the checking piece's own square and for a block, so it calls mate when the double-stepped pawn giving check can be taken en passant. Read from the 11.4186 code, not seen in game. | Fixed | Counts every legal move, so the line says check. |
| 10 | **Refused book page delete** | The page has already left the list, and the book panel does nothing with the server's answer (its handler in the EoR client is empty), so the next page closed is written under the old numbering, over another page. Not seen in game. | Fixed | Reads the book again, writing nothing back first. |
