using System;
using System.Collections.Generic;
using System.Numerics;

namespace VRoidFallGuys.Core
{
    internal sealed class SpringJoint
    {
        public int Node;
        public Vector3 Axis;        // rest offset from this joint to the next one
        public float Stiffness, Drag, Radius;
        public Vector3 Gravity;
    }

    internal sealed class SpringChain
    {
        public readonly List<SpringJoint> Joints = new List<SpringJoint>();
        public int[] Colliders = Array.Empty<int>();
    }

    internal sealed class SpringCollider
    {
        public int Node;
        public Vector3 Offset, Tail;    // equal for spheres
        public float Radius;
    }

    /// <summary>VRM spring bones: hair, skirts and accessories swinging behind the body.</summary>
    internal sealed class SpringSolver
    {
        // The bean sprints and gets launched far faster than spring bones are tuned for, so most of the
        // body's own travel is not passed on to them.
        const float TravelIgnored = 0.8f;
        const float Teleport = 1.5f;    // avatar heights in one frame

        readonly VrmModel _model;
        readonly Vector3[] _now, _before;    // tail positions by node
        readonly Vector3[] _a, _b;
        Vector3 _hips;
        bool _started;

        public SpringSolver(VrmModel model)
        {
            _model = model;
            _now = new Vector3[model.Nodes.Length]; _before = new Vector3[model.Nodes.Length];
            _a = new Vector3[model.Colliders.Count]; _b = new Vector3[model.Colliders.Count];
        }

        public void Reset() => _started = false;

        /// <summary>
        /// Bends the springy nodes of an already solved pose. With advance off no time passes: the current swing is
        /// put back onto a pose that was solved again within the same frame.
        /// </summary>
        public void Step(Retargeter pose, float dt, bool advance = true)
        {
            if (_model.Springs.Count == 0) return;
            var nodes = _model.Nodes;
            float scale = pose.Scale;
            dt = Math.Clamp(dt, 0f, 1f / 30f);

            var travel = pose.Hips - _hips;
            _hips = pose.Hips;
            bool restart = !_started || travel.Length() > Teleport * _model.Height * scale || !float.IsFinite(travel.LengthSquared());
            _started = true;
            if (advance) travel *= TravelIgnored;

            for (int c = 0; c < _a.Length; c++)
            {
                var col = _model.Colliders[c];
                if (col.Node < 0) continue;
                _a[c] = pose.Position[col.Node] + Vector3.Transform(col.Offset, pose.World[col.Node]) * scale;
                _b[c] = pose.Position[col.Node] + Vector3.Transform(col.Tail, pose.World[col.Node]) * scale;
            }

            // Joints are ordered parents first. A springy node's parent is either a posed body node or an
            // earlier joint, except for plain connector nodes in between, which are refreshed on the way.
            foreach (var chain in _model.Springs)
            {
                foreach (var j in chain.Joints)
                {
                    int parent = nodes[j.Node].Parent;
                    if (!nodes[parent].Springy && nodes[parent].Human == null && parent != 0) Refresh(pose, parent);
                    var rest = pose.World[parent];
                    var origin = pose.Position[parent] + Vector3.Transform(nodes[j.Node].Rest - nodes[parent].Rest, rest) * scale;
                    pose.Position[j.Node] = origin;
                    var axis = Vector3.Transform(j.Axis, rest);
                    float length = axis.Length() * scale;
                    var aim = Vector3.Normalize(axis);

                    Vector3 next;
                    if (restart) { next = origin + aim * length; _before[j.Node] = _now[j.Node] = next; }
                    else if (!advance)
                    {
                        _before[j.Node] += travel;
                        _now[j.Node] = next = Keep(_now[j.Node] + travel, origin, aim, length);
                    }
                    else
                    {
                        var now = _now[j.Node] + travel;
                        var before = _before[j.Node] + travel;
                        next = now + (now - before) * (1f - j.Drag) + (aim * j.Stiffness + j.Gravity) * (dt * scale);
                        next = Keep(next, origin, aim, length);
                        foreach (int c in chain.Colliders)
                        {
                            float reach = (_model.Colliders[c].Radius + j.Radius) * scale;
                            var near = Closest(_a[c], _b[c], next);
                            var off = next - near;
                            float d = off.Length();
                            if (d >= reach || d < 1e-6f) continue;
                            next = Keep(near + off * (reach / d), origin, aim, length);
                        }
                        _before[j.Node] = now;
                        _now[j.Node] = next;
                    }
                    var bend = Retargeter.FromTo(aim, next - origin);
                    pose.World[j.Node] = Quaternion.Normalize(bend * rest);
                    pose.Local[j.Node] = Quaternion.Normalize(Quaternion.Conjugate(rest) * pose.World[j.Node]);
                }
            }
        }

        void Refresh(Retargeter pose, int node)
        {
            int parent = _model.Nodes[node].Parent;
            if (parent > 0 && !_model.Nodes[parent].Springy && _model.Nodes[parent].Human == null) Refresh(pose, parent);
            pose.World[node] = pose.World[parent];
            pose.Position[node] = pose.Position[parent] + Vector3.Transform(_model.Nodes[node].Rest - _model.Nodes[parent].Rest, pose.World[parent]) * pose.Scale;
        }

        static Vector3 Keep(Vector3 p, Vector3 origin, Vector3 aim, float length)
        {
            var d = p - origin;
            float l = d.Length();
            return origin + (l > 1e-6f && float.IsFinite(l) ? d / l : aim) * length;
        }

        static Vector3 Closest(Vector3 a, Vector3 b, Vector3 p)
        {
            var ab = b - a;
            float l = ab.LengthSquared();
            return l < 1e-12f ? a : a + ab * Math.Clamp(Vector3.Dot(p - a, ab) / l, 0f, 1f);
        }
    }
}
