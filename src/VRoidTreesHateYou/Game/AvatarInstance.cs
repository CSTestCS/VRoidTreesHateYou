using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VRoidTreesHateYou.Retarget;
using VRoidTreesHateYou.Vrm;

namespace VRoidTreesHateYou.Game
{
    /// <summary>
    /// One VRM avatar standing in for one game character. Every frame it copies the character's
    /// humanoid pose (muscle space) onto the avatar, places it at the character's position at
    /// the character's height, hides the original body, and moves hats/held items over.
    /// </summary>
    public sealed class AvatarInstance : IDisposable
    {
        public readonly SourceRig Source;
        public readonly GameObject Avatar;
        private readonly VrmModel _model;
        private readonly Settings _settings;
        private readonly HumanPoseHandler _targetHandler;
        private readonly Transform[] _nodes;
        private readonly Dictionary<HumanBodyBones, Transform> _targetBones = new Dictionary<HumanBodyBones, Transform>();
        private readonly SpringBoneSystem _springs;
        private readonly List<(SkinnedMeshRenderer smr, int index, float weight)> _blink = new List<(SkinnedMeshRenderer, int, float)>();
        private readonly List<Renderer> _avatarRenderers = new List<Renderer>();
        private readonly List<Prop> _props = new List<Prop>();
        private HumanPose _pose;
        private bool _shown;
        private float _nextPropScan;
        private float _headPropScale = 1f;
        private bool _headScaleMeasured;
        private float _blinkTimer = 3f, _blinkPhase = -1f;
        private readonly List<(Animator animator, AnimatorCullingMode mode)> _animatorCulling = new List<(Animator, AnimatorCullingMode)>();

        private sealed class Prop
        {
            public Transform T;
            public Transform SourceBone;
            public HumanBodyBones Bone;
            public Vector3 OrigPos, LastPos, OrigScale, LastScale;
            public Quaternion OrigRot, LastRot;
            public bool Written;
        }

        public bool IsAlive => Source.Root != null && Avatar != null;

