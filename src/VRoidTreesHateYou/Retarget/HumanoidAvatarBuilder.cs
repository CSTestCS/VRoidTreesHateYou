using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRoidTreesHateYou.Retarget
{
    /// <summary>
    /// Builds a Mecanim humanoid Avatar at runtime. Mecanim converts a pose into "muscle" values
    /// relative to each skeleton's own proportions and rest pose, which is what lets the VRM keep
    /// its proportions while playing the game character's animation.
    /// </summary>
    public static class HumanoidAvatarBuilder
    {
        /// <param name="root">The root of the rig (its name becomes the avatar's root).</param>
        /// <param name="map">Humanoid bone map.</param>
        /// <param name="restPose">Optional rest pose of some bones, as root-space matrices (e.g. from skin bind poses).</param>
        /// <param name="enforceTPose">Straighten arms sideways and legs downward in the reference pose.</param>
        public static Avatar Build(Transform root, Dictionary<HumanBodyBones, Transform> map,
            Dictionary<Transform, Matrix4x4> restPose, bool enforceTPose, List<string> notes)
        {
            // Work on a transform-only copy so the live character is never disturbed.
            var cloneRoot = new GameObject(root.name);
            cloneRoot.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                var realToClone = new Dictionary<Transform, Transform> { [root] = cloneRoot.transform };
                CopyHierarchy(root, cloneRoot.transform, realToClone);

                if (restPose != null && restPose.Count > 0)
                {
                    // Parents first, so children placed by world matrix are not moved again.
                    foreach (var real in root.GetComponentsInChildren<Transform>(true))
                    {
                        if (!restPose.TryGetValue(real, out var m) || !realToClone.TryGetValue(real, out var c)) continue;
                        Vector3 fwd = m.GetColumn(2), up = m.GetColumn(1);
                        if (fwd.sqrMagnitude < 1e-12f || up.sqrMagnitude < 1e-12f) continue;
                        c.position = m.GetColumn(3);
                        c.rotation = Quaternion.LookRotation(fwd, up);
                    }
                }

                var cloneMap = map.Where(kv => kv.Value != null && realToClone.ContainsKey(kv.Value))
                    .ToDictionary(kv => kv.Key, kv => realToClone[kv.Value]);
                if (enforceTPose) EnforceTPose(cloneMap, notes);

                // Skeleton: every transform with a unique name, plus all ancestors of human bones.
                var nameCounts = new Dictionary<string, int>();
                var all = cloneRoot.GetComponentsInChildren<Transform>(true);
                foreach (var t in all) nameCounts[t.name] = nameCounts.TryGetValue(t.name, out var n) ? n + 1 : 1;
                var needed = new HashSet<Transform>();
                foreach (var t in cloneMap.Values)
                    for (var p = t; p != null; p = p.parent) needed.Add(p);
                foreach (var t in needed)
                    if (nameCounts[t.name] > 1)
                        notes.Add("Warning: bone name '" + t.name + "' is used more than once; retargeting may pick the wrong one.");

                var skeleton = new List<SkeletonBone>();
                foreach (var t in all)
                {
                    if (!needed.Contains(t) && nameCounts[t.name] > 1) continue;
                    skeleton.Add(new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale });
                }

                var human = new List<HumanBone>();
                foreach (var kv in cloneMap)
                    human.Add(new HumanBone
                    {
                        humanName = HumanTrait.BoneName[(int)kv.Key],
                        boneName = kv.Value.name,
                        limit = new HumanLimit { useDefaultValues = true },
                    });

                var desc = new HumanDescription
                {
                    human = human.ToArray(),
                    skeleton = skeleton.ToArray(),
                    upperArmTwist = 0.5f,
                    lowerArmTwist = 0.5f,
                    upperLegTwist = 0.5f,
                    lowerLegTwist = 0.5f,
                    armStretch = 0.05f,
                    legStretch = 0.05f,
                    feetSpacing = 0f,
                    hasTranslationDoF = false,
                };

                var avatar = AvatarBuilder.BuildHumanAvatar(cloneRoot, desc);
                if (avatar == null || !avatar.isValid || !avatar.isHuman)
                {
                    if (avatar != null) UnityEngine.Object.Destroy(avatar);
                    throw new InvalidOperationException("Unity could not build a humanoid avatar from this skeleton (see the warnings above in the Unity log).");
                }
                avatar.name = root.name + " (runtime humanoid)";
                return avatar;
            }
            finally
            {
                UnityEngine.Object.Destroy(cloneRoot);
            }
        }

        private static void CopyHierarchy(Transform real, Transform clone, Dictionary<Transform, Transform> map)
        {
            for (int i = 0; i < real.childCount; i++)
            {
                var rc = real.GetChild(i);
                var cc = new GameObject(rc.name).transform;
                cc.SetParent(clone, false);
                cc.localPosition = rc.localPosition;
                cc.localRotation = rc.localRotation;
                cc.localScale = rc.localScale;
                map[rc] = cc;
                CopyHierarchy(rc, cc, map);
            }
        }

        /// <summary>
        /// Rotates the arms to point straight sideways and the legs straight down, the reference
        /// pose Mecanim expects. Without this an A-posed game rig makes the avatar's arms float.
        /// </summary>
        public static void EnforceTPose(Dictionary<HumanBodyBones, Transform> m, List<string> notes)
        {
            Vector3 right = Vector3.right;
            if (m.TryGetValue(HumanBodyBones.LeftUpperArm, out var lua) && m.TryGetValue(HumanBodyBones.RightUpperArm, out var rua))
                right = rua.position - lua.position;
            else if (m.TryGetValue(HumanBodyBones.LeftUpperLeg, out var lul) && m.TryGetValue(HumanBodyBones.RightUpperLeg, out var rul))
                right = rul.position - lul.position;
            right.y = 0;
            right = right.sqrMagnitude > 1e-8f ? right.normalized : Vector3.right;

            void Aim(HumanBodyBones bone, HumanBodyBones child, Vector3 dir)
            {
                if (!m.TryGetValue(bone, out var b) || !m.TryGetValue(child, out var c)) return;
                Vector3 cur = c.position - b.position;
                if (cur.sqrMagnitude < 1e-10f) return;
                b.rotation = Quaternion.FromToRotation(cur, dir) * b.rotation;
            }

            float before = ArmAngle(m, right);
            Aim(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, -right);
            Aim(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, -right);
            Aim(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, right);
            Aim(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, right);
            Aim(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, Vector3.down);
            Aim(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, Vector3.down);
            Aim(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, Vector3.down);
            Aim(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, Vector3.down);
            if (before > 5f) notes.Add($"Reference pose: arms were {before:0} degrees from a T-pose; straightened.");
        }

        private static float ArmAngle(Dictionary<HumanBodyBones, Transform> m, Vector3 right)
        {
            if (!m.TryGetValue(HumanBodyBones.LeftUpperArm, out var a) || !m.TryGetValue(HumanBodyBones.LeftLowerArm, out var b)) return 0;
            return Vector3.Angle(b.position - a.position, -right);
        }
    }
}
