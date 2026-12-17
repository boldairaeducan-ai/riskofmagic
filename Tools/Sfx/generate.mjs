// Generates the placeholder SFX of Risk of Magic and plugs them into the SoundEvent slots.
//   node Tools/Sfx/generate.mjs            (from the repo root; Unity closed or not, it re-imports on focus)
// - WAVs go to Assets/_Project/Audio/Generated (deterministic GUIDs: re-running replaces them in place).
// - A slot is filled only when it is empty or already holds generated clips: clips plugged by hand are never touched.
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { seed, wav, finish } from './dsp.mjs';
import { RECIPES } from './recipes.mjs';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const ASSETS = path.join(ROOT, 'Assets');
const PROJECT = path.join(ASSETS, '_Project');
const SOUNDS = path.join(PROJECT, 'Audio/Sounds');
const OUT = path.join(PROJECT, 'Audio/Generated');
const SOUND_EVENT_SCRIPT = '2842f52d2a2764e4e844bc304e9d4b8e';
const rel = p => path.relative(ROOT, p).split(path.sep).join('/');
const guidOf = key => crypto.createHash('md5').update('rom-sfx:' + key).digest('hex');
const walk = dir => fs.readdirSync(dir, { withFileTypes: true }).flatMap(e => e.isDirectory() ? walk(path.join(dir, e.name)) : [path.join(dir, e.name)]);
// YAML may be CRLF (edited on Windows): processed as LF, written back with the original endings.
const crlf = new Map();
function readText(f) { const s = fs.readFileSync(f, "utf8"); crlf.set(f, (s.match(/\r\n/g) || []).length * 2 > (s.match(/\n/g) || []).length); return s.replace(/\r\n/g, "\n"); }
function writeText(f, s) { fs.writeFileSync(f, crlf.get(f) ? s.replace(/\n/g, "\r\n") : s); }
const readGuid = metaPath => (fs.readFileSync(metaPath, 'utf8').match(/^guid: (\w+)/m) || [])[1];

