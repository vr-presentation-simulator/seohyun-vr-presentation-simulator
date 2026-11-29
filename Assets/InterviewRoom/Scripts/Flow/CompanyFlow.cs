using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace InterviewSim
{
    /// <summary>
    /// 회사 씬 흐름 (직접 걸어 다니는 버전):
    /// 채용센터 안내 데스크에서 접수 → 걸어서 면접 대기실 키오스크에서 면접 유형 선택
    /// → 복도의 해당 면접실 앞 의자를 가리켜 앉기(이동 잠금) → 호출(문 잠금 해제, 이동 허용)
    /// → 문 손잡이를 잡고 열면 페이드 후 면접실 씬.
    /// </summary>
    public class CompanyFlow : MonoBehaviour
    {
        public enum Phase { CheckIn, Explore, Selected, Seated, Called, Entering }

        [System.Serializable]
        public class RoomEntry
        {
            public InterviewType type;
            public string displayName = "1:1 면접실";
            [Tooltip("Build Settings에 등록된 면접실 씬 이름")]
            public string sceneName = "InterviewRoom";
            [Tooltip("문 앞 대기 의자의 착석 기준점")]
            public CandidateSeat waitingSeat;
            [Tooltip("대기 의자를 가리켜 앉게 하는 ClickTarget")]
            public ClickTarget seatTarget;
            [Tooltip("선택했을 때 의자 위에 켜지는 표시")]
            public GameObject seatMarker;
            [Tooltip("호출되면 잠금이 풀리는 면접실 문")]
            public HingedDoor door;
            [Tooltip("대기 안내 패널을 띄울 위치")]
            public Transform waitingPanelAnchor;
        }

        [Header("면접실")]
        [SerializeField] List<RoomEntry> rooms = new List<RoomEntry>();

        [Header("플레이어")]
        [SerializeField] PlayerRig player;
        [Tooltip("시작 위치 (채용센터 안내 데스크 앞)")]
        [SerializeField] CandidateSeat startSpot;

        [Header("UI")]
        [SerializeField] TMP_Text checkInText;
        [SerializeField] GameObject checkInButton;
        [SerializeField] TMP_Text selectionStatusText;
        [SerializeField] GameObject waitingPanel;
        [SerializeField] TMP_Text waitingText;

        [Header("진행")]
        [Tooltip("의자에 앉은 뒤 면접관이 부를 때까지의 시간(초)")]
        [SerializeField] float callDelaySeconds = 4f;
        [Tooltip("켜면 시작 자리(안내 데스크)에서 면접 유형을 고르자마자 면접실 씬으로 바로 입장 (대기실·의자·문 단계 생략)")]
        [SerializeField] bool directEntry = true;
        [SerializeField] ScreenFader fader;

        public Phase CurrentPhase { get; private set; } = Phase.CheckIn;
        public RoomEntry SelectedRoom { get; private set; }
        float seatedTime;

        void Start()
        {
            for (int i = 0; i < rooms.Count; i++)
            {
                var r = rooms[i]; int index = i;
                if (r.door) { r.door.SetLocked(true); r.door.Opened.AddListener(() => OnDoorOpened(index)); }
                if (r.seatTarget) { r.seatTarget.interactable = false; r.seatTarget.onClick.AddListener(() => SitDown(index)); }
                if (r.seatMarker) r.seatMarker.SetActive(false);
            }
            if (waitingPanel) waitingPanel.SetActive(false);
            if (player && startSpot) player.StandAt(startSpot);
            SetText(checkInText, "채용센터에 오신 것을 환영합니다\n<size=70%>면접 접수를 도와드릴까요?</size>");
            SetText(selectionStatusText, "채용센터 안내 데스크에서 먼저 접수해 주세요");
            CurrentPhase = Phase.CheckIn;

            if (directEntry)
            {
                // 시작 자리에서 바로 고르는 모드: 접수 화면 대신 선택 화면을 쓰고, 고르면 곧바로 면접실로
                if (checkInText) checkInText.canvas.rootCanvas.gameObject.SetActive(false);
                SetText(selectionStatusText, "면접 또는 발표를 고르세요\n<size=70%>고르면 바로 입장합니다</size>");
                CurrentPhase = Phase.Explore;
            }
        }

        void Update()
        {
            if (CurrentPhase == Phase.Seated && Time.time - seatedTime >= callDelaySeconds) Call();
        }

        // ───────── 공개 진입점 ─────────

        public void CheckIn()
        {
            if (CurrentPhase != Phase.CheckIn) return;
            if (checkInButton) checkInButton.SetActive(false);
            SetText(checkInText, "접수가 완료되었습니다\n<size=70%>안쪽 면접 대기실로 이동해 주세요</size>");
            SetText(selectionStatusText, "면접 유형을 선택하세요");
            CurrentPhase = Phase.Explore;
        }

        public void SelectOneOnOne() => Select(InterviewType.OneOnOne);
        public void SelectTwoOnOne() => Select(InterviewType.TwoOnOne);
        public void SelectGroup() => Select(InterviewType.Group);
        public void SelectPresentation() => Select(InterviewType.Presentation);

        public void Select(InterviewType type)
        {
            if (CurrentPhase != Phase.Explore && CurrentPhase != Phase.Selected) return;
            var room = rooms.Find(r => r.type == type);
            if (room == null) return;
            SelectedRoom = room;
            InterviewSelection.Set(type);
            if (directEntry)
            {
                CurrentPhase = Phase.Entering;
                SetText(selectionStatusText, $"{room.displayName}으로 입장합니다");
                if (fader != null) fader.FadeOutAndLoad(room.sceneName);
                else UnityEngine.SceneManagement.SceneManager.LoadScene(room.sceneName);
                return;
            }
            foreach (var r in rooms)
            {
                bool on = r == room;
                if (r.seatMarker) r.seatMarker.SetActive(on);
                if (r.seatTarget) r.seatTarget.interactable = on;
            }
            SetText(selectionStatusText, $"{room.displayName} 선택\n<size=70%>복도의 {room.displayName} 앞 의자에 앉아 주세요</size>");
            CurrentPhase = Phase.Selected;
        }

        public void SitDown(int index)
        {
            if (CurrentPhase != Phase.Selected || index < 0 || index >= rooms.Count || rooms[index] != SelectedRoom) return;
            var room = SelectedRoom;
            CurrentPhase = Phase.Seated;
            if (room.seatMarker) room.seatMarker.SetActive(false);
            if (room.seatTarget) room.seatTarget.interactable = false;
            RunWithFade(() =>
            {
                if (player) player.SitAt(room.waitingSeat);
                ShowWaiting(room, $"{room.displayName} 앞에서 대기 중입니다\n<size=70%>잠시 후 면접관이 부릅니다</size>");
                seatedTime = Time.time;
            });
        }

        /// <summary>면접관 호출. 문 잠금을 풀고 일어날 수 있게 한다.</summary>
        public void Call()
        {
            if (CurrentPhase != Phase.Seated) return;
            CurrentPhase = Phase.Called;
            if (SelectedRoom.door) SelectedRoom.door.SetLocked(false);
            if (player) player.StandUp();
            ShowWaiting(SelectedRoom, $"{SelectedRoom.displayName}\n<size=75%>들어오세요. 문을 열고 입장해 주세요</size>");
        }

        /// <summary>대기 중에 다시 고르기 (의자에서 일어나 키오스크로 돌아간다).</summary>
        public void CancelWaiting()
        {
            if (CurrentPhase != Phase.Seated && CurrentPhase != Phase.Called) return;
            if (SelectedRoom.door) SelectedRoom.door.SetLocked(true);
            if (waitingPanel) waitingPanel.SetActive(false);
            if (player) player.StandUp();
            SetText(selectionStatusText, "면접 유형을 다시 선택하세요");
            CurrentPhase = Phase.Explore;
        }

        // ───────── 내부 ─────────

        void OnDoorOpened(int index)
        {
            if (CurrentPhase != Phase.Called || rooms[index] != SelectedRoom) return;
            CurrentPhase = Phase.Entering;
            if (waitingPanel) waitingPanel.SetActive(false);
            if (fader != null) fader.FadeOutAndLoad(SelectedRoom.sceneName);
            else UnityEngine.SceneManagement.SceneManager.LoadScene(SelectedRoom.sceneName);
        }

        void ShowWaiting(RoomEntry room, string message)
        {
            if (!waitingPanel) return;
            waitingPanel.SetActive(true);
            if (room.waitingPanelAnchor)
                waitingPanel.transform.SetPositionAndRotation(room.waitingPanelAnchor.position, room.waitingPanelAnchor.rotation);
            SetText(waitingText, message);
        }

        void RunWithFade(System.Action move)
        {
            if (fader == null || !fader.FadeThrough(move)) move();
        }

        static void SetText(TMP_Text t, string s) { if (t) t.text = s; }
    }
}
