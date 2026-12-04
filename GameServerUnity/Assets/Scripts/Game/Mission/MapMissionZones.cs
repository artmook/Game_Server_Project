/*
[ 코드 설명 ]

MapMissionZones (맵 보너스 미션의 장소 판정)

맵을 고치지 않고, 씬에 있는 오브젝트 이름으로 장소를 찾는다. 씬이 바뀌면 처음 물어볼 때 다시 찾는다.
- 밭     (농장)   : 이름에 "Crop_" 또는 "Dirt_Lanes"가 들어간 오브젝트의 영역 위
- 나무   (농장)   : 발밑 콜라이더(또는 그 부모) 이름에 "Palm"/"Tree"
- 바위   (해변)   : 발밑 콜라이더(또는 그 부모) 이름에 "Rock" (단, "Bush" 덤불은 제외: Rockside_Bush)
- 분수대 (도시)   : 이름에 "Fountain"/"분수"가 들어간 오브젝트. 없으면 광장 가운데 "Monument" 오브젝트
- 술래 시야 (도시): 술래 앞쪽 55도 안, 25m 이내, 사이를 가리는 것이 없을 때
- 파라솔 (해변)   : 이름에 "Umbrella"/"Parasol"이 들어간 오브젝트 아래
장소 오브젝트 이름이 바뀌면 아래 키워드만 고치면 된다.
*/

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameServer
{
    public static class MapMissionZones
    {
        public static readonly string[] RockKeys = { "Rock" };
        public static readonly string[] TreeKeys = { "Palm", "Tree" };
        private static readonly string[] ExcludeKeys = { "Bush" };   // 이름에 Rock이 들어가도 덤불은 바위가 아니다
        private static readonly string[] FieldKeys = { "Crop_", "Dirt_Lanes" };
        private static readonly string[] FountainKeys = { "Fountain", "분수" };
        private static readonly string[] FountainFallbackKeys = { "Monument" };
        private static readonly string[] ParasolKeys = { "Umbrella", "Parasol" };

        private const float SightRange = 25f;
        private const float SightHalfAngle = 55f;
        private const float FountainMargin = 7f;     // 분수대 가장자리에서 이만큼 안쪽까지를 "둘레"로 본다

        private static int cachedScene = -1;
        private static readonly List<Bounds> fields = new List<Bounds>();
        private static readonly List<Bounds> parasols = new List<Bounds>();
        private static bool hasFountain;
        private static Vector3 fountainCenter;
        private static float fountainRadius;
        private static readonly RaycastHit[] hits = new RaycastHit[16];
        private static Character cachedTagger;
        private static int cachedTaggerId;
        private static float nextTaggerSearch;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() => cachedScene = -1;

        // ───────────── 장소 찾기 ─────────────

        private static void Ensure()
        {
            int scene = SceneManager.GetActiveScene().handle;
            if (scene == cachedScene) return;
            cachedScene = scene;
            fields.Clear();
            parasols.Clear();
            hasFountain = false;

            Bounds? fountain = null, fallback = null;
            foreach (Transform t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                string n = t.name;
                if (HasKey(n, FieldKeys) && TryBounds(t, out Bounds b)) fields.Add(b);
                else if (HasKey(n, ParasolKeys) && TryBounds(t, out b)) parasols.Add(b);
                else if (fountain == null && HasKey(n, FountainKeys) && TryBounds(t, out b)) fountain = b;
                else if (fallback == null && HasKey(n, FountainFallbackKeys) && TryBounds(t, out b)) fallback = b;
            }
            Bounds? f = fountain ?? fallback;
            if (f.HasValue)
            {
                hasFountain = true;
                fountainCenter = f.Value.center;
                fountainRadius = Mathf.Max(f.Value.extents.x, f.Value.extents.z) + FountainMargin;
            }
        }

        private static bool TryBounds(Transform t, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (Renderer r in t.GetComponentsInChildren<Renderer>())
            {
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        private static bool HasKey(string name, string[] keys)
        {
            foreach (string k in keys)
                if (name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // ───────────── 판정 ─────────────

        // 밭 영역 위 (높이는 영역 아래 1m ~ 위 2m 사이)
        public static bool IsOnField(Vector3 position)
        {
            Ensure();
            foreach (Bounds b in fields)
            {
                if (position.x < b.min.x - 0.3f || position.x > b.max.x + 0.3f) continue;
                if (position.z < b.min.z - 0.3f || position.z > b.max.z + 0.3f) continue;
                if (position.y < b.min.y - 1f || position.y > b.max.y + 2f) continue;
                return true;
            }
            return false;
        }

        // 발밑(바로 아래 콜라이더)이 keys 이름을 가진 오브젝트인지. 바위·나무 위에 올라섰는지 판정한다.
        public static bool IsStandingOn(Transform player, string[] keys)
        {
            Vector3 origin = player.position + Vector3.up * 0.4f;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, 1.3f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Collider ground = null;
            for (int i = 0; i < count; i++)
            {
                Collider c = hits[i].collider;
                if (c.transform.IsChildOf(player)) continue;   // 내 몸은 뺀다
                if (hits[i].distance < best) { best = hits[i].distance; ground = c; }
            }
            if (ground == null) return false;
            for (Transform t = ground.transform; t != null; t = t.parent)
            {
                if (HasKey(t.name, ExcludeKeys)) return false;
                if (HasKey(t.name, keys)) return true;
            }
            return false;
        }

        // 파라솔 아래 (가로로 파라솔 안쪽이고, 파라솔 꼭대기보다 낮음)
        public static bool IsUnderParasol(Vector3 position)
        {
            Ensure();
            foreach (Bounds b in parasols)
            {
                Vector2 d = new Vector2(position.x - b.center.x, position.z - b.center.z);
                float r = Mathf.Max(b.extents.x, b.extents.z) * 0.9f;
                if (d.magnitude <= r && position.y < b.max.y) return true;
            }
            return false;
        }

        public static bool TryGetFountain(out Vector3 center, out float radius)
        {
            Ensure();
            center = fountainCenter;
            radius = fountainRadius;
            return hasFountain;
        }

        // 술래가 나를 보고 있는지: 앞쪽 SightHalfAngle 안, SightRange 이내, 사이를 가리는 벽이 없음
        public static bool InTaggerSight(Character me)
        {
            Character tagger = FindTagger();
            if (tagger == null || me == null || tagger == me) return false;
            Vector3 to = me.transform.position - tagger.transform.position;
            Vector3 flat = new Vector3(to.x, 0f, to.z);
            if (flat.magnitude > SightRange || flat.sqrMagnitude < 0.01f) return false;
            Vector3 forward = tagger.transform.forward;
            forward.y = 0f;
            if (Vector3.Angle(forward, flat) > SightHalfAngle) return false;

            Vector3 eye = tagger.transform.position + Vector3.up * 1.4f;
            Vector3 target = me.transform.position + Vector3.up * 1.0f;
            Vector3 dir = target - eye;
            int count = Physics.RaycastNonAlloc(eye, dir.normalized, hits, dir.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider c = hits[i].collider;
                if (c.GetComponentInParent<Character>() != null) continue;   // 사람·AI는 가리지 않는 것으로 본다
                return false;                                                // 벽·건물에 가려짐
            }
            return true;
        }

        // 서버 게임: 서버가 정한 술래의 원격 캐릭터. 단독 테스트: Test가 정한 술래(RoundRoles.Tagger).
        private static Character FindTagger()
        {
            NetworkGameManager network = NetworkGameManager.Instance;
            if (network != null && network.InGame && network.TaggerId != 0 && network.TaggerId != network.MyId)
            {
                // 원격 술래 캐릭터는 매 프레임 찾지 않고 0.5초마다 다시 찾는다.
                if (cachedTagger != null && cachedTaggerId == network.TaggerId && Time.time < nextTaggerSearch) return cachedTagger;
                nextTaggerSearch = Time.time + 0.5f;
                cachedTaggerId = network.TaggerId;
                cachedTagger = null;
                foreach (RemoteCommandSource r in UnityEngine.Object.FindObjectsByType<RemoteCommandSource>(FindObjectsSortMode.None))
                    if (r.PlayerId == network.TaggerId) { cachedTagger = r.GetComponent<Character>(); break; }
                return cachedTagger;
            }
            return RoundRoles.Tagger;
        }
    }
}