// ------------------------------------------------------------------ slot rules
// [key regex, recipe | {pack: [...]}, volume, extra]; key = "<Owner>.<field>", first match wins.
const V = (a, b = a + 0.08) => [a, Math.min(1, b)];
const P = (a, b) => [a, b];
const rules = [
    // Global (AudioConfig)
    [/^AudioConfig\.hitConfirm$/, 'tick', V(0.32), { pitch: P(0.95, 1.08) }],
    [/^AudioConfig\.criticalHitConfirm$/, 'crit_tick', V(0.4)],
    [/^AudioConfig\.killConfirm$/, 'kill_confirm', V(0.42)],
    [/^AudioConfig\.enemyImpact$/, 'flesh_hit', V(0.55), { pitch: P(0.9, 1.1) }],
    [/^AudioConfig\.enemyImpactCritical$/, 'flesh_crit', V(0.65)],
    [/^AudioConfig\.enemyKillImpact$/, 'kill_impact', V(0.65)],
    [/^AudioConfig\.playerHurt$/, 'player_hurt', V(0.65)],
    [/^AudioConfig\.playerDowned$/, 'player_downed', V(0.75)],
    [/^AudioConfig\.playerRevived$/, 'player_revived', V(0.65)],
    [/^AudioConfig\.playerDeath$/, 'player_death', V(0.85)],
    [/^AudioConfig\.levelUp$/, 'level_up', V(0.3), { pitch: P(1, 1) }],
    [/^AudioConfig\.goldGained$/, 'coin', V(0.25), { pitch: P(0.95, 1.15) }],
    [/^AudioConfig\.purchase$/, 'purchase', V(0.55)],
    [/^AudioConfig\.itemPickupCommon$/, 'pickup_common', V(0.42), { pitch: P(1, 1) }],
    [/^AudioConfig\.itemPickupUncommon$/, 'pickup_uncommon', V(0.46), { pitch: P(1, 1) }],
    [/^AudioConfig\.itemPickupRare$/, 'pickup_rare', V(0.5), { pitch: P(1, 1) }],
    [/^AudioConfig\.itemPickupLegendary$/, 'pickup_legendary', V(0.6), { pitch: P(1, 1) }],
    [/^AudioConfig\.itemPickupBoss$/, 'pickup_boss', V(0.65), { pitch: P(1, 1) }],
    [/^AudioConfig\.itemLanding$/, 'pickup_common', V(0.3), { pitch: P(0.75, 0.85) }],
    [/^AudioConfig\.teleporterActivated$/, 'tele_activated', V(0.8), { pitch: P(1, 1) }],
    [/^AudioConfig\.teleporterCharged$/, 'tele_charged', V(0.8), { pitch: P(1, 1) }],
    [/^AudioConfig\.teleporterReady$/, 'tele_ready', V(0.75), { pitch: P(1, 1) }],
    [/^AudioConfig\.sanctumChainsBreak$/, 'chain_break', V(0.8), { pitch: P(0.95, 1.05) }],
    [/^AudioConfig\.teleportDeparture$/, 'tele_depart', V(0.7), { pitch: P(1, 1) }],
    [/^AudioConfig\.teleportArrival$/, 'tele_arrive', V(0.7), { pitch: P(1, 1) }],
    [/^AudioConfig\.gameOver$/, 'game_over', V(0.7), { pitch: P(1, 1) }],
    [/^AudioConfig\.victory$/, 'victory', V(0.7), { pitch: P(1, 1) }],
    [/^AudioConfig\.enemyFootstep$/, { pack: ['Footsteps_DirtyGround_Walk', 'Footsteps_Rock_Walk'] }, V(0.3, 0.4), { pitch: P(0.85, 1.0), keep: true }],
    [/^AudioConfig\.enemyFootstepHeavy$/, 'heavy_step', V(0.6, 0.7), { pitch: P(0.85, 1.05) }],
    [/^AudioConfig\.uiBack$/, { pack: ['SFX_UI_Click_Organic_Wooden_Plastic_Negative_Back_1', 'SFX_UI_Click_Organic_Wooden_Plastic_Negative_Back_2'] }, V(0.32, 0.36)],
    [/^AudioConfig\.uiOpen$/, { pack: ['SFX_UI_Click_Organic_Plastic_Wooden_Thin_Open_1'] }, V(0.22, 0.26)],
    [/^AudioConfig\.uiSlider$/, { pack: ['SFX_UI_Click_Organic_Wooden_Thin_1'] }, V(0.16, 0.2), { pitch: P(0.9, 1.15) }],
    [/^AudioConfig\.(playerFootstep|footstep\w+|playerJump|playerLand)$/, 'skip'],
    [/^AudioConfig\.uiClick$/, null, V(0.32, 0.36)],   // already plugged: volume only
    [/^AudioConfig\.uiHover$/, null, V(0.14, 0.17)],

    // Skills (cast). Projectile skills get a light layer: the projectile's own fire sound carries the shot.
    [/^Arcanist_ArcaneBurst\./, 'arcane_cast', V(0.6)],
    [/^Arcanist_ArcaneShards\./, 'arcane_cast', V(0.3)],
    [/^Arcanist_ArcaneShield\./, 'shield_magic', V(0.75)],
    [/^Arcanist_ArcaneVolley\./, 'arcane_cast', V(0.4)],
    [/^Arcanist_FrostOrb\./, 'frost_cast', V(0.35)],
    [/^Arcanist_TimeLock\./, 'time_warp', V(0.75)],
    [/^Arcanist_Transfer\./, 'blink', V(0.75)],
    [/^Arcanist_VoidBeam\./, 'void_beam', V(0.65)],
    [/^Archer_ArrowRain\./, 'bow_heavy', V(0.75)],
    [/^Archer_Bolas\./, 'throw_heavy', V(0.7)],
    [/^Archer_Grapple\./, 'throw_light', V(0.6)],
    [/^Archer_(BackHop|Roll)\./, 'dash_light', V(0.65)],
    [/^Archer_FireArrows\./, 'fire_ignite', V(0.65)],
    [/^Archer_FrostArrow\./, 'frost_cast', V(0.45)],
    [/^Archer_\w+\.castSound$/, 'swing_light', V(0.25)], // ExplosiveVolley, FanShot, PiercingArrow, RapidShot
    [/^Druid_CallLightning\./, 'lightning', V(0.45)],
    [/^Druid_FatalBloom\./, 'poison_burst', V(0.85)],
    [/^Druid_FlameBreath\./, 'fire_ignite', V(0.65)],
    [/^Druid_PoisonDart\./, 'swing_light', V(0.25)],
    [/^Druid_RavenFlight\./, 'wings', V(0.7)],
    [/^Druid_(Thorns|VineWhip)\./, 'vine_whip', V(0.6)],
    [/^Druid_(ToxicCloud|Epidemic)\./, 'poison_cast', V(0.75)],
    [/^Druid_(VenomRoots|Rooting|Brambles)\./, 'vine_grow', V(0.75)],
    [/^Druid_ToxicClaws\./, 'claw_swipe', V(0.75)],
    [/^Druid_WildLeap\./, 'dash_heavy', V(0.7)],
    [/^Paladin_Aegis\./, 'shield_magic', V(0.75)],
    [/^Paladin_BlessedHammer\./, 'swing_heavy', V(0.8)],
    [/^Paladin_Consecration\./, 'holy_cast', V(0.75)],
    [/^Paladin_CrusaderCharge\./, 'dash_heavy', V(0.75)],
    [/^Paladin_DivineIntervention\./, 'holy_choir', V(0.8)],
    [/^Paladin_Judgment\./, 'holy_cast', V(0.4)],
    [/^Paladin_RadiantBlade\./, 'holy_swing', V(0.75)],
    [/^Paladin_ShieldThrow\./, 'throw_heavy', V(0.7)],
    [/^Shadow_(BladeDance|BleedingBlades)\./, 'swing_blade', V(0.75)],
    [/^Shadow_DeathMark\./, 'curse', V(0.75)],
    [/^Shadow_(HeavyDagger|ThrowingDaggers)\./, 'swing_light', V(0.25)],
    [/^Shadow_ShadowStep\./, 'blink', V(0.65)],
    [/^Shadow_ShadowVeil\./, 'curse', V(0.55)],
    [/^Shadow_SmokeBomb\./, 'smoke_poof', V(0.85)],
    [/^Shadow_TwinDaggers\./, 'swing_light', V(0.7)],
    [/^Warrior_(Charge|ExecutionLeap)\./, 'dash_heavy', V(0.75)],
    [/^Warrior_Parry\./, 'parry', V(0.75)],
    [/^Warrior_SwordCombo\./, 'swing_blade', V(0.75)],
    [/^Warrior_ThrowingAxe\./, 'swing_heavy', V(0.35)],
    [/^Warrior_WarCry\./, 'war_cry', V(0.85)],
    [/^Warrior_WarHammer\./, 'swing_heavy', V(0.85)],
    [/^Warrior_Whirlwind\./, 'whirl', V(0.75)],

    // Projectiles
    [/^Projectile_ArcaneBolt\.fire/, 'arcane_cast', V(0.65)], [/^Projectile_ArcaneBolt\.impact/, 'arcane_impact', V(0.65)],
    [/^Projectile_ArcaneFrostOrb\.fire/, 'frost_cast', V(0.65)], [/^Projectile_ArcaneFrostOrb\.impact/, 'frost_impact', V(0.75)],
    [/^Projectile_(ArcaneMissile|ArcaneShard)\.fire/, 'arcane_cast', V(0.5)], [/^Projectile_(ArcaneMissile|ArcaneShard)\.impact/, 'arcane_impact', V(0.55)],
    [/^Projectile_(ArrowPiercingShot|PiercingArrow)\.fire/, 'bow_heavy', V(0.75)],
    [/^Projectile_(Arrow|ExplosiveArrow|FireArrow|FrostArrow)\.fire/, 'bow_release', V(0.65)],
    [/^Projectile_(ArrowPiercingShot|PiercingArrow|Arrow)\.impact/, 'arrow_impact', V(0.6)],
    [/^Projectile_Axe\.fire/, 'throw_heavy', V(0.75)], [/^Projectile_Axe\.impact/, 'axe_impact', V(0.75)],
    [/^Projectile_Boulder\.fire/, 'throw_heavy', V(0.75)], [/^Projectile_Boulder\.impact/, 'rock_impact', V(0.85)],
    [/^Projectile_ChaosBolt\.fire/, 'void_cast', V(0.65)], [/^Projectile_ChaosBolt\.impact/, 'void_impact', V(0.75)],
    [/^Projectile_EnemyBolt\.fire/, 'dark_bolt', V(0.55)], [/^Projectile_EnemyBolt\.impact/, 'void_impact', V(0.55)],
    [/^Projectile_ExplosiveArrow\.impact/, 'explosion_small', V(0.75)],
    [/^Projectile_(FireArrow)\.impact/, 'fire_impact', V(0.65)],
    [/^Projectile_FireBolt\.fire/, 'fire_cast', V(0.65)], [/^Projectile_FireBolt\.impact/, 'fire_impact', V(0.75)],
    [/^Projectile_Firebomb\.fire/, 'throw_light', V(0.65)], [/^Projectile_Firebomb\.impact/, 'explosion_small', V(0.85)],
    [/^Projectile_FrostArrow\.impact/, 'frost_impact', V(0.65)],
    [/^Projectile_FrostOrb\.fire/, 'frost_cast', V(0.65)], [/^Projectile_FrostOrb\.impact/, 'frost_impact', V(0.75)],
    [/^Projectile_HeavyDagger\.fire/, 'throw_heavy', V(0.65)], [/^Projectile_HeavyDagger\.impact/, 'blade_impact', V(0.75)],
    [/^Projectile_HolyHammer\.fire/, 'throw_heavy', V(0.65)], [/^Projectile_HolyHammer\.impact/, 'holy_impact', V(0.75)],
    [/^Projectile_Meteor\.fire/, 'meteor_fall', V(0.85)], [/^Projectile_Meteor\.impact/, 'explosion_big', V(0.95)],
    [/^Projectile_PoisonDart\.fire/, 'blowdart', V(0.65)], [/^Projectile_PoisonDart\.impact/, 'poison_splat', V(0.55)],
    [/^Projectile_RadiantWave\.fire/, 'holy_cast', V(0.65)], [/^Projectile_RadiantWave\.impact/, 'holy_impact', V(0.55)],
    [/^Projectile_SpiderSpit\.fire/, 'spit', V(0.65)], [/^Projectile_SpiderSpit\.impact/, 'poison_splat', V(0.55)],
    [/^Projectile_ThrowingDagger\.fire/, 'throw_light', V(0.65)], [/^Projectile_ThrowingDagger\.impact/, 'blade_impact', V(0.55)],
    [/^Projectile_\w+\.fire/, 'throw_light', V(0.6)], [/^Projectile_\w+\.impact/, 'flesh_hit', V(0.55)],

    // VFX (EffectSound)
    [/^VFX_ArcaneBurst\./, 'arcane_burst', V(0.75)], [/^VFX_Area\./, 'area_pulse', V(0.45)], [/^VFX_ArrowRain\./, 'arrow_rain', V(0.75)],
    [/^VFX_Blink\./, 'blink', V(0.35)], [/^VFX_CursePulse\./, 'curse', V(0.55)], [/^VFX_DashBurst\./, 'dash_light', V(0.45)],
    [/^VFX_Explosion\./, 'explosion_small', V(0.85)], [/^VFX_FireBurst\./, 'fire_impact', V(0.75)], [/^VFX_FirePatch\./, 'fire_crackle', V(0.45)],
    [/^VFX_FlameBreath\./, 'flame_breath', V(0.75)], [/^VFX_FrostBurst\./, 'frost_impact', V(0.75)], [/^VFX_Grapple\./, 'grapple', V(0.55)],
    [/^VFX_GroundWave\./, 'shockwave', V(0.75)], [/^VFX_Impact\./, 'flesh_hit', V(0.5)], [/^VFX_LightningStrike\./, 'lightning_strike', V(0.85)],
    [/^VFX_Lightning\./, 'lightning', V(0.65)], [/^VFX_PoisonBurst\./, 'poison_burst', V(0.75)], [/^VFX_PoisonCloud\./, 'poison_cloud', V(0.55)],
    [/^VFX_RallyPulse\./, 'area_pulse', V(0.45)], [/^VFX_ShieldPulse\./, 'shield_magic', V(0.45)], [/^VFX_Shockwave\./, 'shockwave', V(0.85)],
    [/^VFX_Swing\./, 'swing_light', V(0.3)], [/^VFX_Telegraph\./, 'telegraph', V(0.55)], [/^VFX_TimePulse\./, 'time_warp', V(0.45)],
    [/^VFX_VineWhip\./, 'vine_whip', V(0.55)], [/^VFX_VoidBeam\./, 'void_beam', V(0.55)],

    // Equipment
    [/^Equipment_DarkTome\./, 'curse', V(0.8)], [/^Equipment_HowlingSkull\./, 'howl', V(0.8)],
    [/^Equipment_LightningStone\./, 'lightning_strike', V(0.85)], [/^Equipment_RallyHorn\./, 'war_horn', V(0.85)],

    // Enemy footsteps overrides
    [/^Enemy_Spiderling\.footstepSound$/, 'skitter', V(0.35, 0.45), { pitch: P(0.9, 1.2) }],
    [/^Boss_SpiderQueen\.footstepSound$/, 'skitter', V(0.6, 0.7), { pitch: P(0.55, 0.7) }],
];
const families = {
    Ghoul: 'ghoul', Ogre: 'ogre', Wolf: 'wolf', Assassin: 'assassin', Pyromancer: 'pyromancer', SkeletonArcher: 'skeleton',
    Spiderling: 'spider', ThornRoot: 'thornroot', BoneColossus: 'colossus', ChaosAvatar: 'avatar', EmberDrake: 'drake',
    SpiderQueen: 'queen', CorruptedSylvan: 'sylvan', FrostWyvern: 'wyvern', LichKing: 'lich', TitanSmith: 'titan', VoidWeaver: 'weaver',
};
for (const [enemy, family] of Object.entries(families)) {
    const big = !/^(Ghoul|Wolf|Assassin|Pyromancer|SkeletonArcher|Spiderling|ThornRoot|Ogre)$/.test(enemy);
    const extra = big ? { maxDistance: 80, pitch: P(0.95, 1.05) } : { pitch: P(0.9, 1.1) };
    rules.push([new RegExp(`^\\w+_${enemy}\\.hurtSound$`), `${family}_hurt`, V(big ? 0.7 : 0.5), extra]);
    rules.push([new RegExp(`^\\w+_${enemy}\\.deathSound$`), `${family}_death`, V(big ? 0.9 : 0.7), extra]);
    rules.push([new RegExp(`^\\w+_${enemy}\\.spawnSound$`), `${family}_spawn`, V(big ? 0.85 : 0.5), extra]);
    rules.push([new RegExp(`^\\w+_${enemy}\\.attackSound$`), `${family}_attack`, V(big ? 0.8 : 0.6), extra]);
}

