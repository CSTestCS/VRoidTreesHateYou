using System.Collections.Generic;
using UnityEngine;
using VRoidTreesHateYou.Gltf;

namespace VRoidTreesHateYou.Vrm
{
    /// <summary>Spring bone settings read from VRM (hair, skirt and accessory physics).</summary>
    public sealed class SpringBoneDefinition
    {
        /// <summary>VRM 0.x: every node in each root's subtree swings. VRM 1.0: an explicit joint chain.</summary>
        public bool SubtreeRoots;
        public readonly List<int> Nodes = new List<int>();
        /// <summary>Per-joint settings (VRM 1.0 lets each joint differ; VRM 0.x uses one for the group).</summary>
        public readonly List<JointSettings> Settings = new List<JointSettings>();
        public readonly List<int> Colliders = new List<int>();

        public struct JointSettings
        {
            public float Stiffness, GravityPower, Drag, HitRadius;
            public Vector3 GravityDir;
        }

        public static void Read(GltfDocument doc, AxisConverter axis, VrmModel model)
        {
            if (doc.VrmMajorVersion == 0) ReadVrm0(doc, model);
            else if (doc.VrmMajorVersion == 1) ReadVrm1(doc, axis, model);
        }

        private static void ReadVrm0(GltfDocument doc, VrmModel model)
        {
            var sec = J.Obj(J.Obj(doc.Extensions, "VRM"), "secondaryAnimation");
            if (sec == null) return;
            // Collider groups: VRM 0.x offsets are already in Unity's (left-handed) local space.
            var groupToColliders = new List<List<int>>();
            foreach (var g in J.Objects(J.Arr(sec, "colliderGroups")))
            {
                var list = new List<int>();
                int node = J.Int(g, "node", -1);
                foreach (var c in J.Objects(J.Arr(g, "colliders")))
                {
                    var off = J.Xyz(c, "offset") ?? new float[3];
                    list.Add(model.SpringColliders.Count);
                    model.SpringColliders.Add(new SpringColliderDefinition
                    {
                        Node = node,
                        Offset = new Vector3(off[0], off[1], off[2]),
                        Radius = J.F(c, "radius", 0.05f),
                    });
                }
                groupToColliders.Add(list);
            }

            foreach (var bg in J.Objects(J.Arr(sec, "boneGroups")))
            {
                var def = new SpringBoneDefinition { SubtreeRoots = true };
                var gd = J.Xyz(bg, "gravityDir") ?? new[] { 0f, -1f, 0f };
                var s = new JointSettings
                {
                    Stiffness = J.F(bg, "stiffiness", J.F(bg, "stiffness", 1f)), // the VRM 0.x schema spells it "stiffiness"
                    GravityPower = J.F(bg, "gravityPower", 0f),
                    GravityDir = new Vector3(gd[0], gd[1], gd[2]),
                    Drag = J.F(bg, "dragForce", 0.4f),
                    HitRadius = J.F(bg, "hitRadius", 0.02f),
                };
                foreach (var b in J.Arr(bg, "bones") ?? new List<object>())
                    if (b is double d) { def.Nodes.Add((int)d); def.Settings.Add(s); }
                foreach (var cg in J.Arr(bg, "colliderGroups") ?? new List<object>())
                    if (cg is double d && (int)d < groupToColliders.Count) def.Colliders.AddRange(groupToColliders[(int)d]);
                if (def.Nodes.Count > 0) model.SpringBones.Add(def);
            }
        }

