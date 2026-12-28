using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    /// <summary>A guided jump along an arc; it always ends where it should, whatever the player presses.</summary>
    public class Flight
    {
        public Vector3 From, To;
        public float Height, Seconds, Start;

        public bool Over { get { return Time.time - Start >= Seconds; } }

        public Vector3 At(float time)
        {
            float k = Mathf.Clamp01((time - Start) / Seconds);
            return Vector3.Lerp(From, To, k) + Vector3.up * Height * 4f * k * (1f - k);
        }
    }

    /// <summary>The moving parts and the decoration of the arenas: jump pads, geysers, lava, crowds, torches, flags and power orbs.</summary>
    public partial class Arena
    {
        private sealed class Pad { public Vector3 Pos, To; public float Height; public Transform Plate; }

        private sealed class Crowd { public Transform Group; public float Phase; }

        private sealed class Spinner { public Transform Part; public float Speed, Bob, Phase; public Vector3 Home; }

        private readonly List<Pad> pads = new List<Pad>();
        private readonly List<Vector3> geysers = new List<Vector3>(), torches = new List<Vector3>(), embers = new List<Vector3>();
        private readonly List<Crowd> crowd = new List<Crowd>();
        private readonly List<Spinner> spinners = new List<Spinner>();
        private readonly List<Vector3> orbSpots = new List<Vector3>();
        private readonly Transform[] flags = new Transform[2], orbs = new Transform[OrbCount];
        private readonly Mesh[] cloth = new Mesh[2];
        private readonly int[] orbKind = new int[OrbCount];
        private readonly Vector3[] flagHome = new Vector3[2];
        private float fallDepth = 14f, excited;
        private Material lava;
        private Transform bomb;
        private int lastBurst = -1, lastWarned = -1;

        public const int OrbCount = 4;
        public const float GeyserRadius = 2.7f;
        private const float GeyserEvery = 5f, GeyserWarn = 1.7f, GeyserBurst = 0.8f;

        // ================================================================ used by the rules

        public static Vector3 FlagHome(int team) { return current != null ? current.flagHome[team] : Vector3.zero; }
        public static int OrbSpots { get { return current != null ? current.orbSpots.Count : 0; } }
        public static Vector3 Middle { get { return current.center; } }
        public static Vector3 AnyPlace() { return current.all[Random.Range(0, current.all.Count)]; }
        public static Vector3 OrbSpot(int i) { return current.orbSpots[i]; }

        /// <summary>The floor below a point, or false over a gap.</summary>
        public static bool TryGround(Vector3 p, out Vector3 ground)
        {
            RaycastHit hit;
            bool ok = Physics.Raycast(p + Vector3.up * 1f, Vector3.down, out hit, 12f, 1 << GroundLayer);
            ground = ok ? hit.point : p;
            return ok && (current == null || current.island || hit.point.y > current.center.y - current.fallDepth + 1f);
        }

        /// <summary>The jump a body gets when it stands on a pad.</summary>
        public static Flight PadAt(Vector3 body)
        {
            if (current == null) return null;
            foreach (Pad p in current.pads)
            {
                if (Game.Flat(body - p.Pos).magnitude > 1.7f || Mathf.Abs(body.y - BodyHeight - p.Pos.y) > 1f) continue;
                return new Flight { From = body, To = p.To + Vector3.up * (BodyHeight + 0.15f), Height = p.Height, Seconds = 0.55f + Vector3.Distance(body, p.To) * 0.035f, Start = Time.time };
            }
            return null;
        }

        public static void PadUsed(Vector3 at)
        {
            Sfx.Play("jump", at, 0.8f);
            Vfx.Ring(at + Vector3.down * BodyHeight, 3f, new Color(0.45f, 1f, 0.85f), 0.45f);
            Vfx.Spray(Vfx.K.Spark, at + Vector3.down * 1.6f, 18, 5f, 0.18f, Color.white, new Color(0.3f, 1f, 0.8f), 0.6f, 9f, 0.8f);
        }

        private static float FightTime
        {
            get
            {
                Match m = Match.Instance;
                return m.Fighting ? m.Settings.Info.Seconds - m.TimeLeft : -1f;
            }
        }

        private bool Active(int spot, int eruption)
        {
            // the same two places on every machine
            int n = geysers.Count, a = (eruption * 5 + 2) % n, b = (eruption * 7 + n / 2 + 1) % n;
            return spot == a || spot == b;
        }

        /// <summary>True once per eruption when a body stands in it.</summary>
        public static bool GeyserHits(Vector3 body, ref int last)
        {
            if (current == null || current.geysers.Count == 0) return false;
            float t = FightTime;
            if (t < 0f) return false;
            int n = (int)(t / GeyserEvery);
            float at = t - n * GeyserEvery;
            if (n == last || at < GeyserWarn || at > GeyserWarn + GeyserBurst) return false;
            for (int i = 0; i < current.geysers.Count; i++)
            {
                if (!current.Active(i, n) || Game.Flat(body - current.geysers[i]).magnitude > GeyserRadius || Mathf.Abs(body.y - BodyHeight - current.geysers[i].y) > 6f) continue;
                last = n;
                return true;
            }
            return false;
        }

        /// <summary>For bots: a way out of a place that is about to erupt.</summary>
        public static bool AboutToErupt(Vector3 body, out Vector3 away)
        {
            away = Vector3.zero;
            float t = FightTime;
            if (current == null || current.geysers.Count == 0 || t < 0f) return false;
            int n = (int)(t / GeyserEvery);
            if (t - n * GeyserEvery > GeyserWarn + GeyserBurst) return false;
            for (int i = 0; i < current.geysers.Count; i++)
            {
                Vector3 d = Game.Flat(body - current.geysers[i]);
                if (!current.Active(i, n) || d.magnitude > GeyserRadius + 1f) continue;
                away = d.sqrMagnitude > 0.04f ? d.normalized : Vector3.right;
                return true;
            }
            return false;
        }

        /// <summary>The spectators jump and shout.</summary>
        public static void Cheer(float strength)
        {
            if (current == null || current.crowd.Count == 0) return;
            if (current.excited < 0.3f) Sfx.Play("cheer", null, 0.25f + 0.35f * strength, Random.Range(0.94f, 1.06f));
            current.excited = Mathf.Max(current.excited, strength * 2.4f);
        }

        // ================================================================ building

        private void AddPad(Vector3 from, Vector3 to, float height)
        {
            Fx.Shape(PrimitiveType.Cylinder, transform, from + Vector3.up * 0.06f, new Vector3(3.4f, 0.08f, 3.4f), Fx.Solid(StoneDark));
            GameObject plate = Fx.Shape(PrimitiveType.Cylinder, transform, from + Vector3.up * 0.16f, new Vector3(2.7f, 0.06f, 2.7f), Fx.Clear(new Color(0.35f, 0.95f, 0.8f)));
            Vector3 dir = Game.Flat(to - from).normalized;
            for (int i = 0; i < 2; i++)
                for (int s = -1; s <= 1; s += 2)
                    Fx.Shape(PrimitiveType.Cube, transform, from + Vector3.up * 0.26f + dir * (0.45f - i * 0.75f) + Quaternion.Euler(0f, 90f, 0f) * dir * s * 0.32f, new Vector3(0.22f, 0.05f, 0.95f), Fx.Clear(Color.white), Quaternion.LookRotation(dir) * Quaternion.Euler(0f, -s * 45f, 0f));
            pads.Add(new Pad { Pos = center + from, To = center + to, Height = height, Plate = plate.transform });
        }

        private void Torch(Vector3 at, float height)
        {
            Fx.Shape(PrimitiveType.Cylinder, transform, at + Vector3.up * height * 0.5f, new Vector3(0.28f, height * 0.5f, 0.28f), Fx.Solid(Wood * 0.8f));
            Fx.Shape(PrimitiveType.Cylinder, transform, at + Vector3.up * height, new Vector3(0.75f, 0.22f, 0.75f), Fx.Solid(StoneDark * 0.8f));
            torches.Add(center + at + Vector3.up * (height + 0.45f));
        }

        private static Mesh Gem()
        {
            Vector3[] c = new Vector3[6];
            for (int i = 0; i < 6; i++) c[i] = Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward * 0.5f;
            List<Vector3> v = new List<Vector3>();
            for (int i = 0; i < 6; i++)
            {
                Vector3 a = c[i], b = c[(i + 1) % 6];
                v.AddRange(new[] { Vector3.up * 1.3f, a, b, Vector3.down * 0.8f, b, a });
            }
            return Triangles(v, "Gem");
        }

        private static Mesh Triangles(List<Vector3> v, string name)
        {
            int[] t = new int[v.Count];
            for (int i = 0; i < t.Length; i++) t[i] = i;
            Mesh m = new Mesh { name = name };
            m.SetVertices(v);
            m.triangles = t;
            m.RecalculateNormals();
            return m;
        }

        private GameObject Part(Mesh mesh, Transform parent, Vector3 pos, Vector3 scale, Material m)
        {
            GameObject g = new GameObject(mesh.name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial = m;
            return g;
        }

        /// <summary>Crystals and small rocks that hover around an arena.</summary>
        private void Floating(int n, float radius, Color c)
        {
            Mesh gem = Gem();
            owned.Add(gem);
            System.Random r = new System.Random(n * 31 + (int)radius);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = Quaternion.Euler(0f, 360f * i / n + (float)r.NextDouble() * 20f, 0f) * Vector3.forward * (radius + (float)r.NextDouble() * 9f) + Vector3.up * (-7f + (float)r.NextDouble() * 15f);
                float s = 1.2f + (float)r.NextDouble() * 1.8f;
                GameObject g;
                if (i % 2 == 0)
                {
                    g = Part(gem, transform, p, new Vector3(s, s * 1.4f, s), Fx.Solid(c, 0.9f));
                    embers.Add(center + p);
                }
                else
                {
                    g = new GameObject("Floating rock");
                    g.transform.SetParent(transform, false);
                    g.transform.localPosition = p;
                    Fx.Rock(g.transform, Vector3.zero, s * 1.1f, s * 1.1f, s * 1.7f, StoneDark * 0.9f);
                    Fx.Shape(PrimitiveType.Cylinder, g.transform, Vector3.up * 0.05f, new Vector3(s * 2f, 0.12f, s * 2f), Fx.Solid(Grass));
                }
                spinners.Add(new Spinner { Part = g.transform, Home = p, Speed = 8f + (float)r.NextDouble() * 16f, Bob = 0.5f, Phase = i * 1.3f });
            }
        }

        private readonly List<Mesh> owned = new List<Mesh>();

        /// <summary>Hundreds of small spectators in a handful of meshes; every group hops in its own rhythm.</summary>
        private void Spectators(List<Pose> seats, System.Func<int, Color> colorOf)
        {
            const int groups = 6;
            Mesh cube = CubeMesh;
            List<CombineInstance>[] bodies = new List<CombineInstance>[groups], heads = new List<CombineInstance>[groups];
            for (int i = 0; i < groups; i++) { bodies[i] = new List<CombineInstance>(); heads[i] = new List<CombineInstance>(); }
            System.Random r = new System.Random(5);
            for (int i = 0; i < seats.Count; i++)
            {
                if (r.NextDouble() < 0.16) continue;    // a few empty seats
                float s = 0.85f + (float)r.NextDouble() * 0.3f;
                Vector3 p = seats[i].position;
                Quaternion q = seats[i].rotation * Quaternion.Euler(0f, (float)r.NextDouble() * 40f - 20f, 0f);
                int g = i % groups;
                bodies[g].Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(p + Vector3.up * 0.7f * s, q, new Vector3(0.95f, 1.4f, 0.65f) * s) });
                for (int a = -1; a <= 1; a += 2) bodies[g].Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(p + q * new Vector3(a * 0.62f, 1.45f, 0.1f) * s, q * Quaternion.Euler(0f, 0f, -a * 24f), new Vector3(0.24f, 1f, 0.26f) * s) });
                heads[g].Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(p + Vector3.up * 1.75f * s, q, Vector3.one * 0.68f * s) });
            }
            Color[] skin = { new Color(0.86f, 0.66f, 0.48f), new Color(0.62f, 0.43f, 0.3f), new Color(0.55f, 0.6f, 0.36f) };
            for (int g = 0; g < groups; g++)
            {
                if (bodies[g].Count == 0) continue;
                GameObject group = new GameObject("Spectators");
                group.transform.SetParent(transform, false);
                for (int k = 0; k < 2; k++)
                {
                    Mesh m = new Mesh { name = k == 0 ? "Bodies" : "Heads" };
                    m.CombineMeshes((k == 0 ? bodies : heads)[g].ToArray(), true, true);
                    owned.Add(m);
                    MeshRenderer mr = Part(m, group.transform, Vector3.zero, Vector3.one, Fx.Solid(k == 0 ? colorOf(g) : skin[g % 3])).GetComponent<MeshRenderer>();
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                crowd.Add(new Crowd { Group = group.transform, Phase = g * 1.07f });
            }
        }

        private static Mesh cubeMesh;
        private static Mesh CubeMesh
        {
            get
            {
                if (cubeMesh != null) return cubeMesh;
                GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cubeMesh = g.GetComponent<MeshFilter>().sharedMesh;
                DestroyImmediate(g);
                return cubeMesh;
            }
        }

        private void LavaLake(float y, float radius)
        {
            const int n = 128;
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat };
            // dark crust plates with glowing seams between them; the plates repeat, so the picture tiles
            System.Random r = new System.Random(3);
            Vector2[] cells = new Vector2[26];
            for (int i = 0; i < cells.Length; i++) cells[i] = new Vector2((float)r.NextDouble() * n, (float)r.NextDouble() * n);
            Color[] px = new Color[n * n];
            for (int y0 = 0; y0 < n; y0++)
                for (int x = 0; x < n; x++)
                {
                    float a = 999f, b = 999f;
                    foreach (Vector2 c in cells)
                    {
                        float dx = Mathf.Abs(c.x - x), dy = Mathf.Abs(c.y - y0);
                        float d = new Vector2(Mathf.Min(dx, n - dx), Mathf.Min(dy, n - dy)).magnitude;
                        if (d < a) { b = a; a = d; } else if (d < b) b = d;
                    }
                    float seam = Mathf.Clamp01(1f - (b - a) / 8f);
                    px[y0 * n + x] = Color.Lerp(new Color(0.62f, 0.13f, 0.04f), new Color(1f, 0.78f, 0.25f), seam * seam);
                }
            t.SetPixels(px);
            t.Apply(true, true);
            lava = new Material(Fx.Clear(Color.white)) { mainTexture = t, mainTextureScale = new Vector2(7f, 7f) };
            GameObject lake = GameObject.CreatePrimitive(PrimitiveType.Quad);
            DestroyImmediate(lake.GetComponent<Collider>());
            lake.transform.SetParent(transform, false);
            lake.transform.localPosition = new Vector3(0f, y, 0f);
            lake.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            lake.transform.localScale = new Vector3(radius * 2f, radius * 2f, 1f);
            lake.GetComponent<Renderer>().sharedMaterial = lava;
        }

        private void MakeVolcano()
        {
            Color basalt = new Color(0.3f, 0.27f, 0.3f), warm = new Color(0.44f, 0.32f, 0.29f), dark = new Color(0.2f, 0.18f, 0.21f);
            fallDepth = 5.2f;
            LavaLake(-6f, 47f);
            // the crater
            for (int i = 0; i < 30; i++)
            {
                Quaternion q = Quaternion.Euler(0f, i * 12f, 0f);
                float h = 15f + (i * 7 % 5) * 3f;
                Fx.Shape(PrimitiveType.Cube, transform, q * new Vector3(0f, -11f + h * 0.5f, 46f + i % 3), new Vector3(11f, h, 9f), Fx.Solid(i % 2 == 0 ? dark : basalt * 0.8f), q * Quaternion.Euler(8f + i % 4 * 4f, i * 23f % 30f - 15f, 0f));
            }
            Fx.Rock(transform, Vector3.down * 6.3f, 50f, 50f, 42f, dark);
            System.Action<Vector3, float, Color> column = (top, radius, c) =>
            {
                Disc(top, radius, 1.2f, c);
                Fx.Shape(PrimitiveType.Cylinder, transform, top + Vector3.down * 4.6f, new Vector3(radius * 1.8f, 3.6f, radius * 1.8f), Fx.Solid(dark));
            };
            column(Vector3.zero, 11f, basalt);
            float[] heights = { 0.6f, -0.4f, 0.6f, 0.6f, -0.4f, 0.6f };
            Vector3[] spots = new Vector3[6];
            for (int i = 0; i < 6; i++)
            {
                spots[i] = Quaternion.Euler(0f, i * 60f, 0f) * new Vector3(0f, heights[i], 25f);
                column(spots[i], 6.3f, i % 3 == 0 ? warm : basalt * 1.15f);
            }
            for (int i = 0; i < 6; i++)
            {
                Vector3 a = spots[i], b = spots[(i + 1) % 6], d = Game.Flat(b - a).normalized, inward = Game.Flat(-a).normalized;
                Span(a + d * 5.7f, b - d * 5.7f, 3.4f, basalt * 0.85f);
                nodes.Add(center + a + d * 4.6f);
                nodes.Add(center + b - d * 4.6f);
                nodes.Add(center + (a + b) * 0.5f);
                nodes.Add(center + a);
                if (i % 3 != 0)
                {
                    Span(a + inward * 5.7f, -inward * 10.4f, 3.6f, basalt * 0.85f);
                    nodes.Add(center + a + inward * 4.6f);
                    nodes.Add(center - inward * 9f);
                    geysers.Add(center + a + inward * 1.5f);
                }
                else AddPad(a + inward * 4.7f, -inward * 6.5f, 6f);
                geysers.Add(center + (a + b) * 0.5f);
                Quaternion q = Quaternion.LookRotation(d);
                Block(a - inward * 4.4f + Vector3.up * 0.9f, new Vector3(3f, 1.8f, 1.3f), dark * 1.4f, i * 60f);
                Torch(a - inward * 5.3f + d * 2.2f, 2.6f);
                all.Add(center + a + d * 2.6f);
                all.Add(center + a - d * 2.6f);
            }
            for (int i = 0; i < 3; i++)
            {
                Quaternion q = Quaternion.Euler(0f, i * 120f + 30f, 0f);
                Block(q * new Vector3(0f, 1.3f, 4.2f), new Vector3(2.6f, 2.6f, 1.4f), dark * 1.4f, i * 120f + 45f);
                geysers.Add(center + q * new Vector3(0f, 0f, -6.5f));
                nodes.Add(center + q * new Vector3(0f, 0f, 7.5f));
                nodes.Add(center + q * new Vector3(0f, 0f, -7.5f));
            }
            for (int i = 0; i < 6; i++)
            {
                Vector3 off = Quaternion.Euler(0f, i * 60f + 30f, 0f) * Vector3.forward * 2.6f;
                red.Add(center + spots[3] + off);
                blue.Add(center + spots[0] + off);
            }
        }

        private void Span(Vector3 a, Vector3 b, float width, Color c)
        {
            Vector3 d = b - a;
            Block((a + b) * 0.5f + Vector3.down * 0.35f, new Vector3(width, 0.7f, d.magnitude + 1f), c).transform.localRotation = Quaternion.LookRotation(d);
        }

        /// <summary>Everything that depends on the mode and not on the map.</summary>
        private void MakeObjectives()
        {
            for (int t = 0; t < 2; t++)
            {
                List<Vector3> l = t == 0 ? red : blue;
                Vector3 p = l.Aggregate(Vector3.zero, (s, v) => s + v) / Mathf.Max(1, l.Count);
                flagHome[t] = Ground(p);
                if (settings.Mode != Mode.FlagRush) continue;
                Color c = Match.TeamColor(t);
                Fx.Shape(PrimitiveType.Cylinder, transform, flagHome[t] - center + Vector3.up * 0.08f, new Vector3(3.6f, 0.1f, 3.6f), Fx.Solid(StoneDark));
                Fx.Ring(transform, flagHome[t], 2.6f, c, 0.35f, true);
                GameObject flag = new GameObject("Flag");
                flag.transform.SetParent(transform, false);
                Fx.Shape(PrimitiveType.Cylinder, flag.transform, Vector3.up * 1.9f, new Vector3(0.14f, 1.9f, 0.14f), Fx.Solid(Wood));
                Fx.Shape(PrimitiveType.Sphere, flag.transform, Vector3.up * 3.85f, Vector3.one * 0.3f, Fx.Solid(Match.Neutral, 0.5f));
                cloth[t] = new Mesh { name = "Cloth" };
                owned.Add(cloth[t]);
                Part(cloth[t], flag.transform, new Vector3(0f, 3.05f, 0f), Vector3.one, Fx.Solid(c, 0.35f));
                flags[t] = flag.transform;
            }
            if (settings.Pickups && settings.Info.PicksLoadout && all.Count > 0)
                for (int i = 0; i < OrbCount; i++) orbSpots.Add(Ground(all[(i * all.Count / OrbCount + 1) % all.Count]));
            if (settings.Mode == Mode.BombTag)
            {
                bomb = new GameObject("Bomb").transform;
                bomb.SetParent(transform, false);
                Fx.Shape(PrimitiveType.Sphere, bomb, Vector3.zero, Vector3.one * 0.95f, Fx.Solid(new Color(0.1f, 0.1f, 0.13f)));
                Fx.Shape(PrimitiveType.Cylinder, bomb, Vector3.up * 0.5f, new Vector3(0.36f, 0.1f, 0.36f), Fx.Solid(StoneDark));
                bomb.gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            foreach (Mesh m in owned) Destroy(m);
            if (lava != null)
            {
                Destroy(lava.mainTexture);
                Destroy(lava);
            }
        }

        // ================================================================ every frame

        public static Color OrbColor(int kind)
        {
            return kind == 1 ? new Color(0.4f, 0.95f, 0.45f) : kind == 2 ? new Color(1f, 0.87f, 0.25f) : kind == 3 ? new Color(1f, 0.35f, 0.3f) : new Color(0.4f, 0.68f, 1f);
        }

        public static string OrbName(int kind) { return kind == 1 ? "Health" : kind == 2 ? "Speed" : kind == 3 ? "Power" : "Guard"; }

        private Transform MakeOrb(int kind)
        {
            Transform o = new GameObject("Orb").transform;
            o.SetParent(transform, false);
            Material m = Fx.Solid(OrbColor(kind), 0.8f);
            if (kind == 1)
            {
                Fx.Shape(PrimitiveType.Cube, o, Vector3.zero, new Vector3(0.36f, 1.1f, 0.36f), m);
                Fx.Shape(PrimitiveType.Cube, o, Vector3.zero, new Vector3(1.1f, 0.36f, 0.36f), m);
            }
            else if (kind == 2)
            {
                Fx.Shape(PrimitiveType.Cube, o, new Vector3(0.12f, 0.36f, 0f), new Vector3(0.3f, 0.8f, 0.26f), m, Quaternion.Euler(0f, 0f, -24f));
                Fx.Shape(PrimitiveType.Cube, o, Vector3.zero, new Vector3(0.75f, 0.24f, 0.26f), m, Quaternion.Euler(0f, 0f, 12f));
                Fx.Shape(PrimitiveType.Cube, o, new Vector3(-0.12f, -0.36f, 0f), new Vector3(0.3f, 0.8f, 0.26f), m, Quaternion.Euler(0f, 0f, -24f));
            }
            else if (kind == 3)
            {
                Fx.Shape(PrimitiveType.Cube, o, new Vector3(0f, 0.25f, 0f), new Vector3(0.3f, 1.1f, 0.12f), m);
                Fx.Shape(PrimitiveType.Cube, o, new Vector3(0f, -0.35f, 0f), new Vector3(0.8f, 0.16f, 0.22f), m);
                Fx.Shape(PrimitiveType.Cube, o, new Vector3(0f, -0.62f, 0f), new Vector3(0.16f, 0.45f, 0.16f), Fx.Solid(Wood));
            }
            else
            {
                Mesh gem = Gem();
                owned.Add(gem);
                Part(gem, o, Vector3.zero, new Vector3(1f, 0.75f, 0.5f), m);
            }
            return o;
        }

        private void Live()
        {
            Match m = Match.Instance;
            float now = Time.time;
            excited = Mathf.Max(0f, excited - Time.deltaTime);
            foreach (Crowd c in crowd)
            {
                float hop = Mathf.Abs(Mathf.Sin(now * (excited > 0f ? 9f : 2.2f) + c.Phase));
                c.Group.localPosition = Vector3.up * hop * (excited > 0f ? 0.25f + 0.55f * Mathf.Clamp01(excited) : 0.07f);
            }
            foreach (Spinner s in spinners)
            {
                s.Part.localPosition = s.Home + Vector3.up * Mathf.Sin(now * 0.7f + s.Phase) * s.Bob;
                s.Part.Rotate(0f, s.Speed * Time.deltaTime, 0f, Space.World);
            }
            foreach (Vector3 t in torches)
            {
                Vfx.Stream(Vfx.K.Flame, t, 26f, Vector3.up * 1.7f, 0.14f, 0.75f, new Color(1f, 0.8f, 0.3f), new Color(1f, 0.38f, 0.1f), 0.5f);
                Vfx.Stream(Vfx.K.Spark, t, 1.5f, Vector3.up * 3f, 0.4f, 0.07f, Color.white, new Color(1f, 0.6f, 0.2f), 0.8f);
            }
            foreach (Vector3 e in embers) Vfx.Stream(Vfx.K.Glow, e, 2f, Vector3.up * 0.5f, 1.2f, 0.35f, Color.white, new Color(0.6f, 0.9f, 1f), 1.4f);
            foreach (Pad p in pads)
            {
                p.Plate.localScale = new Vector3(2.7f, 0.06f, 2.7f) * (1f + 0.05f * Mathf.Sin(now * 5f));
                Vfx.Stream(Vfx.K.Glow, p.Pos + Vector3.up * 0.3f, 9f, Vector3.up * 3.2f, 0.9f, 0.3f, Color.white, new Color(0.3f, 1f, 0.8f), 0.7f);
            }
            if (lava != null)
            {
                lava.mainTextureOffset = new Vector2(now * 0.012f, Mathf.Sin(now * 0.1f) * 0.12f);
                Vector3 p = center + Quaternion.Euler(0f, Random.value * 360f, 0f) * Vector3.forward * Mathf.Sqrt(Random.value) * 40f + Vector3.down * 5.7f;
                if (Random.value < Time.deltaTime * 3f) Vfx.Spray(Vfx.K.Flame, p, 7, 2f, 1f, new Color(1f, 0.8f, 0.3f), new Color(1f, 0.3f, 0.08f), 0.8f, 5f);
                Vfx.Stream(Vfx.K.Spark, p, 22f, Vector3.up * 5f, 1.5f, 0.12f, new Color(1f, 0.85f, 0.4f), new Color(1f, 0.4f, 0.1f), 1.8f);
            }
            Geysers();
            Flags(m, now);
            Orbs(m, now);
            Bomb(m, now);
            Fire(m, now);
        }

        // ================================================================ the closing ring of fire

        private const float FireEnd = 7.5f;
        private LineRenderer[] fire;

        private void Fire(Match m, float now)
        {
            bool on = m.FireRing;
            if (!on)
            {
                if (fire != null) foreach (LineRenderer l in fire) l.enabled = false;
                return;
            }
            if (fire == null) fire = Enumerable.Range(0, 4).Select(i => Fx.Ring(transform, center, 1f, Color.white, 0.3f, false)).ToArray();
            float r = FireRadius;
            for (int i = 0; i < fire.Length; i++)
            {
                float a = 0.85f - i * 0.18f + 0.1f * Mathf.Sin(now * 6f + i * 1.7f);
                fire[i].enabled = true;
                fire[i].startWidth = fire[i].endWidth = 0.55f - i * 0.1f;
                fire[i].startColor = fire[i].endColor = new Color(1f, 0.5f - i * 0.09f, 0.14f, a);
                for (int n = 0; n < fire[i].positionCount; n++)
                {
                    Vector3 q = i > 0 ? fire[0].GetPosition(n) : center + Quaternion.Euler(0f, n * 360f / fire[i].positionCount, 0f) * Vector3.forward * r;
                    if (i == 0 && island) q = Ground(q);
                    fire[i].SetPosition(n, q + Vector3.up * (0.3f + i * 1.1f + 0.15f * Mathf.Sin(now * 4f + n * 0.7f + i)));
                }
            }
            for (int i = 0; i < 5; i++)
            {
                Vector3 p = center + Quaternion.Euler(0f, Random.value * 360f, 0f) * Vector3.forward * r;
                if (island) p = Ground(p);
                Vfx.Stream(Vfx.K.Flame, p + Vector3.up * 0.4f, 34f, Vector3.up * 3.2f, 0.5f, 1.5f, new Color(1f, 0.8f, 0.3f), new Color(1f, 0.28f, 0.08f), 0.8f);
            }
        }

        private void Geysers()
        {
            float t = FightTime;
            if (geysers.Count == 0 || t < 0f) return;
            int n = (int)(t / GeyserEvery);
            float at = t - n * GeyserEvery;
            for (int i = 0; i < geysers.Count; i++)
            {
                if (!Active(i, n)) continue;
                Vector3 p = geysers[i];
                if (at < GeyserWarn)
                {
                    if (lastWarned != n) Vfx.Ring(p, GeyserRadius, new Color(1f, 0.35f, 0.15f), GeyserWarn * 1.25f);
                    Vfx.Stream(Vfx.K.Flame, p + Vector3.up * 0.2f, 30f, Vector3.up * 1.2f, GeyserRadius * 0.6f, 0.55f, new Color(1f, 0.7f, 0.25f), new Color(1f, 0.25f, 0.08f), 0.4f);
                }
                else if (at < GeyserWarn + GeyserBurst)
                {
                    if (lastBurst != n) Sfx.Play("erupt", p, 0.9f);
                    Vfx.Stream(Vfx.K.Flame, p + Vector3.up * 0.6f, 190f, Vector3.up * 17f, 1.1f, 2f, new Color(1f, 0.88f, 0.4f), new Color(1f, 0.3f, 0.08f), 0.65f);
                    Vfx.Stream(Vfx.K.Spark, p + Vector3.up, 90f, Vector3.up * 19f, 3f, 0.2f, Color.white, new Color(1f, 0.5f, 0.1f), 1f);
                    Vfx.Stream(Vfx.K.Smoke, p + Vector3.up * 5f, 16f, Vector3.up * 5f, 1.6f, 2.4f, new Color(0.25f, 0.2f, 0.2f, 0.6f), new Color(0.4f, 0.35f, 0.35f, 0.4f), 1.5f);
                }
            }
            if (at < GeyserWarn) lastWarned = n;
            else lastBurst = n;
        }

        private void Flags(Match m, float now)
        {
            for (int t = 0; t < 2; t++)
            {
                if (flags[t] == null) continue;
                int holder = m.FlagHolder[t];
                Vector3 p = holder >= 0 ? Game.Position(holder) + Vector3.down * 0.7f : m.FlagPos[t];
                Quaternion q = Quaternion.identity;
                if (holder == Game.MyId)
                {
                    // not in front of the own eyes: it waves behind the shoulder
                    Transform look = PlayerMovement.Instance.orientation;
                    p += look.right * 0.9f - look.forward * 0.5f;
                    q = look.rotation;
                }
                else if (holder >= 0 && Game.Player(holder) != null)
                {
                    q = Game.Player(holder).transform.rotation;
                    p += q * new Vector3(0f, 0.3f, -0.6f);
                }
                flags[t].position = p;
                flags[t].rotation = q;
                Wave(cloth[t], now + t * 2f);
                if (holder >= 0) Vfx.Stream(Vfx.K.Glow, p + Vector3.up * 2.4f, 16f, Vector3.zero, 0.7f, 0.4f, Color.white, Match.TeamColor(t), 0.7f);
            }
        }

        private static void Wave(Mesh mesh, float t)
        {
            const int n = 9;
            Vector3[] v = new Vector3[n * 4];
            for (int i = 0; i < n; i++)
            {
                float k = i / (n - 1f), x = k * 2.1f, z = Mathf.Sin(t * 6f - k * 5f) * 0.28f * k, droop = -0.18f * k * k, narrow = 0.62f - 0.12f * k;
                v[i * 2] = v[n * 2 + i * 2] = new Vector3(x, narrow + droop, z);
                v[i * 2 + 1] = v[n * 2 + i * 2 + 1] = new Vector3(x, -narrow + droop, z);
            }
            mesh.vertices = v;
            if (mesh.triangles.Length == 0)
            {
                List<int> tr = new List<int>();
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = i * 2, b = n * 2 + i * 2;
                    tr.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3, b, b + 1, b + 2, b + 1, b + 3, b + 2 });
                }
                mesh.triangles = tr.ToArray();
            }
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private void Orbs(Match m, float now)
        {
            for (int i = 0; i < orbSpots.Count; i++)
            {
                int kind = m.Orbs[i];
                if (kind != orbKind[i])
                {
                    if (orbs[i] != null) Destroy(orbs[i].gameObject);
                    orbs[i] = kind > 0 ? MakeOrb(kind) : null;
                    orbKind[i] = kind;
                    if (kind > 0) Vfx.Ring(orbSpots[i], 2.4f, OrbColor(kind), 0.6f);
                }
                if (kind == 0) continue;
                orbs[i].position = orbSpots[i] + Vector3.up * (1.5f + Mathf.Sin(now * 2f + i) * 0.18f);
                orbs[i].rotation = Quaternion.Euler(0f, now * 110f, 0f);
                Vfx.Stream(Vfx.K.Glow, orbSpots[i] + Vector3.up * 0.7f, 10f, Vector3.up * 1.4f, 0.6f, 0.4f, Color.white, OrbColor(kind), 0.9f);
            }
            foreach (Fighter f in m.Fighters)
            {
                if (f.Buff < 2 || !f.Alive || f.Id == Game.MyId) continue;
                Vfx.Stream(Vfx.K.Glow, Game.Position(f.Id), 14f, Vector3.up * 1.2f, 0.7f, 0.45f, Color.white, OrbColor(f.Buff), 0.6f);
            }
        }

        private float nextTick;

        private void Bomb(Match m, float now)
        {
            if (bomb == null) return;
            Fighter c = m.Fighting ? m.Find(m.Carrier) : null;
            bool shown = c != null && c.Alive;
            if (bomb.gameObject.activeSelf != shown) bomb.gameObject.SetActive(shown);
            if (!shown) return;
            float left = Mathf.Max(0f, m.FuseLeft), beat = Mathf.Lerp(0.12f, 0.8f, left / 12f);
            bomb.position = Game.Position(c.Id) + Vector3.up * 2.2f;
            bomb.localScale = Vector3.one * (1f + 0.22f * Mathf.Clamp01(1f - (nextTick - now) / beat < 0.3f ? 1f : 0f));
            Vfx.Stream(Vfx.K.Spark, bomb.position + Vector3.up * 0.75f, 55f, Vector3.up * 2.5f, 0.5f, 0.09f, Color.white, new Color(1f, 0.6f, 0.15f), 0.35f);
            Vfx.Stream(Vfx.K.Smoke, bomb.position + Vector3.up * 0.8f, 9f, Vector3.up * 1.6f, 0.15f, 0.5f, new Color(0.3f, 0.3f, 0.32f, 0.6f), new Color(0.5f, 0.5f, 0.52f, 0.4f), 0.9f);
            if (now < nextTick) return;
            nextTick = now + beat;
            Sfx.Play("tick", bomb.position, 0.9f, left < 4f ? 1.35f : 1f);
        }
    }
}
