using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimDeathrun.Arena
{
    /// <summary>
    /// Lightweight zero-ZDO client flicker driver for the Valkyrie Hearth-Aegis War Pyre.
    /// Headless-gated and strictly allocation-free (no Queue&lt;T&gt;).
    /// </summary>
    public sealed class SiegePyreFlickerLight : MonoBehaviour
    {
        private Light _fireLight;
        private Light _aegisLight;
        private float _baseFireIntensity = 2.10f;
        private float _baseAegisIntensity = 0.85f;
        private float _phaseOffset;

        public void Initialize(Light fireLight, Light aegisLight, float baseFireIntensity, float baseAegisIntensity)
        {
            _fireLight = fireLight;
            _aegisLight = aegisLight;
            _baseFireIntensity = baseFireIntensity;
            _baseAegisIntensity = baseAegisIntensity;
            _phaseOffset = (GetInstanceID() & 255) * 0.137f;
        }

        private void Update()
        {
            if (GUIManager.IsHeadless())
            {
                return;
            }

            float t = Time.time + _phaseOffset;
            if (_fireLight != null)
            {
                float wave = (Mathf.Sin(t * 7.3f) * 0.12f) + (Mathf.Sin(t * 17.9f) * 0.07f);
                _fireLight.intensity = Mathf.Max(1.25f, _baseFireIntensity * (1f + wave));
            }

            if (_aegisLight != null)
            {
                float shimmer = Mathf.Sin(t * 3.1f) * 0.16f;
                _aegisLight.intensity = Mathf.Max(0.42f, _baseAegisIntensity * (1f + shimmer));
            }
        }
    }

    /// <summary>
    /// Zero-ZDO embedded OBJ + Valheim Custom/Piece &amp; native Valheim glacier ice material loader
    /// for ValheimDeathrun's custom 3D arena models (<c>deathrun_loki_pedestal</c>,
    /// <c>deathrun_frost_obelisk</c>, 5 distinct organic Voronoi sea-ice floes
    /// <c>deathrun_glacier_floe_tile</c> / <c>_02</c>.. <c>_05</c>, <c>deathrun_pendulum_axe_arch</c>,
    /// and <c>deathrun_siege_aegis_pyre</c>).
    /// Parses OBJ geometry verbatim in Unity Left-Handed space (no X-negation, no winding flip),
    /// welds (v, vt, vn) tuples, clones live Valheim native ice or Custom/Piece materials, and tags every
    /// created Mesh, Texture2D, Material, and GameObject with <see cref="HideFlags.HideAndDontSave"/>.
    /// </summary>
    public static class DeathrunCustomModelBuilder
    {
        public const string FrostObeliskModelId = "deathrun_frost_obelisk";
        public const string LokiPedestalModelId = "deathrun_loki_pedestal";
        public const string GlacierFloeTileModelId = "deathrun_glacier_floe_tile";
        public const string GlacierFloe02ModelId = "deathrun_glacier_floe_02";
        public const string GlacierFloe03ModelId = "deathrun_glacier_floe_03";
        public const string GlacierFloe04ModelId = "deathrun_glacier_floe_04";
        public const string GlacierFloe05ModelId = "deathrun_glacier_floe_05";
        public const string PendulumAxeArchModelId = "deathrun_pendulum_axe_arch";
        public const string SiegeAegisPyreModelId = "deathrun_siege_aegis_pyre";

        public static readonly string[] GlacierFloeVariantModelIds =
        {
            GlacierFloeTileModelId,
            GlacierFloe02ModelId,
            GlacierFloe03ModelId,
            GlacierFloe04ModelId,
            GlacierFloe05ModelId
        };

        private static readonly string[] NativeValheimIceDonorPrefabs =
        {
            "ice1",
            "ice_rock1",
            "ice_rock2",
            "mountainkit_int_ice"
        };

        internal const string FrostObeliskTemplatePrefab = "stone_wall_2x1";
        internal const string LokiPedestalTemplatePrefab = "wood_pole_log_4";
        internal const string GlacierFloeTileTemplatePrefab = "stone_wall_2x1";
        internal const string PendulumAxeArchTemplatePrefab = "stone_wall_2x1";
        internal const string SiegeAegisPyreTemplatePrefab = "stone_wall_2x1";

        private static readonly Color FrostObeliskEmissionColor =
            new Color(0.28f, 0.88f, 1.0f, 1f) * 1.95f;

        private static readonly Color LokiPedestalEmissionColor =
            new Color(0.22f, 1.0f, 0.48f, 1f) * 1.9f;

        private static readonly Color GlacierFloeTileEmissionColor =
            new Color(0.35f, 0.85f, 1.0f, 1f) * 0.45f;

        private static readonly Color GlacierIceArcticTint =
            new Color(0.93f, 0.98f, 1.0f, 1f);

        private static readonly Color GlacierIceFrostTopTint =
            new Color(0.96f, 0.99f, 1.0f, 1f);

        private static readonly Color PendulumAxeArchEmissionColor =
            new Color(0.22f, 1.0f, 0.48f, 1f) * 1.85f;

        private static readonly Color SiegeAegisPyreEmissionColor =
            new Color(0.95f, 0.82f, 0.72f, 1f) * 1.85f;

        private static readonly Vector4 IdentityMainTexSt = new Vector4(1f, 1f, 0f, 0f);

        private static readonly Dictionary<string, CachedCustomModel> ModelCache =
            new Dictionary<string, CachedCustomModel>(StringComparer.OrdinalIgnoreCase);

        private sealed class CachedCustomModel
        {
            public Mesh Mesh;
            public Texture2D AlbedoTex;
            public Texture2D NormalTex;
            public Texture2D EmissionTex;
            public Material Material;
        }

        private readonly struct ObjVertexTuple : IEquatable<ObjVertexTuple>
        {
            public readonly int V;
            public readonly int Vt;
            public readonly int Vn;

            public ObjVertexTuple(int v, int vt, int vn)
            {
                V = v;
                Vt = vt;
                Vn = vn;
            }

            public bool Equals(ObjVertexTuple other) => V == other.V && Vt == other.Vt && Vn == other.Vn;

            public override bool Equals(object obj) => obj is ObjVertexTuple other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = V;
                    h = (h * 397) ^ Vt;
                    h = (h * 397) ^ Vn;
                    return h;
                }
            }
        }

        internal sealed class ParsedObjMeshData
        {
            public float[] Positions;
            public float[] Uvs;
            public float[] Normals;
            public int[] Triangles;
            public bool HasNormals;
            public int VertexCount => Positions != null ? Positions.Length / 3 : 0;
            public int TriangleCount => Triangles != null ? Triangles.Length / 3 : 0;
        }

        public static GameObject CreateFrostObeliskInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            return TryInstantiateModel(
                FrostObeliskModelId,
                FrostObeliskTemplatePrefab,
                FrostObeliskEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                string.IsNullOrEmpty(instanceName) ? "Deathrun_FrostObelisk" : instanceName,
                parent);
        }

        public static GameObject CreateLokiPedestalInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            string resolvedName = string.IsNullOrWhiteSpace(instanceName)
                ? "Deathrun_LokiPedestal"
                : instanceName.Trim();

            GameObject go = TryInstantiateModel(
                LokiPedestalModelId,
                LokiPedestalTemplatePrefab,
                LokiPedestalEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                resolvedName,
                parent);

            if (go != null)
            {
                go.name = resolvedName;

                // Tight cool-emerald accent light centered snugly inside the lower emerald rune belt
                // so ONLY the rune belt glows while the forged-iron lever box and wood stay rich & crisp.
                var rimLightObj = new GameObject("Deathrun_LokiPedestal_EmeraldRimLight");
                rimLightObj.hideFlags = HideFlags.HideAndDontSave;
                rimLightObj.transform.SetParent(go.transform, false);
                rimLightObj.transform.localPosition = new Vector3(0.0f, 0.56f, 0.0f);
                Light rimLight = rimLightObj.AddComponent<Light>();
                rimLight.type = LightType.Point;
                rimLight.color = new Color(0.28f, 0.95f, 0.62f);
                rimLight.range = 1.30f;
                rimLight.intensity = 0.48f;
                rimLight.shadows = LightShadows.None;
            }

            return go;
        }

        public static string GetGlacierFloeModelId(int variantIndex)
        {
            int count = GlacierFloeVariantModelIds.Length;
            int idx = ((variantIndex % count) + count) % count;
            return GlacierFloeVariantModelIds[idx];
        }

        private static bool IsGlacierFloeModelId(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId))
            {
                return false;
            }

            return modelId.StartsWith("deathrun_glacier_floe", StringComparison.OrdinalIgnoreCase);
        }

        public static GameObject CreateGlacierFloeTileInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            int variantIndex = 0,
            Vector3? localScale = null,
            bool addCollider = true)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            string modelId = GetGlacierFloeModelId(variantIndex);
            GameObject go = TryInstantiateModel(
                modelId,
                GlacierFloeTileTemplatePrefab,
                GlacierFloeTileEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                "Deathrun_GlacierFloe_" + (((variantIndex % 5) + 5) % 5),
                parent);

            if (go == null)
            {
                return null;
            }

            if (addCollider)
            {
                int pieceLayer = LayerMask.NameToLayer("piece");
                if (pieceLayer >= 0)
                {
                    go.layer = pieceLayer;
                }

                MeshFilter mf = go.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    MeshCollider mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mf.sharedMesh;
                    mc.convex = true;
                    mc.isTrigger = false;
                }
            }

            return go;
        }

        public static GameObject CreatePendulumAxeArchInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            // Strictly visual collider-free arch so runners sprint cleanly underneath with zero snagging.
            return TryInstantiateModel(
                PendulumAxeArchModelId,
                PendulumAxeArchTemplatePrefab,
                PendulumAxeArchEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                string.IsNullOrEmpty(instanceName) ? "Deathrun_PendulumAxeArch" : instanceName,
                parent);
        }

        public static GameObject CreateSiegeAegisPyreInstance(
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3? localScale = null,
            string instanceName = null)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            GameObject go = TryInstantiateModel(
                SiegeAegisPyreModelId,
                SiegeAegisPyreTemplatePrefab,
                SiegeAegisPyreEmissionColor,
                worldPos,
                worldRot,
                localScale ?? Vector3.one,
                string.IsNullOrEmpty(instanceName) ? "Deathrun_SiegeAegisPyre" : instanceName,
                parent);

            if (go == null)
            {
                return null;
            }

            var fireLightObj = new GameObject("Deathrun_SiegeAegisPyre_FireLight");
            fireLightObj.hideFlags = HideFlags.HideAndDontSave;
            fireLightObj.transform.SetParent(go.transform, false);
            fireLightObj.transform.localPosition = new Vector3(0f, 2.35f, 0f);
            Light fireLight = fireLightObj.AddComponent<Light>();
            fireLight.type = LightType.Point;
            fireLight.color = new Color(1.0f, 0.54f, 0.18f);
            fireLight.range = 14.5f;
            fireLight.intensity = 2.10f;
            fireLight.shadows = LightShadows.None;

            var aegisLightObj = new GameObject("Deathrun_SiegeAegisPyre_AegisLight");
            aegisLightObj.hideFlags = HideFlags.HideAndDontSave;
            aegisLightObj.transform.SetParent(go.transform, false);
            aegisLightObj.transform.localPosition = new Vector3(0f, 1.15f, 0f);
            Light aegisLight = aegisLightObj.AddComponent<Light>();
            aegisLight.type = LightType.Point;
            aegisLight.color = new Color(0.28f, 0.84f, 1.0f);
            aegisLight.range = 7.5f;
            aegisLight.intensity = 0.85f;
            aegisLight.shadows = LightShadows.None;

            SiegePyreFlickerLight flicker = go.AddComponent<SiegePyreFlickerLight>();
            flicker.Initialize(fireLight, aegisLight, 2.10f, 0.85f);

            return go;
        }

        public static GameObject TryInstantiateFrostObelisk(
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 localScale,
            string instanceName,
            Transform parent)
        {
            return CreateFrostObeliskInstance(parent, worldPos, worldRot, localScale, instanceName);
        }

        public static GameObject TryInstantiateLokiPedestal(
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 localScale,
            string instanceName,
            Transform parent)
        {
            return CreateLokiPedestalInstance(parent, worldPos, worldRot, localScale, instanceName);
        }

        public static GameObject TryInstantiateModel(
            string modelId,
            string templatePrefabName,
            Color emissionColor,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 localScale,
            string instanceName,
            Transform parent)
        {
            if (GUIManager.IsHeadless() || string.IsNullOrWhiteSpace(modelId))
            {
                return null;
            }

            CachedCustomModel cached = GetOrLoadModelAssets(modelId.Trim(), templatePrefabName, emissionColor);
            if (cached == null || cached.Mesh == null || cached.Material == null)
            {
                return null;
            }

            string resolvedName = string.IsNullOrWhiteSpace(instanceName) ? modelId : instanceName.Trim();
            var go = new GameObject(resolvedName);
            go.name = resolvedName;
            go.hideFlags = HideFlags.HideAndDontSave;

            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            go.transform.position = worldPos;
            go.transform.rotation = worldRot;
            go.transform.localScale = localScale;

            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = cached.Mesh;

            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = cached.Material;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;

            return go;
        }

        public static void DisposeAll()
        {
            if (GUIManager.IsHeadless())
            {
                ModelCache.Clear();
                return;
            }

            foreach (CachedCustomModel entry in ModelCache.Values)
            {
                if (entry == null)
                {
                    continue;
                }

                if (entry.Material != null)
                {
                    UnityEngine.Object.Destroy(entry.Material);
                }

                if (entry.AlbedoTex != null)
                {
                    UnityEngine.Object.Destroy(entry.AlbedoTex);
                }

                if (entry.NormalTex != null)
                {
                    UnityEngine.Object.Destroy(entry.NormalTex);
                }

                if (entry.EmissionTex != null)
                {
                    UnityEngine.Object.Destroy(entry.EmissionTex);
                }

                if (entry.Mesh != null)
                {
                    UnityEngine.Object.Destroy(entry.Mesh);
                }
            }

            ModelCache.Clear();
        }

        private static CachedCustomModel GetOrLoadModelAssets(
            string modelId,
            string templatePrefabName,
            Color emissionColor)
        {
            if (GUIManager.IsHeadless())
            {
                return null;
            }

            if (ModelCache.TryGetValue(modelId, out CachedCustomModel existing) &&
                existing != null &&
                existing.Mesh != null &&
                existing.Material != null)
            {
                return existing;
            }

            byte[] objBytes = ReadEmbeddedResourceBytes(modelId + ".obj");
            if (objBytes == null || objBytes.Length == 0)
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.CustomModel] Embedded OBJ '{modelId}.obj' not found.");
                return null;
            }

            string objText = Encoding.UTF8.GetString(objBytes);
            if (!TryParseObjData(objText, out ParsedObjMeshData parsed))
            {
                Jotunn.Logger.LogWarning($"[ValheimDeathrun.CustomModel] Failed to parse embedded OBJ '{modelId}.obj'.");
                return null;
            }

            Mesh mesh = BuildUnityMesh(parsed, modelId + "_Mesh");
            if (mesh == null)
            {
                return null;
            }

            bool isGlacierFloe = IsGlacierFloeModelId(modelId);
            Texture2D albedoTex = LoadEmbeddedTexture(modelId + "_albedo.png", linear: false);
            Texture2D normalTex = LoadEmbeddedTexture(modelId + "_normal.png", linear: true);
            // Skip pure-black _emission.png GPU textures on all 5 deathrun_glacier_floe* models
            Texture2D emissionTex = isGlacierFloe
                ? null
                : LoadEmbeddedTexture(modelId + "_emission.png", linear: false);

            Material mat = isGlacierFloe
                ? BuildGlacierIceMaterial(modelId, templatePrefabName, albedoTex, normalTex, emissionTex, emissionColor)
                : BuildClonedPieceMaterial(modelId, templatePrefabName, albedoTex, normalTex, emissionTex, emissionColor);

            if (mat == null)
            {
                if (albedoTex != null) UnityEngine.Object.Destroy(albedoTex);
                if (normalTex != null) UnityEngine.Object.Destroy(normalTex);
                if (emissionTex != null) UnityEngine.Object.Destroy(emissionTex);
                UnityEngine.Object.Destroy(mesh);
                return null;
            }

            var cached = new CachedCustomModel
            {
                Mesh = mesh,
                AlbedoTex = albedoTex,
                NormalTex = normalTex,
                EmissionTex = emissionTex,
                Material = mat
            };

            ModelCache[modelId] = cached;
            return cached;
        }

        private static Mesh BuildUnityMesh(ParsedObjMeshData parsed, string meshName)
        {
            if (parsed == null || parsed.VertexCount <= 0 || parsed.TriangleCount <= 0)
            {
                return null;
            }

            int vCount = parsed.VertexCount;
            var vertices = new Vector3[vCount];
            var uvs = new Vector2[vCount];
            Vector3[] normals = parsed.HasNormals ? new Vector3[vCount] : null;

            for (int i = 0; i < vCount; i++)
            {
                int p3 = i * 3;
                int p2 = i * 2;
                vertices[i] = new Vector3(parsed.Positions[p3], parsed.Positions[p3 + 1], parsed.Positions[p3 + 2]);
                uvs[i] = new Vector2(parsed.Uvs[p2], parsed.Uvs[p2 + 1]);
                if (normals != null)
                {
                    normals[i] = new Vector3(parsed.Normals[p3], parsed.Normals[p3 + 1], parsed.Normals[p3 + 2]);
                }
            }

            var mesh = new Mesh
            {
                name = meshName,
                hideFlags = HideFlags.HideAndDontSave
            };

            mesh.vertices = vertices;
            mesh.uv = uvs;
            if (normals != null)
            {
                mesh.normals = normals;
            }

            mesh.triangles = parsed.Triangles;

            if (normals == null)
            {
                mesh.RecalculateNormals();
            }

            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static Texture2D LoadEmbeddedTexture(string fileName, bool linear)
        {
            byte[] pngBytes = ReadEmbeddedResourceBytes(fileName);
            if (pngBytes == null || pngBytes.Length == 0)
            {
                return null;
            }

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: true, linear: linear)
            {
                name = fileName,
                hideFlags = HideFlags.HideAndDontSave
            };

            if (!ImageConversion.LoadImage(tex, pngBytes, markNonReadable: false))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }

            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        private static Material BuildGlacierIceMaterial(
            string modelId,
            string fallbackTemplatePrefabName,
            Texture2D albedoTex,
            Texture2D normalTex,
            Texture2D emissionTex,
            Color emissionColor)
        {
            Material donorIceMat = FindLiveValheimIceDonorMaterial();
            if (donorIceMat != null)
            {
                var iceMat = new Material(donorIceMat)
                {
                    name = modelId + "_NativeIceMat",
                    hideFlags = HideFlags.HideAndDontSave
                };

                string shaderName = iceMat.shader != null ? iceMat.shader.name : string.Empty;
                bool isTriplanarOrNativeGlacierShader =
                    shaderName.IndexOf("StaticRock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    shaderName.IndexOf("Triplanar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    shaderName.IndexOf("Ice", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    iceMat.HasProperty("_MossTex") ||
                    iceMat.HasProperty("_TopTex");

                bool isStandardUvPieceShader =
                    shaderName.IndexOf("Custom/Piece", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    !isTriplanarOrNativeGlacierShader;

                if (isStandardUvPieceShader)
                {
                    ApplyGlacierUvPbrProperties(iceMat, albedoTex, normalTex, emissionTex, emissionColor);
                }
                else
                {
                    // Preserve Valheim's real native translucent / triplanar glacier shader while gently
                    // tinting pale arctic cyan-white so the floes match Deep North icebergs.
                    if (iceMat.HasProperty("_Color"))
                    {
                        iceMat.SetColor("_Color", GlacierIceArcticTint);
                    }

                    if (iceMat.HasProperty("_MossColor"))
                    {
                        iceMat.SetColor("_MossColor", GlacierIceFrostTopTint);
                    }

                    if (iceMat.HasProperty("_Glossiness"))
                    {
                        iceMat.SetFloat("_Glossiness", Mathf.Max(iceMat.GetFloat("_Glossiness"), 0.65f));
                    }
                }

                return iceMat;
            }

            // Fallback to Custom/Piece with glossy frosty-top / turquoise-cliff Blender PBR textures
            Material fallbackMat = BuildClonedPieceMaterial(
                modelId,
                fallbackTemplatePrefabName,
                albedoTex,
                normalTex,
                emissionTex,
                emissionColor);

            if (fallbackMat != null)
            {
                ApplyGlacierUvPbrProperties(fallbackMat, albedoTex, normalTex, emissionTex, emissionColor);
            }

            return fallbackMat;
        }

        private static void ApplyGlacierUvPbrProperties(
            Material mat,
            Texture2D albedoTex,
            Texture2D normalTex,
            Texture2D emissionTex,
            Color emissionColor)
        {
            if (mat == null)
            {
                return;
            }

            if (albedoTex != null && mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", albedoTex);
                mat.SetTextureScale("_MainTex", Vector2.one);
                mat.SetTextureOffset("_MainTex", Vector2.zero);
            }

            if (mat.HasProperty("_MainTex_ST"))
            {
                mat.SetVector("_MainTex_ST", IdentityMainTexSt);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", GlacierIceArcticTint);
            }

            if (mat.HasProperty("_MetalTex"))
            {
                mat.SetTexture("_MetalTex", null);
            }

            if (mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", null);
            }

            if (mat.HasProperty("_Metallic"))
            {
                mat.SetFloat("_Metallic", 0.08f);
            }

            if (mat.HasProperty("_Glossiness"))
            {
                mat.SetFloat("_Glossiness", 0.68f);
            }

            if (normalTex != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_BumpScale"))
            {
                mat.SetFloat("_BumpScale", 1.35f);
            }

            if (mat.HasProperty("_RippleDistance"))
            {
                mat.SetFloat("_RippleDistance", 0f);
            }

            if (mat.HasProperty("_ValueNoise"))
            {
                mat.SetFloat("_ValueNoise", 0f);
            }

            if (emissionTex != null)
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", emissionTex);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", emissionColor);
                }

                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", null);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", Color.black);
                }

                mat.DisableKeyword("_EMISSION");
            }
        }

        private static Material FindLiveValheimIceDonorMaterial()
        {
            if (ZNetScene.instance == null)
            {
                return null;
            }

            for (int i = 0; i < NativeValheimIceDonorPrefabs.Length; i++)
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(NativeValheimIceDonorPrefabs[i]);
                if (prefab == null)
                {
                    continue;
                }

                MeshRenderer[] renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                {
                    MeshRenderer mr = renderers[r];
                    if (mr == null)
                    {
                        continue;
                    }

                    Material[] mats = mr.sharedMaterials;
                    if (mats == null)
                    {
                        continue;
                    }

                    for (int m = 0; m < mats.Length; m++)
                    {
                        Material candidate = mats[m];
                        if (candidate != null && candidate.shader != null)
                        {
                            return candidate;
                        }
                    }
                }
            }

            return null;
        }

        private static Material BuildClonedPieceMaterial(
            string modelId,
            string templatePrefabName,
            Texture2D albedoTex,
            Texture2D normalTex,
            Texture2D emissionTex,
            Color emissionColor)
        {
            Material sourceMat = FindLiveValheimPieceMaterial(templatePrefabName);
            Material mat;
            if (sourceMat != null)
            {
                mat = new Material(sourceMat);
            }
            else
            {
                Shader fallbackShader =
                    Shader.Find("Custom/Piece") ??
                    Shader.Find("Standard") ??
                    Shader.Find("Sprites/Default");
                if (fallbackShader == null)
                {
                    return null;
                }

                mat = new Material(fallbackShader);
            }

            mat.name = modelId + "_Mat";
            mat.hideFlags = HideFlags.HideAndDontSave;

            if (albedoTex != null && mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", albedoTex);
                mat.SetTextureScale("_MainTex", Vector2.one);
                mat.SetTextureOffset("_MainTex", Vector2.zero);
            }

            if (mat.HasProperty("_MainTex_ST"))
            {
                mat.SetVector("_MainTex_ST", IdentityMainTexSt);
            }

            if (mat.HasProperty("_MetalTex"))
            {
                mat.SetTexture("_MetalTex", null);
            }

            if (mat.HasProperty("_MetallicGlossMap"))
            {
                mat.SetTexture("_MetallicGlossMap", null);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", Color.white);
            }

            if (normalTex != null && mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (mat.HasProperty("_BumpScale"))
            {
                mat.SetFloat("_BumpScale", 1.35f);
            }

            if (mat.HasProperty("_RippleDistance"))
            {
                mat.SetFloat("_RippleDistance", 0f);
            }

            if (mat.HasProperty("_ValueNoise"))
            {
                mat.SetFloat("_ValueNoise", 0f);
            }

            if (emissionTex != null)
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", emissionTex);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", emissionColor);
                }

                mat.EnableKeyword("_EMISSION");
            }
            else
            {
                if (mat.HasProperty("_EmissionMap"))
                {
                    mat.SetTexture("_EmissionMap", null);
                }

                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.SetColor("_EmissionColor", Color.black);
                }

                mat.DisableKeyword("_EMISSION");
            }
            return mat;
        }

        private static Material FindLiveValheimPieceMaterial(string templatePrefabName)
        {
            if (ZNetScene.instance == null || string.IsNullOrWhiteSpace(templatePrefabName))
            {
                return null;
            }

            GameObject prefab = ZNetScene.instance.GetPrefab(templatePrefabName);
            if (prefab == null)
            {
                return null;
            }

            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            Material fallback = null;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer rend = renderers[i];
                if (rend == null)
                {
                    continue;
                }

                Material[] mats = rend.sharedMaterials;
                if (mats == null)
                {
                    continue;
                }

                for (int m = 0; m < mats.Length; m++)
                {
                    Material candidate = mats[m];
                    if (candidate == null)
                    {
                        continue;
                    }

                    if (candidate.shader != null &&
                        candidate.shader.name.IndexOf("Custom/Piece", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return candidate;
                    }

                    if (fallback == null)
                    {
                        fallback = candidate;
                    }
                }
            }

            return fallback;
        }

        internal static byte[] ReadEmbeddedResourceBytes(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return null;
            }

            Assembly asm = typeof(DeathrunCustomModelBuilder).Assembly;
            string[] names = asm.GetManifestResourceNames();
            string suffix = "." + fileName;

            for (int i = 0; i < names.Length; i++)
            {
                string resName = names[i];
                if (resName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(resName, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    using (Stream stream = asm.GetManifestResourceStream(resName))
                    {
                        if (stream == null)
                        {
                            return null;
                        }

                        using (var ms = new MemoryStream())
                        {
                            stream.CopyTo(ms);
                            return ms.ToArray();
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Pure-C# OBJ parser preserving exact Unity Left-Handed vertex coordinates and
        /// exact triangle winding order (no X-negation, no triangle reversal), welding (v, vt, vn) tuples.
        /// </summary>
        internal static bool TryParseObjData(string objText, out ParsedObjMeshData result)
        {
            result = null;
            if (string.IsNullOrWhiteSpace(objText))
            {
                return false;
            }

            var rawPos = new List<float>(1024);
            var rawUv = new List<float>(256);
            var rawNorm = new List<float>(1024);

            var outPos = new List<float>(1024);
            var outUv = new List<float>(512);
            var outNorm = new List<float>(1024);
            var outTris = new List<int>(2048);
            var weldMap = new Dictionary<ObjVertexTuple, int>(512);
            var faceVerts = new List<int>(8);

            bool anyNormalAssigned = false;
            bool anyNormalMissing = false;

            using (var reader = new StringReader(objText))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int len = line.Length;
                    int start = 0;
                    while (start < len && char.IsWhiteSpace(line[start]))
                    {
                        start++;
                    }

                    if (start >= len || line[start] == '#')
                    {
                        continue;
                    }

                    string trimmed = start > 0 ? line.Substring(start) : line;
                    if (trimmed.StartsWith("v ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 4 &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
                            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                        {
                            // Unity Left-Handed verbatim — do NOT negate X!
                            rawPos.Add(x);
                            rawPos.Add(y);
                            rawPos.Add(z);
                        }
                    }
                    else if (trimmed.StartsWith("vt ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 3 &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float u) &&
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                        {
                            rawUv.Add(u);
                            rawUv.Add(v);
                        }
                    }
                    else if (trimmed.StartsWith("vn ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 4 &&
                            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float nx) &&
                            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float ny) &&
                            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float nz))
                        {
                            // Unity Left-Handed verbatim — do NOT negate X!
                            rawNorm.Add(nx);
                            rawNorm.Add(ny);
                            rawNorm.Add(nz);
                        }
                    }
                    else if (trimmed.StartsWith("f ", StringComparison.Ordinal))
                    {
                        string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 4)
                        {
                            continue;
                        }

                        faceVerts.Clear();
                        int posCount = rawPos.Count / 3;
                        int uvCount = rawUv.Count / 2;
                        int normCount = rawNorm.Count / 3;

                        for (int i = 1; i < parts.Length; i++)
                        {
                            if (!TryParseFaceVertexToken(parts[i], posCount, uvCount, normCount, out ObjVertexTuple tuple))
                            {
                                continue;
                            }

                            if (!weldMap.TryGetValue(tuple, out int weldedIndex))
                            {
                                weldedIndex = outPos.Count / 3;
                                weldMap[tuple] = weldedIndex;

                                int p3 = tuple.V * 3;
                                outPos.Add(rawPos[p3]);
                                outPos.Add(rawPos[p3 + 1]);
                                outPos.Add(rawPos[p3 + 2]);

                                if (tuple.Vt >= 0)
                                {
                                    int t2 = tuple.Vt * 2;
                                    outUv.Add(rawUv[t2]);
                                    outUv.Add(rawUv[t2 + 1]);
                                }
                                else
                                {
                                    outUv.Add(0f);
                                    outUv.Add(0f);
                                }

                                if (tuple.Vn >= 0)
                                {
                                    int n3 = tuple.Vn * 3;
                                    outNorm.Add(rawNorm[n3]);
                                    outNorm.Add(rawNorm[n3 + 1]);
                                    outNorm.Add(rawNorm[n3 + 2]);
                                    anyNormalAssigned = true;
                                }
                                else
                                {
                                    outNorm.Add(0f);
                                    outNorm.Add(1f);
                                    outNorm.Add(0f);
                                    anyNormalMissing = true;
                                }
                            }

                            faceVerts.Add(weldedIndex);
                        }

                        // Preserve exact (i0, i1, i2) winding verbatim — do NOT reverse triangle order!
                        for (int k = 2; k < faceVerts.Count; k++)
                        {
                            outTris.Add(faceVerts[0]);
                            outTris.Add(faceVerts[k - 1]);
                            outTris.Add(faceVerts[k]);
                        }
                    }
                }
            }

            if (outPos.Count == 0 || outTris.Count == 0)
            {
                return false;
            }

            result = new ParsedObjMeshData
            {
                Positions = outPos.ToArray(),
                Uvs = outUv.ToArray(),
                Normals = outNorm.ToArray(),
                Triangles = outTris.ToArray(),
                HasNormals = anyNormalAssigned && !anyNormalMissing
            };
            return true;
        }

        private static bool TryParseFaceVertexToken(
            string token,
            int posCount,
            int uvCount,
            int normCount,
            out ObjVertexTuple tuple)
        {
            tuple = default;
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }

            string[] segs = token.Split('/');
            if (!TryResolveObjIndex(segs[0], posCount, out int vIdx))
            {
                return false;
            }

            int vtIdx = -1;
            if (segs.Length >= 2 && !string.IsNullOrEmpty(segs[1]))
            {
                if (!TryResolveObjIndex(segs[1], uvCount, out vtIdx))
                {
                    vtIdx = -1;
                }
            }

            int vnIdx = -1;
            if (segs.Length >= 3 && !string.IsNullOrEmpty(segs[2]))
            {
                if (!TryResolveObjIndex(segs[2], normCount, out vnIdx))
                {
                    vnIdx = -1;
                }
            }

            tuple = new ObjVertexTuple(vIdx, vtIdx, vnIdx);
            return true;
        }

        private static bool TryResolveObjIndex(string raw, int count, out int zeroBasedIndex)
        {
            zeroBasedIndex = -1;
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed == 0)
            {
                return false;
            }

            int idx = parsed > 0 ? (parsed - 1) : (count + parsed);
            if (idx < 0 || idx >= count)
            {
                return false;
            }

            zeroBasedIndex = idx;
            return true;
        }
    }
}
