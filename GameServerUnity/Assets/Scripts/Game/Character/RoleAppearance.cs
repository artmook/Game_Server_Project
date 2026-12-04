using System.Collections.Generic;
using UnityEngine;

namespace GameServer
{
    // 역할에 따라 겉모습과 공격 가능 여부를 바꾼다. Character.Awake가 자동으로 붙인다.
    // - 술래: LittleSquirrel 모델 + ChocolateCake + 공격(모션·이펙트) 가능
    // - 도망자·AI: LittleCat 모델, 케이크 없음, 공격 없음(클릭해도 모션 없음)
    // 술래 판단: RoundRoles.Tagger(내 캐릭터·Test 봇) / 서버 TaggerId(원격 플레이어). 네트워크 코드는 읽기만 한다.
    [DisallowMultipleComponent]
    public class RoleAppearance : MonoBehaviour
    {
        private RoleAppearanceSettings settings;
        private Character character;
        private CharacterCombat combat;
        private RemoteCommandSource remote;
        private bool isLocal;

        private readonly List<SkinnedMeshRenderer> runnerSkins = new List<SkinnedMeshRenderer>();
        private readonly List<SkinnedMeshRenderer> taggerSkins = new List<SkinnedMeshRenderer>();
        private readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
        private Transform skinParent;
        private Transform hand;
        private GameObject taggerCake;
        private bool taggerBuilt;
        private int appliedState = -1;   // -1 아직 / 0 도망자 / 1 술래
        private Animator animator;
        private CharacterMove motor;
        private bool rimOn;
        private static Material rimMaterial;
        private AnimatorCullingMode defaultCulling;

        public bool IsTaggerLook => appliedState == 1;

        private void Awake()
        {
            settings = RoleAppearanceSettings.Load();
            character = GetComponent<Character>();
            combat = GetComponent<CharacterCombat>();
            isLocal = GetComponent<PlayerInputSource>() != null;
            animator = GetComponentInChildren<Animator>();
            motor = GetComponent<CharacterMove>();
            if (animator != null) defaultCulling = animator.cullingMode;

            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(t.name)) bones[t.name] = t;

            foreach (SkinnedMeshRenderer smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                runnerSkins.Add(smr);
                if (skinParent == null) skinParent = smr.transform.parent;
            }

            if (settings != null)
            {
                bones.TryGetValue(settings.handBone, out hand);
                // 들고 있던 딸기 케이크는 모두에게서 치운다.
                if (!string.IsNullOrEmpty(settings.removeCakeName))
                    foreach (Transform t in GetComponentsInChildren<Transform>(true))
                        if (t != transform && t.name.StartsWith(settings.removeCakeName))
                            t.gameObject.SetActive(false);
            }
        }

        private void OnEnable() { if (combat != null) combat.AttackPerformed += HandleAttack; }
        private void OnDisable() { if (combat != null) combat.AttackPerformed -= HandleAttack; }

        private void Update()
        {
            if (remote == null) remote = GetComponent<RemoteCommandSource>(); // 원격 플레이어는 생성 직후 붙는다

            bool tagger = IsTagger();
            if (combat != null)
            {
                if (isLocal)
                {
                    // 내 캐릭터: 술래일 때만 공격. 역할이 없는 오프라인 연습(술래 미정)은 공격을 막지 않는다.
                    NetworkGameManager net = NetworkGameManager.Instance;
                    bool online = net != null && net.IsConnected;
                    combat.AttackEnabled = tagger || (!online && RoundRoles.Tagger == null);
                }
                else combat.CanDealDamage = tagger;   // AI·원격 도망자는 공격 모션 없음
            }

            // 술래는 달리기만 빠르다.
            if (motor != null)
                motor.RunSpeedMultiplier = tagger && settings != null ? settings.taggerRunSpeedMultiplier : 1f;

            int state = tagger ? 1 : 0;
            if (state != appliedState) Apply(tagger);

            // 피버타임: 플레이어 캐릭터(AI 제외)에 초록 림라이트
            bool wantRim = FeverTime.Active && settings != null && settings.feverRimShader != null
                           && CompareTag(settings.playerTag)
                           && (character == null || character.IsAlive)
                           && (settings.feverIncludeTagger || !tagger);
            if (wantRim != rimOn) SetRim(wantRim);
        }

        private void OnDestroy() { if (rimOn) SetRim(false); }

        // 각 메쉬의 재질 목록 끝에 림 재질을 덧붙여 한 번 더 그린다(가산). 끄면 뺀다.
        private void SetRim(bool on)
        {
            rimOn = on;
            if (on && rimMaterial == null)
            {
                rimMaterial = new Material(settings.feverRimShader) { name = "FeverRim (runtime)" };
                rimMaterial.SetColor("_RimColor", settings.feverRimColor);
            }
            if (rimMaterial == null) return;
            foreach (SkinnedMeshRenderer smr in runnerSkins) ToggleRim(smr, on);
            foreach (SkinnedMeshRenderer smr in taggerSkins) ToggleRim(smr, on);
        }