        private static void ReadVrm1(GltfDocument doc, AxisConverter axis, VrmModel model)
        {
            var sb = J.Obj(doc.Extensions, "VRMC_springBone");
            if (sb == null) return;
            foreach (var c in J.Objects(J.Arr(sb, "colliders")))
            {
                var shape = J.Obj(c, "shape");
                var sphere = J.Obj(shape, "sphere");
                var capsule = J.Obj(shape, "capsule");
                var src = sphere ?? capsule;
                var off = J.Floats(src, "offset") ?? new float[3];
                var def = new SpringColliderDefinition
                {
                    Node = J.Int(c, "node", -1),
                    Offset = axis.Position(off),
                    Radius = J.F(src, "radius", 0f),
                };
                if (capsule != null)
                {
                    def.IsCapsule = true;
                    var tail = J.Floats(capsule, "tail") ?? new float[3];
                    def.Tail = axis.Position(tail);
                }
                model.SpringColliders.Add(def);
            }
            var groups = new List<List<int>>();
            foreach (var g in J.Objects(J.Arr(sb, "colliderGroups")))
            {
                var list = new List<int>();
                foreach (var ci in J.Arr(g, "colliders") ?? new List<object>())
                    if (ci is double d) list.Add((int)d);
                groups.Add(list);
            }
            foreach (var spring in J.Objects(J.Arr(sb, "springs")))
            {
                var def = new SpringBoneDefinition { SubtreeRoots = false };
                foreach (var j in J.Objects(J.Arr(spring, "joints")))
                {
                    var gd = J.Floats(j, "gravityDir") ?? new[] { 0f, -1f, 0f };
                    def.Nodes.Add(J.Int(j, "node", -1));
                    def.Settings.Add(new JointSettings
                    {
                        Stiffness = J.F(j, "stiffness", 1f),
                        GravityPower = J.F(j, "gravityPower", 0f),
                        GravityDir = axis.Position(gd),
                        Drag = J.F(j, "dragForce", 0.5f),
                        HitRadius = J.F(j, "hitRadius", 0f),
                    });
                }
                foreach (var cg in J.Arr(spring, "colliderGroups") ?? new List<object>())
                    if (cg is double d && (int)d < groups.Count) def.Colliders.AddRange(groups[(int)d]);
                if (def.Nodes.Count > 0) model.SpringBones.Add(def);
            }
        }
    }

    public sealed class SpringColliderDefinition
    {
        public int Node;
        public Vector3 Offset;
        public float Radius;
        public bool IsCapsule;
        public Vector3 Tail;
    }

    /// <summary>
    /// A lightweight spring bone simulation (verlet integration with length constraint and
    /// sphere/capsule colliders), following the VRM spring bone model.
    /// </summary>
    public sealed class SpringBoneSystem
    {
        private sealed class Joint
        {
            public Transform T;
            public Vector3 LocalTail;      // tail position in the joint's local space at rest
            public Quaternion RestLocalRot;
            public Vector3 CurrentTail, PrevTail;
            public SpringBoneDefinition.JointSettings S;
            public Collider[] Colliders;
        }

        private sealed class Collider
        {
            public Transform T;
            public Vector3 Offset, Tail;
            public float Radius;
            public bool IsCapsule;
        }

        private readonly List<Joint> _joints = new List<Joint>();
        private Vector3 _lastRootPos;
        private bool _initialized;
        private readonly Transform _root;

        public int JointCount => _joints.Count;

        public SpringBoneSystem(VrmModel model, Transform root, Transform[] nodes)
        {
            _root = root;
            var colliders = new List<Collider>();
            foreach (var c in model.SpringColliders)
                colliders.Add(c.Node >= 0 && c.Node < nodes.Length
                    ? new Collider { T = nodes[c.Node], Offset = c.Offset, Tail = c.Tail, Radius = c.Radius, IsCapsule = c.IsCapsule }
                    : null);

            var seen = new HashSet<Transform>();
            foreach (var def in model.SpringBones)
            {
                var cols = new List<Collider>();
                foreach (var ci in def.Colliders)
                    if (ci >= 0 && ci < colliders.Count && colliders[ci] != null) cols.Add(colliders[ci]);
                var colArray = cols.ToArray();

                if (def.SubtreeRoots)
                {
                    for (int i = 0; i < def.Nodes.Count; i++)
                    {
                        int n = def.Nodes[i];
                        if (n < 0 || n >= nodes.Length) continue;
                        AddSubtree(nodes[n], def.Settings[i], colArray, seen);
                    }
                }
                else
                {
                    for (int i = 0; i < def.Nodes.Count; i++)
                    {
                        int n = def.Nodes[i];
                        if (n < 0 || n >= nodes.Length) continue;
                        bool last = i == def.Nodes.Count - 1;
                        if (last && def.Nodes.Count > 1) break; // the last joint is the chain's tail
                        var t = nodes[n];
                        Vector3 tailLocal;
                        if (!last && def.Nodes[i + 1] >= 0 && def.Nodes[i + 1] < nodes.Length)
                            tailLocal = t.InverseTransformPoint(nodes[def.Nodes[i + 1]].position);
                        else tailLocal = VirtualTail(t);
                        AddJoint(t, tailLocal, def.Settings[i], colArray, seen);
                    }
                }
            }
        }

