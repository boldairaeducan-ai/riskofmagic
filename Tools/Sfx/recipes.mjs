// Sound recipes: name -> (variant) => Float32Array. Grimdark medieval fantasy palette.
import {
    SR, R, RI, rnd, buf, filt, noise, brown, osc, fm, pluck, partials, voice, env, ad, ar, bell, gain, drive, mix, layer,
    reverse, reverb, loopify, lerp, clamp
} from './dsp.mjs';

const exp = (a, b, t, d) => a * Math.pow(b / a, clamp(t / d, 0, 1)); // exponential glide a -> b over d seconds

// ------------------------------------------------------------------ building blocks
function whoosh(dur, f0, f1, q = 1.1, peak = 0.55) {
    const x = noise(dur);
    filt(x, 'bp', t => exp(f0, f1, t, dur), q);
    filt(x, 'lp', 6000);
    return env(x, bell(dur, peak, 2));
}
function thud(f0, dur = 0.35, click = 0.4) {
    const body = env(osc(dur, t => exp(f0, f0 * 0.4, t, dur * 0.6)), ad(0.002, dur / 5));
    const n = env(filt(noise(0.12), 'lp', 1400), ad(0.001, 0.025));
    const c = env(filt(noise(0.01), 'hp', 2500), ad(0.0005, 0.002));
    return layer(dur, [body, 1], [n, 0.6], [c, click]);
}
function metal(base, dur = 0.8, bright = 1) {
    const p = partials(dur, base, [[1, 0.6, 0.35], [2.76, 0.5, 0.22], [5.4, 0.35 * bright, 0.12], [8.93, 0.25 * bright, 0.07], [13.3, 0.15 * bright, 0.04]], 0.01);
    const hit = env(filt(noise(0.03), 'hp', 3000), ad(0.0005, 0.006));
    return layer(dur, [p, 1], [hit, 0.5]);
}
function crackle(dur, density = 300, fLow = 1500) {
    const x = buf(dur);
    const count = Math.round(density * dur);
    for (let k = 0; k < count; k++) {
        const at = Math.floor(rnd() * x.length), a = R(0.2, 1) * (1 - at / x.length * 0.6), len = RI(20, 90);
        for (let i = 0; i < len && at + i < x.length; i++) x[at + i] += a * (rnd() * 2 - 1) * Math.exp(-i / (len / 4));
    }
    return filt(x, 'hp', fLow);
}
function shimmer(dur, lo = 2000, hi = 6000, n = 8, tau = 0.25) {
    const x = buf(dur);
    for (let k = 0; k < n; k++) {
        const f = R(lo, hi), at = R(0, dur * 0.5), ph = rnd(), trem = R(6, 14);
        for (let i = Math.floor(at * SR); i < x.length; i++) {
            const t = i / SR - at;
            x[i] += Math.exp(-t / tau) * Math.sin(2 * Math.PI * (f * t + ph)) * (0.6 + 0.4 * Math.sin(2 * Math.PI * trem * t)) / n;
        }
    }
    return x;
}
function bubbles(dur, count = 12, fLo = 300, fHi = 900) {
    let x = buf(dur);
    for (let k = 0; k < count; k++) {
        const f = R(fLo, fHi), len = R(0.03, 0.07);
        const b = env(osc(len, t => f * (1 + t * 25)), ad(0.002, len / 3));
        x = mix(x, b, R(0.3, 1), R(0, dur - len));
    }
    return x;
}
function sub(f0, f1, dur, tau) { return env(osc(dur, t => exp(f0, f1, t, dur)), ad(0.003, tau)); }
function rubble(dur, density = 60) {
    let x = buf(dur);
    for (let k = 0; k < density * dur; k++) {
        const at = R(0, dur * 0.8), len = R(0.01, 0.04);
        const c = env(filt(noise(len), 'bp', R(300, 1800), 2), ad(0.0005, len / 4));
        x = mix(x, c, R(0.2, 1) * (1 - at / dur), at);
    }
    return x;
}
function chord(dur, freqs, shape = 'saw', detune = 0.004, cutoff = 1800) {
    let x = buf(dur);
    for (const f of freqs) for (const d of [-detune, detune]) x = mix(x, osc(dur, f * (1 + d), shape, rnd()), 1 / freqs.length);
    return filt(x, 'lp', cutoff);
}
const note = n => 440 * Math.pow(2, (n - 69) / 12);

// ------------------------------------------------------------------ melee / movement
const swingLight = () => whoosh(R(0.16, 0.22), R(700, 900), R(2600, 3400), 1.2, 0.45);
const swingBlade = () => {
    const dur = R(0.22, 0.28);
    const ring = env(partials(0.3, R(3000, 3600), [[1, 0.5, 0.08], [1.48, 0.4, 0.06], [2.13, 0.3, 0.04]], 0.01), ad(0.002, 0.06));
    return layer(0.4, [whoosh(dur, R(800, 1000), R(2800, 3600), 1.2, 0.45), 1], [ring, 0.18, dur * 0.35]);
};
const swingHeavy = () => {
    const dur = R(0.34, 0.42);
    return layer(dur, [whoosh(dur, R(220, 280), R(800, 1000), 0.9, 0.55), 1], [env(filt(brown(dur), 'lp', 300), bell(dur, 0.55)), 0.6]);
};
const whirl = () => {
    const dur = 0.9, x = whoosh(dur, 400, 1800, 1, 0.5);
    return env(x, t => 0.5 + 0.5 * Math.sin(2 * Math.PI * 7 * t - Math.PI / 2));
};
const dashLight = () => layer(0.35, [whoosh(0.3, R(500, 700), R(1600, 2000), 1, 0.35), 1], [env(filt(noise(0.1), 'hp', 3500), ad(0.005, 0.03)), 0.25]);
const dashHeavy = () => layer(0.6, [whoosh(0.5, 200, 800, 0.9, 0.35), 1], [sub(80, 45, 0.3, 0.08), 0.8], [rubble(0.3, 30), 0.4]);
const clawSwipe = () => {
    let x = buf(0.5);
    for (let k = 0; k < 3; k++) {
        const w = whoosh(0.12, R(1200, 1600), R(3500, 4500), 1.4, 0.4);
        const scratch = env(filt(noise(0.08), 'bp', R(2500, 3500), 3), ad(0.002, 0.02));
        x = mix(x, layer(0.15, [w, 1], [scratch, 0.5, 0.06]), 1, k * 0.07);
    }
    return x;
};
const parry = () => layer(1, [metal(R(520, 620), 0.9), 1], [thud(160, 0.15), 0.5]);
const bladeImpact = () => layer(0.4, [thud(R(130, 170), 0.25), 0.8], [env(filt(noise(0.05), 'bp', 2400, 2), ad(0.001, 0.015)), 0.5], [metal(R(1500, 1900), 0.25, 0.5), 0.15]);
const axeImpact = () => layer(0.5, [thud(R(90, 120), 0.3), 1], [metal(R(700, 900), 0.4, 0.6), 0.25], [env(filt(noise(0.06), 'bp', 900, 1.5), ad(0.001, 0.02)), 0.6]);

