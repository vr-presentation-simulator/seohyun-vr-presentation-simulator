## 처음 받았을 때 설정 (ChatGPT 로그인 · API 키)

저장소에는 API 키가 들어 있지 않습니다. 받은 뒤 아래 두 가지를 각자 한 번씩 해 주세요.

### 1. ChatGPT 로그인 (평가 · 실시간 면접 질문 · 제스처 분석)

GPT 호출은 OpenAI API 키 대신 **Sign in with ChatGPT**(개인 ChatGPT 계정 로그인)를 씁니다. 키를 넣을 필요가 없습니다.

1. Unity에서 `Assets/InterviewRoom/Prefabs/InterviewSystems.prefab`을 열고 `Llm` 오브젝트를 선택합니다.
2. Inspector의 **Chat Gpt Client** 컴포넌트 이름을 우클릭한 뒤 **ChatGPT 로그인**을 누릅니다.
3. 브라우저가 열리면 본인 ChatGPT 계정으로 로그인하고 허용합니다. 창에 완료 문구가 뜨면 닫아도 됩니다.
4. 같은 메뉴의 **테스트 호출**로 응답이 오는지 확인할 수 있습니다. 결과는 Console에 찍힙니다.

- 로그인하지 않은 채로 Play를 해도, 처음 GPT를 부르는 순간 브라우저가 자동으로 열립니다.
- 로그인 정보는 `%APPDATA%\PresentationSimulator\chatgpt-auth.json`(프로젝트 폴더 밖)에 저장되므로 git에 올라가지 않습니다. 사람마다 각자 로그인합니다.
- 다른 계정으로 바꾸려면 같은 메뉴에서 **ChatGPT 로그아웃**을 누른 뒤 다시 로그인합니다.
- 사용하는 모델은 같은 컴포넌트의 `Model` 칸에서 정합니다. 쓸 수 있는 모델 이름은 우클릭 → **모델 목록 출력**으로 확인합니다.
- 사용량은 본인 ChatGPT 플랜 한도에서 차감됩니다. 우클릭 → **사용량 관리 열기**로 확인할 수 있습니다.

### 2. ElevenLabs API 키 (음성 인식 · 면접관 목소리)

음성 인식(STT)과 면접관 목소리(TTS)는 ElevenLabs를 쓰므로 키가 필요합니다. [ElevenLabs](https://elevenlabs.io) → Developers → API Keys에서 키를 만듭니다. 무료 플랜도 됩니다(목소리는 기본 제공 목소리만 사용).

Project 창에서 아래 에셋을 하나씩 선택하고, Inspector의 **Api Key** 칸에 키를 붙여 넣은 뒤 저장(Ctrl+S)합니다.

| 에셋 | 쓰는 곳 |
| --- | --- |
| `Assets/MetaXR/SpeechToText_ElevenLabsTimestamp.asset` | 면접·발표 음성 인식(단어별 시간), 면접관 목소리 |
| `Assets/MetaXR/SpeechToText_ElevenLabs_ProviderProfile.asset` | Meta 기본 음성 인식 블록 |

`Assets/MetaXR/LargeLanguageModels_OpenAI_ProviderProfile.asset`는 Meta 기본 LLM 블록을 쓸 때만 필요합니다. 쓴다면 OpenAI API 키를 같은 방법으로 넣습니다. 평가와 면접 질문은 위의 ChatGPT 로그인으로 동작하므로 비워 둬도 됩니다.

**키를 넣은 에셋이 커밋되지 않게** 아래 명령을 한 번 실행해 두세요. 이후 이 파일들을 고쳐도 git이 변경으로 잡지 않습니다.

```powershell
git update-index --skip-worktree Assets/MetaXR/SpeechToText_ElevenLabsTimestamp.asset Assets/MetaXR/SpeechToText_ElevenLabs_ProviderProfile.asset Assets/MetaXR/LargeLanguageModels_OpenAI_ProviderProfile.asset
```

에셋 설정(모델·언어 등)을 바꿔서 커밋해야 할 때는 `--no-skip-worktree`로 풀고, 키를 지운 상태로 커밋한 다음 다시 걸어 주세요.

## ElevenLabs STT 설정

단어별 타임스탬프를 사용하기 위해 Meta XR SDK의
ElevenLabsProvider.cs 수정이 필요합니다.

자세한 설정 및 수정 코드는 아래 문서를 참고하세요.

[ElevenLabs STT 설정 가이드](./README_ElevenLabs.md)