// Extra slots this script creates (folder, file stem, owner asset to link, field).
const newSlots = [
    ['Global', 'uiBack', 'Resources/AudioConfig.asset', 'uiBack', 'uiHover'],
    ['Global', 'uiOpen', 'Resources/AudioConfig.asset', 'uiOpen', 'uiHover'],
    ['Global', 'uiSlider', 'Resources/AudioConfig.asset', 'uiSlider', 'uiHover'],
    ['Global', 'enemyFootstep', 'Resources/AudioConfig.asset', 'enemyFootstep', 'footstepWater'],
    ['Global', 'enemyFootstepHeavy', 'Resources/AudioConfig.asset', 'enemyFootstepHeavy', 'footstepWater'],
    ['Enemies', 'Enemy_Spiderling_footstepSound', 'Configs/Enemies/Enemy_Spiderling.asset', 'footstepSound', 'deathSound'],
    ['Enemies', 'Boss_SpiderQueen_footstepSound', 'Configs/Enemies/Boss_SpiderQueen.asset', 'footstepSound', 'deathSound'],
];
const music = { mainMenuMusic: ['music_menu', 0.45], stageMusic: ['music_stage', 0.32], bossMusic: ['music_boss', 0.5] }; // victory / game over: the AudioConfig stingers already play

