using System.Collections.Generic;
using UnityEngine;

namespace GameServer
{
    // 술래가 공격할 때 몸 앞을 왼쪽→오른쪽으로 쓸고 지나가는 반달 모양 궤적.
    // 메쉬는 코드로 한 번 만들고, 이펙트 오브젝트는 재사용한다.
    public class SwingSlash : MonoBehaviour
    {
        private static readonly int ProgressId = Shader.PropertyToID("_Progress");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int CoreId = Shader.PropertyToID("_CoreColor");
        private static readonly Stack<SwingSlash> pool = new Stack<SwingSlash>();
        private static Mesh mesh;
        private static Material material;
        private static float meshArc = -1f;
        private static float meshInner = -1f;

        private Transform owner;
        private RoleAppearanceSettings settings;
        private MeshRenderer meshRenderer;
        private MaterialPropertyBlock block;
        private float time;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() { pool.Clear(); mesh = null; material = null; meshArc = -1f; meshInner = -1f; }

        public static void Play(Transform owner, RoleAppearanceSettings s)
        {
            if (owner == null || s == null) return;
            if (!EnsureAssets(s)) return;

            SwingSlash fx = null;
            while (pool.Count > 0 && fx == null) fx = pool.Pop();
            if (fx == null)
            {
                var go = new GameObject("SwingSlash");
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                fx = go.AddComponent<SwingSlash>();
                fx.meshRenderer = go.AddComponent<MeshRenderer>();
                fx.meshRenderer.sharedMaterial = material;
                fx.meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                fx.meshRenderer.receiveShadows = false;
                fx.block = new MaterialPropertyBlock();
            }
            fx.GetComponent<MeshFilter>().sharedMesh = mesh;
            fx.owner = owner;
            fx.settings = s;
            fx.time = 0f;
            fx.gameObject.SetActive(true);
            fx.Follow();
            fx.SetProgress(0f);
        }

        private static bool EnsureAssets(RoleAppearanceSettings s)
        {
            if (material == null)
            {
                Shader shader = s.swingShader != null ? s.swingShader : Shader.Find("Game/SwingSlash");
                if (shader == null) return false;
                material = new Material(shader) { name = "SwingSlash (runtime)" };
            }
            float inner = Mathf.Clamp01(1f - s.swingWidth / Mathf.Max(0.01f, s.swingRadius));
            if (mesh == null || !Mathf.Approximately(meshArc, s.swingArc) || !Mathf.Approximately(meshInner, inner))
            {
                mesh = BuildArc(s.swingArc, inner, 32);
                meshArc = s.swingArc;
                meshInner = inner;
            }
            return true;
        }

        // 반지름 1 기준 호. uv.x = 휘두르는 진행(0 = 왼쪽 시작, 1 = 오른쪽 끝), uv.y = 안쪽 0 ~ 바깥 1
        private static Mesh BuildArc(float arcDegrees, float inner, int segments)
        {
            var verts = new Vector3[(segments + 1) * 2];
            var uvs = new Vector2[verts.Length];
            var tris = new int[segments * 6];
            float half = arcDegrees * 0.5f * Mathf.Deg2Rad;
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments;
                float a = Mathf.Lerp(-half, half, t);   // 왼쪽(-) → 오른쪽(+)
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                verts[i * 2] = dir * inner;
                verts[i * 2 + 1] = dir;
                uvs[i * 2] = new Vector2(t, 0f);
                uvs[i * 2 + 1] = new Vector2(t, 1f);
                if (i < segments)
                {
                    int v = i * 2, k = i * 6;
                    tris[k] = v; tris[k + 1] = v + 1; tris[k + 2] = v + 2;
                    tris[k + 3] = v + 2; tris[k + 4] = v + 1; tris[k + 5] = v + 3;
                }
            }
            var m = new Mesh { name = "SwingArc" };
            m.vertices = verts;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateBounds();
            return m;
        }

        private void Follow()
        {
            if (owner == null) return;
            transform.position = owner.position + Vector3.up * settings.swingHeight;
            Vector3 forward = Vector3.ProjectOnPlane(owner.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up)
                               * Quaternion.Euler(0f, 0f, settings.swingTilt);
            transform.localScale = Vector3.one * settings.swingRadius;
        }

        private void SetProgress(float p)
        {
            block.SetFloat(ProgressId, p);
            block.SetColor(ColorId, settings.swingColor);
            block.SetColor(CoreId, settings.swingCoreColor);
            meshRenderer.SetPropertyBlock(block);
        }

        private void LateUpdate()
        {
            if (owner == null || !owner.gameObject.activeInHierarchy) { Release(); return; }
            time += Time.deltaTime;
            float t = (time - settings.swingDelay) / settings.swingDuration;
            if (t >= 1f) { Release(); return; }
            Follow();
            // 0~1: 앞머리가 호를 따라 지나가고, 1에 가까울수록 꼬리가 따라와 사라진다.
            SetProgress(Mathf.Max(0f, t));
            meshRenderer.enabled = t > 0f;
        }

        private void Release()
        {
            owner = null;
            gameObject.SetActive(false);
            pool.Push(this);
        }
    }
}