        private static void ToggleRim(SkinnedMeshRenderer smr, bool on)
        {
            if (smr == null) return;
            var mats = new List<Material>(smr.sharedMaterials);
            bool has = mats.Contains(rimMaterial);
            if (on == has) return;
            if (on) mats.Add(rimMaterial); else mats.RemoveAll(m => m == rimMaterial);
            smr.sharedMaterials = mats.ToArray();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() => rimMaterial = null;

        private bool IsTagger()
        {
            if (character != null && RoundRoles.IsTagger(character)) return true;

            NetworkGameManager net = NetworkGameManager.Instance;
            if (net == null || !net.InGame || net.TaggerId == 0) return false;
            if (isLocal) return net.TaggerId == net.MyId;
            if (remote != null) return remote.PlayerId != 0 && remote.PlayerId == net.TaggerId;
            return false;
        }

        private void Apply(bool tagger)
        {
            appliedState = tagger ? 1 : 0;
            if (tagger) BuildTagger();
            if (rimOn) SetRim(true);   // 새로 만든 다람쥐 메쉬에도 림라이트
            bool hasTaggerSkin = taggerSkins.Count > 0;

            foreach (SkinnedMeshRenderer smr in runnerSkins)
                if (smr != null) smr.enabled = !(tagger && hasTaggerSkin);
            foreach (SkinnedMeshRenderer smr in taggerSkins)
                if (smr != null) smr.enabled = tagger;
            if (taggerCake != null) taggerCake.SetActive(tagger);

            // 고양이 메쉬를 끄면 Animator가 '안 보인다'고 보고 뼈를 멈춘다(Cull Update Transforms).
            // 다람쥐 메쉬는 나중에 붙여서 Animator가 모르므로, 술래일 때는 항상 움직이게 한다.
            if (animator != null)
                animator.cullingMode = tagger && hasTaggerSkin ? AnimatorCullingMode.AlwaysAnimate : defaultCulling;
        }

        // 다람쥐 메쉬를 고양이 뼈대(이름이 같다)에 그대로 붙인다. 애니메이터는 그대로 쓴다.
        private void BuildTagger()
        {
            if (taggerBuilt || settings == null) return;
            taggerBuilt = true;

            int layer = runnerSkins.Count > 0 ? runnerSkins[0].gameObject.layer : gameObject.layer;

            if (settings.taggerModel != null && skinParent != null)
            {
                var holder = new GameObject("TaggerModelHolder");
                holder.SetActive(false);
                GameObject model = Instantiate(settings.taggerModel, holder.transform);
                foreach (SkinnedMeshRenderer src in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var go = new GameObject(src.name + " (Tagger)");
                    go.layer = layer;
                    go.transform.SetParent(skinParent, false);
                    go.transform.localPosition = src.transform.localPosition;
                    go.transform.localRotation = src.transform.localRotation;
                    go.transform.localScale = src.transform.localScale;

                    var dst = go.AddComponent<SkinnedMeshRenderer>();
                    dst.sharedMesh = src.sharedMesh;
                    dst.sharedMaterials = src.sharedMaterials;
                    dst.shadowCastingMode = src.shadowCastingMode;
                    dst.receiveShadows = src.receiveShadows;
                    dst.updateWhenOffscreen = src.updateWhenOffscreen;
                    dst.quality = src.quality;

                    Transform[] srcBones = src.bones;
                    var mapped = new Transform[srcBones.Length];
                    for (int i = 0; i < srcBones.Length; i++)
                        mapped[i] = srcBones[i] != null && bones.TryGetValue(srcBones[i].name, out Transform b) ? b : null;
                    dst.bones = mapped;
                    dst.rootBone = src.rootBone != null && bones.TryGetValue(src.rootBone.name, out Transform rb)
                        ? rb : (runnerSkins.Count > 0 ? runnerSkins[0].rootBone : null);
                    dst.localBounds = src.localBounds;
                    for (int i = 0; src.sharedMesh != null && i < src.sharedMesh.blendShapeCount; i++)
                        dst.SetBlendShapeWeight(i, src.GetBlendShapeWeight(i));

                    dst.enabled = false;
                    taggerSkins.Add(dst);
                }
                Destroy(holder);
            }

            if (settings.taggerCake != null && hand != null)
            {
                taggerCake = Instantiate(settings.taggerCake, hand, false);
                taggerCake.name = settings.taggerCake.name;
                taggerCake.transform.localPosition = settings.cakeLocalPosition;
                taggerCake.transform.localRotation = settings.cakeLocalRotation;
                foreach (Transform t in taggerCake.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
                foreach (Collider c in taggerCake.GetComponentsInChildren<Collider>(true)) Destroy(c);
                taggerCake.SetActive(false);
            }
        }

        private void HandleAttack()
        {
            if (settings != null) SwingSlash.Play(transform, settings);
        }
    }
}
