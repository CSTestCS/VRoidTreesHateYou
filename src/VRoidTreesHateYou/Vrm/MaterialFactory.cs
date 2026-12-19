using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VRoidTreesHateYou.Gltf;

namespace VRoidTreesHateYou.Vrm
{
    public enum AlphaMode { Opaque, Cutout, Transparent }

    /// <summary>
    /// Creates Unity materials for VRM materials. The game cannot load VRM's MToon shader, so
    /// the avatar is drawn with a shader the game already ships (URP Lit by default), using the
    /// VRM's base color texture, color, alpha mode, culling and render order.
    /// </summary>
    public sealed class MaterialFactory
    {
        private readonly GltfDocument _doc;
        private readonly Shader _shader;
        private readonly Material _templateMaterial;
        private readonly float _smoothness;
        private readonly Dictionary<int, Texture2D> _textures = new Dictionary<int, Texture2D>();
        private readonly Dictionary<int, Material> _materials = new Dictionary<int, Material>();
        private readonly List<object> _vrm0Props;

        public readonly List<UnityEngine.Object> CreatedAssets = new List<UnityEngine.Object>();

        public MaterialFactory(GltfDocument doc, Shader shader, Material templateMaterial, float smoothness)
        {
            _doc = doc;
            _shader = shader;
            _templateMaterial = templateMaterial;
            _smoothness = smoothness;
            _vrm0Props = J.Arr(J.Obj(doc.Extensions, "VRM"), "materialProperties");
        }

        /// <summary>
        /// Finds the shader to use: the configured name, then common URP / built-in shaders.
        /// Returns null when none is present in the game build.
        /// </summary>
        public static Shader ResolveShader(string preferred, Action<string> log)
        {
            var names = new List<string>();
            if (!string.IsNullOrWhiteSpace(preferred) && !preferred.Equals("auto", StringComparison.OrdinalIgnoreCase))
                names.Add(preferred.Trim());
            names.AddRange(new[]
            {
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Simple Lit",
                "Universal Render Pipeline/Unlit",
                "Standard",
                "Unlit/Transparent Cutout",
            });

            Shader[] loaded = null;
            foreach (var name in names)
            {
                var s = Shader.Find(name);
                if (s == null)
                {
                    // Shader.Find only sees shaders listed as "always included"; shaders used by
                    // the game's materials are loaded but may not be findable by name.
                    loaded = loaded ?? Resources.FindObjectsOfTypeAll<Shader>();
                    foreach (var candidate in loaded)
                        if (candidate != null && candidate.name == name) { s = candidate; break; }
                }
                if (s != null && s.isSupported)
                {
                    log?.Invoke("Using shader '" + s.name + "' for the avatar.");
                    return s;
                }
                log?.Invoke("Shader '" + name + "' is not available in this game build.");
            }
            return null;
        }

        public Material Get(int materialIndex)
        {
            if (materialIndex < 0) materialIndex = -1;
            if (_materials.TryGetValue(materialIndex, out var m)) return m;
            m = Create(materialIndex);
            _materials[materialIndex] = m;
            CreatedAssets.Add(m);
            return m;
        }

        private Material NewMaterial()
        {
            if (_shader != null) return new Material(_shader);
            if (_templateMaterial != null) return new Material(_templateMaterial);
            return new Material(Shader.Find("Hidden/InternalErrorShader"));
        }

