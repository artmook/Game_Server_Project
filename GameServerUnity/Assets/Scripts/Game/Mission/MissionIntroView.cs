/*
[ 코드 설명 ]

MissionIntroView

1. UI 오브젝트는 Tools > 미션 UI 만들기로 미리 만들어 둔다. 편집 화면에서도 미리보기로 보이고,
   게임을 실행하면 처음에 숨겼다가 필요할 때만 켠다. 이 스크립트는 움직임만 맡는다.
2. 룰렛: 미션 3줄이 동시에 위에서 아래로 훅 내려가며 돌다가, 위 줄부터 하나씩 멈춘다.
   각 줄은 목표 칸을 살짝 지나쳤다가 되돌아와 "걸리는" 느낌으로 멈추고, 멈출 때 글자가 톡 튄다.
3. 칸 오브젝트는 몇 개만 두고 위치와 글자를 계속 바꿔 재활용한다.
4. 왼쪽 위 미션 표시: 뽑힌 미션 3개를 세로로 보여 주고 진행도(3/5)를 붙인다.
   한 개를 클리어하면 그 줄의 주황색이 초록색으로 바뀌고 그 줄이 "또잉" 튄다.
   3개를 모두 클리어하면 제목이 MISSION CLEAR(초록)로 바뀌고 표시 전체가 튄다.
5. 카운트다운: 숫자가 크게 튀어나왔다가 줄어들며 사라진다. 마지막에 Start!
6. 술래 안내: 도망자들이 룰렛을 보는 동안, 술래 화면 위쪽에 "도망자들이 미션을 뽑고 있어요..." 안내를 띄운다.
   점 3개가 차례로 깜빡이고 살짝 숨 쉬듯 커졌다 작아진다. 룰렛과 같은 시간 동안 보이고 카운트다운 전에 사라진다.
*/

