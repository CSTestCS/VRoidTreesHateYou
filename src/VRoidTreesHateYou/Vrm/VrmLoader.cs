using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using VRoidTreesHateYou.Gltf;

namespace VRoidTreesHateYou.Vrm
{
    /// <summary>
    /// Builds a Unity GameObject hierarchy from a .vrm file at runtime: nodes, skinned meshes,
    /// blend shapes and materials, plus the humanoid bone map, spring bone and blink data.
    /// </summary>
    public static class VrmLoader
    {
        public static VrmModel Load(string path, Shader shader, Material templateMaterial, float smoothness)
        {
            var doc = GltfDocument.Load(path);
            int vrmVersion = doc.VrmMajorVersion;
            if (vrmVersion < 0)
                Plugin.Log.LogWarning(Path.GetFileName(path) + " has no VRM extension. Loading it as plain glTF; humanoid bones must then be guessed from names.");

            var axis = new AxisConverter(vrmVersion == 0);
            var model = new VrmModel
            {
                SourcePath = path,
                VrmVersion = vrmVersion,
                Description = doc.DescribeMeta(),
            };

            var materials = new MaterialFactory(doc, shader, templateMaterial, smoothness);

            // ---- nodes
            var root = new GameObject(Path.GetFileNameWithoutExtension(path));
            root.SetActive(false);
            model.Root = root;
            try
            {
                Build(doc, axis, materials, model);
            }
            catch
            {
                model.OwnedAssets.AddRange(materials.CreatedAssets);
                model.Destroy();
                throw;
            }
            return model;
        }

        private static void Build(GltfDocument doc, AxisConverter axis, MaterialFactory materials, VrmModel model)
        {
            int vrmVersion = doc.VrmMajorVersion;
            var root = model.Root;
            var nodes = doc.Nodes;
            var transforms = new Transform[nodes.Count];
            var usedNames = new HashSet<string>(StringComparer.Ordinal) { root.name };
            for (int i = 0; i < nodes.Count; i++)
            {
                string name = J.Str(nodes[i], "name", "node" + i);
                // Mecanim needs unique transform names.
                string unique = name;
                for (int n = 1; usedNames.Contains(unique); n++) unique = name + "_" + n;
                usedNames.Add(unique);
                transforms[i] = new GameObject(unique).transform;
            }
            var parents = doc.ComputeParents();
            for (int i = 0; i < nodes.Count; i++)
            {
                var t = transforms[i];
                t.SetParent(parents[i] >= 0 ? transforms[parents[i]] : root.transform, false);
                ApplyNodeTransform(nodes[i], t, axis);
            }
            model.Nodes = transforms;

            // ---- meshes
            var meshCache = new Dictionary<int, Mesh>();
            for (int i = 0; i < nodes.Count; i++)
            {
                int meshIndex = J.Int(nodes[i], "mesh", -1);
                if (meshIndex < 0) continue;
                try
                {
                    BuildRenderer(doc, axis, materials, meshCache, model, transforms, i, meshIndex);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"Skipping mesh {meshIndex} on node '{transforms[i].name}': {e.Message}");
                }
            }
            foreach (var m in meshCache.Values) materials.CreatedAssets.Add(m);
            model.OwnedAssets.AddRange(materials.CreatedAssets);
            materials.CreatedAssets.Clear();

            // ---- humanoid map
            foreach (var kv in doc.GetHumanBones())
            {
                if (kv.Value < 0 || kv.Value >= transforms.Length) continue;
                if (VrmHumanoid.TryMap(kv.Key, vrmVersion == 1, out var bone))
                    model.HumanBones[bone] = transforms[kv.Value];
            }

            // ---- secondary motion & expressions
            try { SpringBoneDefinition.Read(doc, axis, model); }
            catch (Exception e) { Plugin.Log.LogWarning("Could not read spring bones (hair/clothes physics disabled): " + e.Message); }
            try { ReadBlink(doc, model); }
            catch (Exception e) { Plugin.Log.LogWarning("Could not read blink expression: " + e.Message); }

