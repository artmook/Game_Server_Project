using UnityEngine;

namespace GameServer
{
    public class UIPresent : MonoBehaviour
    {
        [SerializeField] private UIView view;
        [SerializeField] private SurvivorCounter survivors;   // ← gameManager 대신
        [SerializeField] private Character player;
        [Tooltip("다른 사람의 잡기·미션 완료 알림용. 비워 두면 씬에서 찾는다.")]
        [SerializeField] private NetworkGameManager network;

        private void Awake()
        {
            if (network == null) network = FindFirstObjectByType<NetworkGameManager>();
        }

        private void OnEnable()
        {
            CharacterHealth.AnyDied += HandleAnyDied;
            if (player != null && player.TryGetComponent(out CharacterCombat c)) c.CooldownPenaltyApplied += view.ShowPenalty;
            if (network != null)
            {
                network.PlayerKilled += HandlePlayerKilled;
                network.MissionReported += HandleMissionReported;
                network.TaggerHitAI += HandleTaggerHitAI;
            }
            if (survivors == null) return;
            survivors.RemainingPlayersChanged += view.SetRemainingPlayers;
        }

        private void OnDisable()
        {
            CharacterHealth.AnyDied -= HandleAnyDied;
            if (player != null && player.TryGetComponent(out CharacterCombat c)) c.CooldownPenaltyApplied -= view.ShowPenalty;
            if (network != null)
            {
                network.PlayerKilled -= HandlePlayerKilled;
                network.MissionReported -= HandleMissionReported;
                network.TaggerHitAI -= HandleTaggerHitAI;
            }
            if (survivors == null) return;
            survivors.RemainingPlayersChanged -= view.SetRemainingPlayers;
        }

        // 서버 KILL 알림(킬 로그): "술래 → 도망자". 술래 본인을 포함해 모두에게 같은 줄을 띄운다.
        // 잡아도 시간이나 보상은 늘지 않는다(서버 규칙).
        private void HandlePlayerKilled(int attacker, int target, int remaining)
        {
            if (attacker == 0) return;
            view.ShowKillLog(network.GetNickname(attacker), network.GetNickname(target), targetIsAI: false);
        }

        // 다른 화면의 술래가 AI를 때렸다(서버 AISTUN): "술래 → AI"
        private void HandleTaggerHitAI()
        {
            if (network.TaggerId == 0 || network.TaggerId == network.MyId) return;   // 내가 술래면 HandleAnyDied가 띄운다
            view.ShowKillLog(network.GetNickname(network.TaggerId), "AI", targetIsAI: true);
        }

        private void HandleMissionReported(int id, int done, int runners)
        {
            string who = id == network.MyId ? "내가" : $"<noparse>{network.GetNickname(id)}</noparse>님이";
            view.ShowFeed($"{who} 미션을 모두 완료했습니다. <color=#FFFFFFAA>({done}/{runners})</color>");
        }

        // 내 캐릭터(술래)가 처치했을 때 킬 로그를 띄운다: "내 이름 → AI" / "내 이름 → 플레이어".
        // 서버 게임에서 플레이어를 잡은 경우는 서버 KILL(HandlePlayerKilled)이 모두에게 띄우므로 여기서는 AI만 띄운다.
        private void HandleAnyDied(CharacterHealth victim, HitInfo hit)
        {
            if (player == null || hit.Attacker != player.gameObject || victim.gameObject == player.gameObject) return;
            bool isAI = !victim.CompareTag("Player");
            bool online = network != null && network.InGame;
            if (online && !isAI) return;
            view.ShowKillLog(MyName(), isAI ? "AI" : DisplayName(victim), isAI);
        }

        private string MyName()
        {
            if (network != null && network.InGame) return network.GetNickname(network.MyId);
            return survivors != null && player != null ? survivors.GetDisplayName(player).Replace(" (술래)", "") : "나";
        }

        private string DisplayName(CharacterHealth victim)
        {
            if (!victim.CompareTag("Player")) return "AI";
            var character = victim.GetComponent<Character>();
            return survivors != null && character != null
                ? survivors.GetDisplayName(character)
                : victim.gameObject.name.Replace("(Clone)", "");
        }

        // Start는 필요 없습니다. SurvivorCounter.Start가 첫 값(3 / 3)을 보내 줍니다.

        private void Update()
        {
            if (player == null) return;
            CharacterCombat combat = player.Combat;
            view.SetCooldown(combat.CooldownRemaining, combat.CurrentCooldownDuration, combat.IsPenalized);
        }
    }
}
