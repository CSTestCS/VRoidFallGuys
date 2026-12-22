using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace VRoidFallGuys.Core
{
    internal enum Surface { Opaque, Cutout, Blend }

    internal sealed class VrmMaterial
    {
        public string Name = "";
        public Vector4 Colour = Vector4.One;     // sRGB
        public int Image = -1;
        public Surface Surface;
        public float Cutoff = 0.5f;
        public bool DoubleSided;
        public int Queue;
        public Vector2 UvScale = Vector2.One, UvOffset;  // in v-up space
    }

    internal struct Vertex
    {
        public Vector3 P, N, Blink;
        public Vector2 Uv;                        // v-up, as Unity wants it
        public int J0, J1, J2, J3;
        public Vector4 W;
    }

    /// <summary>All geometry that shares one material.</summary>
    internal sealed class VrmPart
    {
        public VrmMaterial Material;
        public List<Vertex> Vertices = new List<Vertex>();
        public List<int> Triangles = new List<int>();
        public bool HasBlink;
    }

    internal sealed class VrmNode
    {
        public string Name;
        public int Parent;          // index into VrmModel.Nodes, always smaller than the node's own index, or -1
        public Vector3 Rest;        // position in the rest pose, model space
        public string Human;        // VRM humanoid bone name, or null
        public bool Springy;
    }

    internal struct Support { public int Node; public Vector3 Offset; }

    /// <summary>
    /// A VRM avatar (0.x or 1.0) turned into something simple to animate: Y up, facing +Z, left-handed (Unity),
    /// feet at y = 0, every bone unrotated and unscaled in the rest pose, and sized to a requested height.
    /// </summary>
    internal sealed class VrmModel
    {
        public string Title = "";
        public VrmNode[] Nodes;
        public readonly Dictionary<string, int> Human = new Dictionary<string, int>();
        public readonly List<VrmPart> Parts = new List<VrmPart>();
        public readonly Dictionary<int, byte[]> Images = new Dictionary<int, byte[]>();
        public readonly List<SpringChain> Springs = new List<SpringChain>();
        public readonly List<SpringCollider> Colliders = new List<SpringCollider>();
        public Support[] Supports;
        public float Height;

        static readonly string[] Required =
        {
            "hips", "spine", "head", "leftUpperArm", "leftLowerArm", "leftHand", "rightUpperArm", "rightLowerArm", "rightHand",
            "leftUpperLeg", "leftLowerLeg", "leftFoot", "rightUpperLeg", "rightLowerLeg", "rightFoot"
        };

        Glb _glb;
        bool _v1;
        Matrix4x4[] _world;         // glTF space, row-vector convention
        int[] _newIndex;            // glTF node -> Nodes index

        public static VrmModel Load(string path, float height) => Load(File.ReadAllBytes(path), height);

        public static VrmModel Load(byte[] file, float height)
        {
            var m = new VrmModel { _glb = new Glb(file) };
            m.Read(height);
            m._glb = null; m._world = null;
            return m;
        }

        // VRM 0.x models face -Z and VRM 1.0 models face +Z in glTF's right-handed space. Mirroring a different
        // axis for each makes both face +Z in Unity.
        Vector3 Flip(Vector3 v) => _v1 ? new Vector3(-v.X, v.Y, v.Z) : new Vector3(v.X, v.Y, -v.Z);

        void Read(float height)
        {
            var root = _glb.Json;
            JsonElement vrm = default;
            if (!root.Has("extensions", out var ext) || !(ext.Has("VRMC_vrm", out vrm) || ext.Has("VRM", out vrm)))
                throw new InvalidDataException("This file is a plain 3D model, not a VRM avatar.");
            _v1 = ext.Has("VRMC_vrm", out _);
            if (vrm.Has("meta", out var meta)) Title = _v1 ? meta.Str("name") : meta.Str("title");

            var human = ReadHumanoid(vrm);
            foreach (var need in Required)
                if (!human.ContainsKey(need)) throw new InvalidDataException($"The avatar has no '{need}' bone.");

            ReadNodes(human);
            ReadSprings(ext, vrm);
            var materials = ReadMaterials(vrm);
            ReadMeshes(materials, ReadBlink(vrm));
            if (Parts.Count == 0) throw new InvalidDataException("The avatar has no visible geometry.");

            foreach (var part in Parts) if (part.Material.Image >= 0 && !Images.ContainsKey(part.Material.Image)) Images[part.Material.Image] = ImageBytes(part.Material.Image);
            var alpha = new Dictionary<int, AlphaMap>();
            foreach (var part in Parts)
            {
                AlphaMap map = null;
                if (part.Material.Image >= 0 && part.Material.Surface != Surface.Opaque && !alpha.TryGetValue(part.Material.Image, out map))
                    alpha[part.Material.Image] = map = AlphaMap.FromImage(Images[part.Material.Image]);
                AlphaClip.Apply(part, map);
            }
            Parts.RemoveAll(p => p.Triangles.Count == 0);
            if (Parts.Count == 0) throw new InvalidDataException("The avatar has no visible geometry.");
            foreach (var part in Parts) if (part.Material.DoubleSided) MakeDoubleSided(part);

            BuildSupports();
            Resize(height);
        }

        Dictionary<string, int> ReadHumanoid(JsonElement vrm)
        {
            var result = new Dictionary<string, int>();
            if (!vrm.Has("humanoid", out var humanoid) || !humanoid.Has("humanBones", out var bones)) return result;
            if (bones.ValueKind == JsonValueKind.Array)
            {
                foreach (var b in bones.EnumerateArray())
                    if (b.Int("node", -1) >= 0) result[b.Str("bone")] = b.Int("node", -1);
            }
            else
            {
                foreach (var b in bones.EnumerateObject())
                    if (b.Value.Int("node", -1) >= 0) result[b.Name] = b.Value.Int("node", -1);
            }
            return result;
        }

        void ReadNodes(Dictionary<string, int> human)
        {
            var nodes = _glb.Json.Arr("nodes");
            int n = nodes.Count;
            var parent = new int[n];
            Array.Fill(parent, -1);
            for (int i = 0; i < n; i++)
                foreach (var c in nodes[i].Arr("children")) parent[c.GetInt32()] = i;

            _world = new Matrix4x4[n];
            var depth = new int[n];
            for (int i = 0; i < n; i++)
            {
                int d = 0;
                for (int p = parent[i]; p >= 0; p = parent[p]) if (++d > n) throw new InvalidDataException("The avatar's skeleton loops back on itself.");
                depth[i] = d;
            }
            var order = Enumerable.Range(0, n).OrderBy(i => depth[i]).ToArray();
            foreach (int i in order)
            {
                var local = Local(nodes[i]);
                _world[i] = parent[i] < 0 ? local : local * _world[parent[i]];
            }

            // Everything hangs off the hips, because the hips are what gets placed in the game world.
            int hips = human["hips"];
            _newIndex = new int[n];
            var kept = new List<int> { hips };
            kept.AddRange(order.Where(i => i != hips));
            for (int k = 0; k < kept.Count; k++) _newIndex[kept[k]] = k;

            bool UnderHips(int i) { for (int p = parent[i]; p >= 0; p = parent[p]) if (p == hips) return true; return false; }

            Nodes = new VrmNode[n];
            for (int k = 0; k < n; k++)
            {
                int i = kept[k];
                Nodes[k] = new VrmNode
                {
                    Name = nodes[i].Str("name"),
                    Parent = i == hips ? -1 : UnderHips(i) ? _newIndex[parent[i]] : 0,
                    Rest = Flip(_world[i].Translation)
                };
            }
            foreach (var kv in human)
            {
                if (kv.Value >= n) throw new InvalidDataException("The avatar's skeleton is broken.");
                // VRM 0.x counts the thumb differently from 1.0; only the 1.0 names are used from here on
                string name = kv.Key;
                if (!_v1) name = name.Replace("ThumbIntermediate", "ThumbProximal*").Replace("ThumbProximal", "ThumbMetacarpal").Replace("ThumbMetacarpal*", "ThumbProximal");
                int k = _newIndex[kv.Value];
                Human[name] = k;
                Nodes[k].Human = name;
            }
        }

        static Matrix4x4 Local(JsonElement node)
        {
            var m = node.Nums("matrix", 16);
            if (m != null)
                return new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
            var r = node.Nums("rotation", 4);
            return Matrix4x4.CreateScale(node.Vec3("scale", Vector3.One))
                 * Matrix4x4.CreateFromQuaternion(r == null ? Quaternion.Identity : Quaternion.Normalize(new Quaternion(r[0], r[1], r[2], r[3])))
                 * Matrix4x4.CreateTranslation(node.Vec3("translation", Vector3.Zero));
        }

        byte[] ImageBytes(int image)
        {
            var img = _glb.Json.Arr("images")[image];
            int view = img.Int("bufferView", -1);
            return view < 0 ? Array.Empty<byte>() : _glb.View(view).ToArray();
        }

        // ── materials ────────────────────────────────────────────────────────

        int ImageOf(int texture)
        {
            var textures = _glb.Json.Arr("textures");
            if (texture < 0 || texture >= textures.Count) return -1;
            int image = textures[texture].Int("source", -1);
            return image < _glb.Json.Arr("images").Count ? image : -1;
        }

        List<VrmMaterial> ReadMaterials(JsonElement vrm)
        {
            var result = new List<VrmMaterial>();
            var props = _v1 ? default : vrm.Arr("materialProperties");
            foreach (var m in _glb.Json.Arr("materials"))
            {
                var mat = new VrmMaterial { Name = m.Str("name"), DoubleSided = m.Bool("doubleSided"), Cutoff = m.Num("alphaCutoff", 0.5f) };
                mat.Surface = m.Str("alphaMode") switch { "MASK" => Surface.Cutout, "BLEND" => Surface.Blend, _ => Surface.Opaque };
                mat.Queue = mat.Surface switch { Surface.Blend => 3000, Surface.Cutout => 2450, _ => 2000 };
                if (m.Has("pbrMetallicRoughness", out var pbr))
                {
                    var c = pbr.Nums("baseColorFactor", 4);
                    if (c != null) mat.Colour = new Vector4(Gamma(c[0]), Gamma(c[1]), Gamma(c[2]), c[3]);
                    if (pbr.Has("baseColorTexture", out var tex))
                    {
                        mat.Image = ImageOf(tex.Int("index", -1));
                        if (tex.Has("extensions", out var te) && te.Has("KHR_texture_transform", out var tt))
                        {
                            var s = tt.Nums("scale", 2) ?? new[] { 1f, 1f };
                            var o = tt.Nums("offset", 2) ?? new[] { 0f, 0f };
                            mat.UvScale = new Vector2(s[0], s[1]);
                            mat.UvOffset = new Vector2(o[0], 1f - o[1] - s[1]);
                        }
                    }
                }
                if (m.Has("extensions", out var me) && me.Has("VRMC_materials_mtoon", out var mtoon))
                    mat.Queue += mtoon.Int("renderQueueOffsetNumber", 0);

                int i = result.Count;
                if (i < props.Count && props[i].Str("shader").StartsWith("VRM/", StringComparison.Ordinal))
                    ReadOldMaterial(mat, props[i]);
                result.Add(mat);
            }
            return result;
        }

        void ReadOldMaterial(VrmMaterial mat, JsonElement p)
        {
            if (p.Has("vectorProperties", out var vectors))
            {
                var c = vectors.Nums("_Color", 4);
                if (c != null) mat.Colour = new Vector4(c[0], c[1], c[2], c[3]);
                var st = vectors.Nums("_MainTex", 4);
                if (st != null) { mat.UvOffset = new Vector2(st[0], st[1]); mat.UvScale = new Vector2(st[2], st[3]); }
            }
            if (p.Has("textureProperties", out var textures) && textures.Int("_MainTex", -1) >= 0)
                mat.Image = ImageOf(textures.Int("_MainTex", -1));
            if (p.Str("shader") == "VRM/MToon" && p.Has("floatProperties", out var floats))
            {
                mat.Surface = floats.Int("_BlendMode", 0) switch { 0 => Surface.Opaque, 1 => Surface.Cutout, _ => Surface.Blend };
                mat.Cutoff = floats.Num("_Cutoff", 0.5f);
                mat.DoubleSided = floats.Int("_CullMode", 2) == 0;
            }
            mat.Queue = p.Int("renderQueue", mat.Queue);
        }

        static float Gamma(float c) => c <= 0.0031308f ? Math.Max(c, 0) * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;

        // ── geometry ─────────────────────────────────────────────────────────

        /// <summary>Which morph targets close the eyes: (mesh, target) -> weight.</summary>
        Dictionary<(int, int), float> ReadBlink(JsonElement vrm)
        {
            var result = new Dictionary<(int, int), float>();
            if (_v1)
            {
                if (vrm.Has("expressions", out var e) && e.Has("preset", out var preset) && preset.Has("blink", out var blink))
                    foreach (var b in blink.Arr("morphTargetBinds"))
                    {
                        int node = b.Int("node", -1);
                        int mesh = node >= 0 && node < Nodes.Length ? _glb.Json.Arr("nodes")[node].Int("mesh", -1) : -1;
                        if (mesh >= 0) result[(mesh, b.Int("index", 0))] = b.Num("weight", 1f);
                    }
            }
            else if (vrm.Has("blendShapeMaster", out var master))
            {
                foreach (var g in master.Arr("blendShapeGroups"))
                    if (g.Str("presetName").Equals("blink", StringComparison.OrdinalIgnoreCase))
                        foreach (var b in g.Arr("binds")) result[(b.Int("mesh", -1), b.Int("index", 0))] = b.Num("weight", 100f) / 100f;
            }
            return result;
        }

        void ReadMeshes(List<VrmMaterial> materials, Dictionary<(int, int), float> blink)
        {
            var root = _glb.Json;
            var nodes = root.Arr("nodes");
            var meshes = root.Arr("meshes");
            var cache = new Dictionary<int, float[]>();
            float[] Get(int accessor)
            {
                if (!cache.TryGetValue(accessor, out var f)) cache[accessor] = f = _glb.Floats(accessor, out _);
                return f;
            }

            var parts = new Dictionary<int, VrmPart>();
            for (int ni = 0; ni < nodes.Count; ni++)
            {
                int mi = nodes[ni].Int("mesh", -1);
                if (mi < 0) continue;

                int[] joints = null;
                Matrix4x4[] bake = null;
                int si = nodes[ni].Int("skin", -1);
                if (si >= 0)
                {
                    var skin = root.Arr("skins")[si];
                    var js = skin.Arr("joints");
                    joints = new int[js.Count];
                    bake = new Matrix4x4[js.Count];
                    var ibm = skin.Has("inverseBindMatrices", out var ia) ? Get(ia.GetInt32()) : null;
                    for (int j = 0; j < joints.Length; j++)
                    {
                        int node = js[j].GetInt32();
                        joints[j] = _newIndex[node];
                        var inv = Matrix4x4.Identity;
                        if (ibm != null)
                        {
                            int o = j * 16;
                            inv = new Matrix4x4(ibm[o], ibm[o + 1], ibm[o + 2], ibm[o + 3], ibm[o + 4], ibm[o + 5], ibm[o + 6], ibm[o + 7],
                                ibm[o + 8], ibm[o + 9], ibm[o + 10], ibm[o + 11], ibm[o + 12], ibm[o + 13], ibm[o + 14], ibm[o + 15]);
                        }
                        bake[j] = inv * _world[node];
                    }
                }

                foreach (var prim in meshes[mi].Arr("primitives"))
                {
                    if (prim.Int("mode", 4) != 4 || !prim.Has("attributes", out var at) || at.Int("POSITION", -1) < 0) continue;
                    int material = prim.Int("material", -1);
                    if (!parts.TryGetValue(material, out var part))
                    {
                        part = new VrmPart { Material = material >= 0 && material < materials.Count ? materials[material] : new VrmMaterial { Queue = 2000 } };
                        parts[material] = part;
                        Parts.Add(part);
                    }
                    AddPrimitive(part, prim, at, mi, ni, joints, bake, blink, Get);
                }
            }
        }

        void AddPrimitive(VrmPart part, JsonElement prim, JsonElement at, int mesh, int node, int[] joints, Matrix4x4[] bake,
            Dictionary<(int, int), float> blink, Func<int, float[]> get)
        {
            var pos = get(at.Int("POSITION", -1));
            var nrm = at.Int("NORMAL", -1) >= 0 ? get(at.Int("NORMAL", -1)) : null;
            var uv = at.Int("TEXCOORD_0", -1) >= 0 ? get(at.Int("TEXCOORD_0", -1)) : null;
            float[] jt = null, wt = null;
            if (joints != null && at.Int("JOINTS_0", -1) >= 0 && at.Int("WEIGHTS_0", -1) >= 0)
            {
                jt = get(at.Int("JOINTS_0", -1));
                wt = get(at.Int("WEIGHTS_0", -1));
            }
            int count = pos.Length / 3;
            var index = prim.Int("indices", -1) >= 0 ? _glb.Ints(prim.Int("indices", -1)) : Enumerable.Range(0, count / 3 * 3).ToArray();

            var shapes = new List<(float[] d, float w)>();
            int t = 0;
            foreach (var target in prim.Arr("targets"))
            {
                if (blink.TryGetValue((mesh, t), out float w) && target.Int("POSITION", -1) >= 0) shapes.Add((get(target.Int("POSITION", -1)), w));
                t++;
            }
            part.HasBlink |= shapes.Count > 0;

            var remap = new Dictionary<int, int>();
            var mat = part.Material;
            for (int k = 0; k + 2 < index.Length; k += 3)
            {
                // mirroring an axis turns every triangle inside out, so swap two corners back
                part.Triangles.Add(Add(index[k]));
                part.Triangles.Add(Add(index[k + 2]));
                part.Triangles.Add(Add(index[k + 1]));
            }

            int Add(int i)
            {
                if (remap.TryGetValue(i, out int at2)) return at2;
                if (i < 0 || i >= count) throw new InvalidDataException("The avatar's geometry is broken.");
                var v = new Vertex();
                var p = new Vector3(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
                var n = nrm != null ? new Vector3(nrm[i * 3], nrm[i * 3 + 1], nrm[i * 3 + 2]) : Vector3.UnitY;
                var d = Vector3.Zero;
                foreach (var (sd, sw) in shapes) d += sw * new Vector3(sd[i * 3], sd[i * 3 + 1], sd[i * 3 + 2]);

                float total = wt == null ? 0 : wt[i * 4] + wt[i * 4 + 1] + wt[i * 4 + 2] + wt[i * 4 + 3];
                if (total > 1e-5f)
                {
                    Vector3 bp = default, bn = default, bd = default;
                    for (int c = 0; c < 4; c++)
                    {
                        float w = wt[i * 4 + c] / total;
                        int j = (int)jt[i * 4 + c];
                        if (w <= 0f || j >= joints.Length) { if (w > 0f) throw new InvalidDataException("The avatar's skin weights are broken."); continue; }
                        bp += w * Vector3.Transform(p, bake[j]);
                        bn += w * Vector3.TransformNormal(n, bake[j]);
                        bd += w * Vector3.TransformNormal(d, bake[j]);
                        if (c == 0) { v.J0 = joints[j]; v.W.X = w; }
                        else if (c == 1) { v.J1 = joints[j]; v.W.Y = w; }
                        else if (c == 2) { v.J2 = joints[j]; v.W.Z = w; }
                        else { v.J3 = joints[j]; v.W.W = w; }
                    }
                    p = bp; n = bn; d = bd;
                }
                else
                {
                    p = Vector3.Transform(p, _world[node]); n = Vector3.TransformNormal(n, _world[node]); d = Vector3.TransformNormal(d, _world[node]);
                    v.J0 = _newIndex[node]; v.W.X = 1f;
                }
                v.P = Flip(p);
                v.N = n.LengthSquared() > 1e-12f ? Vector3.Normalize(Flip(n)) : Vector3.UnitY;
                v.Blink = Flip(d);
                if (uv != null) v.Uv = new Vector2(uv[i * 2], 1f - uv[i * 2 + 1]) * mat.UvScale + mat.UvOffset;
                part.Vertices.Add(v);
                return remap[i] = part.Vertices.Count - 1;
            }
        }

        // The game's shader culls back faces, so two-sided cloth and hair gets a real second side.
        static void MakeDoubleSided(VrmPart part)
        {
            if (part.Material.Surface == Surface.Blend) return; // drawn with a shader that never culls
            int n = part.Vertices.Count, t = part.Triangles.Count;
            for (int i = 0; i < n; i++) { var v = part.Vertices[i]; v.N = -v.N; part.Vertices.Add(v); }
            for (int i = 0; i < t; i += 3)
            {
                part.Triangles.Add(part.Triangles[i] + n);
                part.Triangles.Add(part.Triangles[i + 2] + n);
                part.Triangles.Add(part.Triangles[i + 1] + n);
            }
        }

        // ── size and ground contact ──────────────────────────────────────────

        /// <summary>For each body bone, the few skin points that can ever be the lowest point of the avatar.</summary>
        void BuildSupports()
        {
            var directions = SupportDirections();
            var best = new Dictionary<int, (float[] d, Vector3[] p)>();
            foreach (var part in Parts)
                foreach (var v in part.Vertices)
                {
                    int j = v.J0; float w = v.W.X;
                    if (v.W.Y > w) { j = v.J1; w = v.W.Y; }
                    if (v.W.Z > w) { j = v.J2; w = v.W.Z; }
                    if (v.W.W > w) { j = v.J3; w = v.W.W; }
                    while (j >= 0 && Nodes[j].Human == null && !Nodes[j].Springy) j = Nodes[j].Parent;
                    if (j < 0 || Nodes[j].Springy) continue;
                    if (!best.TryGetValue(j, out var b))
                    {
                        b = (new float[directions.Length], new Vector3[directions.Length]);
                        Array.Fill(b.d, float.MinValue);
                        best[j] = b;
                    }
                    var local = v.P - Nodes[j].Rest;
                    for (int k = 0; k < directions.Length; k++)
                    {
                        float dot = Vector3.Dot(local, directions[k]);
                        if (dot > b.d[k]) { b.d[k] = dot; b.p[k] = local; }
                    }
                }
            Supports = best.SelectMany(kv => kv.Value.p.Distinct().Select(p => new Support { Node = kv.Key, Offset = p })).ToArray();
            if (Supports.Length == 0) throw new InvalidDataException("The avatar's body is not attached to its skeleton.");
        }

        internal static Vector3[] SupportDirections()
        {
            var list = new List<Vector3>();
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                        if (x != 0 || y != 0 || z != 0) list.Add(Vector3.Normalize(new Vector3(x, y, z)));
            return list.ToArray();
        }

        void Resize(float height)
        {
            float floor = Supports.Min(s => Nodes[s.Node].Rest.Y + s.Offset.Y);
            float top = Parts.Max(p => p.Vertices.Max(v => v.P.Y));
            float size = top - floor;
            if (!(size > 1e-4f)) throw new InvalidDataException("The avatar has no height.");
            float s = height / size;
            var down = new Vector3(0, floor, 0);

            foreach (var n in Nodes) n.Rest = (n.Rest - down) * s;
            for (int i = 0; i < Supports.Length; i++) Supports[i].Offset *= s;
            foreach (var part in Parts)
                for (int i = 0; i < part.Vertices.Count; i++)
                {
                    var v = part.Vertices[i];
                    v.P = (v.P - down) * s;
                    v.Blink *= s;
                    part.Vertices[i] = v;
                }
            foreach (var c in Colliders) { c.Offset *= s; c.Tail *= s; c.Radius *= s; }
            foreach (var chain in Springs)
                foreach (var j in chain.Joints) { j.Axis *= s; j.Radius *= s; j.Stiffness *= s; j.Gravity *= s; }
            Height = height;
        }

        // ── hair and skirt physics ───────────────────────────────────────────

        void ReadSprings(JsonElement ext, JsonElement vrm)
        {
            var groups = new List<List<int>>();
            var used = new HashSet<int>();
            var children = new List<int>[Nodes.Length];
            for (int i = 0; i < Nodes.Length; i++) children[i] = new List<int>();
            for (int i = 1; i < Nodes.Length; i++) children[Nodes[i].Parent].Add(i);

            int Map(int gltf) => gltf >= 0 && gltf < _newIndex.Length ? _newIndex[gltf] : -1;

            SpringJoint Joint(int node, Vector3 tail, float stiffness, float gravity, Vector3 dir, float drag, float radius) => new SpringJoint
            {
                Node = node, Axis = tail, Stiffness = stiffness, Gravity = dir * gravity, Drag = Math.Clamp(drag, 0f, 1f), Radius = radius
            };

            // body bones are posed by the bean; a file that also lists one as springy would fight that
            bool Usable(int node) => node > 0 && Nodes[node].Human == null && used.Add(node);

            if (_v1)
            {
                if (!ext.Has("VRMC_springBone", out var sb)) return;
                foreach (var c in sb.Arr("colliders"))
                {
                    int gltf = c.Int("node", -1), node = Map(gltf);
                    if (node < 0 || !c.Has("shape", out var shape)) { Colliders.Add(new SpringCollider { Node = -1 }); continue; }
                    bool capsule = shape.Has("capsule", out var s);
                    if (!capsule && !shape.Has("sphere", out s)) { Colliders.Add(new SpringCollider { Node = -1 }); continue; }
                    var a = Flip(Vector3.TransformNormal(s.Vec3("offset", Vector3.Zero), _world[gltf]));
                    Colliders.Add(new SpringCollider
                    {
                        Node = node, Offset = a, Radius = s.Num("radius", 0),
                        Tail = capsule ? Flip(Vector3.TransformNormal(s.Vec3("tail", Vector3.Zero), _world[gltf])) : a
                    });
                }
                foreach (var g in sb.Arr("colliderGroups"))
                {
                    var list = new List<int>();
                    foreach (var c in g.Arr("colliders")) list.Add(c.GetInt32());
                    groups.Add(list);
                }
                foreach (var s in sb.Arr("springs"))
                {
                    var chain = new SpringChain { Colliders = Collect(s) };
                    var js = s.Arr("joints");
                    for (int i = 0; i + 1 < js.Count; i++)
                    {
                        int a = Map(js[i].Int("node", -1)), b = Map(js[i + 1].Int("node", -1));
                        if (a < 0 || b < 0 || (Nodes[b].Rest - Nodes[a].Rest).LengthSquared() < 1e-10f || !Usable(a)) continue;
                        chain.Joints.Add(Joint(a, Nodes[b].Rest - Nodes[a].Rest, js[i].Num("stiffness", 1), js[i].Num("gravityPower", 0),
                            Flip(js[i].Vec3("gravityDir", -Vector3.UnitY)), js[i].Num("dragForce", 0.5f), js[i].Num("hitRadius", 0)));
                    }
                    if (chain.Joints.Count > 0) Springs.Add(chain);
                }
            }
            else
            {
                if (!vrm.Has("secondaryAnimation", out var sa)) return;
                foreach (var g in sa.Arr("colliderGroups"))
                {
                    var list = new List<int>();
                    int node = Map(g.Int("node", -1));
                    foreach (var c in g.Arr("colliders"))
                    {
                        // 0.x wrote these in Unity's own axes, so no flip
                        var o = c.Vec3("offset", Vector3.Zero);
                        list.Add(Colliders.Count);
                        Colliders.Add(new SpringCollider { Node = node, Offset = o, Tail = o, Radius = c.Num("radius", 0) });
                    }
                    groups.Add(list);
                }
                foreach (var g in sa.Arr("boneGroups"))
                {
                    var colliders = Collect(g);
                    foreach (var b in g.Arr("bones"))
                    {
                        int start = Map(b.GetInt32());
                        if (start <= 0) continue;
                        var chain = new SpringChain { Colliders = colliders };
                        var todo = new Stack<int>();
                        todo.Push(start);
                        while (todo.Count > 0)
                        {
                            int i = todo.Pop();
                            if (!Usable(i)) continue;
                            Vector3 tail;
                            if (children[i].Count > 0) tail = Nodes[children[i][0]].Rest - Nodes[i].Rest;
                            else
                            {
                                var along = Nodes[i].Rest - Nodes[Nodes[i].Parent].Rest;
                                tail = along.LengthSquared() > 1e-10f ? Vector3.Normalize(along) * 0.07f : -Vector3.UnitY * 0.07f;
                            }
                            if (tail.LengthSquared() > 1e-10f)
                                chain.Joints.Add(Joint(i, tail, g.Num("stiffiness", 1), g.Num("gravityPower", 0),
                                    g.Vec3("gravityDir", -Vector3.UnitY), g.Num("dragForce", 0.4f), g.Num("hitRadius", 0.02f)));
                            foreach (int c in children[i]) todo.Push(c);
                        }
                        // parents have the smaller index, and must be solved first
                        chain.Joints.Sort((x, y) => x.Node.CompareTo(y.Node));
                        if (chain.Joints.Count > 0) Springs.Add(chain);
                    }
                }
            }

            foreach (var chain in Springs) foreach (var j in chain.Joints) Nodes[j.Node].Springy = true;

            int[] Collect(JsonElement owner)
            {
                var list = new List<int>();
                foreach (var g in owner.Arr("colliderGroups"))
                {
                    int i = g.GetInt32();
                    if (i >= 0 && i < groups.Count) list.AddRange(groups[i].Where(c => c >= 0 && c < Colliders.Count && Colliders[c].Node >= 0));
                }
                return list.Distinct().ToArray();
            }
        }
    }
}
