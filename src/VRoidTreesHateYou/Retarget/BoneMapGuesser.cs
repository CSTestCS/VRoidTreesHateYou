using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace VRoidTreesHateYou.Retarget
{
    /// <summary>
    /// Guesses a humanoid bone map from transform names, for game characters whose Animator is
    /// not set up as a Unity Humanoid. Understands Mixamo, Unreal, Blender, VRoid, 3ds Max Biped
    /// and most other common naming styles. Can be corrected with the BoneMap setting.
    /// </summary>
    public static class BoneMapGuesser
    {
        private static readonly HashSet<string> Noise = new HashSet<string>
        {
            "mixamorig", "bip", "biped", "def", "j", "c", "cc", "base", "bone", "bones", "jnt", "joint", "b",
            "org", "drv", "rig", "skel", "skeleton", "sk", "jt", "bn", "the", "char", "character", "model", "deform",
        };

        private static readonly HashSet<string> Exclude = new HashSet<string>
        {
            "twist", "roll", "end", "nub", "ik", "pole", "target", "helper", "adj", "tip", "null", "ctrl", "control",
            "corrective", "socket", "attach", "weapon", "prop", "slot", "dummy", "top", "fk", "mch", "aim", "point",
            "offset", "scale", "rot", "pos", "item", "hat", "cap", "hair", "eye", "eyes", "jaw", "tongue", "teeth",
            "brow", "lid", "lip", "mouth", "ear", "nose", "cheek", "finger", "thumb", "index", "middle", "ring", "pinky",
            "little", "breast", "bust", "tail", "skirt", "cloth", "cape",
        };

        private enum Side { None, Left, Right }

        private sealed class Info
        {
            public Transform T;
            public string Core;
            public Side Side;
            public int Depth;
        }

        public static Dictionary<HumanBodyBones, Transform> Guess(Transform root, ICollection<Transform> candidates, List<string> notes)
        {
            var infos = new List<Info>();
            foreach (var t in candidates)
            {
                if (t == null || t == root) continue;
                var tokens = Tokenize(t.name);
                if (tokens.Any(Exclude.Contains)) continue;
                var side = Side.None;
                var core = new StringBuilder();
                foreach (var tok in tokens)
                {
                    if (tok == "l" || tok == "left" || tok == "lft" || tok == "lf") { side = Side.Left; continue; }
                    if (tok == "r" || tok == "right" || tok == "rgt" || tok == "rt") { side = Side.Right; continue; }
                    if (Noise.Contains(tok) || tok.All(char.IsDigit)) continue;
                    core.Append(tok);
                }
                infos.Add(new Info { T = t, Core = core.ToString(), Side = side, Depth = Depth(t, root) });
            }

            var map = new Dictionary<HumanBodyBones, Transform>();

            Transform Pick(Side side, params string[] cores)
            {
                Info best = null;
                foreach (var i in infos)
                {
                    if (i.Side != side || Array.IndexOf(cores, i.Core) < 0) continue;
                    if (best == null || i.Depth < best.Depth) best = i;
                }
                return best?.T;
            }

            void Set(HumanBodyBones b, Transform t) { if (t != null && !map.ContainsValue(t)) map[b] = t; }

            Set(HumanBodyBones.Hips, Pick(Side.None, "hips", "hip", "pelvis", "pelv", "cog", "centerofgravity"));
            foreach (var side in new[] { Side.Left, Side.Right })
            {
                bool l = side == Side.Left;
                Set(l ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, Pick(side, "shoulder", "clavicle", "collar", "collarbone", "clav"));
                Set(l ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, Pick(side, "upperarm", "uparm", "arm", "armupper", "humerus", "bicep", "armup"));
                Set(l ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, Pick(side, "forearm", "lowerarm", "lowarm", "elbow", "armlower", "armlow"));
                Set(l ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand, Pick(side, "hand", "wrist", "palm"));
                Set(l ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, Pick(side, "thigh", "upperleg", "upleg", "legupper", "femur", "hip", "hips", "legup"));
                Set(l ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, Pick(side, "calf", "shin", "lowerleg", "lowleg", "knee", "leg", "leglower", "leglow", "crus"));
                Set(l ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot, Pick(side, "foot", "ankle"));
                Set(l ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes, Pick(side, "toe", "toes", "ball", "toebase"));
            }
            Set(HumanBodyBones.Neck, Pick(Side.None, "neck", "neck1", "necklower"));
            Set(HumanBodyBones.Head, Pick(Side.None, "head"));

            // Hips fallback: the closest common ancestor of both thighs.
            if (!map.ContainsKey(HumanBodyBones.Hips) && map.TryGetValue(HumanBodyBones.LeftUpperLeg, out var lul) && map.TryGetValue(HumanBodyBones.RightUpperLeg, out var rul))
            {
                var anc = CommonAncestor(lul, rul);
                if (anc != null && anc != root) { map[HumanBodyBones.Hips] = anc; notes.Add("Hips guessed as the common parent of the legs: " + anc.name); }
            }

            // Spine chain: spine-like bones between the hips and the neck/head, ordered by depth.
            map.TryGetValue(HumanBodyBones.Hips, out var hips);
            Transform top = map.TryGetValue(HumanBodyBones.Neck, out var neck) ? neck : map.TryGetValue(HumanBodyBones.Head, out var head) ? head : null;
            var spineCores = new HashSet<string> { "spine", "chest", "upperchest", "torso", "ribcage", "abdomen", "waist", "stomach", "spinelower", "spineupper", "lowerspine", "upperspine", "spinemid", "midspine", "belly", "back", "body" };
            var chain = infos.Where(i => i.Side == Side.None && (spineCores.Contains(i.Core) || i.Core.StartsWith("spine")))
                .Where(i => hips == null || IsDescendant(i.T, hips))
                .Where(i => top == null || IsDescendant(top, i.T))
                .OrderBy(i => i.Depth).Select(i => i.T).Distinct().ToList();
            if (chain.Count == 0 && hips != null && top != null)
            {
                // No named spine: use whatever lies on the path between hips and neck/head.
                for (var t = top.parent; t != null && t != hips; t = t.parent) chain.Insert(0, t);
                if (chain.Count > 0) notes.Add("Spine taken from the hierarchy between hips and neck.");
            }
            if (chain.Count >= 1) Set(HumanBodyBones.Spine, chain[0]);
            if (chain.Count == 2) Set(HumanBodyBones.Chest, chain[1]);
            if (chain.Count >= 3)
            {
                Set(HumanBodyBones.Chest, chain[chain.Count - 2]);
                Set(HumanBodyBones.UpperChest, chain[chain.Count - 1]);
            }

            if (!map.ContainsKey(HumanBodyBones.Head) && neck != null && neck.childCount > 0)
            {
                map[HumanBodyBones.Head] = neck.GetChild(0);
                notes.Add("Head guessed as the first child of the neck.");
            }

            Validate(map, notes);
            return map;
        }

        /// <summary>
        /// Applies "HumanBone=TransformName; ..." overrides from the configuration.
        /// </summary>
        public static void ApplyOverrides(Transform root, Dictionary<HumanBodyBones, Transform> map, string overrides, List<string> notes)
        {
            if (string.IsNullOrWhiteSpace(overrides)) return;
            var all = root.GetComponentsInChildren<Transform>(true);
            foreach (var entry in overrides.Split(';', ','))
            {
                var kv = entry.Split('=');
                if (kv.Length != 2) continue;
                string boneName = kv[0].Trim(), transformName = kv[1].Trim();
                HumanBodyBones bone;
                try { bone = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), boneName, true); }
                catch (ArgumentException) { notes.Add("BoneMap: unknown humanoid bone '" + boneName + "'"); continue; }
                if (transformName == "" || transformName == "-") { map.Remove(bone); continue; }
                var t = all.FirstOrDefault(x => x.name == transformName) ?? all.FirstOrDefault(x => string.Equals(x.name, transformName, StringComparison.OrdinalIgnoreCase));
                if (t == null) { notes.Add("BoneMap: no transform named '" + transformName + "'"); continue; }
                map[bone] = t;
            }
        }

        public static readonly HumanBodyBones[] Required =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        public static List<HumanBodyBones> Missing(Dictionary<HumanBodyBones, Transform> map)
            => Required.Where(b => !map.ContainsKey(b) || map[b] == null).ToList();

        private static void Validate(Dictionary<HumanBodyBones, Transform> map, List<string> notes)
        {
            // Each limb bone must sit below the previous one; drop guesses that break the chain.
            var chains = new[]
            {
                new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head },
                new[] { HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand },
                new[] { HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand },
                new[] { HumanBodyBones.Hips, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes },
                new[] { HumanBodyBones.Hips, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes },
            };
            foreach (var c in chains)
            {
                Transform prev = null;
                foreach (var b in c)
                {
                    if (!map.TryGetValue(b, out var t)) continue;
                    if (prev != null && !IsDescendant(t, prev))
                    {
                        notes.Add($"Dropped {b} guess '{t.name}': it is not below '{prev.name}'.");
                        map.Remove(b);
                        continue;
                    }
                    prev = t;
                }
            }
        }

        public static List<string> Tokenize(string name)
        {
            int cut = Math.Max(name.LastIndexOf(':'), name.LastIndexOf('|'));
            if (cut >= 0) name = name.Substring(cut + 1);
            var sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (i > 0)
                {
                    char p = name[i - 1];
                    bool boundary =
                        (char.IsUpper(c) && (char.IsLower(p) || char.IsDigit(p))) ||
                        (char.IsUpper(c) && char.IsUpper(p) && i + 1 < name.Length && char.IsLower(name[i + 1])) ||
                        (char.IsDigit(c) && char.IsLetter(p)) || (char.IsLetter(c) && char.IsDigit(p));
                    if (boundary) sb.Append(' ');
                }
                sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
            }
            return sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        public static bool IsDescendant(Transform t, Transform ancestor)
        {
            for (var p = t.parent; p != null; p = p.parent) if (p == ancestor) return true;
            return false;
        }

        private static Transform CommonAncestor(Transform a, Transform b)
        {
            for (var p = a.parent; p != null; p = p.parent)
                if (IsDescendant(b, p)) return p;
            return null;
        }

        private static int Depth(Transform t, Transform root)
        {
            int d = 0;
            for (var p = t; p != null && p != root; p = p.parent) d++;
            return d;
        }
    }
}
