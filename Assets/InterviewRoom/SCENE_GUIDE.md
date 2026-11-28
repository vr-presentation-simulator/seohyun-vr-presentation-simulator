# 면접실 씬 구성 (Hierarchy 구조와 배치 수치)

`Assets/InterviewRoom/Scenes/InterviewRoom.unity`는 이 문서의 수치대로 열린 에디터에서 배치했다 (씬 생성용 메뉴 스크립트는 없다).
수정하거나 다시 만들 때 기준으로 쓴다.

좌표 기준: 지원자는 +Z 방향(면접관 쪽)을 본다. 단위는 m. 방 중심 바닥이 (0, 0, 0).
에셋 크기는 Editor에서 실제로 잰 값이다.

## 전체 흐름 (회사 씬이 시작 씬, 직접 걸어 다님)

```
Company.unity  채용센터 안내 데스크 앞에서 시작 → [접수하기]
  → 걸어서 면접 대기실 키오스크로 가서 면접 유형 선택 (선택한 면접실 앞 의자 바닥에 파란 원 표시)
  → 복도의 그 의자를 가리켜 앉기 (페이드, 의자 눈높이 1.2 m, 이동 잠금)
  → 4초 뒤 호출: 그 면접실 문 잠금 해제, 이동 다시 허용, "들어오세요"
  → 문 손잡이를 잡아 열면 (35도 이상) 페이드 후 면접실 씬에서 착석한 상태로 시작
```

조작:

| | Quest (Meta XR SDK) | PC 데스크톱 모드 (헤드셋 없을 때 자동) |
| --- | --- | --- |
| 이동 | 왼쪽 스틱 이동 + 오른쪽 스틱 스냅 회전, 스틱 앞으로 밀어 텔레포트 | WASD |
| 둘러보기 | 머리 | 마우스 오른쪽 버튼을 누른 채 끌기 |
| 버튼, 의자 | 오른손 컨트롤러 레이 + 트리거 (`ControllerRayClicker`) | 화면 가운데를 맞추고 E 또는 왼쪽 클릭 |
| 문 | 그립으로 문(손잡이)을 잡고 당기기 (`Grabbable` + `OneGrabRotateTransformer`) | 문을 보고 E |

구성 요소:

| 이름 | 역할 |
| --- | --- |
| `PlayerRig` 프리팹 | XR: `OVRCameraRig`(Floor 기준) + `OVRComprehensiveInteractionRig`(로코모터 포함) + 오른손 `RayClicker`. Desktop: `CharacterController` + 카메라 + `DesktopPlayer`. 헤드셋이 연결되면 XR, 아니면 Desktop을 켠다. 앉기는 `FirstPersonLocomotor`에 이동 이벤트를 보내 처리 |
| `HingedDoor` | 경첩 회전 각도로 열림을 판단(잡아서 열든 E로 열든 같음), 잠금 시 잡기 컴포넌트를 끈다 |
| `ClickTarget` | 레이 또는 E로 누르는 대상. UI 버튼에 붙이면 그 버튼을 누른다 |
| `SeatOnStart` | 면접실 씬 시작 시 플레이어를 지원자 의자에 앉힌다 |
| 텔레포트 | 바닥(`Environment/Building/Floor`)은 `TeleportInteractable`, 벽은 텔레포트를 막는 면 |
| 충돌체 | 가구 프리팹 30개에 자동 BoxCollider, 유리문 3개와 면접실 문은 문짝 충돌체 |

XR 설정: OpenXR(Android, Standalone) + Meta XR Feature, Meta Quest Support, Touch(Quest 2), Touch Plus(Quest 3), Touch Pro 컨트롤러 프로필, 손 추적. Android: IL2CPP, ARM64, 최소 API 32.

공간 (x 동쪽, z 북쪽, 천장 3 m):

