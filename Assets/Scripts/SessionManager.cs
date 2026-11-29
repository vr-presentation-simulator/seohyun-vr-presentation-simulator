using System;
using System.IO;
using System.Text;
using UnityEngine;
using PresentationSimulator.Gesture;
using PresentationSimulator.HandRecording;

public class SessionManager : MonoBehaviour
{
    [SerializeField]
    private TranscriptManager transcriptManager;

    [Header("손 동작 (비워두면 말만 기록·평가)")]
    [SerializeField] private HandMotionRecorder handRecorder;
    [SerializeField] private GestureAnalyzer gestureAnalyzer;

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

        // 말과 손의 0초를 맞추려고 STT 시작과 같은 프레임에 손 녹화 시작
        if (handRecorder != null)
        {
            handRecorder.StartRecording(SessionFolder);
            if (gestureAnalyzer != null) gestureAnalyzer.BeginSession(SessionFolder, SessionId);
        }
    }

    public void EndSession()
    {
        if (State != "Recording") return;

        sessionInfo.durationSeconds = GetElapsedTime();

        sessionInfo.endDateTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        State = "Transcribing";

        SaveSessionInfo();

        transcriptManager.StopRecording();

        if (handRecorder != null)
        {
            handRecorder.StopRecording();
            if (gestureAnalyzer != null) gestureAnalyzer.EndSession();
        }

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