// ------------------------------------------------------------------ ranged
const bowRelease = (heavy = false) => () => {
    const f = heavy ? R(85, 95) : R(110, 135);
    const string = env(filt(pluck(0.35, f, 0.993, 0.7), 'lp', 2500), ad(0.001, heavy ? 0.12 : 0.08));
    const slap = env(filt(noise(0.02), 'bp', 1800, 1.5), ad(0.0005, 0.005));
    const w = whoosh(heavy ? 0.3 : 0.2, 2500, 5000, 1.5, 0.2);
    return layer(0.45, [string, 1], [slap, 0.6], [w, heavy ? 0.6 : 0.35, 0.02]);
};
const arrowImpact = () => layer(0.3, [thud(R(170, 210), 0.18, 0.6), 1], [env(filt(noise(0.03), 'bp', R(1800, 2400), 2.5), ad(0.0005, 0.008)), 0.7],
    [env(filt(pluck(0.2, R(300, 380), 0.98, 0.3), 'lp', 1500), ad(0.001, 0.05)), 0.3, 0.005]);
const throwLight = () => whoosh(R(0.14, 0.18), R(1500, 1900), R(4000, 5000), 1.5, 0.3);
const throwHeavy = () => {
    const dur = R(0.38, 0.45), w = whoosh(dur, R(350, 450), R(1100, 1400), 1, 0.4);
    return env(w, t => 0.55 + 0.45 * Math.sin(2 * Math.PI * 15 * t));
};
const blowdart = () => layer(0.25, [env(filt(noise(0.06), 'bp', 900, 1.2), ad(0.003, 0.02)), 1], [whoosh(0.14, 3000, 6000, 2, 0.15), 0.5, 0.02]);
const spit = () => layer(0.35, [env(filt(noise(0.08), 'bp', 1100, 1.4), ad(0.004, 0.03)), 1], [bubbles(0.2, 4, 400, 900), 0.5, 0.02]);
const rockImpact = () => layer(1, [sub(90, 40, 0.5, 0.12), 1], [rubble(0.6, 80), 0.8], [env(filt(noise(0.1), 'lp', 1200), ad(0.001, 0.04)), 0.6]);

// ------------------------------------------------------------------ arcane / void
const arcaneCast = () => {
    const dur = R(0.28, 0.35), f0 = R(380, 460);
    const tone = env(fm(dur, t => exp(f0, f0 * 2.6, t, dur), 2.01, t => 3 * Math.exp(-t / 0.1)), ad(0.006, dur / 3));
    return reverb(layer(dur, [tone, 0.8], [shimmer(dur, 2500, 6000, 6, 0.12), 0.5], [whoosh(dur, 1500, 4000, 1.4, 0.3), 0.35]), 0.18, 0.6);
};
const arcaneImpact = (big = false) => () => {
    const dur = big ? 0.9 : 0.4, f0 = R(800, 1000);
    const drop = env(fm(dur, t => exp(f0, f0 * 0.2, t, dur * 0.5), 1.5, t => 4 * Math.exp(-t / 0.08)), ad(0.002, dur / 5));
    const n = env(filt(noise(dur), 'bp', t => exp(5000, 400, t, dur * 0.5), 1.2), ad(0.001, dur / 6));
    return reverb(layer(dur, [drop, 0.8], [n, 0.6], [sub(110, 50, dur, big ? 0.15 : 0.06), big ? 0.9 : 0.5], [shimmer(dur, 3000, 7000, 6, 0.1), 0.3]), big ? 0.35 : 0.2, big ? 1 : 0.6);
};
const voidCast = (dur = 0.7) => () => {
    const ring = osc(dur, R(31, 41));
    const d = chord(dur, [R(54, 58), R(81, 86)], 'saw', 0.008, 900);
    for (let i = 0; i < d.length; i++) d[i] *= 0.6 + 0.4 * ring[i];
    const swell = reverse(env(filt(noise(dur), 'bp', 700, 1.5), ad(0.001, dur / 3)));
    return env(reverb(layer(dur, [drive(d, 2), 0.8], [swell, 0.5]), 0.3, 1), t => (t < dur ? Math.min(1, t / (dur * 0.7)) : 1));
};
const voidImpact = () => {
    const dur = 0.7;
    const t1 = env(osc(dur, t => exp(220, 40, t, dur * 0.6), 'saw'), ad(0.002, 0.15));
    return reverb(layer(dur, [filt(drive(t1, 3), 'lp', 1500), 0.7], [env(filt(noise(dur), 'lp', t => exp(3000, 150, t, dur)), ad(0.001, 0.12)), 0.6], [sub(70, 35, dur, 0.2), 0.8]), 0.35, 1.1);
};
const voidBeam = () => {
    const dur = 1.3, hum = chord(dur, [55, 82.5, 110], 'saw', 0.01, 1200);
    const flutter = osc(dur, 23);
    for (let i = 0; i < hum.length; i++) hum[i] *= 0.7 + 0.3 * flutter[i];
    return env(layer(dur, [drive(hum, 2.5), 0.7], [env(filt(noise(dur), 'bp', 2500, 2), () => 0.4), 0.3]), ar(0.08, dur - 0.4, 0.3));
};
const curse = () => {
    const dur = 1.0;
    const whisper = voice(dur, t => 140 + 20 * Math.sin(t * 9), [[600, 6, 1], [1000, 8, 0.6], [2600, 10, 0.3]], { rasp: 3, jitter: 0.1 });
    const drone = chord(dur, [R(46, 50), R(69, 73)], 'saw', 0.01, 500);
    return reverb(env(layer(dur, [whisper, 0.6], [drone, 0.6]), bell(dur, 0.6, 1.5)), 0.4, 1.2);
};
const blink = () => {
    const dur = 0.3;
    const zap = env(osc(dur, t => exp(2200, 180, t, 0.15), 'tri'), ad(0.001, 0.07));
    return reverb(layer(dur, [zap, 0.6], [whoosh(0.2, 4000, 800, 1.5, 0.3), 0.5], [shimmer(dur, 3000, 6000, 4, 0.1), 0.3, 0.05]), 0.2, 0.5);
};
const timeWarp = () => {
    const dur = 1.0, c = chord(dur, [note(57), note(64), note(69)], 'tri', 0.003, 3000);
    const bend = buf(dur); // tape-stop: resample the chord with a slowing read head
    let pos = 0;
    for (let i = 0; i < bend.length; i++) {
        const t = i / SR, speed = exp(1.4, 0.25, t, dur);
        pos += speed; const k = Math.floor(pos) % c.length; bend[i] = c[k];
    }
    return reverb(env(layer(dur, [bend, 0.7], [shimmer(dur, 2500, 5000, 6, 0.3), 0.3]), t => (0.6 + 0.4 * Math.sin(2 * Math.PI * 9 * t)) * Math.min(1, (dur - t) * 4)), 0.35, 1);
};
const shieldMagic = () => {
    const dur = 0.7, hum = chord(dur, [110, 165, 220], 'saw', 0.006, 1);
    filt(hum, 'lp', t => exp(300, 2400, t, dur * 0.6), 1.5);
    return reverb(env(layer(dur, [hum, 0.6], [shimmer(dur, 2500, 6000, 8, 0.3), 0.5, 0.1]), ar(0.15, 0.3, 0.25)), 0.3, 0.9);
};