| 공간 | 범위 | 내용 |
| --- | --- | --- |
| ElevatorHall (정문 밖) | x -13 ~ -9.6, z -1.5 ~ 2 | 엘리베이터 2대(금속 문, 층 표시 ▲ 3F, 호출 버튼), 벤치, 화분 |
| RecruitingCenter | x -9.5 ~ -3.6, z -3 ~ 2 | 유리 정문(바깥에 "채용센터" 명판), 안내 데스크 + 안내원(Claudia) + PC + 방문자 키오스크, 입체 로고 "RECRUITING CENTER 채용센터", 카페 코너, 화장실(단색 문 + 남녀 아이콘 명판), 소파 라운지, `ReceptionStand`(시작 자리, 눈높이 1.6 m) |
| WaitingRoom (면접 대기실) | x -3.5 ~ 3.5, z -3 ~ 2 | 키오스크 + `KioskStand`, 안내 TV, 대기 의자 2줄(Eric 포함), 소파 + 1인 소파 + 낮은 테이블, 자기소개서 작성 책상(PC, 의자 2), 셀프 음료 코너, 게시판, 화분, 옷걸이 |
| InterviewCorridor (면접실 복도) | x 3.6 ~ 12, z -1.2 ~ 2 (폭 3.2 m) | 면접실 문 3개(`Door_InterviewRoom`, x = 5.4, 7.9, 10.4) + 문 오른쪽 명판 + 문 왼쪽 의자, 맞은편 대기 의자(`CandidateChair`, 플레이어 자리), `WaitingPanelAnchor`, 짙은 걸레받이 |

명판과 문:

| 프리팹 | 내용 |
| --- | --- |
| `SignPlate` | 흰 앞판 + 빨간 받침판, 상단 띠, 구분선 + 굵은 검정 한글 + 회색 영문. Inspector에서 한글, 영문, 가로, 세로를 바꾸면 바로 다시 배치된다. 문 오른쪽 옆(바라보는 사람 기준), 눈높이 1.55 m에 0.45 × 0.16 m로 단다 |
| `SignPlate_Restroom` | `SignPlate` 변형. 글자 없이 남녀 픽토그램 (문 옆 눈높이) |
| `Door_Wood` | 나무 양문(문짝 메시 + `Wood01_Door`) + 검은 문틀 + 양면 레버 손잡이 + 이음새 뒤판. 루트 +Z가 손잡이 쪽 |
| `Door_Painted` | `Door_Wood` 변형, 밝은 단색 문짝 (화장실) |
| `Door_InterviewRoom` | 면접실 문. 짙은 나무 외짝(0.95 × 2.2 m, `Door_DarkWood`) + 벽에서 10 cm 튀어나온 밝은 문틀(`Door_Casing`) + 스테인리스 레버(`Handle_Steel`, 바라보는 쪽 오른쪽). 복도와 면접실 씬 3개 안쪽 문에 사용 |

- 로고는 같은 글자 12겹(앞면 검정, 옆면 10겹 2.5 mm 간격, 벽 그림자 1겹)으로 벽에서 3 cm 튀어나온 입체 글자처럼 보이게 했다.
- 모든 TMP 글자는 Pretendard Bold(`Pretendard-Bold SDF`, TMP 기본 폰트). ▲ ▼ 같은 기호는 대체 폰트 `NotoSansKR SDF`로 그린다.
- 원본 `Sofa` 프리팹은 Frames 머티리얼이 비어 있어서 `Sofa_Frames`를 직접 연결했다. Unity 로고가 찍힌 `MessageStand` 소품은 쓰지 않는다.

## 씬 3개와 공용 프리팹

| 씬 | 구성 | 방 크기 | 책상 |
| --- | --- | --- | --- |
| `InterviewRoom.unity` | 면접관 1 : 지원자 1 | 4 × 5 m | Table_01A |
| `InterviewRoom_2v1.unity` | 면접관 2 (x = -0.5, 0.5) : 지원자 1 | 4.6 × 5 m | Table_01A |
| `InterviewRoom_Group.unity` | 면접관 3 (x = -1.3, 0, 1.3) : 지원자 3 (가운데가 플레이어) | 7 × 6.5 m | Table_02B (4.0 m) |

세 씬은 같은 Hierarchy 구조(Environment, Lighting, InterviewerArea, CandidateArea, UI, Systems)와 `Assets/InterviewRoom/Prefabs`의 프리팹을 쓴다.
프리팹의 정면(+Z)은 사람이 바라보는 방향이다. 면접관 좌석은 씬에서 Y 180으로 돌려 지원자 쪽을 보게 둔다.