// ------------------------------------------------------------------ helpers
const VARIANTS = { music_menu: 1, music_stage: 1, music_boss: 1, game_over: 1, victory: 1, tele_activated: 1, tele_charged: 1, tele_ready: 1, player_death: 1, player_downed: 1, pickup_boss: 1, pickup_legendary: 1, pickup_rare: 1, pickup_uncommon: 1, pickup_common: 1, level_up: 1, holy_choir: 2, arrow_rain: 2, tick: 4, flesh_hit: 4, swing_light: 4, swing_blade: 4, heavy_step: 4, skitter: 4, coin: 4 };
const generated = new Map(); // recipe -> [guid]
const generatedGuids = new Set();

function audioMeta(guid, streaming) {
    return `fileFormatVersion: 2
guid: ${guid}
AudioImporter:
  externalObjects: {}
  serializedVersion: 6
  defaultSettings:
    loadType: ${streaming ? 2 : 0}
    sampleRateSetting: 0
    sampleRateOverride: 44100
    compressionFormat: 1
    quality: ${streaming ? 0.6 : 1}
    conversionMode: 0
  platformSettingOverrides: {}
  forceToMono: 0
  normalize: 0
  preloadAudioData: ${streaming ? 0 : 1}
  loadInBackground: ${streaming ? 1 : 0}
  ambisonic: 0
  3D: 1
  userData:
  assetBundleName:
  assetBundleVariant:
`;
}

