using GameServer;
using System;
using UnityEngine;

namespace GameServer
{
    public class CharacterCombat : MonoBehaviour
    {
        [SerializeField] private float cooldown = 2f;
        [SerializeField] private float wrongHitCooldown = 8f;   // AI를 잘못 때리면 이만큼 기다린다 (오인 공격 페널티)
        [SerializeField] private float attackRange = 3f;      // 공격 사거리
        [Tooltip("조준 보정 반경(m). 조준선이 살짝 빗나가도 이 굵기 안이면 맞힌다. 0이면 끔")]
        [SerializeField] private float aimAssistRadius = 0.5f;
        [SerializeField] private float maxAimDistance = 50f;  // 카메라 Ray 길이
        [SerializeField] private LayerMask hittableLayers = ~0;
        [SerializeField] private bool canDealDamage = true;
        [SerializeField] private HitEffectPool hitEffectPool;

        private readonly RaycastHit[] hitBuffer = new RaycastHit[16];
        private float cooldownRemaining;
        private float currentDuration;   // 지금 돌고 있는 쿨타임 길이(기본 + 패널티). UI 게이지용

        public float CooldownDuration => CurrentCooldownDuration;
        public float CurrentCooldownDuration => currentDuration > 0f ? currentDuration : cooldown;
        public bool IsPenalized { get; private set; }   // 이번 쿨타임이 패널티(오인 공격 등)로 늘어났는지
        public float CooldownRemaining => cooldownRemaining;
        public bool IsReady => cooldownRemaining <= 0f;
        // false: 공격 자체를 못 한다(모션·이펙트·쿨타임 없음). MissionIntro가 도망자일 때 끈다.
        public bool CanDealDamage { get => canDealDamage; set => canDealDamage = value; }
        // false: 공격 불가. RoleAppearance가 술래가 아닐 때 끈다(대기실 포함).
        public bool AttackEnabled { get; set; } = true;

        public event Action AttackPerformed;
        public event Action<IDamageable> TargetHit;
        public event Action WrongHit;                  // 사람이 아닌 AI를 맞혔을 때
        public event Action<float> CooldownPenaltyApplied;   // 오인 공격 패널티로 걸린 쿨타임(초). 공격 버튼 위 알림용


        public void Tick(float deltaTime)
        {
            if (cooldownRemaining > 0f)
            {
                cooldownRemaining = Mathf.Max(0f, cooldownRemaining - deltaTime);
                if (cooldownRemaining <= 0f) IsPenalized = false;
            }
        }

        public void ResetCooldown()
        {
            cooldownRemaining = 0f;
            IsPenalized = false;
        }

        public bool TryAttack(in CharacterCommand command, CharacterAnimator characterAnimator)
        {
            // 술래만 공격한다. 도망자·AI는 클릭해도 공격 모션이 나오지 않는다.
            if (!IsReady || !canDealDamage || !AttackEnabled) return false;

            cooldownRemaining = cooldown;
            currentDuration = cooldown;
            IsPenalized = false;

            characterAnimator.PlayAttack();
            AttackPerformed?.Invoke();

            if (command.HasAim)
                TryHit(command.AimRay);

            return true;
        }

        private bool TryAimAssist(Ray ray, out RaycastHit result)
        {
            result = default;
            int count = Physics.SphereCastNonAlloc(ray, aimAssistRadius, hitBuffer, maxAimDistance,
                                                   hittableLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hitBuffer[i];
                if (hit.collider.transform.IsChildOf(transform)) continue;
                if (hit.distance <= 0f) continue;   // 시작부터 겹친 콜라이더(카메라 주변)는 뺀다
                if (hit.distance < best) { best = hit.distance; result = hit; found = true; }
            }
            if (!found) return false;
            IDamageable target = result.collider.GetComponentInParent<IDamageable>();
            if (target == null || !target.IsAlive) return false;   // 가장 먼저 걸린 것이 벽이면 실패
            return Vector3.Distance(transform.position, result.point) <= attackRange;
        }

        private void TryHit(Ray ray)
        {
            int count = Physics.RaycastNonAlloc(ray, hitBuffer, maxAimDistance,
                                                hittableLayers, QueryTriggerInteraction.Ignore);

            bool found = false;
            RaycastHit closest = default;
            float closestDistance = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = hitBuffer[i];
                if (hit.collider.transform.IsChildOf(transform)) continue;
                if (hit.distance < closestDistance)
                {
                    closestDistance = hit.distance;
                    closest = hit;
                    found = true;
                }
            }
            IDamageable target = null;
            if (found && Vector3.Distance(transform.position, closest.point) <= attackRange)   // 사거리
                target = closest.collider.GetComponentInParent<IDamageable>();

            // 조준 보정: 조준선(가는 선)이 아슬아슬하게 빗나갔으면 조금 굵은 선(aimAssistRadius)으로 한 번 더 본다.
            // 벽이 먼저 걸리면 맞히지 않고, 사거리 밖이나 뒤쪽은 그대로 안 맞는다.
            if ((target == null || !target.IsAlive) && aimAssistRadius > 0f && TryAimAssist(ray, out RaycastHit assisted))
            {
                closest = assisted;
                target = assisted.collider.GetComponentInParent<IDamageable>();
            }
            if (target == null || !target.IsAlive) return;

            target.TakeHit(new HitInfo(gameObject, closest.point, closest.normal));
            if (hitEffectPool != null) hitEffectPool.Play(closest.point, closest.normal);
            TargetHit?.Invoke(target);

            // 오인 공격: AI를 맞히면 다음 공격까지 더 오래 기다린다. (원격 플레이어는 Player 태그)
            if (target is Component hitComponent && !hitComponent.CompareTag("Player"))
            {
                cooldownRemaining = currentDuration = wrongHitCooldown;
                IsPenalized = true;
                WrongHit?.Invoke();
                CooldownPenaltyApplied?.Invoke(wrongHitCooldown);   // 공격 버튼 위 "오인 공격 패널티" 알림
            }
        }
    }
}
