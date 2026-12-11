#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
public static class BakeScaleProbe
{
    public static void Run()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var mesh = Object.Instantiate(Resources.GetBuiltinResource<Mesh>("Cube.fbx"));
        var log = new System.Text.StringBuilder();
        foreach(bool withBone in new[] { false, true })
        foreach(bool parentScale in new[] { false, true })
        {
            var parent = new GameObject("P"); parent.transform.localScale = parentScale ? new Vector3(0.5f, 0.5f, 0.5f) : Vector3.one;
            parent.transform.position = new Vector3(1, 2, 3); parent.transform.rotation = Quaternion.Euler(10, 20, 30);
            var go = new GameObject("S"); go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = new Vector3(0.3f, 0, 0); go.transform.localRotation = Quaternion.Euler(0, 45, 0); go.transform.localScale = new Vector3(0.7f, 0.7f, 0.7f);
            var m = Object.Instantiate(mesh);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            if(withBone)
            {
                var bone = new GameObject("Bone").transform; bone.SetParent(go.transform, false);
                bone.localPosition = new Vector3(0, 0.2f, 0); bone.localScale = new Vector3(1.5f, 1.5f, 1.5f);
                var bw = new BoneWeight[m.vertexCount]; for(int i = 0; i < bw.Length; i++) { bw[i].boneIndex0 = 0; bw[i].weight0 = 1; }
                m.boneWeights = bw;
                m.bindposes = new[] { bone.worldToLocalMatrix * go.transform.localToWorldMatrix }; // bind at current pose
                smr.bones = new[] { bone }; smr.rootBone = bone;
                bone.localScale = new Vector3(2f, 2f, 2f); // pose: scale bone afterwards
            }
            smr.sharedMesh = m;
            smr.updateWhenOffscreen = true;
            foreach(bool useScale in new[] { false, true })
            {
                var baked = new Mesh(); smr.BakeMesh(baked, useScale);
                var t = go.transform;
                var mA = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                var mB = t.localToWorldMatrix;
                Bounds bA = new Bounds(mA.MultiplyPoint3x4(baked.vertices[0]), Vector3.zero), bB = new Bounds(mB.MultiplyPoint3x4(baked.vertices[0]), Vector3.zero);
                foreach(var v in baked.vertices) { bA.Encapsulate(mA.MultiplyPoint3x4(v)); bB.Encapsulate(mB.MultiplyPoint3x4(v)); }
                log.AppendLine($"bone={withBone} parentScale={parentScale} useScale={useScale}  renderer={smr.bounds.size:F3}  TRS1={bA.size:F3}  L2W={bB.size:F3}");
            }
            Object.DestroyImmediate(parent);
        }
        System.IO.File.WriteAllText(System.Environment.GetCommandLineArgs()[System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-probeOut") + 1], log.ToString());
        EditorApplication.Exit(0);
    }
}
#endif
