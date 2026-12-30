# What RevaMP changes in the game

Everything RevaMP changes in the game itself, apart from multiplayer (`src/TLDRevamp/Net/`), is in
`src/TLDRevamp/Fixes/`, one folder for each kind of change. Every file there is listed below with one line on what it
does; the file's own comment says why, with what was measured. `tools/unit/FixesListTest` checks that this list and
the folders match.

| Folder | What goes in it |
| --- | --- |
| `GameBugs/` | The game does something wrong (an error, a lost item, a crash, something that falls through the world, content the beta has but never starts) and RevaMP makes it do the right thing. Always on, no setting. |
| `Performance/` | The same game for less work: frame time, hitches, garbage. Trade-offs that change the picture say so and have a row in Settings → Revamp. |
| `Features/` | Things the game doesn't have: settings, driving assists, the further terrain. |
| `SameWorld/` | The world comes out the same for every player and every visit, whatever order it was reached in. Needed for multiplayer, on for everyone. |
| `VR/` | The game's VR code, made safe to use (issue #41). |

How the load fixes work together, from the first frame of a save to the last item let go:
[LOAD-PROTECTION.md](LOAD-PROTECTION.md).

`GamePatch.cs` stays at the top: the runtime call-site swap that many of the fixes use.

All of them keep the namespace `TLDRevamp.Fixes`, whatever their folder, so bridge paths (`get TLDRevamp.Fixes.X.Y`)
and `Switches.cs` don't depend on where a file is. A new fix goes in the folder of its kind and gets a line here.

## GameBugs

