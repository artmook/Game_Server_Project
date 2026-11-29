/*
[ 코드 설명 ]

GameSceneContext (GameScene 시작점: 멀티플레이 / 단독 테스트 구분)

GameScene에 하나 둔다. 씬이 열릴 때 어떻게 시작됐는지 보고 두 모드 중 하나로 동작한다.

1. 멀티플레이 (LobbyScene에서 게임 시작으로 넘어옴)
   - 로비에서 살아 넘어온 NetworkGameManager(Instance)에 이 씬의 GameManager·내 캐릭터·원격 플레이어 프리팹 등을 넘긴다.
   - NetworkGameManager는 그때 기다리던 STARTED를 처리해 기존과 똑같이 게임을 시작한다.
   - 테스트 컴포넌트(Test)는 꺼서 서버 게임에 끼어들지 않게 한다.
2. 단독 테스트 (에디터에서 GameScene을 바로 실행)
   - NetworkGameManager가 없으므로 서버에 접속하지 않는다.
   - 기존 Test 컴포넌트를 켠다. Test가 AI 배치, 봇 플레이어, 술래/도망자 전환(F2), 시작 연출·미션·타이머(RoundManager 오프라인 규칙),
     공격·처치(F3/F4), 남은 시간 10초(F5)를 그대로 제공한다. 새 테스트 시스템은 만들지 않는다.
   - Test는 에디터 전용이라 빌드에서는 켜지지 않는다.

캐릭터 모델은 나중에 교체될 예정이다. 여기서는 "내 캐릭터"(Character)와 "원격 플레이어 프리팹" 참조만 넘기므로,
모델을 바꿔도 이 두 칸만 다시 연결하면 된다.

준비 동기화: 멀티플레이에서 서버가 GO를 보낼 때까지(모두 이 씬을 다 불러올 때까지) "다른 플레이어를 기다리는 중" 안내를 띄운다.

Start는 다른 매니저(GameManager, MissionIntro, RoundManager, UIPresent)가 이벤트 구독을 끝낸 뒤 실행되도록 늦게 둔다.
*/

using UnityEngine;

namespace GameServer
{
    [DefaultExecutionOrder(900)]
    public class GameSceneContext : MonoBehaviour
    {
        [Header("이 씬의 게임 오브젝트 (NetworkGameManager에 넘긴다)")]
        [SerializeField] private GameManager gameManager;
        [Tooltip("내 캐릭터. 캐릭터 모델이 바뀌면 이 칸만 다시 연결한다.")]
        [SerializeField] private Character localPlayer;
        [Tooltip("다른 플레이어 외형. 비우면 NetworkGameManager에 있던 값을 그대로 쓴다.")]
        [SerializeField] private Character remotePlayerPrefab;
        [SerializeField] private Transform remoteRoot;
        [SerializeField] private SurvivorCounter survivors;

        [Header("단독 테스트")]
        [Tooltip("로비 없이 이 씬을 바로 실행하면 Test를 켜서 서버 없이 시험한다.")]
        [SerializeField] private bool enableTestWhenStandalone = true;
        [SerializeField] private Test test;

        private NetworkGameManager network;

        public bool IsStandaloneTest { get; private set; }

        private void Awake()
        {
            if (gameManager == null) gameManager = FindFirstObjectByType<GameManager>();
            if (survivors == null) survivors = FindFirstObjectByType<SurvivorCounter>();
            if (test == null) test = FindFirstObjectByType<Test>(FindObjectsInactive.Include);
            if (localPlayer == null)
            {
                var input = FindFirstObjectByType<PlayerInputSource>();
                if (input != null) localPlayer = input.GetComponent<Character>();
            }

            network = NetworkGameManager.Instance;
            IsStandaloneTest = network == null;
            if (IsStandaloneTest)
            {
                if (enableTestWhenStandalone && test != null) test.enabled = true;
                Debug.Log("[GameScene] 단독 테스트 모드: 서버 없이 실행합니다. (F1~F5, 인스펙터의 Test 설정 사용)");
            }
            else
            {
                if (test != null) test.enabled = false;   // 서버 게임에 오프라인 시험이 끼어들지 않게
            }
        }

        private MissionIntro intro;

        private void Start()
        {
            if (network == null) return;
            // 시작 연출의 "Start!"를 서버에 알려 제한시간이 그때부터 흐르게 한다(미션 추첨·카운트다운 시간은 빼고).
            intro = FindFirstObjectByType<MissionIntro>();
            if (intro != null) intro.GameplayStarted += network.ReportGameplayStarted;
            network.AttachGameScene(gameManager, localPlayer, remotePlayerPrefab, remoteRoot, survivors);
        }

        private void OnDestroy()
        {
            if (network == null) return;
            if (intro != null) intro.GameplayStarted -= network.ReportGameplayStarted;
            network.DetachGameScene();
        }

        // ───────────── 준비 대기 안내 ─────────────
        // 모두 게임 씬을 불러올 때까지(서버 GO 전) 화면 가운데에 안내를 띄운다.

        private GameObject waitingRoot;

        private void Update()
        {
            bool waiting = network != null && network.WaitingForGo;
            if (waiting && waitingRoot == null) BuildWaitingNotice();
            if (waitingRoot != null && waitingRoot.activeSelf != waiting) waitingRoot.SetActive(waiting);
        }

        private void BuildWaitingNotice()
        {
            waitingRoot = new GameObject("WaitingForPlayers", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            waitingRoot.transform.SetParent(transform, false);
            var canvas = waitingRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            var scaler = waitingRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var bg = new GameObject("Background", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            bg.transform.SetParent(waitingRoot.transform, false);
            var bgRt = (RectTransform)bg.transform;
            bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one; bgRt.offsetMin = bgRt.offsetMax = Vector2.zero;
            var image = bg.GetComponent<UnityEngine.UI.Image>();
            image.color = new Color(0f, 0f, 0f, 0.55f);
            image.raycastTarget = false;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
            textGo.transform.SetParent(waitingRoot.transform, false);
            var rt = (RectTransform)textGo.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            var text = textGo.GetComponent<TMPro.TextMeshProUGUI>();
            foreach (TMPro.TMP_Text t in FindObjectsByType<TMPro.TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.font != null && t != text) { text.font = t.font; break; }   // 한글 글꼴을 빌려 쓴다
            text.text = "다른 플레이어를 기다리는 중...";
            text.fontSize = 48f;
            text.alignment = TMPro.TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
        }
    }
}
