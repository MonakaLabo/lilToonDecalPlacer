using UnityEngine;

namespace MonakaLabo.DecalPlacer
{
    /// <summary>
    /// Everything needed to re-bake one decal. Saved next to the baked texture so the decal can be edited again.
    /// The anchor is stored as a point on the mesh (triangle + barycentric), so it follows pose / transform changes.
    /// </summary>
    public class DecalPlacement : ScriptableObject
    {
        [Tooltip("貼りたい元画像")]
        public Texture2D source;

        [Tooltip("貼り付け先のメッシュ(確認用)")]
        public Mesh mesh;

        [Tooltip("Rendererのマテリアル番号(= サブメッシュ)")]
        public int materialIndex;

        [Tooltip("Main Colorの枠 (2nd, 3rd, 4th ...)")]
        public string slot = "2nd";

        [Tooltip("中心点のある三角形(サブメッシュ内の番号)")]
        public int triangle = -1;

        [Tooltip("中心点の三角形内での位置")]
        public Vector3 barycentric = new Vector3(1f / 3f, 1f / 3f, 1f / 3f);

        [Tooltip("回転(度)。0のとき、デカールの上がUVの上方向")]
        public float rotation;

        [Tooltip("幅と高さ(m)")]
        public Vector2 size = new Vector2(0.1f, 0.1f);

        [Tooltip("XとYの拡大率をリンクする")]
        public bool linkScale = true;

        [Tooltip("表面から前後どこまでの範囲に貼るか(m)")]
        public float depth = 0.05f;

        [Tooltip("この角度より裏を向いた面には貼らない(度)")]
        [Range(0f, 180f)] public float angleLimit = 90f;

        [Tooltip("UVチャンネル (0-3)")]
        [Range(0, 3)] public int uvChannel;

        [Tooltip("出力テクスチャの長辺(px)。0 = 自動(どこも縮めない大きさを、元画像の大きさに収める)")]
        public int resolution = 0;

        [Tooltip("同じ場所に重なった別のUVの島(頬染めや影のレイヤーなど)には焼かない")]
        public bool skipStackedIslands = true;

        [Tooltip("枠の色(_ColorNth)")]
        public Color color = Color.white;

        [Tooltip("焼いたテクスチャ")]
        public Texture2D output;

        public bool HasAnchor => triangle >= 0;

        public void CopyFrom(DecalPlacement o)
        {
            source = o.source; mesh = o.mesh; materialIndex = o.materialIndex; slot = o.slot;
            triangle = o.triangle; barycentric = o.barycentric; rotation = o.rotation; size = o.size;
            linkScale = o.linkScale; depth = o.depth; angleLimit = o.angleLimit; uvChannel = o.uvChannel;
            resolution = o.resolution; skipStackedIslands = o.skipStackedIslands; color = o.color; output = o.output;
        }
    }
}
