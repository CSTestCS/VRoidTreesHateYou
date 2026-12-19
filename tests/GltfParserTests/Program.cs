using System;
using System.Collections.Generic;
using System.Linq;
using VRoidTreesHateYou.Gltf;

internal static class Program
{
    private static int _failures;

    private static void Check(bool ok, string what)
    {
        if (!ok) { _failures++; Console.WriteLine("  FAIL: " + what); }
    }

    private static int Main(string[] args)
    {
        if (args.Length == 0) { Console.WriteLine("usage: GltfParserTests <file.vrm> ..."); return 2; }
        foreach (var path in args) TestFile(path);
        Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : _failures + " CHECK(S) FAILED");
        return _failures == 0 ? 0 : 1;
    }

    // Column-major 4x4 helpers in glTF space.
    private static double[] Identity() => new double[] { 1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1 };
    private static double[] Mul(double[] a, double[] b)
    {
        var r = new double[16];
        for (int c = 0; c < 4; c++) for (int row = 0; row < 4; row++)
        { double s = 0; for (int k = 0; k < 4; k++) s += a[k * 4 + row] * b[c * 4 + k]; r[c * 4 + row] = s; }
        return r;
    }
    private static double[] Local(object node)
    {
        var m = J.Floats(node, "matrix");
        if (m != null) return m.Select(x => (double)x).ToArray();
        var t = J.Floats(node, "translation") ?? new float[3];
        var q = J.Floats(node, "rotation") ?? new float[] { 0, 0, 0, 1 };
        var s = J.Floats(node, "scale") ?? new float[] { 1, 1, 1 };
        double x = q[0], y = q[1], z = q[2], w = q[3];
        var r = new double[]
        {
            1 - 2*(y*y+z*z), 2*(x*y+z*w), 2*(x*z-y*w), 0,
            2*(x*y-z*w), 1 - 2*(x*x+z*z), 2*(y*z+x*w), 0,
            2*(x*z+y*w), 2*(y*z-x*w), 1 - 2*(x*x+y*y), 0,
            t[0], t[1], t[2], 1,
        };
        for (int c = 0; c < 3; c++) for (int row = 0; row < 3; row++) r[c * 4 + row] *= s[c];
        return r;
    }

    private static void TestFile(string path)
    {
        Console.WriteLine("== " + System.IO.Path.GetFileName(path));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var doc = GltfDocument.Load(path);
        Console.WriteLine($"  parsed in {sw.ElapsedMilliseconds} ms: {doc.DescribeMeta()}, nodes {doc.Nodes.Count}, meshes {doc.Meshes.Count}, materials {doc.Materials.Count}, images {doc.Images.Count}");
        Check(doc.VrmMajorVersion >= 0, "has VRM extension");

        // Humanoid
        var bones = doc.GetHumanBones();
        string[] required = { "hips", "spine", "head", "leftUpperArm", "leftLowerArm", "leftHand", "rightUpperArm", "rightLowerArm", "rightHand",
                              "leftUpperLeg", "leftLowerLeg", "leftFoot", "rightUpperLeg", "rightLowerLeg", "rightFoot" };
        foreach (var r in required) Check(bones.ContainsKey(r), "humanoid bone " + r);
        Console.WriteLine($"  humanoid bones: {bones.Count}");

        // World matrices in glTF space
        var parents = doc.ComputeParents();
        var world = new double[doc.Nodes.Count][];
        double[] W(int i) => world[i] ??= parents[i] < 0 ? Local(doc.Nodes[i]) : Mul(W(parents[i]), Local(doc.Nodes[i]));
        double[] P(string bone) { var m = W(bones[bone]); return new[] { m[12], m[13], m[14] }; }

        // Orientation: VRM 0.x faces -Z in glTF (converted by negating Z), VRM 1.0 faces +Z (negate X).
        var lf = P("leftFoot"); var lh = P("leftHand"); var rh = P("rightHand"); var head = P("head"); var hips = P("hips");
        bool vrm0 = doc.VrmMajorVersion == 0;
        // After conversion to Unity: facing +Z means the character's left hand is at -X.
        double leftX = vrm0 ? lh[0] : -lh[0];
        double rightX = vrm0 ? rh[0] : -rh[0];
        Check(leftX < 0 && rightX > 0, $"left hand on Unity -X after conversion (left {leftX:0.00}, right {rightX:0.00})");
        Check(head[1] > hips[1] && hips[1] > lf[1], "head above hips above feet");
        if (bones.ContainsKey("leftToes"))
        {
            var toe = P("leftToes");
            double toeForward = vrm0 ? -(toe[2] - lf[2]) : (toe[2] - lf[2]);
            Check(toeForward > 0, $"toes point to Unity +Z after conversion ({toeForward:0.000})");
        }
        // T-pose check: forearm roughly horizontal.
        var la = P("leftUpperArm"); var ll = P("leftLowerArm");
        double drop = Math.Abs(ll[1] - la[1]) / Math.Sqrt(Math.Pow(ll[0] - la[0], 2) + Math.Pow(ll[1] - la[1], 2) + Math.Pow(ll[2] - la[2], 2));
        Check(drop < 0.2, $"arms in T-pose (vertical ratio {drop:0.00})");
        Console.WriteLine($"  height (head bone) {head[1]:0.000}");

        // Meshes / accessors / skins
        int tris = 0, verts = 0, targets = 0;
        var seen = new HashSet<int>();
        for (int n = 0; n < doc.Nodes.Count; n++)
        {
            int mi = J.Int(doc.Nodes[n], "mesh", -1);
            if (mi < 0) continue;
            int si = J.Int(doc.Nodes[n], "skin", -1);
            int jointCount = 0;
            if (si >= 0)
            {
                var skin = doc.Skins[si];
                var joints = J.Arr(skin, "joints");
                jointCount = joints.Count;
                int ibm = J.Int(skin, "inverseBindMatrices", -1);
                if (ibm >= 0)
                {
                    var f = doc.ReadFloats(ibm, out int comps);
                    Check(comps == 16 && f.Length == jointCount * 16, "IBM accessor size");
                    // IBM * jointWorld should be identity in the rest pose.
                    // Fingers may be posed differently from the bind pose (allowed: skinning uses the
                    // bind matrices), but the torso joints must match.
                    var core = new HashSet<int>(new[] { "hips", "spine", "chest", "neck", "head" }.Where(bones.ContainsKey).Select(b => bones[b]));
                    double maxErr = 0;
                    for (int j = 0; j < jointCount; j++)
                    {
                        int node = (int)(double)joints[j];
                        if (!core.Contains(node)) continue;
                        var m = Mul(W(node), f.Skip(j * 16).Take(16).Select(x => (double)x).ToArray());
                        var id = Identity();
                        for (int k = 0; k < 16; k++) maxErr = Math.Max(maxErr, Math.Abs(m[k] - id[k]));
                    }
                    Check(maxErr < 1e-3, $"bind matrices of torso joints match rest pose (max error {maxErr:g3})");
                }
            }
            if (!seen.Add(mi)) continue;
            foreach (var prim in J.Objects(J.Arr(doc.Meshes[mi], "primitives")))
            {
                var attrs = J.Obj(prim, "attributes");
                var pos = doc.ReadFloats(J.Int(attrs, "POSITION"), out int pc);
                Check(pc == 3, "POSITION is VEC3");
                int vc = pos.Length / 3;
                verts += vc;
                Check(pos.All(x => !float.IsNaN(x)), "positions are finite");
                if (J.Int(attrs, "TEXCOORD_0", -1) >= 0) Check(doc.ReadFloats(J.Int(attrs, "TEXCOORD_0"), out _).Length == vc * 2, "uv count");
                if (J.Int(attrs, "JOINTS_0", -1) >= 0)
                {
                    var jo = doc.ReadInts(J.Int(attrs, "JOINTS_0"));
                    var we = doc.ReadFloats(J.Int(attrs, "WEIGHTS_0"), out _);
                    Check(jo.Length == vc * 4 && we.Length == vc * 4, "joints/weights count");
                    Check(jo.All(j => j >= 0 && j < jointCount), "joint indices within skin");
                    int bad = 0;
                    for (int v = 0; v < vc; v++) { float s = we[v*4]+we[v*4+1]+we[v*4+2]+we[v*4+3]; if (Math.Abs(s - 1) > 0.02f) bad++; }
                    Check(bad == 0, $"weights sum to 1 ({bad} bad)");
                }
                if (J.Int(prim, "indices", -1) >= 0)
                {
                    var idx = doc.ReadInts(J.Int(prim, "indices"));
                    Check(idx.Length % 3 == 0 && idx.All(i => i >= 0 && i < vc), "indices valid");
                    tris += idx.Length / 3;
                }
                foreach (var t in J.Objects(J.Arr(prim, "targets")))
                {
                    targets++;
                    var d = doc.ReadFloats(J.Int(t, "POSITION"), out _);
                    Check(d.Length == vc * 3, "morph target size");
                }
            }
        }
        Console.WriteLine($"  vertices {verts}, triangles {tris}, morph targets {targets}");

        // Images
        int png = 0, jpg = 0, other = 0;
        for (int i = 0; i < doc.Images.Count; i++)
        {
            var b = doc.GetImageBytes(i);
            if (b == null) { other++; continue; }
            if (b.Length > 4 && b[0] == 0x89 && b[1] == 0x50) png++;
            else if (b.Length > 2 && b[0] == 0xFF && b[1] == 0xD8) jpg++;
            else other++;
        }
        Console.WriteLine($"  images: {png} png, {jpg} jpeg, {other} other");
        Check(other == 0, "all images are PNG/JPEG (Unity's LoadImage formats)");

        // VRM extras used by the mod
        if (vrm0)
        {
            var vrm = J.Obj(doc.Extensions, "VRM");
            var props = J.Arr(vrm, "materialProperties");
            Console.WriteLine($"  VRM0 material properties: {props?.Count ?? 0}, spring groups: {J.Arr(J.Obj(vrm, "secondaryAnimation"), "boneGroups")?.Count ?? 0}");
            bool blink = J.Objects(J.Arr(J.Obj(vrm, "blendShapeMaster"), "blendShapeGroups")).Any(g => string.Equals(J.Str(g, "presetName"), "blink", StringComparison.OrdinalIgnoreCase));
            Check(blink, "has blink expression");
        }
        else
        {
            var sb = J.Obj(doc.Extensions, "VRMC_springBone");
            Console.WriteLine($"  VRM1 springs: {J.Arr(sb, "springs")?.Count ?? 0}, colliders: {J.Arr(sb, "colliders")?.Count ?? 0}");
            var blink = J.Obj(J.Obj(J.Obj(J.Obj(doc.Extensions, "VRMC_vrm"), "expressions"), "preset"), "blink");
            Check(blink != null, "has blink expression");
        }
    }
}
