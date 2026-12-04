/*
[ 코드 설명 ]

MissionIntro

1. 게임이 시작되면 시작 연출을 진행한다: 미션 3개 추첨(룰렛) → 왼쪽 위 미션 표시 → 5,4,3,2,1 Start!
2. 술래에게는 미션 룰렛과 미션 표시를 보여주지 않는다. 대신 같은 시간 동안 "도망자들이 미션을 뽑고 있어요"
   안내를 보여 주고, 모든 플레이어의 카운트다운이 동시에 시작된다.
3. 클라이언트 기능만 담는다. 네트워크 코드는 고치지 않고, 이미 있는 공개 이벤트만 구독한다.
   - 미션: 네트워크 게임이면 게임 번호로 뽑는다(모든 클라이언트가 같은 번호를 받으므로 같은 미션).
   - 술래: 네트워크 게임이면 서버가 STARTED로 알려 준 술래(NetworkGameManager.TaggerId)를 쓴다.
     오프라인 시험(Test)에서는 LocalIsTagger 값을 쓴다.
   - 미션을 하나 끝낼 때마다 NetworkGameManager.ReportMissionCleared로 서버에 알린다(남은 시간 20초 단축).
4. 연출 동안 GameFlow.ControlsLocked로 조작을 막고, "Start!"가 뜨는 순간 풀어 게임을 시작한다.
5. 다른 곳에서 직접 연출을 틀고 싶으면 Play(술래 여부, 미션 번호들)를 부른다. (Test가 이걸로 시험한다.)
6. 역할 규칙(도망자 = 술래가 아닌 플레이어):
   - 공격해도 피해가 없다(AI도 다른 플레이어도 죽일 수 없다). CharacterCombat.CanDealDamage를 끈다.
   - 오른쪽 아래 공격 버튼 UI를 숨긴다.
   게임이 끝나면 둘 다 원래대로 돌린다.
   술래: AI를 잘못 때리면 CharacterCombat이 오인 공격 쿨타임(wrongHitCooldown, 기본 8초)을 건다(패널티는 이것 하나).
7. "Start!" 이후 미션마다 MissionTracker로 진행도를 센다. 하나를 채우면 그 줄이 초록색으로 바뀌며 튀고,
   쉬운 미션 2개를 다 채우면 제목이 MISSION CLEAR로 바뀌며 표시 전체가 튄다(보너스는 안 해도 된다).
8. 미션 구성: 쉬운 미션 2개 + 보너스(어려운) 미션 1개
   - 쉬운 미션: 모든 맵 공통 목록(easyMissions)에서 겹치지 않게 2개
   - 보너스 미션: 지금 맵(씬 이름 Farm / City / Game=해변)의 보너스 목록에서 1개. 주황색 칸으로 표시한다.
     농장: 밭 위 점프 3번 / 나무 위 5초, 도시: 분수대 4바퀴 / 술래 시야 7초, 해변: 파라솔 밑 점프 3번 / 바위 위 점프 2번.
     해도 되고 안 해도 된다. 끝내면 서버에 GAME|MISSION|BONUS를 보내 남은 시간이 30초 줄어든다(쉬운 미션은 20초).
   - 네트워크 게임은 게임 번호로 뽑아 모든 도망자가 같은 미션을 받는다.
*/

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GameServer
{
    public class MissionIntro : MonoBehaviour
    {
        [SerializeField] private MissionIntroView view;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private NetworkGameManager network;   // 없으면 GameManager 시작만 본다.
        [Tooltip("내 캐릭터. 비워 두면 PlayerInputSource가 붙은 캐릭터를 찾는다.")]
        [SerializeField] private Character localPlayer;

        [Header("쉬운 미션 목록 (모든 맵 공통, 모든 클라이언트가 같아야 함) — 이 중 2개")]
        [SerializeField] private MissionDefinition[] easyMissions =
        {
            new MissionDefinition("점프 10번 하기", MissionGoal.Jump, 10),
            new MissionDefinition("연속 점프 5번 하기", MissionGoal.ConsecutiveJumps, 5),
            new MissionDefinition("10초 동안 달리기", MissionGoal.RunSeconds, 10),
            new MissionDefinition("15초 동안 가만히 있기", MissionGoal.StandStillSeconds, 15),
        };
        private const int EasyPerGame = 2;

        // 보너스(어려운) 미션: 맵(씬 이름)마다 2개 중 1개. 장소 판정은 MapMissionZones.
        private static MissionDefinition[] BonusMissionsFor(string sceneName)
        {
            switch (sceneName)
            {
                case "Farm":
                    return new[]
                    {
                        new MissionDefinition("밭 위에서 점프 3번 하기", MissionGoal.FieldJumps, 3),
                        new MissionDefinition("나무 위에 올라가서 5초 있기", MissionGoal.TreeStand, 5),
                    };
                case "City":
                    return new[]
                    {
                        new MissionDefinition("분수대 4바퀴 돌기", MissionGoal.FountainLaps, 4),
                        new MissionDefinition("술래 시야 안에서 7초 버티기", MissionGoal.TaggerSight, 7),
                    };
                case "Game":   // 해변
                    return new[]
                    {
                        new MissionDefinition("파라솔 밑에서 점프 3번 하기", MissionGoal.ParasolJump, 3),
                        new MissionDefinition("바위 위에 올라가서 점프 2번 하기", MissionGoal.RockJump, 2),
                    };
                default:
                    return Array.Empty<MissionDefinition>();
            }
        }

        [Header("연출 시간")]
        [SerializeField] private float spinTime = 3.6f;      // 룰렛이 돌기 시작해 마지막 줄이 멈출 때까지
        [SerializeField] private float resultHold = 1.2f;    // 걸린 미션을 보여주는 시간
        [SerializeField] private int countdownFrom = 5;

        [Header("술래")]
        [Tooltip("이번 게임에서 내가 술래인지. 서버가 술래를 알려 주게 되면 게임 시작 전에 이 값을 넣는다.")]
        [SerializeField] private bool localIsTagger;

        private Coroutine running;
        private readonly List<MissionTracker> trackers = new List<MissionTracker>();
        private MissionDefinition[] current = Array.Empty<MissionDefinition>();
        private int bonusIndex = -1;                         // current에서 보너스 미션 줄 번호(없으면 -1)
        private CharacterCombat localCombat;
        private UIView[] huds = Array.Empty<UIView>();   // 오른쪽 아래 공격 버튼이 있는 HUD (씬에 여러 개일 수 있어 전부)
        private bool defaultCanDealDamage = true;

        public bool LocalIsTagger { get => localIsTagger; set => localIsTagger = value; }
        public bool IsLocalTagger { get; private set; }       // 지금 진행 중인 게임 기준
        public IReadOnlyList<MissionDefinition> CurrentMissions => current;
        public int MissionCount => easyMissions.Length;
        public bool IsBonusMission(int index) => index >= 0 && index == bonusIndex;
        public bool IsIntroPlaying => running != null;
        public bool AllMissionsCleared { get; private set; }

        public event Action IntroStarted;                    // 시작 연출이 (다시) 시작되는 순간 → 라운드 초기화
        public event Action GameplayStarted;                 // "Start!" 순간
        public event Action<int> MissionCleared;             // 클리어한 미션 줄 번호(0부터)
        public event Action AllCleared;

        private int EasyCount => Mathf.Clamp(Mathf.Min(EasyPerGame, easyMissions.Length), 0, view != null ? view.MaxMissions : 0);

        private void Awake()
        {
            if (view == null) view = GetComponent<MissionIntroView>();
            if (gameManager == null) gameManager = FindFirstObjectByType<GameManager>();
            if (network == null) network = FindFirstObjectByType<NetworkGameManager>();
            huds = FindObjectsByType<UIView>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (localPlayer == null)
            {
                var input = FindFirstObjectByType<PlayerInputSource>();
                if (input != null) localPlayer = input.GetComponent<Character>();
            }
            if (localPlayer != null && localPlayer.TryGetComponent(out localCombat))
                defaultCanDealDamage = localCombat.CanDealDamage;

            view.HideAll();   // 편집 화면에서는 보이던 미리보기를 실행할 때 숨긴다.
        }

        private void Update()
        {
            foreach (MissionTracker t in trackers) t.Tick(Time.deltaTime);
        }

        private void OnEnable()
        {
            if (gameManager != null) gameManager.GameStarted += HandleLocalGameStarted;
            if (network != null)
            {
                network.GameStarted += HandleNetworkGameStarted;
                network.GameEnded += HandleNetworkGameEnded;
            }
        }

        private void OnDisable()
        {
            if (gameManager != null) gameManager.GameStarted -= HandleLocalGameStarted;
            if (network != null)
            {
                network.GameStarted -= HandleNetworkGameStarted;
                network.GameEnded -= HandleNetworkGameEnded;
            }
            Cancel();
        }

        // GameManager.GameStarted는 네트워크 게임에서도 먼저 불린다. 그때는 네트워크 쪽 이벤트를 기다린다.
        private void HandleLocalGameStarted()
        {
            if (network != null && network.InGame) return;
            Play(localIsTagger);
        }

        // 게임 번호는 모든 클라이언트가 같으므로 미션도 같게 나온다.
        // 술래는 서버가 정해 NetworkGameManager에 넣어 둔 값을 쓴다(모든 클라이언트가 같다).
        private void HandleNetworkGameStarted(int gameId) =>
            PlayWith(network.TaggerId != 0 ? network.TaggerId == network.MyId : localIsTagger, null, new System.Random(gameId));

        private void HandleNetworkGameEnded(int winner, bool iWon) => Cancel();

        // 시작 연출을 처음부터 튼다. missionIndices(쉬운 미션 번호)가 비었거나 틀리면 무작위로 겹치지 않게 고른다.
        public void Play(bool isTagger, int[] missionIndices = null) => PlayWith(isTagger, missionIndices, new System.Random());

        private void PlayWith(bool isTagger, int[] missionIndices, System.Random rng)
        {
            if (EasyCount == 0) { Debug.LogWarning("MissionIntro: 미션 목록이나 미션 UI가 비어 있습니다."); return; }
            int[] picks = IsValid(missionIndices) ? missionIndices : PickMissions(rng);
            MissionDefinition[] bonusPool = view != null && view.MaxMissions > picks.Length
                ? BonusMissionsFor(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name)
                : Array.Empty<MissionDefinition>();
            int bonusPick = bonusPool.Length > 0 ? rng.Next(bonusPool.Length) : -1;

            Cancel();
            IsLocalTagger = isTagger;
            // 내가 술래면 술래 = 내 캐릭터. 도망자면 내 캐릭터를 술래에서 뺀다(다른 술래 정보는 그대로 둔다).
            if (isTagger) RoundRoles.Tagger = localPlayer;
            else if (RoundRoles.Tagger == localPlayer) RoundRoles.Tagger = null;
            current = new MissionDefinition[picks.Length + (bonusPick >= 0 ? 1 : 0)];
            for (int i = 0; i < picks.Length; i++) current[i] = easyMissions[picks[i]];
            bonusIndex = bonusPick >= 0 ? picks.Length : -1;
            if (bonusPick >= 0) current[bonusIndex] = bonusPool[bonusPick];

            // 룰렛: 쉬운 미션 줄은 쉬운 목록에서, 보너스 줄은 이 맵의 보너스 목록에서 돈다.
            string[] easyTexts = Texts(easyMissions);
            var reelItems = new string[current.Length][];
            var targets = new int[current.Length];
            for (int i = 0; i < picks.Length; i++) { reelItems[i] = easyTexts; targets[i] = picks[i]; }
            if (bonusIndex >= 0) { reelItems[bonusIndex] = Texts(bonusPool); targets[bonusIndex] = bonusPick; }

            AllMissionsCleared = false;
            ApplyRole(isTagger);
            running = StartCoroutine(Run(reelItems, targets));
            IntroStarted?.Invoke();
        }

        private int[] PickMissions(System.Random rng)
        {
            var pool = new List<int>();
            for (int i = 0; i < easyMissions.Length; i++) pool.Add(i);
            var picks = new int[EasyCount];
            for (int i = 0; i < picks.Length; i++)
            {
                int k = rng.Next(pool.Count);
                picks[i] = pool[k];
                pool.RemoveAt(k);
            }
            return picks;
        }

        private bool IsValid(int[] indices)
        {
            if (indices == null || indices.Length == 0 || indices.Length > EasyCount) return false;
            foreach (int i in indices) if (i < 0 || i >= easyMissions.Length) return false;
            return true;
        }

        private IEnumerator Run(string[][] reelItems, int[] targets)
        {
            GameFlow.ControlsLocked = true;

            if (IsLocalTagger)
            {
                // 술래는 미션을 볼 수 없다. 룰렛이 도는 시간만큼 "미션을 뽑는 중" 안내를 보여 주고 카운트다운을 맞춘다.
                yield return view.PlayTaggerNotice(MissionIntroView.RouletteLength(spinTime, resultHold));
            }
            else
            {
                view.SetBonusReel(bonusIndex);   // 보너스 줄은 룰렛에서도 주황색
                yield return view.PlayRoulette(reelItems, targets, spinTime, resultHold);
                var texts = new string[current.Length];
                var progress = new string[current.Length];
                for (int i = 0; i < current.Length; i++)
                {
                    texts[i] = RowText(i);
                    progress[i] = ProgressText(0f, current[i]);
                }
                view.ShowMissions(texts, progress);
                for (int i = 0; i < current.Length; i++) view.SetRowBonus(i, i == bonusIndex);
            }

            yield return view.PlayCountdown(countdownFrom, () =>
            {
                GameFlow.ControlsLocked = false;
                if (!IsLocalTagger) BeginTracking();
                GameplayStarted?.Invoke();
            });
            running = null;
        }

        // 게임이 끝나거나 새 게임이 시작되면 연출을 멈추고 화면을 비운다.
        public void Cancel()
        {
            if (running != null) StopCoroutine(running);
            running = null;
            GameFlow.ControlsLocked = false;
            StopTracking();
            RestoreRole();
            if (view != null)
            {
                view.StopAllCoroutines();
                view.HideAll();
            }
        }

        // ───────────── 역할 ─────────────

        // 도망자(술래 아님): 공격 피해 없음 + 공격 버튼 숨김
        private void ApplyRole(bool isTagger)
        {
            if (localCombat != null) localCombat.CanDealDamage = isTagger && defaultCanDealDamage;
            foreach (UIView hud in huds) if (hud != null) hud.SetSkillVisible(isTagger);
        }

        private void RestoreRole()
        {
            if (localCombat != null) localCombat.CanDealDamage = defaultCanDealDamage;
            foreach (UIView hud in huds) if (hud != null) hud.SetSkillVisible(true);
        }

        // ───────────── 미션 진행 ─────────────

        private void BeginTracking()
        {
            StopTracking();
            for (int i = 0; i < current.Length; i++)
            {
                int index = i;
                var tracker = new MissionTracker();
                tracker.ProgressChanged += (value, goal) =>
                    view.SetMissionRow(index, RowText(index), ProgressText(value, current[index]), false);
                tracker.Cleared += () => HandleMissionCleared(index);
                trackers.Add(tracker);
                tracker.Begin(current[i], localPlayer);
            }
        }

        private void StopTracking()
        {
            foreach (MissionTracker t in trackers) t.Stop();
            trackers.Clear();
        }

        private void HandleMissionCleared(int index)
        {
            MissionDefinition m = current[index];
            view.SetMissionRow(index, RowText(index), ProgressText(m.amount, m), true);
            view.PlayRowBounce(index);
            MissionCleared?.Invoke(index);
            // 네트워크 게임이면 서버에 알린다. 시간 단축(쉬운 20초, 보너스 30초)과 승패는 서버가 정한다.
            if (network != null && network.InGame) network.ReportMissionCleared(index == bonusIndex);

            // 쉬운 미션을 다 하면 MISSION CLEAR (보너스는 안 해도 된다)
            if (AllMissionsCleared) return;
            for (int i = 0; i < trackers.Count; i++) if (i != bonusIndex && !trackers[i].IsCleared) return;
            AllMissionsCleared = true;
            view.ShowAllCleared();
            AllCleared?.Invoke();
        }

        private static string ProgressText(float value, MissionDefinition m) =>
            $"{Mathf.FloorToInt(value)}/{Mathf.RoundToInt(m.amount)}{m.Unit}";

        // 보너스 줄은 앞에 "보너스" 표시를 붙인다.
        private string RowText(int index) =>
            index == bonusIndex ? $"<b>보너스</b>  {current[index].text}" : current[index].text;

        private static string[] Texts(MissionDefinition[] list)
        {
            var texts = new string[list.Length];
            for (int i = 0; i < texts.Length; i++) texts[i] = list[i].text;
            return texts;
        }
    }
}
