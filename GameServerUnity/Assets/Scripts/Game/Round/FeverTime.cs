using UnityEngine;

namespace GameServer
{
    // 피버타임(남은 시간 30초 이하) 여부. RoundManager가 켜고 끄며, RoleAppearance가 보고 림라이트를 켠다.
    public static class FeverTime
    {
        public static bool Active;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnPlay() => Active = false;
    }
}