        public AvatarInstance(SourceRig source, VrmModel model, Settings settings)
        {
            Source = source;
            _model = model;
            _settings = settings;

            Avatar = UnityEngine.Object.Instantiate(model.Root);
            Avatar.name = model.Root.name; // the humanoid avatar is bound by transform names
            UnityEngine.Object.DontDestroyOnLoad(Avatar);

            // Map prototype nodes to the copy by their sibling-index path.
            _nodes = new Transform[model.Nodes.Length];
            for (int i = 0; i < _nodes.Length; i++) _nodes[i] = Resolve(model.Root.transform, model.Nodes[i], Avatar.transform);
            foreach (var kv in model.HumanBones)
                _targetBones[kv.Key] = Resolve(model.Root.transform, kv.Value, Avatar.transform);

            if (settings.SpringBones.Value) _springs = new SpringBoneSystem(model, Avatar.transform, _nodes);

            foreach (var b in model.Blink)
                if (b.Node >= 0 && b.Node < _nodes.Length && _nodes[b.Node] != null)
                {
                    var smr = _nodes[b.Node].GetComponent<SkinnedMeshRenderer>();
                    if (smr != null && smr.sharedMesh != null && b.Index >= 0 && b.Index < smr.sharedMesh.blendShapeCount)
                        _blink.Add((smr, b.Index, b.Weight));
                }

            // Render on the same layers as the character so the game's cameras and lights see it.
            var reference = Source.BodyRenderers.Count > 0 ? Source.BodyRenderers[0] : null;
            int layer = reference != null ? reference.gameObject.layer : Source.Root.gameObject.layer;
            foreach (var t in Avatar.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            foreach (var r in Avatar.GetComponentsInChildren<Renderer>(true))
            {
                if (reference != null) r.renderingLayerMask = reference.renderingLayerMask;
                r.shadowCastingMode = settings.CastShadows.Value ? ShadowCastingMode.On : ShadowCastingMode.Off;
                _avatarRenderers.Add(r);
            }

            _targetHandler = new HumanPoseHandler(model.HumanAvatar, Avatar.transform);
            Avatar.SetActive(false);

            // The original body is hidden, which would let Animators set to "cull when invisible"
            // stop animating - and the avatar would freeze. Keep them animating.
            foreach (var a in Source.Root.GetComponentsInChildren<Animator>(true))
            {
                _animatorCulling.Add((a, a.cullingMode));
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
        }

        private static Transform Resolve(Transform protoRoot, Transform protoNode, Transform copyRoot)
        {
            if (protoNode == null) return null;
            var path = new List<int>();
            for (var p = protoNode; p != null && p != protoRoot; p = p.parent) path.Insert(0, p.GetSiblingIndex());
            var t = copyRoot;
            foreach (var i in path)
            {
                if (i >= t.childCount) return null;
                t = t.GetChild(i);
            }
            return t;
        }

        /// <summary>World-space height the avatar should be scaled to, divided by its rest height.</summary>
        private float ComputeScale()
        {
            float restHeight = Mathf.Max(_model.RestBounds.size.y, 0.01f);
            float target;
            switch (_settings.HeightMode.Value)
            {
                case HeightMode.Manual: target = _settings.ManualHeight.Value; break;
                case HeightMode.Original: target = restHeight; break;
                default:
                    target = Source.Bounds.size.y * Mathf.Abs(Source.Root.lossyScale.y);
                    if (target < 1e-4f) target = restHeight;
                    break;
            }
            return target / restHeight * _settings.HeightMultiplier.Value;
        }

        public void LateUpdate(bool enabled)
        {
            if (!IsAlive) return;
            bool sourceVisible = Source.Root.gameObject.activeInHierarchy && AnyBodyRendererOn();
            bool show = enabled && sourceVisible;
            if (show != _shown)
            {
                _shown = show;
                Avatar.SetActive(show);
                SetBodyHidden(show);
                if (!show) RestoreProps();
                else _springs?.Reset();
            }
            if (!show) return;
            SetBodyHidden(true); // the game may toggle its renderers; keep them hidden

            // ---- place and size the avatar
            var poseRoot = Source.PoseRoot;
            float scale = ComputeScale();
            Avatar.transform.SetPositionAndRotation(poseRoot.position + poseRoot.up * _settings.VerticalOffset.Value, poseRoot.rotation);
            Avatar.transform.localScale = new Vector3(scale, scale, scale);

            // ---- copy the animation in muscle space (keeps the avatar's own proportions)
            Source.Handler.GetHumanPose(ref _pose);
            _targetHandler.SetHumanPose(ref _pose);
            // The pose's body position/rotation are not expressed in a frame we can rely on (they
            // depend on the rigs' roots and parents), so place the pelvis explicitly.
            AlignBody();

            if (!_headScaleMeasured) MeasureHeadScale();
            UpdateProps();
            _springs?.Update(Time.deltaTime, scale);
            UpdateBlink();
        }

        /// <summary>
        /// Puts the avatar's pelvis where the game character's pelvis is and turns it the same way.
        /// The pelvis frame is built from bone positions (legs and spine), so it doesn't depend on
        /// how either rig's bones are oriented. The offset from the character's root is scaled by
        /// the leg-length ratio, so the avatar's feet stay on the ground with its own leg length.
        /// </summary>
        private void AlignBody()
        {
            if (!_targetBones.TryGetValue(HumanBodyBones.Hips, out var tHips) || tHips == null) return;
            if (!PelvisFrame(Source.Bones, out var sCenter, out var sRot, out var sLeg)) return;
            if (!PelvisFrame(_targetBones, out _, out var tRot, out _)) return;

            tHips.rotation = sRot * Quaternion.Inverse(tRot) * tHips.rotation;

            if (!PelvisFrame(_targetBones, out var tCenter, out _, out var tLeg)) return;
            float k = sLeg > 1e-5f ? tLeg / sLeg : 1f;
            var poseRoot = Source.PoseRoot;
            Vector3 desired = Avatar.transform.position + (sCenter - poseRoot.position) * k;
            tHips.position += desired - tCenter;
        }

        private static bool PelvisFrame(Dictionary<HumanBodyBones, Transform> b, out Vector3 center, out Quaternion rotation, out float legLength)
        {
            center = Vector3.zero;
            rotation = Quaternion.identity;
            legLength = 0f;
            if (!b.TryGetValue(HumanBodyBones.LeftUpperLeg, out var lul) || !b.TryGetValue(HumanBodyBones.RightUpperLeg, out var rul) ||
                !b.TryGetValue(HumanBodyBones.LeftLowerLeg, out var lll) || !b.TryGetValue(HumanBodyBones.RightLowerLeg, out var rll) ||
                !b.TryGetValue(HumanBodyBones.LeftFoot, out var lf) || !b.TryGetValue(HumanBodyBones.RightFoot, out var rf) ||
                lul == null || rul == null || lll == null || rll == null || lf == null || rf == null)
                return false;

            center = (lul.position + rul.position) * 0.5f;
            Vector3 right = rul.position - lul.position;

            // "Up" towards the first spine bone that is clearly above the hip joints.
            Vector3 up = Vector3.zero;
            foreach (var bone in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head })
            {
                if (!b.TryGetValue(bone, out var t) || t == null) continue;
                up = t.position - center;
                if (up.sqrMagnitude > right.sqrMagnitude * 0.04f) break;
            }
            if (right.sqrMagnitude < 1e-10f || up.sqrMagnitude < 1e-10f) return false;

            Vector3 forward = Vector3.Cross(right, up);
            if (forward.sqrMagnitude < 1e-10f) return false;
            up = Vector3.Cross(forward, right);
            rotation = Quaternion.LookRotation(forward, up);

            legLength = 0.5f * (Vector3.Distance(lul.position, lll.position) + Vector3.Distance(lll.position, lf.position)
                              + Vector3.Distance(rul.position, rll.position) + Vector3.Distance(rll.position, rf.position));
            return true;
        }

        private bool AnyBodyRendererOn()
        {
            foreach (var r in Source.BodyRenderers)
                if (r != null && r.enabled && r.gameObject.activeInHierarchy) return true;
            return Source.BodyRenderers.Count == 0;
        }

        private void SetBodyHidden(bool hidden)
        {
            foreach (var r in Source.BodyRenderers)
                if (r != null && r.forceRenderingOff != hidden) r.forceRenderingOff = hidden;
        }

        // ------------------------------------------------------------------ props

        private void MeasureHeadScale()
        {
            _headScaleMeasured = true;
            _headPropScale = 1f;
            if (!Source.Bones.TryGetValue(HumanBodyBones.Head, out var srcHead) || !_targetBones.TryGetValue(HumanBodyBones.Head, out var tgtHead) || srcHead == null || tgtHead == null)
                return;
            // Distance from the head bone to the top of the character, game vs avatar.
            float srcTop = Source.Bounds.max.y * Mathf.Abs(Source.Root.lossyScale.y);
            float srcHeadY = Source.Root.InverseTransformPoint(srcHead.position).y * Mathf.Abs(Source.Root.lossyScale.y);
            float s = Avatar.transform.lossyScale.y;
            float tgtTop = _model.RestBounds.max.y * s;
            float tgtHeadY = Avatar.transform.InverseTransformPoint(tgtHead.position).y * s;
            float srcSize = srcTop - srcHeadY, tgtSize = tgtTop - tgtHeadY;
            if (srcSize > 1e-4f && tgtSize > 1e-4f) _headPropScale = Mathf.Clamp(tgtSize / srcSize, 0.25f, 4f);
        }

        private void ScanProps()
        {
            _nextPropScan = Time.unscaledTime + 1f;
            var boneOf = new Dictionary<Transform, HumanBodyBones>();
            foreach (var kv in Source.Bones) if (kv.Value != null && !boneOf.ContainsKey(kv.Value)) boneOf[kv.Value] = kv.Key;
            var keywords = _settings.PropKeywordList;
            foreach (var r in Source.Root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) continue;
                if (Source.BodyRenderers.Contains(r) || !Source.IsProp(r.transform, keywords)) continue;
                // The prop's top object is the child of a humanoid bone on the way up.
                Transform top = null;
                for (var p = r.transform; p != null && p != Source.Root; p = p.parent)
                    if (p.parent != null && boneOf.ContainsKey(p.parent)) { top = p; break; }
                if (top == null || boneOf.ContainsKey(top) || _props.Exists(x => x.T == top)) continue;
                _props.Add(new Prop
                {
                    T = top, SourceBone = top.parent, Bone = boneOf[top.parent],
                    OrigPos = top.localPosition, OrigRot = top.localRotation, OrigScale = top.localScale,
                });
            }
        }

