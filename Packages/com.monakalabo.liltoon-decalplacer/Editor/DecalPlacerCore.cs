using System.IO;
using UnityEditor;
using UnityEngine;

namespace MonakaLabo.DecalPlacer
{
    /// <summary>Bake + save + write to the material, without any UI (used by the window and by tests).</summary>
    public static class DecalPlacerCore
    {
        public const string FallbackFolder = "Assets/lilToonDecalPlacer";

        public static string DefaultBasePath(Material mat, DecalSlot slot)
        {
            string matPath = AssetDatabase.GetAssetPath(mat);
            string folder = !string.IsNullOrEmpty(matPath) && matPath.StartsWith("Assets/") ? Path.GetDirectoryName(matPath).Replace('\\', '/') : FallbackFolder;
            string name = string.Join("_", (mat.name + "_" + slot.Ordinal + "_Decal").Split(Path.GetInvalidFileNameChars()));
            return folder + "/" + name;
        }

        /// <summary>Bakes the decal at full resolution. Returns null if the decal does not touch the mesh.</summary>
        public static Texture2D BakeTexture(DecalTarget t, DecalPlacement p, out BakePlan plan)
        {
            plan = default;
            if(p.source == null || !DecalBaker.Plan(t, p, out plan)) return null;
            var rt = DecalBaker.CreateTarget(plan.width, plan.height);
            var cov = DecalBaker.CreateCoverageTarget(plan.width, plan.height);
            try
            {
                DecalBaker.Render(t, plan, p.source, p.uvChannel, rt, cov);
                return DecalBaker.ReadBack(rt, cov);
            }
            finally
            {
                rt.Release();
                Object.DestroyImmediate(rt);
                cov.Release();
                Object.DestroyImmediate(cov);
            }
        }

        /// <summary>
        /// Bakes, saves "basePath.png" (+ "basePath.asset" for re-editing) and sets the Main Color layer of the material.
        /// Returns the saved placement asset, or null when nothing was baked.
        /// </summary>
        public static DecalPlacement Apply(DecalTarget t, DecalPlacement p, string basePath = null)
        {
            var mat = t.Renderer.sharedMaterials.Length > t.MaterialIndex ? t.Renderer.sharedMaterials[t.MaterialIndex] : null;
            var slot = DecalSlot.Get(mat, p.slot);
            if(mat == null || slot == null) { Debug.LogError("[lilToonDecalPlacer] Main Color " + p.slot + " がマテリアルにありません"); return null; }

            var baked = BakeTexture(t, p, out var plan);
            if(baked == null) { Debug.LogWarning("[lilToonDecalPlacer] デカールがメッシュに重なっていません"); return null; }

            if(string.IsNullOrEmpty(basePath))
            {
                string existing = p.output != null ? AssetDatabase.GetAssetPath(p.output) : null;
                basePath = !string.IsNullOrEmpty(existing) && existing.StartsWith("Assets/") ? existing.Substring(0, existing.Length - Path.GetExtension(existing).Length) : DefaultBasePath(mat, slot);
            }
            var tex = DecalBaker.SavePng(baked, basePath + ".png");
            Object.DestroyImmediate(baked);

            Undo.RecordObject(mat, "Apply Decal");
            slot.Apply(mat, tex, plan.ST, plan.angle, p.color, p.uvChannel);
            EditorUtility.SetDirty(mat);

            p.mesh = t.SharedMesh;
            p.materialIndex = t.MaterialIndex;
            p.output = tex;

            DecalPlacement asset;
            if(AssetDatabase.Contains(p)) { asset = p; EditorUtility.SetDirty(asset); }
            else
            {
                string assetPath = basePath + ".asset";
                asset = AssetDatabase.LoadAssetAtPath<DecalPlacement>(assetPath);
                if(asset == null)
                {
                    asset = ScriptableObject.CreateInstance<DecalPlacement>();
                    asset.CopyFrom(p);
                    AssetDatabase.CreateAsset(asset, assetPath);
                }
                else { asset.CopyFrom(p); EditorUtility.SetDirty(asset); }
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[lilToonDecalPlacer] " + mat.name + " の " + slot.Label + " にデカールを貼りました: " + AssetDatabase.GetAssetPath(tex));
            return asset;
        }
    }
}