| 프리팹 | 내용 |
| --- | --- |
| `InterviewerSeat_OfficeMan1`, `InterviewerSeat_Businessman`, `InterviewerSeat_Claudia` | 의자 Chair_01B + 앉은 자세 면접관 + 머리 아래 `Face`(GazeTarget). 1:1은 OfficeMan1, 2:1은 OfficeMan1과 Businessman, 다대다는 OfficeMan1, Businessman, Claudia |
| `CandidateChair` | 플레이어 의자 Chair_03 + `CandidateSeat` (카메라는 프리팹 밖 `PC_Camera`) |
| `CandidateNPC_Eric`, `CandidateNPC_Businessman` | 다대다용 다른 지원자 (의자 + 앉은 자세 모델 + Face). 지금 다대다 방은 Candidate_1 = Businessman(임시), Candidate_3 = Eric |
| `InterviewScreen` | TV + World Space Canvas + `InterviewUI` |
| `InterviewSystems` | 세션 컨트롤러, PC 키 입력, 모의 STT, 시선 기록, 모의 평가 |

시선 대상 ID는 씬마다 `Interviewer_1`, `Interviewer_2` …, 다른 지원자는 `Candidate_1` … 로 붙였다. 플레이어의 시작 시선은 면접관 얼굴들의 가운데(`InterviewersCenter`)를 향한다.

## 실제 씬과 달라진 점

- 천장 머티리얼은 Ceiling_B가 너무 어두워 `Paint`(흰색)로 바꿨다.
- PC 모니터는 Rotation 0 (화면이 면접관 쪽), Position 0.65, 0.72, 1.35.
- 면접관은 Humanoid 근육 값으로 앉은 자세를 만들었다 (애니메이션 파일 없음). 자세가 풀리지 않도록 `Interviewer_Model`의 Animator를 꺼 두었다. Mixamo 애니메이션을 넣을 때 다시 켠다.
- `InterviewerFace`는 처음부터 Head 뼈 아래에 있다 (얼굴 앞 0.1m, 위 0.09m).
- 결과를 보여 줄 때 질문 패널을 숨기도록 `InterviewUI`의 Question Panel에 `QuestionPanel`을 연결했다.
- 실내 주변광은 Flat (0.42 회색), Directional Light는 Intensity 0.4.

## 0. 씬 만들기

1. `Assets/InterviewRoom/Scenes` 폴더를 만들고 `InterviewRoom.unity` 씬을 만든다 (File > New Scene > Basic (URP)).
2. 기본 `Main Camera`는 지우지 말고 3단계에서 `CandidateArea` 아래로 옮긴다. `Directional Light`는 `Lighting` 아래로 옮긴다.

## 1. 빈 부모 그룹

Create Empty로 만들고 모두 Position (0,0,0), Rotation 0, Scale 1을 유지한다.

```
Environment   Lighting   InterviewerArea   CandidateArea   UI   Systems
```

## 2. Environment (방과 가구)

| 오브젝트 | 부모 | 만드는 법 | Position | Rotation | Scale | 머티리얼 |
| --- | --- | --- | --- | --- | --- | --- |
| Room | Environment | Create Empty | 0,0,0 | 0 | 1 | |
| Floor | Room | 3D Object > Plane | 0,0,0 | 0 | 0.4, 1, 0.5 | Floor_B |
| Ceiling | Room | Plane | 0,2.7,0 | X 180 | 0.4, 1, 0.5 | Ceiling_B |
| Walls | Room | Create Empty | 0,0,0 | 0 | 1 | |
| Wall_Front | Walls | Cube | 0,1.35,2.55 | 0 | 4.2, 2.7, 0.1 | Wall_A |
| Wall_Back | Walls | Cube | 0,1.35,-2.55 | 0 | 4.2, 2.7, 0.1 | Wall_A |
| Wall_Left | Walls | Cube | -2.05,1.35,0 | 0 | 0.1, 2.7, 5 | Wall_C |
| Wall_Right | Walls | Cube | 2.05,1.35,0 | 0 | 0.1, 2.7, 5 | Wall_C |
| Desk | Environment | 프리팹 `Table_01A` (1.90 × 0.72 × 0.80) | 0,0,1.2 | 0 | 1 | |
| Props | Environment | Create Empty | 0,0,0 | 0 | 1 | |
| PC | Props | 프리팹 `PC` | 0.6,0.72,1.3 | Y 180 | 1 | |
| Plant | Props | 프리팹 `MossBolls` | -0.7,0.72,1.0 | 0 | 1 | |
| WhiteBoard | Props | 프리팹 `WhiteBoard` | -1.6,0,2.1 | Y 200 | 1 | |
| Door | Environment | Create Empty | -2.0,0,-1.5 | 0 | 1 | |
| Door_Model | Door | 프리팹 `Door_03A` | 5.12,0,-13.11 | 0 | 1 | |