        private void UpdateProps()
        {
            if (!_settings.PropsFollowAvatar.Value)
            {
                RestoreProps();
                return;
            }
            if (Time.unscaledTime >= _nextPropScan) ScanProps();
            _props.RemoveAll(p => p.T == null || p.T.parent != p.SourceBone);
            foreach (var p in _props)
            {
                // If the game moved the prop since we last placed it, adopt the game's new local pose.
                if (p.Written && p.T.localPosition == p.LastPos && p.T.localRotation == p.LastRot && p.T.localScale == p.LastScale)
                {
                    p.T.localPosition = p.OrigPos;
                    p.T.localRotation = p.OrigRot;
                    p.T.localScale = p.OrigScale;
                }
                else
                {
                    p.OrigPos = p.T.localPosition;
                    p.OrigRot = p.T.localRotation;
                    p.OrigScale = p.T.localScale;
                }
                if (!_targetBones.TryGetValue(p.Bone, out var target) || target == null) continue;

                // Both skeletons share the same pose, so the world-space offset from the bone carries over.
                bool head = p.Bone == HumanBodyBones.Head;
                float k = head ? _headPropScale : 1f;
                Vector3 offset = p.T.position - p.SourceBone.position;
                p.T.position = target.position + offset * k;
                if (head && _settings.ScaleHeadProps.Value) p.T.localScale = p.OrigScale * k;

                p.LastPos = p.T.localPosition;
                p.LastRot = p.T.localRotation;
                p.LastScale = p.T.localScale;
                p.Written = true;
            }
        }

