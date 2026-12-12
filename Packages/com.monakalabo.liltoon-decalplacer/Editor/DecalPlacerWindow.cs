using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MonakaLabo.DecalPlacer
{
    public class DecalPlacerWindow : EditorWindow
    {
        private static readonly int[] Resolutions = { 0, 256, 512, 1024, 2048, 4096 };
        private const int PreviewMaxResolution = 1024;

        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private int materialIndex;
        [SerializeField] private DecalPlacement linkedAsset;
        private DecalPlacement work;
        private DecalTarget target;
        private bool editing;
        private Vector2 scroll;

        // Preview state
        private RenderTexture previewRT;
        private MaterialPropertyBlock originalBlock;
        private bool previewApplied;
        private Material keywordMaterial;
        private DecalSlot keywordSlot;
        private bool keywordOriginal;
        private int dragControl = -1;
        private Vector2Int plannedSize;
        private float plannedDetail = 1f;
        private float plannedAngle;
        private int plannedDropped;

        [MenuItem("Tools/MonakaLabo/lilToonDecalPlacer")]
        public static DecalPlacerWindow Open()
        {
            var w = GetWindow<DecalPlacerWindow>("Decal Placer");
            w.minSize = new Vector2(340, 420);
            w.PickFromSelection();
            return w;
        }

        [MenuItem("Assets/MonakaLabo/Place decal (lilToonDecalPlacer)", false, 1101)]
        private static void OpenFromAssets() { Open(); }

        [MenuItem("Assets/MonakaLabo/Place decal (lilToonDecalPlacer)", true)]
        private static bool OpenFromAssetsValidate()
        {
            return Selection.activeObject is DecalPlacement || Selection.activeObject is Material m && DecalSlot.IsSupported(m);
        }

        [MenuItem("CONTEXT/Renderer/Place decal (lilToonDecalPlacer)")]
        private static void OpenFromRenderer(MenuCommand cmd)
        {
            var w = Open();
            w.SetRenderer(cmd.context as Renderer, -1);
        }

        private void OnEnable()
        {
            work = CreateInstance<DecalPlacement>();
            work.hideFlags = HideFlags.DontSave;
            if(linkedAsset != null) work.CopyFrom(linkedAsset);
            SceneView.duringSceneGui += OnSceneGUI;
            Undo.undoRedoPerformed += OnUndoRedo;
            if(targetRenderer != null) SetRenderer(targetRenderer, materialIndex);
        }

        private void OnDisable()
        {
            StopEditing();
            SceneView.duringSceneGui -= OnSceneGUI;
            Undo.undoRedoPerformed -= OnUndoRedo;
            target?.Dispose(); target = null;
            if(previewRT != null) { previewRT.Release(); DestroyImmediate(previewRT); }
            if(work != null) DestroyImmediate(work);
        }

        private void OnSelectionChange()
        {
            if(editing) return;
            PickFromSelection();
            Repaint();
        }

        private void OnUndoRedo() { UpdatePreview(); Repaint(); }

        //------------------------------------------------------------------------------------------------------------------
        // Target selection

        private void PickFromSelection()
        {
            var obj = Selection.activeObject;
            if(obj is DecalPlacement dp) { LoadAsset(dp); return; }
            if(Selection.activeGameObject != null && Selection.activeGameObject.TryGetComponent<Renderer>(out var r) && DecalTarget.GetSharedMesh(r) != null)
            {
                SetRenderer(r, -1);
                return;
            }
            if(obj is Material mat && DecalSlot.IsSupported(mat))
            {
                foreach(var rr in FindRenderers(m => m == mat))
                {
                    int idx = System.Array.IndexOf(rr.sharedMaterials, mat);
                    SetRenderer(rr, idx);
                    return;
                }
            }
        }

        private static IEnumerable<Renderer> FindRenderers(System.Func<Material, bool> match)
        {
            return FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(r => DecalTarget.GetSharedMesh(r) != null && r.sharedMaterials.Any(m => m != null && match(m)));
        }

        private void LoadAsset(DecalPlacement asset)
        {
            linkedAsset = asset;
            work.CopyFrom(asset);
            Renderer r = null;
            if(targetRenderer != null && DecalTarget.GetSharedMesh(targetRenderer) == asset.mesh) r = targetRenderer;
            if(r == null && asset.mesh != null)
                r = FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(x => DecalTarget.GetSharedMesh(x) == asset.mesh);
            if(r != null) SetRenderer(r, asset.materialIndex, keepWork: true);
        }

        private void SetRenderer(Renderer r, int matIndex, bool keepWork = false)
        {
            bool wasEditing = editing;
            if(r != targetRenderer || matIndex != materialIndex) StopEditing();
            targetRenderer = r;
            target?.Dispose(); target = null;
            if(r == null) return;
            var mats = r.sharedMaterials;
            if(matIndex < 0 || matIndex >= mats.Length || !DecalSlot.IsSupported(mats[matIndex]))
                matIndex = System.Array.FindIndex(mats, DecalSlot.IsSupported);
            materialIndex = Mathf.Max(0, matIndex);
            target = DecalTarget.Create(r, materialIndex);
            if(!keepWork)
            {
                if(work.mesh != target?.SharedMesh) { work.triangle = -1; linkedAsset = null; }
                work.mesh = target?.SharedMesh;
                work.materialIndex = materialIndex;
                EnsureSlot();
                if(target != null && work.size == new Vector2(0.1f, 0.1f)) AutoSize();
            }
            if(wasEditing && r == targetRenderer) StartEditing();
        }

        private Material CurrentMaterial
        {
            get
            {
                if(targetRenderer == null) return null;
                var mats = targetRenderer.sharedMaterials;
                return materialIndex >= 0 && materialIndex < mats.Length ? mats[materialIndex] : null;
            }
        }

        private void EnsureSlot()
        {
            var slots = DecalSlot.Find(CurrentMaterial);
            if(slots.Count == 0) return;
            if(slots.Any(s => s.Ordinal == work.slot)) return;
            var free = slots.FirstOrDefault(s => !s.InUse(CurrentMaterial));
            work.slot = (free ?? slots[0]).Ordinal;
        }

        private void AutoSize()
        {
            var b = targetRenderer.bounds;
            float s = Mathf.Max(0.01f, Mathf.Min(b.size.x, b.size.y, b.size.z) * 0.25f);
            work.size = new Vector2(s, s);
            work.depth = s * 0.5f;
        }

        //------------------------------------------------------------------------------------------------------------------
        // GUI

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUI.BeginChangeCheck();
            var newAsset = (DecalPlacement)EditorGUILayout.ObjectField(new GUIContent("設定ファイル", "保存したデカールを読み込んで再編集します"), linkedAsset, typeof(DecalPlacement), false);
            if(EditorGUI.EndChangeCheck())
            {
                if(newAsset != null) LoadAsset(newAsset); else linkedAsset = null;
                UpdatePreview();
            }

            EditorGUILayout.Space();
            EditorGUI.BeginChangeCheck();
            var r = (Renderer)EditorGUILayout.ObjectField("Renderer", targetRenderer, typeof(Renderer), true);
            if(EditorGUI.EndChangeCheck()) SetRenderer(r, -1);

            if(targetRenderer == null)
            {
                EditorGUILayout.HelpBox("デカールを貼るRenderer(またはlilToon / lilToonExMainのマテリアル)を選択してください。", MessageType.Info);
                EditorGUILayout.EndScrollView();
                return;
            }
            if(target == null)
            {
                EditorGUILayout.HelpBox("MeshRenderer / SkinnedMeshRendererのみ対応しています。", MessageType.Warning);
                EditorGUILayout.EndScrollView();
                return;
            }

            var mats = targetRenderer.sharedMaterials;
            var matLabels = mats.Select((m, i) => i + ": " + (m ? m.name : "(なし)") + (m && DecalSlot.IsSupported(m) ? "" : " (非対応)")).ToArray();
            EditorGUI.BeginChangeCheck();
            int mi = EditorGUILayout.Popup("マテリアル", materialIndex, matLabels);
            if(EditorGUI.EndChangeCheck()) SetRenderer(targetRenderer, mi);

            var mat = CurrentMaterial;
            if(!DecalSlot.IsSupported(mat))
            {
                EditorGUILayout.HelpBox("lilToon / lilToonExMainのマテリアルを選んでください。", MessageType.Warning);
                EditorGUILayout.EndScrollView();
                return;
            }

            var slots = DecalSlot.Find(mat);
            int si = Mathf.Max(0, slots.FindIndex(s => s.Ordinal == work.slot));
            var slotLabels = slots.Select(s => s.Label + (s.InUse(mat) ? " (使用中)" : "")).ToArray();

            EditorGUI.BeginChangeCheck();
            int newSi = EditorGUILayout.Popup("枠", si, slotLabels);
            var src = (Texture2D)EditorGUILayout.ObjectField("画像", work.source, typeof(Texture2D), false);
            var col = EditorGUILayout.ColorField("色", work.color);

            EditorGUILayout.Space();
            Vector2 size = work.size;
            bool link = work.linkScale;
            using(new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("大きさ (m)");
                var linkIcon = EditorGUIUtility.IconContent(link ? "Linked" : "Unlinked");
                if(linkIcon == null || linkIcon.image == null) linkIcon = new GUIContent(link ? "∞" : "-");
                linkIcon.tooltip = "XとYの拡大率をリンク";
                link = GUILayout.Toggle(link, linkIcon, EditorStyles.miniButton, GUILayout.Width(26));
                float oldLw = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 14;
                float x = EditorGUILayout.FloatField("X", size.x);
                float y = EditorGUILayout.FloatField("Y", size.y);
                EditorGUIUtility.labelWidth = oldLw;
                if(link && x != size.x && size.x > 0) { y = size.y * x / size.x; }
                else if(link && y != size.y && size.y > 0) { x = size.x * y / size.y; }
                size = new Vector2(Mathf.Max(1e-4f, x), Mathf.Max(1e-4f, y));
            }
            float rot = EditorGUILayout.Slider("回転", Mathf.Repeat(work.rotation + 180f, 360f) - 180f, -180f, 180f);
            float depth = EditorGUILayout.FloatField(new GUIContent("投影の深さ (m)", "表面から前後どこまで貼るか。薄い部位で裏側に出る場合は小さくする"), work.depth);
            float angle = EditorGUILayout.Slider(new GUIContent("角度の上限", "デカールの向きからこの角度以上ずれた面には貼らない"), work.angleLimit, 1f, 180f);

            EditorGUILayout.Space();
            var uvLabels = Enumerable.Range(0, 4).Select(i => "UV" + i + (target.HasUV(i) ? "" : " (なし)")).ToArray();
            int uvc = EditorGUILayout.Popup("UV", work.uvChannel, uvLabels);
            bool skipStacked = EditorGUILayout.Toggle(new GUIContent("重なったUVの島を除外", "同じ場所に重なった別のUVの島(頬染めや影のレイヤーなど)には焼きません。シェイプキーでそのレイヤーが表に出る場合は、オフにしてください(解像度は下がります)"), work.skipStackedIslands);
            int resIdx = Mathf.Max(0, System.Array.IndexOf(Resolutions, work.resolution));
            resIdx = EditorGUILayout.Popup(new GUIContent("解像度", "自動：どこも縮めない大きさを求め、元画像の大きさを超える場合は縦横同じ比率で縮めて収めます"), resIdx, Resolutions.Select(x => x == 0 ? "自動(元画像の大きさに収める)" : "長辺 " + x + " px").ToArray());
            if(editing && plannedSize.x > 0)
                EditorGUILayout.LabelField(" ", "出力：" + plannedSize.x + " × " + plannedSize.y + " px / 角度 " + (plannedAngle * Mathf.Rad2Deg).ToString("0") + "° / 細かさ " + (plannedDetail * 100f).ToString("0") + "%", EditorStyles.miniLabel);
            if(editing && plannedSize.x > 0 && plannedDropped > 0)
                EditorGUILayout.HelpBox("同じ場所に重なった別のUVの島を" + plannedDropped + "個除外しました(頬染めや影のレイヤーなど)。そのレイヤーが表に出る場合は、「重なったUVの島を除外」をオフにしてください。", MessageType.None);
            if(editing && plannedSize.x > 0 && plannedDetail < 0.995f)
                EditorGUILayout.HelpBox("UVの潰れのため、いちばん潰れたところは元画像の約" + (plannedDetail * 100f).ToString("0") + "%の細かさになります(出力を元画像の大きさに収めるため)。", MessageType.None);

            if(EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(work, "Edit Decal");
                if(newSi != si) RestoreKeyword();
                work.slot = slots[newSi].Ordinal;
                work.source = src;
                work.color = col;
                // Keep the depth in proportion when only the size was changed
                if(size != work.size && Mathf.Approximately(depth, work.depth))
                    depth *= Mathf.Max(size.x, size.y) / Mathf.Max(work.size.x, work.size.y, 1e-6f);
                work.size = size;
                work.linkScale = link;
                work.rotation = rot;
                work.depth = Mathf.Max(1e-4f, depth);
                work.angleLimit = angle;
                work.uvChannel = uvc;
                work.resolution = Resolutions[resIdx];
                work.skipStackedIslands = skipStacked;
                UpdatePreview();
                SceneView.RepaintAll();
            }

            var slot = DecalSlot.Get(mat, work.slot);

            EditorGUILayout.Space();
            using(new EditorGUILayout.HorizontalScope())
            {
                bool e = GUILayout.Toggle(editing, editing ? "Sceneで編集中…(クリックで終了)" : "Sceneで配置・編集", "Button", GUILayout.Height(28));
                if(e != editing) { if(e) StartEditing(); else StopEditing(); }
            }
            using(new EditorGUI.DisabledScope(work.source == null || !work.HasAnchor || slot == null))
            {
                if(GUILayout.Button("確定(ベイクしてマテリアルに反映)", GUILayout.Height(28))) Apply();
            }

            // Help / warnings
            if(work.source == null) EditorGUILayout.HelpBox("貼りたい画像を指定してください。", MessageType.Info);
            else if(!work.HasAnchor) EditorGUILayout.HelpBox("「Sceneで配置・編集」を押して、メッシュの上をクリックしてください。", MessageType.Info);
            if(!target.HasUV(work.uvChannel)) EditorGUILayout.HelpBox("このメッシュにはUV" + work.uvChannel + "がありません。", MessageType.Error);
            if(slot != null && slot.InUse(mat) && (work.output == null || mat.GetTexture(slot.Tex) != work.output))
                EditorGUILayout.HelpBox(slot.Label + " は使用中です。確定すると上書きします。", MessageType.Warning);
            if(editing)
                EditorGUILayout.HelpBox(
                    "クリック / ドラッグ：位置\n" +
                    "ホイール：拡大縮小\n" +
                    "Shift + ホイール：回転\n" +
                    "Ctrl + ホイール / Alt + ホイール：Xだけ / Yだけ(リンクOFF時)\n" +
                    "確定するまでマテリアルは書き換えません。", MessageType.None);

            EditorGUILayout.EndScrollView();
        }

        private void Apply()
        {
            target.Refresh();
            RestoreKeyword();
            var saved = DecalPlacerCore.Apply(target, work, linkedAsset != null ? StripExt(AssetDatabase.GetAssetPath(linkedAsset)) : null);
            if(saved != null)
            {
                linkedAsset = saved;
                work.CopyFrom(saved);
            }
            StopEditing();
        }

        private static string StripExt(string p) { return string.IsNullOrEmpty(p) ? null : p.Substring(0, p.Length - System.IO.Path.GetExtension(p).Length); }

        //------------------------------------------------------------------------------------------------------------------
        // Scene view editing

        private void StartEditing()
        {
            if(target == null) return;
            editing = true;
            target.Refresh();
            Tools.hidden = true;
            UpdatePreview();
            SceneView.RepaintAll();
        }

        private void StopEditing()
        {
            if(!editing) return;
            editing = false;
            Tools.hidden = false;
            ClearPreview();
            SceneView.RepaintAll();
            Repaint();
        }

        private void OnSceneGUI(SceneView view)
        {
            if(!editing || target == null) return;
            if(targetRenderer == null) { StopEditing(); return; }

            var e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if(e.type == EventType.Layout) HandleUtility.AddDefaultControl(id);

            switch(e.type)
            {
                case EventType.MouseDown:
                    if(e.button == 0 && !e.alt)
                    {
                        target.Refresh();
                        if(PlaceAtMouse(e.mousePosition, "Place Decal"))
                        {
                            GUIUtility.hotControl = id;
                            dragControl = id;
                        }
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if(GUIUtility.hotControl == id && dragControl == id)
                    {
                        PlaceAtMouse(e.mousePosition, "Move Decal");
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if(GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        dragControl = -1;
                        e.Use();
                    }
                    break;
                case EventType.ScrollWheel:
                    if(work.HasAnchor && target.Raycast(HandleUtility.GUIPointToWorldRay(e.mousePosition), out _, out _, out _))
                    {
                        float delta = Mathf.Abs(e.delta.y) > Mathf.Abs(e.delta.x) ? e.delta.y : e.delta.x;
                        Undo.RecordObject(work, "Edit Decal");
                        if(e.shift)
                        {
                            work.rotation = Mathf.Repeat(work.rotation - delta * (5f / 3f) + 180f, 360f) - 180f;
                        }
                        else
                        {
                            float k = Mathf.Pow(1.03f, -delta);
                            Vector2 s = work.size;
                            if(!work.linkScale && (e.control || e.command)) s.x *= k;
                            else if(!work.linkScale && e.alt) s.y *= k;
                            else s *= k;
                            var ns = new Vector2(Mathf.Max(1e-4f, s.x), Mathf.Max(1e-4f, s.y));
                            work.depth *= Mathf.Max(ns.x, ns.y) / Mathf.Max(work.size.x, work.size.y, 1e-6f); // depth follows the size
                            work.size = ns;
                        }
                        UpdatePreview();
                        Repaint();
                        e.Use();
                    }
                    break;
                case EventType.Repaint:
                    DrawGizmo();
                    break;
            }
        }

        private bool PlaceAtMouse(Vector2 mouse, string undoName)
        {
            var ray = HandleUtility.GUIPointToWorldRay(mouse);
            if(!target.Raycast(ray, out int tri, out var bary, out _)) return false;
            Undo.RecordObject(work, undoName);
            work.triangle = tri;
            work.barycentric = bary;
            UpdatePreview();
            Repaint();
            return true;
        }

        private void DrawGizmo()
        {
            if(!DecalBaker.TryGetFrame(target, work, out var f)) return;
            Vector3 lift = f.normal * Mathf.Max(f.size.x, f.size.y) * 0.01f;
            Vector3 c0 = f.Corner(0, 0) + lift, c1 = f.Corner(1, 0) + lift, c2 = f.Corner(1, 1) + lift, c3 = f.Corner(0, 1) + lift;
            using(new Handles.DrawingScope(new Color(1f, 0.55f, 0.1f, 1f)))
            {
                Handles.DrawAAPolyLine(3f, c0, c1, c2, c3, c0);
                Vector3 top = f.Corner(0.5f, 1f) + lift;
                Handles.DrawAAPolyLine(3f, f.center + lift, top + f.up * f.size.y * 0.15f);
                Handles.DrawAAPolyLine(3f, top + f.up * f.size.y * 0.15f + f.right * f.size.x * -0.06f, top + f.up * f.size.y * 0.15f, top + f.up * f.size.y * 0.15f + f.right * f.size.x * 0.06f);
            }
            using(new Handles.DrawingScope(new Color(0.2f, 0.8f, 1f, 0.6f)))
            {
                Handles.DrawWireDisc(f.center + lift, f.normal, Mathf.Min(f.size.x, f.size.y) * 0.05f);
            }
        }

        //------------------------------------------------------------------------------------------------------------------
        // Preview (MaterialPropertyBlock on this renderer, and on its NDMF preview proxy; the material is untouched until Apply)

        private readonly PreviewProxy previewProxy = new PreviewProxy();

        private void UpdatePreview()
        {
            if(!editing || target == null || targetRenderer == null) return;
            var mat = CurrentMaterial;
            var slot = DecalSlot.Get(mat, work.slot);
            if(slot == null || work.source == null || !DecalBaker.Plan(target, work, out var plan))
            {
                plannedSize = Vector2Int.zero;
                ClearPreview();
                return;
            }
            int w = plan.width, h = plan.height;
            plannedSize = new Vector2Int(w, h);
            plannedDetail = plan.detail;
            plannedAngle = plan.angle;
            plannedDropped = plan.coverage.droppedIslands;
            // The preview only needs to look right, so keep it small
            float k = Mathf.Min(1f, PreviewMaxResolution / (float)Mathf.Max(w, h));
            w = Mathf.Max(8, Mathf.RoundToInt(w * k)); h = Mathf.Max(8, Mathf.RoundToInt(h * k));
            if(previewRT == null || previewRT.width != w || previewRT.height != h)
            {
                if(previewRT != null) { previewRT.Release(); DestroyImmediate(previewRT); }
                previewRT = DecalBaker.CreateTarget(w, h);
            }
            DecalBaker.Render(target, plan, work.source, work.uvChannel, previewRT);

            if(!previewApplied)
            {
                originalBlock = new MaterialPropertyBlock();
                targetRenderer.GetPropertyBlock(originalBlock, materialIndex);
                previewApplied = true;
            }
            if(slot.IsExMain && keywordMaterial == null)
            {
                keywordMaterial = mat;
                keywordSlot = slot;
                keywordOriginal = slot.GetKeyword(mat);
                if(!keywordOriginal) slot.SetKeyword(mat, true);
            }
            var block = new MaterialPropertyBlock();
            targetRenderer.GetPropertyBlock(block, materialIndex);
            slot.ApplyPreview(block, previewRT, plan.ST, plan.angle, work.color, work.uvChannel);
            targetRenderer.SetPropertyBlock(block, materialIndex);
            previewProxy.Set(targetRenderer, materialIndex, block);
            SceneView.RepaintAll();
        }

        private void ClearPreview()
        {
            RestoreKeyword();
            previewProxy.Clear();
            if(previewApplied && targetRenderer != null)
            {
                if(originalBlock == null || originalBlock.isEmpty) targetRenderer.SetPropertyBlock(null, materialIndex);
                else targetRenderer.SetPropertyBlock(originalBlock, materialIndex);
            }
            previewApplied = false;
            originalBlock = null;
        }

        private void RestoreKeyword()
        {
            if(keywordMaterial != null && keywordSlot != null && !keywordOriginal && !keywordSlot.InUse(keywordMaterial))
                keywordSlot.SetKeyword(keywordMaterial, false);
            keywordMaterial = null;
            keywordSlot = null;
        }
    }
}
