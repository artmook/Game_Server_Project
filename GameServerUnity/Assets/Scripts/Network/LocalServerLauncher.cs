/*
[ 코드 설명 ]

LocalServerLauncher (로비의 "서버 열기" 버튼)

1. 이 PC에서 게임 서버(Server.exe)를 실행하고, 서버가 열리면 NetworkGameManager.Connect로 바로 접속한다.
2. 서버 실행 파일 찾는 순서
   - NetworkGameManager 인스펙터의 Local Server Path (Server.exe, Server.dll, Server.csproj 또는 그 폴더,
     절대 경로 또는 Unity 프로젝트 폴더 기준 상대 경로)
   - StreamingAssets/Server/Server.exe (빌드에 서버를 같이 넣은 경우)
   - 프로젝트 위쪽 폴더들에서 "Server/bin/{Debug,Release}/net10.0/Server.exe" 자동 검색
     (예: D:\GS_Project\Server\Game_Server_Project\Server\bin\Debug\net10.0\Server.exe)
   - 실행 파일이 없고 Server.csproj만 있으면 "dotnet run --project"로 실행한다.
3. 서버 창은 콘솔로 보인다(로그 확인용). 이 게임이 연 서버는 게임을 끄면(플레이 종료 포함) 같이 닫는다.
4. 이미 서버가 켜져 있으면 새로 열지 않고 접속만 한다.
NetworkGameManager가 실행할 때 같은 오브젝트에 자동으로 붙인다(씬 수정 불필요).
*/

