# ACE issues

Open discrepancies from retail and bugs in ACE's code, found while building the client. Most are in its networking code. We fix them in ACE too, not just in our copies.

**Process**

1. **Log** the issue here: what ACE does, what retail does (cite acclient-AI-RE or a capture), and the impact.
2. **Confirm** it against the decompilation and, where possible, a retail capture from `../resources/Logs Unpacked/` or a test.
3. **Fix** it in both places:
   - this repo's ACE-derived code;
   - ACE (the `Mag-nus/ACE` fork), from a session working in `../ACE`: one branch per fix, based on `origin/master`. Sessions in this repo treat `../ACE` as read-only.
4. **Delete** the entry once the fix is merged. Analysis that turned out clean stays under [Checked, no issue](#checked-no-issue).

The entries were last read against ACE's `origin/master` at `63424128a`, on 2026-12-15, and against its rewritten libraries on 2026-12-17: `ACE.Networking` (PR #4608, `628b536f8`) and `ACE.Physics` (#4607, `8c436f3b5`). ACE.Server doesn't run on those two yet. An entry's number is kept when others are deleted, because other docs cite it.

**Status** is Confirmed (read in both codebases, or seen in a capture), Candidate (needs a capture or a test) or Latent (wrong, but nothing retail does triggers it). **Ease** is a judgment; dependents were checked only where stated.

**Captures** cited below, in `../resources/Logs Unpacked/02-01-2017/`, summarized with `tools/acpcap.py`:

- A: `Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap`
- B: `Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap`
- C: `baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap`

## 4. ACE can't follow a sequence gap over 256

- **Status:** Confirmed by reading both. Low priority.
- **ACE:** `CryptoSystem.Search` looks at most 256 checksum keys ahead. `NetworkSession.DoRequestForRetransmission` ends the session (`AbnormalSequenceReceived`) when a packet is more than 256 past the next expected one.
- **In the new library:** `ServerConnection` drops and counts such a packet instead of ending the session, so the client can still recover. `ServerConnectionOptions.MaxSequenceGap` is 256.
- **Retail:** `SharedNet::SeqIDSanityCheck` (acclient.c:371343) accepts packets up to `0x7FFF` ahead, and drops ones beyond that without ending the connection.
- **Impact:** a client that loses more than 256 packets in a row is disconnected instead of recovering.
- **Fix:** track checksum keys by sequence number, as retail does (`m_SeqIDsWeNAKed`), instead of searching a fixed window.
- **Ease:** hard. It changes how ACE matches checksum keys. The two limits above interact, and that interaction isn't traced.

## 14. `/config HearRoleplayChat` is refused

- **Status:** Confirmed by reading ACE's `origin/master` at `97093ab2d`. Not run.
- **ACE:** `PlayerCommands.translateOptions` maps `HearRoleplayChat` to `"ListentoRoleplayChat"`, with a small "to". The option is `CharacterOption.ListenToRoleplayChat`, and `HandleConfig` reads the name with `Enum.TryParse(param, out CharacterOption ...)`, which is case-sensitive.
- **Retail:** not involved. `/config` is the server's command; the retail client sets options from its panel.
- **Impact:** `/config HearRoleplayChat on` answers "Unknown character option: HearRoleplayChat", so that option can't be set with the command. The other 52 names in the table map to the option whose flag has that name, or `HearPKDeath` for `HearPKDeaths`.
- **Fix and ease:** trivial: spell it `ListenToRoleplayChat`, or pass `ignoreCase: true`.

## 15. Using an object the server doesn't know, while trading, throws

- **Status:** Confirmed by reading ACE's `origin/master` at `c5a9ad07e`. Not run.
- **ACE:** `Player.HandleActionUseItem` (`Player_Use.cs:188`) takes `item` from `FindObject`, which returns null for an ID it doesn't find, and calls `item.IsBeingTradedOrContainsItemBeingTraded` when `IsTrading`, three lines before its own `if (item != null)`.
- **Retail:** not involved. The retail client uses only objects it knows, but an object can be gone from the server by the time the use arrives.
- **Impact:** a `NullReferenceException` in the action handler for a player with a trade window open, and no `UseDone` for that use, so the retail client's busy count stays up. What ACE does with the exception isn't traced.
- **Fix and ease:** trivial: test `item != null` first. `HandleActionUseWithTarget` already returns before its trade check when either object is missing.

## 16. Three defects in physics code that only a client would run

- **Status:** Latent. Confirmed by reading ACE's `origin/master` at `c5a9ad07e` and the decompilation. Not run: nothing outside the physics folder calls `ConstrainTo`, `InterpolateTo`, `MoveOrTeleport` or `set_state`.
- **ACE:**
  - `ConstraintManager.adjust_offset` ends with `ConstraintPosOffset = offset.Origin.Length();`.
  - `InterpolationManager`: nothing creates `PositionQueue`. `adjust_offset(AFrame frame, ...)` takes a struct by value, so its `frame = offset` is lost. `UseTime`'s loop starts at `ElementAt(PositionQueue.Count)`.
  - `PhysicsObj.set_state` never assigns the new state, and passes the old one to `set_nodraw` and `set_hidden`.
- **Retail:**
  - `ConstraintManager::adjust_offset` adds the offset's length to `constraint_pos_offset`: the leash measures how far the object has moved since the server's last position.
  - `InterpolationManager::adjust_offset` takes a `Frame *`.
  - `CPhysicsObj::set_state` stores `new_state` before anything else.
- **Impact:** none on the server. In a client, the leash would never tighten, the first interpolated position would throw, and a state change from the server would be lost.
- **Fix and ease:** done in the new library. The entry goes when ACE.Server runs on it.

## 17. Three trade events carry other values than retail's

- **Status:** Confirmed by reading ACE's `origin/master` at `a3e62c01f`, and by the trades in 89 captures: `pcaps-20170203071513`, `pcaps2-20170203071709` and `Tiderius-playthrough-early-level-pcap-2017-01` in `02-03-2017`, and `CatDevnull-01-30-2107-Aerbax-Citadel` in `02-02-2017`. `RetailTradeTests` in `Mag-ACClient.Core.Tests` prints these counts for a folder named in `ACE_CAPTURE_SWEEP`.
- **ACE:**
  - `GameEventRegisterTrade` writes 0 for the trade's stamp.
  - After a trade goes through, `Player.FinalizeTrade` sends each player a `GameEventResetTrade` that names that player (`HandleActionResetTrade(Guid)`).
  - `GameEventCloseTrade` writes an `EndTradeReason`: 1 by default, which is every close a player asks for, and 2 on entering combat. Its third value, `Canceled = 0x51`, is unused.
- **Retail:**
  - The stamp is a double that isn't 0 in the trades looked at (`5349DEB60202C041` on the wire in the CatDevnull capture). The client keeps it (`Trade::Register`) and sends it back when it accepts (`Trade::Pack`).
  - Of 64 resets, the 53 that come straight after an acceptance all name nobody: the source is 0. The other 11 all name a player.
  - Of 80 closes, the 34 that follow the capture's own player closing the trade all carry `0x451`, which is `WeenieError.TradeClosed`. Of the other 46, 32 carry 2 and 14 carry `0x451`. None carries 1 or `0x51`. What sets 2 apart wasn't traced.
- **Impact:** nothing a retail player sees. The client only stores the stamp, and its trade window ignores the reset's source and the close's reason (`gmSecureTradeUI::RecvNotice_ResetTrade`, `RecvNotice_CloseTrade`). Decal hands both to plugins (`ResetTradeEventArgs.TraderId`, `EndTradeEventArgs.ReasonId`). ACE reads the stamp in `GameActionAcceptTrade` and drops it.
- **In the new library:** `GameEventRegisterTrade.Stamp` is a `long` where retail's is a double. The bytes pass through either way, and the client here sends them back as they came.
- **Fix and ease:** easy for two of them: 0 as the reset's source after a trade that went through, and `0x451` for a close a player asked for. ACE's `0x51` may be that `0x451` with a digit lost. When retail closes with 2, and what its stamp counts, aren't known.

## 19. Two turning or sidestepping motions overflow the stack, on four motion tables

- **Status:** Confirmed by running the new library before it had the guard, last on 2026-12-19 with ACE's `physics-rewrite` at `1892f7ec6`. No path of a server gives a creature such a pair. A client is given one by the server's messages.
- **ACE:** `MotionTable.ReModify` starts an object's modifiers again, through `GetObjectSequence`. In these tables two motions are each both a cycle and a modifier. Each puts the other back on the list when it is started, and the calls go on without end:
  - `090001A9`, `0900020F` and `09000230`: turning right and sidestepping right;
  - `090001FE`: turning right and turning left.
- **Retail:** `CMotionTable::re_modify` has no guard either.
- **Impact:** a stack overflow ends the process, and can't be caught. In a client, one or two motion messages about such a creature do it, for every session. Seen in a test without the fix, out of combat: turning and sidestepping right for `090001A9`, in one message or in two, and turning right and then left for `090001FE`. Whether ACE.Server ever sends those wasn't traced.
- **Fix:** done in the new library (`MotionTable.MaxReModifyDepth`; its README has it under the deliberate differences): past 32 levels the chain is given up at every level. A limit on the depth alone isn't enough, because each level also loops. Seen in ACE's `server-migration` at `56f735409` on 2026-12-20, where `ACE.Server/Physics` doesn't have it. The entry goes when ACE.Server runs on the library.
- **Ease:** easy. `MotionTableTests` takes all 436 tables through every order of two and three of these motions, and then stops them. It overflows without the fix.

## 22. The physics README's example for a client has two steps the other way round from retail

- **Status:** Latent. Confirmed by reading the library's `README.md` ("For Clients", as copied on 2026-12-20) and the decompilation. Not run. The library's own calls are right: the order is the host's.
- **ACE:** the example
  - calls `commands.LoseControlToServer()` before the `Apply` method, for a movement that `AcceptMovement` accepts for the player;
  - calls `commands.UseTime()` only when `world.UpdateObjects()` has stepped. `CommandInterpreter`'s summary says the same: "after each update of that object".
- **Retail:**
  - `CPhysics::SetObjectMovement` (acclient.c:311149) applies the movement and returns whether it was the player's. Its caller, case `0xF74C` of `ACSmartBox::DispatchSmartBoxEvent` (acclient.c:392827), then calls the interpreter's `LoseControlToServer`. That ends a jump being charged, and `ClientCombatSystem::FinishJump` clears `standing_longjump`, which the movement has just set.
  - `SmartBox::UseTime` (acclient.c:146256) calls the interpreter in every frame, after `CPhysics::UseTime`, whether or not that stepped. That the method it calls is `UseTime` rests on the vtable dump that [ACE.Physics.md](ACE.Physics.md) names.
- **Impact:** small. With the example's order, a standing long jump that the server's movement of the player carries stays set. With the gate, a client that draws more than 30 frames a second decides about its position report up to a thirtieth of a second later than retail does.
- **Here:** `CharacterWorld` keeps retail's order in both.
- **Fix and ease:** trivial: swap the two calls in the example, and call `UseTime` in every frame.

## 23. A door's physics state is broadcast when it opens and closes

- **Status:** Confirmed by reading ACE's `server-migration` at `27d10d248` on 2026-12-23, and in captures. Not run. Low priority.
- **ACE:** `Door.Open` broadcasts the door's motion and then its physics state (`EnqueueBroadcastPhysicsState`), now with `Ethereal`. `Door.FinalizeClose` broadcasts the state again.
- **Retail:** the server sent the motion alone, `On` to open and `Off` to close. In capture B the doors got 9 motions and no `SetState`, in capture C 17 and none, while other objects got 30 and 21 `SetState` messages. In 300 captures of that folder doors got 1,631 `On` and 5,741 `Off`, and no `SetState`. The motion's animation carries the hook that makes the door ethereal (`AnimationHookType.Ethereal`), and the client carries it out: here a door was ethereal 0.1 s after `On` arrived.
- **Impact:** none known. Two messages for each opening and closing where retail sent one.
- **Here:** nothing to fix. `Doors` goes by the body's state, which is ethereal after either.
- **Fix and ease:** not worked out. What relies on the broadcast in ACE wasn't checked.

## 24. A failed cast has its reason in the answer

- **Status:** Confirmed by reading ACE's `origin/master` at `08cb94bf6`, and in captures. Not run. Low priority.
- **ACE:** `Player_Magic.cs` puts the reason a cast failed in `GameEventUseDone` in 18 places, such as `SendUseDoneEvent(WeenieError.YouDontHaveEnoughManaToCast)`. A fizzle goes out as a `GameEventWeenieError`, and when the caster moved too far, in the `UseDone` as well.
- **Retail:** the server sent the reason as a `WeenieError` event, and then `UseDone` with 0: in 13,042 of the 13,050 casts answered in 60 captures of `02-05-2017`. The other 8 carried `YoureTooBusy`, and may be answers to something else.
- **Impact:** a retail player sees the same line either way, since the client shows an error in `UseDone` as it shows a `WeenieError` (`ClientUISystem::Handle_Item__UseDone`). For the caster who moved, it is shown twice.
- **Here:** nothing to fix. `ItemUse` takes the reason from either.
- **Fix and ease:** easy to write: `SendWeenieError`, then `SendUseDoneEvent()`. Whether anything in ACE relies on the other form wasn't checked.

## 25. Giving a house deed without a house gets no answer

- **Status:** Confirmed by reading ACE's `origin/master` at `08cb94bf6`. Not run. Low priority.
- **ACE:** `Player.GiveObjectToNPC` hands an attuned deed that is given to an NPC who takes everything to `HandleActionAbandonHouse`, and returns. That removes the deed, which is an answer, unless the player owns no house or isn't the character who bought it. It then sends only a `WeenieError`.
- **Retail:** the client has one item request out at a time, and it ends with the item's move or removal, a new stack size or `InventoryServerSaveFailed` (as the 2,237 gives in 40 captures did). A `WeenieError` doesn't end it.
- **Impact:** the client goes on waiting, and refuses to move, use or give anything else ("You can only move or use one item at a time", `ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest`, acclient.c:437850). No time limit was found: nothing reads `prevRequestTime`.
- **Here:** nothing to fix. A script's `give` times out, and later item requests are declined as busy.
- **Fix and ease:** easy: send `GameEventInventoryServerSaveFailed` for the deed when the house wasn't abandoned.

## 26. Several of an unstackable thing cost more than the retail client says

- **Status:** Candidate. ACE's side is confirmed, by reading its `origin/master` at `08cb94bf6` and by buying from a running server on 2026-12-24. What a retail server charged isn't known: in 368 captures no purchase tells the two apart.
- **ACE:** `Vendor.BuyItems_ValidateTransaction` makes an object of each one bought and adds up `GetSellCost(item)`, which rounds every object's price up.
- **Retail:** the client works out one price for all of them, `ceil(rate * value * number - 0.1)` (`VendorProfile::VendorSellPrice`, acclient.c:503757; `ShopSystem::SellPrice`, acclient.c:711157), shows its player that, and asks for the purchase when the character has as much.
- **Impact:** up to a pyreal more for each one bought: three books worth 15 at a rate of 1.35 were 61 to the client, and the server took 63. A character with the exact money is refused, and ACE sends no text with that.
- **Fix:** price each line of the purchase as a whole, by the item's value and the line's amount.
- **Ease:** easy. `totalPrice` is also what `FinalizeBuyTransaction` takes from the character. Its other uses aren't checked.

## 27. Being out of ammunition is said with another message

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, and in retail captures. Low priority.
- **ACE:** sends `GameEventCommunicationTransientString` with "You are out of ammunition!", after the last shot (`Player_Missile.cs:255`) and on going into missile mode with none (`Player_Combat.cs:854`).
- **Retail:** servers sent `WeenieError.YouAreOutOfAmmunition` (`0x3F8`), as in `02-06-2017/tunziSC_-_pkt_2017-1-25_1485402901_/pkt_2017-1-25_1485402901_log.pcap`. The client has the same words for it, and shows them as it shows the other message (acclient.c:415962, 422905).
- **Impact:** none for a player. A program that reads the messages has to compare the text.
- **Here:** `Combat` takes either.
- **Fix and ease:** trivial: send `GameEventWeenieError` with it in both places.

## 28. A new fellowship is followed by an event retail didn't send

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, by captures, and by reading the client.
- **ACE:** `Player.FellowshipCreate` (`Player_Fellowship.cs:32`) sends `GameEventFellowshipFellowUpdateDone` (`0x1C9`) after the full update.
- **Retail:** in 808 captures there are 72 fellowships created and 681 full updates, and not one `0x1C9`.
- **Impact:** none found. The retail client hands the event to a function that does nothing with it (`CM_Fellowship::DispatchUI_FellowUpdateDone`, acclient.c:702950).
- **Fix and ease:** trivial: don't send it. Nothing else in ACE.Server uses the event.

## 29. What can't be salvaged is left out without a word

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, and by captures. Not tried live, because our client declines such items first.
- **ACE:** `Player.HandleSalvaging` (`Player_Crafting.cs:144`) skips an item that it can't find, that has no material or workmanship, or that is retained. `GameEventSalvageOperationsResult` writes an empty list where the items left out go. When none of the items is taken, no event is sent at all. When the results come from several skills, there is one event for each.
- **Retail:** in 812 captures, each of 956 salvagings was answered with exactly one event. 140 of those list what was left out, such as items that the request before had used up. The retail client names them: "The following were not suitable for salvaging: ..." (`GenerateNonSuitablesString`, acclient.c:402501).
- **Impact:** the player isn't told that an item was left. A client that waits for the answer waits for nothing; ours gives up after 10 s.
- **Fix and ease:** easy: collect the IDs that are skipped, write them in the event, and send one even when nothing was made. Whether retail put several skills in one event isn't checked.

## 30. A refused raise isn't answered with the stat

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, and by captures. Not tried live, because our client doesn't ask for what would be refused.
- **ACE:** `HandleActionRaiseSkill` (`Player_Skills.cs:23`) returns without a word. `HandleActionRaiseAttribute` (`Player_Attributes.cs:15`) sends the line "Your attempt to raise Strength has failed." when the points can't be bought, and nothing when the experience isn't there. `HandleActionRaiseVital` (`Player_Vitals.cs:22`) does it the other way round.
- **Retail:** in 812 captures, 20 raises were refused, all of a vital by ten points with the experience for only one: the retail client lights that button when there is enough for one (`gmAttributeUI::DisplaySelectionFooter_Vital`, acclient.c:214830). The server answered each with the unspent experience and the vital, both as they were, and no text. No capture has a refused attribute or skill, and none has ACE's line.
- **Impact:** for a skill the player isn't told, and a client that waits for the answer waits for nothing; ours gives up after 10 s.
- **Fix and ease:** easy: send the experience and the stat in each of the refusals. For an attribute and a skill that is an inference from the vital.

## 31. An open allegiance panel isn't kept up to date

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, by captures, and live (2026-12-24).
- **ACE:** `GameActionAllegianceUpdateRequest` reads whether the panel is open and doesn't use it. Each request, the panel's closing too, is answered with one `GameEventAllegianceUpdate` and one `GameEventAllegianceAllegianceUpdateDone`. Apart from that ACE sends an update only when somebody swears or breaks (`Allegiance.UpdateProperties`, `AllegianceManager.HandleNoAllegiance`).
- **Retail:** the client says when the panel opens and when it closes (`gmAllegianceUI::OnVisibilityChanged`, acclient.c:204393), and on entering the world that it is open. While it was open the server went on by itself. In 812 captures there are 123,716 `Done` events, 100,740 of them 4 to 6 s after the last, and 4,899 updates more than 3 s after a request, mostly for experience passed up, members who came or went, and levels. A closing wasn't answered: after 423 of them, 12 events came within a second.
- **Impact:** with the panel open, a player doesn't see a vassal log in, gain a level or pass up experience until the next opening.
- **Fix and ease:** moderate: keep what the client said last, and every 5 s look whether what it was sent has changed. Leave the closing unanswered. What looking costs for an allegiance of thousands isn't checked.

## 32. A craft's use is answered before the craft is done

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, by captures, and live (2026-12-25).
- **ACE:** `RecipeManager.ShowDialog` (`RecipeManager.cs:323`) sends the question and then the answer to the use, with no error. When the player has said yes, `UseObjectOnTarget` sends the line for what came of it, and no answer. After a no, `Confirmation_CraftInteration` reports `YouChickenOut`, without an answer.
- **Retail:** the answer waits for the player. In 1,121 captures with 186 such questions, no use was answered before the player had decided, apart from repeated ones that were refused as busy. After a yes the answer came within 0.3 s, when the craft was done. After a no, `YouChickenOut` was reported and was in the answer as well.
- **Impact:** the retail client stops showing itself as busy while its player still decides. A client that waits for the answer doesn't know that the craft isn't done; ours waits for the line too.
- **Fix and ease:** easy: leave the answer out of `ShowDialog`, and send it after `HandleRecipe` and with `YouChickenOut`. What a question that times out was answered with isn't in the captures.

## 33. A quick yes to a craft is refused as busy

- **Status:** Confirmed live (2026-12-25) and by reading ACE's `origin/master` at `6c95d9667`.
- **ACE:** in `RecipeManager.UseObjectOnTarget` the question goes out in one action of a chain, and the next one sets `IsBusy` to false. `ActionQueue.RunActions` leaves that one for the next tick. A yes that arrives before it is answered with `YoureTooBusy`, and the question is used up. Live, 13 of 16 that were sent at once were refused, and none of 24 that were sent after 0.5 s.
- **Retail:** in the captures 167 were answered yes, at least 14 of them within 0.02 s, by plugins. None was refused as busy.
- **Impact:** Mag-Tools' automatic yes, and any other plugin's, fails most of the time on a fast connection. Our client waits 0.5 s.
- **Fix and ease:** easy: clear `IsBusy` in the action that sends the question, before it is sent.

## 34. What came of a recipe is said in another kind of line

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, by captures, and live (2026-12-25).
- **ACE:** `RecipeManager.CreateDestroyItems` sends the recipe's message as `ChatMessageType.Craft`. In the question, "5 percent is due to your augmentation." is on a line of its own.
- **Retail:** a recipe's message is `Broadcast`, right before the answer to the use. Only a tinker's line, which everybody nearby gets, is `Craft`. The question is all on one line.
- **Impact:** the line has another color, and goes to another chat window when the player has sorted them.
- **Fix and ease:** easy.

## 35. Taking back a looting permission from somebody who is offline throws

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, not run.
- **ACE:** `Player.HandleActionRemovePlayerPermission` (`Player_Death.cs:784`) compares the name of a player it didn't find before it checks for null, and once more in the line that says they have no permission. The message is dropped with an error in the log, and the player gets no answer.
- **Retail:** not in the captures. ACE's own answer to giving a permission to somebody offline is "X is not online.".
- **Impact:** `@permit remove` does nothing, and says nothing. Our client waits until its timeout.
- **Fix and ease:** easy: check for null first, as `HandleActionAddPlayerPermission` does.

## 36. A refused looting permission has another wording

- **Status:** Confirmed by captures and live (2026-12-25).
- **ACE:** "X is not accepting corpse looting permissions from other players.", and a second permission for the same player is refused with "X already has permission to loot your corpse.".
- **Retail:** "X is not accepting permissions at this time." (12 in the captures). A second permission is answered as the first is.
- **Impact:** only a plugin that reads the line notices.
- **Fix and ease:** easy.

## 37. Paying rent and showing hooks are answered in another way

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, by captures, and live (2026-12-25).
- **ACE:** `Player.HandleActionRentHouse` sends the sign's profile, then all of `HouseData`, then "Maintenance paid.". `HandleActionSetHooksVisible` says "Your hooks are set to visible.".
- **Retail:** the line comes first, then the payments taken from the pack, `UpdateRentPayment` for the house's owner, and the sign's profile last (8 payments). The hooks change without a line (9 in the captures).
- **Impact:** none seen: the client's house panel ends up the same.
- **Fix and ease:** easy.

## 38. A run skill over 800 gives the top speed

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, both copies of the formula, and by captures (2026-12-25).
- **ACE:** `MovementSystem.GetRunRate`, in `ACE.Physics` and in `ACE.Server/Physics/Animation`, gives 4.5 for any skill of 800 or more.
- **Retail:** 4.5 is for 800 exactly (`MovementSystem::GetRunRate`, acclient.c:713790). Above it the rate goes on by the formula. Retail servers did the same: they gave characters 3.221, 3.226 and 3.262, which are the formula's rates for 840, 850 and 927 without a burden.
- **Impact:** ACE has a character with 850 run 1.4 times as fast as the retail client moves it. How ACE's checks of a player's movement take that isn't traced.
- **Fix and ease:** trivial: compare with `==`. Fixed in this repo's copy (`MovementSystem.cs`); a new copy from ACE undoes it until ACE has it.

## 39. Showing a title gives it to the character

- **Status:** Confirmed by reading ACE's `origin/master` at `6c95d9667`, not run.
- **ACE:** `Player.HandleActionSetTitle` (`Player_Character.cs`) passes the number to `AddTitle(title, true)`, which adds a title the character doesn't have before it shows it.
- **Retail:** the client offers only the titles the character has. What its server did with another number isn't known.
- **Impact:** a client that sends any title's number has the title for good. Ours refuses before it sends.
- **Fix and ease:** easy: ignore a title that isn't among the character's.

## 40. The longest physics step is half of retail's

- **Status:** Candidate. Values read in both; the effect isn't checked, nothing changed.
- **ACE:** `PhysicsGlobals.MaxQuantum` is 0.1 s.
- **Retail:** `MAX_QUANTUM` is 1.0 / 5.0, 0.2 s (CPhysicsObj.c).
- **Impact:** unknown. A late frame is split into more steps than retail would take, which may change where a fall, jump or collision ends. Check who else reads the value before changing it.

## 41. An action by way of the default substate counts the wrong animations

- **Status:** Confirmed by reading both. Nothing changed.
- **ACE:** `MotionTable.GetObjectSequence` adds the count of the way to the default substate twice, and its comment says that retail does.
- **Retail:** `CMotionTable::GetObjectSequence` (CMotionTable.c, `*v23 = v22 + speed_modb->num_anims`) adds the count of the way back.
- **Impact:** when the two ways differ in length, the pending motion ends too early or too late. Not seen in play.
- **Fix and ease:** trivial: `fromDefault.Anims.Count` for the last term.

## 42. A host that draws can't play the effect scripts itself

- **Status:** Confirmed, and added here.
- **ACE:** `PhysicsWorld` plays an object's scripts whenever `AnimationHookSink` is set, and passes on none of the hooks that start a script or change the object's size or whether it is drawn.
- **Impact:** our renderer plays the scripts itself, so they would play twice, and it would miss those changes.
- **Fix:** `PhysicsWorld.HostPlaysScripts`, in this copy only (`PhysicsWorld.cs`, `PhysicsObj.Scripts.cs`, `README.md`).

## 43. The camera's sweep stops at the step limit

- **Status:** Confirmed by reading both. Fixed here.
- **ACE:** `Transition` gives up past `MaxSteps` for everything but a sight object.
- **Retail:** there is no step limit, and the camera's map view takes about 1500 steps.
- **Impact:** the map view's camera stops short.
- **Fix and ease:** trivial: leave a viewer out of the limit too.

## 44. The default character options lack death messages of player killers

- **Status:** Confirmed by reading the EoR client. Fixed here.
- **ACE:** `CharacterOptions2.Default` has no `HearPKDeath`.
- **Retail:** `PlayerModule::PlayerModule` sets it (0x02948700).
- **Impact:** a new character, or one whose options the client hasn't been given, doesn't hear them.
- **Fix and ease:** trivial.

## 45. What only our copy of the libraries has

- **Status:** Added here.
- **`ACE.Networking`:** `ClientConnectionStatistics.PacketsRequested`, the count of packets asked for again, for the link indicator, the opcode `DDD_PatchtimePending` (0xF7EB), and `GameMessageAwaitingSubscriptionExpiration` (0xF651).
- **`ACE.DatLoader`:** reading without caching, emptying the cache, closing the files, and freeing the directory once it is read, for patching the dat files. Members that ACE calls unknown, or names otherwise, carry the client's names or their use (`KeyMapBinding.ActionId`, `StringTableData.Variables`, `StringTable.Version` among them).
- **Impact:** a new copy from ACE drops them, and the graphical client then doesn't build.

## 46. An allegiance that the retail client refuses is read

- **Status:** Confirmed by reading the EoR client (`AllegianceHierarchy::Add`, 0x5B7FD0, and its check at 0x5B7F80). Fixed here.
- **ACE:** `AllegianceHierarchy.Read` takes any members, and `Write` sends up to 65,535.
- **Retail:** refuses the whole message for more than 40,001 members, for a member without an id or sent twice, and for one whose patron wasn't sent before it.
- **Impact:** a server with such an allegiance shows it in ours and not in the retail client.
- **Fix and ease:** easy: the same checks in `Read`, and `MaxRecords` of 40,001.

## 47. A projectile keeps two of its flags after it hits the world

- **Status:** Confirmed by reading the EoR client (`CPhysicsObj::report_environment_collision`). Fixed here.
- **ACE:** `PhysicsObj.ReportEnvironmentCollision` takes `Missile` off.
- **Retail:** takes `AlignPath` and `PathClipped` off too.
- **Impact:** a projectile that bounces goes on turning with its path.
- **Fix and ease:** trivial.

## 48. The cells an object overlaps are never emptied

- **Status:** Confirmed by reading the EoR client (`CPhysicsObj::calc_cross_cells`). Fixed here.
- **ACE:** `PhysicsObj.CalcCrossCells` adds to the set it had.
- **Retail:** starts from an empty set each time.
- **Impact:** an object stays listed in every cell it has been in, and a cell that wasn't loaded stays missing.
- **Fix and ease:** trivial.

## 49. Another player is moved rather than blipped over 25 m indoors

- **Status:** Confirmed by reading the EoR client (`CPhysicsObj::GetAutonomyBlipDistance`). Fixed here.
- **ACE:** 25 m for every player.
- **Retail:** 25 m for the client's own object, 20 m for every other.
- **Impact:** another player's jump of 20 to 25 m is walked instead of made at once.
- **Fix and ease:** trivial.

## 50. A short spell formula of version 2 or 3 throws

- **Status:** By reading. Fixed here.
- **ACE:** `SpellBase` leaves the empty components out, and `SpellTable.RandomizeVersion2` and `3` read the eighth.
- **Retail:** keeps eight slots, zero where there is no component.
- **Impact:** only with a custom spell table: an exception.
- **Fix and ease:** trivial.

## 51. Object collisions are reported differently

- **Status:** By reading (`CPhysicsObj::track_object_collision` and `report_object_collision_end`). Not fixed.
- **ACE:** reports every touch, and tells nobody of the end of a collision with an object that is gone.
- **Retail:** reports the first touch, and tells of the end.
- **Impact:** none in the client today: nothing there listens.
- **Fix and ease:** easy.

## 52. A mover stops on steep terrain instead of sliding

- **Status:** By reading (`OBJECTINFO::validate_walkable`). Fixed here.
- **ACE:** `ObjectInfo.ValidateWalkable` answers "adjusted" every time.
- **Retail:** answers OK for a step along a slope too steep to walk, and the move goes on to the edge slide.
- **Impact:** the character stops dead where retail slides.
- **Fix and ease:** trivial: "adjusted" only when the sphere was moved.

## 53. A dat with a short run of iterations can't be read

- **Status:** Confirmed by reading `CMostlyConsecutiveIntSet::Serialize` in the 11.4186 code and at 0x671040 in 11.6096, and by tests. Fixed here.
- **ACE:** `Iteration.Unpack` takes every entry of the set for a run: its length, negated, and its first number.
- **Retail:** writes only runs of three or more that way. An iteration alone, or two in a row, are written as they are: `984` after `-982, 1`.
- **Impact:** reading such a dat throws `EndOfStreamException`. Retail leaves one when a patch is cut short, or when the server skips an iteration.
- **Fix and ease:** easy: a number that isn't negative is one iteration. `Iteration.Pack` writes them back the same way.

## 54. A gap below the highest dat iteration is never filled

- **Status:** Confirmed by reading ACE's server and `CLCache::RemovePendingDownload`. Not run.
- **ACE:** `DDDManager.GetMissingIterationsFromClient` returns nothing as soon as a number in the client's set equals the highest iteration, without looking at the rest.
- **Retail:** the client adds an iteration to its set once that iteration's own records are in, so a patch cut short can leave `{1 to 982, 984}`.
- **Impact:** such a client is told at each login that it is missing iterations, is offered none, and never gets the records of 983. ACE itself ends a patch only after the client does, so the gap has to come from another server or from an older dat.
- **Fix and ease:** easy: take the client's iterations out of the full list, and offer what is left.

## 55. The client's interval counter stands still while nothing is sent

- **Status:** Confirmed by reading `PacketController::CheckFlowControlTimers` in the EoR client and in captures A and B, where TimeSyncs are 2 s or 4 s apart and CICMDCommands 110.0 s. Fixed here.
- **ACE:** `ClientProtocol.GetNextUpdateTime` wakes for the next half second only when a header is held back. Several steps are then counted at once.
- **Retail:** runs the send queue every half second, so the counter moves one step at a time.
- **Impact:** about half of an idle client's TimeSyncs and EchoRequests are skipped, and a CICMDCommand can be.
- **Fix and ease:** trivial.

## 56. An out-of-date ephemeral message is delivered

- **Status:** Latent. Confirmed by reading `Indicator::FragIsObsoleteEmphemeral` in the EoR client. Fixed here.
- **ACE:** `FragmentAssembler` takes any ephemeral message, whatever came before it.
- **Retail:** remembers for 5 s the newest stamp of each ephemeral sequence, and drops a fragment with an older one.
- **Impact:** none with ACE, which gives every message its own number. With a server that reuses them, as retail's stamps allow, an older message can arrive after a newer one.
- **Fix and ease:** easy. `FragmentAssembler.Add` takes the time.

## 57. An object that a hidden holder lets go stays undrawn

- **Status:** Confirmed by reading the EoR client (`CPhysicsObj::unset_parent`). Fixed here.
- **ACE:** `PhysicsObj.UnsetParent` takes `Hidden` off the object.
- **Retail:** takes `NoDraw` off, which `set_parent` had put on.
- **Impact:** only for a host that draws from the physics state.
- **Fix and ease:** trivial.

## 58. Game events aren't numbered from 1 after an update of the player's own object

- **Status:** Latent: no ACE code found sends a player an `UpdateObject` (0xF7DB) of their own object. By reading the 11.4186 client, not run. No retail server's answer is known: 7 captures have none.
- **ACE:** `Session.GameEventSequence` starts at 1 when a character enters the world, and only then.
- **Retail:** the client makes the object anew, and counts its events from 1 again (`CObjectMaint::DeleteObject`, `TSRecv::AddEntryBlocking`).
- **Impact:** if ACE sent one, a retail client would hold every later event. Our client takes either count ([RETAIL-BUGS.md](RETAIL-BUGS.md) 22).
- **Fix and ease:** set the sequence back to 1 whenever a player is sent their own `UpdateObject`. The update and the events go in different queues, so events still on their way need care: a retail client that gets one after the update holds it.

## 59. The combat eat and drink motions are read as client commands

- **Status:** Confirmed by the command table in the 11.6096 `acclient.exe` (VA 0x007C8190). Fixed here.
- **ACE:** `MotionCommand` comments out the two combat motions, whose low 16 bits are 0x110 and 0x111, for `PreviousMonster` and `ClosestMonster`.
- **Retail:** reads 0x110 as `CombatEat` (0x10000110) and 0x111 as `CombatDrink` (0x10000111).
- **Impact:** eating or drinking in combat mode shows no animation.
- **Fix and ease:** easy: add both, and map the two numbers to them.


## 60. A client whose unique port is taken fails to connect

- **Status:** Confirmed by reading `ClientNet::InitAddresses` in the 11.4186 code. Fixed here.
- **ACE:** `ClientConnection` binds its local port once.
- **Retail:** with `Net.ComputeUniquePort`, tries the port 256 higher as long as the bind fails.
- **Impact:** a second client on the same PC cannot log in.
- **Fix and ease:** easy: `ClientConnectionOptions.StepLocalPort`.


## 61. The older layouts of a house's access list are refused

- **Status:** Latent. Read in `HAR::UnPack` (11.4186 code). Fixed here.
- **ACE:** `HouseAccess.Read` takes version `0x10000002` only.
- **Retail:** also reads `0x10000001`, without roommates, and a list without a version, whose first number says whether the house is open.
- **Impact:** none with the servers known, which send `0x10000002`.
- **Fix and ease:** easy: `HouseAccess.Read`.

## 62. A refused login is waited out

- **Status:** Latent. Read in `ClientNet::VerifyHeader` and `ClientNet::ProcessOptionalHeader` (11.4186 code). Fixed here.
- **ACE:** `ClientProtocol.Accept` drops everything but a `ConnectRequest` before there is a connection.
- **Retail:** takes a packet without a sequence then too, and ends at once on its `NetError`.
- **Impact:** none with ACE, which refuses a login after its `ConnectRequest`. With a server that refuses before it, the client retried for 40 s and reported only that the login timed out.
- **Fix and ease:** trivial.

## 63. Gameplay options with a property the reader doesn't list fail the description

- **Status:** Latent. Read in `BaseProperty::Serialize` (11.4186 code). Fixed here.
- **ACE:** `GameplayOptionsFormat` knows the types of eleven properties, and fails the whole `PlayerDescription` on any other.
- **Retail:** takes every property's type from the dat files' `MasterProperty`.
- **Impact:** none with the EoR dats. A character with an option that other dats add could not log in.
- **Fix and ease:** easy: `PlayerOptions.GameplayPropertyType`, which the client sets from the dat files. A text with values to put into it (`StringInfo` variables) is still refused; the retail client writes none there.

## 64. The taboo table is read and matched unlike the client's

- **Status:** Latent. Read in `TabooTable::CheckCensors` and `TabooTable::StringMatchesFilter` (11.4186 code). Fixed here.
- **ACE:** `TabooTableEntry` reads a fixed header and one pattern list, `TabooTable.ContainsBadWord` asks the first audience in the table, and a pattern is matched as a regular expression with only its `*` translated.
- **Retail:** reads a table of categories, asks audience 1, and takes every character but `*` literally.
- **Impact:** none with the EoR table. A table with two categories doesn't load, and a pattern with `.`, `(` or `[` bans other words or throws where ACE checks a new character's name.
- **Fix and ease:** easy: `TabooTable` and `TabooTableEntry`.

## 65. Compressed dat records aren't decompressed

- **Status:** Latent. Read in `DiskController::LoadDataEx` and `DiskController::Decompress` (11.4186 code). Fixed here.
- **ACE:** `DatDatabase.GetReaderForFile` ignores the entry's `BitFlags`.
- **Retail:** inflates a record whose flag 1 is set: its length, then a zlib stream.
- **Impact:** none with the EoR dats, which hold no compressed record. One in other dats is unpacked as it lies.
- **Fix and ease:** easy. A record copied to another dat has to stay as it lies (`GetRawReaderForFile`).

## 66. Dat strings are read with the wrong lengths and code page

- **Status:** Latent. Read in `PStringBase<char>::Serialize` and `AC1Legacy::PStringBase<char>::UnPack` (11.4186 code). Fixed here.
- **ACE:** `ReadPString(1)` takes one byte of length, `ReadPString(2)` knows no `0xFFFF`, `BinaryReader.ReadString` reads some strings, and they are decoded as UTF-8.
- **Retail:** a compressed uint32, or a uint16 where `0xFFFF` means a uint32 follows, and Windows-1252.
- **Impact:** none seen with the EoR dats. A string of 128 bytes or more, or a letter above 0x7F, is misread.
- **Fix and ease:** easy: `BinaryReaderExtensions`, `BinaryWriterExtensions` and their callers.

## 67. Several dat records aren't read whole

- **Status:** Confirmed by reading the client (11.4186 `Serialize` of each). Fixed here.
- **ACE:** `StringTableData` takes the table's id for two counts and leaves the variable names, `ActionMapValue` is one byte out and leaves its list, `BaseProperty` reads nothing for a `String`, `BasePropertyDesc` throws on several kinds of default, and reads every minimum and maximum as 4 bytes, `StringInfo` leaves its variables, and `StateDesc` takes one byte for its media count.
- **Impact:** with the EoR dats, an action's toggle type always reads 0. The rest need other dats, which then fail to load.
- **Fix and ease:** medium: the classes named, and `Entity/StringInfoData.cs`.

## 68. Spell formulas of other spell tables are cut or throw

- **Status:** Latent. Read in `SpellFormula::Decrypt` and `SpellFormula::RandomizeVersion1` (11.4186 code). Fixed here.
- **ACE:** `SpellBase.DecryptFormula` cuts a component id over 198 to a byte, `SpellTable.RandomizeVersion1` throws on a formula of fewer than five components, and `RandomizeVersion2` divides by zero for one without its components, as retail does (RETAIL-BUGS 34).
- **Retail:** subtracts the key from all 32 bits, and works on eight slots.
- **Impact:** none with the EoR spells.
- **Fix and ease:** trivial.

## 69. A sound table with tables inside it is misread

- **Status:** Latent. Read in `SoundTableData::UnPack` (11.4186 code). Fixed here.
- **ACE:** `SoundData.Unpack` takes the count of the tables inside an entry and leaves the tables.
- **Retail:** reads each as it reads the entry, to any depth.
- **Impact:** none with the EoR files, which hold none. A table with one is read out of step from there.
- **Fix and ease:** trivial: `SoundData`.

## 70. The portal dat's tables are read by fixed ids

- **Status:** Latent. Read in the `DBObj::GetByEnum` calls (11.4186 code). Fixed here.
- **ACE:** `PortalDatDatabase` reads each table by its `FILE_ID`.
- **Retail:** asks the master map, which the dat's header names, for the id behind the table's enum (group 2, and 11 for the region).
- **Impact:** none with the EoR dats. Dats that list a table under another id are read wrong, and dats without a master map now give empty tables.
- **Fix and ease:** trivial: `PortalDatDatabase`.

## 71. A search for cells keeps those of earlier searches

- **Status:** Confirmed. Read in `CObjCell::find_cell_list`, `CELLARRAY::remove_cell` (11.4186 code). Fixed here.
- **ACE:** `ObjCell.FindCellList` adds to the set it is given, returns before the pruning once it is in a room, and prunes a mover's cells like those of something that stands still.
- **Retail:** empties the set first, prunes only for what stands still (`do_not_load_cells`), by id and with the missing cells, and fills a gap with the last cell.
- **Impact:** a mover is checked against every cell along its path, and a step out of a door loses the land cells. A cell order other than retail's.
- **Fix and ease:** moderate: `CellArray` becomes a list, and its users change.

## 72. The edge of a floor doesn't carry

- **Status:** Confirmed. Read in `CPolygon::check_walkable`, `CPolygon::check_small_walkable` (11.4186 code). Fixed here.
- **ACE:** `Polygon.CheckWalkable` and `CheckSmallWalkable` answer no at the first edge that the centre is beyond, and for any floor that faces down.
- **Retail:** goes on to the corner, which carries when it is within the radius, and refuses only a wall (the angle's absolute value).
- **Impact:** a step down onto the corner of a stair or a ledge is refused.
- **Fix and ease:** trivial.

## 73. Who may enter is asked once in a move

- **Status:** Confirmed. Read in `CObjCell::check_entry_restrictions` (11.4186 code). Fixed here.
- **ACE:** `ObjCell.CheckEntryRestrictions` leaves out the cell where the move begins, and every cell after the first that let the player in (#2891).
- **Retail:** the client asks at every step.
- **Impact:** on a client, somebody shut out of a house while on its land walks on, and a house beside a permitted one is open. What the server should do is ACE's choice.
- **Fix and ease:** trivial, for a client's world alone (`PhysicsWorld.IsServer`). A client that reads land at once must also let a refused arrival wait for the house to be known, as retail's waits for the land.

## 74. Two opposite surfaces don't stop a sphere

- **Status:** Confirmed. Read in `CSphere::slide_sphere` (11.4186 code). Fixed here.
- **ACE:** `Sphere.SlideSphere` answers OK when the surface hit is opposite to the one stood on.
- **Retail:** answers that it collided.
- **Impact:** a mover between a floor and a ceiling takes the step.
- **Fix and ease:** trivial.

## 75. A placement is pushed to the wrong side of a polygon

- **Status:** Confirmed. Read in `CPolygon::adjust_to_placement_poly`, `BSPTREE::placement_insert` (11.4186 code). Fixed here.
- **ACE:** `Polygon.AdjustToPlacementPoly` turns the radius round once when the centre is both in something solid and behind the polygon, and `BspTree.PlacementInsert` keeps the polygon and the doubled radius for the next try.
- **Retail:** turns it round twice, and starts each try with no polygon and the sphere's own radius.
- **Impact:** something placed inside a model is pushed deeper in, or not placed.
- **Fix and ease:** trivial.

## 76. The head slides along a cylinder by the feet's offset

- **Status:** Confirmed. Read in `CCylSphere::intersects_sphere` (11.4186 code). Fixed here.
- **ACE:** `CylSphere.IntersectsSphere` passes the first sphere's offset for the second.
- **Retail:** passes the second's.
- **Impact:** a head that hits the underside of a cylinder is pushed up.
- **Fix and ease:** trivial.

## 77. A step down onto a cylinder doesn't name its cell

- **Status:** Confirmed. Read in `CCylSphere::step_sphere_down` (11.4186 code). Fixed here.
- **ACE:** `CylSphere.StepSphereDown` sets the contact plane without its cell.
- **Retail:** sets both.
- **Impact:** past a landblock's border the next step takes the plane to be 192 m away.
- **Fix and ease:** trivial.

## 78. Parts inside a building's door aren't put in the room

- **Status:** Latent. Read in `CEnvCell::check_building_transit` (11.4186 code). Fixed here.
- **ACE:** `EnvCell.CheckBuildingTransit` for parts takes the side of the portal the wrong way round.
- **Retail:** takes a box that crosses the portal or is on the inner side.
- **Impact:** an object whose box is wholly inside the door isn't in the room, and can be walked through there.
- **Fix and ease:** trivial.

## 79. A turned box is too small

- **Status:** Confirmed. Read in `BBox::LocalToGlobal`, `BBox::LocalToLocal` (11.4186 code). Fixed here.
- **ACE:** `BBox.LocalToGlobal` and `LocalToLocal` start with both corners as they come out of the turn, and never compare the one with the other.
- **Retail:** starts from one corner and grows by the other seven.
- **Impact:** a turned object can be missing from cells it reaches into.
- **Fix and ease:** trivial.

## 80. An object of several parts is listed in cells it doesn't touch

- **Status:** Confirmed. Read in `CLandCell::add_all_outside_cells`, `CPhysicsPart::Always2D` (11.4186 code). Fixed here.
- **ACE:** `LandCell.AddAllOutsideCells` measures from every part in turn and keeps the reach of the one before, throws for a part that is missing, and takes a part that turns to the viewer by its box.
- **Retail:** measures once, from the first part there is, and takes such a part by its sphere.
- **Impact:** needless checks, and with custom models an exception.
- **Fix and ease:** easy: `GfxObj` has to know its levels of detail.

## 81. What stands at a landblock's edge loads the next one

- **Status:** Confirmed. Read in `CLandCell::add_outside_cell` (11.4186 code). Fixed here.
- **ACE:** `LandCell.AddOutsideCell` asks for the cell the usual way, and leaves out one that isn't there.
- **Retail:** looks among the land it holds, and lists a cell that isn't there as missing.
- **Impact:** on a client, one landblock's trees load the next, whose trees load another. A tree at the edge of missing land isn't put in its cells when the land comes.
- **Fix and ease:** easy. Here a mover still loads, because nothing else loads the land around a client without a screen.

## 82. The second sphere of a missile hits

- **Status:** Confirmed. Read in `BSPTREE::find_collisions` (11.4186 code). Fixed here.
- **ACE:** `BspTree.FindCollisions` checks the second sphere of a path-clipped object too.
- **Retail:** checks the first alone.
- **Impact:** a projectile of two spheres stops at a door frame that retail's passes.
- **Fix and ease:** trivial.

## 83. A turn on the spot is no step

- **Status:** Confirmed. Read in `CTransition::validate_transition`, `Frame::is_equal` (11.4186 code). Fixed here.
- **ACE:** `Transition.ValidateTransition` compares the origins alone.
- **Retail:** compares the orientations too.
- **Impact:** a transition that only turns ends as if nothing was done.
- **Fix and ease:** trivial. An update of the object goes on comparing the origins alone, as retail's does.

## 84. A plane's tolerance lies on one side

- **Status:** Confirmed. Read in `Plane::intersect_box`, `Plane::which_side` (11.4186 code). Fixed here.
- **ACE:** `PlaneExtensions.IntersectBox` adds the tolerance to the distance, and compares with the tolerance again.
- **Retail:** has the same tolerance on both sides.
- **Impact:** a box within 0.0004 of a portal can be put on the wrong side.
- **Fix and ease:** trivial.

## 85. The water at the edge of a land cell has another depth

- **Status:** Confirmed. Read in `CLandBlockStruct::calc_water_depth`, 0x532330 in the EoR client (11.4186 code). Fixed here.
- **ACE:** `Landblock.CalcWaterDepth` takes the place modulo 24 m, so the far edge counts as the near one, and a place in the very middle counts to the far side.
- **Retail:** compares with the middle of the cell, which itself counts to the near side.
- **Impact:** the feet sink 0.1 m instead of 0.45 m, or the other way round, exactly at an edge or a middle.
- **Fix and ease:** trivial.

## 86. A cell north of the map counts as one

- **Status:** Latent. Read in `LandDefs::inbound_valid_cellid` (11.4186 code). Fixed here.
- **ACE:** `LandDefs.InboundValidCellId` checks the column alone.
- **Retail:** checks the row too.
- **Impact:** none on the EoR map.
- **Fix and ease:** trivial.

## 87. A door to a room that isn't on the list of visible ones leads nowhere

- **Status:** Latent. Read in `CEnvCell::find_transit_cells`, `CEnvCell::find_visible_child_cell`, `CCellPortal::get_other_cell` (11.4186 code). Fixed here.
- **ACE:** `EnvCell` looks for the cell behind a portal among the visible cells alone, and lists a missing one by the low half of its id.
- **Retail:** looks among all cells it holds, and lists the full id.
- **Impact:** none with the EoR dats. With the wider search `Landblock.GetEnvCell` has to answer null for a room the dat lacks: it makes an empty one, and the search throws on it.
- **Fix and ease:** easy.

## 88. A model without a drawing tree throws

- **Status:** Latent. Read in `CGfxObj::Serialize` (11.4186 code). Fixed here.
- **ACE:** the constructor of `GfxObj` reads the drawing tree's sphere without asking whether there is a tree.
- **Retail:** reads it only when the model has one.
- **Impact:** none with the EoR dats. An invisible barrier in a custom dat throws.
- **Fix and ease:** trivial.

## 89. The client library doesn't follow a server to another

- **Status:** Confirmed by reading both. Fixed here (`ClientServers`), not in ACE.
- **ACE:** `ACE.Networking`'s client reads `Referral`, `ServerSwitch` and `LogonServerAddr` and ignores them.
- **Retail:** keeps a connection per server, logs in to a referred server and moves to it on its switch (`ClientNet::HandleReferral`, `ClientNet::HandleServerSwitch`). Retail captures show 27,587 referrals.
- **Impact:** none against ACE, which runs as one server. A client of a server that splits the world over several can't play there.
- **Fix and ease:** moderate: a class holding a `ClientProtocol` for each server, and small additions to it.

## 90. A turn by a vector goes about the wrong axes

- **Status:** Confirmed. Read in `Frame::grotate` (11.4186 code). Fixed here.
- **ACE:** `AFrame.GRotate` takes the vector's X, Y and Z as yaw, pitch and roll, in the object's own space.
- **Retail:** one turn about the vector, in the space around, and none below 0.0002.
- **Impact:** none for a turn about Z of an object that stands upright, which is every creature's. Anything tilted, or with a spin about another axis, turns another way.
- **Fix and ease:** trivial.

## 91. A weenie's Static flag is never sent

- **Status:** Candidate: the drop is read in ACE's code and seen live on ACE-EoR; whether retail servers sent the flag needs a capture.
- **ACE:** `WorldObject.CalculatedPhysicsState` sets `Static` from the weenie's `PropertyInt.PhysicsState` only when the property has no value. The property reads the physics object and always has one (false before that object exists), so the flag is then cleared and no client gets it.
- **Retail:** the client holds an object made static still: no animation, turning or scripts (`CPhysicsObj::set_active`). Whether retail servers sent it for an object's description isn't known.
- **Impact:** none with the stock world database, where no weenie has the flag. Custom objects meant to stand still animate.
- **Fix and ease:** trivial, once a capture shows that retail servers sent it.

## Checked, no issue

- **Creating a character:** `CharacterCreateInfo.Unpack` in ACE.Server reads the fields in the order the retail client packs them (`ACCharGenResult::CG_Pack`, acclient.c:498309), and leaves the sum at the end unread. The new library writes the sum, and checks it when it reads one. All 12 creates in the captures have 55 skills, which is the count ACE insists on.
- **Deleting a character:** ACE takes the request's number as a place in the list it sent, as the retail client means it: in all 5 deletes in the captures the character at that place is the one the next list marks.
- **Leaving the world:** ACE answers the request with the empty log-off, the character list and the server's name, as retail servers did. Seen live: 6.0 s after the request (2026-11-30).
- **Teleports:** ACE sends the teleport message and one position under the new teleport number. Retail servers sent a second position later; the retail client's answer to the first is the same either way. By reading only.
- **Commands:** the retail client turns a leading `/` into `@` before it sends a command it doesn't know as speech, so ACE checking for `@` alone is right (`ClientCommunicationSystem::OnChatCommand`, acclient.c:426126).

- **Public string updates:** ACE writes the property before the object (`GameMessagePublicUpdatePropertyString`), as retail servers did (captures). The retail client reads the object first (`UIQueueManager::HandleStringUpdateEvents`, acclient.c:393994), so on a retail client the update names an object that doesn't exist and does nothing. That is the 2013 client; whether a later one differs isn't known. ACE can't rename an object for a retail client this way.
- **Position reports:** `GameActionAutonomousPosition` reads the position, the four sequences and the contact byte as retail writes them (`AutonomousPositionPack::Pack`, acclient.c:323934).
- **A channel's echo:** ACE sends the sender's own text back with no name (`GameEventChannelBroadcast`), as retail servers did: 681 of the 701 nameless broadcasts in captures were the client's own text.
- **Appraisals:** `AppraiseInfo`'s writer and its armor, creature, weapon and hook profiles put the parts in the order the retail client reads them, with the same widths (`AppraisalProfile::UnPack`). By reading only.
- **State, parent and refusal:** `GameMessageSetState`, `GameMessageParentEvent` and `GameEventInventoryServerSaveFailed` have the layouts the retail client reads. ACE's states and motion updates from the 2026-11-30 runs read to their last byte; no parent update or refusal has been seen from ACE.
- **Item messages:** ACE's writers for the three item moves, the pickup, the stack size and the integer update have the layouts the retail client reads. By reading only.
- **A blow begun:** ACE sends `GameEventCombatCommenceAttack` only for the blows after an attack's first (`Player_Melee.Attack`, when `subsequent`). Retail servers did the same: in 120 captures there are 525 attacks done and 338 blows begun, and the difference is about the number of attacks asked for (148 melee, plus missile attacks, which weren't counted).
- **A blow landed:** `GameEventAttackerNotification` writes the attack's conditions in eight bytes, where the retail client reads four (`UIQueueManager::ProcessNetBlobData`, case `0x1B1`, acclient.c:394716). Retail servers sent eight too: all 441 of these events in 120 captures end with eight bytes after the critical flag.

- **`0x8000` is a real disconnect.** Retail's `ClientNet::LogOffServer` (acclient.c:371626) sends it when the client logs off: empty, plain checksum, seqID 0, to every connection. A ends with one. ACE's name (`Disconnect`) and handling (end the session) match, and `NetworkManager` routes it to the session by header ID and endpoint. acclient-AI-RE `02-networking.md` §2 says `0x8000` is never sent; that's wrong, because `LogOffServer` builds the header inline without naming `CEmptyHeader`.
- **Resent ConnectResponses:** retail resends every 0.333 s. After the first, ACE's session has left `AuthConnectResponse`, so the rest match nothing and are dropped quietly.
- **Queue 7:** ACE's only message on a queue retail doesn't register, `GameMessageAutonomousPosition`, is never sent (commented out at `Player.cs:686`).
- **Resend checksums:** retail computes the header checksum at send time over the header as sent, flags included (acclient.c:369247; `FlowQueue::TransmitAcks` keeps only the payload checksum). ACE recomputes it the same way after setting `Retransmission`.
- **ServerSwitch:** ACE never sends one (`PacketOutboundServerSwitch` is never constructed). The client then takes its current server from the first ConnectRequest (acclient.c:373306–373309), which is right for one server. Retail servers send one after each world connect, with a rising sequence number (A). The dead class's payload `{0x18, 0}` fits retail's `{dwSeqNo, Type}`; its "server ID" comment is wrong.
- **Fragment blob IDs:** ACE sets `Id = 0x80000000`: ephemeral, ordering type 0, stamp 0. Retail servers mix ephemeral and not, with type 3, their server ID and real stamps (A–C). The client doesn't need them. Every queue 9 blob goes through `HandleOrderingForBlob`, which orders by the `0xF7B0` header in the payload (acclient.c:395454, 395570). Ephemeral dedup (`FragIsObsoleteEmphemeral`) is keyed on the sequence ID, which ACE never reuses, so it drops nothing (issue 56 is for other servers).
- **Flow:** the client ignores Flow it receives (`ClientNet::ProcessOptionalHeader` returns at `0x8000000`, and `SharedNet` has no case), so ACE not sending it has no effect. Retail servers do send it (A–C). ACE ignoring the client's Flow affects only ACE's own pacing.
- **`interval_`:** retail servers advance it every 0.5 s per connection, from 0 (A–C); ACE writes `(ushort)` seconds. The client only checks that it's newer, to decide when to send Flow (acclient.c:372137), and ACE ignores Flow.
- **EchoResponse from a client isn't parsed:** `PacketHeaderOptional.Unpack` has no case for `0x4000000`. Nothing sends one today, because ACE never sends an EchoRequest. If ACE ever does, it has to parse the answer first: the answer comes in a sequenced packet, and one that fails its checksum would be asked for again and again.
- **CICMDCommand:** the client sends `{1, 0}` to port + 1 every 110 s (A–C). ACE accepts and ignores it (`NetworkManager`). What a retail server did with it is unknown.

## Not yet checked

- **`iteration_` on reconnect:** retail servers vary it between connections (1 to 25 in A–C, not always rising); ACE always writes 1. Within a connection the client only needs it to stay the same. But the client ignores a ConnectRequest whose iteration matches a still-live connection to the same server ID (`ClientNet::HandleConnectionRequest`, acclient.c:373248–373253). Whether a retail client can reconnect to ACE while its old connection is live isn't traced.
