using System;
using UnityEngine;

namespace VRoidTreesHateYou.Vrm
{
    public static class VrmHumanoid
    {
        /// <summary>
        /// Maps a VRM humanoid bone name to Unity's HumanBodyBones. Names are the same apart from
        /// casing, except VRM 1.0 thumbs, which are shifted by one (metacarpal/proximal/distal).
        /// </summary>
        public static bool TryMap(string vrmName, bool vrm1, out HumanBodyBones bone)
        {
            bone = HumanBodyBones.LastBone;
            if (string.IsNullOrEmpty(vrmName)) return false;
            string name = vrmName;
            if (vrm1)
            {
                if (name.EndsWith("ThumbMetacarpal", StringComparison.Ordinal)) name = name.Replace("ThumbMetacarpal", "ThumbProximal");
                else if (name.EndsWith("ThumbProximal", StringComparison.Ordinal)) name = name.Replace("ThumbProximal", "ThumbIntermediate");
            }
            name = char.ToUpperInvariant(name[0]) + name.Substring(1);
            try
            {
                bone = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), name, false);
                return bone != HumanBodyBones.LastBone;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
