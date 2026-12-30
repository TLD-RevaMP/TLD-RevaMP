# How a save loads without moving anything

What RevaMP does, step by step, from the moment a save starts loading until everything in it is let go. Solo and
hosting work the same way (a host's world loads as a solo world and the session starts after). A player who joins
someone else's world has its own hold (`Net/JoinLoading`): their items are copies the host moves.

## The steps

0. **The picture.** The game's own "Loading" picture stays up from the click until step 5 has settled
   ([LoadScreen](../src/TLDRevamp/Fixes/GameBugs/LoadScreen.cs)), with its black background made solid. Until it goes:
   - the player is held and takes no damage, no key or button does anything, sound is paused;
   - the ground is built on nearly all processor threads instead of a quarter of them
     ([AsyncTerrain](../src/TLDRevamp/Fixes/Performance/AsyncTerrain.cs)), so the picture is up for as short as possible.
     The tiles themselves are the same.
1. **Placing.** The game keeps a save's items as records and places those near the player (within 1 km). Each item is
   placed frozen (kinematic: physics doesn't move it). RevaMP spreads the placing over frames
   ([FarItemLookup](../src/TLDRevamp/Fixes/Performance/FarItemLookup.cs)) so that driving into an area doesn't hitch.
   While a world loads, the spreading goes faster (25 ms a frame), since the player is waiting anyway.
2. **The hold.** From the world's first frame ([LoadFreeze](../src/TLDRevamp/Fixes/GameBugs/LoadFreeze.cs)):
   - nothing is let go;
   - anything that moves anyway (a trailer's coupling, a door) is frozen too;
   - the player is held until there is ground under their feet
     ([LoadGroundHold](../src/TLDRevamp/Fixes/GameBugs/LoadGroundHold.cs)).
3. **Waiting for the world.** The hold ends when all of these are true:
   - the ground, the roads and the buildings around are made;
   - every item around the player is placed (the queue in step 1 is empty);
   - the game has placed what is around twice;
   - the player stands on something;
   - every car and trailer near the player has ground under it.

   That is at least 2 s after the first frame. It waits as long as something still comes (a building spot settled counts too: a building shows only when all spots
   around it are): given up 30 s after the last
   change, and after 180 s in any case ([LoadWait](../src/TLDRevamp/Fixes/GameBugs/LoadWait.cs); without the picture,
   behind the main menu, 30 s).

   Then what an earlier session lost comes back: a thing the save has more than 20 m under the ground, with no floor or
   cave under it, is put on the surface.
4. **Containers.** Just before the end, every basket, glovebox, rack and trunk that holds what is put in it (Settings:
   physics lock) takes in what lies in it, the game's own store
   ([SpreadContainers](../src/TLDRevamp/Fixes/GameBugs/SpreadContainers.cs)). What is stored has no physics of its own
   and rides with its container.
5. **The release.** Everything is let go in the same frame, a car and the trailer hitched to it together. For 1.5 s
   nothing may go faster than 3 m/s, and whatever was saved a little inside something eases out instead of being
   thrown.
6. **Item by item.** An item is only let go when what it stands on is there
   ([UnfreezeOnGround](../src/TLDRevamp/Fixes/GameBugs/UnfreezeOnGround.cs)):
   - something solid has to be close under it;
   - a building floor that is still being made doesn't count, and neither does another item that is itself still frozen;
   - while the queue in step 1 still has items to place, nothing is let go at all.

   An item that waits more than 2 minutes is let go anyway.
7. **At rest stays at rest.** An item that lay still when it was saved, with something solid touching its underside,
   comes back asleep and doesn't start to roll or slide by itself
   ([RestAsleep](../src/TLDRevamp/Fixes/GameBugs/RestAsleep.cs)).
   - This only happens at a load: during the hold and for 10 s after it, never in normal play.
   - If something wakes it in those 10 s while it is still slow and in place, it is put back to sleep. On a slower
     machine the terrain under it is still being refined at that point.
   - It moves as soon as anything really touches it.
   - Cars, and anything on wheels or joints, settle normally.
   - An item saved in the air falls as before.
8. **Afterwards.** Something that still falls through the world is put back on the surface
   ([FallRescue](../src/TLDRevamp/Fixes/GameBugs/FallRescue.cs)),
   also what lies too deep for the game to place it at all.
9. **The player.** Once the world and the save's things are there and nothing is near under the player's feet, no more
   ground is coming. A player saved in the air is let go, one saved under the ground (the save was made with another
   landscape) is put on the surface ([LoadGroundHold](../src/TLDRevamp/Fixes/GameBugs/LoadGroundHold.cs)).

## What went wrong before (2026-12-19)

The placing in step 1 was spread over frames since 0.69.1, but the hold in step 2 (from 0.69.2) didn't wait for it.
On a slower machine, Volkan's 12-18 world was still placing items 13 s after the hold ended at 2.5-5 s:

- a car was let go before its wheels and moved 22 cm when they came;
- a sausage in it moved 21 cm;
- a basket's contents that came after the basket lay loose until the basket's next look (issue #53).

The same spreading made a save made sitting in a car load with the player standing (issue #54: the game seats the
player only in the first frame, and only if the car is placed by then).

## Checking it

The dev build's bridge command `loadaudit` lists every saved item of the last load:

- when it appeared and whether it was frozen from then on;
- when it was let go, and when a container stored it;
- how far it moved, measured in the frame of what it rests on, so a car settling on its springs doesn't count against
  what it carries.

The fixes have runtime switches for A/B runs:

- `LoadFreeze.WaitForPlacing`
- `UnfreezeOnGround.WaitForPlacing`
- `SpreadContainers.Enabled`
- `RestAsleep.Enabled`

What the game itself moves at every load, whatever RevaMP does:

- broken-glass pieces scatter again at random when they are placed (`gibscript`);
- living rabbits walk.
