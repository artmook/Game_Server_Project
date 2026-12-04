using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GameServer.EditorTools
{
    // Tools > 피버타임 UI 만들기
    //   RoundTimer/FeverTime : 타이머 바로 밑 "Fever Time!" 글자. 실행 중에는 남은 30초부터 깜빡이며 나온다.
    // 편집 화면에서 바로 보인다. 다시 실행하면 새로 만든다(Ctrl+Z로 되돌릴 수 있음).
    public static class FeverUIBuilder
    {
        private static readonly Color FeverGreen = new Color(0.45f, 1f, 0.35f, 1f);

        [MenuItem("Tools/피버타임 UI 만들기")]
        private static void Build()
        {
            RoundView view = Object.FindFirstObjectByType<RoundView>(FindObjectsInactive.Include);
            if (view == null)
            {
                EditorUtility.DisplayDialog("피버타임 UI 만들기", "씬에서 RoundView를 찾지 못했습니다. Game 씬을 열고 다시 실행하세요.", "확인");
                return;
            }

            var so = new SerializedObject(view);
            var timerRoot = so.FindProperty("timerRoot").objectReferenceValue as RectTransform;
            var timerText = so.FindProperty("timerText").objectReferenceValue as TMP_Text;
            if (timerRoot == null && timerText != null) timerRoot = timerText.rectTransform;
            if (timerRoot == null)
            {
                EditorUtility.DisplayDialog("피버타임 UI 만들기", "RoundView에 타이머(Timer Root)가 연결되어 있지 않습니다.", "확인");
                return;
            }

            Transform old = timerRoot.Find("FeverTime");
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

            var go = new GameObject("FeverTime", typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "피버타임 UI 만들기");
            go.layer = timerRoot.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(timerRoot, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -8f);
            rt.sizeDelta = new Vector2(420f, 56f);

            var text = go.AddComponent<TextMeshProUGUI>();
            if (timerText != null && timerText.font != null)
            {
                text.font = timerText.font;
                text.fontSharedMaterial = timerText.fontSharedMaterial;
            }
            text.text = "Fever Time!";
            text.fontSize = 40f;
            text.fontStyle = FontStyles.Bold | FontStyles.Italic;
            text.characterSpacing = 2f;
            text.alignment = TextAlignmentOptions.Center;
            text.color = FeverGreen;
            text.raycastTarget = false;
            text.overflowMode = TextOverflowModes.Overflow;

            so.FindProperty("feverText").objectReferenceValue = text;
            so.ApplyModifiedProperties();

            EditorSceneManager.MarkSceneDirty(view.gameObject.scene);
            Selection.activeGameObject = go;
        }
    }
}