            model.RestBounds = ComputeBounds(model);
        }

        private static void ApplyNodeTransform(object node, Transform t, AxisConverter axis)
        {
            var matrix = J.Floats(node, "matrix");
            if (matrix != null && matrix.Length == 16)
            {
                var m = axis.Matrix(matrix);
                t.localPosition = m.GetColumn(3);
                Vector3 fwd = m.GetColumn(2), up = m.GetColumn(1);
                t.localRotation = fwd.sqrMagnitude > 0 && up.sqrMagnitude > 0 ? Quaternion.LookRotation(fwd, up) : Quaternion.identity;
                t.localScale = new Vector3(((Vector3)m.GetColumn(0)).magnitude, up.magnitude, fwd.magnitude);
                return;
            }
            var tr = J.Floats(node, "translation");
            if (tr != null && tr.Length == 3) t.localPosition = axis.Position(tr);
            var r = J.Floats(node, "rotation");
            if (r != null && r.Length == 4)
            {
                var q = axis.Rotation(r[0], r[1], r[2], r[3]);
                float len = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                t.localRotation = len > 1e-6f ? new Quaternion(q.x / len, q.y / len, q.z / len, q.w / len) : Quaternion.identity;
            }
            var s = J.Floats(node, "scale");
            if (s != null && s.Length == 3) t.localScale = new Vector3(s[0], s[1], s[2]);
        }

        private sealed class VertexGroup
        {
            public int Offset;
            public int Count;
        }

