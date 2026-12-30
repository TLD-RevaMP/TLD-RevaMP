# Wire protocol

`Protocol.Version` in `src/TLDRevamp/Net/Protocol.cs` is the number two players compare when one joins. This file is the
one place that says what each number changed; other documents link here and don't repeat the current number.

## When the number changes

The number changes once between public releases, not with every wire change:

- A wire change on dev adds a line under the top number below.
- If the top number is marked as released, raise it first, once, and start a new section.
- Two dev builds can't join each other anyway: the join check compares the source commit, and a build with local
  changes needs the identical DLL (`Net/BuildCheck.cs`). So the number protects nobody between dev builds.

The public release v0.69.1 carries 28; v0.69.2 and v0.69.3 carry 62; v0.69.4 carries 63; v0.69.5 carries 64; v0.70.0 carries 65; v0.70.1 carries 65; v0.70.2 carries 65; v0.70.3 carries 66; v0.70.4 carries 66; v0.70.5 carries 67; v0.70.6 carries 67. The numbers from 29 to 61 were raised on dev, one per
change, before this rule.

## History

## 67

Released in v0.70.5. Released in v0.70.6 too, unchanged.

- Welcome ends with the options the host's add-on landscape was made with, after its id: str, null for none
  (`TerrainSource.WorldOptions`). A joiner takes them before the host's world loads here (`TerrainApi.HostOptions`), so
  its land is made from the host's choices and not from its own settings

## 66

Released in v0.70.3. Released in v0.70.4 too, unchanged.

- Welcome ends with the host's add-on landscape after the terrain mode byte: str, the id of `TerrainApi.Current` (""
  for none). A joiner takes it before the host's world loads here (`TerrainApi.HostSource`), so an add-on terrain's world
  is the host's

## 65

Released in v0.70.0. Released in v0.70.1 too, unchanged. Released in v0.70.2 too, unchanged.

- Reject (3) ends with the join-error code and its facts after the reason and the reject code: str code (`MP-VERSION`, ...),
  varint n, n x (str key, str value). The reason is the whole message for an older joiner; a joiner with the catalog shows
  the message from its own `JoinErrors`. An older host's Reject (nothing appended) is read back from its text
  (`JoinErrors.FromLegacy`)
- Hello ends with the joiner's mods for mod sync, after the TLD Loader list: u8 format (2), varint n (at most 1024),
  n x (u8 kind: 0 BepInEx plugin, 1 TLD Loader mod, str id, str version, str DLL sha256). RevaMP's own folder is never in it
