using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using VRoidTreesHateYou.Retarget;
using VRoidTreesHateYou.Util;
using VRoidTreesHateYou.Vrm;

namespace VRoidTreesHateYou.Game
{
    /// <summary>
    /// Lives for the whole session (DontDestroyOnLoad): watches for player characters, loads the
    /// VRM once, attaches avatar instances, drives them every frame and handles the hotkeys.
    /// </summary>
    public sealed class AvatarManager : MonoBehaviour
    {
        public static string AvatarsFolder;

        private Settings _settings;
        private VrmModel _model;
        private string _modelLoadError;
        private string _loadedFile;
        private readonly List<AvatarInstance> _instances = new List<AvatarInstance>();
        private readonly Dictionary<Transform, float> _failedRoots = new Dictionary<Transform, float>();
        private float _nextScan;
        private bool _visible = true;

        public void Init(Settings settings)
        {
            _settings = settings;
            _settings.Enabled.SettingChanged += (_, __) => _nextScan = 0;
            _settings.AvatarFile.SettingChanged += (_, __) => ReloadModel();
            var rebuildOn = new ConfigEntryBaseList(settings);
            settings.File.SettingChanged += (_, e) =>
            {
                if (rebuildOn.Contains(e.ChangedSetting)) RebuildInstances();
                if (e.ChangedSetting == settings.Shader || e.ChangedSetting == settings.Smoothness) ReloadModel();
            };
        }

        /// <summary>Settings that need the avatars rebuilt when changed in-game (e.g. via a config manager).</summary>
        private sealed class ConfigEntryBaseList : List<BepInEx.Configuration.ConfigEntryBase>
        {
            public ConfigEntryBaseList(Settings s)
            {
                Add(s.Shader); Add(s.Smoothness); Add(s.PlayerObjectName); Add(s.BoneMap); Add(s.ForceNameBasedRig);
                Add(s.EnforceTPose); Add(s.PropKeywords); Add(s.SpringBones); Add(s.CastShadows); Add(s.ReplaceAllMatches); Add(s.MinimumScore);
            }
        }

        private void Update()
        {
            if (KeyInput.GetKeyDown(_settings.ToggleKey.Value))
            {
                _visible = !_visible;
                Plugin.Log.LogInfo("Avatar " + (_visible ? "shown" : "hidden") + ".");
            }
            if (KeyInput.GetKeyDown(_settings.NextAvatarKey.Value)) NextAvatar();
            if (KeyInput.GetKeyDown(_settings.DumpKey.Value)) Diagnostics.Dump(_settings, _instances, _model, _modelLoadError);

            if (Time.unscaledTime >= _nextScan)
            {
                _nextScan = Time.unscaledTime + 1f;
                Scan();
            }
        }

        private void LateUpdate()
        {
            bool on = _settings.Enabled.Value && _visible;
            for (int i = _instances.Count - 1; i >= 0; i--)
            {
                var inst = _instances[i];
                if (!inst.IsAlive)
                {
                    inst.Dispose();
                    _instances.RemoveAt(i);
                    continue;
                }
                try { inst.LateUpdate(on); }
                catch (Exception e)
                {
                    Plugin.Log.LogError("Avatar update failed, removing it from " + PlayerFinder.PathOf(inst.Source.Root) + ": " + e);
                    _failedRoots[inst.Source.Root] = float.MaxValue;
                    inst.Dispose();
                    _instances.RemoveAt(i);
                }
            }
        }

        private void Scan()
        {
            if (!_settings.Enabled.Value) return;
            var exclude = new List<Transform>();
            foreach (var i in _instances) if (i.Avatar != null) exclude.Add(i.Avatar.transform);
            if (_model != null && _model.Root != null) exclude.Add(_model.Root.transform);

            List<Candidate> candidates;
            try { candidates = PlayerFinder.FindCandidates(_settings, exclude); }
            catch (Exception e) { Plugin.Log.LogWarning("Player search failed: " + e.Message); return; }

            var wanted = candidates.Where(c => c.Score >= _settings.MinimumScore.Value).ToList();
            if (!_settings.ReplaceAllMatches.Value) wanted = wanted.Take(1).ToList();

            foreach (var c in wanted)
            {
                if (_instances.Any(i => i.Source.Root == c.Root)) continue;
                if (_failedRoots.TryGetValue(c.Root, out var retryAt) && Time.unscaledTime < retryAt) continue;
                if (!_settings.ReplaceAllMatches.Value && _instances.Count > 0) break;
                Attach(c);
            }
        }

