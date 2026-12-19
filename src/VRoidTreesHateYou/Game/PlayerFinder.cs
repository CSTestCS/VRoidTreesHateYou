using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VRoidTreesHateYou.Game
{
    /// <summary>A character in the scene that could be the player, with how likely that is.</summary>
    public sealed class Candidate
    {
        public Transform Root;
        public Animator Animator;
        public int Score;
        public readonly List<string> Reasons = new List<string>();

        public override string ToString() => $"{PlayerFinder.PathOf(Root)}  score={Score}  [{string.Join(", ", Reasons.ToArray())}]";
    }

    /// <summary>
    /// Finds the player character without knowing the game's code: it scores every animated,
    /// skinned character by naming, tags and attached components ("Player..." scripts).
    /// </summary>
    public static class PlayerFinder
    {
        private static readonly string[] NegativeWords = { "tree", "enemy", "npc", "boss", "monster", "mannequin", "ragdoll", "corpse" };

        public static List<Candidate> FindCandidates(Settings settings, ICollection<Transform> exclude)
        {
            var result = new List<Candidate>();
            string wanted = settings.PlayerObjectName.Value?.Trim();

            if (!string.IsNullOrEmpty(wanted))
            {
                foreach (var t in AllSceneTransforms())
                {
                    if (!t.gameObject.activeInHierarchy || IsExcluded(t, exclude)) continue;
                    if (t.name == wanted || PathOf(t).EndsWith("/" + wanted, StringComparison.Ordinal) || PathOf(t) == wanted)
                    {
                        var c = new Candidate { Root = t, Animator = t.GetComponentInChildren<Animator>(), Score = 100 };
                        c.Reasons.Add("matches PlayerObjectName");
                        result.Add(c);
                    }
                }
                return result;
            }

            // FindObjectsOfTypeAll works on every Unity version (FindObjectsOfType is obsolete in Unity 6).
            foreach (var animator in Resources.FindObjectsOfTypeAll<Animator>())
            {
                if (animator == null || !animator.gameObject.scene.IsValid() || !animator.gameObject.activeInHierarchy) continue;
                var t = animator.transform;
                if (IsExcluded(t, exclude)) continue;
                result.Add(Score(animator));
            }

            // Keep only the best of nested candidates (an Animator inside another candidate).
            result = result.OrderByDescending(c => c.Score).ToList();
            var kept = new List<Candidate>();
            foreach (var c in result)
                if (!kept.Any(k => c.Root.IsChildOf(k.Root) || k.Root.IsChildOf(c.Root))) kept.Add(c);
            return kept;
        }

        public static Candidate Score(Animator animator)
        {
            var c = new Candidate { Root = animator.transform, Animator = animator };
            var smrs = animator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (smrs.Length == 0)
            {
                c.Score = -100;
                c.Reasons.Add("no skinned mesh");
                return c;
            }
            if (animator.avatar != null && animator.avatar.isHuman) { c.Score += 3; c.Reasons.Add("humanoid +3"); }

            bool nameHit = false, tagHit = false, scriptHit = false, ccHit = false, negative = false;
            int level = 0;
            for (var p = animator.transform; p != null; p = p.parent, level++)
            {
                string lower = p.name.ToLowerInvariant();
                if (!nameHit && lower.Contains("player")) { nameHit = true; c.Score += 6; c.Reasons.Add($"name '{p.name}' +6"); }
                if (!negative && NegativeWords.Any(lower.Contains)) { negative = true; c.Score -= 8; c.Reasons.Add($"name '{p.name}' -8"); }
                if (!tagHit && SafeTag(p.gameObject) == "Player") { tagHit = true; c.Score += 6; c.Reasons.Add("tag Player +6"); }
                if (level > 4) continue;
                foreach (var comp in p.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    string tn = comp.GetType().Name;
                    if (!scriptHit && tn.IndexOf("Player", StringComparison.OrdinalIgnoreCase) >= 0 && !(comp is Animator))
                    {
                        scriptHit = true; c.Score += 5; c.Reasons.Add($"component {tn} +5");
                    }
                    if (!ccHit && comp is CharacterController) { ccHit = true; c.Score += 2; c.Reasons.Add("CharacterController +2"); }
                }
            }

            // The camera usually follows the player.
            var cam = Camera.main;
            if (cam != null)
            {
                float d = Vector3.Distance(cam.transform.position, animator.transform.position);
                if (d < 15f) { c.Score += 1; c.Reasons.Add("near camera +1"); }
            }
            return c;
        }

        private static string SafeTag(GameObject go)
        {
            try { return go.tag; } catch { return ""; }
        }

        private static bool IsExcluded(Transform t, ICollection<Transform> exclude)
        {
            foreach (var e in exclude)
                if (e != null && (t == e || t.IsChildOf(e))) return true;
            return false;
        }

        public static IEnumerable<Transform> AllSceneTransforms()
        {
            // Includes the DontDestroyOnLoad scene, unlike SceneManager's scene list.
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
                if (t != null && t.gameObject.scene.IsValid() && t.hideFlags == HideFlags.None)
                    yield return t;
        }

        public static string PathOf(Transform t)
        {
            if (t == null) return "(destroyed)";
            var parts = new List<string>();
            for (var p = t; p != null; p = p.parent) parts.Insert(0, p.name);
            return string.Join("/", parts.ToArray());
        }
    }
}