- `Environment` 전체를 선택하고 Inspector 오른쪽 위 **Static**을 켠다 (라이트 베이크 대상).
- 벽 텍스처가 늘어나 보이면 머티리얼의 Tiling을 조절한다. 같은 머티리얼을 쓰는 오브젝트에 모두 적용된다는 점에 주의한다.
- **문 프리팹은 피벗이 메시에서 멀리 떨어져 있다** (메시 중심이 피벗 기준 -5.12, 1.35, 13.11). 그래서 빈 부모 `Door`를 두고 자식 `Door_Model`의 위치로 보정한다. 문을 옮길 때는 `Door`만 움직인다.
- 프리팹 방향은 모델마다 다르다. 배치 후 앞뒤가 반대면 Rotation Y를 180 바꾼다.

## 3. CandidateArea (지원자)

| 오브젝트 | 부모 | 만드는 법 | Position (local) | Rotation |
| --- | --- | --- | --- | --- |
| CandidateArea | 루트 | (1단계에서 만듦) | **0,0,-0.3** | 0 |
| Chair_Candidate | CandidateArea | 프리팹 `Chair_03` (0.58 × 0.74) 또는 `Chair_05` | 0,0,0 | 앉는 면이 +Z를 보게 |
| CandidateSeat | CandidateArea | Create Empty + `CandidateSeat` | 0,0,0.05 | 0 |
| PC_Camera | CandidateArea | 기존 Main Camera를 끌어와 이름 변경 | 0,1.2,0.05 | 0 |

- `CandidateSeat`: Seated Eye Height 1.2, Look Target = `InterviewerFace`(4단계), Pc Preview Camera = `PC_Camera`.
- Scene 뷰에서 `CandidateSeat`의 파란 선이 면접관 쪽(+Z)을 향하는지 확인한다.
- 지원자 눈과 면접관 얼굴 사이 거리는 약 2.2m다.

## 4. InterviewerArea (면접관)

| 오브젝트 | 부모 | 만드는 법 | Position (local) | Rotation |
| --- | --- | --- | --- | --- |
| InterviewerArea | 루트 | (1단계에서 만듦) | **0,0,1.95** | 0 |
| Chair_Interviewer | InterviewerArea | 프리팹 `Chair_01B` (등받이 높음, 1.01m) | 0,0,0 | 앉는 면이 -Z(지원자)를 보게 |
| Interviewer | InterviewerArea | Create Empty | 0,0,0 | Y 180 |
| (모델) | Interviewer | `Assets/Character/man.fbx` 또는 `Businessman fbx.fbx` | 0,0,0 | 0 |
| InterviewerFace | 모델의 Head 뼈 | Create Empty + `GazeTarget` | 얼굴 앞 0.1m | 0 |

**캐릭터 임포트 설정 (배치 전에 먼저):**
1. FBX 선택 → Model 탭 → **Scale Factor 0.09** → Apply. 원본 키가 약 19.9 단위라서 0.09를 곱하면 약 1.79m가 된다.
2. Rig 탭 → Animation Type **Humanoid** → Apply. 뼈 매핑이 초록색인지 Configure에서 확인한다.
3. 앉은 자세는 애니메이션이 필요하다. Mixamo에서 *Sitting Idle* (FBX for Unity, Without Skin)을 받아 `Assets/InterviewRoom/Animations`에 넣고 Humanoid로 설정한 뒤, Animator Controller의 기본 상태로 둔다.
4. 애니메이션을 넣기 전까지는 T 자세로 보이는 게 정상이다. 그때는 `InterviewerFace`를 Head 뼈 대신 `Interviewer` 아래 (0, 1.25, 0.1)에 임시로 두면 된다.

