# Checked divergences

Suspected differences from the retail client (EoR 11.6096) that were looked into and dropped. Read this list, along with [OPEN-DIVERGENCES.md](OPEN-DIVERGENCES.md), [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md), [RETAIL-BUGS.md](RETAIL-BUGS.md) and [ACE-ISSUES.md](ACE-ISSUES.md), before looking for new differences, and don't raise an entry again unless what its last column names has changed.

- **Checked at** is the commit of this repository the entry was read against.
- Code is named by class and method, as line numbers move.

## Not a difference

The client gives retail's result for any input. A difference that only other dats, server messages or settings than the usual ones would bring out is a real one, and doesn't belong here.

| # | Area | What was suspected | Why it was dropped | Checked at | Look again if |
|---|------|--------------------|--------------------|------------|---------------|
| 1 | **First-run graphics settings** | The static values in retail's data (Trilinear, building detail on, High) differ from our first-run ones. | `Render::Startup` calls `SetOverallGraphicsQuality(3)` before it registers the preferences, which replaces the static values with ours. The Default button has values of its own. | `9c4e6c5` | |
| 2 | **Emote squelch and nameless senders** | An emote with sender 0, such as the player's own pose, passes the global emote squelch. | Retail's `gmCCommunicationSystem::CanHear` answers yes for sender 0 before it looks at any squelch. | `9c4e6c5` | |
| 3 | **Target brackets behind walls** | The brackets of a selected object show through walls. | Retail's `SmartBox::GetObjectBoundingBox` tests only the view cone too. | `9c4e6c5` | |
| 4 | **Download power bar** | A download of unknown size should show "???", and jumping or attacking should take the bar from a download. | Retail's only sender, `CellManager::PreFetchCells`, never sends a zero total, and it sends again every frame it blocks, which takes the bar back. | `b7e337a` | Retail is found to send the status from elsewhere. |
| 5 | **Right Shift with Escape** | Right Shift+Escape should log off as left Shift+Escape does. | Retail's keymaps (`0x14000000`, `0x14000002`) list only the left Shift (scan code `0x2A`) as a modifier. We read the same. | `b7e337a` | A keymap lists `0x36` as a modifier. |
| 6 | **`/environ` fog with distance fog off** | The override's fog is applied to the sky state whatever the distance fog setting. | The renderer drops all fog while the setting is off, so it is never seen. | `a382eb1` | Something reads the sky state's fog other than the renderer. |
| 7 | **Chess stalemate button mark** | The button should show pressed while a stalemate is offered. | The button (`0x10000177`) is not a check box in the stock layout, and retail's click handler only flips its own flag; the one call on the button, `gmMiniGameUI::GotoDefaultState`, puts it back to Normal. | `a5fdee8` | A layout makes the button a check box. |
| 8 | **Height of a pick list's separator** | Our separators are 6 pixels high, which no retail code gives. | No screen of the game builds a separator. Only a mod's context menu does, which retail has nothing like. | `4435835` | A screen of the game gets a separator. |
| 9 | **Effects and component panels** | Drawn by hand, with our own row height, colours and icons; a spell examine marks missing components by a red list. | Out of date: `HudController.SyncListRows` builds the rows from the dat's templates, the component rows carry the component table's icon, and `GhostMissingComponents` marks the icon row. | `4435835` | |
| 10 | **Examined creature lists and title list** | Both are drawn by the client, not from the dat's row templates. | Out of date: both are built by `HudController.SyncListRows` from their lists' templates, and the titles are sorted as retail sorts them. The title rows' look was not compared side by side. | `4435835` | A title row looks different in the running clients. |
| 11 | **Scrolling textures on merged statics** | Opaque outdoor statics are merged into one mesh per landblock, which doesn't scroll, while retail scrolls every user of a graphic. | No graphic that a texture velocity hook or the sky can scroll is in a merged mesh. The only outdoor statics that scroll (landblock `0x2C30`) have sorted surfaces and are drawn one by one. | `5af4283` | A dat gives a merged graphic a velocity. |
| 12 | **Mouse turning in first person** | With mouse turning on, a mouse movement turns the character one way in third person and the other in first. | Retail does the same: run on 2026-12-29, mouse right turned left in third person and right in first (`CameraSet::MouseLookHandler`), as `GameWindow.StepMouseLook` does. | `652ea0c` | |
| 13 | **Record purged by a later iteration than it is sent for** | A record that the server sends for one iteration and purges in the next should be gone after the patch, but stays. | Retail does the same: `CLCache::WorkerExecuteBeginDDDRequest` carries out the purges of every iteration before the first record is saved. | `0e4a11f` | |
| 14 | **Repeat of the first game event** | An object's first event, when it had waited for the object and is sent again, runs twice, because our count doesn't note that a first event came. | Retail does the same: `CWeenieObject::process_netblobs` takes the waiting events with `TSRecv::GetNextReadyEntry`, which leaves that flag unset too. | `881b7aa` | |
| 15 | **Dragging over an open chest** | A pack over the chest's item strip, or anything over a full chest's strip, should show Refuse. | Retail's `gmExternalContainerUI` is the drag handler of the strip and answers every drag itself, by `ItemHolder::CheckHookStatus` alone, so the list's own refusals never run. The chest's icon and the packs in it have no such handler and do refuse when full, as ours do. | `fb4542d` | |
| 16 | **Ties in examine numbers** | Retail's `sprintf` rounds an exact half to even (126.5 to 126), ours away from zero. | The client takes `sprintf` from `msvcr70.dll`, which rounds away from zero: calling it gives 127 for 126.5 and 6.13 for 6.125. | 721e12d | A format of ours rounds differently from away from zero. |
| 17 | **Volume slider with its sound off** | Retail greys out and locks the volume slider while the box beside it is unchecked (`UIOption_CheckboxSlider::ListenToElementMessage` sets state 13). | Seen in retail: with the box off the slider looks the same and still takes clicks. | 721e12d | A layout gives the slider a look for that state. |
| 18 | **Help window title banners** | Ours leaves out the `helptext.png` and `helptopicstext.png` banners that `ac-help.ksml` and `ac-help-content.ksml` put on the title bars. | Seen in retail: both title bars are blank, the bar is drawn over the pictures. | 3e5340b | A help layout file puts a button below its title bar. |

## Real, but left alone

The client does differ, and it was decided that the difference is not worth work. Each entry is approved. That only custom content triggers it is no reason.

None yet.
