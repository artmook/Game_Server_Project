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
            if (!found) return;

            // 사거리
            if (Vector3.Distance(transform.position, closest.point) > attackRange) return;

            IDamageable target = closest.collider.GetComponentInParent<IDamageable>();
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