| File | What it fixes |
| --- | --- |
| [BlankPlates](../src/TLDRevamp/Fixes/GameBugs/BlankPlates.cs) | Licence plates saved before they rolled a number loaded with no text for good |
| [AxisRelease](../src/TLDRevamp/Fixes/GameBugs/AxisRelease.cs) | Letting go of a controller trigger or stick was read as pressing it (crouch stayed on) |
| [CarDepenetration](../src/TLDRevamp/Fixes/GameBugs/CarDepenetration.cs) | Something lying inside a car (a fallen-off gauge, a corpse) threw the car out of it, up to 270 m |
| [BallHitch](../src/TLDRevamp/Fixes/GameBugs/BallHitch.cs) | A hitched trailer stretched off its car and let go under load (the game hangs it on a 10 kg drawbar) |
| [BallHitchRiders](../src/TLDRevamp/Fixes/GameBugs/BallHitchRiders.cs) | Its list of carried bodies (a loaded car and its parts) moved with the trailer on snap-back |
| [BodyCargo](../src/TLDRevamp/Fixes/GameBugs/BodyCargo.cs) | A body carried in a car stayed part of the car after it was taken out |
| [CarTieDown](../src/TLDRevamp/Fixes/GameBugs/CarTieDown.cs) | A car carried on a transporter or trailer fell off when the carrier tipped |
| [CrashJolt](../src/TLDRevamp/Fixes/GameBugs/CrashJolt.cs) | A body pushed out of a car (a corpse loaded into it) counted as a crash: parts off, the driver dead with no impact |
| [CrashJoltRules](../src/TLDRevamp/Fixes/GameBugs/CrashJoltRules.cs) | Its rule, without Unity, for the unit test |
| [DistanceDriven](../src/TLDRevamp/Fixes/GameBugs/DistanceDriven.cs) | The distance driven stopped counting right after a few thousand km |
| [DetachUnattached](../src/TLDRevamp/Fixes/GameBugs/DetachUnattached.cs) | Taking off a rigid mount that was never put on threw (finished food, mount mods) |
| [EmptyAmmoSave](../src/TLDRevamp/Fixes/GameBugs/EmptyAmmoSave.cs) | An emptied cigarette pack came back full after a load |
| [EmptyTankLoad](../src/TLDRevamp/Fixes/GameBugs/EmptyTankLoad.cs) | An emptied container came back full after streaming in or reloading |
| [EmptyTankPercent](../src/TLDRevamp/Fixes/GameBugs/EmptyTankPercent.cs) | The share of a fluid in an empty tank was not a number (an engine dry of oil passed it on to the wheels) |
| [FallRescue](../src/TLDRevamp/Fixes/GameBugs/FallRescue.cs) | Things that fell through the world come back up, also what an older save has deep under the ground |
| [FluidTypeGuard](../src/TLDRevamp/Fixes/GameBugs/FluidTypeGuard.cs) | A tank with an unknown fluid type threw every frame |
| [FrameRateForces](../src/TLDRevamp/Fixes/GameBugs/FrameRateForces.cs) | A bike's balance, pushing any vehicle by its push grip and the sled's drive were stronger the higher the frame rate |
| [FreeAttachPoints](../src/TLDRevamp/Fixes/GameBugs/FreeAttachPoints.cs) | Unparented mounted items were put back kilometres away after every origin shift |
| [FreeCursorScreens](../src/TLDRevamp/Fixes/GameBugs/FreeCursorScreens.cs) | The cursor snapped back to the centre on RevaMP's own screens over the world |
| [FrozenCreatures](../src/TLDRevamp/Fixes/GameBugs/FrozenCreatures.cs) | Frozen rabbits set velocity on kinematic bodies (log spam) |
| [FrozenFlyers](../src/TLDRevamp/Fixes/GameBugs/FrozenFlyers.cs) | Frozen bats did the same |
| [HandLayersAfterVr](../src/TLDRevamp/Fixes/GameBugs/HandLayersAfterVr.cs) | The VR switch put a held item's switch collider back on a layer the car body hits |
| [HeldCapCollision](../src/TLDRevamp/Fixes/GameBugs/HeldCapCollision.cs) | A carried item's fuel or oil cap kept its collision with collision toggled off |
| [HitchedTrailerStart](../src/TLDRevamp/Fixes/GameBugs/HitchedTrailerStart.cs) | A trailer saved hitched loaded with no lights and a parked trailer's centre of mass |
| [LoadFreeze](../src/TLDRevamp/Fixes/GameBugs/LoadFreeze.cs) | Everything stays frozen while a save loads, until every saved item around is placed (hitched trailers blew apart, cars were let go before their wheels) |
| [LoadGroundHold](../src/TLDRevamp/Fixes/GameBugs/LoadGroundHold.cs) | The player fell through ground that was still being made on load |
| [LoadScreen](../src/TLDRevamp/Fixes/GameBugs/LoadScreen.cs) | The game dropped its "Loading" picture while the world was still being made: it stays up, the player and the world held, until everything around is there ([LoadWait](../src/TLDRevamp/Fixes/GameBugs/LoadWait.cs): how long at most) |
| [SpreadContainers](../src/TLDRevamp/Fixes/GameBugs/SpreadContainers.cs) | Items in a basket or glovebox moved out of place at load (placed after the container stopped looking) |
| [MainDisplayMove](../src/TLDRevamp/Fixes/GameBugs/MainDisplayMove.cs) | Choosing another Main display left the game's screen black and the menus unclickable on the new one |
| [MissingTrailerSlot](../src/TLDRevamp/Fixes/GameBugs/MissingTrailerSlot.cs) | A trailer saved on a removed mod's hitch was welded to the car |
| [PedalPreview](../src/TLDRevamp/Fixes/GameBugs/PedalPreview.cs) | The steering wheel settings measured brake, clutch and handbrake by the gas pedal's maximum |
| [TerrainGrassOff](../src/TLDRevamp/Fixes/GameBugs/TerrainGrassOff.cs) | The Grass setting off left the grass on grassland terrain (only the first of a tile's two materials was swapped) |
| [OdometerSave](../src/TLDRevamp/Fixes/GameBugs/OdometerSave.cs) | A car's odometer and trip meter were saved empty and read 0 after every load |
| [PendingBuildings](../src/TLDRevamp/Fixes/GameBugs/PendingBuildings.cs) | Is a building still to come here (for UnfreezeOnGround) |
| [PlaceWithParts](../src/TLDRevamp/Fixes/GameBugs/PlaceWithParts.cs) | A car placed from the far store came back without parts stored elsewhere |
| [PoiItemsStore](../src/TLDRevamp/Fixes/GameBugs/PoiItemsStore.cs) | Items in a building's sockets were destroyed unsaved when the building streamed out |
| [RabbitDirection](../src/TLDRevamp/Fixes/GameBugs/RabbitDirection.cs) | Rabbits took their falling speed for their sideways one (off by default: they get harder to catch) |
| [RabbitHitboxes](../src/TLDRevamp/Fixes/GameBugs/RabbitHitboxes.cs) | A car that hits a running rabbit from behind stops dead on its hitboxes, and the rabbit lives |
| [Rabbits](../src/TLDRevamp/Fixes/GameBugs/Rabbits.cs) | The beta has rabbits and their spawner, but nothing starts it |
| [RevolverCylinder](../src/TLDRevamp/Fixes/GameBugs/RevolverCylinder.cs) | A revolver put away while its cylinder turned was jammed for good |
| [Sandstorms](../src/TLDRevamp/Fixes/GameBugs/Sandstorms.cs) | The beta has sandstorms, but no spawner in the world |
| [ResolutionKept](../src/TLDRevamp/Fixes/GameBugs/ResolutionKept.cs) | With an unusual window size, changing any setting saved the smallest resolution |
| [RestAsleep](../src/TLDRevamp/Fixes/GameBugs/RestAsleep.cs) | What lay still when saved (a barrel on a slope) rolled off at every load: it comes back asleep |
| [SaveBlankName](../src/TLDRevamp/Fixes/GameBugs/SaveBlankName.cs) | Saving after deleting a save wrote a save with no name |
| [SafeSave](../src/TLDRevamp/Fixes/GameBugs/SafeSave.cs) | An interrupted save (a crash, a full disk) destroyed the one before it, and the screen said "saved" |
| [SafeSaveFile](../src/TLDRevamp/Fixes/GameBugs/SafeSaveFile.cs) | Its file swap, without Unity, for the unit test |
| [SaveListNames](../src/TLDRevamp/Fixes/GameBugs/SaveListNames.cs) | Which files are saves, by the game's naming (for SaveListSideFiles) |
| [SaveListSideFiles](../src/TLDRevamp/Fixes/GameBugs/SaveListSideFiles.cs) | RevaMP's side files showed up as extra saves |
| [SceneryReturn](../src/TLDRevamp/Fixes/GameBugs/SceneryReturn.cs) | Rocks and trees stayed away where a player turned back to an area just left |
| [SeatedLoad](../src/TLDRevamp/Fixes/GameBugs/SeatedLoad.cs) | A save made sitting in a car loaded at times with the player standing (issue #54) |
| [TakenAsStored](../src/TLDRevamp/Fixes/GameBugs/TakenAsStored.cs) | Inventory items invisible and stuck in the hand after loading a save made in or beside a car (issue #58) |
| [ExitGuard](../src/TLDRevamp/Fixes/GameBugs/ExitGuard.cs) | The game hung at times when quitting, its window on top of everything (issue #59): ended by Windows after 8 s |
| [SharedPhysicMaterials](../src/TLDRevamp/Fixes/GameBugs/SharedPhysicMaterials.cs) | The game ran out of physics materials and crashed |
| [SliceGuard](../src/TLDRevamp/Fixes/GameBugs/SliceGuard.cs) | A tank explosion stopped halfway when slicing a mesh threw |
| [SlotOwnerSave](../src/TLDRevamp/Fixes/GameBugs/SlotOwnerSave.cs) | Parts on a slot outside its owner (Bus01's rear wheels) loaded hanging in the air |
| [SpawnMenuGaps](../src/TLDRevamp/Fixes/GameBugs/SpawnMenuGaps.cs) | The dev menu made thousands of error buttons for empty item numbers |
| [StartCarAfterLoad](../src/TLDRevamp/Fixes/GameBugs/StartCarAfterLoad.cs) | After loading a save, the next new game started with that save's car, not a random one |
| [StartHouseKept](../src/TLDRevamp/Fixes/GameBugs/StartHouseKept.cs) | With a short draw distance the start house was removed and made again as a new world began |
| [StreamRace](../src/TLDRevamp/Fixes/GameBugs/StreamRace.cs) | An item stored and placed in the same streaming pass lost its record |
| [TerrainRestartKeep](../src/TLDRevamp/Fixes/GameBugs/TerrainRestartKeep.cs) | Changing the draw distance dropped the player through the ground |
| [TrailerCreep](../src/TLDRevamp/Fixes/GameBugs/TrailerCreep.cs) | An unhitched trailer slowly rolled away |
| [Trailers](../src/TLDRevamp/Fixes/GameBugs/Trailers.cs) | A trailer's drawbar couldn't be hitched in the beta |
| [TrailerTongue](../src/TLDRevamp/Fixes/GameBugs/TrailerTongue.cs) | The car trailer pulled the car's hitch down |
| [UnfreezeOnGround](../src/TLDRevamp/Fixes/GameBugs/UnfreezeOnGround.cs) | Items were unfrozen before anything was under them and fell through |
| [WeakTableGuard](../src/TLDRevamp/Fixes/GameBugs/WeakTableGuard.cs) | The game's C# runtime could free the notes that fixes and mods keep about living objects (Unity bug UUM-54316): errors in every frame after starting another world |
| [WheelInertia](../src/TLDRevamp/Fixes/GameBugs/WheelInertia.cs) | The IFA's wheels fought each other and it drove badly |
| [WornDestroyed](../src/TLDRevamp/Fixes/GameBugs/WornDestroyed.cs) | A worn item destroyed on the player threw twice every frame |

## Performance

| File | What it saves |
| --- | --- |
| [AiRaycastNoAlloc](../src/TLDRevamp/Fixes/Performance/AiRaycastNoAlloc.cs) | AI characters' rays without garbage |
| [AlignNearestRoad](../src/TLDRevamp/Fixes/Performance/AlignNearestRoad.cs) | A building's nearest road without generating every road around it |
| [AsyncTerrain](../src/TLDRevamp/Fixes/Performance/AsyncTerrain.cs) | Terrain tiles built on worker threads: as many at once as a quarter of the processor's threads (1 to 4; [AsyncTerrainLimits](../src/TLDRevamp/Fixes/Performance/AsyncTerrainLimits.cs)), so on a small processor they don't keep the game's own threads waiting. In an add-on's landscape the worker also answers whether the tile is grass, which held the main thread up 70-150 ms a tile in a Biomes world |
| [AxisLabelCache](../src/TLDRevamp/Fixes/Performance/AxisLabelCache.cs) | Controller calibration labels without formatting every frame |
| [CrosshairIcons](../src/TLDRevamp/Fixes/Performance/CrosshairIcons.cs) | The crosshair icons switched once a frame at most, so the interface isn't rebuilt for nothing |
| [BakedRoads](../src/TLDRevamp/Fixes/Performance/BakedRoads.cs) | Road pieces drawn from their baked shape, not skinned every frame |
| [BinocularLensCamera](../src/TLDRevamp/Fixes/Performance/BinocularLensCamera.cs) | Binocular lens cameras off while no lens is visible |
| [ChunksNeededInPlace](../src/TLDRevamp/Fixes/Performance/ChunksNeededInPlace.cs) | The needed-chunks list without a new sorted list per call |
| [CustomRadioScan](../src/TLDRevamp/Fixes/Performance/CustomRadioScan.cs) | The custom radio's folder read from the disk every 5 s at most, not every frame |
| [DotChunkMemo](../src/TLDRevamp/Fixes/Performance/DotChunkMemo.cs) | Road dot chunks kept instead of rebuilt every frame |
| [FarItemLookup](../src/TLDRevamp/Fixes/Performance/FarItemLookup.cs) | Far-store lookups by index, not a linear search per item |
| [FastNoise](../src/TLDRevamp/Fixes/Performance/FastNoise.cs) | The game's simplex noise, same results, faster |
| [FastRandom](../src/TLDRevamp/Fixes/Performance/FastRandom.cs) | A seeded random's first number without allocating |
| [GrassCameraThrottle](../src/TLDRevamp/Fixes/Performance/GrassCameraThrottle.cs) | The grass displacement camera renders less often |
| [HandsCameraIdle](../src/TLDRevamp/Fixes/Performance/HandsCameraIdle.cs) | The full-screen camera that draws only the VR hands off outside VR and stereo 3D |
| [HelpTextCache](../src/TLDRevamp/Fixes/Performance/HelpTextCache.cs) | Car help texts built once, not every frame |
| [IdleCarParticles](../src/TLDRevamp/Fixes/Performance/IdleCarParticles.cs) | Idle cars' smoke, steam and dust paused |
| [IdlePourPause](../src/TLDRevamp/Fixes/Performance/IdlePourPause.cs) | Containers' idle pour particles paused |
| [IdleSyncLoop](../src/TLDRevamp/Fixes/Performance/IdleSyncLoop.cs) | The game's own multiplayer loop no longer walks every item while it isn't connected |
| [IdleTextureStreaming](../src/TLDRevamp/Fixes/Performance/IdleTextureStreaming.cs) | Texture streaming off while nothing streams |
| [ImpactSoundLimiter](../src/TLDRevamp/Fixes/Performance/ImpactSoundLimiter.cs) | At most a few new impact sounds a frame when many items collide |
| [InvisibleMotionBlur](../src/TLDRevamp/Fixes/Performance/InvisibleMotionBlur.cs) | Motion blur skipped at low speed, where it barely shows (only a very fast turn of the view loses a smear) |
| [ItemSpawnSpread](../src/TLDRevamp/Fixes/Performance/ItemSpawnSpread.cs) | A building's items spawned over several frames |
| [KeyNameCache](../src/TLDRevamp/Fixes/Performance/KeyNameCache.cs) | Key binding names cached |
| [LookRayNoAlloc](../src/TLDRevamp/Fixes/Performance/LookRayNoAlloc.cs) | The look ray without garbage |
| [MirrorThrottle](../src/TLDRevamp/Fixes/Performance/MirrorThrottle.cs) | Car mirrors render less often, and without working out the sun's shadows again for each mirror |
| [ObjGenFast](../src/TLDRevamp/Fixes/Performance/ObjGenFast.cs) | Scenery generation without two randoms per grid cell |
| [ObjPlaceInPlace](../src/TLDRevamp/Fixes/Performance/ObjPlaceInPlace.cs) | Scenery placement order without new lists every frame |
| [OutfitDistanceNoAlloc](../src/TLDRevamp/Fixes/Performance/OutfitDistanceNoAlloc.cs) | The player model's shader distance without garbage |
| [ParallelRoadGen](../src/TLDRevamp/Fixes/Performance/ParallelRoadGen.cs) | Many road generations at once on worker threads |
| [ParkedCarSleep](../src/TLDRevamp/Fixes/Performance/ParkedCarSleep.cs) | Parked cars can sleep again |
| [PartConditionIdle](../src/TLDRevamp/Fixes/Performance/PartConditionIdle.cs) | Idle part-condition scripts don't run |
| [PictureLeaks](../src/TLDRevamp/Fixes/Performance/PictureLeaks.cs) | The pause menu's, save menu's and mirrors' pictures were never freed |
| [PoiBacklog](../src/TLDRevamp/Fixes/Performance/PoiBacklog.cs) | Counts buildings waiting at low draw distances |
| [RebaseParticles](../src/TLDRevamp/Fixes/Performance/RebaseParticles.cs) | The origin shift without particle systems doing kilometres of work |
| [RepeatedCoroutines](../src/TLDRevamp/Fixes/Performance/RepeatedCoroutines.cs) | Fleeing animals and power lines run one coroutine each, not a new one every frame |
| [RestingWheelProbe](../src/TLDRevamp/Fixes/Performance/RestingWheelProbe.cs) | Wheel ground probes skipped for resting cars |
| [RoadConnectMemo](../src/TLDRevamp/Fixes/Performance/RoadConnectMemo.cs) | Chunk road links kept instead of reconnected every frame |
| [RoadNearestPrune](../src/TLDRevamp/Fixes/Performance/RoadNearestPrune.cs) | Nearest-road search skips roads that can't be nearer |
| [RoadPlaceCache](../src/TLDRevamp/Fixes/Performance/RoadPlaceCache.cs) | Road piece placement scan only when something can change |
| [SaveKeyCache](../src/TLDRevamp/Fixes/Performance/SaveKeyCache.cs) | A new save key without walking the whole world each time (a car spawn in a big world: 26 ms less) |
| [SleepingWheelSkip](../src/TLDRevamp/Fixes/Performance/SleepingWheelSkip.cs) | Wheel graphics skipped for cars at rest |
| [SmaaEdgeFormat](../src/TLDRevamp/Fixes/Performance/SmaaEdgeFormat.cs) | SMAA's edge pictures in the 32 bits a pixel it is designed for, not 64 |
| [SpawnStuffAtLoad](../src/TLDRevamp/Fixes/Performance/SpawnStuffAtLoad.cs) | The start building's contents (the start car) came in the first frame after the player could move: a ~1 s freeze; now made during the load |
| [SteamMenuDebugText](../src/TLDRevamp/Fixes/Performance/SteamMenuDebugText.cs) | The multiplayer menu's debug line without rebuilding it every frame |
| [StormWind](../src/TLDRevamp/Fixes/Performance/StormWind.cs) | A sandstorm's wind, same pushes, less work |
| [StreamReceiveBudget](../src/TLDRevamp/Fixes/Performance/StreamReceiveBudget.cs) | Arriving areas spread over frames instead of one |
| [TankcapIdle](../src/TLDRevamp/Fixes/Performance/TankcapIdle.cs) | Closed containers skip their fluid logic |
| [TerrainPlaceFast](../src/TLDRevamp/Fixes/Performance/TerrainPlaceFast.cs) | Terrain tile placement without quadratic searches per player |
| [TinyRendererCull](../src/TLDRevamp/Fixes/Performance/TinyRendererCull.cs) | Parts too small to see aren't drawn |
| [Vector3dComparer](../src/TLDRevamp/Fixes/Performance/Vector3dComparer.cs) | Vector3d dictionary lookups without boxing |
| [WheelSizeWrites](../src/TLDRevamp/Fixes/Performance/WheelSizeWrites.cs) | Wheel collider values written only when they change |

## Features

| File | What it adds |
| --- | --- |
| [AntiAliasingChoice](../src/TLDRevamp/Fixes/Features/AntiAliasingChoice.cs) | MSAA and a picture filter as two separate choices |
| [DetailedTerrain](../src/TLDRevamp/Fixes/Features/DetailedTerrain.cs) | The detailed terrain reaches further (issue #37) |
| [DetailedTerrainRing](../src/TLDRevamp/Fixes/Features/DetailedTerrainRing.cs) | Its tile maths, without Unity, for the unit test |
| [DrivingAssists](../src/TLDRevamp/Fixes/Features/DrivingAssists.cs) | Trailer sway reduction, roll correction, traction control (off by default) |
| [FpsLimitRange](../src/TLDRevamp/Fixes/Features/FpsLimitRange.cs) | The FPS limit slider goes up to 1000 |
| [FsrNativeAa](../src/TLDRevamp/Fixes/Features/FsrNativeAa.cs) | FSR 3.1 as anti-aliasing at full resolution |
| [JoinedBodies](../src/TLDRevamp/Fixes/Features/JoinedBodies.cs) | What hangs on a car by a joint (a hitched trailer and what it tows), for SmoothMotion |
| [RenderOptions](../src/TLDRevamp/Fixes/Features/RenderOptions.cs) | Opt-in visual trade-offs (shadow cascades and others) |
| [SmoothMotion](../src/TLDRevamp/Fixes/Features/SmoothMotion.cs) | Your body, the car you sit in and what hangs on it (a hitched trailer) drawn between physics steps, not only on them |
| [StartingFuel](../src/TLDRevamp/Fixes/Features/StartingFuel.cs) | A new world's start house without its fuel barrels, if chosen |
| [TerrainHorizon](../src/TLDRevamp/Fixes/Features/TerrainHorizon.cs) | Far terrain corrected under roads, road ribbons beyond (issue #37) |
| [TerrainHorizon.OriginObservation](../src/TLDRevamp/Fixes/Features/TerrainHorizon.OriginObservation.cs) | Its origin-shift detection |
| [TerrainHorizon.TileHook](../src/TLDRevamp/Fixes/Features/TerrainHorizon.TileHook.cs) | Its far-tile hook, in a file the unit test compiles |
| [TerrainHorizonGeometry](../src/TLDRevamp/Fixes/Features/TerrainHorizonGeometry.cs) | Its geometry, without Unity, for the unit test |
| [TrailerBrakes](../src/TLDRevamp/Fixes/Features/TrailerBrakes.cs) | Trailers brake with the car, and alone with the run key |

## SameWorld

| File | What it keeps the same |
| --- | --- |
| [ChunkLinks](../src/TLDRevamp/Fixes/SameWorld/ChunkLinks.cs) | Roads between two road chunks, whichever was reached first |
| [CloudClock](../src/TLDRevamp/Fixes/SameWorld/CloudClock.cs) | Clouds on the world clock for every player |
| [CloudClockMath](../src/TLDRevamp/Fixes/SameWorld/CloudClockMath.cs) | Its arithmetic, without Unity, for the unit test |
| [PoiRoadsSettled](../src/TLDRevamp/Fixes/SameWorld/PoiRoadsSettled.cs) | A building waits until the road chunks around it are finished |
| [PoiSpotOrder](../src/TLDRevamp/Fixes/SameWorld/PoiSpotOrder.cs) | Which of two buildings gets a shared spot |
| [PureRoads](../src/TLDRevamp/Fixes/SameWorld/PureRoads.cs) | Buildings find their road from the seed alone |
| [RoadTieOrder](../src/TLDRevamp/Fixes/SameWorld/RoadTieOrder.cs) | Which of two equally near roads a building takes |
| [SceneryTileSync](../src/TLDRevamp/Fixes/SameWorld/SceneryTileSync.cs) | Trees, rocks and grass, whatever order the area was reached in |
| [SessionClocks](../src/TLDRevamp/Fixes/SameWorld/SessionClocks.cs) | Recorder counters for the host's two clocks |
| [TerrainSync](../src/TLDRevamp/Fixes/SameWorld/TerrainSync.cs) | Ground under buildings and roads that appeared after the tile was built |

## VR

| File | What it does |
| --- | --- |
| [OpenXrBridge](../src/TLDRevamp/Fixes/VR/OpenXrBridge.cs) | The OpenXR loader's life |
| [VrContractBridge](../src/TLDRevamp/Fixes/VR/VrContractBridge.cs) | The one place the VR contracts touch the game |
