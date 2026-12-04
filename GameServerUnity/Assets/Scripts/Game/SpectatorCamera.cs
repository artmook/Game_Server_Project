/*
[ 코드 설명 ]

SpectatorCamera (죽은 뒤 관전)

내 캐릭터가 잡혀 쓰러지면 카메라가 살아 있는 다른 도망자를 따라간다.
- 마우스 왼쪽 클릭: 다음 사람으로 넘어간다 (술래는 관전 대상에서 뺀다)
- 보던 사람이 잡히면 자동으로 다음 사람으로 넘어간다. 볼 사람이 없으면 내 자리에서 본다.
- 화면 아래에 "관전 중: 이름" 안내를 띄운다.
- 다시 살아나면(새 게임) 원래대로 내 캐릭터를 따라간다.
카메라는 기존 CinemachineCamera의 따라갈 대상만 바꾼다(마우스로 둘러보기는 그대로).
게임 씬에 자동으로 붙는다(씬 수정 불필요).
*/

using System.Collections.Generic;
using TMPro;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace GameServer
{
    public class SpectatorCamera : MonoBehaviour
    {
        private const float RefreshInterval = 0.5f;

        private CinemachineCamera cam;
        private Character me;
        private Transform originalTarget;
        private Vector3 pivotOffset;              // 내 캐릭터 기준 원래 카메라 대상의 위치 (같은 높이로 본다)
        private Transform pivot;
        private Character watching;
        private bool spectating;
        private readonly List<Character> candidates = new List<Character>();
        private float refreshTimer;
        private TMP_Text label;
        private GameObject labelRoot;

        // ───────────── 자동 생성 ─────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            EnsureCreated();
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureCreated();

        private static void EnsureCreated()
        {
            if (FindFirstObjectByType<SpectatorCamera>() != null) return;
            if (FindFirstObjectByType<CinemachineCamera>() == null || FindFirstObjectByType<PlayerInputSource>() == null) return;
            new GameObject("SpectatorCamera (Runtime)").AddComponent<SpectatorCamera>();
        }

        private void Start()
        {
            cam = FindFirstObjectByType<CinemachineCamera>();
            var input = FindFirstObjectByType<PlayerInputSource>();
            me = input != null ? input.GetComponent<Character>() : null;
            if (cam == null || me == null) { enabled = false; return; }
            originalTarget = cam.Target.TrackingTarget;
            pivotOffset = originalTarget != null ? originalTarget.position - me.transform.position : Vector3.up * 1.5f;
            pivot = new GameObject("SpectatorPivot").transform;
            pivot.SetParent(transform, false);
        }

        // ───────────── 매 프레임 ─────────────

        private void Update()
        {
            bool shouldSpectate = me != null && !me.IsAlive && InGame();
            if (!shouldSpectate)
            {
                if (spectating) StopSpectating();
                return;
            }
            spectating = true;

            refreshTimer -= Time.unscaledDeltaTime;
            if (refreshTimer <= 0f) { refreshTimer = RefreshInterval; RefreshCandidates(); }

            if (watching == null || !watching.IsAlive || !candidates.Contains(watching))
                watching = candidates.Count > 0 ? candidates[0] : null;

            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && candidates.Count > 1)
            {
                int i = candidates.IndexOf(watching);
                watching = candidates[(i + 1) % candidates.Count];
            }

            Transform target = watching != null ? pivot : originalTarget;
            if (cam.Target.TrackingTarget != target) cam.Target.TrackingTarget = target;
            ShowLabel(watching != null
                ? $"관전 중: <b>{Escape(NameOf(watching))}</b>   <size=75%><color=#FFFFFFAA>클릭: 다음 사람</color></size>"
                : "관전할 도망자가 없어요");
        }

        private void LateUpdate()
        {
            if (spectating && watching != null) pivot.position = watching.transform.position + pivotOffset;
        }

        private void StopSpectating()
        {
            spectating = false;
            watching = null;
            if (cam != null && originalTarget != null) cam.Target.TrackingTarget = originalTarget;
            if (labelRoot != null) labelRoot.SetActive(false);
        }

        // 서버 게임 중이거나, 단독 테스트로 라운드를 하는 중
        private static bool InGame()
        {
            NetworkGameManager net = NetworkGameManager.Instance;
            if (net != null && net.IsConnected) return net.InGame;
            GameManager gm = FindFirstObjectByType<GameManager>();
            return gm != null && gm.IsPlaying;
        }

        // 살아 있는 다른 플레이어(술래 제외)
        private void RefreshCandidates()
        {
            candidates.Clear();
            foreach (Character c in FindObjectsByType<Character>(FindObjectsSortMode.InstanceID))
            {
                if (c == me || !c.IsAlive || !c.CompareTag("Player")) continue;
                if (IsTagger(c)) continue;
                candidates.Add(c);
            }
        }

        private static bool IsTagger(Character c)
        {
            if (RoundRoles.IsTagger(c)) return true;
            if (c.TryGetComponent(out RoleAppearance look) && look.IsTaggerLook) return true;
            NetworkGameManager net = NetworkGameManager.Instance;
            return net != null && net.InGame && c.TryGetComponent(out RemoteCommandSource r) && r.PlayerId == net.TaggerId;
        }

        private static string NameOf(Character c)
        {
            NetworkGameManager net = NetworkGameManager.Instance;
            if (net != null && net.InGame && c.TryGetComponent(out RemoteCommandSource r)) return net.GetNickname(r.PlayerId);
            var survivors = FindFirstObjectByType<SurvivorCounter>();
            return survivors != null ? survivors.GetDisplayName(c).Replace(" (술래)", "") : c.name;
        }

        private static string Escape(string s) => "<noparse>" + s + "</noparse>";

        // ───────────── 안내 글자 ─────────────

        private void ShowLabel(string text)
        {
            if (labelRoot == null) BuildLabel();
            if (!labelRoot.activeSelf) labelRoot.SetActive(true);
            if (label.text != text) label.text = text;
        }

        private void BuildLabel()
        {
            labelRoot = new GameObject("SpectatorLabel", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            labelRoot.transform.SetParent(transform, false);
            var canvas = labelRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = labelRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var bg = new GameObject("Background", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            bg.transform.SetParent(labelRoot.transform, false);
            var bgRt = (RectTransform)bg.transform;
            bgRt.anchorMin = bgRt.anchorMax = bgRt.pivot = new Vector2(0.5f, 0f);
            bgRt.anchoredPosition = new Vector2(0f, 150f);
            bgRt.sizeDelta = new Vector2(640f, 56f);
            var image = bg.GetComponent<UnityEngine.UI.Image>();
            image.color = new Color(0f, 0f, 0f, 0.55f);
            image.raycastTarget = false;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(bg.transform, false);
            var rt = (RectTransform)textGo.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            label = textGo.GetComponent<TextMeshProUGUI>();
            foreach (TMP_Text t in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.font != null && t != label) { label.font = t.font; break; }   // 한글 글꼴을 빌려 쓴다
            label.fontSize = 30f;
            label.alignment = TextAlignmentOptions.Center;
            label.color = Color.white;
            label.raycastTarget = false;
        }
    }
}
