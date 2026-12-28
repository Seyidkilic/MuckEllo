using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace MuckArena
{
    /// <summary>One shared particle system per kind of particle; everything in the arenas emits into these.</summary>
    internal static class Vfx
    {
        public enum K { Glow, Flame, Smoke, Spark, Paper, Ring }

        private const float SeenFrom = 90f;
        private static readonly ParticleSystem[] systems = new ParticleSystem[6];
        private static GameObject root;
        private static float slow = 1f, frame = 0.01f;

        /// <summary>Fewer particles when the game runs below 50 FPS.</summary>
        public static void Tick()
        {
            frame = Mathf.Lerp(frame, Mathf.Min(Time.unscaledDeltaTime, 0.1f), 0.04f);
            slow = Mathf.MoveTowards(slow, Mathf.Lerp(0.15f, 1f, Mathf.InverseLerp(1f / 22f, 1f / 50f, frame)), Time.unscaledDeltaTime * 0.4f);
        }

        private static float Share(Vector3 pos)
        {
            Camera cam = Camera.main;
            if (cam == null) return 0f;
            float d = Vector3.Distance(cam.transform.position, pos);
            return d > SeenFrom ? 0f : Mathf.Clamp(Plugin.EffectDensity.Value, 0f, 2f) * slow * Mathf.Clamp01(1.25f - d / SeenFrom);
        }

        public static void Emit(K kind, Vector3 pos, Vector3 velocity, float size, Color color, float life)
        {
            ParticleSystem.EmitParams p = new ParticleSystem.EmitParams { position = pos, velocity = velocity, startSize = size, startColor = color, startLifetime = life };
            if (kind == K.Paper) p.angularVelocity = UnityEngine.Random.Range(-500f, 500f);
            if (kind != K.Spark && kind != K.Ring) p.rotation = UnityEngine.Random.Range(0f, 360f);
            Get(kind).Emit(p, 1);
        }

        public static void Spray(K kind, Vector3 pos, int count, float speed, float size, Color a, Color b, float life, float up = 0f, float radius = 0.2f)
        {
            float n = count * Share(pos);
            for (; n > 0f; n--)
            {
                if (n < 1f && UnityEngine.Random.value > n) return;
                Vector3 d = UnityEngine.Random.onUnitSphere, v = d * speed * UnityEngine.Random.Range(0.35f, 1f);
                v.y = Mathf.Abs(v.y) * 0.7f + up * UnityEngine.Random.Range(0.6f, 1f);
                Emit(kind, pos + d * radius, v, size * UnityEngine.Random.Range(0.55f, 1.15f), Color.Lerp(a, b, UnityEngine.Random.value), life * UnityEngine.Random.Range(0.6f, 1.15f));
            }
        }

        /// <summary>A flat ring growing on the ground.</summary>
        public static void Ring(Vector3 pos, float radius, Color c, float life)
        {
            if (Share(pos) > 0f) Emit(K.Ring, pos + Vector3.up * 0.12f, Vector3.zero, radius * 2.2f, c, life);
        }

        /// <summary>Something that burns or glimmers all the time: perSecond particles.</summary>
        public static void Stream(K kind, Vector3 pos, float perSecond, Vector3 velocity, float spread, float size, Color a, Color b, float life)
        {
            float n = perSecond * Time.deltaTime * Share(pos);
            for (; n > 0f; n--)
            {
                if (n < 1f && UnityEngine.Random.value > n) return;
                Emit(kind, pos + UnityEngine.Random.insideUnitSphere * spread, velocity * UnityEngine.Random.Range(0.6f, 1.2f) + UnityEngine.Random.insideUnitSphere * spread, size * UnityEngine.Random.Range(0.6f, 1.1f), Color.Lerp(a, b, UnityEngine.Random.value), life * UnityEngine.Random.Range(0.7f, 1.1f));
            }
        }

        // ================================================================ ready-made effects

        private static readonly Color Hot = new Color(1f, 0.86f, 0.4f), Fire = new Color(1f, 0.42f, 0.1f), Ash = new Color(0.2f, 0.18f, 0.2f, 0.7f);

        public static void Hit(Vector3 pos, bool hard)
        {
            Spray(K.Spark, pos, hard ? 16 : 8, hard ? 11f : 7f, 0.16f, Color.white, Hot, 0.35f);
            Emit(K.Glow, pos, Vector3.zero, hard ? 2.6f : 1.6f, new Color(1f, 0.95f, 0.8f, 0.75f), 0.14f);
            if (hard) Spray(K.Smoke, pos, 4, 2f, 0.9f, new Color(1f, 1f, 1f, 0.35f), new Color(0.8f, 0.8f, 0.85f, 0.2f), 0.45f);
        }

        public static void KnockOut(Vector3 pos, Color c)
        {
            Color light = Color.Lerp(c, Color.white, 0.5f);
            Emit(K.Glow, pos, Vector3.zero, 5f, new Color(light.r, light.g, light.b, 0.8f), 0.22f);
            Ring(pos + Vector3.down * 1.7f, 5f, light, 0.5f);
            Spray(K.Spark, pos, 34, 15f, 0.22f, light, c, 0.7f, 4f);
            Spray(K.Paper, pos, 22, 7f, 0.26f, c, light, 1.5f, 6f);
            Spray(K.Smoke, pos, 8, 3f, 1.8f, new Color(0.9f, 0.9f, 0.95f, 0.45f), new Color(0.7f, 0.7f, 0.78f, 0.3f), 0.9f);
        }

        public static void Explosion(Vector3 pos, float radius)
        {
            Emit(K.Glow, pos, Vector3.zero, radius * 2.6f, new Color(1f, 0.9f, 0.65f, 0.95f), 0.25f);
            Ring(pos + Vector3.down * 1.5f, radius * 1.3f, Hot, 0.55f);
            Spray(K.Flame, pos, 60, radius * 1.5f, radius * 0.42f, Hot, Fire, 0.7f, 3f, 0.6f);
            Spray(K.Spark, pos, 50, radius * 3.2f, 0.28f, Color.white, Fire, 0.9f, 6f);
            Spray(K.Smoke, pos, 26, radius * 0.9f, radius * 0.6f, Ash, new Color(0.35f, 0.3f, 0.3f, 0.5f), 1.7f, 2f, 0.8f);
        }

        public static void Confetti(Vector3 pos, Color c, int count)
        {
            Spray(K.Paper, pos, count, 9f, 0.34f, c, Color.white, 2.6f, 13f, 1.2f);
            Spray(K.Paper, pos, count / 2, 9f, 0.34f, Hot, c, 2.6f, 13f, 1.2f);
        }

        // ================================================================ building the systems

        private static ParticleSystem Get(K kind)
        {
            ParticleSystem ps = systems[(int)kind];
            if (ps != null) return ps;
            if (root == null)
            {
                root = new GameObject("MuckArena_Particles");
                UnityEngine.Object.DontDestroyOnLoad(root);
            }
            GameObject g = new GameObject(kind.ToString());
            g.transform.SetParent(root.transform, false);
            ps = g.AddComponent<ParticleSystem>();
            ps.Stop();
            ParticleSystem.MainModule main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 1400;
            main.startSpeed = 0f;
            main.gravityModifier = kind == K.Spark ? 1.4f : kind == K.Paper ? 0.75f : kind == K.Flame ? -0.25f : kind == K.Smoke ? -0.06f : 0f;
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = false;
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, kind == K.Ring ? new AnimationCurve(new Keyframe(0f, 0.08f, 0f, 3f), new Keyframe(1f, 1f, 0f, 0f))
                : kind == K.Smoke ? AnimationCurve.EaseInOut(0f, 0.5f, 1f, 1.5f) : kind == K.Paper ? AnimationCurve.Linear(0f, 1f, 1f, 0.8f) : AnimationCurve.Linear(0f, 1f, 1f, 0.15f));
            ParticleSystem.ColorOverLifetimeModule fade = ps.colorOverLifetime;
            fade.enabled = true;
            Gradient gr = new Gradient();
            gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, kind == K.Paper ? 0.8f : 0.35f), new GradientAlphaKey(0f, 1f) });
            fade.color = gr;
            if (kind == K.Paper || kind == K.Smoke || kind == K.Flame)
            {
                ParticleSystem.LimitVelocityOverLifetimeModule drag = ps.limitVelocityOverLifetime;
                drag.enabled = true;
                drag.dampen = kind == K.Paper ? 0.06f : 0.12f;
                drag.limit = kind == K.Paper ? 3f : 1.5f;
            }
            ParticleSystemRenderer r = g.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = new Material(Fx.Clear(Color.white)) { mainTexture = Picture(kind) };
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.maxParticleSize = 3f;
            if (kind == K.Spark)
            {
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = 0.05f;
                r.lengthScale = 1.5f;
            }
            else if (kind == K.Ring) r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            systems[(int)kind] = ps;
            return ps;
        }

        private static Texture2D Picture(K kind)
        {
            const int n = 64;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            Color[] px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f, d = Mathf.Sqrt(u * u + v * v), a;
                    switch (kind)
                    {
                        case K.Ring: a = Mathf.Clamp01(1f - Mathf.Abs(d - 0.86f) / 0.1f) + 0.25f * Mathf.Clamp01(d) * (d < 0.86f ? 1f : 0f); break;
                        case K.Paper: a = Mathf.Abs(u) < 0.62f && Mathf.Abs(v) < 0.9f ? 1f : 0f; break;
                        case K.Spark: a = Mathf.Clamp01((1f - d) * 2.2f); break;
                        case K.Smoke: a = Mathf.Clamp01((1f - d) * 1.6f) * (0.6f + 0.4f * Mathf.PerlinNoise(x * 0.11f, y * 0.11f)); break;
                        case K.Flame: a = Mathf.Clamp01((0.95f - d + (Mathf.PerlinNoise(x * 0.14f + 9f, y * 0.14f) - 0.5f) * 0.5f) * 2.4f); break;
                        default: a = Mathf.Pow(Mathf.Clamp01(1f - d), 1.7f); break;
                    }
                    px[y * n + x] = new Color(1f, 1f, 1f, a);
                }
            t.SetPixels(px);
            t.Apply(true, true);
            return t;
        }
    }

    /// <summary>The sounds inside the DLL, played from a small pool of sources.</summary>
    internal static class Sfx
    {
        private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private static readonly Dictionary<string, float> last = new Dictionary<string, float>();
        private static AudioSource[] voices;
        private static int next;

        /// <summary>Without a place the sound is heard everywhere.</summary>
        public static void Play(string name, Vector3? at = null, float volume = 1f, float pitch = 1f)
        {
            float before;
            if (last.TryGetValue(name, out before) && Time.unscaledTime - before < 0.05f) return;
            last[name] = Time.unscaledTime;
            AudioClip clip = Clip(name);
            if (clip == null) return;
            if (voices == null || voices[0] == null)
            {
                GameObject root = new GameObject("MuckArena_Sounds");
                UnityEngine.Object.DontDestroyOnLoad(root);
                voices = new AudioSource[14];
                for (int i = 0; i < voices.Length; i++)
                {
                    GameObject g = new GameObject("Voice");
                    g.transform.SetParent(root.transform, false);
                    voices[i] = g.AddComponent<AudioSource>();
                    voices[i].playOnAwake = false;
                    voices[i].rolloffMode = AudioRolloffMode.Linear;
                    voices[i].minDistance = 5f;
                    voices[i].maxDistance = 75f;
                    voices[i].dopplerLevel = 0f;
                }
            }
            AudioSource s = voices[next++ % voices.Length];
            s.Stop();
            s.clip = clip;
            s.spatialBlend = at.HasValue ? 1f : 0f;
            if (at.HasValue) s.transform.position = at.Value;
            s.volume = volume * Plugin.Volume.Value;
            s.pitch = pitch;
            s.Play();
        }

        private static AudioClip Clip(string name)
        {
            AudioClip c;
            if (clips.TryGetValue(name, out c) && c != null) return c;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name + ".wav"))
            {
                if (stream == null)
                {
                    Plugin.Log.LogWarning("Sound missing: " + name);
                    return null;
                }
                byte[] b = new byte[stream.Length];
                for (int got = 0; got < b.Length;) got += stream.Read(b, got, b.Length - got);
                float[] samples = new float[(b.Length - 44) / 2];
                for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(b, 44 + i * 2) / 32768f;
                c = AudioClip.Create(name, samples.Length, 1, BitConverter.ToInt32(b, 24), false);
                c.SetData(samples, 0);
            }
            clips[name] = c;
            return c;
        }
    }
}
