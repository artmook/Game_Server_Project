/*
[ 코드 설명 ]

AIPuppetSource (AI 꼭두각시 이동, 끊김 줄이기)

AI 호스트가 아닌 화면의 AI를 움직이는 ICommandSource이다. NetworkAISync가 AI에 붙인다.
원격 플레이어용 RemoteCommandSource는 그대로 두고, AI만 이 방식으로 움직인다.

예전(RemoteCommandSource) 방식은 받은 위치에 도착하면 멈췄다가 다음 위치(0.1초 뒤)가 오면 다시 출발해
걷기·멈춤이 반복되어 끊겨 보였다. 여기서는
1. 최근 두 위치로 속도를 구하고, 다음 위치가 올 때까지 그 속도로 앞을 예측한 점을 따라간다(최대 extrapolateLimit초).
2. 예측점에 거의 닿아도 호스트에서 움직이는 중이면 멈추지 않고 진행 방향으로 계속 걷는다.
3. 방향은 부드럽게 돌린다. 크게 벌어지면(snapDistance) 순간이동으로 맞춘다.
이동 자체는 기존 CharacterMove·애니메이션을 그대로 쓴다.
*/

using UnityEngine;

namespace GameServer
{
    [RequireComponent(typeof(CharacterMove))]
    public class AIPuppetSource : MonoBehaviour, ICommandSource
    {
        [SerializeField] private float snapDistance = 3f;          // 이보다 벌어지면 순간이동
        [SerializeField] private float extrapolateLimit = 0.25f;   // 다음 위치가 늦게 와도 이만큼까지만 앞을 예측
        [SerializeField] private float lead = 0.1f;                // 전송 간격만큼 앞을 본다
        [SerializeField] private float stopDistance = 0.15f;       // 호스트에서 멈춰 있을 때 이 안이면 도착
        [SerializeField] private float turnSmooth = 10f;

        private CharacterMove motor;
        private Vector3 lastPosition;
        private Vector3 velocity;
        private float lastTime;
        private float targetRotation;
        private float reportedSpeed;
        private bool hasTarget;
        private Vector3 smoothedDir;

        private int commandFrame = -1;
        private CharacterCommand frameCommand;

        private void Awake() => motor = GetComponent<CharacterMove>();

        public void SetState(Vector3 position, float rotationY, float speed)
        {
            float now = Time.time;
            if (hasTarget)
            {
                float dt = now - lastTime;
                if (dt > 0.02f)
                {
                    Vector3 v = (position - lastPosition) / dt;
                    v.y = 0f;
                    velocity = Vector3.Lerp(velocity, v, 0.6f);   // 도착 간격이 들쭉날쭉해도 튀지 않게
                }
            }
            else velocity = Vector3.zero;

            if (speed < 0.05f) velocity = Vector3.zero;
            lastPosition = position;
            lastTime = now;
            targetRotation = rotationY;
            reportedSpeed = speed;

            Vector3 gap = position - transform.position;
            if (!hasTarget || gap.sqrMagnitude > snapDistance * snapDistance)
            {
                motor.Teleport(position, Quaternion.Euler(0f, rotationY, 0f));
                smoothedDir = Vector3.zero;
            }
            hasTarget = true;
        }

        // 한 프레임에 여러 번 불려도 같은 명령을 돌려준다.
        public CharacterCommand ReadCommand()
        {
            int frame = Time.frameCount;
            if (commandFrame == frame) return frameCommand;
            commandFrame = frame;

            var command = new CharacterCommand();
            if (hasTarget)
            {
                float age = Mathf.Min(Time.time - lastTime, extrapolateLimit);
                Vector3 predicted = lastPosition + velocity * (age + lead);
                Vector3 delta = predicted - transform.position;
                delta.y = 0f;
                bool hostMoving = reportedSpeed > 0.1f && velocity.sqrMagnitude > 0.01f;

                Vector3 dir = Vector3.zero;
                if (delta.magnitude > stopDistance) dir = delta.normalized;
                else if (hostMoving) dir = velocity.normalized;   // 예측점에 붙어 있어도 멈추지 않는다

                if (dir != Vector3.zero)
                {
                    smoothedDir = smoothedDir == Vector3.zero ? dir
                        : Vector3.Slerp(smoothedDir, dir, 1f - Mathf.Exp(-turnSmooth * Time.deltaTime));
                    command.MoveDirection = smoothedDir.normalized;
                    command.Run = reportedSpeed > (motor.WalkSpeed + motor.RunSpeed) * 0.5f;
                }
                else
                {
                    smoothedDir = Vector3.zero;
                    motor.FaceDirection(Quaternion.Euler(0f, targetRotation, 0f) * Vector3.forward);
                }
            }
            frameCommand = command;
            return command;
        }

        public void ResetSource()
        {
            hasTarget = false;
            velocity = Vector3.zero;
            smoothedDir = Vector3.zero;
            commandFrame = -1;
        }
    }
}
