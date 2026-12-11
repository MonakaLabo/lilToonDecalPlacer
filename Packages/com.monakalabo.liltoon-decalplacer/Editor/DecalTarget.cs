using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonakaLabo.DecalPlacer
{
    /// <summary>
    /// The mesh of one renderer / sub-mesh in its current pose, in world space.
    /// Skinned meshes are baked (BakeMesh) so the decal is placed on what is visible in the Scene view.
    /// </summary>
    public sealed class DecalTarget : IDisposable
    {
        public readonly Renderer Renderer;
        public readonly int MaterialIndex;
        public readonly int SubMesh;
        public readonly Mesh SharedMesh;
        public Mesh Mesh { get; private set; }
        public Matrix4x4 LocalToWorld { get; private set; }
        public Matrix4x4 NormalToWorld { get; private set; }
        public int[] Triangles { get; private set; }
        public Vector3[] WorldVertices { get; private set; }
        public Vector3[] WorldNormals { get; private set; }
        public bool HasNormals { get; private set; }

        private bool ownsMesh;
        private int[] weldId;          // vertices at the same position share an id (connects across UV seams)
        private int[] weldTriStart;    // CSR: triangles around each weld id
        private int[] weldTriList;
        private Mesh drawMesh;         // vertex data + only the covered triangles, for the bake
        private int[] drawIndices = new int[0];
        private readonly Vector2[][] uvs = new Vector2[4][];

        public int TriangleCount => Triangles.Length / 3;

        public static Mesh GetSharedMesh(Renderer r)
        {
            if(r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if(r is MeshRenderer) { var mf = r.GetComponent<MeshFilter>(); return mf ? mf.sharedMesh : null; }
            return null;
        }

        public static DecalTarget Create(Renderer r, int materialIndex)
        {
            var shared = GetSharedMesh(r);
            if(shared == null) return null;
            return new DecalTarget(r, materialIndex, shared);
        }

        private DecalTarget(Renderer r, int materialIndex, Mesh shared)
        {
            Renderer = r;
            MaterialIndex = materialIndex;
            SharedMesh = shared;
            SubMesh = Mathf.Clamp(materialIndex, 0, shared.subMeshCount - 1);
            Refresh();
        }

        /// <summary>Re-reads the pose (call when the skinned mesh or transform may have moved).</summary>
        public void Refresh()
        {
            var t = Renderer.transform;
            if(Renderer is SkinnedMeshRenderer smr)
            {
                if(!ownsMesh) { Mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, name = SharedMesh.name + " (baked)" }; ownsMesh = true; }
                // Measured on 2022.3: BakeMesh(useScale: true) + localToWorldMatrix matches the rendered mesh
                // with and without bones, and with scale on the renderer and/or its parents.
                smr.BakeMesh(Mesh, true);
            }
            else
            {
                Mesh = SharedMesh;
            }
            LocalToWorld = t.localToWorldMatrix;
            NormalToWorld = LocalToWorld.inverse.transpose;

            Triangles = SharedMesh.GetTriangles(SubMesh);
            var v = Mesh.vertices;
            var n = Mesh.normals;
            HasNormals = n != null && n.Length == v.Length;
            WorldVertices = new Vector3[v.Length];
            WorldNormals = new Vector3[v.Length];
            for(int i = 0; i < v.Length; i++)
            {
                WorldVertices[i] = LocalToWorld.MultiplyPoint3x4(v[i]);
                if(HasNormals) WorldNormals[i] = NormalToWorld.MultiplyVector(n[i]).normalized;
            }
            for(int i = 0; i < 4; i++) uvs[i] = null;
            weldId = null;
            if(drawMesh != null) { UnityEngine.Object.DestroyImmediate(drawMesh); drawMesh = null; }
        }

        /// <summary>Triangles sharing a vertex position with this one (adjacency in 3D, ignoring UV seams).</summary>
        public IEnumerable<int> Neighbors(int triangle)
        {
            if(weldId == null) BuildWeld();
            for(int k = 0; k < 3; k++)
            {
                int w = weldId[Triangles[triangle * 3 + k]];
                for(int j = weldTriStart[w]; j < weldTriStart[w + 1]; j++)
                    if(weldTriList[j] != triangle) yield return weldTriList[j];
            }
        }

        private void BuildWeld()
        {
            var v = Mesh.vertices;
            var b = Mesh.bounds;
            float eps = Mathf.Max(b.size.magnitude * 1e-6f, 1e-7f);
            var map = new Dictionary<Vector3Int, int>(v.Length);
            weldId = new int[v.Length];
            for(int i = 0; i < v.Length; i++)
            {
                var key = new Vector3Int(Mathf.RoundToInt(v[i].x / eps), Mathf.RoundToInt(v[i].y / eps), Mathf.RoundToInt(v[i].z / eps));
                if(!map.TryGetValue(key, out int id)) { id = map.Count; map.Add(key, id); }
                weldId[i] = id;
            }
            int n = map.Count;
            weldTriStart = new int[n + 1];
            foreach(int idx in Triangles) weldTriStart[weldId[idx] + 1]++;
            for(int i = 0; i < n; i++) weldTriStart[i + 1] += weldTriStart[i];
            weldTriList = new int[Triangles.Length];
            var fill = new int[n];
            for(int i = 0; i < Triangles.Length; i++)
            {
                int w = weldId[Triangles[i]];
                weldTriList[weldTriStart[w] + fill[w]++] = i / 3;
            }
        }

        /// <summary>A mesh with this target's vertex data and only the given triangles (submesh 0).</summary>
        public Mesh GetDrawMesh(List<int> triangles)
        {
            if(drawMesh == null)
            {
                drawMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, name = SharedMesh.name + " (decal bake)" };
                drawMesh.indexFormat = Mesh.vertexCount > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                drawMesh.vertices = Mesh.vertices;
                if(HasNormals) drawMesh.normals = Mesh.normals;
                var tmp = new List<Vector2>();
                for(int ch = 0; ch < 4; ch++)
                {
                    tmp.Clear();
                    SharedMesh.GetUVs(ch, tmp);
                    if(tmp.Count == Mesh.vertexCount) drawMesh.SetUVs(ch, tmp);
                }
            }
            if(drawIndices.Length != triangles.Count * 3) drawIndices = new int[triangles.Count * 3];
            for(int i = 0; i < triangles.Count; i++)
            {
                int t = triangles[i] * 3;
                drawIndices[i * 3] = Triangles[t]; drawIndices[i * 3 + 1] = Triangles[t + 1]; drawIndices[i * 3 + 2] = Triangles[t + 2];
            }
            drawMesh.SetIndices(drawIndices, MeshTopology.Triangles, 0, false);
            drawMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            return drawMesh;
        }

        public Vector2[] GetUVs(int channel)
        {
            if(uvs[channel] == null)
            {
                var list = new List<Vector2>();
                SharedMesh.GetUVs(channel, list);
                uvs[channel] = list.Count == SharedMesh.vertexCount ? list.ToArray() : null;
            }
            return uvs[channel];
        }

        public bool HasUV(int channel) { return GetUVs(channel) != null; }

        /// <summary>Closest front hit of a world ray against this sub-mesh.</summary>
        public bool Raycast(Ray ray, out int triangle, out Vector3 barycentric, out float distance)
        {
            triangle = -1; barycentric = default; distance = float.MaxValue;
            var tris = Triangles; var p = WorldVertices;
            Vector3 o = ray.origin, d = ray.direction;
            for(int i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = p[tris[i]], b = p[tris[i + 1]], c = p[tris[i + 2]];
                Vector3 e1 = b - a, e2 = c - a;
                Vector3 h = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, h);
                if(det > -1e-12f && det < 1e-12f) continue;
                float inv = 1f / det;
                Vector3 s = o - a;
                float u = Vector3.Dot(s, h) * inv;
                if(u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(s, e1);
                float v = Vector3.Dot(d, q) * inv;
                if(v < 0f || u + v > 1f) continue;
                float tt = Vector3.Dot(e2, q) * inv;
                if(tt <= 0f || tt >= distance) continue;
                distance = tt; triangle = i / 3; barycentric = new Vector3(1f - u - v, u, v);
            }
            return triangle >= 0;
        }

        public bool IsValidTriangle(int triangle) { return triangle >= 0 && triangle < TriangleCount; }

        public Vector3 FaceNormal(int triangle)
        {
            int i = triangle * 3;
            Vector3 a = WorldVertices[Triangles[i]], b = WorldVertices[Triangles[i + 1]], c = WorldVertices[Triangles[i + 2]];
            return Vector3.Cross(b - a, c - a).normalized;
        }

        /// <summary>World position, normal and the "UV up" direction at a point on the mesh.</summary>
        public bool Evaluate(int triangle, Vector3 bary, int uvChannel, out Vector3 position, out Vector3 normal, out Vector3 uvUp)
        {
            position = normal = uvUp = default;
            if(!IsValidTriangle(triangle)) return false;
            int i0 = Triangles[triangle * 3], i1 = Triangles[triangle * 3 + 1], i2 = Triangles[triangle * 3 + 2];
            Vector3 p0 = WorldVertices[i0], p1 = WorldVertices[i1], p2 = WorldVertices[i2];
            position = p0 * bary.x + p1 * bary.y + p2 * bary.z;

            Vector3 face = Vector3.Cross(p1 - p0, p2 - p0).normalized;
            normal = HasNormals ? (WorldNormals[i0] * bary.x + WorldNormals[i1] * bary.y + WorldNormals[i2] * bary.z).normalized : face;
            if(normal.sqrMagnitude < 0.5f) normal = face;

            // Direction in which V grows on this triangle (dP/dv)
            Vector3 up = Vector3.zero;
            var uv = GetUVs(uvChannel);
            if(uv != null)
            {
                Vector2 t0 = uv[i0], t1 = uv[i1], t2 = uv[i2];
                Vector3 e1 = p1 - p0, e2 = p2 - p0;
                float du1 = t1.x - t0.x, dv1 = t1.y - t0.y, du2 = t2.x - t0.x, dv2 = t2.y - t0.y;
                float det = du1 * dv2 - du2 * dv1;
                if(Mathf.Abs(det) > 1e-12f) up = (e2 * du1 - e1 * du2) / det;
            }
            up = Vector3.ProjectOnPlane(up, normal);
            if(up.sqrMagnitude < 1e-12f) up = Vector3.ProjectOnPlane(Vector3.up, normal);
            if(up.sqrMagnitude < 1e-12f) up = Vector3.ProjectOnPlane(Vector3.forward, normal);
            uvUp = up.normalized;
            return true;
        }

        public void Dispose()
        {
            if(ownsMesh && Mesh != null) UnityEngine.Object.DestroyImmediate(Mesh);
            if(drawMesh != null) UnityEngine.Object.DestroyImmediate(drawMesh);
            drawMesh = null;
            Mesh = null; ownsMesh = false;
        }
    }
}
