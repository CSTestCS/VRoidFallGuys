using System;
using System.Collections.Generic;
using System.Numerics;

namespace VRoidFallGuys.Core
{
    /// <summary>
    /// Cuts see-through areas out of the mesh itself.
    /// VRoid clothes and hair rely on alpha-tested textures, but the only lit shader that can be counted on inside
    /// the game is opaque. Trimming triangles along the texture's alpha edge gives the same look with any shader.
    /// </summary>
    internal static class AlphaClip
    {
        public static void Apply(VrmPart part, AlphaMap map)
        {
            var mat = part.Material;
            if (mat.Surface == Surface.Opaque) return;

            float tint = mat.Colour.W;
            if (map == null)
            {
                if (mat.Surface == Surface.Cutout) { if (tint < mat.Cutoff) part.Triangles.Clear(); mat.Surface = Surface.Opaque; }
                else if (tint > 0.99f) mat.Surface = Surface.Opaque;
                else if (tint < 0.01f) part.Triangles.Clear();
                return;
            }

            float cut = mat.Cutoff;
            if (mat.Surface == Surface.Blend)
            {
                // "Transparent" cloth or hair that is really solid with soft edges sorts badly when blended, so
                // only genuinely translucent things (lashes, highlights, glass) stay blended.
                if (tint < 0.95f || SolidShare(part, map) < 0.6f) { DropInvisible(part, map); return; }
                cut = 0.5f;
            }
            cut = Math.Clamp(cut / Math.Max(tint, 1e-3f), 0.004f, 0.996f);

            // Finer steps follow the edge more closely but cost triangles; settle for the finest that fits.
            var verts = part.Vertices; var tris = part.Triangles;
            int budget = tris.Count / 3 * 2 + 12000;
            for (float texels = Math.Max(3f, Math.Max(map.Width, map.Height) / 512f); ; texels *= 1.6f)
            {
                part.Vertices = new List<Vertex>(verts); part.Triangles = tris;
                if (Clip(part, map, cut, texels, budget)) break;
            }
            mat.Surface = Surface.Opaque;
        }

        static float SolidShare(VrmPart part, AlphaMap map)
        {
            float solid = 0, seen = 0;
            var t = part.Triangles; var v = part.Vertices;
            for (int i = 0; i < t.Count; i += 3)
            {
                Vertex a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                float area = Vector3.Cross(b.P - a.P, c.P - a.P).Length() * 0.25f;
                Look((a.Uv + b.Uv + c.Uv) / 3f); Look(a.Uv * 0.6f + b.Uv * 0.2f + c.Uv * 0.2f);
                Look(a.Uv * 0.2f + b.Uv * 0.6f + c.Uv * 0.2f); Look(a.Uv * 0.2f + b.Uv * 0.2f + c.Uv * 0.6f);
                void Look(Vector2 uv)
                {
                    float s = map.Sample(uv.X, 1f - uv.Y);
                    if (s > 0.05f) seen += area;
                    if (s > 0.95f) solid += area;
                }
            }
            return seen > 0 ? solid / seen : 0;
        }

        static void DropInvisible(VrmPart part, AlphaMap map)
        {
            var keep = new List<int>();
            var t = part.Triangles; var v = part.Vertices;
            for (int i = 0; i < t.Count; i += 3)
            {
                Range(map, v[t[i]].Uv, v[t[i + 1]].Uv, v[t[i + 2]].Uv, out _, out float max);
                if (max > 0.02f) { keep.Add(t[i]); keep.Add(t[i + 1]); keep.Add(t[i + 2]); }
            }
            part.Triangles = keep;
            Compact(part);
        }

        static void Range(AlphaMap map, Vector2 a, Vector2 b, Vector2 c, out float min, out float max)
        {
            var lo = Vector2.Min(a, Vector2.Min(b, c));
            var hi = Vector2.Max(a, Vector2.Max(b, c));
            map.Range(lo.X, 1f - hi.Y, hi.X, 1f - lo.Y, out min, out max);
        }

