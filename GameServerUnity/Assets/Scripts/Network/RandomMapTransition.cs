using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GameServer
{
    // A separate hash stream keeps map selection from changing AI/spawn random state.
    public static class RandomMapSelection
    {
        public const int MapCount = 3;

        public static int IndexForSeed(int seed)
        {
            unchecked
            {
                uint value = (uint)seed ^ 0x9E3779B9u;
                value ^= value >> 16;
                value *= 0x7FEB352Du;
                value ^= value >> 15;
                value *= 0x846CA68Bu;
                value ^= value >> 16;
                return (int)(value % MapCount);
            }
        }

        public static string SceneForSeed(int seed, string beach = "Game", string farm = "Farm", string city = "City")
        {
            int index = IndexForSeed(seed);
            return index == 0 ? beach : index == 1 ? farm : city;
        }
    }

    public sealed class RandomMapTransition : MonoBehaviour
    {
        private CanvasGroup overlay;
        private readonly RectTransform[] cards = new RectTransform[RandomMapSelection.MapCount];
        private readonly CanvasGroup[] cardGroups = new CanvasGroup[RandomMapSelection.MapCount];
        private readonly Outline[] borders = new Outline[RandomMapSelection.MapCount];
        private TextMeshProUGUI title;
        private TextMeshProUGUI status;
        private Image progress;
        private TMP_FontAsset font;
        private readonly Color[] accents = { new Color(.30f, .82f, .93f), new Color(.65f, .88f, .38f), new Color(.78f, .68f, 1f) };
        private static readonly string[] Names = { "해변", "농장", "시티" };
        private static readonly string[] Previews = { "Game", "Farm", "City" };
        private static readonly string[] Descriptions = { "보트 · 야자수 · 해변", "농가 · 수레 · 목장", "상가 · 골목 · 광장" };

        public static RandomMapTransition Show()
        {
            var root = new GameObject("Random Map Selection", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            DontDestroyOnLoad(root);
            var view = root.AddComponent<RandomMapTransition>();
            view.Build();
            return view;
        }

        private void Build()
        {
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32760;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600, 900);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            overlay = GetComponent<CanvasGroup>();
            overlay.blocksRaycasts = true;
            overlay.interactable = true;
            font = Resources.FindObjectsOfTypeAll<TMP_FontAsset>()
                .FirstOrDefault(f => f.name.Contains("D2Coding")) ?? TMP_Settings.defaultFontAsset;

            var dim = Panel("Backdrop", transform, Vector2.zero, Vector2.zero, new Color(.025f, .045f, .08f, .96f));
            dim.rectTransform.anchorMin = Vector2.zero;
            dim.rectTransform.anchorMax = Vector2.one;
            dim.rectTransform.sizeDelta = Vector2.zero;
            var panel = Panel("Selection Panel", transform, Vector2.zero, new Vector2(1340, 650), new Color(.055f, .085f, .13f));
            Label("Eyebrow", panel.transform, new Vector2(0, 270), new Vector2(1040, 36), "RANDOM MAP", 22, new Color(.56f, .69f, .81f));
            title = Label("Title", panel.transform, new Vector2(0, 211), new Vector2(1040, 70), "이번 라운드의 맵은?", 44, Color.white);
            for (int i = 0; i < cards.Length; i++)
            {
                var card = Panel(Previews[i] + " Card", panel.transform,
                    new Vector2((i - 1) * 425, -3), new Vector2(390, 308), new Color(.10f, .15f, .21f));
                cards[i] = card.rectTransform;
                cardGroups[i] = card.gameObject.AddComponent<CanvasGroup>();
                borders[i] = card.gameObject.AddComponent<Outline>();
                borders[i].effectDistance = new Vector2(3, -3);
                borders[i].useGraphicAlpha = false;
                var preview = Panel("Preview", card.transform, new Vector2(0, 33), new Vector2(366, 218), Color.white);
                preview.sprite = Resources.Load<Sprite>("MapPreviews/" + Previews[i]);
                preview.preserveAspect = true;
                if (preview.sprite == null) preview.color = accents[i] * .35f;
                Label("Map Name", card.transform, new Vector2(0, -96), new Vector2(370, 46), Names[i], 34, Color.white);
                Label("Description", card.transform, new Vector2(0, -133), new Vector2(370, 26), Descriptions[i], 17, new Color(.69f, .77f, .84f));
            }
            status = Label("Status", panel.transform, new Vector2(0, -218), new Vector2(1040, 46), "맵을 추첨하고 있어요…", 24, new Color(.78f, .85f, .92f));
            var track = Panel("Progress Track", panel.transform, new Vector2(0, -265), new Vector2(900, 5), new Color(.16f, .23f, .30f));
            progress = Panel("Progress", track.transform, Vector2.zero, Vector2.zero, accents[0]);
            progress.rectTransform.anchorMin = new Vector2(0, 0);
            progress.rectTransform.anchorMax = new Vector2(0, 1);
            progress.rectTransform.pivot = new Vector2(0, .5f);
            progress.rectTransform.sizeDelta = Vector2.zero;
            SetHighlight(0);
        }

        public IEnumerator Reveal(int selected)
        {
            float elapsed = 0;
            float nextSwitch = 0;
            int highlighted = 0;
            const float duration = 1.65f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                overlay.alpha = Mathf.Clamp01(elapsed / .18f);
                if (elapsed >= nextSwitch)
                {
                    highlighted = (highlighted + 1) % cards.Length;
                    SetHighlight(highlighted);
                    nextSwitch = elapsed + Mathf.Lerp(.075f, .30f, elapsed / duration);
                }
                SetProgress(Mathf.Clamp01(elapsed / duration) * .65f);
                yield return null;
            }
            SetHighlight(selected);
            string name = Names[selected];
            title.text = "이번 맵은 " + name + "!";
            title.color = accents[selected];
            status.text = name + " 맵이 선택됐어요";
            progress.color = accents[selected];
            SetProgress(.7f);
            yield return new WaitForSecondsRealtime(.75f);
            status.text = name + (selected == 2 ? "로 이동 중…" : "으로 이동 중…");
        }

        public void SetLoadingProgress(float value) => SetProgress(.7f + Mathf.Clamp01(value) * .3f);

        private void SetProgress(float value)
        {
            progress.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(value), 1);
        }

        private void SetHighlight(int index)
        {
            for (int i = 0; i < cards.Length; i++)
            {
                bool selected = i == index;
                cards[i].localScale = Vector3.one * (selected ? 1.025f : .96f);
                cardGroups[i].alpha = selected ? 1 : .48f;
                borders[i].effectColor = selected ? accents[i] : new Color(.16f, .22f, .28f);
            }
        }

        public void Close()
        {
            // Disable immediately so the first gameplay frame cannot be blocked by this canvas.
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private Image Panel(string name, Transform parent, Vector2 position, Vector2 size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var image = go.GetComponent<Image>();
            image.color = color;
            return image;
        }

        private TextMeshProUGUI Label(string name, Transform parent, Vector2 position, Vector2 size, string content, float fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            var label = go.GetComponent<TextMeshProUGUI>();
            label.font = font;
            label.text = content;
            label.fontSize = fontSize;
            label.color = color;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;
            return label;
        }
    }
}