        private static void BuildRenderer(GltfDocument doc, AxisConverter axis, MaterialFactory materials,
            Dictionary<int, Mesh> meshCache, VrmModel model, Transform[] transforms, int nodeIndex, int meshIndex)
        {
            var node = doc.Nodes[nodeIndex];
            int skinIndex = J.Int(node, "skin", -1);
            var gltfMesh = doc.Meshes[meshIndex];
            var primitives = J.Arr(gltfMesh, "primitives");
            if (primitives == null || primitives.Count == 0) return;

            Transform[] bones = null;
            Matrix4x4[] bindposes = null;
            if (skinIndex >= 0)
            {
                var skin = doc.Skins[skinIndex];
                var joints = J.Arr(skin, "joints");
                bones = new Transform[joints.Count];
                for (int j = 0; j < joints.Count; j++) bones[j] = transforms[(int)(double)joints[j]];
                int ibm = J.Int(skin, "inverseBindMatrices", -1);
                bindposes = new Matrix4x4[bones.Length];
                if (ibm >= 0)
                {
                    var f = doc.ReadFloats(ibm, out _);
                    for (int j = 0; j < bones.Length; j++) bindposes[j] = axis.Matrix(f, j * 16);
                }
                else
                {
                    var rootToWorld = model.Root.transform.localToWorldMatrix;
                    for (int j = 0; j < bones.Length; j++) bindposes[j] = bones[j].worldToLocalMatrix * rootToWorld;
                }
            }

            var mats = new List<Material>();
            foreach (var p in J.Objects(primitives)) mats.Add(materials.Get(J.Int(p, "material", -1)));

            if (!meshCache.TryGetValue(meshIndex, out var mesh))
            {
                mesh = BuildMesh(doc, axis, gltfMesh, primitives, bindposes);
                meshCache[meshIndex] = mesh;
            }
            if (mesh == null) return;

            var go = transforms[nodeIndex].gameObject;
            bool skinned = bones != null || mesh.blendShapeCount > 0;
            Renderer renderer;
            if (skinned)
            {
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                if (bones != null)
                {
                    // glTF skinned vertices are in model space; keep the renderer at the model root
                    // pose so the bind poses (also model space) line up.
                    smr.bones = bones;
                    smr.rootBone = model.Root.transform;
                }
                smr.updateWhenOffscreen = true;
                smr.quality = SkinQuality.Bone4;
                renderer = smr;
                model.SkinnedRenderers.Add(smr);
            }
            else
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = go.AddComponent<MeshRenderer>();
            }
            renderer.sharedMaterials = mats.ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            model.Renderers.Add(renderer);
            model.MeshNodes[nodeIndex] = renderer;
        }

        private static Mesh BuildMesh(GltfDocument doc, AxisConverter axis, object gltfMesh, List<object> primitives, Matrix4x4[] bindposes)
        {
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var weights = new List<BoneWeight>();
            bool hasNormals = true, hasUvs = false, hasSkin = bindposes != null;

            var groups = new Dictionary<string, VertexGroup>();
            var groupFirstPrimitive = new Dictionary<string, Dictionary<string, object>>();
            var submeshes = new List<int[]>();
            int targetCount = 0;

            foreach (var prim in J.Objects(primitives))
            {
                int mode = J.Int(prim, "mode", 4);
                var attrs = J.Obj(prim, "attributes");
                int posAcc = J.Int(attrs, "POSITION", -1);
                if (posAcc < 0 || mode != 4)
                {
                    submeshes.Add(new int[0]);
                    continue;
                }
                var targets = J.Arr(prim, "targets");
                targetCount = Math.Max(targetCount, targets?.Count ?? 0);

                string key = string.Join(",", J.Int(attrs, "POSITION"), J.Int(attrs, "NORMAL"), J.Int(attrs, "TEXCOORD_0"),
                    J.Int(attrs, "JOINTS_0"), J.Int(attrs, "WEIGHTS_0"));
                if (!groups.TryGetValue(key, out var group))
                {
                    group = new VertexGroup { Offset = positions.Count };
                    var p = doc.ReadFloats(posAcc, out _);
                    group.Count = p.Length / 3;
                    for (int i = 0; i < group.Count; i++) positions.Add(axis.Position(p, i * 3));

                    int nAcc = J.Int(attrs, "NORMAL", -1);
                    if (nAcc >= 0)
                    {
                        var n = doc.ReadFloats(nAcc, out _);
                        for (int i = 0; i < group.Count; i++) normals.Add(axis.Position(n, i * 3));
                    }
                    else
                    {
                        hasNormals = false;
                        for (int i = 0; i < group.Count; i++) normals.Add(Vector3.up);
                    }

                    int uvAcc = J.Int(attrs, "TEXCOORD_0", -1);
                    if (uvAcc >= 0)
                    {
                        hasUvs = true;
                        var uv = doc.ReadFloats(uvAcc, out _);
                        for (int i = 0; i < group.Count; i++) uvs.Add(new Vector2(uv[i * 2], 1f - uv[i * 2 + 1]));
                    }
                    else for (int i = 0; i < group.Count; i++) uvs.Add(Vector2.zero);

                    int jAcc = J.Int(attrs, "JOINTS_0", -1), wAcc = J.Int(attrs, "WEIGHTS_0", -1);
                    if (hasSkin && jAcc >= 0 && wAcc >= 0)
                    {
                        var jo = doc.ReadInts(jAcc);
                        var we = doc.ReadFloats(wAcc, out _);
                        int maxBone = bindposes.Length - 1;
                        for (int i = 0; i < group.Count; i++)
                        {
                            float w0 = we[i * 4], w1 = we[i * 4 + 1], w2 = we[i * 4 + 2], w3 = we[i * 4 + 3];
                            float sum = w0 + w1 + w2 + w3;
                            if (sum <= 1e-6f) { w0 = 1; sum = 1; }
                            weights.Add(new BoneWeight
                            {
                                boneIndex0 = Mathf.Clamp(jo[i * 4], 0, maxBone), weight0 = w0 / sum,
                                boneIndex1 = Mathf.Clamp(jo[i * 4 + 1], 0, maxBone), weight1 = w1 / sum,
                                boneIndex2 = Mathf.Clamp(jo[i * 4 + 2], 0, maxBone), weight2 = w2 / sum,
                                boneIndex3 = Mathf.Clamp(jo[i * 4 + 3], 0, maxBone), weight3 = w3 / sum,
                            });
                        }
                    }
                    else for (int i = 0; i < group.Count; i++) weights.Add(new BoneWeight { boneIndex0 = 0, weight0 = 1 });

                    groups[key] = group;
                    groupFirstPrimitive[key] = prim;
                }

                int[] indices;
                int idxAcc = J.Int(prim, "indices", -1);
                if (idxAcc >= 0) indices = doc.ReadInts(idxAcc);
                else
                {
                    indices = new int[group.Count];
                    for (int i = 0; i < indices.Length; i++) indices[i] = i;
                }
                var tri = new int[indices.Length - indices.Length % 3];
                for (int i = 0; i < tri.Length; i += 3)
                {
                    // Mirroring an axis flips the handedness, so reverse the winding order.
                    tri[i] = indices[i] + group.Offset;
                    tri[i + 1] = indices[i + 2] + group.Offset;
                    tri[i + 2] = indices[i + 1] + group.Offset;
                }
                submeshes.Add(tri);
            }

            if (positions.Count == 0) return null;

            var mesh = new Mesh { name = J.Str(gltfMesh, "name", "VRM Mesh") };
            if (positions.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            if (hasUvs) mesh.SetUVs(0, uvs);
            if (hasSkin)
            {
                mesh.boneWeights = weights.ToArray();
                mesh.bindposes = bindposes;
            }
            mesh.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i, false);
            if (!hasNormals) mesh.RecalculateNormals();

            if (targetCount > 0) AddBlendShapes(doc, axis, gltfMesh, mesh, positions.Count, targetCount, groups, groupFirstPrimitive);

            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddBlendShapes(GltfDocument doc, AxisConverter axis, object gltfMesh, Mesh mesh, int vertexCount,
            int targetCount, Dictionary<string, VertexGroup> groups, Dictionary<string, Dictionary<string, object>> firstPrimitive)
        {
            // Names: mesh.extras.targetNames (glTF convention) or primitive extras (UniVRM 0.x).
            var names = J.Arr(J.Obj(gltfMesh, "extras"), "targetNames");
            if (names == null)
                foreach (var p in firstPrimitive.Values)
                {
                    names = J.Arr(J.Obj(p, "extras"), "targetNames");
                    if (names != null) break;
                }

            var used = new HashSet<string>();
            for (int t = 0; t < targetCount; t++)
            {
                var dv = new Vector3[vertexCount];
                var dn = new Vector3[vertexCount];
                foreach (var kv in groups)
                {
                    var targets = J.Arr(firstPrimitive[kv.Key], "targets");
                    if (targets == null || t >= targets.Count) continue;
                    var target = targets[t];
                    var g = kv.Value;
                    int pAcc = J.Int(target, "POSITION", -1);
                    if (pAcc >= 0)
                    {
                        var p = doc.ReadFloats(pAcc, out _);
                        for (int i = 0; i < g.Count && i * 3 + 2 < p.Length; i++) dv[g.Offset + i] = axis.Position(p, i * 3);
                    }
                    int nAcc = J.Int(target, "NORMAL", -1);
                    if (nAcc >= 0)
                    {
                        var n = doc.ReadFloats(nAcc, out _);
                        for (int i = 0; i < g.Count && i * 3 + 2 < n.Length; i++) dn[g.Offset + i] = axis.Position(n, i * 3);
                    }
                }
                string name = names != null && t < names.Count && names[t] is string s ? s : "target" + t;
                string unique = name;
                for (int n = 1; used.Contains(unique); n++) unique = name + "_" + n;
                used.Add(unique);
                mesh.AddBlendShapeFrame(unique, 100f, dv, dn, null);
            }
        }

        private static void ReadBlink(GltfDocument doc, VrmModel model)
        {
            if (doc.VrmMajorVersion == 1)
            {
                var blink = J.Obj(J.Obj(J.Obj(J.Obj(doc.Extensions, "VRMC_vrm"), "expressions"), "preset"), "blink");
                foreach (var b in J.Objects(J.Arr(blink, "morphTargetBinds")))
                {
                    int node = J.Int(b, "node", -1);
                    if (node >= 0) model.Blink.Add(new BlinkBind { Node = node, Index = J.Int(b, "index", 0), Weight = J.F(b, "weight", 1f) * 100f });
                }
            }
            else if (doc.VrmMajorVersion == 0)
            {
                var groups = J.Arr(J.Obj(J.Obj(doc.Extensions, "VRM"), "blendShapeMaster"), "blendShapeGroups");
                foreach (var g in J.Objects(groups))
                {
                    if (!string.Equals(J.Str(g, "presetName"), "blink", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var b in J.Objects(J.Arr(g, "binds")))
                    {
                        int meshIndex = J.Int(b, "mesh", -1);
                        // VRM 0.x binds reference meshes; find the node that uses the mesh.
                        for (int n = 0; n < doc.Nodes.Count; n++)
                            if (J.Int(doc.Nodes[n], "mesh", -1) == meshIndex)
                                model.Blink.Add(new BlinkBind { Node = n, Index = J.Int(b, "index", 0), Weight = J.F(b, "weight", 100f) });
                    }
                    break;
                }
            }
        }

        private static Bounds ComputeBounds(VrmModel model)
        {
            var rootInv = model.Root.transform.worldToLocalMatrix;
            bool any = false;
            var b = new Bounds();
            foreach (var r in model.Renderers)
            {
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                // Skinned glTF vertices are in model space; rigid meshes are in their node's space.
                var m = r is SkinnedMeshRenderer && mesh.bindposes.Length > 0 ? Matrix4x4.identity : rootInv * r.transform.localToWorldMatrix;
                foreach (var c in Corners(mesh.bounds))
                {
                    var p = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            return b;
        }

        public static IEnumerable<Vector3> Corners(Bounds b)
        {
            var mn = b.min; var mx = b.max;
            yield return new Vector3(mn.x, mn.y, mn.z);
            yield return new Vector3(mx.x, mn.y, mn.z);
            yield return new Vector3(mn.x, mx.y, mn.z);
            yield return new Vector3(mx.x, mx.y, mn.z);
            yield return new Vector3(mn.x, mn.y, mx.z);
            yield return new Vector3(mx.x, mn.y, mx.z);
            yield return new Vector3(mn.x, mx.y, mx.z);
            yield return new Vector3(mx.x, mx.y, mx.z);
        }
    }

    public struct BlinkBind
    {
        public int Node;
        public int Index;
        public float Weight; // 0..100
    }

    /// <summary>A loaded VRM: the (inactive) prototype hierarchy plus metadata.</summary>
    public sealed class VrmModel
    {
        public string SourcePath;
        public int VrmVersion;
        public string Description;
        public GameObject Root;
        public Transform[] Nodes;
        public readonly Dictionary<HumanBodyBones, Transform> HumanBones = new Dictionary<HumanBodyBones, Transform>();
        public readonly List<Renderer> Renderers = new List<Renderer>();
        public readonly List<SkinnedMeshRenderer> SkinnedRenderers = new List<SkinnedMeshRenderer>();
        public readonly Dictionary<int, Renderer> MeshNodes = new Dictionary<int, Renderer>();
        public readonly List<SpringBoneDefinition> SpringBones = new List<SpringBoneDefinition>();
        public readonly List<SpringColliderDefinition> SpringColliders = new List<SpringColliderDefinition>();
        public readonly List<BlinkBind> Blink = new List<BlinkBind>();
        public readonly List<UnityEngine.Object> OwnedAssets = new List<UnityEngine.Object>();
        /// <summary>Bounds of the meshes in the rest (T) pose, in root space.</summary>
        public Bounds RestBounds;
        /// <summary>Mecanim humanoid avatar built for this model.</summary>
        public Avatar HumanAvatar;

        public void Destroy()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root);
            if (HumanAvatar != null) UnityEngine.Object.Destroy(HumanAvatar);
            foreach (var a in OwnedAssets) if (a != null) UnityEngine.Object.Destroy(a);
            OwnedAssets.Clear();
        }
    }
}
