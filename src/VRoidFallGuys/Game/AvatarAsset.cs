using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using VRoidFallGuys.Core;
using Object = UnityEngine.Object;

namespace VRoidFallGuys.Game
{
    /// <summary>The avatar's textures, meshes and materials, shared by every copy of it. Built a piece per frame.</summary>
    internal sealed class AvatarAsset
    {
        internal sealed class Piece
        {
            public string Name; public Mesh Mesh; public Material Material; public int[] Bones; public bool Blink;
        }

        public readonly VrmModel Model;
        public readonly List<Piece> Pieces = new List<Piece>();
        readonly Dictionary<int, Texture2D> _textures = new Dictionary<int, Texture2D>();
        readonly Queue<int> _images;
        readonly Queue<VrmPart> _parts;
        static Texture2D _matte;

        const HideFlags Keep = HideFlags.HideAndDontSave;   // survive scene changes

        public AvatarAsset(VrmModel model)
        {
            Model = model;
            _images = new Queue<int>(model.Parts.Select(p => p.Material.Image).Where(i => i >= 0).Distinct());
            _parts = new Queue<VrmPart>(model.Parts);
        }

        /// <summary>Does a slice of the work. True once everything is ready.</summary>
        public bool BuildStep()
        {
            if (_images.Count > 0)
            {
                int i = _images.Dequeue();
                _textures[i] = MakeTexture(Model.Images[i]);
                Model.Images.Remove(i);
                return false;
            }
            if (_parts.Count > 0)
            {
                Pieces.Add(MakePiece(_parts.Dequeue(), Pieces.Count));
                return false;
            }
            Model.Parts.Clear();    // now lives on the graphics card
            return true;
        }

        static Texture2D MakeTexture(byte[] file)
        {
            // starting out as DXT5 makes Unity compress on load, a quarter of the memory
            foreach (var format in new[] { TextureFormat.DXT5, TextureFormat.RGBA32 })
            {
                var t = new Texture2D(4, 4, format, true) { hideFlags = Keep, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
                if (ImageConversion.LoadImage(t, file, true)) return t;
                Object.Destroy(t);
            }
            return null;
        }

        Piece MakePiece(VrmPart part, int order)
        {
            int n = part.Vertices.Count;
            var bones = new List<int>();
            var slot = new Dictionary<int, int>();
            int Slot(int node)
            {
                if (slot.TryGetValue(node, out int s)) return s;
                bones.Add(node);
                return slot[node] = bones.Count - 1;
            }

            var p = new Vector3[n]; var nrm = new Vector3[n]; var uv = new Vector2[n]; var w = new BoneWeight[n];
            for (int i = 0; i < n; i++)
            {
                var v = part.Vertices[i];
                p[i] = v.P.ToUnity(); nrm[i] = v.N.ToUnity(); uv[i] = new Vector2(v.Uv.X, v.Uv.Y);
                var b = new BoneWeight { boneIndex0 = Slot(v.J0), weight0 = v.W.X };
                if (v.W.Y > 0) { b.boneIndex1 = Slot(v.J1); b.weight1 = v.W.Y; }
                if (v.W.Z > 0) { b.boneIndex2 = Slot(v.J2); b.weight2 = v.W.Z; }
                if (v.W.W > 0) { b.boneIndex3 = Slot(v.J3); b.weight3 = v.W.W; }
                w[i] = b;
            }

            var mesh = new Mesh { name = "VRoid " + part.Material.Name, hideFlags = Keep };
            if (n > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = p;
            mesh.normals = nrm;
            mesh.uv = uv;
            mesh.boneWeights = w;
            mesh.bindposes = bones.Select(b => Matrix4x4.Translate(-Model.Nodes[b].Rest.ToUnity())).ToArray();
            mesh.SetTriangles(part.Triangles.ToArray(), 0);
            mesh.RecalculateBounds();

            bool blink = false;
            if (part.HasBlink)
                try { AddBlink(mesh, part); blink = true; }
                catch (Exception e) { Plugin.Logger.LogWarning($"Blinking is unavailable: {e.Message}"); }

            return new Piece { Name = part.Material.Name, Mesh = mesh, Material = MakeMaterial(part.Material, order), Bones = bones.ToArray(), Blink = blink };
        }

        // separate method so that a game update dropping this Unity call only costs the blinking
        static void AddBlink(Mesh mesh, VrmPart part)
        {
            var d = new Vector3[part.Vertices.Count];
            for (int i = 0; i < d.Length; i++) d[i] = part.Vertices[i].Blink.ToUnity();
            var zero = new Vector3[d.Length];
            mesh.AddBlendShapeFrame("blink", 100f, d, zero, zero);
        }

        Material MakeMaterial(VrmMaterial m, int order)
        {
            var colour = new Color(m.Colour.X, m.Colour.Y, m.Colour.Z, m.Colour.W);
            Texture2D texture = null;
            if (m.Image >= 0) _textures.TryGetValue(m.Image, out texture);

            var blended = m.Surface == Surface.Blend ? Shader.Find("Sprites/Default") : null;
            var shader = blended != null ? blended : LitShader();
            var mat = new Material(shader) { name = "VRoid " + m.Name, hideFlags = Keep, color = colour };
            if (texture != null) mat.mainTexture = texture;
            if (blended != null)
            {
                // after everything solid; the avatar's own order decides between lashes, irises and highlights
                mat.renderQueue = 2900 + Math.Clamp((m.Queue - 2900) / 25, 0, 80) + Math.Min(order, 19);
            }
            else if (mat.HasProperty("_MetallicSmoothness"))
            {
                // the game's standard surface is shiny plastic by default; anime skin and cloth should be matte
                mat.SetTexture("_MetallicSmoothness", Matte());
                if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", Color.black);
            }
            else
            {
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0f);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            }
            return mat;
        }

        static Shader LitShader()
        {
            foreach (var s in Resources.FindObjectsOfTypeAll<Shader>())
                if (s != null && s.name == "Mediatonic/ENV_Standard_Uber") return s;
            foreach (var name in new[] { "Mediatonic/ENV_Standard_Uber", "Standard", "Legacy Shaders/Diffuse", "Sprites/Default" })
            {
                var s = Shader.Find(name);
                if (s == null) continue;
                Plugin.Logger.LogWarning($"The game's usual surface shader was not found, using {name}. Colours may look different.");
                return s;
            }
            throw new InvalidOperationException("No usable shader was found in the game.");
        }

        static Texture2D Matte()
        {
            if (_matte != null) return _matte;
            _matte = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = Keep };
            _matte.SetPixel(0, 0, new Color(0f, 0f, 0f, 0f));
            _matte.Apply();
            return _matte;
        }

        public void Destroy()
        {
            foreach (var p in Pieces) { Object.Destroy(p.Mesh); Object.Destroy(p.Material); }
            foreach (var t in _textures.Values) if (t != null) Object.Destroy(t);
            Pieces.Clear();
            _textures.Clear();
        }
    }

    internal static class Convert
    {
        public static Vector3 ToUnity(this System.Numerics.Vector3 v) => new Vector3(v.X, v.Y, v.Z);
        public static Quaternion ToUnity(this System.Numerics.Quaternion q) => new Quaternion(q.X, q.Y, q.Z, q.W);
        public static System.Numerics.Vector3 ToCore(this Vector3 v) => new System.Numerics.Vector3(v.x, v.y, v.z);
        public static System.Numerics.Quaternion ToCore(this Quaternion q) => new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
    }
}
