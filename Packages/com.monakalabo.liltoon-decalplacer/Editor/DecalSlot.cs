using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MonakaLabo.DecalPlacer
{
    /// <summary>
    /// One Main Color layer of lilToon (2nd / 3rd) or lilToonExMain (4th and later).
    /// Only property names are used, so there is no compile-time dependency on lilToon or lilToonExMain.
    /// </summary>
    public sealed class DecalSlot
    {
        public readonly string Ordinal;   // "2nd", "4th", ...
        public readonly int Number;

        private DecalSlot(int n) { Number = n; Ordinal = MakeOrdinal(n); }

        public static string MakeOrdinal(int n)
        {
            int m100 = n % 100;
            if(m100 >= 11 && m100 <= 13) return n + "th";
            switch(n % 10)
            {
                case 1: return n + "st";
                case 2: return n + "nd";
                case 3: return n + "rd";
                default: return n + "th";
            }
        }

        public bool IsExMain => Number >= 4;
        public string Label => "Main Color " + Ordinal;
        public string UseTex => "_UseMain" + Ordinal + "Tex";
        public string Color => "_Color" + Ordinal;
        public string Tex => "_Main" + Ordinal + "Tex";
        public string TexST => Tex + "_ST";
        public string Angle => Tex + "Angle";
        public string ScrollRotate => Tex + "_ScrollRotate";
        public string UVMode => Tex + "_UVMode";
        public string Cull => Tex + "_Cull";
        public string IsDecal => Tex + "IsDecal";
        public string IsLeftOnly => Tex + "IsLeftOnly";
        public string IsRightOnly => Tex + "IsRightOnly";
        public string ShouldCopy => Tex + "ShouldCopy";
        public string ShouldFlipMirror => Tex + "ShouldFlipMirror";
        public string ShouldFlipCopy => Tex + "ShouldFlipCopy";
        public string IsMSDF => Tex + "IsMSDF";
        public string DecalAnimation => Tex + "DecalAnimation";
        public string DecalSubParam => Tex + "DecalSubParam";
        public string Keyword => "LTE_LAYER_" + Ordinal.ToUpperInvariant();

        public static bool IsSupported(Material m)
        {
            return m != null && m.shader != null && (m.HasProperty("_UseMain2ndTex") || m.HasProperty("_UseMain4thTex"));
        }

        /// <summary>Layers this material has: 2nd/3rd on lilToon, plus 4th... on lilToonExMain.</summary>
        public static List<DecalSlot> Find(Material m)
        {
            var list = new List<DecalSlot>();
            if(m == null) return list;
            for(int n = 2; n < 100; n++)
            {
                var s = new DecalSlot(n);
                if(m.HasProperty(s.UseTex)) list.Add(s);
                else if(n >= 4) break;
            }
            return list;
        }

        public static DecalSlot Get(Material m, string ordinal)
        {
            foreach(var s in Find(m)) if(s.Ordinal == ordinal) return s;
            return null;
        }

        public bool InUse(Material m) { return m.HasProperty(UseTex) && m.GetFloat(UseTex) > 0.5f; }

        /// <summary>Writes the decal settings into the material (record Undo before calling).</summary>
        public void Apply(Material m, Texture tex, Vector4 st, float angle, Color color, int uvMode)
        {
            m.SetFloat(UseTex, 1f);
            m.SetColor(Color, color);
            m.SetTexture(Tex, tex);
            m.SetTextureScale(Tex, new Vector2(st.x, st.y));
            m.SetTextureOffset(Tex, new Vector2(st.z, st.w));
            SetDecalParams((n, v) => { if(m.HasProperty(n)) m.SetFloat(n, v); }, (n, v) => { if(m.HasProperty(n)) m.SetVector(n, v); }, angle, uvMode);
            SetKeyword(m, true);
            SetupMulti(m);
        }

        /// <summary>Same settings for a temporary preview on one renderer.</summary>
        public void ApplyPreview(MaterialPropertyBlock mpb, Texture tex, Vector4 st, float angle, Color color, int uvMode)
        {
            mpb.SetFloat(UseTex, 1f);
            mpb.SetColor(Color, color);
            mpb.SetTexture(Tex, tex);
            mpb.SetVector(TexST, st);
            SetDecalParams((n, v) => mpb.SetFloat(n, v), (n, v) => mpb.SetVector(n, v), angle, uvMode);
        }

        private void SetDecalParams(Action<string, float> f, Action<string, Vector4> v, float angle, int uvMode)
        {
            f(Angle, angle);
            f(UVMode, uvMode);
            f(IsDecal, 1f);
            f(IsLeftOnly, 0f);
            f(IsRightOnly, 0f);
            f(ShouldCopy, 0f);
            f(ShouldFlipMirror, 0f);
            f(ShouldFlipCopy, 0f);
            f(IsMSDF, 0f);
            v(ScrollRotate, Vector4.zero);
            v(DecalAnimation, new Vector4(1, 1, 1, 30));
            v(DecalSubParam, new Vector4(1, 1, 0, 1));
        }

        /// <summary>lilToonExMain compiles each layer only when its keyword is on.</summary>
        public void SetKeyword(Material m, bool on)
        {
            if(!IsExMain || m.shader == null) return;
            var kw = m.shader.keywordSpace.FindKeyword(Keyword);
            if(kw.isValid) m.SetKeyword(kw, on);
        }

        public bool GetKeyword(Material m)
        {
            if(!IsExMain || m.shader == null) return true;
            var kw = m.shader.keywordSpace.FindKeyword(Keyword);
            return !kw.isValid || m.IsKeywordEnabled(kw);
        }

        /// <summary>lilToonMulti drives features by keywords; let lilToon set them up if it is there.</summary>
        private static void SetupMulti(Material m)
        {
            if(m.shader == null || !m.shader.name.Contains("Multi")) return;
            var t = Type.GetType("lilToon.lilMaterialUtils, lilToon.Editor");
            var mi = t?.GetMethod("SetupMultiMaterial", new[] { typeof(Material) });
            try { mi?.Invoke(null, new object[] { m }); } catch(Exception e) { Debug.LogWarning("[lilToonDecalPlacer] SetupMultiMaterial: " + e.Message); }
        }
    }
}
