# Open divergences from retail (EoR 11.6096)

Known or suspected differences from the retail client that are not settled: they need more study, a comparison in the running retail client, or work that belongs to another area. Nothing here is approved.

- When one is settled, remove its row. If the difference stays, it moves to [INTENDED-DEVIATIONS.md](INTENDED-DEVIATIONS.md), or to [RETAIL-BUGS.md](RETAIL-BUGS.md) when retail's behaviour is a defect.
- Differences in the ported physics and networking code are in [ACE-ISSUES.md](ACE-ISSUES.md) as candidates, such as the longest physics step (40).
- A row says **Fix** when retail's behaviour is known and ours only has to follow, and **Study** when something has to be found out first.

| # | Area | Retail behaviour | Mag-ACClient behaviour | What is left |
|---|------|------------------|------------------------|--------------|
| 2 | **SetOmega hooks** | An animation or script hook sets an object's turning speed (`SetOmegaHook::Execute`), and a static object with a default animation turns by it (`CPhysicsObj::animate_static_object`). | The hook is read and then ignored. | **Study:** how the turning speed combines with the motion table's, and for objects that move, then fix. |
| 3 | **`DXT2` and `DXT4` UI images** | An image that is converted on the CPU goes through D3DX, whose `DXT2` and `DXT4` decoders divide the colours by the alpha (`D3DXDecodeDXT2`). | The colours are taken as they are, so translucent parts of such an image would be darker. No stock image has either format. | **Study:** whether retail's UI images take that path. |
| 1 | **Language told to the server** | The answer to the server's dat check carries the language the client is set to (`Client::GetLanguage`), whose dat it has opened. | Always English, the only language dat we open. | **Study:** how a player sets the language in 11.6096, and whether opening another language's dat is wanted. |