// ------------------------------------------------------------------ fire
const fireCast = (dur = 0.5) => () => {
    const roar = env(filt(brown(dur), 'lp', t => 300 + 2200 * bell(dur, 0.35, 1)(t), 0.9), bell(dur, 0.3, 1.5));
    return layer(dur, [roar, 1], [env(crackle(dur, 120), bell(dur, 0.4, 1)), 0.35], [whoosh(dur, 400, 1500, 0.8, 0.3), 0.4]);
};
const fireImpact = () => {
    const dur = 0.8;
    return layer(dur, [env(filt(brown(dur), 'lp', t => exp(2500, 200, t, dur)), ad(0.002, 0.18)), 1], [sub(100, 45, 0.4, 0.07), 0.6], [env(crackle(dur, 250), ad(0.01, 0.25)), 0.4]);
};
const flameBreath = () => {
    const dur = 1.4, roar = filt(brown(dur), 'lp', t => 1400 + 500 * Math.sin(t * 13), 0.9);
    return env(layer(dur, [roar, 1], [crackle(dur, 180), 0.3], [env(filt(noise(dur), 'bp', 900, 0.8), () => 0.3), 0.4]), ar(0.12, dur - 0.5, 0.38));
};
const fireCrackle = () => env(layer(1, [crackle(1, 260, 1200), 0.8], [env(filt(brown(1), 'lp', 600), () => 1), 0.4]), ar(0.1, 0.6, 0.3));
const explosion = (big = false) => () => {
    const dur = big ? 2.2 : 1.1;
    const body = env(filt(brown(dur), 'lp', t => exp(big ? 5000 : 3500, 150, t, dur * 0.7)), ad(0.002, big ? 0.35 : 0.18));
    const crack = env(filt(noise(0.05), 'hp', 1500), ad(0.0005, 0.01));
    return reverb(layer(dur, [drive(body, 2), 1], [sub(big ? 60 : 85, 28, dur, big ? 0.35 : 0.15), 1], [crack, 0.6], [env(rubble(dur, big ? 70 : 40), ad(0.05, dur / 3)), 0.5]), big ? 0.35 : 0.2, big ? 1.3 : 0.8);
};
const meteorFall = () => {
    const dur = 1.3;
    const whistle = env(osc(dur, t => exp(1900, 350, t, dur), 'sine'), t => Math.min(1, t / dur * 1.5));
    const roar = env(filt(brown(dur), 'lp', t => exp(300, 2000, t, dur)), t => Math.pow(t / dur, 1.5));
    return layer(dur, [whistle, 0.3], [roar, 1], [crackle(dur, 80), 0.2]);
};

// ------------------------------------------------------------------ frost
const frostCast = () => {
    const dur = 0.55;
    const glass = partials(dur, R(1300, 1600), [[1, 0.5, 0.3], [1.51, 0.4, 0.25], [2.37, 0.35, 0.2], [3.11, 0.25, 0.15], [4.2, 0.2, 0.1]], 0.004);
    const air = env(filt(noise(dur), 'hp', t => exp(2500, 7000, t, dur)), bell(dur, 0.3, 1.5));
    return reverb(layer(dur, [env(glass, ad(0.02, 0.2)), 0.7], [air, 0.5], [shimmer(dur, 4000, 8000, 6, 0.15), 0.4]), 0.25, 0.8);
};
const frostImpact = () => {
    const dur = 0.6; let x = buf(dur);
    for (let k = 0; k < 45; k++) {
        const at = Math.pow(rnd(), 2) * 0.3, len = R(0.005, 0.025);
        x = mix(x, env(filt(noise(len), 'bp', R(2500, 9000), 4), ad(0.0003, len / 4)), R(0.3, 1), at);
    }
    return reverb(layer(dur, [x, 1], [thud(R(160, 200), 0.2), 0.5], [env(filt(noise(0.2), 'hp', 3000), ad(0.001, 0.05)), 0.4]), 0.2, 0.6);
};

