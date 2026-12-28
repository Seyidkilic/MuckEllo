using System.Collections.Generic;
using UnityEngine;

namespace MuckArena
{
    /// <summary>Shapes, materials and short effects, all made at runtime.</summary>
    internal static class Fx
    {
        private static readonly Dictionary<Color32, Material> solid = new Dictionary<Color32, Material>();
        private static readonly Dictionary<Color32, Material> clear = new Dictionary<Color32, Material>();
        private static Shader lit, flat;

        private static Shader Lit { get { return lit != null ? lit : lit = Shader.Find("Standard") ?? Shader.Find("Diffuse"); } }
        private static Shader Flat { get { return flat != null ? flat : flat = Shader.Find("Sprites/Default") ?? Lit; } }

        public static Material Solid(Color c, float glow = 0f)
        {
            Color32 key = c;
            key.a = (byte)Mathf.Clamp(255 - Mathf.RoundToInt(glow * 50f), 0, 255);
            Material m;
            if (solid.TryGetValue(key, out m) && m != null) return m;
            m = new Material(Lit) { color = new Color(c.r, c.g, c.b) };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.05f);
            if (glow > 0f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", c * glow);
            }
            solid[key] = m;
            return m;
        }

        public static Material Clear(Color c)
        {
            Material m;
            if (clear.TryGetValue(c, out m) && m != null) return m;
            m = new Material(Flat) { color = c };
            clear[c] = m;
            return m;
        }

        /// <summary>A shape without collider.</summary>
        public static GameObject Shape(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material m, Quaternion? rotation = null)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            if (rotation.HasValue) g.transform.localRotation = rotation.Value;
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        /// <summary>The craggy underside of a floating island: wide on top, a point at the bottom. Nothing rises above top.</summary>
        public static void Rock(Transform parent, Vector3 top, float rx, float rz, float depth, Color c)
        {
            const int sides = 16;
            float[] wide = { 1f, 0.9f, 0.66f, 0.38f, 0.14f }, deep = { 0f, 0.16f, 0.42f, 0.72f, 0.93f };
            System.Random r = new System.Random(Mathf.RoundToInt(top.x * 7f + top.z * 13f + rx * 3f));
            Vector3[,] p = new Vector3[wide.Length, sides];
            for (int i = 0; i < wide.Length; i++)
                for (int k = 0; k < sides; k++)
                {
                    float a = k * Mathf.PI * 2f / sides, w = wide[i] * (i == 0 ? 1f : 0.85f + (float)r.NextDouble() * 0.3f), d = deep[i] + (i == 0 ? 0f : ((float)r.NextDouble() - 0.5f) * 0.1f);
                    p[i, k] = new Vector3(Mathf.Cos(a) * rx * w, -depth * d, Mathf.Sin(a) * rz * w);
                }
            List<Vector3> v = new List<Vector3>();
            Vector3 tip = Vector3.down * depth;
            for (int k = 0; k < sides; k++)
            {
                int n = (k + 1) % sides;
                for (int i = 0; i + 1 < wide.Length; i++) v.AddRange(new[] { p[i, k], p[i, n], p[i + 1, k], p[i, n], p[i + 1, n], p[i + 1, k] });
                v.AddRange(new[] { p[wide.Length - 1, k], p[wide.Length - 1, n], tip });
                v.AddRange(new[] { Vector3.zero, p[0, n], p[0, k] });
            }
            int[] t = new int[v.Count];
            for (int i = 0; i < t.Length; i++) t[i] = i;
            Mesh m = new Mesh { name = "Rock" };
            m.SetVertices(v);
            m.triangles = t;
            m.RecalculateNormals();
            GameObject g = new GameObject("Rock");
            g.transform.SetParent(parent, false);
            g.transform.localPosition = top;
            g.AddComponent<MeshFilter>().sharedMesh = m;
            g.AddComponent<MeshRenderer>().sharedMaterial = Solid(c);
            g.AddComponent<MeshOwner>().Mesh = m;
        }

        private sealed class MeshOwner : MonoBehaviour
        {
            public Mesh Mesh;
            private void OnDestroy() { Destroy(Mesh); }
        }

        public static LineRenderer Ring(Transform parent, Vector3 center, float radius, Color c, float width, bool onGround)
        {
            GameObject g = new GameObject("Ring");
            g.transform.SetParent(parent, false);
            LineRenderer l = g.AddComponent<LineRenderer>();
            l.sharedMaterial = Clear(Color.white);
            l.useWorldSpace = true;
            l.loop = true;
            l.positionCount = 72;
            l.startWidth = l.endWidth = width;
            l.startColor = l.endColor = c;
            l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            for (int i = 0; i < 72; i++)
            {
                Vector3 p = center + Quaternion.Euler(0f, i * 5f, 0f) * Vector3.forward * radius;
                if (onGround) p = Arena.Ground(p);
                l.SetPosition(i, p + Vector3.up * 0.25f);
            }
            return l;
        }

        public static void Burst(Vector3 pos, float radius, Color c, float life)
        {
            GameObject g = Shape(PrimitiveType.Sphere, null, pos, Vector3.one * 0.2f, new Material(Flat) { color = c });
            Grow e = g.AddComponent<Grow>();
            e.Radius = radius;
            e.Life = life;
        }

        private sealed class Grow : MonoBehaviour
        {
            public float Radius, Life;
            private float age;

            private void Update()
            {
                age += Time.deltaTime;
                float k = age / Life;
                if (k >= 1f)
                {
                    Destroy(GetComponent<Renderer>().sharedMaterial);
                    Destroy(gameObject);
                    return;
                }
                transform.localScale = Vector3.one * Mathf.Lerp(0.2f, Radius * 2f, Mathf.Sqrt(k));
                Color c = GetComponent<Renderer>().sharedMaterial.color;
                c.a *= 1f - Time.deltaTime / Life;
                GetComponent<Renderer>().sharedMaterial.color = c;
            }
        }
    }
}
