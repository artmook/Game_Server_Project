using UnityEngine;
using UnityEngine.AI;

namespace GameServer
{
    public static class NavMeshRandom
    {
        private static Vector3[] vertices;
        private static int[] indices;
        private static float[] cumulativeAreas;
        private static float totalArea;

        public static bool Build()
        {
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            vertices = tri.vertices;
            indices = tri.indices;

            int triCount = indices.Length / 3;
            cumulativeAreas = new float[triCount];
            totalArea = 0f;

            for (int i = 0; i < triCount; i++)
            {
                Vector3 a = vertices[indices[i * 3]];
                Vector3 b = vertices[indices[i * 3 + 1]];
                Vector3 c = vertices[indices[i * 3 + 2]];
                totalArea += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                cumulativeAreas[i] = totalArea;
            }

            if (triCount == 0) Debug.LogError("NavMesh 없음");
            return triCount > 0;
        }

        // ───────────── 갇힌 곳 제외 ─────────────
        // NavMesh에는 벽 사이·수풀 속·물체 위처럼 본 맵과 이어지지 않은 작은 조각이 있다.
        // 기준점(플레이어 시작 위치)에서 길이 이어지는 곳만 "갈 수 있는 곳"으로 본다.
        private static bool hasAnchor;
        private static Vector3 anchor;
        private static readonly NavMeshPath path = new NavMeshPath();

        public static void SetAnchor(Vector3 position)
        {
            hasAnchor = NavMesh.SamplePosition(position, out NavMeshHit hit, 5f, NavMesh.AllAreas);
            if (hasAnchor) anchor = hit.position;
        }

        public static bool IsReachable(Vector3 point)
        {
            if (!hasAnchor) return true;
            return NavMesh.CalculatePath(anchor, point, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        // 본 맵과 이어진 곳에서만 무작위 위치를 고른다. 몇 번 해도 못 찾으면 아무 곳이나 준다.
        public static bool TryGetReachableRandomPoint(out Vector3 point, int attempts = 8)
        {
            for (int i = 0; i < attempts; i++)
                if (TryGetRandomPoint(out point) && IsReachable(point)) return true;
            return TryGetRandomPoint(out point);
        }

        public static bool TryGetRandomPoint(out Vector3 point)
        {
            point = Vector3.zero;
            if (cumulativeAreas == null || totalArea <= 0f) return false;

            float r = Random.value * totalArea;
            int lo = 0, hi = cumulativeAreas.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (cumulativeAreas[mid] < r) lo = mid + 1; else hi = mid;
            }

            Vector3 a = vertices[indices[lo * 3]];
            Vector3 b = vertices[indices[lo * 3 + 1]];
            Vector3 c = vertices[indices[lo * 3 + 2]];

            float u = Random.value, v = Random.value;
            if (u + v > 1f) { u = 1f - u; v = 1f - v; }
            point = a + u * (b - a) + v * (c - a);
            return true;
        }

        public static bool TryGetRandomPointNear(Vector3 center, float radius, out Vector3 point, int attempts = 10)
        {
            for (int i = 0; i < attempts; i++)
            {
                Vector2 o = Random.insideUnitCircle * radius;
                Vector3 candidate = center + new Vector3(o.x, 0f, o.y);
                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2f, NavMesh.AllAreas))
                {
                    point = hit.position;
                    return true;
                }
            }

            if (TryGetRandomPoint(out point))
            {
                return true;
            }

            point = center;
            return false;
        }
    }
}