// ------------------------------------------------------------------ nature / poison
const poisonCast = () => {
    const dur = 0.6;
    return layer(dur, [env(filt(noise(dur), 'bp', t => exp(800, 2200, t, dur), 1.2), bell(dur, 0.35, 1.5)), 0.6], [bubbles(dur, 14, 250, 700), 0.8]);
};
const poisonSplat = (big = false) => () => {
    const dur = big ? 0.9 : 0.5;
    return layer(dur, [env(filt(noise(dur), 'lp', t => exp(3000, 400, t, dur)), ad(0.001, big ? 0.1 : 0.05)), 1], [bubbles(dur, big ? 18 : 8, 200, 600), 0.7, 0.03], [sub(120, 60, 0.2, 0.04), 0.4]);
};
const poisonCloud = () => {
    const dur = 1.5;
    return env(layer(dur, [filt(noise(dur), 'bp', t => 1600 + 600 * Math.sin(t * 3), 0.7), 0.6], [bubbles(dur, 20, 150, 500), 0.6]), ar(0.3, 0.7, 0.5));
};
const vineWhip = () => {
    const dur = 0.4, w = whoosh(0.22, 600, 3500, 1, 0.8);
    const crack = env(filt(noise(0.02), 'hp', 1800), ad(0.0003, 0.004));
    return layer(dur, [w, 0.8], [crack, 1, 0.2], [creak(0.3), 0.3, 0.05]);
};
function creak(dur) {
    const x = buf(dur); let ph = 0;
    for (let i = 0; i < x.length; i++) {
        const t = i / SR, rate = 40 + 30 * Math.sin(t * 7 + 1);
        ph += rate / SR; if (ph >= 1) { ph -= 1; x[i] = R(0.5, 1); }
    }
    return env(filt(filt(x, 'bp', 700, 4), 'lp', 2000), bell(dur, 0.5, 1));
}
const vineGrow = () => {
    const dur = 0.8; let rustle = noise(dur);
    filt(rustle, 'bp', 3500, 0.8);
    let g = 0; env(rustle, t => { if (rnd() < 0.002) g = R(0.3, 1); g *= 0.9995; return g; });
    return layer(dur, [rustle, 0.6], [creak(dur), 0.7], [env(filt(brown(dur), 'lp', 250), bell(dur, 0.4)), 0.5]);
};
const smokePoof = () => layer(0.7, [env(filt(noise(0.7), 'lp', t => exp(2000, 400, t, 0.6)), ad(0.01, 0.15)), 1], [env(filt(noise(0.7), 'hp', 3000), ad(0.02, 0.2)), 0.3], [sub(90, 50, 0.3, 0.05), 0.4]);

// ------------------------------------------------------------------ holy
const holyCast = () => {
    const dur = 0.9, c = chord(dur, [note(57), note(64), note(69), note(76)], 'saw', 0.004, 2200);
    const b = partials(dur, note(81), [[1, 0.5, 0.4], [2.01, 0.3, 0.3], [3.0, 0.2, 0.2], [4.2, 0.1, 0.1]], 0.002);
    return reverb(layer(dur, [env(c, ar(0.12, 0.4, 0.35)), 0.6], [b, 0.4, 0.05], [shimmer(dur, 3000, 6000, 6, 0.3), 0.3]), 0.35, 1.1);
};
const holyImpact = () => {
    const dur = 1.2;
    const b = partials(dur, R(380, 420), [[1, 0.6, 0.6], [2.0, 0.4, 0.45], [2.4, 0.35, 0.35], [3.0, 0.3, 0.3], [4.5, 0.2, 0.2], [5.9, 0.1, 0.12]], 0.002);
    return reverb(layer(dur, [b, 0.8], [thud(110, 0.3), 0.7], [shimmer(dur, 3000, 6000, 6, 0.25), 0.3]), 0.35, 1.2);
};
const holyChoir = () => {
    const dur = 1.8; let x = buf(dur);
    for (const n of [57, 64, 69, 73, 76]) {
        const v = voice(dur, t => note(n) * (1 + 0.006 * Math.sin(2 * Math.PI * 5.2 * t + n)), [[800, 5, 1], [1150, 6, 0.6], [2900, 8, 0.2]], { rasp: 0.1, jitter: 0.004, shimmer: 0.05 });
        x = mix(x, v, 0.25);
    }
    return reverb(env(layer(dur, [x, 1], [shimmer(dur, 3000, 6000, 10, 0.5), 0.2]), ar(0.35, 0.9, 0.55)), 0.45, 1.4);
};
const holySwing = () => layer(0.9, [swingBlade(), 1], [partials(0.8, note(81), [[1, 0.4, 0.3], [2.0, 0.2, 0.2]], 0.002), 0.2, 0.08]);