        private void AddSubtree(Transform t, SpringBoneDefinition.JointSettings s, Collider[] cols, HashSet<Transform> seen)
        {
            Vector3 tail = t.childCount > 0 ? t.GetChild(0).localPosition : VirtualTail(t);
            // GetChild(0).localPosition is in the parent's (t's) local space already.
            AddJoint(t, tail, s, cols, seen);
            for (int i = 0; i < t.childCount; i++) AddSubtree(t.GetChild(i), s, cols, seen);
        }

        private static Vector3 VirtualTail(Transform t)
        {
            // Leaf bones get a 7cm tail continuing the parent -> bone direction (UniVRM behaviour).
            if (t.parent == null) return Vector3.down * 0.07f;
            Vector3 dirWorld = t.position - t.parent.position;
            if (dirWorld.sqrMagnitude < 1e-10f) return Vector3.down * 0.07f;
            return t.InverseTransformPoint(t.position + dirWorld.normalized * 0.07f * t.lossyScale.x);
        }

        private void AddJoint(Transform t, Vector3 tailLocal, SpringBoneDefinition.JointSettings s, Collider[] cols, HashSet<Transform> seen)
        {
            if (!seen.Add(t) || tailLocal.sqrMagnitude < 1e-12f) return;
            _joints.Add(new Joint { T = t, LocalTail = tailLocal, RestLocalRot = t.localRotation, S = s, Colliders = cols });
        }

        public void Reset()
        {
            foreach (var j in _joints)
            {
                j.T.localRotation = j.RestLocalRot;
                j.CurrentTail = j.PrevTail = j.T.TransformPoint(j.LocalTail);
            }
            _lastRootPos = _root.position;
            _initialized = true;
        }

        public void Update(float dt, float scale)
        {
            if (_joints.Count == 0) return;
            if (!_initialized || (_root.position - _lastRootPos).sqrMagnitude > 4f * scale * scale || dt <= 0f)
            {
                Reset();
                return;
            }
            _lastRootPos = _root.position;
            dt = Mathf.Min(dt, 1f / 20f);

            foreach (var j in _joints)
            {
                var t = j.T;
                Quaternion parentRot = t.parent != null ? t.parent.rotation : Quaternion.identity;
                Quaternion restRot = parentRot * j.RestLocalRot;
                Vector3 pos = t.position;
                // Measure the tail with the rest rotation so the length is independent of animation.
                Vector3 restAxisWorld = restRot * Vector3.Scale(j.LocalTail, t.lossyScale);
                float length = restAxisWorld.magnitude;
                if (length < 1e-6f) continue;
                Vector3 axisDir = restAxisWorld / length;

                Vector3 next = j.CurrentTail
                               + (j.CurrentTail - j.PrevTail) * (1f - j.S.Drag)
                               + axisDir * (j.S.Stiffness * dt * scale)
                               + j.S.GravityDir * (j.S.GravityPower * dt * scale);
                next = pos + (next - pos).normalized * length;

                float hit = j.S.HitRadius * scale;
                foreach (var c in j.Colliders)
                {
                    if (c.T == null) continue;
                    Vector3 center = c.T.TransformPoint(c.Offset);
                    float r = c.Radius * scale + hit;
                    if (c.IsCapsule)
                    {
                        Vector3 tailW = c.T.TransformPoint(c.Tail);
                        Vector3 seg = tailW - center;
                        float tt = seg.sqrMagnitude > 1e-10f ? Mathf.Clamp01(Vector3.Dot(next - center, seg) / seg.sqrMagnitude) : 0f;
                        center += seg * tt;
                    }
                    Vector3 d = next - center;
                    if (d.sqrMagnitude < r * r && d.sqrMagnitude > 1e-12f)
                    {
                        next = center + d.normalized * r;
                        next = pos + (next - pos).normalized * length;
                    }
                }

                j.PrevTail = j.CurrentTail;
                j.CurrentTail = next;
                t.rotation = Quaternion.FromToRotation(axisDir, next - pos) * restRot;
            }
        }
    }
}
