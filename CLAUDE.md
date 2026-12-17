# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Risk of Magic: first-person coop roguelite in the spirit of Risk of Rain, medieval fantasy setting.
Unity 6 (see `ProjectSettings/ProjectVersion.txt`), Netcode for GameObjects 2.x (host/client, 1–4 players),
Input System (actions built in code), UI Toolkit (menus) + uGUI/TextMeshPro (HUD), AI Navigation (NavMesh).
Game-facing text (UI, item/skill names and descriptions) is in **French**; code, comments and commits in English.

## Building, running, testing

- There is no CLI build, linter or test suite. Compilation and testing happen in the Unity Editor, which is usually
  **not available** in the agent environment: code cannot be compiled locally, so review C# carefully (namespace
  clashes, `UnityEngine.Object` vs `?.`, NGO API signatures) and expect the user to report console errors.
- **Tools → Risk of Magic → Build Prototype Scene** (`Editor/PrototypeSceneBuilder.cs`) regenerates almost every
  asset: configs (characters, skills, projectiles, DoTs, items, equipment, enemies, spawn cards), prefabs, VFX,
  materials, `Resources/GameCatalog`, the `NetworkPrefabs` list and build settings. The `Prototype` and `MainMenu` scenes are created on
  the first build only; later builds open them and replace only their generated roots (NetworkManager, GameBootstrap, HUD,
  EventSystem, MainMenu UI, post-process volume), so level/set edits are kept. `Map_*` scenes are never touched.
  Configs are **seeded once**: the builder creates them with its default values, then on later runs every field an
  existing asset already has is restored after the build (`RestoreUserValues`), so tuning lives in the assets
  (new fields still get the builder's value). Balance changes are made by editing the `.asset` files (YAML) or, for new
  content, in the builder. *Tools → Risk of Magic → Balance* resets selected configs (or all) to the builder defaults.
  Global constants are in `Resources/GameBalance.asset` (`GameBalance`: difficulty, director, experience, statuses,
  enemy damage / attack-rate multipliers); enemy attack tuning is in `Configs/Enemies/Attacks/*.asset`
  (`EnemyAttackData` subclasses, one per attack type: `EnemyXAttack` ↔ `XAttackData`, referenced by the component).
- **Tools → Risk of Magic → Rebuild HUD Prefab** (`Editor/HudBuilder.cs`) rebuilds `UI/HUD.prefab` (incl. the UI Toolkit
  pause menu document); needed whenever a HUD widget is added. It never overwrites `UI/HudTheme.asset` (where art is plugged in).
- Play from `Scenes/MainMenu` (Solo / online join code / lobby). Playing `Scenes/Prototype` directly still works for
  debugging (Host/Client-by-IP panel while disconnected; Esc = pause menu, `UI/PauseMenu`). Multi-instance tests use Multiplayer Play Mode.
- Online play: **Steam** (`Scripts/Steam`, assembly compiled when Steamworks.NET + the community
  SteamNetworkingSockets transport packages are installed; Steam must be running, `steam_appid.txt` = 480 for tests,
  copied next to the build by `Editor/SteamAppIdCopy`) has priority over **Multiplayer Services**
  (`OnlineSessions.Register(service, priority)`). Unity's backend needs the package + a linked Unity Cloud project. `Scripts/Online` is a separate
  assembly compiled only when that package is installed (`versionDefines` + `defineConstraints`); the runtime only knows
  `IOnlineSessionService` / `OnlineSessions`.
- Unity generates `.meta` files and assets on the user's machine; they are committed by the user. Before pushing,
  fetch and rebase on the remote branch (the user pushes generated assets to the same branch).

## Assemblies

- `RiskOfMagic.Runtime` (`Assets/_Project/Scripts`), `RiskOfMagic.Editor` (`Scripts/Editor`, builders),
  `RiskOfMagic.Online` (`Scripts/Online`, optional).

## Architecture (big picture)

**Authority.** Movement is owner-authoritative (`OwnerNetworkTransform`, `PlayerMotor`). Everything else is server
authoritative: health/damage, AI, director, gold, items, statuses. Clients send intents through `[Rpc(SendTo.Server)]`
and the server validates (range, cooldown, gold, origin distance).

**Damage pipeline.** All damage goes through `IDamageable.ApplyDamage(DamageInfo)` on the server (`Health`, or `Hitbox`
for weak points). `Health.ApplyDamage` applies, in order: attacker `IDamageDealerHooks` (item bonuses) → shield →
`IHealthHooks` on the victim (`StatusEffects`, `PlayerInventory`) → `DamageTakenMultiplier` → `FlatDamageReduction`
(min 1); `IHealthHooks.TryPreventDeath` can cancel a death. `DamageInfo.IgnoreModifiers` bypasses all of it
(health costs). Static events: `Health.ServerDamaged` / `ServerKilled` (server) and `AnyDamaged` (all peers, damage
numbers). `DamageInfo.ProcCoefficient` = 0 on item/DoT damage so it never re-triggers items. `AreaDamage` hits each
Health once and can apply a `DotEffect`; `DotSystem` (server, static) runs DoTs and replicates an active-DoT mask for tints.

**Shared registries.** `GameCatalog` (Resources) gives network ids (list index) to characters, projectiles, items,
equipment and replicated VFX; RPCs send indices, never asset references. Anything spawned at runtime must be in the
`NetworkPrefabs` list; in-scene NetworkObjects are avoided (the builder assigns stable `GlobalObjectIdHash` values to
generated prefabs).

**Skills.** `SkillDefinition` ScriptableObjects are shared, stateless; per-player state is `SkillSlotState`.
`SkillController` runs owner → server → remote: `PrepareActivation` / `OnOwnerExecute` (prediction, movement) →
`ActivateRpc` (server re-checks stocks) → `OnServerExecute` (damage) → `ExecutedRpc` → `OnRemoteExecute` (feedback).
Charge-mode skills get `OnChargeStarted/OnChargeTick`. New skills are usually new assets of the generic types in
`Skills/Types`; new behaviour = new subclass.

**Projectiles** are not NetworkObjects: `ProjectileNetwork.FireServer` simulates the authoritative copy on the server
and RPCs visual copies to clients (the shooter predicts its own). Supports gravity, pierce, explosion, homing,
strict `maxRange`, DoTs. Server-triggered effects use `VfxNetwork`; local ones `VfxUtility` (pooled).

**Characters & stats.** `PlayerAvatar` is the player root (registry `PlayerAvatar.All/Local`, replicated character
index). `CharacterStats.Recalculate` combines `CharacterDefinition` + inventory stat modifiers + `StatusEffects`, on
every peer, whenever the character, items or statuses change.

**Items & equipment.** `ItemDefinition` (rarity Common/Uncommon/Rare/Legendary/Boss, stacking `StatModifier`s, server
hooks: on hit, on kill, on owner damaged, outgoing damage, prevent death). `PlayerInventory` replicates stacks in a
`NetworkList` and defers hit/kill procs to the next frame to avoid re-entrant damage. `EquipmentDefinition` (key F)
activates on the server via `PlayerEquipment`. Sources: chests (`RarityWeights`), `ChoiceChest` (menu), equipment
barrels, `Merchant`, boss rewards in `Teleporter`. Drops fly in an arc from their source (`launchFrom`), bounce, burst by
rarity, then grow their rarity beam. HUD `TeleporterMarkerWidget` points to the open teleporter.

**Enemies.** `EnemyActor` (definition, level scaling, freeze, tints, `Killed` event) + `EnemyBrain` (server NavMesh AI:
detection radius with permanent aggro, styles Direct/Flank/Kite, `EnemyDodge`, `EnemyLeap` across NavMesh gaps) +
one or more `EnemyAttack` subclasses (weighted pick among those in range; `EnemyAttackData.minDistance` keeps ranged
attacks of melee enemies out of contact). Enemy behaviour data is in `EnemyDefinition`. `CombatDirector.Spawn(animate)`:
waves, events and summons play the definition's appearance (`EnemySpawnStyle`, replicated start time on `EnemyActor`,
cosmetic `EnemySpawnAnimation`: ground sign + debris while hidden and invulnerable, then rise/drop/grow of a temporary `SpawnPivot` holding the children, flash, burst, touchdown squash; the brain holds still).

