using System;
using System.Collections.Generic;
using System.Numerics;

namespace VRoidFallGuys.Core
{
    /// <summary>
    /// Copies the bean's pose onto an avatar every frame.
    /// Only rotations are taken from the bean, so the avatar keeps its own limb lengths. The hips follow the bean's body,
    /// and the whole avatar is then moved up or down so that it touches the ground exactly when the bean does.
    /// </summary>
    internal sealed class Retargeter
    {
        readonly struct Drive
        {
            public readonly int Node; public readonly Bean A, B; public readonly float Blend; public readonly Quaternion Align;
            public Drive(int node, Bean a, Bean b, float blend, Quaternion align) { Node = node; A = a; B = b; Blend = blend; Align = align; }
        }

        readonly VrmModel _model;
        readonly Drive[] _drive;        // by node, Node = -1 when the node just follows its parent
        readonly bool[] _has = new bool[(int)Bean.Count];
        readonly Quaternion[] _bindInverse = new Quaternion[(int)Bean.Count];
        readonly Quaternion[] _delta = new Quaternion[(int)Bean.Count];
        readonly Quaternion _axes;
        readonly float _unit;           // bean mesh units per canonical unit

        /// <summary>Filled in by the caller before Solve: where the bean's joints are, in the world.</summary>
        public readonly Vector3[] BeanPosition = new Vector3[(int)Bean.Count];
        public readonly Quaternion[] BeanRotation = new Quaternion[(int)Bean.Count];

        /// <summary>Results: rotation of every avatar node in the world (rest pose = canonical axes), and relative to its parent.</summary>
        public readonly Quaternion[] World, Local;
        public readonly Vector3[] Position;
        public Vector3 Hips;
        public float Scale;

        public bool Has(Bean b) => _has[(int)b];

        /// <param name="bind">Rest matrices of the matched bean joints in bean mesh space, column-vector convention rotation + position.</param>
        public Retargeter(VrmModel model, bool[] has, Vector3[] bindPosition, Quaternion[] bindRotation)
        {
            _model = model;
            Array.Copy(has, _has, _has.Length);
            foreach (var b in BeanRig.Needed) if (!has[(int)b]) throw new ArgumentException($"The bean has no {b} joint.");

            Vector3 P(Bean b) => bindPosition[(int)b];
            var spine = P(Bean.Chest) - P(Bean.Pelvis);
            var up = Vector3.Normalize(spine);
            var right = Vector3.Normalize(P(Bean.RightShoulder) - P(Bean.LeftShoulder));
            right = Vector3.Normalize(right - up * Vector3.Dot(right, up));
            var forward = Vector3.Cross(right, up);
            _axes = FromAxes(right, up, forward);
            _unit = spine.Length() / (BeanRig.Bones[(int)Bean.Chest].Rest - BeanRig.Bones[(int)Bean.Pelvis].Rest).Length();

            for (int i = 0; i < _has.Length; i++)
                if (_has[i]) _bindInverse[i] = Quaternion.Conjugate(Quaternion.Normalize(bindRotation[i]));

            int n = model.Nodes.Length;
            World = new Quaternion[n]; Local = new Quaternion[n]; Position = new Vector3[n];
            _drive = new Drive[n];
            for (int i = 0; i < n; i++) _drive[i] = new Drive(-1, 0, 0, 0, Quaternion.Identity);
            BuildDrives();
        }