// ------------------------------------------------------------------ storm
const lightning = (big = false) => () => {
    const dur = big ? 1.8 : 0.6, crack = buf(big ? 0.25 : 0.12);
    let hold = 0;
    for (let i = 0; i < crack.length; i++) { if (i % 90 === 0) hold = R(0.2, 1); crack[i] = (rnd() * 2 - 1) * hold * Math.exp(-i / SR / (big ? 0.07 : 0.035)); }
    filt(crack, 'hp', 900);
    const rumble = env(filt(brown(dur), 'lp', big ? 220 : 400), ad(0.03, big ? 0.5 : 0.15));
    return reverb(layer(dur, [drive(crack, 3), 1], [rumble, big ? 1.2 : 0.5, 0.02]), big ? 0.3 : 0.15, big ? 1.3 : 0.6);
};
const shockwave = () => reverb(layer(1.2, [sub(55, 28, 1.2, 0.3), 1.2], [rubble(0.9, 90), 0.7], [env(filt(noise(1), 'lp', t => exp(2500, 120, t, 0.8)), ad(0.002, 0.2)), 0.8]), 0.25, 1.1);
const areaPulse = () => reverb(layer(0.8, [sub(120, 70, 0.6, 0.15), 0.8], [env(filt(noise(0.6), 'bp', t => exp(500, 1500, t, 0.5), 1), bell(0.6, 0.3)), 0.4]), 0.2, 0.8);
const warHorn = () => {
    const dur = 1.4; let x = buf(dur);
    for (const f of [98, 147]) x = mix(x, osc(dur, t => f * (1 + 0.008 * Math.sin(2 * Math.PI * 5 * t)) * (t < 0.08 ? 0.97 + t * 0.4 : 1), 'saw'), 0.5);
    filt(x, 'lp', t => (t < 0.15 ? lerp(300, 2600, t / 0.15) : 1500), 1.2);
    return reverb(env(drive(x, 1.5), ar(0.06, 0.9, 0.4)), 0.35, 1.2);
};
const warCry = () => {
    const dur = 1.1;
    const v = voice(dur, t => 115 * (1 + 0.15 * bell(dur, 0.2, 1)(t)), [[650, 4, 1], [1100, 5, 0.7], [2500, 7, 0.3]], { rasp: 0.6, jitter: 0.03 });
    return reverb(layer(dur, [env(drive(v, 2), ar(0.05, 0.6, 0.4)), 1], [warHorn(), 0.35]), 0.3, 1.1);
};
const wings = () => {
    const dur = 0.9, x = whoosh(dur, 250, 700, 0.8, 0.4);
    return layer(dur, [env(x, t => Math.pow(0.5 + 0.5 * Math.sin(2 * Math.PI * 5 * t), 2)), 1], [env(filt(noise(dur), 'hp', 3000), t => 0.3 * Math.pow(0.5 + 0.5 * Math.sin(2 * Math.PI * 5 * t), 4)), 0.4]);
};
const telegraph = () => {
    const dur = 0.7, x = osc(dur, 90, 'saw');
    filt(x, 'lp', 400);
    return env(drive(x, 2), t => bell(dur, 0.7, 1)(t) * (0.6 + 0.4 * Math.sin(2 * Math.PI * 10 * t)));
};
const arrowRain = () => {
    let x = buf(1.4);
    for (let k = 0; k < 14; k++) {
        const at = R(0, 0.9);
        x = mix(x, whoosh(0.25, 3000, 1500, 2, 0.8), 0.3, at);
        x = mix(x, arrowImpact(), R(0.3, 0.6), at + 0.25);
    }
    return x;
};
const grapple = () => {
    let x = whoosh(0.5, 800, 2500, 1, 0.3);
    for (let k = 0; k < 16; k++) x = mix(x, metal(R(2500, 4000), 0.08, 0.6), R(0.1, 0.25), 0.05 + k * 0.025);
    return x;
};
const darkBolt = () => layer(0.5, [voidCast(0.35)(), 0.8], [whoosh(0.3, 600, 2000, 1, 0.3), 0.6]);

// ------------------------------------------------------------------ creatures
const F = { // formant sets
    beast: [[500, 4, 1], [900, 5, 0.7], [2200, 7, 0.25]],
    ogre: [[350, 4, 1], [700, 5, 0.6], [1800, 6, 0.2]],
    human: [[700, 5, 1], [1150, 6, 0.6], [2600, 8, 0.25]],
    ghoul: [[550, 3, 1], [1300, 4, 0.8], [2900, 6, 0.4]],
    wolf: [[800, 4, 1], [1500, 5, 0.7], [3000, 6, 0.3]],
    dragon: [[300, 3, 1], [650, 4, 0.8], [1600, 5, 0.4]],
    oo: [[350, 6, 1], [800, 7, 0.5], [2400, 8, 0.15]],
};
/** kind: hurt | death | spawn | attack. */
function creature(kind, f0, formants, rasp = 0.5, scale = 1) {
    const dur = { hurt: 0.32, death: 1.0, spawn: 0.9, attack: 0.45 }[kind] * scale;
    const contour = {
        hurt: t => f0 * (1.4 - 0.6 * t / dur),
        death: t => f0 * exp(1.2, 0.45, t, dur),
        spawn: t => f0 * (0.8 + 0.5 * bell(dur, 0.6, 1)(t)),
        attack: t => f0 * (1 + 0.3 * bell(dur, 0.3, 1)(t)),
    }[kind];
    const v = voice(dur, contour, formants, { rasp, jitter: 0.05 + rasp * 0.05 });
    const shape = { hurt: ad(0.01, 0.1), death: ar(0.04, dur * 0.4, dur * 0.55), spawn: ar(0.2, dur * 0.4, dur * 0.4), attack: ar(0.03, dur * 0.4, dur * 0.5) }[kind];
    let x = env(drive(v, 1.8), shape);
    if (scale > 1.3) x = reverb(x, 0.25, 1.2);
    return x;
}
function boneRattle(dur = 0.5, density = 60, f = 1800) {
    let x = buf(dur);
    for (let k = 0; k < density * dur; k++) {
        const len = R(0.006, 0.02);
        x = mix(x, env(filt(noise(len), 'bp', R(f * 0.6, f * 1.5), 5), ad(0.0003, len / 3)), R(0.3, 1), Math.pow(rnd(), 1.3) * dur * 0.85);
    }
    return x;
}
function chitter(dur = 0.4, rate = 35) {
    let x = buf(dur);
    for (let t = 0; t < dur * 0.9; t += 1 / rate * R(0.7, 1.3)) {
        const len = R(0.004, 0.01);
        x = mix(x, env(filt(noise(len), 'bp', R(3000, 6000), 6), ad(0.0002, len / 3)), R(0.4, 1), t);
    }
    return layer(dur, [x, 1], [env(filt(noise(dur), 'hp', 4000), bell(dur, 0.4)), 0.3]);
}
const hiss = (dur = 0.6) => env(filt(noise(dur), 'bp', 5000, 1.2), bell(dur, 0.25, 1));
function woodCrack(dur = 0.6) {
    return layer(dur, [creak(dur), 1], [env(filt(noise(0.05), 'bp', 1200, 2), ad(0.0005, 0.01)), 0.8, dur * 0.4], [rubble(dur, 25), 0.4]);
}

