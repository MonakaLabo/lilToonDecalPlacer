using System;
using System.Reflection;
using UnityEngine;

namespace MonakaLabo.DecalPlacer
{
    /// <summary>
    /// NDMF preview (Modular Avatar, AAO, TexTransTool ...) hides the original renderer in the Scene view and draws a
    /// proxy copy instead, so a MaterialPropertyBlock on the original does not show. This finds that proxy (through
    /// NDMF's public API, by reflection, so NDMF stays optional) and mirrors the preview block onto it.
    /// </summary>
    internal sealed class PreviewProxy
    {
        private static readonly MethodInfo GetOriginal =
            Type.GetType("nadena.dev.ndmf.preview.NDMFPreview, nadena.dev.ndmf")
                ?.GetMethod("GetOriginalObjectForProxy", BindingFlags.Public | BindingFlags.Static);

        public static bool Available => GetOriginal != null;

        private Renderer original;
        private int materialIndex;
        private MaterialPropertyBlock block;
        private Renderer proxy;
        private MaterialPropertyBlock proxyOriginalBlock;
        private double nextScan;

        public void Set(Renderer original, int materialIndex, MaterialPropertyBlock block)
        {
            if(this.original != original || this.materialIndex != materialIndex) Clear();
            this.original = original;
            this.materialIndex = materialIndex;
            this.block = block;
            if(GetOriginal == null) return;
            if(block != null) Camera.onPreCull -= OnPreCull;
            if(block != null) Camera.onPreCull += OnPreCull;
            nextScan = 0;
            Apply();
        }

        public void Clear()
        {
            Camera.onPreCull -= OnPreCull;
            Restore();
            proxy = null;
            original = null;
            block = null;
        }

        private void OnPreCull(Camera cam) => Apply();

        private void Apply()
        {
            if(original == null || block == null) return;
            if(!IsProxyOfOriginal(proxy))
            {
                Restore();
                proxy = null;
                double now = UnityEditor.EditorApplication.timeSinceStartup;
                if(now < nextScan) return;
                nextScan = now + 0.5;
                foreach(var r in Resources.FindObjectsOfTypeAll(original.GetType()))
                {
                    var c = r as Renderer;
                    if(c == null || c == original || c.gameObject.scene == original.gameObject.scene) continue;
                    if(!IsProxyOfOriginal(c)) continue;
                    proxy = c;
                    proxyOriginalBlock = new MaterialPropertyBlock();
                    proxy.GetPropertyBlock(proxyOriginalBlock, materialIndex);
                    break;
                }
                if(proxy == null) return;
            }
            if(materialIndex < proxy.sharedMaterials.Length) proxy.SetPropertyBlock(block, materialIndex);
        }

        private bool IsProxyOfOriginal(Renderer r)
        {
            if(r == null || original == null || GetOriginal == null) return false;
            try { return (GetOriginal.Invoke(null, new object[] { r.gameObject }) as GameObject) == original.gameObject; }
            catch { return false; }
        }

        private void Restore()
        {
            if(proxy != null && materialIndex < proxy.sharedMaterials.Length)
            {
                if(proxyOriginalBlock == null || proxyOriginalBlock.isEmpty) proxy.SetPropertyBlock(null, materialIndex);
                else proxy.SetPropertyBlock(proxyOriginalBlock, materialIndex);
            }
            proxyOriginalBlock = null;
        }
    }
}