**Run loop.** `GameSystems` prefab (spawned by `GameBootstrap` in the game scene) holds `RunDifficulty` (RoR2-style
coefficient; Hard mode multipliers), `CombatDirector` (stage population + credit waves; far non-hunting waves outside
the teleporter event), `InteractableSpawner`, `StageManager` (teleporter, next stage, game over, restart),
`GoldRewarder`, `ProjectileNetwork`, `VfxNetwork`. Using the open teleporter: `StageManager.AdvanceStage` sends `TeleportDepartureRpc` and changes stage after `DepartureDuration`; every peer plays `Feedback/TeleportTransition` (overlay canvas `WarpParticles` + runtime volume, white held through the load, warp-in once the local player is placed and the loading cover is gone). Placement uses the scene's `StageBounds`.

**Maps.** `Map_*` scenes are generated by `Editor/*MapGenerator.cs` / `MapSkeletons` through `MapTools.CreateMapScene(MapSpec)`.
Layout variants (`LayoutVariantGroup`) are picked per stage from the replicated `StageManager.LayoutSeed`; the root
`PlayerSpawns` is itself a variant group (3–4 `Site_*` of 4 `PlayerSpawnPoint`s), so the spawn site is random per stage
(*Maps → Update Player Spawn Sites* rewrites it in existing scenes from the specs). Teleporter spots far from the active
site are preferred. `SpawnSpotType.Treasure` nooks get chests first. `LavaSurface` (one lava level per map) sends sunk
players back via `FallRecovery` and kills enemies; `PeriodicTrap` (fire vents, crushers, spikes, push-only avalanches)
runs on server time, no NetworkObject. `WindGustZone` (tuning in a `WindGustSettings` asset, `Configs/Maps`) adds a gust
drift to the local player in `PlayerMotor`, blocked by obstacles upwind. New generators use the shared helpers of
`Editor/MapGeometry` (`using static`); the volcano one still has its own copies. `TextureScroll` drifts cloud layers. Skies: AllSkyFree pack materials copied per map by `Editor/MapSky` (settings `skybox`, `skyTint`, `skyExposure`, `alignSkyToLight` turns the pack sun/moon towards the directional light); the Grim Forest also gets drifting `HauntedWisp` lights. Caves inside terrains: a `CaveShape` (GameObject → Risk of Magic → Caverne, child `CaveNode`s = tunnel axis + radius, branches, chambers, shafts) is carved by its inspector button through `Editor/CaveCarver` (SDF + surface nets mesh kept under the ground, terrain holes it can restore, mesh asset in `{scene}_Caves/`, optional NavMesh rebake); `Maps → Test → Generate Cave Test Map` builds `Map_CaveTest` with it. The Grim Forest, Necropolis, Volcano Tomb, Mountain Peak and Chaos Sanctum generators are tuned in *Maps → Map Generators* (`MapGeneratorsWindow`, one tab per map; settings assets `Configs/Maps/*MapSettings.asset`; generate + path validation over every variant combination; `mapScale` → `MapSpec.Scale` scales the whole level uniformly in `MapTools.ScaleLevel`, terrains (heightmap/splat resampled), generated-mesh UVs, light ranges and world-space fields included).
Chaos Sanctum (final stage, `Run/Sanctum`): a scene `ChaosSanctum` + `SanctumBarrier`s (not in the NavMesh) + `SanctumAltarSite`s; `InteractableSpawner` spawns a `SanctumEvent` (barrier mask, objective) and one `SanctumAltar` per barrier on a random site (tuning `Configs/Maps/ChaosAltarSettings.asset`, tab « Autel du chaos » of Map Generators, which also rebuilds the prefab; awakened by a player hit: guardian pack, waves, bolts and fire nova; its death opens the barrier; `SanctumAltarChains` adds giant glowing sky chains in the barrier colour, visible from afar, that snap on death). The teleporter is the Sanctuary: usable once every barrier is down, no charge, it banishes every enemy and sets `CombatDirector.BossFightLock` (`SpawnsLocked`: no director, map event or altar spawns until the stage ends). `FloatingRock` moves from server time (layer Ignore Raycast, out of the NavMesh: shortcuts for players only); `PlayerMotor` carries the player standing on one.