        private void RestoreProps()
        {
            foreach (var p in _props)
            {
                if (p.T == null || !p.Written) continue;
                if (p.T.localPosition == p.LastPos && p.T.localRotation == p.LastRot && p.T.localScale == p.LastScale)
                {
                    p.T.localPosition = p.OrigPos;
                    p.T.localRotation = p.OrigRot;
                    p.T.localScale = p.OrigScale;
                }
                p.Written = false;
            }
        }

        // ------------------------------------------------------------------ blink

        private void UpdateBlink()
        {
            if (_blink.Count == 0 || !_settings.AutoBlink.Value) return;
            float w = 0f;
            if (_blinkPhase < 0f)
            {
                _blinkTimer -= Time.deltaTime;
                if (_blinkTimer <= 0f) _blinkPhase = 0f;
            }
            if (_blinkPhase >= 0f)
            {
                const float close = 0.06f, hold = 0.04f, open = 0.10f;
                _blinkPhase += Time.deltaTime;
                if (_blinkPhase < close) w = _blinkPhase / close;
                else if (_blinkPhase < close + hold) w = 1f;
                else if (_blinkPhase < close + hold + open) w = 1f - (_blinkPhase - close - hold) / open;
                else
                {
                    _blinkPhase = -1f;
                    _blinkTimer = UnityEngine.Random.Range(1.5f, 5.5f);
                }
            }
            foreach (var (smr, index, weight) in _blink)
                if (smr != null) smr.SetBlendShapeWeight(index, w * weight);
        }

        public void Dispose()
        {
            RestoreProps();
            SetBodyHidden(false);
            foreach (var (a, mode) in _animatorCulling) if (a != null) a.cullingMode = mode;
            _targetHandler?.Dispose();
            Source.Dispose();
            if (Avatar != null) UnityEngine.Object.Destroy(Avatar);
        }
    }
}
