# ElevenLabs STT 타임스탬프 설정

## 1. 수정 목적

Meta XR AI Building Block의 기본 `ElevenLabsProvider`는 음성 인식 API 응답에서 `text`만 반환합니다. 발표 내용과 손동작 및 시선 데이터를 시간 기준으로 비교하기 위해 단어별 시작 시간(`start`)과 종료 시간(`end`)이 포함된 원본 JSON 응답을 추가로 보관하도록 수정합니다.

기존 `SpeechToTextAgent` 및 TTS 기능은 유지하며, 추가 API 호출 없이 기존 STT 요청에서 시간 정보를 함께 받습니다.

## 2. 개발 환경

- Meta XR SDK All-in-One 209.0.0 (개발 당시 버전)
- Meta XR AI Building Blocks / Speech to Text
- ElevenLabs Scribe v1 (`scribe_v1`)
- STT Language: `ko`
- Manual Stop Only: 활성화
- Max Recording Length: 300초 (현재 테스트 설정)

## 3. ElevenLabsProvider.cs 수정

Unity에서 Meta XR 패키지 설치 후 IDE에서 `ElevenLabsProvider.cs`를 검색합니다. 일반적으로 `Library/PackageCache` 하위의 SDK 패키지에서 찾을 수 있습니다. 패키지 버전에 따라 실제 경로는 다를 수 있습니다.

### 3-1. 원본 응답 저장 프로퍼티 추가

`ElevenLabsProvider` 클래스 내부의 `TranscriptResponse` 선언 아래에 다음 코드를 추가합니다.

```csharp
public string LastTranscriptJson { get; private set; }

public void ClearTranscriptJson()
{
    LastTranscriptJson = null;
}
```

### 3-2. TranscribeAsync 메서드 교체

기존 `TranscribeAsync()` 메서드 전체를 아래 코드로 교체합니다. 나머지 SDK 코드는 수정하지 않습니다.

```csharp
public async Task<string> TranscribeAsync(byte[] audioBytes, string language = null, CancellationToken ct = default)
{
    ClearTranscriptJson();

    if (audioBytes == null || audioBytes.Length == 0)
        throw new ArgumentException("ElevenLabs STT: audio buffer is empty.");

    ct.ThrowIfCancellationRequested();

    var baseUrl = endpoint?.TrimEnd('/');

    if (string.IsNullOrWhiteSpace(baseUrl))
        throw new Exception("ElevenLabs STT: endpoint is empty.");

    var url = $"{baseUrl}/v1/speech-to-text";

    var fields = new Dictionary<string, string>
    {
        { "model_id", model },
        { "timestamps_granularity", "word" },
        { "tag_audio_events", sttIncludeAudioEvents ? "true" : "false" }
    };

    var effectiveLanguage = string.IsNullOrEmpty(language) ? sttLanguage : language;

    if (!string.IsNullOrEmpty(effectiveLanguage))
        fields["language_code"] = effectiveLanguage;

    var headers = new Dictionary<string, string> { { "xi-api-key", apiKey } };
    var http = new HttpTransport(authToken: null);

    var json = await http.PostMultipartAsync(url, fields, file: ("file", audioBytes, "clip.wav", "audio/wav"), extra: headers);

    ct.ThrowIfCancellationRequested();

    var resp = JsonUtility.FromJson<TranscriptResponse>(json);
    LastTranscriptJson = json;

    Debug.Log("[STT] 원본 타임스탬프 JSON 수신 완료");

    return resp?.text ?? string.Empty;
}
```

### 3-3. 주요 변경 사항

| 코드 | 역할 |
|---|---|
| `timestamps_granularity = word` | 단어별 시작 및 종료 시간 요청 |
| `tag_audio_events` | 음성 외 이벤트 태그 포함 여부 |
| `LastTranscriptJson` | API 원본 응답을 메모리에 보관 |
| `ClearTranscriptJson()` | 이전 녹음 응답 초기화 |
| `return resp?.text` | 기존 STT 텍스트 반환 기능 유지 |

## 4. Unity Inspector 설정