        private Material Create(int index)
        {
            var mat = NewMaterial();
            var gm = index >= 0 && index < _doc.Materials.Count ? _doc.Materials[index] as Dictionary<string, object> : null;
            mat.name = J.Str(gm, "name", "VRM Material " + index);

            // ---- color / texture
            var pbr = J.Obj(gm, "pbrMetallicRoughness");
            var colorF = J.Floats(pbr, "baseColorFactor");
            Color color = colorF != null && colorF.Length >= 4 ? new Color(colorF[0], colorF[1], colorF[2], colorF[3]) : Color.white;
            int texIndex = J.Int(J.Obj(pbr, "baseColorTexture"), "index", -1);

            // ---- alpha / culling defaults from core glTF
            string alphaModeStr = J.Str(gm, "alphaMode", "OPAQUE");
            AlphaMode alpha = alphaModeStr == "MASK" ? AlphaMode.Cutout : alphaModeStr == "BLEND" ? AlphaMode.Transparent : AlphaMode.Opaque;
            float cutoff = J.F(gm, "alphaCutoff", 0.5f);
            bool doubleSided = J.Bool(gm, "doubleSided");
            bool zWrite = alpha != AlphaMode.Transparent;
            int renderQueue = -1;

            // ---- VRM 0.x MToon properties are more precise than the glTF fallback values
            var vrm0 = FindVrm0Properties(index, mat.name);
            if (vrm0 != null)
            {
                var floats = J.Obj(vrm0, "floatProperties");
                if (J.Has(floats, "_BlendMode"))
                {
                    int blend = (int)J.Num(floats, "_BlendMode");
                    alpha = blend == 0 ? AlphaMode.Opaque : blend == 1 ? AlphaMode.Cutout : AlphaMode.Transparent;
                    zWrite = blend != 2;
                }
                if (J.Has(floats, "_Cutoff")) cutoff = J.F(floats, "_Cutoff");
                if (J.Has(floats, "_CullMode")) doubleSided = (int)J.Num(floats, "_CullMode") == 0;
                var vec = J.Obj(vrm0, "vectorProperties");
                var c = J.Floats(vec, "_Color");
                if (c != null && c.Length >= 4) color = new Color(c[0], c[1], c[2], c[3]);
                var texProps = J.Obj(vrm0, "textureProperties");
                if (J.Has(texProps, "_MainTex")) texIndex = J.Int(texProps, "_MainTex");
                int rq = J.Int(vrm0, "renderQueue", -1);
                if (rq > 0) renderQueue = rq;
            }

            // ---- VRM 1.0 MToon extension
            var mtoon = J.Obj(J.Obj(gm, "extensions"), "VRMC_materials_mtoon");
            if (mtoon != null)
            {
                if (alpha == AlphaMode.Transparent && J.Bool(mtoon, "transparentWithZWrite")) zWrite = true;
                int offset = J.Int(mtoon, "renderQueueOffsetNumber", 0);
                renderQueue = (alpha == AlphaMode.Transparent ? 3000 : alpha == AlphaMode.Cutout ? 2450 : 2000) + offset;
            }

            if (renderQueue < 0)
                renderQueue = alpha == AlphaMode.Transparent ? 3000 : alpha == AlphaMode.Cutout ? 2450 : 2000;

            Texture2D tex = texIndex >= 0 ? GetTexture(texIndex) : null;
            SetTexture(mat, tex, "_BaseMap", "_MainTex", "_BaseColorMap");
            SetColor(mat, color, "_BaseColor", "_Color");

            // ---- emission (rare on VRoid avatars, but cheap to support)
            var emissive = J.Floats(gm, "emissiveFactor");
            int emissiveTex = J.Int(J.Obj(gm, "emissiveTexture"), "index", -1);
            if (emissive != null && emissive.Length >= 3 && (emissive[0] + emissive[1] + emissive[2]) > 0.001f && mat.HasProperty("_EmissionColor"))
            {
                mat.SetColor("_EmissionColor", new Color(emissive[0], emissive[1], emissive[2]));
                if (emissiveTex >= 0 && mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", GetTexture(emissiveTex));
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }

            ApplySurface(mat, alpha, cutoff, doubleSided, zWrite, renderQueue);
            return mat;
        }

        private Dictionary<string, object> FindVrm0Properties(int index, string name)
        {
            if (_vrm0Props == null) return null;
            foreach (var p in J.Objects(_vrm0Props))
                if (J.Str(p, "name") == name) return p;
            return index >= 0 && index < _vrm0Props.Count ? _vrm0Props[index] as Dictionary<string, object> : null;
        }

        private void ApplySurface(Material mat, AlphaMode alpha, float cutoff, bool doubleSided, bool zWrite, int renderQueue)
        {
            bool transparent = alpha == AlphaMode.Transparent;
            bool cutout = alpha == AlphaMode.Cutout;

            SetFloat(mat, transparent ? 1 : 0, "_Surface");
            SetFloat(mat, 0, "_Blend"); // alpha blending
            SetFloat(mat, cutout ? 1 : 0, "_AlphaClip");
            SetFloat(mat, cutoff, "_Cutoff");
            SetFloat(mat, doubleSided ? (float)CullMode.Off : (float)CullMode.Back, "_Cull", "_CullMode");
            SetFloat(mat, transparent ? (float)BlendMode.SrcAlpha : (float)BlendMode.One, "_SrcBlend");
            SetFloat(mat, transparent ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero, "_DstBlend");
            SetFloat(mat, transparent ? (float)BlendMode.One : (float)BlendMode.One, "_SrcBlendAlpha");
            SetFloat(mat, transparent ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero, "_DstBlendAlpha");
            SetFloat(mat, zWrite ? 1 : 0, "_ZWrite");
            SetFloat(mat, 0, "_AlphaToMask");
            if (mat.HasProperty("_Mode")) // built-in Standard shader
                mat.SetFloat("_Mode", transparent ? 2 : cutout ? 1 : 0);

            SetKeyword(mat, "_ALPHATEST_ON", cutout);
            SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", transparent);
            SetKeyword(mat, "_ALPHABLEND_ON", transparent);
            SetKeyword(mat, "_ALPHAPREMULTIPLY_ON", false);

            mat.SetOverrideTag("RenderType", transparent ? "Transparent" : cutout ? "TransparentCutout" : "Opaque");
            mat.SetShaderPassEnabled("ShadowCaster", !transparent);
            mat.renderQueue = renderQueue;

            // Anime-style avatars look closest to MToon with a matte, non-metallic surface.
            SetFloat(mat, 0, "_Metallic");
            SetFloat(mat, _smoothness, "_Smoothness", "_Glossiness");
            if (_smoothness <= 0.001f)
            {
                SetFloat(mat, 0, "_SpecularHighlights", "_EnvironmentReflections");
                SetKeyword(mat, "_SPECULARHIGHLIGHTS_OFF", true);
                SetKeyword(mat, "_ENVIRONMENTREFLECTIONS_OFF", true);
            }
        }

        private Texture2D GetTexture(int textureIndex)
        {
            if (_textures.TryGetValue(textureIndex, out var cached)) return cached;
            Texture2D tex = null;
            try
            {
                var t = textureIndex < _doc.Textures.Count ? _doc.Textures[textureIndex] : null;
                int source = J.Int(t, "source", -1);
                if (source < 0)
                {
                    // KHR_texture_basisu / EXT_texture_webp are not decodable here; try the fallback source.
                    var ext = J.Obj(t, "extensions");
                    if (ext != null)
                        foreach (var kv in ext)
                        {
                            int s = J.Int(kv.Value, "source", -1);
                            if (s >= 0) { source = s; break; }
                        }
                }
                var bytes = source >= 0 ? _doc.GetImageBytes(source) : null;
                if (bytes != null)
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false);
                    tex.name = J.Str(_doc.Images[source], "name", "VRM Texture " + source);
                    if (!ImageConversion.LoadImage(tex, bytes, true))
                    {
                        UnityEngine.Object.Destroy(tex);
                        tex = null;
                    }
                    else
                    {
                        ApplySampler(tex, J.Int(t, "sampler", -1));
                        CreatedAssets.Add(tex);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not load texture " + textureIndex + ": " + e.Message);
                tex = null;
            }
            _textures[textureIndex] = tex;
            return tex;
        }

        private void ApplySampler(Texture2D tex, int samplerIndex)
        {
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.anisoLevel = 4;
            if (samplerIndex < 0 || samplerIndex >= _doc.Samplers.Count) return;
            var s = _doc.Samplers[samplerIndex];
            tex.wrapModeU = Wrap(J.Int(s, "wrapS", 10497));
            tex.wrapModeV = Wrap(J.Int(s, "wrapT", 10497));
            int mag = J.Int(s, "magFilter", 9729);
            if (mag == 9728) tex.filterMode = FilterMode.Point;
        }

        private static TextureWrapMode Wrap(int gl)
        {
            switch (gl)
            {
                case 33071: return TextureWrapMode.Clamp;
                case 33648: return TextureWrapMode.Mirror;
                default: return TextureWrapMode.Repeat;
            }
        }

        private static void SetTexture(Material m, Texture t, params string[] names)
        {
            foreach (var n in names) if (m.HasProperty(n)) m.SetTexture(n, t);
        }

        private static void SetColor(Material m, Color c, params string[] names)
        {
            foreach (var n in names) if (m.HasProperty(n)) m.SetColor(n, c);
        }

        private static void SetFloat(Material m, float v, params string[] names)
        {
            foreach (var n in names) if (m.HasProperty(n)) m.SetFloat(n, v);
        }

        private static void SetKeyword(Material m, string keyword, bool on)
        {
            if (on) m.EnableKeyword(keyword); else m.DisableKeyword(keyword);
        }
    }
}