        void BuildDrives()
        {
            bool upperChest = _model.Human.ContainsKey("upperChest"), chest = _model.Human.ContainsKey("chest");
            Set("hips", Bean.Pelvis);
            Set("spine", Bean.Torso, Bean.Chest, chest ? 0f : 0.5f);
            Set("chest", Bean.Torso, Bean.Chest, upperChest ? 0.5f : 1f);
            Set("upperChest", Bean.Chest);
            Set("neck", Bean.Chest, Bean.Head, 0.5f);
            Set("head", Bean.Head);

            foreach (bool left in new[] { true, false })
            {
                string s = left ? "left" : "right";
                int o = left ? 0 : Bean.RightShoulder - Bean.LeftShoulder;
                Bean shoulder = Bean.LeftShoulder + o, elbow = Bean.LeftElbow + o, wrist = Bean.LeftWrist + o;

                // both rigs rest with their arms out, but not at exactly the same angle
                var upper = Align(s + "UpperArm", s + "LowerArm", shoulder, elbow);
                var lower = _has[(int)wrist] ? Align(s + "LowerArm", s + "Hand", elbow, wrist) : upper;
                Set(s + "Shoulder", Bean.Chest);
                Set(s + "UpperArm", shoulder, shoulder, 0, upper);
                Set(s + "LowerArm", elbow, elbow, 0, lower);
                Set(s + "Hand", wrist, wrist, 0, lower);

                // the bean has two fingers and a thumb per hand
                Finger("Index", Bean.LeftFinger01A + o); Finger("Middle", Bean.LeftFinger01A + o);
                Finger("Ring", Bean.LeftFinger02A + o); Finger("Little", Bean.LeftFinger02A + o);
                Set(s + "ThumbMetacarpal", Bean.LeftThumbA + o, Bean.LeftThumbA + o, 0, lower);
                Set(s + "ThumbProximal", Bean.LeftThumbB + o, Bean.LeftThumbB + o, 0, lower);
                Set(s + "ThumbDistal", Bean.LeftThumbB + o, Bean.LeftThumbB + o, 0, lower);

                Set(s + "UpperLeg", Bean.LeftHip + o);
                Set(s + "LowerLeg", Bean.LeftKnee + o);
                Set(s + "Foot", Bean.LeftAnkle + o);
                Set(s + "Toes", Bean.LeftBall + o);

                void Finger(string name, Bean first)
                {
                    Set(s + name + "Proximal", first, first, 0, lower);
                    Set(s + name + "Intermediate", first + 1, first + 1, 0, lower);
                    Set(s + name + "Distal", first + 1, first + 1, 0, lower);
                }
            }

            void Set(string bone, Bean a, Bean? b = null, float blend = 0f, Quaternion? align = null)
            {
                if (!_model.Human.TryGetValue(bone, out int node) || !_has[(int)a] || !_has[(int)(b ?? a)]) return;
                _drive[node] = new Drive(node, a, b ?? a, blend, align ?? Quaternion.Identity);
            }

            Quaternion Align(string from, string to, Bean a, Bean b)
            {
                var avatar = _model.Nodes[_model.Human[to]].Rest - _model.Nodes[_model.Human[from]].Rest;
                return FromTo(avatar, BeanRig.Bones[(int)b].Rest - BeanRig.Bones[(int)a].Rest);
            }
        }

        /// <param name="beanScale">World size of one bean mesh unit.</param>
        public void Solve(float beanScale)
        {
            Scale = beanScale * _unit;
            for (int i = 0; i < _has.Length; i++)
                if (_has[i]) _delta[i] = Quaternion.Normalize(BeanRotation[i] * _bindInverse[i] * _axes);

            var nodes = _model.Nodes;
            for (int i = 0; i < nodes.Length; i++)
            {
                var d = _drive[i];
                var parent = i == 0 ? Quaternion.Identity : World[nodes[i].Parent];
                if (d.Node < 0) { World[i] = i == 0 ? _delta[(int)Bean.Pelvis] : parent; Local[i] = i == 0 ? World[i] : Quaternion.Identity; continue; }
                var r = d.Blend <= 0f ? _delta[(int)d.A] : Quaternion.Slerp(_delta[(int)d.A], _delta[(int)d.B], d.Blend);
                World[i] = Quaternion.Normalize(r * d.Align);
                Local[i] = Quaternion.Normalize(Quaternion.Conjugate(parent) * World[i]);
            }

            // ride along as if the avatar's hips were a point inside the bean's body
            const int torso = (int)Bean.Torso;
            Hips = BeanPosition[torso] + Vector3.Transform(nodes[0].Rest - BeanRig.Bones[torso].Rest, _delta[torso]) * Scale;
            PlaceNodes();

            float bean = float.MaxValue, mine = float.MaxValue;
            for (int i = 0; i < _has.Length; i++)
            {
                if (!_has[i]) continue;
                var down = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(_delta[i])) * Scale;
                foreach (var p in BeanRig.Bones[i].Skin) bean = Math.Min(bean, BeanPosition[i].Y + Vector3.Dot(p, down));
            }
            foreach (var s in _model.Supports)
                mine = Math.Min(mine, Position[s.Node].Y + Vector3.Transform(s.Offset, World[s.Node]).Y * Scale);

            float lift = bean - mine;
            Hips.Y += lift;
            for (int i = 0; i < Position.Length; i++) Position[i].Y += lift;
        }

        void PlaceNodes()
        {
            var nodes = _model.Nodes;
            Position[0] = Hips;
            for (int i = 1; i < nodes.Length; i++)
            {
                int p = nodes[i].Parent;
                Position[i] = Position[p] + Vector3.Transform(nodes[i].Rest - nodes[p].Rest, World[p]) * Scale;
            }
        }

        public static Quaternion FromTo(Vector3 a, Vector3 b)
        {
            a = Vector3.Normalize(a); b = Vector3.Normalize(b);
            float dot = Vector3.Dot(a, b);
            if (dot < -0.99999f)
            {
                var axis = Vector3.Cross(Math.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY, a);
                return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
            }
            return Quaternion.Normalize(new Quaternion(Vector3.Cross(a, b), 1f + dot));
        }

        /// <summary>Rotation that takes X, Y, Z to the given perpendicular unit vectors.</summary>
        public static Quaternion FromAxes(Vector3 x, Vector3 y, Vector3 z)
            => Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }
}