        private void Attach(Candidate c)
        {
            SourceRig source = null;
            try
            {
                Plugin.Log.LogInfo("Found player character: " + c);
                source = SourceRig.Create(c.Root, c.Animator, _settings);
                foreach (var n in source.Notes) Plugin.Log.LogInfo("  " + n);

                if (_model == null)
                {
                    var template = source.BodyRenderers.Select(r => r != null ? r.sharedMaterial : null).FirstOrDefault(m => m != null);
                    LoadModel(template);
                    if (_model == null)
                    {
                        source.Dispose();
                        _failedRoots[c.Root] = Time.unscaledTime + 30f;
                        return;
                    }
                }

                var inst = new AvatarInstance(source, _model, _settings);
                _instances.Add(inst);
                Plugin.Log.LogInfo($"Replaced '{PlayerFinder.PathOf(c.Root)}' with {_model.Description}. Character height {source.Bounds.size.y * Mathf.Abs(c.Root.lossyScale.y):0.00}, avatar height {_model.RestBounds.size.y:0.00}.");
            }
            catch (Exception e)
            {
                source?.Dispose();
                _failedRoots[c.Root] = Time.unscaledTime + 30f;
                Plugin.Log.LogError("Could not replace '" + PlayerFinder.PathOf(c.Root) + "': " + e.Message);
                Plugin.Log.LogDebug(e);
            }
        }

        // ------------------------------------------------------------------ model

        public static List<string> ListAvatarFiles()
        {
            if (!Directory.Exists(AvatarsFolder)) return new List<string>();
            return Directory.GetFiles(AvatarsFolder)
                .Where(f => f.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private string ResolveAvatarFile()
        {
            string configured = _settings.AvatarFile.Value?.Trim().Trim('"');
            if (!string.IsNullOrEmpty(configured))
            {
                if (Path.IsPathRooted(configured) && File.Exists(configured)) return configured;
                var inFolder = Path.Combine(AvatarsFolder, configured);
                if (File.Exists(inFolder)) return inFolder;
                Plugin.Log.LogWarning("AvatarFile '" + configured + "' was not found; using the first .vrm in " + AvatarsFolder);
            }
            return ListAvatarFiles().FirstOrDefault();
        }

        private void LoadModel(Material template)
        {
            _modelLoadError = null;
            string file = ResolveAvatarFile();
            if (file == null)
            {
                _modelLoadError = "No .vrm file found. Put your VRoid avatar (.vrm) in " + AvatarsFolder;
                Plugin.Log.LogWarning(_modelLoadError);
                return;
            }
            try
            {
                var started = DateTime.Now;
                var shader = MaterialFactory.ResolveShader(_settings.Shader.Value, s => Plugin.Log.LogInfo(s));
                if (shader == null) Plugin.Log.LogWarning("No standard shader found; using the game character's own material as a template.");
                var model = VrmLoader.Load(file, shader, template, _settings.Smoothness.Value);
                try
                {
                    if (model.HumanBones.Count == 0)
                    {
                        var notes0 = new List<string>();
                        foreach (var kv in BoneMapGuesser.Guess(model.Root.transform, model.Root.GetComponentsInChildren<Transform>(true), notes0))
                            model.HumanBones[kv.Key] = kv.Value;
                    }
                    var missing = BoneMapGuesser.Missing(model.HumanBones);
                    if (missing.Count > 0) throw new InvalidDataException("The avatar is missing humanoid bones: " + string.Join(", ", missing.Select(m => m.ToString()).ToArray()));
                    var notes = new List<string>();
                    model.HumanAvatar = HumanoidAvatarBuilder.Build(model.Root.transform, model.HumanBones, null, false, notes);
                    foreach (var n in notes) Plugin.Log.LogInfo("  avatar: " + n);
                }
                catch
                {
                    model.Destroy();
                    throw;
                }
                DontDestroyOnLoad(model.Root);
                _model = model;
                _loadedFile = file;
                Plugin.Log.LogInfo($"Loaded avatar {model.Description} from {Path.GetFileName(file)} in {(DateTime.Now - started).TotalSeconds:0.0}s " +
                                   $"({model.Renderers.Count} meshes, {model.SpringBones.Count} spring groups, blink: {(model.Blink.Count > 0 ? "yes" : "no")}).");
            }
            catch (Exception e)
            {
                _modelLoadError = "Failed to load " + Path.GetFileName(file) + ": " + e.Message;
                Plugin.Log.LogError(_modelLoadError);
                Plugin.Log.LogDebug(e);
            }
        }

        private void ClearInstances()
        {
            foreach (var i in _instances) i.Dispose();
            _instances.Clear();
            _failedRoots.Clear();
        }

        private void RebuildInstances()
        {
            ClearInstances();
            _nextScan = 0;
        }

        private void ReloadModel()
        {
            ClearInstances();
            _model?.Destroy();
            _model = null;
            _nextScan = 0;
        }

        private void NextAvatar()
        {
            var files = ListAvatarFiles();
            if (files.Count == 0)
            {
                Plugin.Log.LogWarning("No .vrm files in " + AvatarsFolder);
                return;
            }
            int idx = _loadedFile != null ? files.FindIndex(f => string.Equals(f, _loadedFile, StringComparison.OrdinalIgnoreCase)) : -1;
            string next = files[(idx + 1) % files.Count];
            Plugin.Log.LogInfo("Switching avatar to " + Path.GetFileName(next));
            if (string.Equals(_settings.AvatarFile.Value, Path.GetFileName(next), StringComparison.OrdinalIgnoreCase))
                ReloadModel(); // same file (e.g. only one avatar): reload it from disk
            else
                _settings.AvatarFile.Value = Path.GetFileName(next); // triggers ReloadModel
        }

        private void OnDestroy()
        {
            ClearInstances();
            _model?.Destroy();
        }
    }
}