**Flow.** `MainMenu` → `LobbyState` (replicated lobby) → `RunSettings` (static, read by the server in the game scene)
→ `GameFlow.StartGame` loads `Prototype` through `NetworkSceneManager`. `PersistentNetworkManager` keeps one
NetworkManager across scenes; `NetworkConfig.PlayerPrefab` is null and `GameBootstrap` spawns player objects.

**Meta progression.** Local, per player: `MetaProgression` (static API over `PlayerProfile` JSON), `ChallengeTracker`
(event → counters), `ChallengeDefinition` assets in `GameCatalog.Challenges`. A reward is locked iff a challenge rewards it.
`GameCatalog.RollItem` filters by unlocks (server = host profile). Skill alternatives: `CharacterDefinition.*Alt`, loadout
mask replicated on `PlayerAvatar` (lobby → `RunSettings` → server; the owner also sends its profile loadout).

**Audio.** Local only, never replicated: `GameAudioEvents` maps replicated events (Health, wallet, inventory, teleporter,
game over) to sounds; definitions carry `SoundEvent` slots played where their feedback already runs. Slot assets are
generated empty by `Editor/AudioSlots.cs` (never overwritten, re-linked after each build); `AudioService.Pick` treats a
clip-less slot as unset. Placeholder SFX/music are synthesized by `node Tools/Sfx/generate.mjs` (recipes in
`Tools/Sfx/recipes.mjs`, slot → recipe rules in `generate.mjs`) into `Audio/Generated` and plugged into empty slots
(slots holding hand-plugged clips are never touched). Enemy footsteps: `EnemyAnimationDriver` (stride from size,
`AudioConfig.enemyFootstep/Heavy`, `EnemyDefinition.footstepSound` override). `ArtLibrary.PrefabArt.hiddenParts` hides
effect-pack children by name (Smoke, Dust) — AoE effects carry no smoke.