- ModsNeeded (81) carries mod sync's list instead of identities and problem lines: u8 format (2), str host, varint n
  (at most 256), n x (str id, str name, str version, u8 kind, u8 side, str source: `catalog`, `none` or an https mirror
  list, varint files, files x (str path, str sha256, u64 size)) (`Net/ModSync.cs`): every mod the host runs, all of
  which must match (`ModSync.StrictPlugins`, on; off, for tests, only the multiplayer API's mods and TLD Loader mods per
  LoaderModsMustMatch count, and only those and the catalog's plugins are sent). The joiner's prompt downloads only
  from the stated sources, never from the host; a file with no source is named (path, version, size, hash) for the
  joiner to get from the host

## 64

Released in v0.69.5.

- ModData (116): a mod's own bytes on one of the game's objects (`MpApi.SetObjectData`, API 7): u32 net, varint group member, str mod id, varint n, n bytes (none: cleared). From the group's owner; the server keeps it per member and sends it to a later player before the group's Add, so the member is built with it (`Net/ObjectData.cs`)
- a car copy's wheel stream (State) and CarTune carry up to 64 wheels (were 16): a car editor's added axles; CarTune up to 8192 bytes
- a siphon hose's states carry the pose of its item, the middle body B2; as a dead body's do, they carried its first limb's, the B0 end. Its limbs' poses follow as before (`Entities.Hoses`, `Entities.Bandwidth`)
- a drain through a siphon hose out of another player's tank is sent to that player as an edit, like a pour

## 63

Released in v0.69.4.

- the session's Hardcore switch appended to the settings snapshot, after the voice byte (`SessionSettingsSnapshot.Hardcore`)
- replayed mod edits (`SharedType.ReplayEdits`, API 6): ModEdited (114) carries an edit the owner accepted to every copy, with the record's version, the edit's time and a hash of the owner's record; ModResync (115) asks for the whole record (from the host to the owner it ends with a kind: send your record, or the history a new owner asked for ends here). ModRecord and ModAdd end with the record's version (u32) (`Net/EditChain.cs`)
- an attach pose (and the place repair's glued poses) is relative to what the attach record names: the item it is on, or the building; a door, hood or lid it hangs on; on the ground the point itself. It was the point's parent, which a copy makes anew under another collider (`EntityAttachments.AttachFrame`)

## 62

Released in v0.69.2; unchanged in v0.69.3.

- ModsNeeded (81) lists required API mods and problems before Reject. Host file transfers (81–83) are retired; joiners install matching hashes from the live catalog.

## 61

- Hello ends with the joiner's TLD Loader mods (id, name, version, DLL sha256 each); the host refuses other ones (`Net/LoaderModCheck`, config Mods.LoaderModsMustMatch)
- CarTune (113): a car's tuning (final drive, gear ratios, wheel positions, suspension travel, which wheels drive and steer) from its owner, kept by the server and sent with the car to later players (`Entities.CarTune`)
- Hello ends with the joiner's game data hash and its list of other mods' patches on the world generators (`WorldCheck`); the host refuses a different game, other data files or other generator patches
- a glued member's place in the census rows, its pose on request
- a Record can end with the ids of what came back from a Restore
- a Refetch can end with a byte: the asker still has the part's car and needs the part itself
- a breakable's number in BreakHit and BreakFx counts the unbroken ones
- a BreakFx ends with a byte: keep this break for whoever gets the object later, and this is such a replay
- the world clock (97) ends with the host's world total (f64) and a sleeping player's cloud curve (f32, -1: nobody); a SleepSync (38) ends with the sleeper's curve (`Fixes.CloudClock`)

## 60

- the census ask can end with the copy's position (six bytes, PlaceDigest), the owner sends a state again when the copy is elsewhere

## 59

- an Edit can end with the tanks' changes, a pour on a copy adds to what the owner has

## 58

- CensusRepair (63), a copy names what still differs from its owner and the owner sends it again; the census covers every object near a player

## 57

- a part unbolted from a member carried away from its group (a tyre on a wheel off a wreck) is named by the carrier's slot: PartOff and PartDetached can end with the carrier net and slot

## 56

- the engine block of State can carry the owner's engine temperature (flag 8, i16 tenths of a degree after rpm): car copies show the gauge, temp lamp and coolant steam

## 55

- voice to everyone (the codec byte's top bit, Voice.ToEveryone) and the session's voice setting appended to the settings snapshot (VoiceEveryone)

## 54

- the ragdoll block has a mode (Frame / Key / Delta): only the limbs that moved since a Key

## 53

- claim reasons ItemNear and ItemContact (a moving item takes the still loose item it is about to hit, Entities.ItemPush)

## 52

- the terrain byte in Welcome can be OldTerrain (2), the 2023 world

## 51

- the host's terrain mode (Crossroads / MainRoadOnly) rides in Welcome as the LAST byte, so the protocol 50 settings snapshot keeps its place

## 50

- validated host-owned SessionSettings (111) in Welcome and on change: TPA, join placement and session-only developer policy

## 49

- State flag 128 appends a held item's right-hand-target-relative root pose after frame/lock fields (3 x i16 millimetres, +/-2 m per axis, smallest-three rotation; 13 bytes); car signals carry the owner's steer (copies turn the cabin steering wheel)

## 48

- live building usables use 93 net=0 plus POI address and quantized float values; reliable 52 appends sequence and session stamp

## 47

- mark requests and broadcasts (92) append up to 16 marked net ids

## 46

- live object comparison request/query/answer/row/roster (105-109), numeric snapshots and recent event codes; join manifest/end marker moves to 110

## 45

- Ready optionally carries join position and requests the initial-object manifest/end marker (105)

## 44

- Claim drops the pickup epoch/clock extension and State drops held-release flag 128

## 43

- world-pose physlocks carry their mount address for takeover

## 42

- Claim producer byte and explicit reliable held release in State flag 128

## 41

- pickup Claim carries epoch and owner pose-clock fence; host-authenticated renamer index appended to relayed mark renames (104)

## 40

- stable UTC session date in Welcome, 500-character mark notes, authenticated mark origin in message 92, reliable note renames (104: sid, momentSt, origin, note)

## 39

- RabbitState (90) is a reliable change snapshot with owner epoch and centimetre global target (was relative floats); CompactState (98) also carries live upright ground animals, unchanged format; explicit physlock state, parent frame and container reference

## 38

- owner-routed trailer hitches and acknowledged frozen transfers (99-103), riding poses carry vehicle epoch, frame and owner-clock sample (Pose/OtherPose), attach pose carries its exact moving frame and point offset; live usables use registered save order

## 37

- compact flyer poses (98)

## 36

- source commit/dirty/DLL identity in Hello

## 35

- stamped world anchors (97), SleepSync and radio session timestamps/rates

## 34

- a non-owner's hand on a car's ignition key (Entities.IgnitionKey, 96), a car's blood washed off in an edit (KindBlood)

## 33

- reciprocal opt-in mark/report sharing (60/61, 94/95)

## 32

- live item usables (93), session-clock fences in Edit/Resync

## 31

- an attach carries the attached object's pose in its point's parent frame

## 30

- telemetry session id and initial host clock in Welcome; synchronized /mark (TelemetryMarks, message 92), ReportAsk moment and ReportChunk mark flag

## 29

- the teleport request's go message carries the height (Tpa.GoMsg)

## 28

- mod API 2 (state records with interest, the far store, session-wide settings: Net/ModObjects.cs)

## 27

- rabbits (Entities.Rabbits: their state and sounds, bites on remote players, a bite's breaks summed)

## 26

- other mods' objects and events (Net/ModObjects.cs), the mod list in Hello (24: the hit check, 0.66.9; 25: per-player saves, 0.67.0)

## 23

- players standing on a shared car ride in its frame (Entities.Footing)

## 22

- held items in a seated player's car travel in its frame (Entities.Carried)

## 21

- joiners placed next to the host (SpotReq/JoinSpot)

## 20

- the sender's clock in player states (bodies interpolated, RemotePlayers)

## 19

- the old owner's last state goes to the new one (Entities.HandoverState)

## 18

- only the owner deletes a shared object; a lost copy is fetched again (Entities.Refetch); hum and pee in poses (PlayerActs); held flag in states, cargo claims (Entities.Cargo)

## 17

- password in Hello, reject codes, kick, chat, voice (Net/Session.cs, Net/Voice.cs)

## 16

- players' footsteps, burps, farts (Entities.PlayerSound)

## 15

- the host's sandstorms (Entities.StormSync)

## 14

- limbs of bodies in states (EntityHealthRules.Ragdoll)

## 13

- the host's physics-lock setting (Entities.PhysLockSync)

## 12

- car signals in states (EntityCarSignals.CarSignals)

## 11

- radio stations follow the host (Entities.RadioSync)

## 10

- pushing other players' objects (Entities.PushIn)

## 9

- wheel travel as a fraction of the suspension

## 8

- compact car states (Entities.StateCodec), batched relays