ElevenLabs Provider 에셋을 다음과 같이 설정합니다.

| 항목 | 값 |
|---|---|
| Endpoint | `https://api.elevenlabs.io` |
| Model | `scribe_v1` |
| STT Language | `ko` |
| API Key | 각 개발자가 로컬에서 설정 |

`TranscriptManager`의 `Eleven Labs Provider` 필드에 STT Building Block이 사용하는 **동일한 Provider 에셋**을 연결합니다. 새 녹음을 시작할 때 `ClearTranscriptJson()`을 호출하고 STT 완료 후 `LastTranscriptJson`을 읽습니다.

```csharp
[SerializeField] private ElevenLabsProvider elevenLabsProvider;

// 녹음 시작 시
// elevenLabsProvider.ClearTranscriptJson();

// STT 완료 후
// string rawJson = elevenLabsProvider.LastTranscriptJson;
```

위 코드는 연결 위치를 설명하는 예시이며 프로젝트의 `TranscriptManager.cs`에는 해당 처리가 구현되어 있습니다. Agent가 같은 Provider 인스턴스를 사용하는지 확인합니다.

## 5. 데이터 처리 구조

```text
SpeechToTextAgent
    -> ElevenLabsProvider (STT + 단어별 타임스탬프)
    -> TranscriptManager (문장 분리 및 정량 지표 계산)
    -> EvaluationManager (LLM 평가)
```

원본 응답은 메모리에서 가공합니다. `type`이 `word`인 항목을 이용하여 문장 또는 의미 구간별 시작·종료 시간을 만들고, 반복 단어, 추임새 후보, 단어 사이 공백을 계산합니다.

문장별 타임라인 예시 (`speech_timeline.json`):

```json
{
    "duration": 4.1,
    "segments": [
        { "start": 0.2, "end": 1.1, "text": "안녕하세요." },
        { "start": 1.5, "end": 4.1, "text": "오늘 발표를 시작하겠습니다." }
    ]
}
```

정량 지표는 `speech_metrics.json`에 저장합니다. 현재 평가에는 문장별 타임라인과 정량 지표를 전달하며, 원본 및 단어별 JSON 파일 저장은 선택 사항입니다. 시간은 녹음 파일 시작 기준의 초 단위입니다. 행동 추적 데이터와 결합할 때에는 공통 세션 시작 시간 및 녹음 오프셋을 확인해야 합니다.

## 6. 테스트 방법

1. Start 버튼으로 발표 녹음을 시작합니다.
2. 20~30초 정도 발표한 후 Stop 버튼을 누릅니다.
3. Console에 `[STT] 원본 타임스탬프 JSON 수신 완료`가 출력되는지 확인합니다.
4. 세션 폴더에서 `speech_timeline.json`, `speech_metrics.json`, `evaluation.json`이 생성되는지 확인합니다.
5. 발언 시간, 추임새 및 반복 표현이 정상적으로 기록되는지 확인합니다.

## 7. GitHub 공유 시 주의사항

- `Library/PackageCache`는 Git에 포함하지 않습니다. SDK 전체를 올리지 않고 이 문서에 변경 사항을 기록합니다.
- 팀원이 프로젝트를 처음 열어 패키지를 설치한 직후 위 수정 작업을 적용해야 합니다. 수정하지 않으면 `TranscriptManager`에서 추가 프로퍼티 및 메서드를 찾지 못해 컴파일 오류가 발생할 수 있습니다.
- SDK 업데이트, 재설치 또는 캐시 삭제 시 수정 사항이 사라질 수 있으므로 다시 적용해야 합니다. 이 방식은 초기 개발용이며, 추후 자동 패치 또는 라이선스에 맞는 커스텀 Provider 방식으로 개선할 수 있습니다.
- ElevenLabs 및 Azure API 키는 README, 소스 코드, Provider 에셋, Git 커밋에 포함하지 않습니다. 이미 노출된 키는 폐기 후 재발급합니다.

## 참고

- [ElevenLabs Speech-to-Text API](https://elevenlabs.io/docs/api-reference/speech-to-text/convert)
