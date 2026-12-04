/*
[ 코드 설명 ]

GameAudio (배경음·효과음)

실행하면 자동으로 하나 만들어져 씬이 바뀌어도 유지된다(씬·프리팹 수정 불필요).
소리 파일은 Assets/Resources/Audio/ 에서 이름으로 불러온다. 파일을 같은 이름으로 바꿔 넣으면 소리가 바뀐다.

1. 배경음
   - 로비(대기실 화면): bgm_lobby_loop
   - 게임 중(서버 게임 또는 단독 테스트): bgm_game_loop (64초 루프라 5분 내내 이어진다)
   - 결과 화면이 떠 있는 동안은 배경음을 줄인다. 곡이 바뀔 때는 부드럽게 넘어간다.
2. 효과음 (기존 코드는 고치지 않고 이미 있는 이벤트만 듣는다)
   - 버튼 클릭      : 씬에 있는 모든 Button (실행 중에 만들어진 버튼 포함)
   - 휘두르기       : 술래의 CharacterCombat.AttackPerformed만(내가 술래면 그대로, 다른 화면의 술래는 위치 소리).
                      도망자 공격(쿨타임 없음·AI 흉내)은 소리를 내지 않는다. 0.4초 안의 연타는 한 번만 낸다.
   - 도망자 잡힘    : 서버 KILL(NetworkGameManager.PlayerKilled), 단독 테스트는 플레이어 쓰러짐
   - AI 기절        : AI가 쓰러질 때(CharacterHealth.AnyDied). 그 AI 위치에서 난다
   - 카운트다운·Start: MissionIntroView.CountdownTick (5~1, 0 = Start!)
   - 미션 완료      : 내 미션(MissionIntro.MissionCleared), 다른 도망자의 미션(MissionReported)은 작게
   - 시간 경고      : 남은 시간 10초부터 1초마다
   - 승리·패배      : RoundManager.ResultShown (내 역할과 승리 팀으로 판단)
   - 휘파람         : 도망자가 마우스 왼쪽을 누르면 도발 휘파람(다른 사람에게는 그 위치에서, 1.5초 간격).
                      또 "Start!"부터 1분마다 살아 있는 도망자 모두의 위치에서 휘파람이 울린다(술래가 찾기 쉽게).
                      화면 위쪽에 다음 휘파람까지 남은 초(60 → 0)를 보여 주고, 울리면 다시 60부터 줄어든다.
3. 볼륨: GameAudio.BgmVolume, GameAudio.SfxVolume (0~1, 저장됨). 설정 화면을 만들면 여기에 연결한다.
*/

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace GameServer
{
    public class GameAudio : MonoBehaviour
    {
        private const string BgmKey = "bgmVolume";
        private const string SfxKey = "sfxVolume";
        private const float ResultDuck = 0.35f;     // 결과 화면에서 배경음 비율
        private const float FadeSpeed = 1.5f;       // 초당 볼륨 변화
        private const int WarningSeconds = 10;
        private const float SwingMinInterval = 0.4f;   // 휘두르기 소리 최소 간격(초)
        private const float WhistleCooldown = 1.5f;    // 도발 휘파람 간격(서버와 같다)
        private const float WhistleInterval = 60f;     // 1분마다 도망자 위치 휘파람
        private const float WhistleHearDistance = 80f; // 휘파람은 멀리서도 들리게

        public static GameAudio Instance { get; private set; }

        public static float BgmVolume
        {
            get => PlayerPrefs.GetFloat(BgmKey, 0.5f);
            set => PlayerPrefs.SetFloat(BgmKey, Mathf.Clamp01(value));
        }

        public static float SfxVolume
        {
            get => PlayerPrefs.GetFloat(SfxKey, 0.8f);
            set => PlayerPrefs.SetFloat(SfxKey, Mathf.Clamp01(value));
        }

        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private AudioSource music;
        private AudioSource sfx;
        private AudioClip wantedMusic;
        private float musicFade = 1f;   // 곡 전환용 0~1

        private readonly HashSet<int> hookedButtons = new HashSet<int>();
        private readonly HashSet<CharacterCombat> hookedCombats = new HashSet<CharacterCombat>();
        private float scanTimer;
        private int lastWarnSecond = -1;

        private NetworkGameManager network;
        private MissionIntro intro;
        private RoundManager round;
        private GameManager gameManager;
        private LobbyView lobbyView;
        private Character localPlayer;
        private float lastTaunt = -10f;
        private bool roundActive;          // "Start!" 이후 진행 중
        private float nextWhistleAt;

        // ───────────── 자동 생성 ─────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Instance != null) return;
            var go = new GameObject("GameAudio");
            DontDestroyOnLoad(go);
            go.AddComponent<GameAudio>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            music = gameObject.AddComponent<AudioSource>();
            music.loop = true;
            music.playOnAwake = false;
            music.spatialBlend = 0f;
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.spatialBlend = 0f;
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += HandleSceneLoaded;
            CharacterHealth.AnyDied += HandleAnyDied;
            MissionIntroView.CountdownTick += HandleCountdown;
            BindScene();
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            CharacterHealth.AnyDied -= HandleAnyDied;
            MissionIntroView.CountdownTick -= HandleCountdown;
            UnbindScene();
            BindNetwork(null);
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            UnbindScene();
            BindScene();
            scanTimer = 0f;
        }

        // ───────────── 씬 오브젝트 연결 ─────────────

        private void BindScene()
        {
            intro = FindFirstObjectByType<MissionIntro>();
            round = FindFirstObjectByType<RoundManager>();
            gameManager = FindFirstObjectByType<GameManager>();
            lobbyView = FindFirstObjectByType<LobbyView>();
            var input = FindFirstObjectByType<PlayerInputSource>();
            localPlayer = input != null ? input.GetComponent<Character>() : null;
            roundActive = false;
            if (intro != null)
            {
                intro.GameplayStarted += HandleGameplayStarted;
                intro.IntroStarted += HandleIntroStarted;
            }
            if (intro != null) intro.MissionCleared += HandleLocalMission;
            if (round != null) round.ResultShown += HandleResult;
        }

        private void UnbindScene()
        {
            if (intro != null)
            {
                intro.GameplayStarted -= HandleGameplayStarted;
                intro.IntroStarted -= HandleIntroStarted;
            }
            if (intro != null) intro.MissionCleared -= HandleLocalMission;
            if (round != null) round.ResultShown -= HandleResult;
            intro = null;
            round = null;
            gameManager = null;
            lobbyView = null;
            hookedCombats.Clear();
            hookedButtons.Clear();
        }

        private void BindNetwork(NetworkGameManager value)
        {
            if (network == value) return;
            if (network != null)
            {
                network.PlayerKilled -= HandlePlayerKilled;
                network.MissionReported -= HandleRemoteMission;
                network.RunnerWhistled -= HandleRemoteWhistle;
            }
            network = value;
            if (network != null)
            {
                network.PlayerKilled += HandlePlayerKilled;
                network.MissionReported += HandleRemoteMission;
                network.RunnerWhistled += HandleRemoteWhistle;
            }
        }

        private bool Online => network != null && network.InGame;

        // ───────────── 매 프레임 ─────────────

        private void Update()
        {
            BindNetwork(NetworkGameManager.Instance);

            scanTimer -= Time.unscaledDeltaTime;
            if (scanTimer <= 0f)
            {
                scanTimer = 0.5f;
                HookButtons();
                HookCombats();
            }

            UpdateMusic();
            UpdateTimeWarning();
            UpdateTaunt();
            UpdatePeriodicWhistle();
            UpdateWhistleLabel();
        }

        private void UpdateMusic()
        {
            // 게임 씬: 서버 게임 중·결과 화면, 또는 단독 테스트 진행 중
            bool inGame = Online || (network != null && network.ResultPending) || GameFlow.RoundOver ||
                          (gameManager != null && gameManager.IsPlaying && network == null);
            // 로비 씬: GameManager가 없고 대기실 화면이 있다 (게임 씬의 역할 안내용 LobbyView는 제외)
            bool inLobby = !inGame && gameManager == null && lobbyView != null;
            AudioClip target = inGame ? Clip("bgm_game_loop") : inLobby ? Clip("bgm_lobby_loop") : null;

            wantedMusic = target;
            // 다른 곡이면 소리를 줄였다가 바꾼다.
            if (music.clip != wantedMusic)
            {
                musicFade = Mathf.MoveTowards(musicFade, 0f, Time.unscaledDeltaTime * FadeSpeed * 2f);
                if (musicFade <= 0f || !music.isPlaying)
                {
                    music.clip = wantedMusic;
                    if (wantedMusic != null) music.Play(); else music.Stop();
                }
            }
            else
            {
                musicFade = Mathf.MoveTowards(musicFade, 1f, Time.unscaledDeltaTime * FadeSpeed);
            }
            float duck = GameFlow.RoundOver ? ResultDuck : 1f;
            music.volume = BgmVolume * musicFade * duck;
        }

        // 남은 시간 10초부터 1초마다 째깍 (서버 게임은 서버 시간, 단독 테스트는 라운드 시간)
        private void UpdateTimeWarning()
        {
            if (round == null || GameFlow.RoundOver) { lastWarnSecond = -1; return; }
            bool active = Online ? !network.WaitingForGo && !GameFlow.ControlsLocked : round.IsRunning;
            if (!active) { lastWarnSecond = -1; return; }
            int seconds = Mathf.CeilToInt(round.Remaining);
            if (seconds == lastWarnSecond) return;
            lastWarnSecond = seconds;
            if (seconds >= 1 && seconds <= WarningSeconds) Play("sfx_time_warning", 0.8f);
        }

        // ───────────── 휘파람 ─────────────

        private void HandleGameplayStarted()
        {
            roundActive = true;
            nextWhistleAt = Time.time + WhistleInterval;
        }

        private void HandleIntroStarted() => roundActive = false;

        // 지금 내가 살아 있는 도망자로 플레이 중인지
        private bool LocalRunnerPlaying()
        {
            if (!roundActive || GameFlow.ControlsLocked || GameFlow.RoundOver) return false;
            if (localPlayer == null || !localPlayer.IsAlive) return false;
            if (Online) return !network.WaitingForGo && network.MyId != network.TaggerId;
            return intro != null && !intro.IsLocalTagger && gameManager != null && gameManager.IsPlaying;
        }

        // 도망자가 마우스 왼쪽을 누르면 도발 휘파람. 마우스가 게임에 잠겨 있을 때만(UI 클릭 제외).
        private void UpdateTaunt()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
            if (Cursor.lockState != CursorLockMode.Locked || !LocalRunnerPlaying()) return;
            if (Time.unscaledTime - lastTaunt < WhistleCooldown) return;
            lastTaunt = Time.unscaledTime;
            Play("sfx_whistle", 0.9f);
            if (Online) network.SendWhistle();
        }

        private void HandleRemoteWhistle(int id)
        {
            Character c = network != null ? network.GetRemoteCharacter(id) : null;
            if (c != null) PlayAt("sfx_whistle", c.transform.position, 1f, WhistleHearDistance);
        }

        // "Start!"부터 1분마다 살아 있는 도망자 모두의 자리에서 휘파람. 모든 화면에서 같은 때(같은 Start!)에 울린다.
        private void UpdatePeriodicWhistle()
        {
            if (!roundActive || GameFlow.RoundOver) return;
            if (Time.time < nextWhistleAt) return;
            nextWhistleAt += WhistleInterval;
            foreach (Character c in FindObjectsByType<Character>(FindObjectsSortMode.None))
            {
                if (!c.IsAlive || !c.CompareTag("Player") || IsTagger(c)) continue;
                if (c == localPlayer) Play("sfx_whistle", 0.8f);
                else PlayAt("sfx_whistle", c.transform.position, 1f, WhistleHearDistance);
            }
        }

        // ───────────── 휘파람 남은 시간 표시 (화면 위쪽) ─────────────

        private GameObject whistleLabelRoot;
        private TMP_Text whistleLabel;
        private int shownWhistleSeconds = -1;

        private void UpdateWhistleLabel()
        {
            bool show = roundActive && !GameFlow.RoundOver && (!Online || network.InGame);
            if (!show)
            {
                if (whistleLabelRoot != null && whistleLabelRoot.activeSelf) whistleLabelRoot.SetActive(false);
                shownWhistleSeconds = -1;
                return;
            }
            if (whistleLabelRoot == null) BuildWhistleLabel();
            if (!whistleLabelRoot.activeSelf) whistleLabelRoot.SetActive(true);
            int seconds = Mathf.Clamp(Mathf.CeilToInt(nextWhistleAt - Time.time), 0, (int)WhistleInterval);
            if (seconds == shownWhistleSeconds) return;
            shownWhistleSeconds = seconds;
            string color = seconds <= 5 ? "#FF9E40" : "#FFFFFF";
            whistleLabel.text = $"<size=80%><color=#FFFFFFAA>휘파람까지</color></size>  <color={color}><b>{seconds}</b>초</color>";
        }

        private void BuildWhistleLabel()
        {
            whistleLabelRoot = new GameObject("WhistleTimer", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.CanvasScaler));
            whistleLabelRoot.transform.SetParent(transform, false);
            var canvas = whistleLabelRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 40;
            var scaler = whistleLabelRoot.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var bg = new GameObject("Background", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            bg.transform.SetParent(whistleLabelRoot.transform, false);
            var bgRt = (RectTransform)bg.transform;
            bgRt.anchorMin = bgRt.anchorMax = bgRt.pivot = new Vector2(0.5f, 1f);
            bgRt.anchoredPosition = new Vector2(0f, -170f);   // 남은 시간·피버 글자 아래
            bgRt.sizeDelta = new Vector2(240f, 40f);
            var image = bg.GetComponent<UnityEngine.UI.Image>();
            image.color = new Color(0f, 0f, 0f, 0.45f);
            image.raycastTarget = false;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(bg.transform, false);
            var rt = (RectTransform)textGo.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            whistleLabel = textGo.GetComponent<TextMeshProUGUI>();
            foreach (TMP_Text t in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (t.font != null && t != whistleLabel) { whistleLabel.font = t.font; break; }   // 한글 글꼴
            whistleLabel.fontSize = 26f;
            whistleLabel.alignment = TextAlignmentOptions.Center;
            whistleLabel.color = Color.white;
            whistleLabel.raycastTarget = false;
        }

        private bool IsTagger(Character c)
        {
            if (RoundRoles.IsTagger(c)) return true;
            if (c.TryGetComponent(out RoleAppearance look) && look.IsTaggerLook) return true;
            if (c == localPlayer) return Online ? network.MyId == network.TaggerId : intro != null && intro.IsLocalTagger;
            return Online && c.TryGetComponent(out RemoteCommandSource r) && r.PlayerId == network.TaggerId;
        }

        // ───────────── 버튼·공격 연결 ─────────────

        private void HookButtons()
        {
            foreach (Button b in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (b == null || !hookedButtons.Add(b.GetInstanceID())) continue;
                b.onClick.AddListener(() => Play("sfx_button", 0.7f));
            }
        }

        private void HookCombats()
        {
            foreach (CharacterCombat c in FindObjectsByType<CharacterCombat>(FindObjectsSortMode.None))
            {
                if (c == null || !c.CompareTag("Player") || hookedCombats.Contains(c)) continue;
                hookedCombats.Add(c);
                CharacterCombat combat = c;
                bool mine = c.GetComponent<PlayerInputSource>() != null;
                RemoteCommandSource remote = c.GetComponent<RemoteCommandSource>();
                float lastSwing = -10f;
                combat.AttackPerformed += () =>
                {
                    if (combat == null) return;
                    // 술래의 공격만 소리를 낸다.
                    // - 도망자는 쿨타임 없이 휘두를 수 있어(광클) 소리가 계속 나고,
                    //   AI 공격은 소리가 없으므로 도망자 휘두르기에 소리가 나면 AI가 아니라는 게 들킨다.
                    bool tagger = mine ? combat.CanDealDamage
                        : remote != null && network != null && remote.PlayerId == network.TaggerId;
                    if (!tagger) return;
                    if (Time.unscaledTime - lastSwing < SwingMinInterval) return;   // 혹시 모를 연타 방지
                    lastSwing = Time.unscaledTime;
                    if (mine) Play("sfx_swing", 0.9f);
                    else PlayAt("sfx_swing", combat.transform.position, 0.9f);
                };
            }
        }

        // ───────────── 이벤트 → 소리 ─────────────

        private void HandleCountdown(int number) => Play(number > 0 ? "sfx_countdown" : "sfx_start", number > 0 ? 0.8f : 1f);

        private void HandlePlayerKilled(int attacker, int target, int remaining)
        {
            if (attacker != 0) Play("sfx_catch", 1f);
        }

        private void HandleAnyDied(CharacterHealth victim, HitInfo hit)
        {
            if (victim == null) return;
            if (victim.CompareTag("Player"))
            {
                // 서버 게임은 KILL 알림에서 낸다(같은 소리를 두 번 내지 않게). 단독 테스트만 여기서 낸다.
                if (!Online && hit.Attacker != null) Play("sfx_catch", 1f);
                return;
            }
            PlayAt("sfx_ai_stun", victim.transform.position, 1f);
        }

        private void HandleLocalMission(int index) => Play("sfx_mission", 0.9f);

        private void HandleRemoteMission(int id, int done, int total)
        {
            if (network != null && id != network.MyId) Play("sfx_mission", 0.45f);
        }

        private void HandleResult(bool taggerWon)
        {
            bool won = Online || (network != null && network.ResultPending)
                ? network.LastResult.LocalWon
                : intro != null && taggerWon == intro.IsLocalTagger;
            Play(won ? "sfx_win" : "sfx_lose", 1f);
        }

        // ───────────── 재생 ─────────────

        private AudioClip Clip(string name)
        {
            if (!clips.TryGetValue(name, out AudioClip clip))
            {
                clip = Resources.Load<AudioClip>("Audio/" + name);
                if (clip == null) Debug.LogWarning($"[Audio] Resources/Audio/{name} 소리를 찾지 못했습니다.");
                clips[name] = clip;
            }
            return clip;
        }

        public void Play(string name, float volume = 1f)
        {
            AudioClip clip = Clip(name);
            if (clip != null) sfx.PlayOneShot(clip, volume * SfxVolume);
        }

        // 위치에서 나는 소리(멀수록 작게). 너무 작아지지 않게 최소 거리를 넉넉히 둔다.
        public void PlayAt(string name, Vector3 position, float volume = 1f, float maxDistance = 45f)
        {
            AudioClip clip = Clip(name);
            if (clip == null) return;
            var go = new GameObject("Sfx_" + name);
            go.transform.position = position;
            var source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.volume = volume * SfxVolume;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 6f;
            source.maxDistance = maxDistance;
            source.Play();
            Destroy(go, clip.length + 0.1f);
        }
    }
}