// ------------------------------------------------------------------ UI / global feedback
const tick = () => layer(0.06, [env(filt(noise(0.03), 'bp', 3200, 3), ad(0.0003, 0.005)), 1], [env(osc(0.05, 1900), ad(0.0005, 0.012)), 0.4]);
const critTick = () => layer(0.3, [tick(), 0.7], [metal(R(2400, 2800), 0.25, 0.4), 0.5]);
const killConfirm = () => layer(0.5, [thud(90, 0.25, 0.2), 0.8], [partials(0.5, note(76), [[1, 0.5, 0.15], [2.0, 0.2, 0.1]], 0), 0.35, 0.01]);
const fleshHit = () => layer(0.3, [thud(R(120, 160), 0.2, 0.3), 1], [env(filt(noise(0.06), 'bp', R(900, 1300), 1.5), ad(0.001, 0.02)), 0.5]);
const fleshCrit = () => layer(0.4, [fleshHit(), 1], [env(filt(noise(0.08), 'bp', 2000, 2), ad(0.001, 0.03)), 0.6, 0.01], [bones(), 0.4]);
function bones() { return boneRattle(0.12, 120, 1400); }
const killImpact = () => layer(0.6, [thud(80, 0.4, 0.3), 1], [poisonSplat()(), 0.4], [bones(), 0.3]);
const playerHurt = () => layer(0.4, [thud(R(70, 90), 0.3, 0.2), 1], [env(filt(voice(0.22, t => 125 - 60 * t, F.human, { rasp: 0.4 }), 'lp', 1800), ad(0.01, 0.07)), 0.5]);
const heartbeat = () => { let x = buf(1.6); for (const at of [0, 0.25, 0.8, 1.05]) x = mix(x, sub(70, 45, 0.25, 0.05), at % 0.8 === 0 ? 1 : 0.7, at); return x; };
const playerDowned = () => reverb(layer(2, [heartbeat(), 1], [env(chord(2, [note(45), note(48)], 'saw', 0.006, 600), ar(0.3, 0.8, 0.8)), 0.4]), 0.3, 1.2);
const arpeggio = (notes, step = 0.09, tau = 0.5, base = 'bell') => {
    let x = buf(notes.length * step + tau * 3);
    notes.forEach((n, i) => {
        const p = base === 'bell'
            ? partials(tau * 3, note(n), [[1, 0.6, tau], [2.0, 0.3, tau * 0.6], [3.01, 0.15, tau * 0.4], [4.1, 0.08, tau * 0.25]], 0.001)
            : env(filt(pluck(tau * 3, note(n), 0.997, 0.3), 'lp', 3000), ad(0.001, tau));
        x = mix(x, p, 0.5, i * step);
    });
    return x;
};
const revived = () => reverb(layer(1.4, [arpeggio([60, 64, 67, 72], 0.1, 0.4), 1], [shimmer(1.2, 3000, 6000, 8, 0.4), 0.3, 0.2]), 0.35, 1.1);
const playerDeath = () => reverb(layer(3, [sub(70, 25, 2.5, 0.6), 1], [env(chord(3, [note(38), note(41), note(45)], 'saw', 0.008, 500), ar(0.05, 1, 1.8)), 0.6], [thud(60, 0.5), 0.8]), 0.4, 1.4);
const levelUp = () => reverb(arpeggio([76, 83], 0.12, 0.35), 0.3, 1);
const coin = () => { let x = buf(0.4); for (let k = 0; k < RI(1, 2); k++) x = mix(x, partials(0.35, R(2800, 3400), [[1, 0.6, 0.1], [1.34, 0.4, 0.08], [2.1, 0.3, 0.05], [3.5, 0.15, 0.03]], 0.002), 0.7, k * R(0.04, 0.07)); return x; };
const purchase = () => { let x = buf(0.6); for (let k = 0; k < 5; k++) x = mix(x, coin(), R(0.4, 0.8), k * R(0.04, 0.07)); return x; };
const pickup = (notes, extra = false) => () => {
    let x = arpeggio(notes, 0.075, 0.3, 'pluck');
    x = mix(x, arpeggio(notes.map(n => n + 12), 0.075, 0.3), 0.4);
    if (extra) x = mix(x, shimmer(1.2, 3000, 7000, 12, 0.5), 0.3, 0.1);
    return reverb(x, extra ? 0.4 : 0.25, extra ? 1.2 : 0.8);
};
const bossPickup = () => reverb(layer(2.5, [gong(55, 2.2), 1], [pickup([57, 60, 64, 69])(), 0.6, 0.3]), 0.3, 1.2);
function gong(f, dur) { return partials(dur, f, [[1, 0.6, dur * 0.4], [1.5, 0.4, dur * 0.3], [2.25, 0.35, dur * 0.25], [2.9, 0.25, dur * 0.2], [4.1, 0.2, dur * 0.12], [5.6, 0.1, dur * 0.08]], 0.004); }
const teleActivated = () => {
    const dur = 3, d = chord(dur, [note(33), note(40), note(45)], 'saw', 0.006, 1);
    filt(d, 'lp', t => exp(150, 1600, t, dur * 0.8), 1.4);
    return reverb(env(layer(dur, [drive(d, 1.5), 1], [sub(55, 55, dur, 2), 0.6]), ar(0.8, 1.4, 0.8)), 0.35, 1.3);
};
const teleCharged = () => {
    const dur = 2.4; let x = buf(dur);
    [45, 52, 57, 64, 69].forEach((n, i) => { x = mix(x, env(chord(dur - i * 0.3, [note(n)], 'saw', 0.004, 2000), ar(0.25, 0.6, 0.8)), 0.4, i * 0.3); });
    return reverb(layer(3, [x, 1], [gong(note(57), 2), 0.5, 1.6]), 0.4, 1.3);
};
const teleReady = () => reverb(gong(note(45), 3), 0.4, 1.4);
// Giant chains snapping: a heavy iron crack, links clattering, a rising rattle as they are yanked back into the sky.
const chainBreak = () => {
    let x = layer(3.2, [thud(55, 0.7, 0.9), 1], [metal(180, 1.4, 1.3), 0.8], [crackle(0.25, 900, 2500), 0.7]);
    for (let k = 0; k < 9; k++) x = mix(x, metal(R(320, 900), R(0.2, 0.5), 1.4), R(0.2, 0.45), 0.15 + k * R(0.07, 0.14));
    x = mix(x, whoosh(1.8, 300, 2400, 1.2, 0.7), 0.5, 0.4);
    return reverb(x, 0.35, 1.3);
};
// Warp out: noise rushing up into a reversed gong swell, sparkles on top; warp in: a falling whoosh into a deep thump and a gong.
const teleDepart = () => {
    const dur = 1.6;
    const full = reverse(reverb(gong(note(57), 1.4), 0.4, 1.0));
    const swell = full.subarray(Math.max(0, full.length - Math.round(dur * SR))); // peaks with the whoosh
    return layer(dur + 0.2, [whoosh(dur, 160, 6500, 1.3, 0.85), 1], [shimmer(dur, 2500, 8000, 14, 0.7), 0.5, 0.2], [swell, 0.7], [sub(40, 110, dur, 2), 0.5]);
};
const teleArrive = () => reverb(layer(2.6, [whoosh(0.5, 5000, 200, 1.2, 0.2), 0.8], [thud(70, 0.6, 0.5), 1, 0.45], [gong(note(45), 2), 0.45, 0.45],
    [shimmer(1.2, 3000, 7000, 10, 0.4), 0.4, 0.45]), 0.35, 1.2);
