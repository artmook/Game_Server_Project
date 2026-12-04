/*
[ 코드 설명 ]

NetworkGameManager (초안)

1. 서버에 접속해 방 생성·입장·퇴장과 게임 시작을 요청한다.
2. 서버 메시지를 메인 스레드에서 처리해 원격 플레이어를 만들고 움직인다.
3. 내 이동(초당 10회), 행동, 점프, 공격을 서버 규격으로 보낸다.
4. STARTED의 게임 번호를 기억하고, 다른 번호의 KILL/OUT/END는 버린다.
5. 내 화면의 AI에게 맞아 죽으면 GAME|DIE로 서버에 알린다.
6. 닉네임·방장: 서버에 없는 기능이라 방 채팅(ROOM|SAY)으로 "#NICK|방장여부|닉네임"을 주고받는다.
   새 멤버가 보이면 모두 다시 알려 새로 온 사람도 이름을 받는다. 방장은 방을 만든 사람, 없으면 가장 작은 ID.
7. 술래: 서버가 STARTED 끝에 붙여 보낸 술래 ID를 그대로 쓴다. (예전의 시드 추첨은 쓰지 않는다)
8. 제한시간: 서버 TIME의 남은 초를 보관한다. 시간이 0이 되어도 클라이언트가 끝내지 않고 서버 END를 기다린다.
9. 미션: 미션을 하나 끝낼 때마다 GAME|MISSION을 보낸다. 시간 단축과 승패는 서버가 판정한다.
10. 결과: END의 승리 팀(RUNNER/TAGGER)을 GameResultReceived로 알린다. 결과 화면에서 확인을 누를 때까지
    ResultPending이 켜져 대기실을 가린다.

11. AI: 서버가 정한 AI 호스트만 AI를 움직이고 위치를 보낸다. 나머지는 그 위치를 따른다(NetworkAISync).
12. 씬 분리: LobbyScene에 있을 때(인스펙터의 Local Player가 비어 있음) 씬이 바뀌어도 살아 있는다(DontDestroyOnLoad).
    - 로비에서 STARTED를 받으면 GameScene을 불러오고, 그동안 서버 메시지를 꺼내지 않고 큐에 둔다(순서 보존).
    - GameScene의 GameSceneContext가 내 캐릭터·GameManager 등을 넘겨주면(AttachGameScene) 그때 STARTED를 처리한다.
    - 게임이 끝나 결과를 확인했거나(ConfirmResult) 게임 중 퇴장·연결 끊김이면 LobbyScene으로 돌아간다.
    - 예전처럼 한 씬에 모두 있고 Local Player가 연결되어 있으면 씬을 바꾸지 않고 기존과 똑같이 동작한다.

플레이어 생사는 서버가 판정한다. 원격 플레이어와 내 캐릭터 모두 로컬 피격으로 죽지 않고 서버 KILL로만 죽는다.
(술래의 공격만 도망자를 잡는다. 게임 중에는 내 캐릭터도 ServerAuthoritative로 둔다.)
AI는 시드로 같은 위치에 배치하지만 이후 움직임은 PC마다 다르다.
*/

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace GameServer
{
    public class NetworkGameManager : MonoBehaviour
    {
        [Header("Server")]
        [SerializeField] private string host = "127.0.0.1";
        [SerializeField] private int port = 7777;
        [SerializeField] private bool connectOnStart = true;

        [Header("References")]
        [SerializeField] private GameManager gameManager;
        [SerializeField] private Character localPlayer;
        [Tooltip("원격 플레이어 외형. AICharacter 프리팹을 그대로 넣으면 AI 조종 부품을 빼고 사용한다.")]
        [SerializeField] private Character remotePlayerPrefab;
        [SerializeField] private Transform remoteRoot;
        [Tooltip("HUD 생존 수·처치 알림. 비워 두면 씬에서 찾는다.")]
        [SerializeField] private SurvivorCounter survivors;

        [Header("Sync")]
        [SerializeField] private float moveSendInterval = 0.1f;
        [SerializeField] private bool showDebugLobby = true;

        [Header("Scenes (Local Player가 비어 있을 때 = 로비/게임 씬 분리)")]
        [SerializeField] private string lobbySceneName = "Lobby";
        [SerializeField] private string gameSceneName = "Game";
        [SerializeField] private string farmSceneName = "Farm";
        [SerializeField] private string citySceneName = "City";
        private string loadingGameSceneName;
        private Coroutine mapLoadRoutine;
        private RandomMapTransition mapTransition;
        public string SelectedGameSceneName => loadingGameSceneName;

        [Header("서버 열기 버튼")]
        [Tooltip("비워 두면 자동으로 찾는다. 못 찾을 때만 Server.exe(또는 Server 폴더·Server.csproj) 경로를 넣는다.\n" +
                 "Unity 프로젝트 폴더 기준 상대 경로도 된다(예: ../../Server/Game_Server_Project/Server).")]
        [SerializeField] private string localServerPath = "";
        public string LocalServerPath => localServerPath;

        // 씬이 바뀌어도 하나만 살아 있는 인스턴스. 로비 씬을 다시 불러와 생긴 복제본은 Awake에서 지운다.
        public static NetworkGameManager Instance { get; private set; }

        private bool useSceneFlow;          // true: 로비/게임 씬 분리 모드
        private bool sceneAttached;         // GameScene의 캐릭터·매니저가 연결되어 있다.
        private bool waitingForGameScene;   // STARTED를 받고 GameScene이 준비되기를 기다리는 중
        private bool loadingLobby;
        private string pendingStart;        // GameScene이 준비되면 처리할 STARTED

        public bool IsGameSceneAttached => sceneAttached;
        public string Host => host;
        public int Port => port;

        // ───────────── 준비 동기화 (READY → GO) ─────────────
        private const float GoFallbackSeconds = 20f;   // 서버 READY 대기(15초)보다 조금 길게
        private float goWaitStartedAt;
        public bool WaitingForGo { get; private set; }   // 다른 플레이어가 게임 씬을 다 불러오기를 기다리는 중

        // ───────────── 역할 희망 (TAGGER / RUNNER / RANDOM) ─────────────
        public const string TaggerRole = "TAGGER";
        public const string RunnerRole = "RUNNER";
        public const string RandomRole = "RANDOM";
        private const string RoleKey = "rolePreference";
        private readonly Dictionary<int, string> rolePrefs = new Dictionary<int, string>();
        private string preferredRole = RandomRole;

        public string MyRolePreference => preferredRole;
        public string GetRolePreference(int id) => rolePrefs.TryGetValue(id, out string r) ? r : RandomRole;

        // 다음 게임의 역할 희망을 정한다. 술래는 게임 시작 때 서버가 희망자 중에서 뽑는다. 다음 실행에도 기억한다.
        public void SetRolePreference(string role)
        {
            if (role != TaggerRole && role != RunnerRole && role != RandomRole) return;
            preferredRole = role;
            PlayerPrefs.SetString(RoleKey, role);
            if (RoomId != 0) Send($"ROOM|ROLE|{role}");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() => Instance = null;   // 도메인 리로드를 꺼도 이전 플레이 값이 남지 않게

        private sealed class RemotePlayer
        {
            public Character Character;
            public CharacterHealth Health;
            public RemoteCommandSource Source;
        }

        private readonly Dictionary<int, RemotePlayer> remotes = new Dictionary<int, RemotePlayer>();
        private readonly Dictionary<CharacterHealth, int> remoteIdsByHealth = new Dictionary<CharacterHealth, int>();
        private readonly List<string> logLines = new List<string>();

        private ServerConnection connection;
        private NetworkAISync aiSync;   // AI 위치 동기화 (호스트 권한)
        private CharacterHealth localHealth;
        private CharacterMove localMotor;
        private CharacterCombat localCombat;

        private float moveTimer;
        private bool attackPending;
        private int attackTarget;
        private bool suppressDieReport;
        private string joinInput = "1";
        private static readonly Rect LobbyRect = new Rect(10, 10, 320, 420);

        public string Status { get; private set; } = "미접속";
        public int MyId { get; private set; }
        public int RoomId { get; private set; }
        public int CurrentGameId { get; private set; }   // 0이면 게임 중이 아니다.
        public int LastGameId { get; private set; }      // 지금까지 받은 가장 큰 게임 번호
        public bool InGame => CurrentGameId != 0;
        public bool IsConnected => connection != null && !connection.IsClosed && MyId != 0;

        public event Action<int> GameStarted;        // 게임 번호
        public event Action<int, bool> GameEnded;    // 승자 ID(없으면 0), 내가 이겼는지
        public event Action<int, int, int> PlayerKilled; // 공격자(0 = AI), 대상, 남은 수
        public event Action<string> RequestFailed;       // 대기실에서 받은 ROOM/GAME 오류 코드
        public event Action<int> RemainingTimeChanged;   // 서버가 알려 준 남은 시간(초)
        public bool LastMissionWasBonus { get; private set; }   // 방금 받은 MISSION 알림이 보너스 미션인지
        public event Action<int, int, int> MissionReported; // 미션을 끝낸 도망자, 그 사람의 완료 수, 한 사람당 미션 수
        public event Action<GameResult> GameResultReceived; // 서버 END의 승리 팀
        public event Action TaggerHitAI;                    // 다른 화면의 술래가 AI를 때림(서버 AISTUN) — 킬 로그용
        public event Action<int> RunnerWhistled;           // 다른 도망자의 휘파람(도발) — 그 사람 위치에서 소리를 낸다

        // ───────────── 제한시간·미션·결과 ─────────────
        public const string RunnerTeam = "RUNNER";
        public const string TaggerTeam = "TAGGER";

        public readonly struct GameResult
        {
            public readonly int GameId;
            public readonly string WinnerTeam;   // RUNNER 또는 TAGGER
            public readonly string Reason;       // ALL_CAUGHT, TIME_OVER, TAGGER_LEFT
            public readonly bool LocalWasTagger;
            public readonly bool LocalWon;

            public GameResult(int gameId, string winnerTeam, string reason, bool localWasTagger, bool localWon)
            {
                GameId = gameId; WinnerTeam = winnerTeam; Reason = reason;
                LocalWasTagger = localWasTagger; LocalWon = localWon;
            }
        }

        private bool defaultLocalServerAuthoritative;   // 게임이 끝나면 내 캐릭터 체력 설정을 원래대로 돌린다.

        public int TimeLimitSeconds { get; private set; }         // STARTED의 제한시간
        public int RemainingSeconds { get; private set; } = -1;   // -1이면 아직 모른다.
        public bool ResultPending { get; private set; }           // 결과 화면을 보고 있는 중 (대기실을 가린다)
        public GameResult LastResult { get; private set; }

        // ───────────── 대기실 (닉네임·방장·술래) ─────────────
        private const string NickTag = "#NICK";
        public const int MaxNicknameLength = 10;
        private readonly Dictionary<int, string> nicknames = new Dictionary<int, string>();
        private readonly HashSet<int> hostClaims = new HashSet<int>();
        private readonly List<int> gamePlayers = new List<int>();
        private int[] members = Array.Empty<int>();
        private bool createdRoom;
        private string nickname = "";

        public string Nickname { get => nickname; set => nickname = SanitizeNickname(value); }
        public IReadOnlyList<int> Members => members;             // 방 멤버 ID (오름차순)
        public int HostId { get; private set; }
        public bool IsHost => MyId != 0 && HostId == MyId;
        public int TaggerId { get; private set; }                 // 이번 게임의 술래 (0 = 게임 아님)
        public IReadOnlyList<int> GamePlayers => gamePlayers;     // 이번 게임 참가자 ID (오름차순)
        public string GetNickname(int id) => nicknames.TryGetValue(id, out string n) && n.Length > 0 ? n : $"플레이어 {id}";

        // ───────────── 생명주기 ─────────────

        private void Awake()
        {
            // 로비 씬을 다시 불러오면 씬에 있던 복제본이 또 생긴다. 이미 살아 있는 인스턴스를 쓰고 복제본은 지운다.
            if (Instance != null && Instance != this)
            {
                enabled = false;   // Start(재접속)·OnEnable이 실행되지 않게
                Destroy(gameObject);
                return;
            }
            Instance = this;

            // 창이 포커스를 잃어도 멈추지 않게 한다. 꺼져 있으면 서버 메시지 처리·시작 연출·이동 보고가
            // 모두 멈춰, 다른 창을 보는 동안 이 클라이언트만 게임이 멈춘 것처럼 된다.
            Application.runInBackground = true;
            if (!TryGetComponent(out aiSync)) aiSync = gameObject.AddComponent<NetworkAISync>();
            if (!TryGetComponent(out LocalServerLauncher _)) gameObject.AddComponent<LocalServerLauncher>();
            preferredRole = PlayerPrefs.GetString(RoleKey, RandomRole);
            if (preferredRole != TaggerRole && preferredRole != RunnerRole) preferredRole = RandomRole;

            // Local Player가 연결되어 있으면 예전처럼 한 씬에서 동작한다. 비어 있으면 로비 씬에서 시작한 것이다.
            useSceneFlow = localPlayer == null;
            if (useSceneFlow)
            {
                if (transform.parent != null) transform.SetParent(null);   // DontDestroyOnLoad는 루트 오브젝트만 된다.
                DontDestroyOnLoad(gameObject);
            }
            else
            {
                AttachGameScene(gameManager, localPlayer, remotePlayerPrefab, remoteRoot, survivors);
            }
        }

        private void OnEnable() => SubscribeLocal();
        private void OnDisable()
        {
            UnsubscribeLocal();
            if (Instance == this) CancelMapTransition();
        }

        private void SubscribeLocal()
        {
            if (!sceneAttached) return;
            UnsubscribeLocal();   // 두 번 구독하지 않게
            localHealth.Died += HandleLocalDied;
            localCombat.AttackPerformed += HandleLocalAttack;
            localCombat.TargetHit += HandleLocalTargetHit;
            localMotor.Jumped += HandleLocalJump;
        }

        private void UnsubscribeLocal()
        {
            if (localHealth != null) localHealth.Died -= HandleLocalDied;
            if (localCombat != null)
            {
                localCombat.AttackPerformed -= HandleLocalAttack;
                localCombat.TargetHit -= HandleLocalTargetHit;
            }
            if (localMotor != null) localMotor.Jumped -= HandleLocalJump;
        }

        // ───────────── 씬 연결 (GameSceneContext가 부른다) ─────────────

        // GameScene의 내 캐릭터·매니저를 연결한다. 기다리던 STARTED가 있으면 바로 게임을 시작한다.
        public void AttachGameScene(GameManager manager, Character player, Character remotePrefab,
                                    Transform remoteParent, SurvivorCounter survivorCounter)
        {
            if (player == null || manager == null)
            {
                Debug.LogError("[NET] GameScene 연결 실패: GameManager 또는 내 캐릭터가 없습니다.");
                return;
            }
            UnsubscribeLocal();
            gameManager = manager;
            localPlayer = player;
            if (remotePrefab != null) remotePlayerPrefab = remotePrefab;
            remoteRoot = remoteParent;
            survivors = survivorCounter != null ? survivorCounter : FindFirstObjectByType<SurvivorCounter>();
            localHealth = localPlayer.GetComponent<CharacterHealth>();
            localMotor = localPlayer.GetComponent<CharacterMove>();
            localCombat = localPlayer.GetComponent<CharacterCombat>();
            defaultLocalServerAuthoritative = localHealth.ServerAuthoritative;
            aiSync.Init(this, gameManager);
            sceneAttached = true;
            CloseMapTransition();
            if (isActiveAndEnabled) SubscribeLocal();

            if (pendingStart != null)
            {
                string start = pendingStart;
                pendingStart = null;
                waitingForGameScene = false;
                HandleMessage(start);   // 큐에 남은 다음 메시지들은 다음 Update부터 순서대로 처리한다.
            }
            waitingForGameScene = false;
        }

        // GameScene이 내려갈 때 부른다. 사라질 오브젝트를 붙잡고 있지 않게 모두 놓는다.
        public void DetachGameScene()
        {
            if (!sceneAttached) return;
            if (InGame) CleanupGame();   // 정상 흐름에서는 이미 정리되어 있다.
            UnsubscribeLocal();
            sceneAttached = false;
            gameManager = null;
            localPlayer = null;
            remoteRoot = null;
            survivors = null;
            localHealth = null;
            localMotor = null;
            localCombat = null;
            aiSync.Init(this, null);
        }

        private const float GameSceneWaitLimit = 30f;
        private float waitStartedAt;

        private void LoadGameScene(int seed)
        {
            if (waitingForGameScene) return;
            loadingGameSceneName = RandomMapSelection.SceneForSeed(seed, gameSceneName, farmSceneName, citySceneName);
            if (!Application.CanStreamedLevelBeLoaded(loadingGameSceneName))
            {
                Status = "선택된 맵을 불러올 수 없습니다: " + loadingGameSceneName;
                Debug.LogError("[NET] " + Status + ". Build Profiles의 씬 목록을 확인해 주세요.");
                pendingStart = null;
                return; // Do not choose a local fallback: peers must enter the same map.
            }
            waitingForGameScene = true;
            waitStartedAt = Time.realtimeSinceStartup;
            mapLoadRoutine = StartCoroutine(ShowMapAndLoad(RandomMapSelection.IndexForSeed(seed)));
        }

        private IEnumerator ShowMapAndLoad(int selected)
        {
            mapTransition = RandomMapTransition.Show();
            yield return mapTransition.Reveal(selected);
            if (!waitingForGameScene) yield break;
            AsyncOperation op = null;
            try { op = UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(loadingGameSceneName); }
            catch (Exception ex) { Debug.LogException(ex); }
            if (op == null)
            {
                Status = "맵 로딩에 실패했습니다: " + loadingGameSceneName;
                waitingForGameScene = false;
                pendingStart = null;
                CloseMapTransition();
                mapLoadRoutine = null;
                yield break;
            }
            while (!op.isDone)
            {
                if (mapTransition != null) mapTransition.SetLoadingProgress(op.progress / .9f);
                yield return null;
            }
            // AttachGameScene normally closes this first, before the gameplay introduction.
            CloseMapTransition();
            mapLoadRoutine = null;
        }

        private void CloseMapTransition()
        {
            if (mapTransition != null) mapTransition.Close();
            mapTransition = null;
        }

        private void CancelMapTransition()
        {
            if (mapLoadRoutine != null) StopCoroutine(mapLoadRoutine);
            mapLoadRoutine = null;
            CloseMapTransition();
            waitingForGameScene = false;
            pendingStart = null;
        }

        private void LoadLobbyScene()
        {
            loadingLobby = true;
            CursorController.Unlock();   // 게임 중 퇴장·연결 끊김이어도 로비에서 바로 버튼을 누를 수 있게
            AsyncOperation op = null;
            try { op = UnityEngine.SceneManagement.SceneManager.LoadSceneAsync(lobbySceneName); }
            catch (Exception ex) { Debug.LogException(ex); }
            if (op == null)
            {
                Debug.LogError($"[NET] '{lobbySceneName}' 씬을 불러올 수 없습니다. File > Build Profiles(Build Settings)에 넣어 주세요.");
                return;   // loadingLobby를 그대로 두어 매 프레임 다시 시도하지 않는다.
            }
            op.completed += _ => loadingLobby = false;
        }

        private void Start()
        {
            // 게임 중에만 마우스를 잠근다. 로비 UI 위를 클릭할 때는 잠그지 않는다.
            CursorController.CanLock = () => InGame && !IsPointerOverLobby();
            if (connectOnStart) Connect();
        }

        private bool IsPointerOverLobby()
        {
            if (!showDebugLobby || Mouse.current == null) return false;
            Vector2 p = Mouse.current.position.ReadValue();
            return LobbyRect.Contains(new Vector2(p.x, Screen.height - p.y)); // GUI 좌표는 위가 0이다.
        }

        private void Update()
        {
            // GameScene을 불러오는 동안에는 메시지를 꺼내지 않는다. 큐에 순서대로 남아 있다가 연결 후 처리된다.
            if (connection != null)
            {
                while (connection != null && !waitingForGameScene && connection.TryDequeue(out ConnectionEvent e))
                    HandleConnectionEvent(e);
            }

            // GO를 보내지 않는 예전 서버여도 멈춰 있지 않게 일정 시간 뒤 시작한다.
            if (WaitingForGo && Time.realtimeSinceStartup - goWaitStartedAt > GoFallbackSeconds) BeginGameplay();

            // GameScene에 GameSceneContext가 없으면 영영 기다리게 되므로 일정 시간 뒤 포기한다.
            if (waitingForGameScene && Time.realtimeSinceStartup - waitStartedAt > GameSceneWaitLimit)
            {
                Debug.LogError($"[NET] '{loadingGameSceneName}'에 GameSceneContext가 없어 게임을 시작하지 못했습니다.");
                CancelMapTransition();
            }

            // 씬 분리 모드: 게임이 끝나 결과를 확인했거나(ConfirmResult) 게임 중 퇴장·연결 끊김이면 로비로 돌아간다.
            if (useSceneFlow && sceneAttached && !InGame && !ResultPending && !waitingForGameScene && !loadingLobby)
                LoadLobbyScene();

            if (InGame && localHealth != null && localHealth.IsAlive)
            {
                moveTimer -= Time.deltaTime;
                if (moveTimer <= 0f)
                {
                    moveTimer = moveSendInterval;
                    SendMove();
                }
            }
        }

        // 공격은 Update에서 AttackPerformed → TargetHit 순서로 끝나므로 프레임 끝에 한 번 보낸다.
        private void LateUpdate()
        {
            if (!attackPending) return;
            attackPending = false;
            if (!InGame || localHealth == null || !localHealth.IsAlive) return;
            Send(attackTarget > 0 ? $"GAME|ATTACK|{attackTarget}" : "GAME|ATTACK");
        }

        private void OnDestroy()
        {
            if (Instance != this) return;   // 지워지는 복제본은 살아 있는 인스턴스의 연결·마우스 규칙을 건드리지 않는다.
            CancelMapTransition();
            Instance = null;
            UnsubscribeLocal();
            CursorController.CanLock = null;
            connection?.Dispose();
        }
        private void OnApplicationQuit()
        {
            if (Instance == this || Instance == null) connection?.Dispose();
        }

        // ───────────── 요청 API (UI 버튼에서 호출) ─────────────

        public void Connect()
        {
            connection?.Dispose();
            MyId = 0;
            RoomId = 0;
            Status = $"{host}:{port} 접속 중...";
            connection = new ServerConnection();
            connection.Connect(host, port);
        }

        public void CreateRoom() => Send("ROOM|CREATE");
        public void JoinRoom(int roomId) => Send($"ROOM|JOIN|{roomId}");
        public void LeaveRoom() => Send("ROOM|LEAVE");
        public void RequestMembers() => Send("ROOM|MEMBERS");
        public void RequestStartGame() => Send("GAME|START");

        // 내 미션 하나를 끝냈다고 서버에 알린다. 횟수 제한·시간 단축·승패는 서버가 정한다.
        // 쉬운 미션은 GAME|MISSION(20초 단축), 보너스(어려운) 미션은 GAME|MISSION|BONUS(30초 단축)
        public void ReportMissionCleared(bool bonus = false)
        {
            if (!InGame || MyId == TaggerId || localHealth == null || !localHealth.IsAlive) return;
            Send(bonus ? "GAME|MISSION|BONUS" : "GAME|MISSION");
        }

        // 도망자 휘파람(도발)을 다른 사람에게 알린다. 서버가 1.5초 간격으로 막는다.
        public void SendWhistle()
        {
            if (!InGame || WaitingForGo || MyId == TaggerId || localHealth == null || !localHealth.IsAlive) return;
            Send("GAME|WHISTLE");
        }

        // 다른 플레이어 캐릭터 (휘파람 위치 등에 쓴다)
        public Character GetRemoteCharacter(int id) => remotes.TryGetValue(id, out RemotePlayer r) ? r.Character : null;

        // 결과 화면의 확인 버튼. 대기실(방 화면)로 돌아간다.
        public void ConfirmResult() => ResultPending = false;

        public bool Send(string message)
        {
            if (connection == null || connection.IsClosed) return false;
            try
            {
                return connection.Send(message);
            }
            catch (ArgumentException e)
            {
                Debug.LogError($"[NET] 보낼 수 없는 메시지: {e.Message}");
                return false;
            }
        }

        // ───────────── 서버 메시지 처리 ─────────────

        private void HandleConnectionEvent(ConnectionEvent e)
        {
            switch (e.Type)
            {
                case ConnectionEventType.Connected:
                    Status = "접속됨, ID 대기 중";
                    break;
                case ConnectionEventType.Message:
                    try
                    {
                        HandleMessage(e.Text);
                    }
                    catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is IndexOutOfRangeException)
                    {
                        Debug.LogWarning($"[NET] 해석할 수 없는 서버 메시지: {e.Text} ({ex.Message})");
                    }
                    break;
                case ConnectionEventType.Disconnected:
                    AddLog($"연결 끊김: {e.Text}");
                    if (InGame) CleanupGame();
                    MyId = 0;
                    RoomId = 0;
                    ResetRoomState();
                    Status = $"연결 끊김 ({e.Text})";
                    break;
            }
        }

        private void HandleMessage(string message)
        {
            string[] p = message.Split('|');
            if (p.Length < 2 || p[0] != "SERVER")
            {
                AddLog(message);
                return;
            }
            switch (p[1])
            {
                case "CONNECTED":
                    MyId = ParseInt(p[2]);
                    Status = $"접속됨 (내 ID {MyId})";
                    break;
                case "ROOM":
                    HandleRoom(p, message);
                    break;
                case "GAME":
                    HandleGame(p, message);
                    break;
                default:
                    AddLog(message); // RECEIVED, BROADCAST 등
                    break;
            }
        }

        private void HandleRoom(string[] p, string message)
        {
            switch (p[2])
            {
                case "CREATED":
                case "JOINED":
                    RoomId = ParseInt(p[3]);
                    ResetRoomState();
                    createdRoom = p[2] == "CREATED";
                    AddLog($"방 {RoomId} 입장");
                    AnnounceNickname();
                    RequestMembers(); // 서버는 입장을 다른 멤버에게 알리지 않으므로 바로 목록을 받는다.
                    if (preferredRole != RandomRole) Send($"ROOM|ROLE|{preferredRole}"); // 고른 역할 희망을 새 방에도 적용
                    Send("ROOM|ROLES");
                    break;
                case "ROLE": // SERVER|ROOM|ROLE|방|ID|역할
                    if (ParseInt(p[3]) != RoomId) return;
                    rolePrefs[ParseInt(p[4])] = p[5];
                    break;
                case "ROLES": // SERVER|ROOM|ROLES|방|ID:역할,...
                {
                    if (ParseInt(p[3]) != RoomId) return;
                    foreach (string item in p[4].Split(','))
                    {
                        string[] pair = item.Split(':');
                        if (pair.Length == 2) rolePrefs[ParseInt(pair[0])] = pair[1];
                    }
                    break;
                }
                case "MEMBERS": // SERVER|ROOM|MEMBERS|방|1,2,3
                {
                    if (ParseInt(p[3]) != RoomId) return; // 나가기 전에 요청한 목록
                    string[] ids = p[4].Split(',');
                    var list = new int[ids.Length];
                    bool newcomer = false;
                    for (int i = 0; i < ids.Length; i++)
                    {
                        list[i] = ParseInt(ids[i]);
                        if (Array.IndexOf(members, list[i]) < 0) newcomer = true;
                    }
                    members = list;
                    // 나간 사람의 방장 표시는 지운다. 닉네임은 남겨 둔다(먼저 도착한 새 멤버의 이름일 수 있다).
                    hostClaims.RemoveWhere(id => Array.IndexOf(members, id) < 0);
                    RecomputeHost();
                    if (newcomer)
                    {
                        AnnounceNickname(); // 새로 온 사람이 내 이름을 받게 다시 알린다.
                        Send("ROOM|ROLES"); // 새로 온 사람의 역할 희망(기본 무작위)도 받는다.
                    }
                    break;
                }
                case "MESSAGE": // SERVER|ROOM|MESSAGE|방|보낸사람|본문(| 포함 가능)
                {
                    string body = string.Join("|", p, 5, p.Length - 5);
                    string[] nick = body.Split(new[] { '|' }, 3);
                    if (nick.Length == 3 && nick[0] == NickTag)
                    {
                        int sender = ParseInt(p[4]);
                        nicknames[sender] = SanitizeNickname(nick[2]);
                        if (nick[1] == "1") hostClaims.Add(sender); else hostClaims.Remove(sender);
                        RecomputeHost();
                    }
                    else AddLog(message);
                    break;
                }
                case "ERROR": // SERVER|ROOM|ERROR|코드
                    AddLog(message);
                    RequestFailed?.Invoke(p[3]);
                    break;
                case "LEFT":
                    RoomId = 0;
                    ResetRoomState();
                    if (InGame) CleanupGame(); // 게임 중 퇴장은 서버가 OUT으로 처리한다.
                    AddLog("방 퇴장");
                    break;
                default:
                    AddLog(message);
                    break;
            }
        }

        private void HandleGame(string[] p, string message)
        {
            switch (p[2])
            {
                case "STARTED": // SERVER|GAME|STARTED|방|게임번호|시드|ID:스폰,...|술래ID|제한시간(초)
                {
                    int gameId = ParseInt(p[4]);
                    if (gameId <= LastGameId) return; // 이미 지나간 게임
                    if (useSceneFlow && !sceneAttached)
                    {
                        // 로비 씬: GameScene을 불러온 뒤(AttachGameScene) 이 메시지를 다시 처리한다.
                        pendingStart = message;
                        LoadGameScene(ParseInt(p[5]));
                        return;
                    }
                    LastGameId = gameId;
                    int tagger = p.Length > 7 ? ParseInt(p[7]) : 0;
                    int timeLimit = p.Length > 8 ? ParseInt(p[8]) : -1;
                    int aiHost = p.Length > 9 ? ParseInt(p[9]) : 0;
                    BeginGame(gameId, ParseInt(p[5]), p[6], tagger, timeLimit, aiHost);
                    break;
                }
                case "AI": // SERVER|GAME|AI|게임번호|번호:x:y:z:회전:속도:기절,...
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    aiSync.ApplySnapshot(p[4]);
                    break;
                case "AISTUN": // SERVER|GAME|AISTUN|게임번호|AI번호
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    aiSync.ApplyRemoteStun(ParseInt(p[4]));
                    TaggerHitAI?.Invoke();
                    break;
                case "AIHOST": // SERVER|GAME|AIHOST|게임번호|새 호스트 ID
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    aiSync.SetHost(ParseInt(p[4]));
                    AddLog($"AI 호스트 변경: {GetNickname(ParseInt(p[4]))}");
                    break;
                case "GO": // SERVER|GAME|GO|게임번호 — 모두 준비됨, 지금부터 시작
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    BeginGameplay();
                    break;
                case "TIME": // SERVER|GAME|TIME|게임번호|남은 초
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    RemainingSeconds = Math.Max(0, ParseInt(p[4]));
                    RemainingTimeChanged?.Invoke(RemainingSeconds);
                    break;
                case "MISSION": // SERVER|GAME|MISSION|게임번호|ID|그 사람의 완료 수|한 사람당 미션 수
                {
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    int id = ParseInt(p[4]);
                    LastMissionWasBonus = p.Length > 7 && p[7] == "BONUS";   // 보너스는 30초, 쉬운 미션은 20초 단축
                    AddLog($"{GetNickname(id)} 미션 완료 ({p[5]}/{p[6]}{(LastMissionWasBonus ? ", 보너스" : "")})");
                    MissionReported?.Invoke(id, ParseInt(p[5]), ParseInt(p[6]));
                    break;
                }
                case "WHISTLE": // SERVER|GAME|WHISTLE|ID — 도망자의 휘파람(도발)
                    if (InGame) RunnerWhistled?.Invoke(ParseInt(p[3]));
                    break;
                case "MOVE": // SERVER|GAME|MOVE|ID|x|y|z|회전|속도
                    if (InGame && remotes.TryGetValue(ParseInt(p[3]), out RemotePlayer mover))
                        mover.Source.SetState(new Vector3(ParseFloat(p[4]), ParseFloat(p[5]), ParseFloat(p[6])),
                                              ParseFloat(p[7]), ParseFloat(p[8]));
                    break;
                case "JUMP":
                    if (InGame && remotes.TryGetValue(ParseInt(p[3]), out RemotePlayer jumper))
                        jumper.Source.QueueJump();
                    break;
                case "ATTACK":
                    if (InGame && remotes.TryGetValue(ParseInt(p[3]), out RemotePlayer attacker))
                        attacker.Source.QueueAttack();
                    break;
                case "KILL": // SERVER|GAME|KILL|게임번호|공격자|대상|남은 수
                    if (ParseInt(p[3]) != CurrentGameId) return; // 이전 게임 메시지
                    ApplyKill(ParseInt(p[4]), ParseInt(p[5]), ParseInt(p[6]));
                    break;
                case "OUT": // SERVER|GAME|OUT|게임번호|ID|남은 수
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    ApplyOut(ParseInt(p[4]));
                    break;
                case "END": // SERVER|GAME|END|게임번호|승자ID(TAGGER 승리면 술래, 아니면 0)|승리 팀|이유
                {
                    if (ParseInt(p[3]) != CurrentGameId) return;
                    int winner = ParseInt(p[4]);
                    if (p.Length > 5)
                    {
                        // 술래잡기 결과. CleanupGame이 술래 정보를 지우기 전에 내 승패를 계산한다.
                        string team = p[5];
                        string reason = p.Length > 6 ? p[6] : "";
                        bool wasTagger = TaggerId != 0 && TaggerId == MyId;
                        bool won = team == TaggerTeam ? wasTagger : team == RunnerTeam && !wasTagger;
                        var result = new GameResult(CurrentGameId, team, reason, wasTagger, won);
                        AddLog($"게임 종료: {(team == TaggerTeam ? "술래" : "도망자")} 승리 ({reason})");
                        LastResult = result;
                        ResultPending = true;
                        CleanupGame(winner, won);
                        GameResultReceived?.Invoke(result);
                    }
                    else
                    {
                        AddLog(winner == 0 ? "게임 종료: 승자 없음" : winner == MyId ? "게임 종료: 승리!" : $"게임 종료: {winner} 승리");
                        CleanupGame(winner);
                    }
                    break;
                }
                case "ERROR":
                    AddLog(message); // COOLDOWN, OUT_OF_RANGE 등
                    if (!InGame) RequestFailed?.Invoke(p[3]); // 대기실의 START 실패 (NOT_ENOUGH_PLAYERS 등)
                    break;
                default:
                    AddLog(message);
                    break;
            }
        }

        // ───────────── 게임 진행 ─────────────

        private void BeginGame(int gameId, int seed, string spawnList, int taggerId, int timeLimit, int aiHost)
        {
            if (InGame) CleanupGame(); // 이전 게임의 END보다 새 STARTED가 먼저 온 경우
            CurrentGameId = gameId;
            ResultPending = false;       // 결과 화면을 보던 중 새 게임이 시작된 경우
            TimeLimitSeconds = timeLimit;
            RemainingSeconds = timeLimit;
            // 술래의 공격(서버 KILL)으로만 죽는다. 내 화면의 AI나 다른 피격으로는 죽지 않는다.
            localHealth.ServerAuthoritative = true;

            // 모든 클라이언트가 같은 시드로 AI와 플레이어 시작 위치를 만든다.
            gameManager.StartNetworkGame(seed);

            var entries = new List<(int Id, int Spawn)>();
            foreach (string item in spawnList.Split(','))
            {
                string[] pair = item.Split(':');
                entries.Add((ParseInt(pair[0]), ParseInt(pair[1])));
            }

            // 술래는 서버가 정해 STARTED에 넣어 보낸다. 모든 클라이언트가 같은 값을 받는다.
            gamePlayers.Clear();
            foreach (var (id, _) in entries) gamePlayers.Add(id);
            gamePlayers.Sort();
            TaggerId = gamePlayers.Contains(taggerId) ? taggerId : 0;
            if (TaggerId == 0) Debug.LogWarning($"[NET] 서버가 술래를 알려 주지 않았습니다 (게임 {gameId}).");

            // 내 캐릭터를 먼저 되살린 뒤 원격 플레이어를 등록해야 남은 인원 표시가 맞는다.
            foreach (var (id, spawn) in entries)
            {
                if (id != MyId) continue;
                gameManager.TryGetPlayerSpawn(spawn, out Vector3 position, out Quaternion rotation);
                localPlayer.Spawn(position, rotation);
                if (survivors != null) survivors.MarkAlive(localPlayer); // 지난 게임에서 죽었으면 다시 센다.
            }
            foreach (var (id, spawn) in entries)
            {
                if (id == MyId) continue;
                gameManager.TryGetPlayerSpawn(spawn, out Vector3 position, out Quaternion rotation);
                CreateRemote(id, position, rotation);
            }

            // AI는 서버가 정한 호스트만 움직이고, 나머지는 호스트가 보낸 위치를 따른다.
            // (예전 서버라 호스트를 알려 주지 않으면 가장 작은 ID를 호스트로 본다.)
            aiSync.BeginGame(aiHost != 0 ? aiHost : (gamePlayers.Count > 0 ? gamePlayers[0] : MyId));

            moveTimer = 0f; // 시작 위치를 바로 보고해야 서버가 공격 거리를 판정할 수 있다.
            attackPending = false;
            AddLog($"게임 {gameId} 준비 ({entries.Count}명)");

            // 준비 동기화: 다 불러왔다고 서버에 알리고, 모두 준비되어 GO가 오면 시작 연출(GameStarted)을 튼다.
            // 그동안은 조작을 막아 둔다. (GO를 모르는 예전 서버면 GoFallbackSeconds 뒤에 그냥 시작한다)
            WaitingForGo = true;
            goWaitStartedAt = Time.realtimeSinceStartup;
            GameFlow.ControlsLocked = true;
            Send("GAME|READY");
        }

        // 시작 연출이 끝나 "Start!"가 떴다. 서버는 이때부터 제한시간을 센다(게임당 한 번).
        public void ReportGameplayStarted()
        {
            if (!InGame || WaitingForGo || playReported) return;
            playReported = Send("GAME|PLAY");
        }

        private bool playReported;

        private void BeginGameplay()
        {
            playReported = false;
            if (!WaitingForGo) return;
            WaitingForGo = false;
            AddLog($"게임 {CurrentGameId} 시작");
            GameStarted?.Invoke(CurrentGameId);
        }

        private void CreateRemote(int id, Vector3 position, Quaternion rotation)
        {
            // 비활성 부모 아래에서 만들면 Awake 전에 AI 조종 부품을 바꿔 끼울 수 있다.
            var holder = new GameObject("RemoteSpawnHolder");
            holder.SetActive(false);
            Character character = Instantiate(remotePlayerPrefab, holder.transform);
            NavAIInputSource ai = character.GetComponent<NavAIInputSource>();
            if (ai != null) DestroyImmediate(ai);
            NavMeshAgent agent = character.GetComponent<NavMeshAgent>();
            if (agent != null) DestroyImmediate(agent);
            RemoteCommandSource source = character.GetComponent<RemoteCommandSource>();
            if (source == null) source = character.gameObject.AddComponent<RemoteCommandSource>();
            CharacterHealth health = character.GetComponent<CharacterHealth>();
            health.ServerAuthoritative = true; // 내 화면의 피격으로는 죽지 않는다.
            character.gameObject.tag = "Player";
            character.name = $"Remote Player {id}";
            character.transform.SetParent(remoteRoot, false); // 여기서 활성화되어 Awake가 실행된다.
            Destroy(holder);

            character.Spawn(position, rotation);
            source.PlayerId = id;
            remotes[id] = new RemotePlayer { Character = character, Health = health, Source = source };
            remoteIdsByHealth[health] = id;
            gameManager.Register_Player(character);
            // HUD 생존 수와 처치 알림 이름. 게임이 끝나 Destroy되면 Character.OnDestroy가 등록을 푼다.
            if (survivors != null) survivors.Register(character, GetNickname(id));
        }

        private void ApplyKill(int attacker, int target, int remaining)
        {
            GameObject attackerObject = attacker == MyId ? localPlayer.gameObject
                : remotes.TryGetValue(attacker, out RemotePlayer a) ? a.Character.gameObject : null;
            if (target == MyId)
            {
                // 서버가 이미 판정한 죽음이므로 DIE를 다시 보내지 않는다.
                suppressDieReport = true;
                try { localHealth.ApplyServerDeath(attackerObject, playEffect: true); }
                finally { suppressDieReport = false; }
            }
            else if (remotes.TryGetValue(target, out RemotePlayer victim))
            {
                victim.Health.ApplyServerDeath(attackerObject, playEffect: attacker == MyId);
            }
            AddLog(attacker == 0 ? $"{target} 탈락 (AI)" : $"{attacker} → {target} 처치 (남은 {remaining}명)");
            PlayerKilled?.Invoke(attacker, target, remaining);
        }

        private void ApplyOut(int id)
        {
            if (remotes.TryGetValue(id, out RemotePlayer player))
                player.Health.ApplyServerDeath(null, playEffect: false);
            AddLog($"{id} 이탈");
        }

        // END뿐 아니라 연결 끊김·퇴장·새 STARTED로 끝나도 GameEnded를 알린다(시작 연출·미션 진행·역할 안내 정리).
        // iWon: 팀 승패(술래잡기 END)를 넘기면 그 값을, 없으면 예전처럼 승자 ID로 판단한다.
        private void CleanupGame(int winner = 0, bool? iWon = null)
        {
            foreach (RemotePlayer remote in remotes.Values)
            {
                gameManager.Unregister_Player(remote.Character);
                Destroy(remote.Character.gameObject);
            }
            remotes.Clear();
            remoteIdsByHealth.Clear();
            aiSync.EndGame();   // AI를 원래(NavAIInputSource)대로 돌린 뒤 풀에 반납한다.
            gameManager.End_Game();
            CurrentGameId = 0;
            WaitingForGo = false;
            TaggerId = 0;
            gamePlayers.Clear();
            attackPending = false;
            RemainingSeconds = -1;
            localHealth.ServerAuthoritative = defaultLocalServerAuthoritative;
            // 대기실에서 다시 움직일 수 있게 내 캐릭터를 되살린다.
            if (!localHealth.IsAlive)
                localPlayer.Spawn(localPlayer.transform.position, localPlayer.transform.rotation);
            if (survivors != null) survivors.MarkAlive(localPlayer);
            GameEnded?.Invoke(winner, iWon ?? (winner != 0 && winner == MyId));
        }

        // ───────────── 내 캐릭터 → 서버 ─────────────

        private void SendMove()
        {
            Transform t = localPlayer.transform;
            Vector3 p = t.position;
            float speed = Mathf.Clamp(localMotor.PlanarSpeed, 0f, 20f);
            Send($"GAME|MOVE|{F(p.x)}|{F(p.y)}|{F(p.z)}|{F(t.eulerAngles.y)}|{F(speed)}");
        }

        private void HandleLocalAttack()
        {
            if (!InGame) return;
            attackPending = true;
            attackTarget = 0;
        }

        private void HandleLocalTargetHit(IDamageable target)
        {
            // 원격 플레이어를 맞혔으면 대상 ID를 붙여 서버 판정을 요청한다. AI는 대상 없이 보낸다.
            if (target is CharacterHealth health && remoteIdsByHealth.TryGetValue(health, out int id))
                attackTarget = id;
            else if (InGame && target is CharacterHealth aiHealth)
                aiSync.ReportLocalHit(aiHealth);   // AI 기절을 다른 화면에도 알린다.
        }

        private void HandleLocalJump()
        {
            if (InGame && localHealth.IsAlive) Send("GAME|JUMP");
        }

        private void HandleLocalDied(HitInfo hit)
        {
            // 내 화면의 AI에게 맞은 경우만 직접 알린다. 서버 KILL로 죽은 경우는 제외한다.
            if (!InGame || suppressDieReport) return;
            Send("GAME|DIE");
        }

        // ───────────── 대기실 ─────────────

        private void ResetRoomState()
        {
            members = Array.Empty<int>();
            nicknames.Clear();
            hostClaims.Clear();
            rolePrefs.Clear();
            createdRoom = false;
            HostId = 0;
        }

        private void AnnounceNickname()
        {
            if (RoomId == 0) return;
            nicknames[MyId] = Nickname;
            if (createdRoom) hostClaims.Add(MyId);
            Send($"ROOM|SAY|{NickTag}|{(createdRoom ? 1 : 0)}|{(Nickname.Length > 0 ? Nickname : "-")}"); // 빈 본문은 서버가 거부한다.
        }

        // 방을 만든 사람이 남아 있으면 그 사람, 없으면 가장 작은 ID가 방장이다. (모든 클라이언트가 같은 결과)
        // shortcut: 서버는 방장을 모르므로 GAME|START 권한은 클라이언트 UI로만 막는다. 서버에 방장이 생기면 그 값으로 바꾼다.
        private void RecomputeHost()
        {
            HostId = 0;
            foreach (int id in members)
                if (hostClaims.Contains(id)) { HostId = id; return; }
            if (members.Length > 0) HostId = members[0];
        }

        // 다른 사람이 보낸 이름은 리치 텍스트 태그와 줄바꿈을 빼고 길이를 자른다.
        public static string SanitizeNickname(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value == "-") return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c in value.Trim())
                if (c != '<' && c != '>' && c != '|' && !char.IsControl(c)) sb.Append(c);
            string s = sb.ToString().Trim();
            return s.Length > MaxNicknameLength ? s.Substring(0, MaxNicknameLength) : s;
        }

        // ───────────── 유틸 ─────────────

        private static int ParseInt(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
        private static float ParseFloat(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private void AddLog(string line)
        {
            Debug.Log($"[NET] {line}");
            logLines.Add(line);
            if (logLines.Count > 8) logLines.RemoveAt(0);
        }

        // 테스트용 임시 로비 UI. 게임 중에는 ESC로 마우스를 풀고 누른다.
        private void OnGUI()
        {
            if (!showDebugLobby) return;
            GUILayout.BeginArea(LobbyRect, GUI.skin.box);
            GUILayout.Label(Status);
            GUILayout.Label($"방: {(RoomId == 0 ? "-" : RoomId.ToString())}   게임: {(InGame ? CurrentGameId.ToString() : "-")}");
            if (!IsConnected)
            {
                if (GUILayout.Button("서버 접속")) Connect();
            }
            else if (RoomId == 0)
            {
                if (GUILayout.Button("방 만들기")) CreateRoom();
                GUILayout.BeginHorizontal();
                joinInput = GUILayout.TextField(joinInput, GUILayout.Width(80));
                if (GUILayout.Button("입장") && int.TryParse(joinInput, out int id)) JoinRoom(id);
                GUILayout.EndHorizontal();
            }
            else
            {
                if (!InGame && GUILayout.Button("게임 시작")) RequestStartGame();
                if (GUILayout.Button("멤버 보기")) RequestMembers();
                if (GUILayout.Button("방 나가기")) LeaveRoom();
            }
            foreach (string line in logLines) GUILayout.Label(line);
            GUILayout.EndArea();
        }
    }
}
