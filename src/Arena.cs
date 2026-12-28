using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    /// <summary>
    /// The place a match is played in. Arenas float high above the island and are built the same way on every machine;
    /// the Island map uses the real world around the host.
    /// </summary>
    public partial class Arena : MonoBehaviour
    {
        public static readonly Vector3 InTheSky = new Vector3(0f, 900f, 0f);
        public const float BodyHeight = 1.95f;     // from the feet to the player's centre
        private const int GroundLayer = 9;

        private static Arena current;

        public static Vector3 HillCenter;
        public const float HillRadius = 6f;
        public const float PitchX = 32f, PitchZ = 20f, GoalZ = 6f, GoalY = 6f;

        private readonly List<Vector3> red = new List<Vector3>(), blue = new List<Vector3>(), all = new List<Vector3>();
        private readonly List<Vector3> nodes = new List<Vector3>();
        private readonly Dictionary<int, List<int>> links = new Dictionary<int, List<int>>();
        private readonly List<Tile> tiles = new List<Tile>();
        private MatchSettings settings;
        private Vector3 center;
        private bool island;
        private float zone;
        private LineRenderer hill;

        private sealed class Tile
        {
            public GameObject Object;
            public Vector3 Home;
            public float FallsAt;
            public Material Normal;
            public bool Falling, Dropped;

            /// <summary>Shakes red for two seconds, then drops. Negative time puts it back.</summary>
            public void Step(float t)
            {
                bool warn = t > FallsAt - 2f;
                if (t > FallsAt && !Dropped)
                {
                    Vfx.Spray(Vfx.K.Smoke, Object.transform.position + Vector3.up * 0.6f, 7, 2.5f, 1.3f, new Color(0.8f, 0.8f, 0.84f, 0.5f), new Color(0.55f, 0.56f, 0.6f, 0.4f), 0.8f, 1f, 1.2f);
                    Sfx.Play("hit", Object.transform.position, 0.5f, 0.6f);
                }
                Dropped = t > FallsAt;
                Falling = warn;
                Object.GetComponent<Renderer>().sharedMaterial = warn ? Fx.Solid(Match.Red) : Normal;
                float over = t - FallsAt;
                bool gone = over > 1.5f;
                if (Object.activeSelf == gone) Object.SetActive(!gone);
                Vector3 p = Home;
                if (over > 0f) p += Vector3.down * over * over * 14f;
                else if (warn) p += new Vector3(Mathf.Sin(t * 60f), 0f, Mathf.Cos(t * 47f)) * 0.05f;
                Object.transform.localPosition = p;
            }
        }

        private static readonly Color Sand = new Color(0.79f, 0.68f, 0.47f), SandDark = new Color(0.6f, 0.49f, 0.33f), Grass = new Color(0.38f, 0.62f, 0.28f), Dirt = new Color(0.42f, 0.29f, 0.19f),
            Stone = new Color(0.55f, 0.57f, 0.6f), StoneDark = new Color(0.36f, 0.38f, 0.42f), Wood = new Color(0.52f, 0.34f, 0.19f), Leaf = new Color(0.27f, 0.5f, 0.24f);

        // ================================================================ public

        public static bool Exists { get { return current != null; } }

        public static void Build(MatchSettings s, Vector3 at)
        {
            Remove();
            GameObject g = new GameObject("MuckArena_Arena");
            g.transform.position = at;
            current = g.AddComponent<Arena>();
            current.Make(s, at);
        }

        public static void Remove()
        {
            if (current != null) Destroy(current.gameObject);
            current = null;
        }

        /// <summary>side 0 red, 1 blue, 2 everyone for themselves. The result is the body centre.</summary>
        public static Pose Spawn(int side, int slot, int total)
        {
            if (current == null) return new Pose(InTheSky + Vector3.up * 3f, Quaternion.identity);
            List<Vector3> l = side == 0 ? current.red : side == 1 ? current.blue : current.all;
            // spread few fighters evenly over all places
            int i = side == 2 && total > 0 ? slot * Mathf.Max(1, l.Count / Mathf.Min(l.Count, total)) : slot;
            Vector3 p = l[Mathf.Abs(i) % l.Count];
            if (i >= l.Count) p += new Vector3(1.5f * (i / l.Count), 0f, 0f);
            Vector3 look = Game.Flat(current.center - p);
            return new Pose(p + Vector3.up * (BodyHeight + 0.1f), look.sqrMagnitude > 1f ? Quaternion.LookRotation(look) : Quaternion.identity);
        }

        /// <summary>For modes with respawning: a place far from the enemies.</summary>
        public static Pose RespawnPoint(Fighter f)
        {
            if (current == null) return Spawn(2, 0, 1);
            Match m = Match.Instance;
            List<Vector3> l = m.Settings.Mode == Mode.Football || m.Settings.Mode == Mode.FlagRush ? (f.Team == 0 ? current.red : current.blue) : current.all;
            Vector3 best = l.OrderByDescending(p => m.Players.Where(e => e.Alive && m.Enemies(e.Id, f.Id)).Select(e => Vector3.Distance(Game.Position(e.Id), p)).DefaultIfEmpty(50f).Min() + Random.value * 6f).First();
            Vector3 look = Game.Flat(current.center - best);
            return new Pose(best + Vector3.up * (BodyHeight + 0.1f), look.sqrMagnitude > 1f ? Quaternion.LookRotation(look) : Quaternion.identity);
        }

        public static bool Fell(Vector3 body)
        {
            return current != null && !current.island && body.y < current.center.y - current.fallDepth;
        }

        public static bool OutsideZone(Vector3 body)
        {
            return current != null && current.island && Game.Flat(body - current.center).magnitude > current.zone;
        }

        /// <summary>How far from the centre the ring of fire stands.</summary>
        public static float FireRadius
        {
            get
            {
                float far = current.island ? current.zone : current.all.Max(p => Game.Flat(p - current.center).magnitude) + 7f;
                return Mathf.Lerp(FireEnd + (Match.Instance.Players.Count() > 4 ? 2f : 0f), far, (Match.Instance.TimeLeft - 8f) / 22f);
            }
        }

        public static bool InFire(Vector3 body, float margin = 0f)
        {
            return current != null && Match.Instance.FireRing && Game.Flat(body - current.center).magnitude > FireRadius - margin;
        }

        public static Vector3 Ground(Vector3 p)
        {
            RaycastHit hit;
            int mask = GameManager.instance != null ? (int)GameManager.instance.whatIsGround : 1 << GroundLayer;
            return Physics.Raycast(p + Vector3.up * 40f, Vector3.down, out hit, 200f, mask) ? hit.point : p;
        }

        /// <summary>Open, dry and fairly level land close to a point.</summary>
        public static bool FindIslandSpot(Vector3 near, out Vector3 spot)
        {
            float water = World.Instance != null && World.Instance.water != null ? World.Instance.water.position.y : 0f;
            for (int i = 0; i < 80; i++)
            {
                Vector3 p = near + Quaternion.Euler(0f, i * 137.5f, 0f) * Vector3.forward * (i * 3f);
                p.y = near.y + 60f;
                RaycastHit hit;
                if (!Physics.Raycast(p, Vector3.down, out hit, 400f, GameManager.instance.whatIsGround) || hit.point.y < water + 2f) continue;
                bool good = true;
                for (int a = 0; a < 8 && good; a++)
                {
                    RaycastHit edge;
                    Vector3 q = hit.point + Quaternion.Euler(0f, a * 45f, 0f) * Vector3.forward * 18f;
                    good = Physics.Raycast(q + Vector3.up * 40f, Vector3.down, out edge, 200f, GameManager.instance.whatIsGround) && edge.point.y > water + 1f && Mathf.Abs(edge.point.y - hit.point.y) < 9f;
                }
                if (!good) continue;
                spot = hit.point;
                return true;
            }
            spot = near;
            return false;
        }

        // ================================================================ paths for bots

        /// <summary>The next point to walk to on the way to a goal, both on the floor.</summary>
        public static Vector3 NextStep(Vector3 from, Vector3 to)
        {
            if (current == null || current.nodes.Count == 0 || Walkable(from, to)) return to;
            List<Vector3> n = current.nodes;
            int start = Closest(from, true), goal = Closest(to, false);
            if (start < 0 || goal < 0) return to;
            Dictionary<int, int> came = new Dictionary<int, int> { { start, start } };
            Queue<int> open = new Queue<int>();
            open.Enqueue(start);
            while (open.Count > 0 && !came.ContainsKey(goal))
            {
                int at = open.Dequeue();
                foreach (int next in current.links[at])
                    if (!came.ContainsKey(next)) { came[next] = at; open.Enqueue(next); }
            }
            if (!came.ContainsKey(goal)) return n[start];
            List<int> path = new List<int> { goal };
            while (path[path.Count - 1] != start) path.Add(came[path[path.Count - 1]]);
            for (int i = 0; i < path.Count; i++) if (Walkable(from, n[path[i]])) return n[path[i]];
            return n[start];
        }

        private static int Closest(Vector3 p, bool reachable)
        {
            int best = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < current.nodes.Count; i++)
            {
                float d = (current.nodes[i] - p).sqrMagnitude;
                if (d >= bestDist || (reachable && d > 4f && !Walkable(p, current.nodes[i]))) continue;
                best = i;
                bestDist = d;
            }
            return best;
        }

        /// <summary>A straight line without walls and without gaps.</summary>
        public static bool Walkable(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float len = Game.Flat(d).magnitude;
            if (len < 0.5f) return true;
            if (len > 45f) return false;
            int mask = 1 << GroundLayer;
            if (Physics.SphereCast(a + Vector3.up * 1.6f, 0.5f, (b - a).normalized, out _, len, mask)) return false;
            float last = a.y;
            for (float t = 1.2f; t < len; t += 1.2f)
            {
                RaycastHit hit;
                Vector3 p = Vector3.Lerp(a, b, t / len);
                if (!Physics.Raycast(new Vector3(p.x, Mathf.Max(last, p.y) + 1.4f, p.z), Vector3.down, out hit, 5f, mask) || hit.point.y - last > 1.1f) return false;
                last = hit.point.y;
            }
            return true;
        }

        // ================================================================ building

        private GameObject Block(Vector3 pos, Vector3 size, Color c, float yaw = 0f, float pitch = 0f, bool visible = true)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.layer = GroundLayer;
            g.transform.SetParent(transform, false);
            g.transform.localPosition = pos;
            g.transform.localRotation = Quaternion.Euler(pitch, yaw, 0f);
            g.transform.localScale = size;
            Renderer r = g.GetComponent<Renderer>();
            if (visible) r.sharedMaterial = Fx.Solid(c);
            else r.enabled = false;
            return g;
        }

        private GameObject Disc(Vector3 top, float radius, float height, Color c)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            DestroyImmediate(g.GetComponent<Collider>());
            MeshCollider mc = g.AddComponent<MeshCollider>();
            mc.convex = true;
            g.layer = GroundLayer;
            g.transform.SetParent(transform, false);
            g.transform.localPosition = top + Vector3.down * height * 0.5f;
            g.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
            g.GetComponent<Renderer>().sharedMaterial = Fx.Solid(c);
            return g;
        }

        /// <summary>A round piece of land with earth hanging below it.</summary>
        private void Land(Vector3 top, float radius, Color surface)
        {
            Disc(top, radius, 1f, surface);
            Disc(top + Vector3.down * 1f, radius * 0.94f, 1.2f, Dirt);
            Fx.Rock(transform, top + Vector3.down * 2f, radius * 0.92f, radius * 0.92f, radius * 1.1f, Dirt * 0.85f);
        }

        private void Tree(Vector3 at, float size)
        {
            Block(at + Vector3.up * size * 1.2f, new Vector3(0.7f, 2.4f, 0.7f) * size, Wood, 20f);
            Fx.Shape(PrimitiveType.Sphere, transform, at + Vector3.up * size * 3.4f, Vector3.one * size * 3.2f, Fx.Solid(Leaf));
            Fx.Shape(PrimitiveType.Sphere, transform, at + new Vector3(0.7f, 4.6f, 0.3f) * size, Vector3.one * size * 2.1f, Fx.Solid(Leaf * 1.12f));
        }

        private Vector3 W(float x, float y, float z) { return center + new Vector3(x, y, z); }

        private void Circle(List<Vector3> list, int n, float radius, float offset = 0f, float y = 0f)
        {
            for (int i = 0; i < n; i++) list.Add(center + Vector3.up * y + Quaternion.Euler(0f, offset + i * 360f / n, 0f) * Vector3.forward * radius);
        }

        private void Make(MatchSettings s, Vector3 at)
        {
            settings = s;
            center = at;
            HillCenter = at;
            island = false;
            if (s.Mode == Mode.PushOff) MakePushOff();
            else if (s.Mode == Mode.Football) MakePitch();
            else
            {
                switch (s.Map)
                {
                    case Map.SkyIslands: MakeIslands(); break;
                    case Map.Ruins: MakeRuins(); break;
                    case Map.Crossing: MakeCrossing(); break;
                    case Map.Island: MakeOnIsland(); break;
                    case Map.Volcano: MakeVolcano(); break;
                    default: MakeColiseum(); break;
                }
            }
            if (s.Mode == Mode.KingOfTheHill)
            {
                HillCenter = island ? Ground(center) : center;
                hill = Fx.Ring(transform, HillCenter, HillRadius, Match.Neutral, 0.6f, true);
            }
            MakeObjectives();
            if (!island)
            {
                GameObject lamp = new GameObject("Fill light");
                lamp.transform.SetParent(transform, false);
                lamp.transform.rotation = Quaternion.Euler(55f, 200f, 0f);
                Light l = lamp.AddComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 0.25f;
                l.color = new Color(0.8f, 0.88f, 1f);
            }
            Physics.SyncTransforms();
            if (!island && s.Mode != Mode.PushOff && s.Mode != Mode.Football)
            {
                nodes.AddRange(all);
                for (int i = 0; i < nodes.Count; i++) links[i] = new List<int>();
                for (int i = 0; i < nodes.Count; i++)
                    for (int j = i + 1; j < nodes.Count; j++)
                        if (Walkable(nodes[i], nodes[j]) && Walkable(nodes[j], nodes[i])) { links[i].Add(j); links[j].Add(i); }
            }
        }

        private void MakeColiseum()
        {
            Disc(Vector3.zero, 27f, 1.5f, Sand);
            Disc(Vector3.down * 1.5f, 30f, 3f, SandDark);
            Fx.Rock(transform, Vector3.down * 4f, 32f, 32f, 30f, Dirt);
            for (int i = 0; i < 24; i++)
            {
                Quaternion q = Quaternion.Euler(0f, i * 15f, 0f);
                Block(q * new Vector3(0f, 3f, 27.6f), new Vector3(7.6f, 6f, 1.6f), i % 2 == 0 ? Stone : Stone * 0.92f, i * 15f);
                Block(q * new Vector3(0f, 5f, 31f), new Vector3(8.6f, 10f, 5.4f), SandDark, i * 15f);
                Block(q * new Vector3(0f, 7f, 36f), new Vector3(9.8f, 14f, 5.4f), SandDark * 0.9f, i * 15f);
                if (i % 3 == 0)
                {
                    Block(q * new Vector3(0f, 17f, 36f), new Vector3(1.6f, 8f, 1.6f), Stone, i * 15f);
                    Fx.Shape(PrimitiveType.Cube, transform, q * new Vector3(0f, 18.5f, 34.9f), new Vector3(3f, 4.4f, 0.15f), Fx.Solid(i % 2 == 0 ? Match.Red : Match.Blue), q);
                }
            }
            Block(new Vector3(0f, 20f, 27.6f), new Vector3(80f, 28f, 1f), Color.white, 0f, 0f, false);
            Block(new Vector3(0f, 20f, -27.6f), new Vector3(80f, 28f, 1f), Color.white, 0f, 0f, false);
            Block(new Vector3(27.6f, 20f, 0f), new Vector3(1f, 28f, 80f), Color.white, 0f, 0f, false);
            Block(new Vector3(-27.6f, 20f, 0f), new Vector3(1f, 28f, 80f), Color.white, 0f, 0f, false);
            for (int i = 0; i < 6; i++)
            {
                Vector3 p = Quaternion.Euler(0f, 30f + i * 60f, 0f) * Vector3.forward * 14f;
                float h = i % 2 == 0 ? 6f : 2.4f;   // broken pillars give cover without hiding everything
                Block(p + Vector3.up * h * 0.5f, new Vector3(2.4f, h, 2.4f), Stone, i * 60f);
                Block(p + Vector3.up * 0.3f, new Vector3(3.2f, 0.6f, 3.2f), StoneDark, i * 60f);
                if (i % 2 == 0) Torch(p + Vector3.up * h, 0.7f);
            }
            List<Pose> seats = new List<Pose>();
            for (int row = 0; row < 3; row++)
            {
                float r = row == 0 ? 30.6f : row == 1 ? 35f : 37.2f, y = row == 0 ? 10f : 14f;
                int n = 46 + row * 8;
                for (int i = 0; i < n; i++)
                {
                    Quaternion q = Quaternion.Euler(0f, (i + row * 0.5f) * 360f / n, 0f);
                    seats.Add(new Pose(q * new Vector3(0f, y, r), q * Quaternion.Euler(0f, 180f, 0f)));
                }
            }
            Color[] shirts = { Match.Red * 0.85f, Match.Blue * 0.85f, Match.Neutral * 0.85f, new Color(0.45f, 0.62f, 0.4f), new Color(0.75f, 0.72f, 0.68f), new Color(0.5f, 0.38f, 0.6f) };
            Spectators(seats, g => shirts[g]);
            Floating(8, 58f, new Color(0.55f, 0.85f, 1f));
            for (int i = 0; i < 6; i++)
            {
                red.Add(W(-7.5f + i * 3f, 0f, -21f));
                blue.Add(W(7.5f - i * 3f, 0f, 21f));
            }
            Circle(all, 12, 20.5f);
            Circle(nodes, 6, 9f);
        }

        private void MakeIslands()
        {
            Land(Vector3.zero, 11f, Grass);
            float[] heights = { 0.8f, -0.6f, 0.8f, -0.6f };
            for (int i = 0; i < 4; i++)
            {
                Quaternion q = Quaternion.Euler(0f, i * 90f, 0f);
                Vector3 p = q * new Vector3(0f, heights[i], 28f);
                Land(p, 8.5f, i % 2 == 0 ? Grass : Sand);
                Tree(p + q * new Vector3(4.2f, 0f, 4f), 1.1f);
                Block(p + q * new Vector3(-3.6f, 0.9f, 1f), new Vector3(2.6f, 1.8f, 1.6f), Stone, i * 90f + 25f);
                Bridge(q * new Vector3(0f, 0f, 10.4f), p + q * new Vector3(0f, 0f, -8f), 3.6f);
                // half of the outer ring is connected too, so nobody can camp on a dead end
                Quaternion n = Quaternion.Euler(0f, (i + 1) * 90f, 0f);
                Vector3 to = n * new Vector3(0f, heights[(i + 1) % 4], 28f), dir = Game.Flat(to - p).normalized;
                if (i % 2 == 0) Bridge(p + dir * 8f, to - dir * 8f, 2.6f);
                else
                {
                    // no bridge here: a jump pad on each side
                    AddPad(p + dir * 5.6f, to - dir * 3.5f, 9f);
                    AddPad(to - dir * 5.6f, p + dir * 3.5f, 9f);
                }
                for (int k = 0; k < 3; k++) all.Add(center + p + Quaternion.Euler(0f, k * 120f, 0f) * Vector3.forward * 4.8f);
                if (i % 2 == 0) all.Add(center + (p + to) * 0.5f);
                nodes.Add(center + p);
                nodes.Add(center + p + dir * 6.5f);
                nodes.Add(center + to - dir * 6.5f);
                nodes.Add(center + q * new Vector3(0f, 0f, 8.5f));
                nodes.Add(center + p + q * new Vector3(0f, 0f, -6.5f));
            }
            Block(new Vector3(0f, 1f, 0f), new Vector3(3f, 2f, 3f), StoneDark, 45f);
            Block(new Vector3(0f, 2.6f, 0f), new Vector3(1.6f, 1.2f, 1.6f), Stone, 20f);
            Floating(14, 46f, new Color(0.7f, 0.55f, 1f));
            for (int i = 0; i < 6; i++)
            {
                red.Add(W(-4f + i * 1.7f, 0.8f, -28f + (i % 2) * 2.5f));
                blue.Add(W(4f - i * 1.7f, 0.8f, 28f - (i % 2) * 2.5f));
            }
        }

        private void Bridge(Vector3 a, Vector3 b, float width)
        {
            Vector3 d = b - a;
            GameObject g = Block((a + b) * 0.5f + Vector3.down * 0.25f, new Vector3(width, 0.5f, d.magnitude + 1f), Wood);
            g.transform.localRotation = Quaternion.LookRotation(d);
            for (int s = -1; s <= 1; s += 2)
            {
                GameObject rail = Fx.Shape(PrimitiveType.Cube, transform, (a + b) * 0.5f + Quaternion.LookRotation(d) * new Vector3(s * width * 0.5f, 0.12f, 0f), new Vector3(0.18f, 0.25f, d.magnitude + 1f), Fx.Solid(Wood * 0.75f), Quaternion.LookRotation(d));
                rail.layer = 0;
            }
        }

        private void MakeRuins()
        {
            Block(Vector3.down * 1f, new Vector3(56f, 2f, 56f), new Color(0.44f, 0.55f, 0.36f));
            Block(Vector3.down * 4f, new Vector3(52f, 4f, 52f), Dirt);
            Fx.Rock(transform, Vector3.down * 5f, 31f, 31f, 28f, Dirt * 0.85f);
            for (int i = 0; i < 4; i++)
            {
                Quaternion q = Quaternion.Euler(0f, i * 90f, 0f);
                Block(q * new Vector3(0f, 14f, 27.5f), new Vector3(56f, 28f, 1f), Color.white, i * 90f, 0f, false);
                for (int k = 0; k < 7; k++) Block(q * new Vector3(-24f + k * 8f, 2.5f + (k * 7 + i * 3) % 3, 27.5f), new Vector3(8f, 5f + 2f * ((k * 7 + i * 3) % 3), 1.4f), k % 2 == 0 ? Stone : StoneDark, i * 90f);
            }
            // the same broken walls for everybody: x, z, length, yaw, height
            float[,] walls =
            {
                { -14, -10, 12, 0, 4 }, { 14, 10, 12, 0, 4 }, { -9, 6, 10, 90, 4 }, { 9, -6, 10, 90, 4 }, { -19, 9, 8, 0, 3 }, { 19, -9, 8, 0, 3 },
                { 0, 17, 9, 0, 4 }, { 0, -17, 9, 0, 4 }, { -18, -20, 7, 90, 3 }, { 18, 20, 7, 90, 3 }, { -3, -7, 5, 40, 1.6f }, { 3, 7, 5, 40, 1.6f }
            };
            for (int i = 0; i < walls.GetLength(0); i++) Block(new Vector3(walls[i, 0], walls[i, 4] * 0.5f, walls[i, 1]), new Vector3(walls[i, 2], walls[i, 4], 1.3f), i % 2 == 0 ? Stone : StoneDark, walls[i, 3]);
            for (int s = -1; s <= 1; s += 2)
            {
                // a raised stand with a ramp on both ends
                Block(new Vector3(s * 20f, 1.5f, -s * 20f), new Vector3(8f, 3f, 8f), StoneDark);
                Block(new Vector3(s * 12.6f, 1.24f, -s * 20f), new Vector3(8f, 0.6f, 4f), Wood).transform.localRotation = Quaternion.Euler(0f, 0f, s * 21.5f);
                Tree(new Vector3(-s * 8f, 0f, -s * 21f), 1.2f);
                Torch(new Vector3(-s * 25f, 0f, -s * 12f), 3f);
                Torch(new Vector3(-s * 6f, 0f, s * 25.5f), 3f);
                Torch(new Vector3(s * 23.2f, 3f, -s * 23.2f), 2.2f);
            }
            for (int i = 0; i < 6; i++)
            {
                red.Add(W(-10f + i * 4f, 0f, -24f));
                blue.Add(W(10f - i * 4f, 0f, 24f));
            }
            foreach (Vector2 p in new[] { new Vector2(-23, -5), new Vector2(23, 5), new Vector2(-4, 23), new Vector2(4, -23), new Vector2(-23, 23), new Vector2(23, -13), new Vector2(-23, -23), new Vector2(23, 23), new Vector2(-14, 2), new Vector2(14, -2), new Vector2(0, 12), new Vector2(0, -12) })
                all.Add(W(p.x, 0f, p.y));
            Floating(10, 48f, new Color(0.55f, 1f, 0.75f));
            for (int x = -2; x <= 2; x++)
                for (int z = -2; z <= 2; z++) nodes.Add(W(x * 11f + 2.5f, 0f, z * 11f + 2.5f));
        }

        private void MakeCrossing()
        {
            for (int s = -1; s <= 1; s += 2)
            {
                Color team = s < 0 ? Match.Red : Match.Blue;
                Block(new Vector3(0f, -1f, s * 27f), new Vector3(38f, 2f, 18f), StoneDark);
                Block(new Vector3(0f, -0.02f, s * 27f), new Vector3(36f, 0.1f, 16f), Sand);
                Fx.Rock(transform, new Vector3(0f, -1.9f, s * 27f), 18f, 8.5f, 15f, Dirt);
                for (int x = -1; x <= 1; x++) Bridge(new Vector3(x * 13f, 0f, s * 18f), new Vector3(x * 13f, 0f, x == 0 ? s * 8f : 0f), x == 0 ? 4.5f : 3f);
                Block(new Vector3(-7f, 1f, s * 23f), new Vector3(5f, 2f, 1.2f), Stone);
                Block(new Vector3(7f, 1f, s * 23f), new Vector3(5f, 2f, 1.2f), Stone);
                Block(new Vector3(0f, 1.4f, s * 29f), new Vector3(3f, 2.8f, 3f), Wood, 15f);
                Block(new Vector3(0f, 5f, s * 35.6f), new Vector3(38f, 12f, 0.8f), Stone);
                Fx.Shape(PrimitiveType.Cube, transform, new Vector3(0f, 6f, s * 35.1f), new Vector3(8f, 6f, 0.2f), Fx.Solid(team));
                for (int i = 0; i < 6; i++)
                {
                    (s < 0 ? red : blue).Add(W(-12f + i * 4.8f, 0f, s * 32.5f));
                    if (i % 2 == 0) all.Add(W(-14f + i * 7f, 0f, s * 31.5f));
                }
                for (int x = -1; x <= 1; x++) nodes.Add(W(x * 13f, 0f, s * 20f));
                nodes.Add(W(0f, 0f, s * 6f));
                for (int x = -1; x <= 1; x += 2) Torch(new Vector3(x * 17.6f, 0f, s * 19f), 3f);
            }
            Floating(12, 40f, new Color(1f, 0.75f, 0.4f));
            Disc(Vector3.zero, 9f, 1.4f, Sand);
            Fx.Rock(transform, Vector3.down * 1.2f, 8.6f, 8.6f, 10f, Dirt);
            for (int s = -1; s <= 1; s += 2)
            {
                Bridge(new Vector3(s * 8.4f, 0f, 0f), new Vector3(s * 13f, 0f, 0f), 3f);
                nodes.Add(W(s * 13f, 0f, 0f));
                all.Add(W(s * 5f, 0f, 0f));
            }
            Block(new Vector3(0f, 1.1f, 0f), new Vector3(2.4f, 2.2f, 2.4f), Stone, 45f);
        }

        private void MakePushOff()
        {
            const float size = 3f;
            System.Random r = new System.Random(7);
            List<Tile> list = new List<Tile>();
            for (int x = -6; x <= 6; x++)
                for (int z = -6; z <= 6; z++)
                {
                    float d = new Vector2(x, z).magnitude;
                    if (d > 6.1f) continue;
                    Color c = d < 1.6f ? Match.Neutral * 0.9f : (x + z) % 2 == 0 ? Stone : StoneDark * 1.15f;
                    GameObject g = Block(new Vector3(x * size, -0.75f, z * size), new Vector3(size, 1.5f, size), c);
                    list.Add(new Tile { Object = g, Home = g.transform.localPosition, Normal = g.GetComponent<Renderer>().sharedMaterial, FallsAt = d + (float)r.NextDouble() * 1.3f });
                }
            // outer tiles go first; the nine in the middle stay
            list = list.OrderByDescending(t => t.FallsAt).ToList();
            int falling = list.Count - 9;
            for (int i = 0; i < list.Count; i++) list[i].FallsAt = i < falling ? 14f + 72f * i / falling : float.MaxValue;
            tiles.AddRange(list);
            Circle(all, 10, 11f);
            Floating(12, 36f, new Color(1f, 0.6f, 0.75f));
            red.AddRange(all);
            blue.AddRange(all);
        }

        /// <summary>How far out the platform still reaches (for bots).</summary>
        public static float SafeRadius
        {
            get
            {
                if (current == null || current.tiles.Count == 0) return 100f;
                float far = 3f;
                foreach (Tile t in current.tiles) if (t.Object.activeSelf && !t.Falling) far = Mathf.Max(far, new Vector2(t.Home.x, t.Home.z).magnitude);
                return far;
            }
        }

        private void MakePitch()
        {
            float wide = PitchZ * 2f, longSide = PitchX * 2f;
            Block(new Vector3(0f, -1f, 0f), new Vector3(longSide + 14f, 2f, wide + 10f), Dirt);
            for (int i = 0; i < 8; i++) Block(new Vector3(-PitchX + longSide / 8f * (i + 0.5f), -0.45f, 0f), new Vector3(longSide / 8f, 1f, wide), i % 2 == 0 ? Grass : Grass * 0.9f);
            Fx.Rock(transform, Vector3.down * 1.9f, PitchX + 7f, PitchZ + 5f, 24f, Dirt * 0.85f);
            Material line = Fx.Solid(new Color(0.93f, 0.95f, 0.93f));
            Fx.Shape(PrimitiveType.Cube, transform, new Vector3(0f, 0.06f, 0f), new Vector3(0.35f, 0.04f, wide), line);
            Fx.Ring(transform, center, 7f, Color.white, 0.35f, false);
            for (int s = -1; s <= 1; s += 2)
            {
                Color team = s < 0 ? Match.Red : Match.Blue;
                Fx.Shape(PrimitiveType.Cube, transform, new Vector3(s * PitchX, 0.06f, 0f), new Vector3(0.35f, 0.04f, wide), line);
                Fx.Shape(PrimitiveType.Cube, transform, new Vector3(0f, 0.06f, s * (PitchZ - 0.2f)), new Vector3(longSide, 0.04f, 0.35f), line);
                // boards along the sides, invisible walls above them
                Block(new Vector3(0f, 1.2f, s * (PitchZ + 0.5f)), new Vector3(longSide + 2f, 2.6f, 1f), Wood);
                Block(new Vector3(0f, 17f, s * (PitchZ + 0.5f)), new Vector3(longSide + 14f, 30f, 1f), Color.white, 0f, 0f, false);
                for (int k = -1; k <= 1; k += 2)
                {
                    float z = k * (GoalZ + (PitchZ - GoalZ) * 0.5f);
                    Block(new Vector3(s * (PitchX + 0.6f), 1.2f, z), new Vector3(1f, 2.6f, PitchZ - GoalZ), Wood);
                    Block(new Vector3(s * (PitchX + 0.6f), 17f, z), new Vector3(1f, 30f, PitchZ - GoalZ), Color.white, 0f, 0f, false);
                    Block(new Vector3(s * (PitchX + 0.3f), GoalY * 0.5f, k * (GoalZ + 0.2f)), new Vector3(0.6f, GoalY, 0.6f), team);
                    Block(new Vector3(s * (PitchX + 2.6f), GoalY * 0.5f, k * (GoalZ + 0.2f)), new Vector3(4.4f, GoalY, 0.3f), team * 0.8f);
                }
                Block(new Vector3(s * (PitchX + 0.3f), GoalY + 0.3f, 0f), new Vector3(0.6f, 0.6f, GoalZ * 2f + 1f), team);
                Block(new Vector3(s * (PitchX + 2.6f), GoalY + 0.15f, 0f), new Vector3(4.4f, 0.3f, GoalZ * 2f), team * 0.8f);
                Block(new Vector3(s * (PitchX + 4.8f), 16f, 0f), new Vector3(0.4f, 32f, GoalZ * 2f + 1f), Color.white, 0f, 0f, false);
                Block(new Vector3(s * (PitchX + 4.8f), GoalY * 0.5f, 0f), new Vector3(0.4f, GoalY, GoalZ * 2f), team * 0.65f);
                Block(new Vector3(s * (PitchX + 0.6f), GoalY + 13f, 0f), new Vector3(1f, 26f - 0.8f, GoalZ * 2f), Color.white, 0f, 0f, false);
                for (int i = 0; i < 6; i++) (s < 0 ? red : blue).Add(W(s * (i == 0 ? 8f : i < 3 ? 14f : 22f), 0f, i == 0 ? 0f : (i % 2 == 0 ? 1f : -1f) * (i < 3 ? 8f : 4f + i)));
            }
            List<Pose> seats = new List<Pose>();
            for (int s = -1; s <= 1; s += 2)
                for (int row = 0; row < 4; row++)
                {
                    float z = s * (PitchZ + 3.2f + row * 2.6f), top = 2.4f + row * 1.6f;
                    Fx.Shape(PrimitiveType.Cube, transform, new Vector3(0f, top * 0.5f - 1.5f, z), new Vector3(longSide + 4f, top + 3f, 2.6f), Fx.Solid(row % 2 == 0 ? Stone : StoneDark * 1.2f));
                    for (int i = 0; i < 36; i++) seats.Add(new Pose(new Vector3(-PitchX + 1f + i * 1.77f + row % 2 * 0.8f, top, z), Quaternion.Euler(0f, s > 0 ? 180f : 0f, 0f)));
                }
            Color[] shirts = { Match.Red, Match.Blue, Match.Red * 0.8f, Match.Blue * 0.8f, new Color(0.9f, 0.9f, 0.88f), Match.Neutral * 0.9f };
            Spectators(seats, g => shirts[g]);
            Block(new Vector3(0f, 32f, 0f), new Vector3(longSide + 14f, 1f, wide + 4f), Color.white, 0f, 0f, false);
            all.AddRange(red);
            all.AddRange(blue);
        }

        private void MakeOnIsland()
        {
            island = true;
            zone = 42f;
            Fx.Ring(transform, center, zone, new Color(1f, 0.45f, 0.25f, 0.9f), 0.8f, true);
            Circle(all, 12, 22f);
            for (int i = 0; i < all.Count; i++) all[i] = Ground(all[i]);
            for (int i = 0; i < 6; i++)
            {
                red.Add(Ground(W(-7.5f + i * 3f, 0f, -24f)));
                blue.Add(Ground(W(7.5f - i * 3f, 0f, 24f)));
            }
        }

        // ================================================================ living parts

        private void Update()
        {
            Match m = Match.Instance;
            if (hill != null)
            {
                Color c = m.HillOwner >= 0 ? Match.TeamColor(m.HillOwner) : Match.Neutral;
                hill.startColor = hill.endColor = c;
                hill.startWidth = hill.endWidth = 0.6f + Mathf.Sin(Time.time * 4f) * 0.15f;
            }
            Live();
            if (tiles.Count == 0) return;
            bool running = m.Phase == Phase.Fight;
            if (!running && m.Phase != Phase.Countdown && m.Phase != Phase.Loadout) return;
            float t = running ? m.Settings.Info.Seconds - m.TimeLeft : -10f;
            foreach (Tile tile in tiles) tile.Step(t);
        }
    }
}