**Animation.** Cosmetic only. `PlayerAnimationDriver` / `EnemyAnimationDriver` spawn the `modelPrefab` (+ player
`viewModelPrefab`) of the definitions and drive their Animators on every peer through `AnimatorBridge` (only sets the
parameters the controller has, names in `AnimParams`). Server-only cues reach clients via existing RPCs or
`EnemyActor.BroadcastCue`. Models are set up with `CharacterModelRecipe` assets (`Configs/Models`, editor-only, button
« Construire le modèle »: prefab variant with weapons on humanoid bones + generated Animator Controller, assigned to the
definition; see `docs/ANIMATION.md`). A humanoid model without controller is animated by `ProceduralHumanoidMotion`.

**First-person view.** Without a `viewModelPrefab`, `ProceduralViewModel` (owner only, under the camera) shows what
`CharacterDefinition.proceduralViewModel` describes (`ViewModelDefinition`, created once per character in
`Configs/ViewModels`: weapon per hand, rest poses, one `ViewMotion` per skill slot) and animates it by code: bob, sway,
charge draw and a keyed motion per executed skill.

**Rendering.** URP (Forward+, MSAA 4x, SSAO, HDR grading). `Editor/PostProcessBuilder` creates the volume profiles once in
`Settings/PostProcess` (global grade + one mood per `Map_*` scene + main menu, never overwritten) and adds a `PostProcess`
volume object to generated scenes; `PostProcessCamera.Enable` turns post on for screen cameras; generated maps get a Game view camera set up like the player's (disabled in play by `PlayerLook` while a local player exists) and baked environment lighting (`Editor/AmbiencePreview`, also *Maps → Preview Ambience As In Game*: without it a runtime-loaded scene has no skybox reflections and looks different from the editor); `CombatPostFx` adds
local hit / low-health volumes. Unlit effect materials are HDR (×1.8) so spells bloom. *Quality → Build Quality Pipelines*
(`Editor/QualityPipelineBuilder`) gives each quality level its own URP asset (`Settings/Quality`, created once; low tiers
use a renderer copy without SSAO). `Vfx/RenderWarmup` shows every catalog effect / projectile / model once behind the
loading screen (shader compilation + pool prewarm); `CombatDirector` spawns wave enemies one per frame.

**UI.** Menus (main menu, lobby, options, journal, pause, hold-Tab info screen, loading) are **UI Toolkit**: hand-written UXML/USS in
`UI/Menus` (never generated; tokens in `Styles/Theme.uss`, components in `Styles/Menus.uss`), registry
`Resources/MenuUI` (`MenuUiAssets`: PanelSettings, screens, templates), code in `Scripts/UI` + `Scripts/UI/Toolkit`
(`MenuUi` helpers, `OptionsScreen`, `JournalScreen`, `LobbyCardView`, `MenuSounds`). Code finds elements by `name` and
toggles USS classes, no inline styles except data images. See `docs/UI.md` (how to add options, screens, templates).
The in-game HUD (+ choice chest, merchant, game over, debug connection panel) stays uGUI: `HudController` binds every
`HudWidget` to the local player; `ThemedImage` / `ThemedText` pull sprites, fonts and colors from `HudTheme`.

## Working with the user

The user wants terse answers and asks to be consulted on design choices (they often answer with multiple-choice
questions); propose values in tables and wait for validation on design-heavy features (items, classes).

## Output style
- Don't show code changes.
- Reduce code output unless asked.
- No preamble, no trailing summary of what you just did.
- For research questions, answer in 10 lines or fewer unless I ask for depth.