using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using VRoidFallGuys.Core;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace VRoidFallGuys.Game
{
    /// <summary>One bean with the avatar on it: hides the bean's body and costume, and copies its pose every frame.</summary>
    internal sealed class Wearer
    {
        /// <summary>One of the bean's skeletons. It has several when there are separate detail levels.</summary>
        sealed class Rig
        {
            public SkinnedMeshRenderer Body;
            public GameObject Object;
            public Transform[] Joints;      // by Bean, null where missing
            public Retargeter Pose;
            public float BindScale;
        }

        readonly AvatarAsset _asset;
        readonly GameObject _bean;
        readonly Transform _beanRoot;
        readonly GameObject _root;
        readonly Transform _rootTransform;
        readonly Transform[] _nodes;
        readonly bool[] _moves;
        readonly List<SkinnedMeshRenderer> _blinkers = new List<SkinnedMeshRenderer>();
        readonly SpringSolver _springs;
        readonly List<Rig> _rigs = new List<Rig>();
        readonly Dictionary<int, Renderer> _hidden = new Dictionary<int, Renderer>();
        readonly List<(Animator, AnimatorCullingMode)> _animators = new List<(Animator, AnimatorCullingMode)>();
        readonly Dictionary<IntPtr, bool> _owned = new Dictionary<IntPtr, bool>();
        HashSet<int> _known = new HashSet<int>();
        Rig _active;
        bool _visible, _warned;
        int _layer = -1;
        float _nextBlink, _blink;

        public Wearer(AvatarAsset asset, GameObject bean)
        {
            _asset = asset;
            _bean = bean;
            _beanRoot = bean.transform;
            _springs = new SpringSolver(asset.Model);

            _root = new GameObject("VRoid avatar");
            Object.DontDestroyOnLoad(_root);
            _rootTransform = _root.transform;
            var nodes = asset.Model.Nodes;
            _nodes = new Transform[nodes.Length];
            _moves = new bool[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                var t = new GameObject(nodes[i].Name).transform;
                t.SetParent(i == 0 ? _rootTransform : _nodes[nodes[i].Parent], false);
                if (i > 0) t.localPosition = (nodes[i].Rest - nodes[nodes[i].Parent].Rest).ToUnity();
                _nodes[i] = t;
                _moves[i] = i == 0 || nodes[i].Human != null || nodes[i].Springy;
            }
            foreach (var piece in asset.Pieces)
            {
                var go = new GameObject(piece.Name);
                go.transform.SetParent(_rootTransform, false);
                var r = go.AddComponent<SkinnedMeshRenderer>();
                r.sharedMesh = piece.Mesh;
                r.sharedMaterial = piece.Material;
                var bones = new Il2CppReferenceArray<Transform>(piece.Bones.Length);
                for (int b = 0; b < bones.Length; b++) bones[b] = _nodes[piece.Bones[b]];
                r.bones = bones;
                r.rootBone = _nodes[0];
                r.quality = SkinQuality.Bone4;
                r.localBounds = new Bounds(Vector3.zero, Vector3.one * asset.Model.Height * 3f);
                if (piece.Blink) _blinkers.Add(r);
            }
            _root.SetActive(false);
            _nextBlink = Time.time + 2f;
        }

        /// <summary>The bean still exists but is switched off.</summary>
        public bool Dormant => _bean != null && !_bean.activeInHierarchy;

        public bool Owns(Component part)
        {
            var key = part.Pointer;
            if (!_owned.TryGetValue(key, out bool mine)) _owned[key] = mine = _bean != null && part.transform.IsChildOf(_beanRoot);
            return mine;
        }

        /// <summary>Twice a second: notice costume changes, and keep whatever the bean is wearing hidden.</summary>
        public void Refresh()
        {
            if (_bean == null) return;
            _owned.Clear();
            var skins = _bean.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var found = new HashSet<int>();
            foreach (var s in skins) if (s != null && s.sharedMesh != null) found.Add(s.GetInstanceID() * 397 ^ s.sharedMesh.GetInstanceID());
            if (!found.SetEquals(_known) || _rigs.Any(r => r.Body == null))
            {
                _known = found;
                FindRigs(skins);
            }
            if (_rigs.Count == 0) { Unhide(); Show(false); return; }

            foreach (var s in skins) Hide(s);
            foreach (var name in new[] { "Character/GEO", "GEO" })
            {
                var geo = _beanRoot.Find(name);
                if (geo == null) continue;
                foreach (var r in geo.GetComponentsInChildren<MeshRenderer>(true)) Hide(r);
            }

            // with nothing of the bean on screen Unity would stop animating it
            if (_animators.Count == 0)
                foreach (var a in _bean.GetComponentsInChildren<Animator>(true))
                {
                    _animators.Add((a, a.cullingMode));
                    a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
        }

        void Hide(Renderer r)
        {
            if (r == null || r.forceRenderingOff) return;
            r.forceRenderingOff = true;     // unlike "enabled", the game never touches this one
            _hidden[r.GetInstanceID()] = r;
        }

        void Unhide()
        {
            foreach (var r in _hidden.Values) if (r != null) r.forceRenderingOff = false;
            _hidden.Clear();
            foreach (var (a, mode) in _animators) if (a != null) a.cullingMode = mode;
            _animators.Clear();
        }

        void FindRigs(Il2CppArrayBase<SkinnedMeshRenderer> skins)
        {
            _rigs.Clear();
            _active = null;
            foreach (var s in skins)
            {
                if (s == null || s.sharedMesh == null) continue;
                var bones = s.bones;
                if (bones == null || bones.Length < BeanRig.Needed.Length) continue;
                var names = new string[bones.Length];
                for (int i = 0; i < names.Length; i++) names[i] = bones[i] != null ? bones[i].name : null;
                var match = BeanRig.Match(names);
                if (BeanRig.CountNeeded(match) < BeanRig.Needed.Length) continue;
                var bind = s.sharedMesh.bindposes;
                if (bind == null || bind.Length < bones.Length) continue;

                int n = (int)Bean.Count;
                var rig = new Rig { Body = s, Object = s.gameObject, Joints = new Transform[n] };
                var has = new bool[n];
                var position = new System.Numerics.Vector3[n];
                var rotation = new System.Numerics.Quaternion[n];
                for (int b = 0; b < n; b++)
                {
                    if (match[b] < 0) continue;
                    var m = bind[match[b]];
                    var rest = m.inverse;
                    has[b] = true;
                    rig.Joints[b] = bones[match[b]];
                    position[b] = new System.Numerics.Vector3(rest.m03, rest.m13, rest.m23);
                    rotation[b] = Quaternion.LookRotation(new Vector3(rest.m02, rest.m12, rest.m22), new Vector3(rest.m01, rest.m11, rest.m21)).ToCore();
                    if (b == (int)Bean.Torso) rig.BindScale = new Vector3(m.m00, m.m10, m.m20).magnitude;
                }
                rig.Pose = new Retargeter(_asset.Model, has, position, rotation);
                _rigs.Add(rig);
            }
            // the plain body describes the bean best; costumes are the fallback when it is switched off
            _rigs.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
            if (_rigs.Count > 0) Plugin.Logger.LogInfo($"Avatar is on {_bean.name} ({_rigs[0].Body.name}, {_rigs.Count} skeleton{(_rigs.Count == 1 ? "" : "s")})");
            else if (!_warned) { _warned = true; Plugin.Logger.LogWarning($"No bean skeleton found on {_bean.name}: {string.Join(", ", skins.Where(s => s != null).Select(s => s.name))}"); }

            static int Rank(Rig r) => r.Object.name.IndexOf("Body_LOD0", StringComparison.OrdinalIgnoreCase) >= 0 ? 0
                : r.Object.name.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2;
        }

        void Show(bool on)
        {
            if (_visible == on) return;
            _visible = on;
            _root.SetActive(on);
            if (on) _springs.Reset();
        }

        static bool Live(Rig r) => r.Body != null && r.Object.activeInHierarchy && r.Body.enabled;

        /// <param name="newFrame">False when the game moved the bean again after this frame's first copy.</param>
        public void Follow(bool newFrame)
        {
            if (_bean == null) { Show(false); return; }
            if (_active == null || !Live(_active))
            {
                _active = _rigs.FirstOrDefault(Live);
                if (_active != null) _springs.Reset();
            }
            if (_active == null) { Show(false); return; }
            if (!newFrame && !_visible) return;

            var rig = _active;
            var pose = rig.Pose;
            for (int b = 0; b < rig.Joints.Length; b++)
            {
                if (!pose.Has((Bean)b)) continue;
                var t = rig.Joints[b];
                pose.BeanPosition[b] = t.position.ToCore();
                pose.BeanRotation[b] = t.rotation.ToCore();
            }
            var size = rig.Joints[(int)Bean.Torso].lossyScale;
            float scale = Mathf.Abs(size.x) * rig.BindScale;
            if (!(scale > 1e-5f)) { Show(false); return; }

            pose.Solve(scale);
            if (Plugin.Physics.Value) _springs.Step(pose, Time.deltaTime, newFrame);
            if (!float.IsFinite(pose.Hips.LengthSquared())) { Show(false); return; }

            _rootTransform.position = pose.Hips.ToUnity();
            _rootTransform.localScale = Vector3.one * pose.Scale;
            for (int i = 0; i < _nodes.Length; i++)
                if (_moves[i]) _nodes[i].localRotation = pose.Local[i].ToUnity();
            Show(true);

            if (!newFrame) return;
            int layer = rig.Object.layer;       // menus draw the bean with cameras that only see its layer
            if (layer != _layer)
            {
                _layer = layer;
                foreach (var r in _root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) r.gameObject.layer = layer;
            }
            Blink();
        }

        void Blink()
        {
            if (_blinkers.Count == 0 || !Plugin.Blinking.Value) return;
            const float length = 0.16f;
            float into = Time.time - _nextBlink;
            float now = into <= 0 || into >= length ? 0f : 100f * Mathf.Clamp01(1.4f - Mathf.Abs(into / length * 2f - 1f) * 1.4f);
            if (into >= length) _nextBlink = Time.time + Random.Range(1.5f, 5.5f);
            if (Mathf.Approximately(now, _blink)) return;
            _blink = now;
            foreach (var r in _blinkers) r.SetBlendShapeWeight(0, now);
        }

        public void Destroy()
        {
            Unhide();
            if (_root != null) Object.Destroy(_root);
        }
    }
}