- 폴리곤 수: man 약 3.5만, Businessman 약 4.2만 삼각형. 한 명만 쓰면 Quest에서도 감당할 수 있다.

## 5. Lighting

| 오브젝트 | 만드는 법 | Position | 설정 |
| --- | --- | --- | --- |
| Directional Light | 기존 | 0,3,0 | Rotation X 50, Intensity 0.3 (창문 없는 실내 보조광) |
| Ceiling_Light_1 | 프리팹 `SystemCeilingLight_01` | 0,2.69,0.9 | 외형만 있음 (빛 없음) |
| Ceiling_Light_2 | 프리팹 `SystemCeilingLight_01` | 0,2.69,-0.9 | 외형만 있음 |
| Point_1 | Light > Point Light | 0,2.5,0.9 | Intensity 1.5, Range 5 |
| Point_2 | Light > Point Light | 0,2.5,-0.9 | Intensity 1.5, Range 5 |

조명 기구 프리팹에는 Light 컴포넌트가 없으므로 Point Light를 따로 둔다. 나중에 Quest 성능을 위해 Mixed 또는 Baked로 바꿔 베이크할 수 있다.

## 6. UI (질문 화면)

| 오브젝트 | 부모 | 만드는 법 | 설정 |
| --- | --- | --- | --- |
| QuestionScreen | Environment/Props | 프리팹 `TV_01` (1.91 × 1.10) | Position 0,1.95,2.47, 화면이 -Z를 보게 |
| InterviewCanvas | UI | UI > Canvas | Render Mode **World Space**, Event Camera = PC_Camera, Width 1600, Height 900, Position 0,1.95,2.41, Scale 0.001 (TV 화면보다 2cm 앞, 겹쳐 깜박이지 않게) |
| QuestionPanel | InterviewCanvas | UI > Panel | 위쪽 60% |
| QuestionText | QuestionPanel | UI > Text - TextMeshPro | Font Size 72, 가운데 정렬 |
| StatusPanel | InterviewCanvas | Panel | 아래쪽 띠 |
| StatusText, TimerText | StatusPanel | Text - TMP | Font Size 40 |
| ResultPanel | InterviewCanvas | Panel | 전체, 처음엔 꺼 둠 |
| ResultText | ResultPanel | Text - TMP | Font Size 44 |
| DebugButtons | InterviewCanvas | Create Empty + Horizontal Layout Group | 맨 아래 |
| Btn_Show, Btn_Start, Btn_End, Btn_Reset | DebugButtons | UI > Button - TMP | |

- `InterviewCanvas`에 `InterviewUI`를 붙이고 텍스트, 패널, 버튼을 연결한다.
- Canvas를 만들면 `EventSystem`이 루트에 생긴다. Input System 경고가 뜨면 **Replace with InputSystemUIInputModule**을 누른다.
- **한글 폰트:** 프로젝트 폰트(Roboto)에는 한글이 없다. Noto Sans KR(OFL)을 `Assets/InterviewRoom/Fonts`에 넣고, Window > TextMeshPro > Font Asset Creator로 Dynamic 폰트 에셋을 만들어 모든 TMP 텍스트에 지정한다.

## 7. Systems (로직)

| 오브젝트 | 부모 | 컴포넌트 |
| --- | --- | --- |
| InterviewSession | Systems | `InterviewSessionController`, `PcDebugInput` |
| Recorders | Systems | (빈 부모) |
| MockSpeech | Recorders | `MockSpeechRecorder` |
| Gaze | Recorders | `GazeTracker` (Head = PC_Camera) |
| Evaluator | Systems | `MockInterviewEvaluator` |

연결: Controller의 Recorders 목록에 `MockSpeech`, `Gaze`, Evaluator에 `Evaluator`. `PcDebugInput`과 `InterviewUI`의 Controller에 `InterviewSession`.

## 8. 확인 (PC 작업 완료 기준)

Play → 지원자 시점에서 책상 너머로 면접관과 TV 화면이 보이는지 확인 → **Q**(질문) → **Space**(답변 시작) → **Space**(종료) → 약 3초 뒤 결과 패널에 모의 평가가 표시되면 완료.
