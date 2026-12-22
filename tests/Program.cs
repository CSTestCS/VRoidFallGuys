// Checks the avatar loader and retargeter without the game.
//   dotnet run --project tests -- avatar.vrm [more.vrm ...]
//   dotnet run --project tests -- --dump outDir avatar.vrm     (also writes posed meshes for rendering)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using VRoidFallGuys.Core;

static class Program
{
    static int _failed;

    static void Check(bool ok, string what)
    {
        if (!ok) { _failed++; Console.WriteLine("   FAIL " + what); }
    }

    static int Main(string[] args)
    {
        string dump = null;
        if (args.Length > 1 && args[0] == "--dump") { dump = args[1]; args = args.Skip(2).ToArray(); Directory.CreateDirectory(dump); }
        BadFiles();
        Names();
        foreach (var path in args)
        {
            try { Avatar(path, dump); }
            catch (Exception e) { _failed++; Console.WriteLine($"   FAIL {Path.GetFileName(path)}: {e}"); }
        }
        Console.WriteLine(_failed == 0 ? "all good" : $"{_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static void BadFiles()
    {
        foreach (var bytes in new[] { Array.Empty<byte>(), new byte[64], System.Text.Encoding.ASCII.GetBytes("glTF this is not really a model") })
        {
            try { VrmModel.Load(bytes, 1); Check(false, "bad file accepted"); }
            catch (InvalidDataException) { }
        }
    }

    static void Names()
    {
        var names = new[] { "Root", "Torso_C_jnt", "Torso_C_jnt_NoStrechSquash", "Finger01_R_jnt_04", "Finger01_R_jnt_03", "Wrist_R_jnt1", "Head_C_jnt01" };
        var m = BeanRig.Match(names);
        Check(m[(int)Bean.Torso] == 2 && m[(int)Bean.RightFinger01A] == 4 && m[(int)Bean.RightFinger01B] == 3 && m[(int)Bean.RightWrist] == 5
              && m[(int)Bean.Head] == 6 && m[(int)Bean.LeftWrist] == -1, "bone name matching");
    }

    // ── a stand-in for the game's bean: same joints, deliberately awkward joint axes ─────────────

    static readonly Bean[] Parent = BuildParents();
    static Bean[] BuildParents()
    {
        var p = new Bean[(int)Bean.Count];
        p[(int)Bean.Torso] = Bean.Count; p[(int)Bean.Chest] = Bean.Torso; p[(int)Bean.Head] = Bean.Chest; p[(int)Bean.Pelvis] = Bean.Torso;
        for (int o = 0; o <= 13; o += 13)
        {
            void Set(Bean b, Bean q) => p[(int)b + o] = q >= Bean.LeftShoulder ? q + o : q;
            Set(Bean.LeftShoulder, Bean.Chest); Set(Bean.LeftElbow, Bean.LeftShoulder); Set(Bean.LeftWrist, Bean.LeftElbow);
            Set(Bean.LeftHip, Bean.Pelvis); Set(Bean.LeftKnee, Bean.LeftHip); Set(Bean.LeftAnkle, Bean.LeftKnee); Set(Bean.LeftBall, Bean.LeftAnkle);
            foreach (var f in new[] { Bean.LeftFinger01A, Bean.LeftFinger02A, Bean.LeftThumbA }) { Set(f, Bean.LeftWrist); Set(f + 1, f); }
        }
        return p;
    }

    sealed class Pose
    {
        public string Name; public Quaternion Root = Quaternion.Identity; public Vector3 At; public float Scale = 1;
        public Dictionary<Bean, Quaternion> Bend = new();      // in canonical axes
    }

    static Quaternion Rx(float d) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, d * MathF.PI / 180);
    static Quaternion Ry(float d) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, d * MathF.PI / 180);
    static Quaternion Rz(float d) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, d * MathF.PI / 180);

    static List<Pose> Poses() => new()
    {
        new Pose { Name = "rest" },
        new Pose { Name = "idle", Root = Ry(20), At = new(3, 5, -2), Bend = { [Bean.LeftShoulder] = Rz(50), [Bean.RightShoulder] = Rz(-50), [Bean.Head] = Ry(15) } },
        new Pose { Name = "run", Root = Ry(-60), At = new(0, 1, 0), Scale = 1.4f, Bend = {
            [Bean.Torso] = Rx(15), [Bean.LeftHip] = Rx(-45), [Bean.LeftKnee] = Rx(40), [Bean.RightHip] = Rx(35), [Bean.RightKnee] = Rx(30),
            [Bean.LeftShoulder] = Ry(-35) * Rz(35), [Bean.RightShoulder] = Ry(-35) * Rz(-35), [Bean.LeftElbow] = Ry(40), [Bean.RightElbow] = Ry(-40) } },
        new Pose { Name = "dive", At = new(0, 2, 0), Bend = { [Bean.Torso] = Rx(80), [Bean.Head] = Rx(-30), [Bean.LeftShoulder] = Rz(-70), [Bean.RightShoulder] = Rz(70) } },
        new Pose { Name = "fallen", Root = Rz(95), At = new(0, 0.3f, 0), Bend = { [Bean.LeftHip] = Rx(-30), [Bean.RightHip] = Rx(20) } },
    };

    static void Avatar(string path, string dump)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var model = VrmModel.Load(path, BeanRig.Height);
        int tris = model.Parts.Sum(p => p.Triangles.Count / 3), verts = model.Parts.Sum(p => p.Vertices.Count);
        Console.WriteLine($"{Path.GetFileName(path)}: '{model.Title}' loaded in {clock.ElapsedMilliseconds} ms, {model.Nodes.Length} nodes, {model.Parts.Count} parts, " +
            $"{verts} verts, {tris} tris, {model.Springs.Count} springs, {model.Colliders.Count} colliders, {model.Supports.Length} supports");

        // orientation and size
        Vector3 N(string b) => model.Nodes[model.Human[b]].Rest;
        Check(N("leftUpperArm").X < N("rightUpperArm").X, "left arm should be at -X");
        Check(N("head").Y > N("hips").Y && N("hips").Y > N("leftFoot").Y, "should stand upright");
        if (model.Human.ContainsKey("leftToes")) Check(N("leftToes").Z > N("leftFoot").Z, "should face +Z");
        var all = model.Parts.SelectMany(p => p.Vertices).ToList();
        Check(MathF.Abs(all.Max(v => v.P.Y) - BeanRig.Height) < 1e-3f, "height should equal the bean's");
        Check(MathF.Abs(model.Supports.Min(s => model.Nodes[s.Node].Rest.Y + s.Offset.Y)) < 1e-3f, "feet should be on the floor");
        Check(all.All(v => MathF.Abs(v.W.X + v.W.Y + v.W.Z + v.W.W - 1) < 1e-3f), "weights should sum to 1");
        Check(all.All(v => float.IsFinite(v.P.LengthSquared() + v.N.LengthSquared() + v.Uv.LengthSquared())), "no NaN");
        Check(model.Nodes.Skip(1).Select((n, i) => n.Parent <= i).All(x => x), "parents first");
        if (!model.Parts.Any(p => p.HasBlink)) Console.WriteLine("   note: no blink shape");
        Check(model.Parts.All(p => p.Material.Surface != Surface.Cutout), "cutouts baked");
        float facing = 0, area = 0;
        foreach (var p in model.Parts)
            for (int i = 0; i < p.Triangles.Count; i += 3)
            {
                Vertex a = p.Vertices[p.Triangles[i]], b = p.Vertices[p.Triangles[i + 1]], c = p.Vertices[p.Triangles[i + 2]];
                var n = Vector3.Cross(b.P - a.P, c.P - a.P);
                area += n.Length();
                facing += Vector3.Dot(n, Vector3.Normalize(a.N + b.N + c.N + new Vector3(1e-9f)));
            }
        Check(facing > 0.8f * area, $"triangles should face outwards in Unity's winding ({facing / area:0.00})");

        // awkward but valid bean: mesh lying on its back, every joint with its own axes, in other units
        const float unit = 0.8f;
        var meshAxes = Rx(-90) * Ry(180);
        var rnd = new Random(5);
        int count = (int)Bean.Count;
        var bindPos = new Vector3[count]; var bindRot = new Quaternion[count]; var has = new bool[count];
        for (int i = 0; i < count; i++)
        {
            has[i] = true;
            bindPos[i] = Vector3.Transform(BeanRig.Bones[i].Rest * unit, meshAxes) + new Vector3(0.1f, 0.2f, 0.3f);
            bindRot[i] = Quaternion.CreateFromYawPitchRoll((float)rnd.NextDouble() * 6, (float)rnd.NextDouble() * 6, (float)rnd.NextDouble() * 6);
        }
        var solver = new Retargeter(model, has, bindPos, bindRot);
        var springs = new SpringSolver(model);

        foreach (var pose in Poses())
        {
            var world = new Quaternion[count]; var pos = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                var bend = pose.Bend.TryGetValue((Bean)i, out var q) ? q : Quaternion.Identity;
                var par = Parent[i];
                if (par == Bean.Count) { world[i] = pose.Root * bend; pos[i] = pose.At + Vector3.Transform(BeanRig.Bones[i].Rest, pose.Root) * pose.Scale; }
                else
                {
                    world[i] = world[(int)par] * bend;
                    pos[i] = pos[(int)par] + Vector3.Transform(BeanRig.Bones[i].Rest - BeanRig.Bones[(int)par].Rest, world[(int)par]) * pose.Scale;
                }
                solver.BeanPosition[i] = pos[i];
                solver.BeanRotation[i] = world[i] * Quaternion.Conjugate(meshAxes) * bindRot[i];
            }
            clock.Restart();
            solver.Solve(pose.Scale / unit);
            springs.Reset();
            for (int k = 0; k < 60; k++) springs.Step(solver, 1 / 60f);
            var settled = (Quaternion[])solver.World.Clone();
            solver.Solve(pose.Scale / unit);
            springs.Step(solver, 0, advance: false);
            Check(settled.Zip(solver.World).All(q => MathF.Abs(Quaternion.Dot(q.First, q.Second)) > 0.9999f), $"{pose.Name}: solving twice in a frame should change nothing");
            double ms = clock.Elapsed.TotalMilliseconds;

            Check(MathF.Abs(solver.Scale - pose.Scale) < 1e-3f, $"{pose.Name}: scale {solver.Scale}");
            float low = model.Supports.Min(s => solver.Position[s.Node].Y + Vector3.Transform(s.Offset, solver.World[s.Node]).Y * solver.Scale);
            float bean = Enumerable.Range(0, count).Min(i => BeanRig.Bones[i].Skin.Min(s => pos[i].Y + Vector3.Transform(s, world[i]).Y * pose.Scale));
            Check(MathF.Abs(low - bean) < 1e-3f, $"{pose.Name}: ground contact {low} vs {bean}");

            void Limb(string a, string b, Bean x, Bean y)
            {
                var mine = Vector3.Normalize(solver.Position[model.Human[b]] - solver.Position[model.Human[a]]);
                var his = Vector3.Normalize(pos[(int)y] - pos[(int)x]);
                Check(Vector3.Dot(mine, his) > 0.999f, $"{pose.Name}: {a} should point the way the bean's does ({Vector3.Dot(mine, his):0.000})");
            }
            Limb("leftUpperArm", "leftLowerArm", Bean.LeftShoulder, Bean.LeftElbow); Limb("rightUpperArm", "rightLowerArm", Bean.RightShoulder, Bean.RightElbow);
            Limb("leftLowerArm", "leftHand", Bean.LeftElbow, Bean.LeftWrist); Limb("rightLowerArm", "rightHand", Bean.RightElbow, Bean.RightWrist);

            for (int i = 1; i < model.Nodes.Length; i++)
            {
                int p = model.Nodes[i].Parent;
                float want = (model.Nodes[i].Rest - model.Nodes[p].Rest).Length() * pose.Scale;
                if (model.Nodes[i].Human != null) Check(MathF.Abs((solver.Position[i] - solver.Position[p]).Length() - want) < 2e-3f, $"{pose.Name}: {model.Nodes[i].Name} changed length");
            }
            Check(solver.World.All(q => MathF.Abs(q.Length() - 1) < 1e-3f), $"{pose.Name}: rotations valid");

            // the Unity side only applies Local rotations; make sure they rebuild the same pose
            var w2 = new Quaternion[model.Nodes.Length]; var p2 = new Vector3[model.Nodes.Length];
            for (int i = 0; i < w2.Length; i++)
            {
                int p = model.Nodes[i].Parent;
                w2[i] = i == 0 ? solver.Local[0] : w2[p] * solver.Local[i];
                p2[i] = i == 0 ? solver.Hips : p2[p] + Vector3.Transform(model.Nodes[i].Rest - model.Nodes[p].Rest, w2[p]) * solver.Scale;
                if (model.Nodes[i].Human != null || model.Nodes[i].Springy) Check((p2[i] - solver.Position[i]).Length() < 3e-3f, $"{pose.Name}: hierarchy mismatch at {model.Nodes[i].Name}");
            }
            if (dump != null) Dump(Path.Combine(dump, Path.GetFileNameWithoutExtension(path) + "." + pose.Name), model, w2, p2, solver.Scale, pose, world, pos);
            else if (pose.Name == "run") Console.WriteLine($"   solve + 60 physics steps: {ms:0.00} ms");
        }
    }

    static void Dump(string file, VrmModel model, Quaternion[] w, Vector3[] p, float scale, Pose pose, Quaternion[] beanW, Vector3[] beanP)
    {
        using var o = new BinaryWriter(File.Create(file + ".bin"));
        void V(Vector3 v) { o.Write(v.X); o.Write(v.Y); o.Write(v.Z); }
        o.Write(pose.Scale);
        for (int i = 0; i < beanP.Length; i++) { V(beanP[i]); o.Write(beanW[i].X); o.Write(beanW[i].Y); o.Write(beanW[i].Z); o.Write(beanW[i].W); }
        o.Write(model.Parts.Count);
        foreach (var part in model.Parts)
        {
            var m = part.Material;
            o.Write((int)m.Surface); o.Write(m.DoubleSided && m.Surface != Surface.Blend ? 1 : 0); o.Write(m.Image); o.Write(m.Colour.X); o.Write(m.Colour.Y); o.Write(m.Colour.Z); o.Write(m.Colour.W);
            o.Write(part.Vertices.Count); o.Write(part.Triangles.Count);
            foreach (var v in part.Vertices)
            {
                Vector3 S(int j, float k) => k <= 0 ? default : k * (p[j] + Vector3.Transform(v.P - model.Nodes[j].Rest, w[j]) * scale);
                V(S(v.J0, v.W.X) + S(v.J1, v.W.Y) + S(v.J2, v.W.Z) + S(v.J3, v.W.W)); o.Write(v.Uv.X); o.Write(v.Uv.Y);
            }
            foreach (int t in part.Triangles) o.Write(t);
        }
        foreach (var kv in model.Images)
        {
            string img = Path.Combine(Path.GetDirectoryName(file), Path.GetFileName(file).Split('.')[0] + ".img" + kv.Key + ".png");
            if (!File.Exists(img)) File.WriteAllBytes(img, kv.Value);
        }
    }
}