function clipsFor(recipe) {
    if (generated.has(recipe)) return generated.get(recipe);
    const make = RECIPES[recipe];
    if (!make) throw new Error('Unknown recipe ' + recipe);
    const n = VARIANTS[recipe] ?? 3, guids = [];
    const streaming = recipe.startsWith('music_');
    for (let v = 0; v < n; v++) {
        seed(parseInt(guidOf(recipe + v).slice(0, 8), 16));
        const data = finish(make(v), streaming ? 0.7 : 0.89, streaming ? 0 : 0, streaming ? 0 : 0.02);
        const file = path.join(OUT, `SFX_${recipe}_${v + 1}.wav`);
        fs.writeFileSync(file, wav(data));
        const guid = guidOf(rel(file));
        fs.writeFileSync(file + '.meta', audioMeta(guid, streaming));
        guids.push(guid); generatedGuids.add(guid);
    }
    generated.set(recipe, guids);
    console.log(`  ${recipe} x${n}`);
    return guids;
}

const packIndex = new Map(); // wav stem -> guid (third-party packs)
function packClips(names) {
    if (packIndex.size === 0)
        for (const dir of ['Footsteps - Essentials', 'Free UI Click Sound Effects Pack'])
            for (const f of walk(path.join(ASSETS, dir)).filter(f => f.endsWith('.wav.meta')))
                packIndex.set(path.basename(f, '.wav.meta'), readGuid(f));
    const out = [];
    for (const n of names) for (const [stem, g] of packIndex) if (stem === n || stem.startsWith(n + '_')) out.push(g);
    return out;
}