using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GameServer
{
    public class LocalServerLauncher : MonoBehaviour
    {
        [Tooltip("비워 두면 자동으로 찾는다. Server.exe / Server.dll / Server.csproj 또는 그 폴더")]
        [SerializeField] private string serverPath = "";
        [SerializeField] private float connectTimeout = 15f;

        private Process process;
        private Coroutine connecting;

        public bool IsLaunching => connecting != null;
        public string LastMessage { get; private set; } = "";
        public event Action<string> StatusChanged;   // 화면에 보여 줄 짧은 안내

        // 버튼에서 부른다. 서버를 열고(이미 있으면 그대로) 접속까지 한다.
        public void LaunchAndConnect(NetworkGameManager network)
        {
            if (network == null || connecting != null) return;
            if (network.IsConnected) { Report("이미 서버에 접속되어 있어요"); return; }
            // NetworkGameManager 인스펙터의 "Local Server Path"가 있으면 그 경로를 먼저 쓴다(플레이 전에 넣어 둘 수 있다).
            if (!string.IsNullOrWhiteSpace(network.LocalServerPath)) serverPath = network.LocalServerPath;

            if (!IsPortOpen(network.Host, network.Port))
            {
                if (!IsLocal(network.Host)) { Report($"이 PC의 서버만 열 수 있어요 (접속 주소: {network.Host})"); return; }
                if (!TryStartServer(network.Port, out string error)) { Report(error); return; }
                Report("서버를 여는 중...");
            }
            connecting = StartCoroutine(ConnectWhenReady(network));
        }

        private IEnumerator ConnectWhenReady(NetworkGameManager network)
        {
            float until = Time.realtimeSinceStartup + connectTimeout;
            while (Time.realtimeSinceStartup < until)
            {
                if (process != null && process.HasExited)
                {
                    Report("서버가 바로 종료됐어요. 7777 포트를 다른 프로그램이 쓰는지 확인해 주세요");
                    connecting = null;
                    yield break;
                }
                if (IsPortOpen(network.Host, network.Port))
                {
                    network.Connect();
                    Report("서버에 접속하는 중...");
                    connecting = null;
                    yield break;
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            Report("서버가 열리지 않았어요. 서버 창의 오류를 확인해 주세요");
            connecting = null;
        }

        // ───────────── 서버 실행 ─────────────

        private bool TryStartServer(int port, out string error)
        {
            error = "";
            string target = ResolveServer();
            if (target == null)
            {
                error = "서버 실행 파일을 찾지 못했어요. 서버를 dotnet build 하거나 LobbyScene의 NetworkGameManager에서 Local Server Path를 지정해 주세요";
                return false;
            }
            try
            {
                var info = new ProcessStartInfo { UseShellExecute = true };   // 콘솔 창으로 띄워 로그를 볼 수 있게
                if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    info.FileName = target;
                    info.WorkingDirectory = Path.GetDirectoryName(target);
                }
                else if (target.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    info.FileName = "dotnet";
                    info.Arguments = $"\"{target}\"";
                    info.WorkingDirectory = Path.GetDirectoryName(target);
                }
                else // .csproj
                {
                    info.FileName = "dotnet";
                    info.Arguments = $"run --project \"{target}\"";
                    info.WorkingDirectory = Path.GetDirectoryName(target);
                }
                process = Process.Start(info);
                Debug.Log($"[SERVER] 서버 실행: {info.FileName} {info.Arguments} (포트 {port})");
                return process != null;
            }
            catch (Exception e)
            {
                error = $"서버를 실행하지 못했어요: {e.Message}";
                Debug.LogException(e);
                return false;
            }
        }

        private string ResolveServer()
        {
            if (!string.IsNullOrWhiteSpace(serverPath))
            {
                // 상대 경로는 Unity 프로젝트 폴더(Assets의 위) 기준으로 본다.
                string path = serverPath.Trim().Trim('"');
                if (!Path.IsPathRooted(path)) path = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", path);
                string found = FromPath(path);
                if (found != null) return found;
                Debug.LogWarning($"[SERVER] Server Path에서 서버를 찾지 못했습니다: {serverPath}");
            }

            string bundled = Path.Combine(Application.streamingAssetsPath, "Server", "Server.exe");
            if (File.Exists(bundled)) return bundled;

            // 프로젝트(Assets) 위쪽 폴더들을 올라가며 흔한 위치를 찾는다.
            var dir = new DirectoryInfo(Application.dataPath);
            for (int depth = 0; depth < 5 && dir != null; depth++, dir = dir.Parent)
            {
                foreach (string candidate in new[]
                         {
                             Path.Combine(dir.FullName, "Server", "Game_Server_Project", "Server"),
                             Path.Combine(dir.FullName, "Game_Server_Project", "Server"),
                             Path.Combine(dir.FullName, "Server"),
                         })
                {
                    string found = FromPath(candidate);
                    if (found != null) return found;
                }
            }
            return null;
        }

        // 파일이면 그대로, 폴더면 bin 아래 Server.exe → Server.dll → Server.csproj 순으로 찾는다.
        private static string FromPath(string path)
        {
            if (File.Exists(path)) return Path.GetFullPath(path);
            if (!Directory.Exists(path)) return null;
            foreach (string config in new[] { "Debug", "Release" })
            {
                string bin = Path.Combine(path, "bin", config, "net10.0");
                if (File.Exists(Path.Combine(bin, "Server.exe"))) return Path.Combine(bin, "Server.exe");
                if (File.Exists(Path.Combine(bin, "Server.dll"))) return Path.Combine(bin, "Server.dll");
            }
            if (File.Exists(Path.Combine(path, "Server.exe"))) return Path.Combine(path, "Server.exe");
            if (File.Exists(Path.Combine(path, "Server.csproj"))) return Path.Combine(path, "Server.csproj");
            return null;
        }

        // ───────────── 도우미 ─────────────

        private static bool IsLocal(string host) =>
            host == "127.0.0.1" || host == "localhost" || host == "::1";

        private static bool IsPortOpen(string host, int port)
        {
            try
            {
                using var client = new TcpClient();
                IAsyncResult result = client.BeginConnect(host, port, null, null);
                bool ok = result.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(250)) && client.Connected;
                if (ok) client.EndConnect(result);
                return ok;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void Report(string message)
        {
            LastMessage = message;
            StatusChanged?.Invoke(message);
        }

        // 이 게임이 연 서버만 같이 닫는다(다른 사람이 연 서버나 따로 켠 서버는 건드리지 않는다).
        private void OnApplicationQuit() => StopServer();
        private void OnDestroy() => StopServer();

        private void StopServer()
        {
            try
            {
                if (process != null && !process.HasExited) process.Kill();
            }
            catch (Exception) { /* 이미 닫혔다 */ }
            process = null;
        }
    }
}
