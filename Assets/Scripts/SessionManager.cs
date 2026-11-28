using System;
using System.IO;
using System.Text;
using UnityEngine;

public class SessionManager : MonoBehaviour
{
    [SerializeField]
    private TranscriptManager transcriptManager;

    public string SessionId { get; private set; }
    public string SessionFolder { get; private set; }

    public string State { get; private set; } = "Idle";

    private double startTime;
    private SessionInfo sessionInfo;

    public bool IsBusy =>
        State == "Recording" ||
        State == "Transcribing" ||
        State == "Evaluating";

    [Serializable]
    public class SessionInfo
    {
        public string sessionId;
        public string startDateTime;
        public string endDateTime;
        public float durationSeconds;
        public string status;
    }

    public void StartSession()
    {
        if (IsBusy)
        {
            Debug.LogWarning("[Session] 이미 진행 중입니다.");
            return;
        }

        DateTime now = DateTime.Now;

        SessionId = now.ToString("yyyy-MM-dd_HH-mm-ss_fff");

        SessionFolder = Path.Combine(Application.persistentDataPath,"Sessions", SessionId);

        Directory.CreateDirectory(SessionFolder);

        sessionInfo = new SessionInfo
        {
            sessionId = SessionId,
            startDateTime = now.ToString("yyyy-MM-dd HH:mm:ss"),
            status = "Recording"
        };

        State = "Recording";
        startTime = Time.realtimeSinceStartupAsDouble;

        SaveSessionInfo();

        Debug.Log("[Session] 시작: " + SessionId);
        Debug.Log("[Session Path] " + SessionFolder);

        transcriptManager.StartRecording();
    }

    public void EndSession()
    {
        if (State != "Recording") return;

        sessionInfo.durationSeconds = GetElapsedTime();

        sessionInfo.endDateTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        State = "Transcribing";

        SaveSessionInfo();

        transcriptManager.StopRecording();

        Debug.Log("[Session] 발표 종료");
        Debug.Log("[Session] 발표 시간: " + sessionInfo.durationSeconds + "초");
    }

    public void MarkEvaluating()
    {
        if (State != "Transcribing") return;

        State = "Evaluating";
        SaveSessionInfo();
    }

    public void FinishSession(bool success)
    {
        if (sessionInfo == null) return;

        State = success ? "Completed" : "Error";

        SaveSessionInfo();

        Debug.Log("[Session] 최종 상태: " + State);
    }

    public float GetElapsedTime()
    {
        if (State == "Recording")
        {
            return (float)(Time.realtimeSinceStartupAsDouble - startTime);
        }

        return sessionInfo != null? sessionInfo.durationSeconds: 0f;
    }

    private void SaveSessionInfo()
    {
        sessionInfo.status = State;

        string path = Path.Combine(SessionFolder,"session_info.json");

        string json = JsonUtility.ToJson(sessionInfo, true);

        File.WriteAllText(path, json, Encoding.UTF8);
    }
}