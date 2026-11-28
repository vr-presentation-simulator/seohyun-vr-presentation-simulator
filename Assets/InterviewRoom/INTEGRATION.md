# 면접실 연결 가이드 (초안)

작성: 권대찬, 스크립트 위치: `Assets/InterviewRoom/Scripts`, 네임스페이스: `InterviewSim`

## 흐름

```
Idle ─ShowQuestion→ QuestionShown ─StartAnswer→ Answering ─EndAnswer/제한시간→ Collecting
                                                                                  │ 모든 기록 도착
Failed ←(기록 실패, 시간 초과, 평가 실패)─ Evaluating ←──────────────────────────────┘
                                             │ 결과 도착
                                             └→ ResultShown
```

공통 진입점은 `InterviewSessionController`의 `ShowQuestion()`, `StartAnswer()`, `EndAnswer()`, `ToggleAnswer()`, `ResetInterview()`이다. PC 버튼, 키보드, VR 입력 모두 이 메서드를 호출한다.

## 기록 기능 연결 (서기범: 행동 기록, 우서현: STT)

`AnswerRecorderBehaviour`를 상속한 컴포넌트를 만들어 컨트롤러의 `recorders` 목록에 넣는다. 기존 코드는 그대로 두고 감싸는 어댑터로 만들면 된다.

```csharp
public class SttRecorderAdapter : AnswerRecorderBehaviour
{
    public override RecordKind Kind => RecordKind.Speech;

    public override void BeginRecording(AnswerSession session)
    {
        // 기존 녹음 시작 코드 호출. session.sessionId를 함께 저장
    }

    public override void EndRecording(AnswerSession session, Action<RecorderOutput> onComplete)
    {
        // 녹음 종료 → STT 변환이 끝나면
        // onComplete(RecorderOutput.Ok(RecorderId, Kind, transcriptText));
        // 실패하면 onComplete(RecorderOutput.Fail(RecorderId, Kind, "이유"));
    }
}
```

- `onComplete`는 한 번만 호출한다. 백그라운드 스레드(Azure SDK 콜백 등)에서 호출해도 된다.
- `collectTimeoutSeconds`(기본 30초) 안에 모든 기록이 돌아와야 평가로 넘어간다.
- 행동 기록 payload는 JSON 문자열을 권장한다. `Kind`는 `RecordKind.Behavior`로 둔다.

## 평가 기능 연결 (우서현)

`InterviewEvaluatorBehaviour`를 상속해 컨트롤러의 `evaluator`에 연결한다.

```csharp
public override void Evaluate(EvaluationRequest request,
                              Action<EvaluationResult> onSuccess, Action<string> onError)
{
    string transcript = request.GetPayload(RecordKind.Speech);
    string behavior   = request.GetPayload(RecordKind.Behavior);
    string gaze       = request.GetPayload(RecordKind.Gaze);
    // LLM 호출 → onSuccess(new EvaluationResult { score = 82, feedback = "..." });
    //           실패 시 onError("이유");
}
```

평가 요청은 답변 한 번에 한 번만 전달된다. 결과 화면에 더 표시할 항목이 있으면 `EvaluationResult`에 필드를 추가하고 `InterviewUI.FormatResult`를 고친다.

## 시선 기록

- `InterviewerFace` 오브젝트에 `GazeTarget`(ID 기본값 `Interviewer`)을 붙인다.
- `GazeTracker`는 머리 정면과 대상 사이 각도(기본 15°)로 판정한다. 콜라이더나 레이어가 필요 없다.
- 결과 JSON의 `label`은 "면접관 방향을 바라본 시간"이다 (Quest 2/3에는 시선 추적이 없음).
- 행동 기록에 합칠 경우 `GazeTracker`를 recorders에서 빼고 `LastSummary`를 가져다 쓴다.

## 착석 기준점

- `CandidateSeat` 위치는 의자 앞쪽 바닥, 파란 축은 면접관 방향이다. 눈높이는 `seatedEyeHeight`(기본 1.2m)로 따로 둔다.
- XR 리그는 `AlignRig(rigRoot, head, floorTrackingOrigin)`로 맞춘다. Tracking Origin이 Floor면 `true`, Device면 `false`.

## 팀과 정할 것

| 항목 | 현재 초안 값 |
| --- | --- |
| 답변 제한시간 | 0 (자동 종료 없음) |
| 시선 판정 각도 | 15° |
| 착석 눈높이 | 1.2m |
| 기록 하나라도 실패 시 | 평가하지 않고 실패 표시 (`requireAllRecords`) |
| 결과 표시 항목 | 점수(0~100), 피드백 텍스트 |