const ref = g => `{fileID: 8300000, guid: ${g}, type: 3}`;
function writeSlot(file, clipGuids, volume, extra = {}) {
    let s = readText(file);
    const current = [...s.matchAll(/^  - \{fileID: 8300000, guid: (\w+), type: 3\}/gm)].map(m => m[1]);
    const handPlugged = current.length > 0 && current.some(g => !generatedGuids.has(g));
    if (clipGuids && (!handPlugged || extra.keep && current.every(g => clipGuids.includes(g)))) {
        s = s.replace(/^  clips:(?: \[\])?\n(?:  - .*\n)*/m, `  clips:\n${clipGuids.map(g => `  - ${ref(g)}`).join('\n')}\n`);
    } else if (clipGuids && handPlugged) {
        return false; // someone plugged their own clips: leave the slot alone
    }
    s = s.replace(/^  volume: .*$/m, `  volume: {x: ${volume[0]}, y: ${volume[1]}}`);
    if (extra.pitch) s = s.replace(/^  pitch: .*$/m, `  pitch: {x: ${extra.pitch[0]}, y: ${extra.pitch[1]}}`);
    if (extra.maxDistance) s = s.replace(/^  maxDistance: .*$/m, `  maxDistance: ${extra.maxDistance}`);
    writeText(file, s);
    return true;
}