        static bool Clip(VrmPart part, AlphaMap map, float cut, float texels, int budget)
        {
            var verts = part.Vertices;
            var source = part.Triangles;
            var output = new List<int>(source.Count);
            var mids = new Dictionary<(int, int), int>();
            var edges = new Dictionary<(int, int), int>();
            var alpha = new List<float>(verts.Count);
            foreach (var v in verts) alpha.Add(map.Sample(v.Uv.X, 1f - v.Uv.Y));
            var size = new Vector2(map.Width, map.Height);

            var stack = new Stack<(int, int, int, int)>();
            for (int i = 0; i < source.Count; i += 3)
            {
                if (output.Count / 3 > budget && texels < 4096f) return false;
                stack.Push((source[i], source[i + 1], source[i + 2], 0));
                while (stack.Count > 0)
                {
                    var (a, b, c, depth) = stack.Pop();
                    Range(map, verts[a].Uv, verts[b].Uv, verts[c].Uv, out float min, out float max);
                    if (max < cut) continue;
                    if (min >= cut) { output.Add(a); output.Add(b); output.Add(c); continue; }

                    float longest = Math.Max(((verts[a].Uv - verts[b].Uv) * size).Length(),
                        Math.Max(((verts[b].Uv - verts[c].Uv) * size).Length(), ((verts[c].Uv - verts[a].Uv) * size).Length()));
                    if (longest > texels && depth < 9)
                    {
                        int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                        stack.Push((a, ab, ca, depth + 1)); stack.Push((ab, b, bc, depth + 1));
                        stack.Push((ca, bc, c, depth + 1)); stack.Push((ab, bc, ca, depth + 1));
                        continue;
                    }
                    bool ia = alpha[a] >= cut, ib = alpha[b] >= cut, ic = alpha[c] >= cut;
                    int inside = (ia ? 1 : 0) + (ib ? 1 : 0) + (ic ? 1 : 0);
                    if (inside == 3) { output.Add(a); output.Add(b); output.Add(c); }
                    else if (inside == 1)
                    {
                        if (ib) (a, b, c) = (b, c, a); else if (ic) (a, b, c) = (c, a, b);
                        output.Add(a); output.Add(Edge(a, b)); output.Add(Edge(a, c));
                    }
                    else if (inside == 2)
                    {
                        if (!ib) (a, b, c) = (b, c, a); else if (!ic) (a, b, c) = (c, a, b);
                        int eb = Edge(b, a), ec = Edge(c, a);     // a is the corner to cut off
                        output.Add(eb); output.Add(b); output.Add(c);
                        output.Add(eb); output.Add(c); output.Add(ec);
                    }
                }
            }
            part.Triangles = output;
            Compact(part);
            return true;

            int Mid(int x, int y)
            {
                var key = x < y ? (x, y) : (y, x);
                if (!mids.TryGetValue(key, out int m)) mids[key] = m = AddLerp(key.Item1, key.Item2, 0.5f);
                return m;
            }

            int Edge(int inner, int outer)
            {
                if (edges.TryGetValue((inner, outer), out int e)) return e;
                // texture edges are nearly on/off, so search for the crossing instead of assuming a ramp
                Vector2 a = verts[inner].Uv, b = verts[outer].Uv;
                float lo = 0f, hi = 1f;
                for (int k = 0; k < 7; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    var uv = Vector2.Lerp(a, b, mid);
                    if (map.Sample(uv.X, 1f - uv.Y) >= cut) lo = mid; else hi = mid;
                }
                return edges[(inner, outer)] = AddLerp(inner, outer, (lo + hi) * 0.5f);
            }

            int AddLerp(int x, int y, float t)
            {
                var v = Lerp(verts[x], verts[y], t);
                verts.Add(v);
                alpha.Add(map.Sample(v.Uv.X, 1f - v.Uv.Y));
                return verts.Count - 1;
            }
        }

        static Vertex Lerp(in Vertex a, in Vertex b, float t)
        {
            var v = new Vertex { P = Vector3.Lerp(a.P, b.P, t), Uv = Vector2.Lerp(a.Uv, b.Uv, t), Blink = Vector3.Lerp(a.Blink, b.Blink, t) };
            var n = Vector3.Lerp(a.N, b.N, t);
            v.N = n.LengthSquared() > 1e-10f ? Vector3.Normalize(n) : a.N;

            Span<int> j = stackalloc int[8];
            Span<float> w = stackalloc float[8];
            int count = 0;
            Put(a.J0, a.W.X * (1 - t), j, w, ref count); Put(a.J1, a.W.Y * (1 - t), j, w, ref count);
            Put(a.J2, a.W.Z * (1 - t), j, w, ref count); Put(a.J3, a.W.W * (1 - t), j, w, ref count);
            Put(b.J0, b.W.X * t, j, w, ref count); Put(b.J1, b.W.Y * t, j, w, ref count);
            Put(b.J2, b.W.Z * t, j, w, ref count); Put(b.J3, b.W.W * t, j, w, ref count);
            for (int i = 0; i < count && i < 4; i++)       // keep the four strongest, strongest first
            {
                int best = i;
                for (int k = i + 1; k < count; k++) if (w[k] > w[best]) best = k;
                (w[i], w[best]) = (w[best], w[i]); (j[i], j[best]) = (j[best], j[i]);
            }
            float sum = 0;
            for (int i = 0; i < 4 && i < count; i++) sum += w[i];
            if (sum <= 0) { v.J0 = a.J0; v.W.X = 1; return v; }
            if (count > 0) { v.J0 = j[0]; v.W.X = w[0] / sum; }
            if (count > 1) { v.J1 = j[1]; v.W.Y = w[1] / sum; }
            if (count > 2) { v.J2 = j[2]; v.W.Z = w[2] / sum; }
            if (count > 3) { v.J3 = j[3]; v.W.W = w[3] / sum; }
            return v;
        }

        static void Put(int joint, float weight, Span<int> j, Span<float> w, ref int count)
        {
            if (weight <= 0f) return;
            for (int i = 0; i < count; i++) if (j[i] == joint) { w[i] += weight; return; }
            j[count] = joint; w[count++] = weight;
        }

        static void Compact(VrmPart part)
        {
            var map = new Dictionary<int, int>();
            var verts = new List<Vertex>();
            for (int i = 0; i < part.Triangles.Count; i++)
            {
                int o = part.Triangles[i];
                if (!map.TryGetValue(o, out int n)) { map[o] = n = verts.Count; verts.Add(part.Vertices[o]); }
                part.Triangles[i] = n;
            }
            part.Vertices = verts;
        }
    }
}