using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GameServer
{
    public class MissionIntroView : MonoBehaviour
    {
        [Serializable]
        public class Reel
        {
            public RectTransform viewport;
            public TMP_Text[] slots;      // 재활용하는 미션 칸
        }

        [Serializable]
        public class MissionRow
        {
            public RectTransform root;
            public Image bullet;          // 줄 앞 작은 네모 (주황 → 초록)
            public TMP_Text text;
        }

        [Header("스타일")]
        [SerializeField] private Color accent = new Color(1f, 0.62f, 0.25f);
        [SerializeField] private Color clearColor = new Color(0.36f, 0.86f, 0.42f);
        [Tooltip("룰렛 미션 글자 기본 색(멈춘 가운데 칸은 accent)")]
        [SerializeField] private Color slotColor = Color.white;

        [Header("룰렛 (화면 중앙)")]
        [SerializeField] private CanvasGroup rouletteGroup;
        [SerializeField] private RectTransform rouletteFrame;
        [SerializeField] private Reel[] reels;
        [SerializeField] private Image highlight;            // 다 멈췄을 때 반짝이는 테두리
        [SerializeField] private float slotHeight = 64f;
        [Tooltip("가운데에서 한 칸 멀어질 때 줄어드는 불투명도. 작을수록 위아래 칸이 잘 보인다(슬롯머신처럼).")]
        [SerializeField] private float neighborFade = 2.2f;
        [SerializeField] private int spinLoops = 4;          // 목표에 닿기 전 미션 목록을 몇 바퀴 도는지
        [SerializeField] private float reelStagger = 0.55f;  // 줄마다 멈추는 시간 차이

        [Header("미션 표시 (왼쪽 위)")]
        [SerializeField] private CanvasGroup missionLabelGroup;
        [SerializeField] private TMP_Text missionLabelTitle;
        [SerializeField] private Image missionLabelBar;      // 왼쪽 세로 막대
        [SerializeField] private MissionRow[] missionRows;

        [Header("술래 안내 (화면 위쪽)")]
        [SerializeField] private CanvasGroup taggerNoticeGroup;
        [SerializeField] private TMP_Text taggerNoticeText;
        [Tooltip("술래 안내 동안 화면 전체를 덮는 가리개. 술래가 도망자들이 숨는 모습을 못 보게 한다.")]
        [SerializeField] private CanvasGroup taggerCover;

        [Header("카운트다운 (화면 중앙)")]
        [SerializeField] private TMP_Text countdownText;

        private const float Overshoot = 0.35f;   // 목표 칸을 지나치는 양(칸 단위)
        private const float SettleShare = 0.18f; // 회전 시간 중 되돌아와 멈추는 구간 비율
        private const float FadeTime = 0.35f;

        private readonly System.Random visualRandom = new System.Random();

        // ───────────── 보너스 줄 (룰렛·미션 표시 주황색) ─────────────
        [Header("보너스 미션")]
        [SerializeField] private Color bonusSlotColor = new Color(1f, 0.72f, 0.38f);    // 도는 동안 보너스 줄 글자
        [SerializeField] private Color bonusAccent = new Color(1f, 0.55f, 0.12f);       // 멈춘 보너스 미션 글자
        [SerializeField] private Color bonusReelBackground = new Color(1f, 0.55f, 0.12f, 0.22f);
        private int bonusReel = -1;
        private readonly Dictionary<Image, Color> reelBackgroundDefaults = new Dictionary<Image, Color>();

        // 룰렛에서 index번째 줄을 보너스 줄(주황색)로 표시한다. -1이면 모두 보통 줄.
        public void SetBonusReel(int index)
        {
            bonusReel = index;
            Transform parent = rouletteFrame ? rouletteFrame : rouletteGroup ? rouletteGroup.transform : null;
            if (parent == null || reels == null) return;
            for (int r = 0; r < reels.Length; r++)
            {
                var bg = FindDeep(parent, $"ReelBackground{r}")?.GetComponent<Image>();
                if (bg == null) continue;
                if (!reelBackgroundDefaults.ContainsKey(bg)) reelBackgroundDefaults[bg] = bg.color;
                bg.color = r == bonusReel ? bonusReelBackground : reelBackgroundDefaults[bg];
            }
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            foreach (Transform t in parent.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
        private readonly Dictionary<RectTransform, Coroutine> bounces = new Dictionary<RectTransform, Coroutine>();
        private Vector2 labelHome;
        private bool initialized;

        public int MaxMissions => Mathf.Min(reels?.Length ?? 0, missionRows?.Length ?? 0);

        // 술래가 기다릴 시간. PlayRoulette 전체 길이와 같아야 카운트다운이 동시에 시작된다.
        public static float RouletteLength(float spinTime, float holdTime) => spinTime + holdTime + FadeTime;

        private void Awake() => Init();

        // MissionIntro.Awake가 이 Awake보다 먼저 HideAll을 부를 수 있으므로, 쓰기 전에 한 번 준비한다.
        private void Init()
        {
            if (initialized) return;
            initialized = true;
            if (missionLabelGroup) labelHome = ((RectTransform)missionLabelGroup.transform).anchoredPosition;
        }

        public void HideAll()
        {
            Init();
            bounces.Clear();
            SetAlpha(rouletteGroup, 0f);
            SetAlpha(missionLabelGroup, 0f);
            SetAlpha(taggerNoticeGroup, 0f);
            SetAlpha(taggerCover, 0f);
            if (missionLabelGroup)
            {
                var rt = (RectTransform)missionLabelGroup.transform;
                rt.anchoredPosition = labelHome;
                rt.localScale = Vector3.one;
            }
            if (missionRows != null)
                foreach (MissionRow row in missionRows)
                    if (row.root) row.root.localScale = Vector3.one;
            if (countdownText) countdownText.gameObject.SetActive(false);
            if (highlight) SetImageAlpha(highlight, 0f);
        }

        // ───────────── 룰렛 ─────────────

        public IEnumerator PlayRoulette(string[] items, int[] targets, float spinTime, float holdTime)
        {
            var perReel = new string[targets.Length][];
            for (int i = 0; i < perReel.Length; i++) perReel[i] = items;
            return PlayRoulette(perReel, targets, spinTime, holdTime);
        }

        // 줄마다 다른 목록으로 돌린다 (예: 쉬운 미션 줄 2개 + 맵 보너스 미션 줄 1개).
        public IEnumerator PlayRoulette(string[][] reelItems, int[] targets, float spinTime, float holdTime)
        {
            int count = Mathf.Min(targets.Length, reels.Length);
            var start = new int[count];
            var end = new int[count];
            var stopAt = new float[count];
            var settled = new bool[count];
            var lastTick = new int[count];

            for (int r = 0; r < reels.Length; r++)
                if (reels[r].viewport) reels[r].viewport.gameObject.SetActive(r < count);

            for (int r = 0; r < count; r++)
            {
                int n = reelItems[r].Length;
                start[r] = visualRandom.Next(n);
                end[r] = start[r] + (spinLoops + r) * n + Mod(targets[r] - start[r], n);
                stopAt[r] = Mathf.Max(0.6f, spinTime - (count - 1 - r) * reelStagger);   // 첫 번째 줄(왼쪽)부터 차례로 멈춘다.
                lastTick[r] = int.MinValue;
            }

            SetAlpha(rouletteGroup, 1f);
            if (highlight) SetImageAlpha(highlight, 0f);
            float punch = 1f;

            for (float t = 0f; t < spinTime; t += Time.unscaledDeltaTime)
            {
                for (int r = 0; r < count; r++)
                {
                    if (settled[r]) continue;
                    if (t >= stopAt[r])
                    {
                        settled[r] = true;
                        LayoutReel(reels[r], reelItems[r], end[r], true);
                        TMP_Text center = CenterSlot(reels[r], end[r]);
                        if (center) Bounce(center.rectTransform, 0.18f, 0.35f);
                        continue;
                    }

                    float p = ReelPosition(start[r], end[r], t, stopAt[r]);
                    int tick = Mathf.RoundToInt(p);
                    if (tick != lastTick[r]) { lastTick[r] = tick; punch = 0f; }
                    LayoutReel(reels[r], reelItems[r], p, false);
                }

                // 칸이 바뀔 때마다 틀이 톡톡 튄다(느려질수록 뜸해진다).
                punch = Mathf.Min(1f, punch + Time.unscaledDeltaTime * 14f);
                if (rouletteFrame) rouletteFrame.localScale = Vector3.one * (1f + Mathf.Sin(punch * Mathf.PI) * 0.02f);
                yield return null;
            }

            for (int r = 0; r < count; r++)
                if (!settled[r]) LayoutReel(reels[r], reelItems[r], end[r], true);
            if (rouletteFrame) rouletteFrame.localScale = Vector3.one;

            // 다 멈추면 걸린 미션 3개가 같이 두근두근 뛴다(잭팟 느낌).
            var winners = new TMP_Text[count];
            for (int r = 0; r < count; r++) winners[r] = CenterSlot(reels[r], end[r]);
            for (float t = 0f; t < holdTime; t += Time.unscaledDeltaTime)
            {
                float k = 1f - t / holdTime;
                if (highlight) SetImageAlpha(highlight, 0.55f + Mathf.Sin(t * 14f) * 0.45f * k);
                float s = 1f + Mathf.Abs(Mathf.Sin(t * 9f)) * 0.07f * k;
                foreach (TMP_Text w in winners)
                    if (w && !bounces.ContainsKey(w.rectTransform)) w.rectTransform.localScale = Vector3.one * s;
                yield return null;
            }
            foreach (TMP_Text w in winners) if (w) w.rectTransform.localScale = Vector3.one;

            for (float t = 0f; t < FadeTime; t += Time.unscaledDeltaTime)
            {
                SetAlpha(rouletteGroup, 1f - t / FadeTime);
                yield return null;
            }
            SetAlpha(rouletteGroup, 0f);
        }

        // 빠르게 돌다가 느려지고, 목표를 살짝 지나쳤다가 되돌아온다.
        private static float ReelPosition(int start, int end, float t, float duration)
        {
            float spinPart = duration * (1f - SettleShare);
            float settlePart = duration - spinPart;
            return t < spinPart
                ? Mathf.LerpUnclamped(start, end + Overshoot, EaseOutQuart(t / spinPart))
                : Mathf.LerpUnclamped(end + Overshoot, end, EaseOutBack((t - spinPart) / settlePart));
        }

        // p: 가운데에 오는 미션 번호(실수). 정수가 아니면 두 칸 사이를 지나는 중이다.
        private void LayoutReel(Reel reel, string[] items, float p, bool settled)
        {
            bool bonus = bonusReel >= 0 && reels != null && bonusReel < reels.Length && reels[bonusReel] == reel;
            int n = items.Length;
            int first = Mathf.FloorToInt(p) - reel.slots.Length / 2;
            int centerIndex = Mathf.RoundToInt(p);

            for (int s = 0; s < reel.slots.Length; s++)
            {
                TMP_Text slot = reel.slots[s];
                int j = first + s;
                float offset = j - p;           // 0 = 가운데, 양수 = 위. p가 커지면 칸들이 아래로 내려간다.
                float dist = Mathf.Abs(offset);

                slot.text = items[Mod(j, n)];
                slot.rectTransform.anchoredPosition = new Vector2(0f, offset * slotHeight);
                if (!settled || j != centerIndex)
                    slot.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 0.8f, Mathf.Clamp01(dist));
                slot.color = settled && j == centerIndex ? (bonus ? bonusAccent : accent) : (bonus ? bonusSlotColor : slotColor);
                // 위아래 칸은 반 칸만 벗어나도 완전히 투명하게 한다.
                // (줄 상자가 한 칸보다 커서, 흐리게라도 보이면 상자 경계에 반쯤 잘린 글자가 깨져 보인다.)
                slot.alpha = Mathf.Clamp01(1f - dist * neighborFade);
            }
        }

        private static TMP_Text CenterSlot(Reel reel, int centerIndex)
        {
            int s = reel.slots.Length / 2;   // LayoutReel에서 정수 위치일 때 가운데 칸 번호
            return s < reel.slots.Length ? reel.slots[s] : null;
        }

        // ───────────── 왼쪽 위 미션 표시 ─────────────

        // 미션 목록으로 표시를 채우고 서서히 보여 준다. 남는 줄은 숨긴다.
        public void ShowMissions(string[] missions, string[] progress)
        {
            Init();
            if (!missionLabelGroup) return;
            SetTitle(false);
            for (int i = 0; i < missionRows.Length; i++)
            {
                bool used = i < missions.Length;
                if (missionRows[i].root) missionRows[i].root.gameObject.SetActive(used);
                if (used) SetMissionRow(i, missions[i], progress?[i], false);
            }
            StartCoroutine(FadeIn(missionLabelGroup));
        }

        // progress: "3/5" 같은 진행도. cleared면 그 줄을 초록색으로.
        public void SetMissionRow(int index, string mission, string progress, bool cleared)
        {
            if (missionRows == null || index < 0 || index >= missionRows.Length) return;
            MissionRow row = missionRows[index];
            Color c = cleared ? clearColor : accent;
            if (row.bullet) row.bullet.color = c;
            if (!row.text) return;
            FitRowText(row.text);
            string tail = string.IsNullOrEmpty(progress)
                ? ""
                : $"  <size=80%><color=#{ColorUtility.ToHtmlStringRGB(c)}>{progress}</color></size>";
            row.text.text = cleared ? $"<color=#{ColorUtility.ToHtmlStringRGB(clearColor)}>{mission}</color>{tail}" : mission + tail;
        }

        // 보너스(어려운) 미션 줄: 주황색 반투명 칸을 줄 뒤에 깔아 구분한다. 일반 줄이면 칸을 숨긴다.
        [SerializeField] private Color bonusRowColor = new Color(1f, 0.55f, 0.12f, 0.32f);

        public void SetRowBonus(int index, bool bonus)
        {
            if (missionRows == null || index < 0 || index >= missionRows.Length || !missionRows[index].root) return;
            RectTransform root = missionRows[index].root;
            Transform existing = root.Find("BonusBg");
            if (!bonus) { if (existing) existing.gameObject.SetActive(false); return; }

            Image bg;
            if (existing) bg = existing.GetComponent<Image>();
            else
            {
                var go = new GameObject("BonusBg", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                go.GetComponent<LayoutElement>().ignoreLayout = true;   // 줄의 레이아웃에 끼어들지 않게
                var rt = (RectTransform)go.transform;
                rt.SetParent(root, false);
                rt.SetAsFirstSibling();                                // 글자 뒤에 깔린다
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = new Vector2(-10f, -4f);
                rt.offsetMax = new Vector2(10f, 4f);
                bg = go.GetComponent<Image>();
                bg.raycastTarget = false;
                if (missionRows[index].bullet) { bg.sprite = missionRows[index].bullet.sprite; bg.type = Image.Type.Sliced; }
            }
            bg.gameObject.SetActive(true);
            bg.color = bonusRowColor;
        }

        // 긴 미션 글자가 미션 칸 밖으로 튀어나가지 않게, 칸 너비에 맞춰 글자 크기를 줄인다(최소 원래의 55%).
        private readonly Dictionary<TMP_Text, float> rowFontSizes = new Dictionary<TMP_Text, float>();

        private void FitRowText(TMP_Text text)
        {
            if (!rowFontSizes.TryGetValue(text, out float size))
            {
                size = text.enableAutoSizing ? text.fontSizeMax : text.fontSize;
                rowFontSizes[text] = size;
            }
            text.enableAutoSizing = true;
            text.fontSizeMax = size;
            text.fontSizeMin = size * 0.55f;
            text.overflowMode = TextOverflowModes.Ellipsis;   // 최소 크기로도 넘치면 … 로 자른다
        }

        // 한 줄 클리어 순간 "또잉"
        public void PlayRowBounce(int index)
        {
            if (missionRows == null || index < 0 || index >= missionRows.Length || !missionRows[index].root) return;
            Bounce(missionRows[index].root, 0.22f, 0.7f);
        }

        // 전부 클리어: 제목·막대를 초록으로 바꾸고 표시 전체를 튕긴다.
        public void ShowAllCleared()
        {
            SetTitle(true);
            if (missionLabelGroup) Bounce((RectTransform)missionLabelGroup.transform, 0.2f, 0.75f, labelHome);
        }

        private void SetTitle(bool cleared)
        {
            Color c = cleared ? clearColor : accent;
            if (missionLabelBar) missionLabelBar.color = c;
            if (missionLabelTitle)
            {
                missionLabelTitle.text = cleared ? "<b>MISSION CLEAR</b>" : "<b>MISSION</b>";
                missionLabelTitle.color = c;
            }
        }

        private IEnumerator FadeIn(CanvasGroup group)
        {
            RectTransform rt = (RectTransform)group.transform;
            for (float t = 0f; t < FadeTime; t += Time.unscaledDeltaTime)
            {
                float k = EaseOutQuart(t / FadeTime);
                SetAlpha(group, k);
                rt.anchoredPosition = labelHome + new Vector2(-40f * (1f - k), 0f);   // 왼쪽에서 살짝 밀려 들어온다.
                yield return null;
            }
            SetAlpha(group, 1f);
            rt.anchoredPosition = labelHome;
        }

        // ───────────── 튀는 애니메이션 ─────────────

        // 커졌다가 살짝 작아졌다가 제자리로. home을 주면 기준점(왼쪽 위)과 상관없이 가운데를 중심으로 커진다.
        private void Bounce(RectTransform rt, float amount, float duration, Vector2? home = null)
        {
            if (bounces.TryGetValue(rt, out Coroutine running) && running != null) StopCoroutine(running);
            bounces[rt] = StartCoroutine(BounceRoutine(rt, amount, duration, home));
        }

        private IEnumerator BounceRoutine(RectTransform rt, float amount, float duration, Vector2? home)
        {
            Vector2 size = rt.rect.size;
            Vector2 pivotShift = new Vector2(0.5f - rt.pivot.x, 0.5f - rt.pivot.y);
            for (float t = 0f; t < duration; t += Time.unscaledDeltaTime)
            {
                float s = 1f + amount * Mathf.Exp(-5.5f * t) * Mathf.Sin(t * 24f);
                rt.localScale = Vector3.one * s;
                if (home.HasValue)
                    rt.anchoredPosition = home.Value - Vector2.Scale(pivotShift, size) * (s - 1f);
                yield return null;
            }
            rt.localScale = Vector3.one;
            if (home.HasValue) rt.anchoredPosition = home.Value;
            bounces.Remove(rt);
        }

        // ───────────── 술래 안내 ─────────────

        // duration 동안 술래에게 "미션을 뽑는 중" 안내를 보여 준다. 끝나기 직전 서서히 사라진다.
        public IEnumerator PlayTaggerNotice(float duration)
        {
            if (!taggerNoticeGroup || !taggerNoticeText)
            {
                yield return new WaitForSecondsRealtime(duration);
                yield break;
            }

            RectTransform rt = (RectTransform)taggerNoticeGroup.transform;
            if (taggerCover) taggerCover.gameObject.SetActive(true);   // 미리보기를 꺼 뒀어도 실행 중에는 보인다.
            taggerNoticeGroup.gameObject.SetActive(true);
            string accentHex = ColorUtility.ToHtmlStringRGB(accent);
            int lastDots = -1;
            for (float t = 0f; t < duration; t += Time.unscaledDeltaTime)
            {
                float fadeIn = Mathf.Clamp01(t / FadeTime);
                float fadeOut = Mathf.Clamp01((duration - t) / FadeTime);
                SetAlpha(taggerNoticeGroup, Mathf.Min(fadeIn, fadeOut));
                SetAlpha(taggerCover, Mathf.Min(Mathf.Clamp01(t / 0.15f), fadeOut));   // 가리개는 바로 덮고, 끝날 때 같이 걷힌다.
                rt.localScale = Vector3.one * (1f + Mathf.Sin(t * 3f) * 0.015f);   // 숨 쉬듯 살짝

                int dots = (int)(t * 3f) % 4;   // 0~3개가 차례로 켜진다. 자리는 그대로라 글자가 흔들리지 않는다.
                if (dots != lastDots)
                {
                    lastDots = dots;
                    taggerNoticeText.text = TaggerNoticeText(accentHex, dots);
                }
                yield return null;
            }
            SetAlpha(taggerNoticeGroup, 0f);
            SetAlpha(taggerCover, 0f);
            rt.localScale = Vector3.one;
        }

        public static string TaggerNoticeText(string accentHex, int dots)
        {
            string d = "";
            for (int i = 0; i < 3; i++) d += i < dots ? "." : "<alpha=#00>.<alpha=#FF>";
            return $"<size=60%><color=#{accentHex}><b>당신은 술래입니다</b></color></size>\n도망자들이 미션을 뽑고 있어요{d}";
        }

        // ───────────── 카운트다운 ─────────────

        // 카운트다운 숫자가 뜰 때마다 알린다(5,4,3,2,1, "Start!"는 0). 효과음(GameAudio)이 듣는다.
        public static event Action<int> CountdownTick;

        public IEnumerator PlayCountdown(int from, Action onStart)
        {
            if (!countdownText) { onStart?.Invoke(); yield break; }
            countdownText.gameObject.SetActive(true);
            for (int i = from; i >= 1; i--)
            {
                CountdownTick?.Invoke(i);
                yield return Pop(i.ToString(), Color.white, 1f);
            }

            onStart?.Invoke();
            CountdownTick?.Invoke(0);
            yield return Pop("Start!", accent, 1f);
            countdownText.gameObject.SetActive(false);
        }

        private IEnumerator Pop(string text, Color color, float duration)
        {
            countdownText.text = text;
            countdownText.color = color;
            RectTransform rt = countdownText.rectTransform;
            for (float t = 0f; t < duration; t += Time.unscaledDeltaTime)
            {
                float k = t / duration;
                rt.localScale = Vector3.one * Mathf.LerpUnclamped(1.8f, 1f, EaseOutBack(Mathf.Clamp01(k / 0.3f)));
                countdownText.alpha = k < 0.1f ? k / 0.1f : k < 0.75f ? 1f : (1f - k) / 0.25f;
                yield return null;
            }
            countdownText.alpha = 0f;
        }

        // ───────────── 도우미 ─────────────

        private static int Mod(int a, int n) => ((a % n) + n) % n;
        private static float EaseOutQuart(float t) => 1f - Mathf.Pow(1f - Mathf.Clamp01(t), 4f);

        private static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float u = Mathf.Clamp01(t) - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        private static void SetAlpha(CanvasGroup g, float a)
        {
            if (!g) return;
            g.alpha = a;
            g.gameObject.SetActive(a > 0f);
        }

        private static void SetImageAlpha(Image img, float a)
        {
            Color c = img.color;
            c.a = a;
            img.color = c;
        }
    }
}
