// Small offline synthesis toolkit for Risk of Magic placeholder SFX (mono, 44.1 kHz, deterministic).
export const SR = 44100;

let state = 1;
export function seed(s) { state = (s >>> 0) || 1; }
export function rnd() {
    state |= 0; state = (state + 0x6D2B79F5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
}
export const R = (a, b) => a + (b - a) * rnd();
export const RI = (a, b) => Math.floor(R(a, b + 1));
export const buf = sec => new Float32Array(Math.max(1, Math.ceil(sec * SR)));
export const clamp = (x, a, b) => Math.min(b, Math.max(a, x));
export const lerp = (a, b, t) => a + (b - a) * t;
const TAU = Math.PI * 2;

// ------------------------------------------------------------------ filters
export class Biquad {
    constructor(type) { this.type = type; this.x1 = this.x2 = this.y1 = this.y2 = 0; this.set(1000, 0.707); }
    set(f, q = 0.707) {
        f = clamp(f, 15, SR * 0.45);
        const w = TAU * f / SR, c = Math.cos(w), s = Math.sin(w), a = s / (2 * q);
        let b0, b1, b2;
        const a0 = 1 + a, a1 = -2 * c, a2 = 1 - a;
        if (this.type === 'lp') { b0 = (1 - c) / 2; b1 = 1 - c; b2 = (1 - c) / 2; }
        else if (this.type === 'hp') { b0 = (1 + c) / 2; b1 = -(1 + c); b2 = (1 + c) / 2; }
        else { b0 = a; b1 = 0; b2 = -a; } // band-pass, 0 dB peak
        this.b0 = b0 / a0; this.b1 = b1 / a0; this.b2 = b2 / a0; this.a1 = a1 / a0; this.a2 = a2 / a0;
        return this;
    }
    p(x) {
        const y = this.b0 * x + this.b1 * this.x1 + this.b2 * this.x2 - this.a1 * this.y1 - this.a2 * this.y2;
        this.x2 = this.x1; this.x1 = x; this.y2 = this.y1; this.y1 = y;
        return y;
    }
}

/** Filters a buffer in place; freq/q may be functions of t (seconds), updated every 32 samples. */
export function filt(x, type, freq, q = 0.707) {
    const f = new Biquad(type);
    const F = typeof freq === 'function' ? freq : () => freq;
    const Q = typeof q === 'function' ? q : () => q;
    for (let i = 0; i < x.length; i++) {
        if ((i & 31) === 0) f.set(F(i / SR), Q(i / SR));
        x[i] = f.p(x[i]);
    }
    return x;
}

// ------------------------------------------------------------------ sources
export function noise(sec) { const x = buf(sec); for (let i = 0; i < x.length; i++) x[i] = rnd() * 2 - 1; return x; }
export function brown(sec) {
    const x = buf(sec); let v = 0;
    for (let i = 0; i < x.length; i++) { v = (v + (rnd() * 2 - 1) * 0.06) * 0.996; x[i] = v * 3; }
    return x;
}
/** Oscillator with a frequency function of t. shape: sine | saw | square | tri. */
export function osc(sec, freq, shape = 'sine', phase0 = 0) {
    const x = buf(sec); let ph = phase0;
    const F = typeof freq === 'function' ? freq : () => freq;
    for (let i = 0; i < x.length; i++) {
        const t = i / SR;
        ph += F(t) / SR; ph -= Math.floor(ph);
        switch (shape) {
            case 'saw': x[i] = 2 * ph - 1; break;
            case 'square': x[i] = ph < 0.5 ? 1 : -1; break;
            case 'tri': x[i] = 4 * Math.abs(ph - 0.5) - 1; break;
            default: x[i] = Math.sin(TAU * ph);
        }
    }
    return x;
}
/** FM pair: carrier freq fn, modulator ratio, index fn. */
export function fm(sec, freq, ratio, index) {
    const x = buf(sec); let pc = 0, pm = 0;
    const I = typeof index === 'function' ? index : () => index;
    for (let i = 0; i < x.length; i++) {
        const t = i / SR, f = freq(t);
        pm += f * ratio / SR; pc += f / SR;
        x[i] = Math.sin(TAU * pc + I(t) * Math.sin(TAU * pm));
    }
    return x;
}
/** Karplus-Strong plucked string. */
export function pluck(sec, freq, damp = 0.996, bright = 0.5) {
    const x = buf(sec), n = Math.max(2, Math.round(SR / freq)), line = new Float32Array(n);
    for (let i = 0; i < n; i++) line[i] = (rnd() * 2 - 1) * (1 - bright) + (rnd() * 2 - 1) * bright;
    let idx = 0, prev = 0;
    for (let i = 0; i < x.length; i++) {
        const cur = line[idx];
        const next = damp * 0.5 * (cur + prev);
        prev = cur; line[idx] = next; x[i] = cur;
        idx = (idx + 1) % n;
    }
    return x;
}
/** Inharmonic struck partials (bells, metal). partials: [[ratio, amp, tau]]. */
export function partials(sec, base, list, detune = 0) {
    const x = buf(sec);
    for (const [ratio, amp, tau] of list) {
        const f = base * ratio * (1 + R(-detune, detune)), ph = rnd();
        for (let i = 0; i < x.length; i++) {
            const t = i / SR;
            x[i] += amp * Math.exp(-t / tau) * Math.sin(TAU * (f * t + ph));
        }
    }
    return x;
}
/** Glottal-ish voice: pulse train with jitter through formants (growls, roars, grunts). */
export function voice(sec, f0fn, formants, { rasp = 0.4, jitter = 0.04, shimmer = 0.2 } = {}) {
    const src = buf(sec); let ph = 0, jit = 0, amp = 1;
    for (let i = 0; i < src.length; i++) {
        const t = i / SR;
        if ((i & 255) === 0) { jit = R(-jitter, jitter); }
        const f = f0fn(t) * (1 + jit);
        ph += f / SR;
        if (ph >= 1) { ph -= 1; amp = 1 + R(-shimmer, shimmer); }
        const pulse = Math.pow(1 - ph, 6) * 2 - 0.3; // sharp glottal pulse
        src[i] = amp * pulse + rasp * (rnd() * 2 - 1) * (0.4 + Math.pow(1 - ph, 3));
    }
    const out = buf(sec);
    for (const [f, q, g] of formants) {
        const c = filt(Float32Array.from(src), 'bp', f, q);
        for (let i = 0; i < out.length; i++) out[i] += c[i] * g;
    }
    return out;
}

// ------------------------------------------------------------------ envelopes & ops
/** Multiplies by an envelope function of t. */
export function env(x, fn) { for (let i = 0; i < x.length; i++) x[i] *= fn(i / SR); return x; }
export const ad = (a, tau) => t => (t < a ? t / a : Math.exp(-(t - a) / tau));
export const ar = (a, hold, rel) => t => (t < a ? t / a : t < a + hold ? 1 : Math.max(0, 1 - (t - a - hold) / rel));
export const bell = (dur, peak = 0.5, pow = 2) => t => {
    const u = clamp(t / dur, 0, 1);
    return u < peak ? Math.pow(u / peak, pow) : Math.pow(1 - (u - peak) / (1 - peak), pow);
};
export function gain(x, g) { for (let i = 0; i < x.length; i++) x[i] *= g; return x; }
export function drive(x, k) { const n = Math.tanh(k); for (let i = 0; i < x.length; i++) x[i] = Math.tanh(x[i] * k) / n; return x; }
/** Adds src into dst at offset seconds (dst grows if needed). */
export function mix(dst, src, g = 1, at = 0) {
    const off = Math.round(at * SR), need = off + src.length;
    if (need > dst.length) { const n = new Float32Array(need); n.set(dst); dst = n; }
    for (let i = 0; i < src.length; i++) dst[off + i] += src[i] * g;
    return dst;
}
export function layer(sec, ...parts) { let d = buf(sec); for (const [s, g, at] of parts) d = mix(d, s, g ?? 1, at ?? 0); return d; }
export function reverse(x) { return Float32Array.from(x).reverse(); }

/** Schroeder reverb: returns dry + wet with a tail. */
export function reverb(x, wet = 0.25, size = 1, fb = 0.8, damp = 0.35) {
    const tail = Math.round(SR * 1.6 * size), n = x.length + tail, out = new Float32Array(n);
    const combs = [1116, 1188, 1277, 1356, 1422, 1491].map(d => Math.round(d * size * SR / 44100));
    const acc = new Float32Array(n);
    for (const d of combs) {
        const line = new Float32Array(d); let idx = 0, lp = 0;
        for (let i = 0; i < n; i++) {
            const inp = i < x.length ? x[i] : 0, y = line[idx];
            lp = y * (1 - damp) + lp * damp;
            line[idx] = inp + lp * fb; idx = (idx + 1) % d;
            acc[i] += y / combs.length;
        }
    }
    for (const d of [556, 441, 341].map(v => Math.round(v * size))) {
        const line = new Float32Array(d); let idx = 0;
        for (let i = 0; i < n; i++) {
            const y = line[idx], inp = acc[i];
            line[idx] = inp + y * 0.5; acc[i] = y - inp * 0.5; idx = (idx + 1) % d;
        }
    }
    for (let i = 0; i < n; i++) out[i] = (i < x.length ? x[i] : 0) + acc[i] * wet;
    return out;
}

/** Trims trailing silence, normalizes to peak, short fade out (and in when fadeIn > 0). */
export function finish(x, peak = 0.89, fadeIn = 0, fadeOut = 0.02) {
    let end = x.length;
    while (end > 1 && Math.abs(x[end - 1]) < 1e-4) end--;
    x = x.slice(0, Math.max(end, 64));
    let m = 0; for (const v of x) m = Math.max(m, Math.abs(v));
    // DC removal
    let mean = 0; for (const v of x) mean += v; mean /= x.length;
    const g = m > 0 ? peak / m : 0;
    const fi = Math.round(fadeIn * SR), fo = Math.min(Math.round(fadeOut * SR), x.length);
    for (let i = 0; i < x.length; i++) {
        let v = (x[i] - mean) * g;
        if (i < fi) v *= i / fi;
        if (i >= x.length - fo) v *= (x.length - i) / fo;
        x[i] = clamp(v, -1, 1);
    }
    return x;
}

/** Makes a seamless loop: the extra tail is cross-faded into the start. */
export function loopify(x, loopSec) {
    const n = Math.round(loopSec * SR), out = x.slice(0, n), extra = x.length - n;
    for (let i = 0; i < extra && i < n; i++) {
        const w = i / extra;
        out[i] = out[i] * w + x[n + i] * (1 - w);
    }
    return out;
}

export function wav(x) {
    const data = Buffer.alloc(x.length * 2);
    for (let i = 0; i < x.length; i++) data.writeInt16LE(Math.round(clamp(x[i], -1, 1) * 32767), i * 2);
    const h = Buffer.alloc(44);
    h.write('RIFF', 0); h.writeUInt32LE(36 + data.length, 4); h.write('WAVE', 8);
    h.write('fmt ', 12); h.writeUInt32LE(16, 16); h.writeUInt16LE(1, 20); h.writeUInt16LE(1, 22);
    h.writeUInt32LE(SR, 24); h.writeUInt32LE(SR * 2, 28); h.writeUInt16LE(2, 32); h.writeUInt16LE(16, 34);
    h.write('data', 36); h.writeUInt32LE(data.length, 40);
    return Buffer.concat([h, data]);
}
