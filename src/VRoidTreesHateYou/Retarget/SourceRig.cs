using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRoidTreesHateYou.Vrm;

namespace VRoidTreesHateYou.Retarget
{
    /// <summary>
    /// The game's character as a retargeting source: its humanoid pose reader, the renderers that
    /// make up its body (hidden while the avatar is shown) and its size.
    /// </summary>
    public sealed class SourceRig : IDisposable
    {
        public Transform Root;
        public Animator Animator;
        public Avatar Avatar;
        private bool _ownsAvatar;
        public HumanPoseHandler Handler;
        public Dictionary<HumanBodyBones, Transform> Bones = new Dictionary<HumanBodyBones, Transform>();
        public readonly List<Renderer> BodyRenderers = new List<Renderer>();
        /// <summary>Character bounds in root space (bind pose for skinned parts).</summary>
        public Bounds Bounds;
        public readonly List<string> Notes = new List<string>();

        public static SourceRig Create(Transform root, Animator animator, Settings settings)
        {
            var rig = new SourceRig { Root = root, Animator = animator };
            try
            {
                rig.Init(settings);
                return rig;
            }
            catch
            {
                rig.Dispose();
                throw;
            }
        }

        private void Init(Settings settings)
        {
            CollectBodyRenderers(settings);

            bool useAnimatorAvatar = Animator != null && Animator.avatar != null && Animator.avatar.isValid && Animator.avatar.isHuman
                                     && string.IsNullOrWhiteSpace(settings.BoneMap.Value) && !settings.ForceNameBasedRig.Value;
            if (useAnimatorAvatar)
            {
                Avatar = Animator.avatar;
                foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (b == HumanBodyBones.LastBone) continue;
                    var t = Animator.GetBoneTransform(b);
                    if (t != null) Bones[b] = t;
                }
                // The animator may live on a child of our root; the handler must use the animator's transform.
                Handler = new HumanPoseHandler(Avatar, Animator.transform);
                Notes.Add("Game character uses a Unity Humanoid avatar; using it directly.");
            }
            else
            {
                var restPose = ComputeBindPose();
                var candidates = new HashSet<Transform>();
                foreach (var t in restPose.Keys)
                    for (var p = t; p != null && p != Root; p = p.parent) candidates.Add(p);
                if (candidates.Count == 0)
                    foreach (var t in Root.GetComponentsInChildren<Transform>(true)) candidates.Add(t);

                Bones = BoneMapGuesser.Guess(Root, candidates, Notes);
                BoneMapGuesser.ApplyOverrides(Root, Bones, settings.BoneMap.Value, Notes);
                var missing = BoneMapGuesser.Missing(Bones);
                if (missing.Count > 0)
                    throw new InvalidOperationException("Could not identify these bones of the game character: " + string.Join(", ", missing.Select(m => m.ToString()).ToArray()) +
                                                        ". Press the dump hotkey and set BoneMap in the config.");

                Avatar = HumanoidAvatarBuilder.Build(Root, Bones, restPose, settings.EnforceTPose.Value, Notes);
                _ownsAvatar = true;
                Handler = new HumanPoseHandler(Avatar, Root);
                Notes.Add("Game character rig mapped by bone names.");
            }

            Bounds = ComputeBounds();
        }

        private void CollectBodyRenderers(Settings settings)
        {
            var keep = settings.PropKeywordList;
            foreach (var r in Root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue; // keep particles, trails, lines
                if (IsProp(r.transform, keep)) continue;
                BodyRenderers.Add(r);
            }
        }

        /// <summary>True when the renderer or one of its parents (below the root) is named like an accessory.</summary>
        public bool IsProp(Transform t, string[] keywords)
        {
            for (var p = t; p != null && p != Root; p = p.parent)
            {
                var tokens = BoneMapGuesser.Tokenize(p.name);
                foreach (var k in keywords)
                    if (tokens.Contains(k) || p.name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0 && k.Length >= 4)
                        return true;
            }
            return false;
        }

        /// <summary>Root-space bone matrices at bind time, from the skinned meshes' bind poses.</summary>
        private Dictionary<Transform, Matrix4x4> ComputeBindPose()
        {
            var result = new Dictionary<Transform, Matrix4x4>();
            var rootInv = Root.worldToLocalMatrix;
            foreach (var r in BodyRenderers)
            {
                if (!(r is SkinnedMeshRenderer smr) || smr.sharedMesh == null) continue;
                var bones = smr.bones;
                var bind = smr.sharedMesh.bindposes;
                var smrToRoot = rootInv * smr.transform.localToWorldMatrix;
                for (int i = 0; i < bones.Length && i < bind.Length; i++)
                {
                    if (bones[i] == null || result.ContainsKey(bones[i])) continue;
                    result[bones[i]] = smrToRoot * bind[i].inverse;
                }
            }
            return result;
        }

        private Bounds ComputeBounds()
        {
            var rootInv = Root.worldToLocalMatrix;
            bool any = false;
            var b = new Bounds();
            foreach (var r in BodyRenderers)
            {
                Mesh mesh = r is SkinnedMeshRenderer smr ? smr.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                var m = rootInv * r.transform.localToWorldMatrix;
                foreach (var c in VrmLoader.Corners(mesh.bounds))
                {
                    var p = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            if (!any && Bones.TryGetValue(HumanBodyBones.Head, out var head))
            {
                // No mesh information: estimate from the head bone.
                var hp = rootInv.MultiplyPoint3x4(head.position);
                b = new Bounds(new Vector3(0, hp.y * 0.55f, 0), new Vector3(0.5f, hp.y * 1.1f, 0.3f));
            }
            return b;
        }

        /// <summary>The root that the human pose is relative to.</summary>
        public Transform PoseRoot => _ownsAvatar || Animator == null ? Root : Animator.transform;

        public void Dispose()
        {
            Handler?.Dispose();
            Handler = null;
            if (_ownsAvatar && Avatar != null) UnityEngine.Object.Destroy(Avatar);
            Avatar = null;
        }
    }
}
