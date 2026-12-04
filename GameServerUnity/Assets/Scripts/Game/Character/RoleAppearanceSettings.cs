using UnityEngine;

namespace GameServer
{
    // 술래/도망자 겉모습 설정. Assets/Resources/RoleAppearanceSettings.asset 하나를 모든 캐릭터가 같이 쓴다.
    // (캐릭터 프리팹·씬을 건드리지 않고 Character가 RoleAppearance를 자동으로 붙인다.)
    [CreateAssetMenu(fileName = "RoleAppearanceSettings", menuName = "Game/Role Appearance Settings")]
    public class RoleAppearanceSettings : ScriptableObject
    {
        [Header("술래 모델 (같은 뼈대 이름이면 어떤 모델이든 됨)")]
        public GameObject taggerModel;          // LittleSquirrel_Idle

        [Header("케이크")]
        public GameObject taggerCake;           // 술래만 드는 ChocolateCake
        public string removeCakeName = "StrawberrySpongeCake";   // 모두에게서 숨길 케이크
        public string handBone = "Arm02_L";
        public Vector3 cakeLocalPosition = new Vector3(0f, 0.113f, 0.005f);
        public Quaternion cakeLocalRotation = new Quaternion(0.29883623f, -0.64085644f, -0.29883623f, 0.64085644f);

        [Header("술래 능력")]
        [Min(0.1f)] public float taggerRunSpeedMultiplier = 1.2f;   // 달리기 속도 배수(걷기는 그대로)

        [Header("피버타임 림라이트 (남은 시간은 RoundManager의 Fever Seconds)")]
        public Shader feverRimShader;
        [ColorUsage(false, true)] public Color feverRimColor = new Color(0.25f, 1f, 0.35f, 1f);
        public string playerTag = "Player";      // 이 태그인 캐릭터만 빛난다(AI 제외)
        public bool feverIncludeTagger = false;  // 술래는 빛나지 않는다(켜면 술래도 빛남)

        [Header("공격 휘두르기 이펙트")]
        public Shader swingShader;
        public Color swingColor = new Color(1f, 0.86f, 0.55f, 1f);
        public Color swingCoreColor = Color.white;
        [Min(0f)] public float swingDelay = 0.06f;      // 공격 모션이 휘두르기 시작할 때까지
        [Min(0.05f)] public float swingDuration = 0.28f;
        [Min(0.1f)] public float swingRadius = 1.15f;   // 몸 중심에서 호 바깥까지 (m)
        [Min(0.05f)] public float swingWidth = 0.55f;   // 호 두께 (m)
        public float swingHeight = 0.6f;                // 발에서 호까지 높이 (m)
        [Range(30f, 300f)] public float swingArc = 170f;
        [Range(-60f, 60f)] public float swingTilt = 18f; // 비스듬히 베는 각도

        private static RoleAppearanceSettings cached;
        private static bool loaded;

        public static RoleAppearanceSettings Load()
        {
            if (!loaded)
            {
                cached = Resources.Load<RoleAppearanceSettings>("RoleAppearanceSettings");
                loaded = true;
                if (cached == null) Debug.LogWarning("Resources/RoleAppearanceSettings.asset 이 없습니다. 술래 겉모습이 바뀌지 않습니다.");
            }
            return cached;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() { cached = null; loaded = false; }
    }
}
