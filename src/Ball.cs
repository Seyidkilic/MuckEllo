using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MuckArena
{
    /// <summary>The football. The host moves it with real physics, the others follow what they are sent.</summary>
    public class Ball : MonoBehaviour
    {
        private const float Radius = 1.15f;
        private static Ball current;

        private Rigidbody rb;
        private Vector3 target, targetVelocity;
        private float sendTimer, stillFor;
        private Vector3 stillAt;
        private int lastTouch = -1;
        private Vector3 lastVelocity;
        private readonly Dictionary<int, float> nextTouch = new Dictionary<int, float>();

        public static Vector3 Position { get { return current != null ? current.transform.position : Arena.InTheSky; } }
        public static Vector3 Velocity { get { return current == null ? Vector3.zero : Game.IsHost ? current.rb.velocity : current.targetVelocity; } }
        public static bool Exists { get { return current != null; } }

        public static bool Near(Vector3 body, float distance)
        {
            return current != null && Vector3.Distance(body + Vector3.down * 0.8f, current.transform.position) < distance;
        }

        public static void Remove()
        {
            if (current != null) Destroy(current.gameObject);
            current = null;
        }

        private static void Create(Vector3 pos)
        {
            if (current != null) return;
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            g.name = "MuckArena_Ball";
            g.layer = LayerMask.NameToLayer("GroundAndObjectOnly");
            g.transform.position = pos;
            g.transform.localScale = Vector3.one * Radius * 2f;
            g.GetComponent<Renderer>().sharedMaterial = Fx.Solid(new Color(0.95f, 0.95f, 0.92f));
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            foreach (Vector3 v in new[]
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t),
                new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            }) Fx.Shape(PrimitiveType.Cylinder, g.transform, v.normalized * 0.478f, new Vector3(0.3f, 0.03f, 0.3f), Fx.Solid(new Color(0.13f, 0.14f, 0.17f)), Quaternion.FromToRotation(Vector3.up, v));
            g.GetComponent<Collider>().sharedMaterial = new PhysicMaterial("ball") { bounciness = 0.7f, dynamicFriction = 0.35f, staticFriction = 0.35f, bounceCombine = PhysicMaterialCombine.Maximum };
            current = g.AddComponent<Ball>();
            current.rb = g.AddComponent<Rigidbody>();
            current.rb.mass = 1f;
            current.rb.drag = 0.22f;
            current.rb.angularDrag = 0.4f;
            current.rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            current.rb.isKinematic = !Game.IsHost;
            current.target = pos;
            TrailRenderer trail = g.AddComponent<TrailRenderer>();
            trail.sharedMaterial = Fx.Clear(new Color(1f, 1f, 1f, 0.35f));
            trail.time = 0.35f;
            trail.startWidth = 1.2f;
            trail.endWidth = 0f;
        }

        public static void HostPlace()
        {
            Vector3 p = Match.Instance.Center + Vector3.up * 4f;
            Create(p);
            current.transform.position = p;
            current.rb.velocity = Vector3.zero;
            current.rb.angularVelocity = Vector3.zero;
            current.lastTouch = -1;
        }

        public static void OnState(Vector3 pos, Vector3 velocity)
        {
            if (Game.IsHost || !Match.Instance.Running || Match.Instance.Settings.Mode != Mode.Football) return;
            Create(pos);
            current.target = pos;
            current.targetVelocity = velocity;
            if (Vector3.Distance(current.transform.position, pos) > 12f) current.transform.position = pos;
        }

        /// <summary>A shot by a player or bot standing next to the ball.</summary>
        public static void HostKick(int from, Vector3 dir, bool lob)
        {
            Fighter f = Match.Instance.Find(from);
            if (current == null || f == null || !f.Alive || !Match.Instance.Fighting || !Near(Game.Position(from), 6.5f)) return;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            Vector3 flat = Game.Flat(dir).normalized;
            Vector3 v = lob ? flat * 17f + Vector3.up * 15f : flat * 32f + Vector3.up * Mathf.Clamp(dir.y * 30f + 4f, 2f, 14f);
            current.rb.velocity = v;
            current.rb.angularVelocity = Vector3.Cross(Vector3.up, v) * 0.6f;
            current.lastTouch = from;
            current.nextTouch[from] = Time.time + 0.4f;
        }

        private void Update()
        {
            // a sudden change of speed is a kick or a hard bounce, on every machine
            float change = (Velocity - lastVelocity).magnitude;
            lastVelocity = Velocity;
            if (change > 9f && Match.Instance.Fighting)
            {
                Sfx.Play("kick", transform.position, Mathf.Clamp01(change / 26f), Random.Range(0.92f, 1.08f));
                if (change > 16f)
                {
                    Vfx.Spray(Vfx.K.Smoke, transform.position, 7, 4f, 1f, new Color(1f, 1f, 1f, 0.5f), new Color(0.75f, 0.9f, 0.6f, 0.4f), 0.5f);
                    Vfx.Hit(transform.position, true);
                }
            }
            if (Game.IsHost) return;
            target += targetVelocity * Time.deltaTime;
            Vector3 before = transform.position;
            transform.position = Vector3.Lerp(transform.position, target, Time.deltaTime * 14f);
            Vector3 moved = transform.position - before;
            transform.Rotate(Vector3.Cross(Vector3.up, moved), moved.magnitude / Radius * Mathf.Rad2Deg, Space.World);
        }

        private void FixedUpdate()
        {
            if (!Game.IsHost) return;
            Match m = Match.Instance;
            Vector3 p = transform.position - m.Center;
            if (m.Phase == Phase.Countdown) rb.velocity = new Vector3(0f, rb.velocity.y, 0f);
            if (m.Fighting)
            {
                foreach (Fighter f in m.Players)
                {
                    float free;
                    if (!f.Alive || (nextTouch.TryGetValue(f.Id, out free) && Time.time < free)) continue;
                    Vector3 body = Game.Position(f.Id), away = Game.Flat(transform.position - body);
                    if (away.magnitude > Radius + 1f || Mathf.Abs(transform.position.y - body.y) > 3f) continue;
                    Vector3 dir = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
                    if (Game.Flat(rb.velocity).magnitude > 15f)
                    {
                        // a hard shot bounces off a body, it is not simply stopped
                        Vector3 shot = Game.Flat(rb.velocity);
                        if (Vector3.Dot(shot, dir) < 0f) rb.velocity = Vector3.Reflect(shot, dir) * 0.45f + Vector3.up * Mathf.Max(3f, rb.velocity.y);
                        lastTouch = f.Id;
                        nextTouch[f.Id] = Time.time + 0.3f;
                        continue;
                    }
                    float run = Mathf.Max(0f, Vector3.Dot(Game.Flat(f.Velocity), dir));
                    Vector3 v = Vector3.Lerp(Game.Flat(rb.velocity), dir * (run * 1.12f + 2.5f), 0.55f);
                    rb.velocity = new Vector3(v.x, rb.velocity.y, v.z);
                    lastTouch = f.Id;
                    nextTouch[f.Id] = Time.time + 0.06f;
                }
                if (Mathf.Abs(p.x) > Arena.PitchX + Radius * 0.9f && Mathf.Abs(p.z) < Arena.GoalZ + 0.5f && p.y < Arena.GoalY + 0.5f) m.HostGoal(p.x > 0f ? 0 : 1, lastTouch);
            }
            if (p.y < -6f || p.magnitude > 70f) HostPlace();
            if (m.Fighting && Vector3.Distance(transform.position, stillAt) < 2.5f) stillFor += Time.fixedDeltaTime;
            else
            {
                stillAt = transform.position;
                stillFor = 0f;
            }
            if (stillFor > 7f)
            {
                // nobody gets it out: throw it back to the middle
                stillFor = 0f;
                rb.velocity = Game.Flat(m.Center - transform.position) * 0.6f + Vector3.up * 14f;
            }
            sendTimer -= Time.fixedDeltaTime;
            if (sendTimer <= 0f)
            {
                sendTimer = 0.05f;
                Net.BallState(transform.position, rb.velocity);
            }
        }
    }
}
