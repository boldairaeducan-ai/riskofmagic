using System.Collections.Generic;
using RiskOfMagic.Audio;
using RiskOfMagic.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace RiskOfMagic.Feedback
{
    /// <summary>
    /// Local, cosmetic stage-change transition (every peer, on <c>StageManager.TeleportDepartureRpc</c>).
    /// Departure: arcane motes are sucked towards the centre while light streaks rush outwards faster and faster, a
    /// glowing vignette closes in, lens distortion and FOV widen, then the screen flashes white and holds it through the
    /// load. Arrival (local player placed on the new stage and loading cover gone): the white clears with an outward
    /// burst of streaks and the distortion snaps back.
    /// Drawn on its own persistent overlay canvas (after post-processing) + a runtime global volume.
    /// </summary>
    public class TeleportTransition : MonoBehaviour
    {
        private const float ArrivalDuration = 1.1f;
        private const float MaxHold = 20f;

        private static readonly Color[] Palette =
        {
            new(0.55f, 0.85f, 1f), new(0.75f, 0.6f, 1f), new(1f, 1f, 1f), new(0.6f, 1f, 0.95f)
        };

        private enum Phase { Idle, Departure, Hold, Arrival }

        private static TeleportTransition instance;

        private Phase phase;
        private float phaseStart, departureDuration;
        private int placedAtDeparture;
        private float streakBudget, moteBudget;
        private float holdCover = 1f;

        private Canvas canvas;
        private WarpParticles particles;
        private RawImage vignette;
        private Image flash;
        private Volume volume;
        private LensDistortion lens;
        private ChromaticAberration chroma;
        private ColorAdjustments color;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        /// <summary>Plays the warp-out on this peer; the screen stays white until the local player arrives.</summary>
        public static void PlayDeparture(float duration)
        {
            Ensure();
            instance.StartDeparture(Mathf.Max(0.3f, duration));
        }

        public static bool Active => instance != null && instance.phase != Phase.Idle;

        private static void Ensure()
        {
            if (instance != null)
                return;
            var go = new GameObject("TeleportTransition");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<TeleportTransition>();
            instance.Build();
        }

        // ---------------------------------------------------------------- Setup

        private void Build()
        {
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000; // above the HUD and menus drawn with uGUI

            vignette = CreateChild<RawImage>("Vignette");
            vignette.texture = Vignette();
            vignette.raycastTarget = false;

            flash = CreateChild<Image>("Flash");
            flash.color = new Color(1f, 1f, 1f, 0f);
            flash.raycastTarget = false;

            particles = CreateChild<WarpParticles>("Particles"); // on top: coloured streaks stay visible over the flash
            particles.Texture = SoftDot();
            particles.raycastTarget = false;

            var volumeGo = new GameObject("TeleportVolume");
            volumeGo.transform.SetParent(transform, false);
            volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 300f;
            volume.weight = 0f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            lens = profile.Add<LensDistortion>();
            lens.intensity.Override(0f);
            lens.scale.Override(1f);
            chroma = profile.Add<ChromaticAberration>();
            chroma.intensity.Override(0f);
            color = profile.Add<ColorAdjustments>();
            color.postExposure.Override(0f);
            color.colorFilter.Override(Color.white);
            volume.sharedProfile = profile;

            SetIdle();
        }

        private T CreateChild<T>(string name) where T : Graphic
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return go.AddComponent<T>();
        }

        private static Texture2D SoftDot()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "WarpDot" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    float a = Mathf.Pow(1f - r, 2.2f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D Vignette()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "WarpVignette" };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy) / 1.414f;
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 1f, r));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // ---------------------------------------------------------------- Phases

        private void StartDeparture(float duration)
        {
            phase = Phase.Departure;
            phaseStart = Time.unscaledTime;
            holdCover = 1f;
            departureDuration = duration;
            placedAtDeparture = RiskOfMagic.UI.LoadingScreen.PlacedVersion;
            particles.Clear();
            canvas.enabled = true;
            volume.weight = 1f;
            AudioService.Play2D(AudioService.Config != null ? AudioService.Config.teleportDeparture : null);
        }

        private void StartArrival()
        {
            phase = Phase.Arrival;
            phaseStart = Time.unscaledTime;
            particles.Clear();
            for (int i = 0; i < 260; i++)
                SpawnStreak(burst: true);
            var effects = LocalEffects();
            if (effects != null)
            {
                effects.KickFov(28f, 0.08f); // snaps back with the camera's own easing
                effects.AddTrauma(0.35f);
            }
            AudioService.Play2D(AudioService.Config != null ? AudioService.Config.teleportArrival : null);
        }

        private void SetIdle()
        {
            phase = Phase.Idle;
            particles.Clear();
            canvas.enabled = false;
            volume.weight = 0f;
        }

        private void Update()
        {
            if (phase == Phase.Idle)
                return;
            var manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsListening) // left the session mid-transition
            {
                SetIdle();
                return;
            }

            float t = Time.unscaledTime - phaseStart;
            float dt = Time.unscaledDeltaTime;
            switch (phase)
            {
                case Phase.Departure:
                    UpdateDeparture(Mathf.Clamp01(t / departureDuration), dt);
                    if (t >= departureDuration)
                    {
                        phase = Phase.Hold;
                        phaseStart = Time.unscaledTime;
                    }
                    break;
                case Phase.Hold:
                    // White until the loading cover takes over (it may draw under this canvas), white again on arrival.
                    holdCover = Mathf.MoveTowards(holdCover, RiskOfMagic.UI.LoadingScreen.IsVisible ? 0f : 1f, dt * 4f);
                    Apply(flashAlpha: holdCover, vignetteAlpha: 0.9f * holdCover, distortion: -0.7f, aberration: 1f, exposure: 1.5f);
                    bool placed = RiskOfMagic.UI.LoadingScreen.PlacedVersion != placedAtDeparture;
                    if ((placed && !RiskOfMagic.UI.LoadingScreen.IsVisible && PlayerAvatar.Local != null) || t > MaxHold)
                        StartArrival();
                    break;
                case Phase.Arrival:
                    UpdateArrival(Mathf.Clamp01(t / ArrivalDuration));
                    if (t >= ArrivalDuration)
                        SetIdle();
                    break;
            }
            particles.Step(dt);
        }

        private void UpdateDeparture(float k, float dt)
        {
            // Streaks: few and slow at first, a torrent at the end. Motes: drawn in towards the centre.
            streakBudget += Mathf.Lerp(30f, 520f, k * k) * dt;
            moteBudget += Mathf.Lerp(60f, 160f, k) * dt * (1f - k * 0.6f);
            while (streakBudget >= 1f)
            {
                streakBudget -= 1f;
                SpawnStreak(burst: false, intensity: k);
            }
            while (moteBudget >= 1f)
            {
                moteBudget -= 1f;
                SpawnMote();
            }

            float flashAlpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.72f, 1f, k));
            Apply(flashAlpha, vignetteAlpha: Mathf.Lerp(0.1f, 0.9f, k), distortion: -0.7f * k * k, aberration: k, exposure: 1.5f * k * k * k);

            var effects = LocalEffects();
            if (effects != null)
            {
                effects.KickFov(32f * k * k, 0.15f);
                effects.AddTrauma(0.6f * k * dt);
            }
        }

        private void UpdateArrival(float a)
        {
            float clear = 1f - Mathf.Pow(1f - a, 3f);
            Apply(flashAlpha: 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.55f, a)),
                vignetteAlpha: 0.9f * (1f - clear),
                distortion: Mathf.Lerp(0.45f, 0f, clear) * (1f - a), // overshoots outwards, then settles
                aberration: 1f - clear,
                exposure: 1.2f * (1f - clear));
        }

        private void Apply(float flashAlpha, float vignetteAlpha, float distortion, float aberration, float exposure)
        {
            flash.color = new Color(0.92f, 0.97f, 1f, flashAlpha);
            vignette.color = new Color(0.55f, 0.7f, 1f, vignetteAlpha);
            lens.intensity.value = Mathf.Clamp(distortion, -1f, 1f);
            lens.scale.value = 1f - Mathf.Abs(distortion) * 0.15f;
            chroma.intensity.value = Mathf.Clamp01(aberration);
            color.postExposure.value = exposure;
            color.colorFilter.value = Color.Lerp(Color.white, new Color(0.8f, 0.9f, 1.15f), Mathf.Clamp01(aberration));
        }

        private static CameraEffects LocalEffects()
        {
            var local = PlayerAvatar.Local;
            return local != null && local.Look != null ? local.Look.Effects : null;
        }

        // ---------------------------------------------------------------- Particles

        private void SpawnStreak(bool burst, float intensity = 1f)
        {
            Vector2 half = particles.HalfSize;
            float diagonal = half.magnitude;
            float angle = Random.value * Mathf.PI * 2f;
            var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float startRadius = burst ? Random.Range(0f, 0.15f) * diagonal : Random.Range(0.04f, 0.4f) * diagonal;
            float speed = burst ? Random.Range(1800f, 4200f) : Mathf.Lerp(350f, 2400f, intensity) * Random.Range(0.7f, 1.3f);
            float scale = diagonal / 1100f; // resolution independent
            particles.Add(new WarpParticles.Particle
            {
                Position = dir * startRadius,
                Velocity = dir * speed * scale,
                Acceleration = burst ? -2.2f : 1.6f,
                Width = Random.Range(1.5f, 4f) * scale,
                Stretch = burst ? 0.05f : Random.Range(0.04f, 0.09f),
                Color = Palette[Random.Range(0, Palette.Length)],
                Life = burst ? Random.Range(0.4f, 0.9f) : Random.Range(0.5f, 0.9f),
                Alpha = burst ? 1f : Mathf.Lerp(0.5f, 1f, intensity)
            });
        }

        private void SpawnMote()
        {
            Vector2 half = particles.HalfSize;
            float diagonal = half.magnitude;
            float angle = Random.value * Mathf.PI * 2f;
            var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float radius = Random.Range(0.45f, 1f) * diagonal;
            float scale = diagonal / 1100f;
            // Spirals in: mostly inward with a tangential component.
            var tangent = new Vector2(-dir.y, dir.x);
            var velocity = (-dir * Random.Range(250f, 700f) + tangent * Random.Range(80f, 240f)) * scale;
            particles.Add(new WarpParticles.Particle
            {
                Position = dir * radius,
                Velocity = velocity,
                Acceleration = 1.2f,
                Width = Random.Range(3f, 9f) * scale,
                Stretch = 0.012f,
                Color = Palette[Random.Range(0, Palette.Length)],
                Life = radius / Mathf.Max(1f, velocity.magnitude) * 0.8f,
                Alpha = Random.Range(0.6f, 1f)
            });
        }
    }
}
