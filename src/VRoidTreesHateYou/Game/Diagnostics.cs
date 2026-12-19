using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using UnityEngine;
using VRoidTreesHateYou.Retarget;
using VRoidTreesHateYou.Vrm;

namespace VRoidTreesHateYou.Game
{
    /// <summary>Writes a human-readable report of the scene for troubleshooting detection and bone mapping.</summary>
    public static class Diagnostics
    {
        public static void Dump(Settings settings, List<AvatarInstance> instances, VrmModel model, string modelError)
        {
            var sb = new StringBuilder();
            try
            {
                sb.AppendLine("VRoid Avatar mod diagnostics  " + DateTime.Now);
                sb.AppendLine("Mod version " + Plugin.Version + ", Unity " + Application.unityVersion + ", game " + Application.productName + " " + Application.version);
                sb.AppendLine("Avatars folder: " + AvatarManager.AvatarsFolder);
                foreach (var f in AvatarManager.ListAvatarFiles()) sb.AppendLine("  " + Path.GetFileName(f));
                sb.AppendLine("Loaded avatar: " + (model != null ? model.Description + " (" + Path.GetFileName(model.SourcePath) + ")" : "none") + (modelError != null ? "  ERROR: " + modelError : ""));
                if (model != null)
                {
                    sb.AppendLine($"  rest height {model.RestBounds.size.y:0.000}, humanoid bones {model.HumanBones.Count}, spring groups {model.SpringBones.Count}, blink binds {model.Blink.Count}");
                    foreach (var r in model.Renderers)
                        foreach (var m in r.sharedMaterials)
                            if (m != null) sb.AppendLine($"  material {m.name}: shader {m.shader.name}, queue {m.renderQueue}");
                }
                sb.AppendLine();

                sb.AppendLine("Scenes:");
                for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                {
                    var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    sb.AppendLine("  " + s.name + (s.isLoaded ? "" : " (not loaded)"));
                }
                sb.AppendLine();

                sb.AppendLine("Attached avatars:");
                foreach (var inst in instances)
                {
                    sb.AppendLine("  " + PlayerFinder.PathOf(inst.Source.Root) + $"  height {inst.Source.Bounds.size.y:0.000}");
                    foreach (var n in inst.Source.Notes) sb.AppendLine("    " + n);
                }
                if (instances.Count == 0) sb.AppendLine("  none");
                sb.AppendLine();

                var exclude = instances.Where(i => i.Avatar != null).Select(i => i.Avatar.transform).ToList();
                if (model?.Root != null) exclude.Add(model.Root.transform);
                var candidates = PlayerFinder.FindCandidates(settings, exclude);
                sb.AppendLine($"Character candidates (MinimumScore = {settings.MinimumScore.Value}):");
                foreach (var c in candidates) sb.AppendLine("  " + c);
                if (candidates.Count == 0) sb.AppendLine("  none (no active Animator with a skinned mesh)");
                sb.AppendLine();

                foreach (var c in candidates.Take(3))
                {
                    sb.AppendLine("==== " + PlayerFinder.PathOf(c.Root));
                    if (c.Animator != null)
                        sb.AppendLine($"Animator: avatar={(c.Animator.avatar != null ? c.Animator.avatar.name : "none")}, humanoid={(c.Animator.avatar != null && c.Animator.avatar.isHuman)}, controller={(c.Animator.runtimeAnimatorController != null ? c.Animator.runtimeAnimatorController.name : "none")}");
                    sb.AppendLine("Components on root and parents:");
                    for (var p = c.Root; p != null; p = p.parent)
                        sb.AppendLine("  " + p.name + ": " + string.Join(", ", p.GetComponents<Component>().Where(x => x != null).Select(x => x.GetType().Name).ToArray()));

                    var notes = new List<string>();
                    var map = BoneMapGuesser.Guess(c.Root, c.Root.GetComponentsInChildren<Transform>(true), notes);
                    BoneMapGuesser.ApplyOverrides(c.Root, map, settings.BoneMap.Value, notes);
                    sb.AppendLine("Name-based bone map guess (used when the character is not a Unity Humanoid):");
                    foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
                        if (map.TryGetValue(b, out var t)) sb.AppendLine($"  {b} = {t.name}");
                    var missing = BoneMapGuesser.Missing(map);
                    if (missing.Count > 0) sb.AppendLine("  MISSING required: " + string.Join(", ", missing.Select(m => m.ToString()).ToArray()));
                    foreach (var n in notes) sb.AppendLine("  note: " + n);

                    sb.AppendLine("Hierarchy (R = renderer; [body] hidden, [prop] kept):");
                    var tmp = new SourceRigProbe(c.Root, settings);
                    WriteTree(sb, c.Root, 1, tmp);
                    sb.AppendLine();
                }
            }
            catch (Exception e)
            {
                sb.AppendLine("Dump failed: " + e);
            }

            string path = Path.Combine(Paths.BepInExRootPath, "VRoidTreesHateYou_dump.txt");
            File.WriteAllText(path, sb.ToString());
            Plugin.Log.LogInfo("Diagnostics written to " + path);
        }

        private sealed class SourceRigProbe
        {
            private readonly SourceRig _rig;
            private readonly string[] _keywords;
            public SourceRigProbe(Transform root, Settings s) { _rig = new SourceRig { Root = root }; _keywords = s.PropKeywordList; }
            public bool IsProp(Transform t) => _rig.IsProp(t, _keywords);
        }

        private static void WriteTree(StringBuilder sb, Transform t, int depth, SourceRigProbe probe)
        {
            if (depth > 40) return;
            sb.Append(' ', depth * 2).Append(t.name);
            var r = t.GetComponent<Renderer>();
            if (r != null)
            {
                sb.Append("  R:").Append(r.GetType().Name);
                if (r is SkinnedMeshRenderer || r is MeshRenderer) sb.Append(probe.IsProp(t) ? " [prop]" : " [body]");
                if (r.sharedMaterial != null) sb.Append(" mat=").Append(r.sharedMaterial.name).Append(" shader=").Append(r.sharedMaterial.shader.name);
            }
            if (!t.gameObject.activeSelf) sb.Append("  (inactive)");
            sb.AppendLine();
            for (int i = 0; i < t.childCount; i++) WriteTree(sb, t.GetChild(i), depth + 1, probe);
        }
    }
}