const gameOver = () => {
    let x = buf(5);
    for (const at of [0, 1.6]) x = mix(x, gong(note(33), 3.2), at ? 0.7 : 1, at);
    x = mix(x, env(chord(5, [note(33), note(36), note(40)], 'saw', 0.008, 500), ar(0.5, 2.5, 2)), 0.5);
    return reverb(x, 0.45, 1.5);
};
const victory = () => {
    let x = arpeggio([57, 61, 64, 69, 73, 76], 0.14, 0.7);
    x = mix(x, env(chord(4, [note(45), note(52), note(57), note(61)], 'saw', 0.006, 1800), ar(0.6, 1.8, 1.5)), 0.4, 0.3);
    return reverb(x, 0.45, 1.5);
};
const howl = () => {
    const dur = 1.4;
    const v = voice(dur, t => 200 * (1 + 0.5 * bell(dur, 0.4, 1)(t)), F.oo, { rasp: 1.5, jitter: 0.02 });
    const wind = filt(noise(dur), 'bp', t => 600 + 900 * bell(dur, 0.4, 1)(t), 3);
    return reverb(env(layer(dur, [v, 0.7], [wind, 0.6]), ar(0.15, 0.7, 0.5)), 0.4, 1.3);
};
const heavyStep = () => layer(0.5, [sub(R(55, 65), 35, 0.4, 0.07), 1], [env(filt(noise(0.15), 'lp', 900), ad(0.002, 0.04)), 0.6], [rubble(0.25, 40), 0.35, 0.01]);
const skitter = () => { let x = buf(0.12); for (let k = 0; k < 3; k++) x = mix(x, env(filt(noise(0.008), 'bp', R(2500, 4500), 5), ad(0.0002, 0.002)), R(0.5, 1), k * R(0.02, 0.035)); return x; };

// ------------------------------------------------------------------ music beds (loops)
function drone(sec, roots, cutoff, seedPulse = 0) {
    const loop = sec, total = sec + 4; let x = buf(total);
    for (const [n, g] of roots) {
        const c = chord(total, [note(n)], 'saw', 0.005, 1);
        const lfo = 2 / loop; // whole cycles per loop
        filt(c, 'lp', t => cutoff * (0.6 + 0.4 * Math.sin(2 * Math.PI * lfo * t + n)), 1.2);
        x = mix(x, c, g);
    }
    const air = filt(noise(total), 'bp', t => 900 + 500 * Math.sin(2 * Math.PI * t / loop * 3), 2);
    x = mix(x, air, 0.05);
    if (seedPulse) for (let t = 0; t < total; t += seedPulse) x = mix(x, sub(55, 40, 1, 0.25), 0.5, t);
    return loopify(reverb(x, 0.5, 1.6), loop);
}
const menuMusic = () => drone(48, [[33, 0.5], [40, 0.3], [45, 0.25], [48, 0.12]], 700);
const stageMusic = () => drone(64, [[31, 0.5], [38, 0.3], [43, 0.2], [46, 0.12]], 600, 8);
const bossMusic = () => {
    const loop = 16, total = loop + 2; let x = buf(total);
    const bpm = 120, beat = 60 / bpm;
    for (let b = 0; b * beat < total; b++) {
        const t = b * beat;
        if (b % 4 === 0 || b % 4 === 2.5) x = mix(x, layer(0.6, [sub(70, 40, 0.5, 0.12), 1], [env(filt(noise(0.2), 'lp', 600), ad(0.002, 0.05)), 0.5]), 0.9, t);
        if (b % 4 === 2) x = mix(x, layer(0.4, [env(filt(noise(0.3), 'bp', 1800, 0.8), ad(0.001, 0.08)), 1], [sub(180, 120, 0.2, 0.04), 0.5]), 0.5, t);
        x = mix(x, env(filt(noise(0.05), 'hp', 6000), ad(0.001, 0.01)), 0.15, t + beat / 2);
        if (b % 8 === 7) x = mix(x, sub(70, 40, 0.5, 0.1), 0.7, t + beat / 2);
    }
    const d = chord(total, [note(33), note(40)], 'saw', 0.006, 500);
    x = mix(x, drive(d, 1.5), 0.25);
    return loopify(reverb(x, 0.25, 1), loop);
};