function soundEventYaml(name, spatial, category, cooldown, maxSim, maxDistance) {
    return `%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!114 &11400000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_GameObject: {fileID: 0}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {fileID: 11500000, guid: ${SOUND_EVENT_SCRIPT}, type: 3}
  m_Name: ${name}
  m_EditorClassIdentifier: RiskOfMagic.Runtime::RiskOfMagic.Audio.SoundEvent
  clips: []
  category: ${category}
  volume: {x: 0.9, y: 1}
  pitch: {x: 0.95, y: 1.05}
  spatial: ${spatial ? 1 : 0}
  minDistance: 2
  maxDistance: ${maxDistance}
  cooldown: ${cooldown}
  maxSimultaneous: ${maxSim}
`;
}
const nativeMeta = guid => `fileFormatVersion: 2\nguid: ${guid}\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 11400000\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;

// ------------------------------------------------------------------ run
fs.mkdirSync(OUT, { recursive: true });
// Generated guids from a previous run count as "ours".
for (const f of fs.readdirSync(OUT).filter(f => f.endsWith('.wav.meta'))) generatedGuids.add(readGuid(path.join(OUT, f)));

// 1. Missing slots (new AudioConfig / EnemyDefinition fields), linked in their owner asset.
const slotDefaults = {
    uiBack: [false, 1, 0, 6, 40], uiOpen: [false, 1, 0.2, 1, 40], uiSlider: [false, 1, 0.06, 1, 40],
    enemyFootstep: [true, 0, 0.04, 6, 30], enemyFootstepHeavy: [true, 0, 0.08, 4, 60],
};
for (const [folder, stem, ownerRel, field, after] of newSlots) {
    const file = path.join(SOUNDS, folder, stem + '.asset');
    if (!fs.existsSync(file)) {
        const d = slotDefaults[stem] ?? [true, 0, 0.03, 6, 30];
        fs.writeFileSync(file, soundEventYaml(stem, ...d));
        fs.writeFileSync(file + '.meta', nativeMeta(guidOf(rel(file))));
    }
    const guid = readGuid(file + '.meta'), owner = path.join(PROJECT, ownerRel);
    let s = readText(owner);
    const line = `  ${field}: {fileID: 11400000, guid: ${guid}, type: 2}`;
    const existing = new RegExp(`^  ${field}: .*$`, 'm');
    if (existing.test(s)) {
        if (/\{fileID: 0\}/.test(s.match(existing)[0])) s = s.replace(existing, line);
    } else s = s.replace(new RegExp(`^(  ${after}: .*)$`, 'm'), `$1\n${line}`);
    writeText(owner, s);
}

// 2. Slot owners: every SoundEvent reference in configs, prefabs and AudioConfig.
const slotByGuid = new Map();
for (const f of walk(SOUNDS).filter(f => f.endsWith('.asset.meta'))) slotByGuid.set(readGuid(f), f.slice(0, -5));
const owners = new Map(); // slot file -> [key]
const scan = [...walk(path.join(PROJECT, 'Configs')).filter(f => f.endsWith('.asset')), ...walk(path.join(PROJECT, 'Prefabs')).filter(f => f.endsWith('.prefab')), path.join(PROJECT, 'Resources/AudioConfig.asset')];
for (const f of scan) {
    const owner = f.endsWith('AudioConfig.asset') ? 'AudioConfig' : path.basename(f).replace(/\.(asset|prefab)$/, '');
    for (const m of readText(f).matchAll(/^\s+(\w+): \{fileID: 11400000, guid: (\w+), type: 2\}/gm)) {
        const slot = slotByGuid.get(m[2]);
        if (!slot) continue;
        if (!owners.has(slot)) owners.set(slot, []);
        owners.get(slot).push(`${owner}.${m[1]}`);
    }
}
// Orphan slots (renamed skills): key from the file name.
for (const slot of slotByGuid.values()) if (!owners.has(slot)) {
    const stem = path.basename(slot, '.asset'), i = stem.lastIndexOf('_');
    owners.set(slot, [path.basename(path.dirname(slot)) === 'Global' ? `AudioConfig.${stem}` : `${stem.slice(0, i)}.${stem.slice(i + 1)}`]);
}

// 3. Fill.
let filled = 0, skipped = [], unmatched = [];
for (const [slot, keys] of owners) {
    let rule = null;
    for (const key of keys) { rule = rules.find(r => r[0].test(key)); if (rule) break; }
    if (!rule) { unmatched.push(keys[0]); continue; }
    const [, recipe, volume, extra = {}] = rule;
    if (recipe === 'skip') continue;
    const clips = recipe === null ? null : typeof recipe === 'string' ? clipsFor(recipe) : packClips(recipe.pack);
    if (writeSlot(slot, clips, volume, extra)) filled++; else skipped.push(keys[0]);
}

// 4. Music (AudioConfig MusicTracks, only when empty).
const cfgPath = path.join(PROJECT, 'Resources/AudioConfig.asset');
let cfg = readText(cfgPath);
for (const [field, [recipe, volume]] of Object.entries(music)) {
    const re = new RegExp(`(  ${field}:\\n    clip: )\\{fileID: 0\\}(\\n    volume: )[\\d.]+`);
    if (re.test(cfg)) cfg = cfg.replace(re, `$1${ref(clipsFor(recipe)[0])}$2${volume}`);
}
writeText(cfgPath, cfg);

console.log(`\nSlots filled: ${filled}. Left alone (hand-plugged): ${skipped.length}. Unmatched: ${unmatched.length}`);
if (unmatched.length) console.log('  ' + unmatched.join('\n  '));