// ------------------------------------------------------------------ registry
export const RECIPES = {
    swing_light: swingLight, swing_blade: swingBlade, swing_heavy: swingHeavy, whirl, dash_light: dashLight, dash_heavy: dashHeavy,
    claw_swipe: clawSwipe, parry, blade_impact: bladeImpact, axe_impact: axeImpact,
    bow_release: bowRelease(false), bow_heavy: bowRelease(true), arrow_impact: arrowImpact, throw_light: throwLight, throw_heavy: throwHeavy,
    blowdart, spit, rock_impact: rockImpact,
    arcane_cast: arcaneCast, arcane_impact: arcaneImpact(false), arcane_burst: arcaneImpact(true),
    void_cast: voidCast(0.7), void_impact: voidImpact, void_beam: voidBeam, curse, blink, time_warp: timeWarp, shield_magic: shieldMagic,
    dark_bolt: darkBolt,
    fire_cast: fireCast(0.5), fire_ignite: fireCast(0.35), fire_impact: fireImpact, flame_breath: flameBreath, fire_crackle: fireCrackle,
    explosion_small: explosion(false), explosion_big: explosion(true), meteor_fall: meteorFall,
    frost_cast: frostCast, frost_impact: frostImpact,
    poison_cast: poisonCast, poison_splat: poisonSplat(false), poison_burst: poisonSplat(true), poison_cloud: poisonCloud,
    vine_whip: vineWhip, vine_grow: vineGrow, smoke_poof: smokePoof,
    holy_cast: holyCast, holy_impact: holyImpact, holy_choir: holyChoir, holy_swing: holySwing,
    lightning: lightning(false), lightning_strike: lightning(true), shockwave, area_pulse: areaPulse, war_horn: warHorn, war_cry: warCry,
    telegraph, arrow_rain: arrowRain, grapple, howl, wings,
    tick, crit_tick: critTick, kill_confirm: killConfirm, flesh_hit: fleshHit, flesh_crit: fleshCrit, kill_impact: killImpact,
    player_hurt: playerHurt, player_downed: playerDowned, player_revived: revived, player_death: playerDeath, level_up: levelUp,
    coin, purchase, pickup_common: pickup([72]), pickup_uncommon: pickup([67, 74]), pickup_rare: pickup([64, 69, 76]),
    pickup_legendary: pickup([57, 64, 69, 73, 76], true), pickup_boss: bossPickup,
    tele_activated: teleActivated, tele_charged: teleCharged, tele_ready: teleReady, tele_depart: teleDepart, chain_break: chainBreak, tele_arrive: teleArrive, game_over: gameOver, victory,
    heavy_step: heavyStep, skitter,
    music_menu: menuMusic, music_stage: stageMusic, music_boss: bossMusic,
};

/** Creature voices: <prefix>_<kind> for each enemy family. */
const families = {
    ghoul: k => creature(k, 105, F.ghoul, 1.2),
    ogre: k => creature(k, 65, F.ogre, 0.6, 1.3),
    wolf: k => k === 'attack' ? layer(0.6, [creature(k, 170, F.wolf, 1.4), 1], [clawSwipe(), 0.3, 0.15]) : creature(k, 190, F.wolf, 1.0),
    assassin: k => k === 'attack' ? layer(0.5, [creature('hurt', 150, F.human, 0.3), 0.5], [swingBlade(), 0.8, 0.1]) : creature(k, 140, F.human, 0.35),
    pyromancer: k => k === 'attack' ? fireCast(0.5)() : layer(1.2, [creature(k, 120, F.human, 0.5), 1], [fireCrackle(), 0.2]),
    skeleton: k => k === 'attack' ? bowRelease(false)() : layer(1, [boneRattle(k === 'death' ? 0.9 : 0.35, 70), 1], [k === 'spawn' ? rubble(0.6, 30) : buf(0.1), 0.6]),
    spider: k => k === 'attack' ? layer(0.5, [hiss(0.35), 0.7], [chitter(0.3), 0.8]) : k === 'death' ? layer(0.8, [chitter(0.6, 25), 1], [hiss(0.7), 0.5]) : chitter(k === 'spawn' ? 0.6 : 0.25),
    thornroot: k => k === 'attack' ? vineWhip() : k === 'spawn' ? vineGrow() : woodCrack(k === 'death' ? 0.9 : 0.35),
    colossus: k => layer(2, [boneRattle(k === 'hurt' ? 0.4 : 1.2, 50, 900), 1], [k === 'hurt' ? buf(0.1) : rockImpact(), 0.8], [creature(k, 45, F.ogre, 1.5, 1.6), 0.5]),
    avatar: k => layer(2, [creature(k, 55, F.dragon, 1.0, 1.6), 1], [k === 'hurt' ? buf(0.1) : voidImpact(), 0.6]),
    drake: k => layer(2, [creature(k, 60, F.dragon, 1.2, 1.7), 1], [k === 'attack' ? fireCast(0.6)() : buf(0.1), 0.5]),
    queen: k => layer(2, [creature(k, 150, F.ghoul, 2.5, 1.4), 0.8], [chitter(k === 'hurt' ? 0.3 : 0.8, 30), 0.8], [hiss(k === 'hurt' ? 0.3 : 0.9), 0.5]),
    sylvan: k => layer(2, [creature(k, 70, F.oo, 0.8, 1.5), 0.8], [woodCrack(k === 'hurt' ? 0.4 : 1.0), 0.8]),
    wyvern: k => layer(2, [creature(k, 95, F.dragon, 1.0, 1.5), 1], [k === 'attack' ? frostCast() : k === 'death' ? frostImpact() : buf(0.1), 0.5]),
    lich: k => layer(2, [creature(k, 90, F.human, 2.0, 1.4), 0.6], [k === 'attack' ? darkBolt() : curse(), 0.6]),
    titan: k => layer(2, [creature(k, 55, F.ogre, 0.8, 1.6), 1], [k === 'attack' ? metal(R(220, 260), 1.2) : buf(0.1), 0.5]),
    weaver: k => layer(2, [creature(k, 80, F.oo, 1.5, 1.4), 0.6], [k === 'hurt' ? chitter(0.3) : voidCast(0.8)(), 0.7]),
};
for (const [family, make] of Object.entries(families))
    for (const kind of ['hurt', 'death', 'spawn', 'attack'])
        RECIPES[`${family}_${kind}`] = () => make(kind);
