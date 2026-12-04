# Mockup BLE Link

사용자가 제공한 `XRMemory_OxyCut.zip`의 원본 앱에 실물 목업 BLE 입력 10개를 연결한 Unity 프로젝트. 원본의 불꽃·불티·토치/갠트리 이동·대본 가이드·History를 사용한다.

**2026-12-03 후속 변경: ZIP 원본 앱을 기반으로 교체했다. 사용자의 테스트 생략 지시에 따라 이번 통합의 시나리오 실행·실물 테스트는 하지 않았다. 앞선 간이 앱 검사 결과와 구분한다.**

## 구성

`물리 버튼 보드 → 기존 Wi-Fi TCP → TFT 수신 보드 → BLE → PC 브리지 → 로컬 UDP 19760 → 원시 패킷 검증 → 원본 OxyCutController.Press → 공정·3D 연출·History`

- Unity: 6000.3.12f1. Python: 3.10 이상. Bleak: 기존 프로젝트와 같은 3.0.2.
- 기본 씬: `Assets/XRMemory/Scenes/XRMemory_Procedure.unity`. 기존 MockupBleLink 씬 경로도 동일한 원본 앱 구성을 연다.
- 화면: 원본 SCREEN_1·대본·History와 BLE 연결 상태, 마지막 실물 입력, 다음 실물 버튼, 수신·누락 개수.
- 로그: `Application.persistentDataPath/RawBleLogs/*.jsonl`. 수신 UTC 시각과 원본 패킷을 기록.
- 마우스 우클릭 회전, 가운데 드래그 이동, 휠 확대/축소는 시점 조작만 수행.
- BLE 키는 원본 화면/3D 버튼과 같은 조작 함수를 호출하며 원본 버튼 애니메이션·연출·History를 함께 적용한다. 미배정 실물 키 35개는 원시 기록만 남긴다. 녹화용 R/E와 충돌하던 새 세션·비상 차단의 키는 아래 녹화 안내대로 변경했다.
- 독립된 앱 식별자와 BLE UDP 19760은 유지한다. ZIP 원본의 논리 버튼 UDP 9750과 History UDP 9751도 유지한다. 원본 History는 `Logs/xrmemory-history-*.jsonl`에 `via: BLE`를 기록한다.

## 3개 뷰 동시 MP4 녹화 (2026-12-04 버퍼 개선)

Unity Editor의 Play 화면 **상단 중앙**에 **녹화 시작 [R] / 녹화 종료 [E]** 버튼이 표시된다. **R은 시작, E는 종료**이며 녹화 창을 따로 열 필요가 없다. 스튜디오 모드에서도 사용할 수 있고, **H로 UI를 숨기면 녹화 버튼도 함께 숨겨진다. 숨긴 상태에서도 R/E는 동작한다.** Game 화면을 클릭해 포커스를 둔 상태에서 키를 누른다. Why 등 텍스트 입력 중에는 녹화 단축키가 작동하지 않는다.

기존 **R 새 세션은 Shift+R**, **E 비상 전체 차단은 F8**로 옮겼다. 녹화 시작·종료만으로 공정 초기화나 비상 차단을 실행하지 않는다. 비상 차단의 화면·3D 버튼은 유지한다. `Mockup BLE → 3개 뷰 녹화` 창과 **F9** 시작·종료도 계속 사용할 수 있다. 별도 실행 파일의 런타임 녹화는 지원하지 않는다. 첫 로딩 시 Unity Package Manager가 Recorder 5.1.8과 의존성을 설치하므로 인터넷이 필요하다.

- `Recordings/날짜_시각_고유값/`에 `panel.mp4`, `game.mp4`, `isometric.mp4`를 저장한다. 창의 **저장 폴더 열기**로 접근한다. 영상은 Git에서 제외된다.
- `panel.mp4`는 CNC 조작반의 화면과 버튼 영역만 정면에서 크게 담는다(1920×1080). 받침대와 기계 전체 대신 조작반 경계에 4% 여백으로 맞추고, 갠트리가 움직여도 조작반을 따라간다. 화면 글자는 각 녹화 카메라를 향한 면을 촬영하는 동안 켠 뒤 기존 Game 표시로 복원한다.
- `isometric.mp4`는 기계 전체를 담는 고정 등각 직교 뷰(1920×1080)다. 세 축의 투영 길이가 같도록 수평 대각선·고도 약 35.264°에서 보고, 기계 전체 경계에 12% 여백을 둔다.
- `game.mp4`는 사용 중인 Game 뷰의 카메라 이동·표시 중인 대본·상태·History·녹화 버튼 등 전체 화면을 담는다. H로 UI를 숨기면 녹화 버튼도 영상에서 숨겨진다. Game 화면은 시작 시 비율을 유지하며 최대 1920×1080 안에 맞추고, MP4에 맞게 크기를 짝수로 고정한다. 녹화 후 Free Aspect 등 원래 해상도 설정은 Game 탭에서 다시 선택한다.
- **녹화 중에는 MP4 인코딩과 영상 파일 쓰기를 하지 않는다.** 백그라운드에서 이전 원본 프레임과 바이트 단위로 비교한다. 완전히 같으면 JPEG 압축과 프레임 추가를 생략하고, 일부가 변하면 256×256 타일 중 달라진 부분만 JPEG 품질 95로 보관한다. 첫 프레임 또는 변경 타일이 8개를 넘으면 전체 JPEG 한 장을 저장해 압축 호출 수를 제한한다. 오차 허용이나 해시만으로 같은 화면이라고 판단하지 않는다.
- 종료 후 첫 화면부터 변경 타일을 순서대로 덮어 써 복원한다. 동일 화면이 이어진 시간은 원래 타임스탬프에 맞춰 30fps로 채우며, 기존 해상도·JPEG 품질·오디오 경로는 유지한다. 압축 작업은 뷰당 대기 1개·동시 실행 2개로 제한하고 원본·비교·타일 작업 배열을 재사용한다. 상태창 표시 갱신은 초당 4회로 제한하며 오디오 수집·중단 조건 확인은 매 Editor tick에 계속한다.
- 비교용 원본 한 장과 타일 작업 공간이 뷰마다 추가된다(1080p 기준 약 8.2MiB). 이 고정 작업 공간도 버퍼 한도에 포함한다. 정지 화면과 일부만 변하는 화면의 누적 저장량을 줄이는 구조이며, 카메라 이동 등 전체 화면이 계속 변할 때는 이점이 작다. 실제 메모리 절감률·프레임률은 측정하지 않았다.
- **E 종료 후** 모든 캡처를 멈춘 다음 3개 MP4를 순서대로 인코딩·저장한다. 진행률 창이 사라질 때까지 기다린다. 저장 중에는 새 녹화를 시작할 수 없다. 완료된 파일만 최종 이름으로 변경하며 실패한 `.partial_*.mp4`는 보존한다.
- 사용자가 선택한 **1080p·30fps**를 유지한다. 각 뷰의 실제 수집 시각을 기준으로 같은 길이의 30fps 영상으로 저장한다. 수집이 밀린 구간은 직전 프레임을 반복하며 재생 속도를 빠르게 만들지 않는다. 렌더링·GPU 읽기·JPEG 압축 부하는 남으므로 실제 서로 다른 프레임 30개/초를 보장하지 않는다.
- 앱 소리는 기존 AudioListener에 붙인 `OnAudioFilterRead` 수집기로 한 번만 메모리에 모으고 저장할 때 3개 영상에 함께 넣는다. Recorder의 `CaptureAudio`를 끄므로 녹화 중에도 스피커 출력이 유지된다. 오디오 스레드는 출력 배열을 바꾸지 않고 2초 크기 링 버퍼에 복사하며, Editor에서 이를 비운다. 수집이 밀리거나 오디오 설정이 바뀌면 종료 후 저장한다. 마이크·외부 소리는 대상이 아니다. Mono/Stereo를 지원하며 기존 AudioListener를 유지한다.
- 버퍼 한도는 시스템 RAM의 1/4이며 최소 512MB, 최대 4GB다. RAM 크기를 읽을 수 없으면 1GB로 설정한다. 한도 도달 시 자동으로 수집을 끝내고 그때까지의 영상을 저장한다. 이 한도는 영상·오디오 버퍼 기준으로 Unity 전체 사용량과는 다르다.
- 녹화 중 Game 탭을 유지한다. 일시정지, Play 종료, 녹화 창 닫기, 스크립트 리로드, 정상적인 Editor 종료도 수집 종료 후 저장을 수행한다. 저장 실패 시 남은 메모리 버퍼를 유지하고 녹화 창의 **남은 영상 저장 재시도**를 사용한다. 저장 실패 후에는 재시도 성공 전 Unity 종료·스크립트 변경을 피한다. 강제 종료나 충돌 시 아직 파일로 저장하지 않은 메모리 내용은 복구되지 않는다.

사용자 요청에 따라 녹화·재생·3개 뷰 동기화·성능 테스트는 생략했다. 12월 3일 변경은 Unity 6000.3.12f1 스크립트 컴파일 로그를 확인했다. 12월 4일 중복 제거 변경은 정적 검토와 변경 파일의 `git diff --check`를 수행했고, Unity가 생성한 참조/옵션으로 Editor 어셈블리의 C# 컴파일을 별도 임시 폴더에서 실행해 성공했다. Unity 실행·녹화·차분 복원·화질·성능 테스트는 이번 요청에 따라 생략한다. 기존 MP4의 오디오 트랙·비무음 신호는 읽기 전용으로 확인했다. 변경 후 실제 청취·조작반 글자 가독성·세 뷰 영상 재생·성능은 테스트하지 않았다. 저장 알림은 인코더 종료와 파일 존재·크기 확인을 의미하며 영상 재생 검증을 의미하지 않는다. 녹화 중 무음 원인은 [AudioRenderer.Start의 출력 중지 동작](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/AudioRenderer.Start.html)이었으며, 이를 [AudioListener의 OnAudioFilterRead 수집](https://docs.unity3d.com/Packages/com.unity.webrtc@3.0/manual/audiostreaming.html)으로 교체했다. 구현은 [Unity Recorder API](https://docs.unity3d.com/Packages/com.unity.recorder@5.1/manual/RecorderMovie.html), 백그라운드 호출을 지원하는 [EncodeArrayToJPG](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/ImageConversion.EncodeArrayToJPG.html), 종료 후 사용하는 [MediaEncoder](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Media.MediaEncoder.AddFrame.html)를 사용한다.

## 열기와 이후 실행 방법

Unity Hub의 Add project from disk로 이 폴더를 선택하거나 `OpenProject.command`를 연다. 첫 진입에서 연결 씬을 열도록 구성했다. 씬이 열리지 않으면 `Mockup BLE → Open Connection Scene` 메뉴를 사용한다. 자동으로 Play를 누르거나 브리지를 실행하지 않는다.

사용자가 나중에 실제 연결을 사용할 때:

1. 기존 BLE 펌웨어가 설치된 TFT 수신 보드와 버튼 보드를 켠다.
2. Unity 연결 씬을 Play한다.
3. 아래 PC 브리지를 실행한다. 첫 실행은 가상 환경 생성과 의존성 설치로 인터넷이 필요하다.
4. OS의 Bluetooth 접근 요청을 허용한다. `connected`는 GATT 알림 구독 완료 상태다.
5. 종료할 때 브리지 터미널에서 Ctrl+C. 연결이 끊긴 동안의 키는 재생하지 않는다.

macOS, 프로젝트 루트에서:

```bash
bash Tools/Bluetooth/start_ble_unity.command
```

Windows PowerShell, 프로젝트 루트에서:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Bluetooth/start_ble_unity.ps1
```

장치가 여러 대면 macOS 실행 옵션에 `--address <장치주소/UUID>`, Windows에는 `-Address <장치주소>`를 넣는다. 생략하면 같은 서비스 UUID를 광고하는 첫 장치를 선택한다. 기존 프로젝트의 BLE 브리지와 동시에 실행하지 않는다. 같은 장치는 다른 클라이언트가 이미 연결 중이면 검색되지 않을 수 있다.

Unity 없이 원시 출력만 볼 때는 macOS `--monitor-only`, Windows `-MonitorOnly`를 사용한다. 포트 변경은 브리지의 `--unity-port`/`-UnityPort`와 Unity `BLE_Raw_Input`의 `listenPort`를 함께 변경한다.

## BLE와 로컬 프로토콜

| 항목 | 값 |
|---|---|
| BLE 이름 | XRMemory-R4 |
| 서비스 UUID | 6f4b3a10-2d21-4c15-a6d3-786d656d6f72 |
| Notify 특성 UUID | 6f4b3a11-2d21-4c15-a6d3-786d656d6f72 |
| BLE payload | 4 bytes: 버전 1, 키 1~45, 순번 low, 순번 high |
| Unity 수신 | 127.0.0.1:19760 / UDP |
| 앱 프로토콜 | mockup-ble-link/1 / UTF-8 JSON |
| 연결 상태 | 1초 간격 heartbeat, Unity에서 4초 초과 시 상태 미확인 표시 |

`key` 패킷은 키 번호, 기존 각인 라벨, BLE 순번, raw hex, 연결 session_id, 브리지 ID와 패킷 index를 전달한다. `status` 패킷은 검색·연결 중·구독 완료·연결 해제·오류·종료 상태를 전달한다. 연결 완료 상태만으로 입력 수신 성공을 단정하지 않는다.

동일/역순 BLE 순번은 제외하고 65535→0 순환을 처리한다. 새 BLE 연결에서 순번 기준을 초기화하며 마지막 특성값을 읽지 않는다. 누락은 표시만 하며 재전송하지 않는다. 로컬 UDP도 전달 보장은 없고, index로 수신 이후의 빈 간격을 센다. Unity가 실행되기 전 입력이나 첫 수신 이전의 누락은 복원·산출하지 못한다. 이 단계에는 보드로 보내는 제어 명령이 없다.

## 펌웨어

`Firmware/xrmemory_display_ble`는 기존 수신/TFT 보드 펌웨어의 복사본이다. 이번에 변경하거나 업로드하지 않았다. 동일 펌웨어가 이미 설치되어 있으면 새 프로젝트 때문에 다시 올릴 필요는 없다. 신규 보드 설치 시에만 별도 설치 절차를 진행한다.

- 기존 버튼 송신 보드의 코드·9×5 배선은 그대로 사용한다.
- Arduino UNO R4 Boards, ArduinoBLE 2.1.0, GFX Library for Arduino 1.6.9가 기존 프로젝트 기준이다.
- `wifi_secrets.h.example`를 `wifi_secrets.h`로 복사한 뒤 기존 두 보드의 AP 설정을 입력해야 한다. 실제 비밀번호는 복사하지 않았다.
- 보드 업로드는 현재 범위 밖이며 자동 실행 스크립트도 없다.

## 정상절차·종료 최소 매칭 (2026-12-03)

| 실물 KEY | 표기 | 논리 동작 | 3D 모델 노드 |
|---|---|---|---|
| 45 | F1 | BTN_SYSTEM_ACTIVATE | Key_F1 |
| 40 | F2 | BTN_LOAD_ALIGN | Key_F2 |
| 13 | IGNITING | BTN_IGNITION | Btn_Gas_ON |
| 8 | PRCTRL | BTN_PREHEAT_OXYGEN | Btn_Cut_Preheat |
| 14 | PREHEA | BTN_PIERCE_START | Btn_Cut_Pierce |
| 38 | CUTTING | BTN_AUTO_RUN | Btn_Cut_Start |
| 9 | CLOSE | BTN_CUTTING_OXYGEN_OFF | Btn_Cut_Stop |
| 25 | F3 | BTN_PREHEAT_GAS_OFF | Btn_Gas_OFF |
| 5 | ESC | BTN_STOP | Btn_Jog_Stop |
| 4 | 원형 0 | BTN_SYSTEM_DEACTIVATE | Btn_Power_OFF |

순서: F1 → F2 → IGNITING → PRCTRL → 예열 완료(원본 기본값 20초) → PREHEA → 천공 완료(5초) → CUTTING → 진행률 100%(40초) → CLOSE → F3 → ESC → 원형 0.
원본 공정의 사전 조건과 종료 E1~E4를 그대로 사용한다. 절단 완료 후에도 절단산소가 남으므로 CLOSE로 차단한 뒤 F3로 예열가스를 차단한다. 조건이 맞지 않으면 원본 거부 이유가 표시·기록된다. BLE 재연결만으로 공정이 초기화되지 않는다.

`NormalProcedure`는 물리 KEY를 원본 논리 버튼 ID로 변환하는 어댑터다. 별도 타이머나 공정 상태는 유지하지 않는다. 3D 노드는 ZIP의 `StreamingAssets/xrmemory_button_map.json`에서 가져온다. 점화·자동절단 노드는 이전 간이 앱과 달리 원본의 `Btn_Gas_ON`·`Btn_Cut_Start`를 사용한다.

ZIP의 공정 모델·토치/불티 셰이더·연출·대본 데이터·IMU/북마크를 가져왔다. 현장 영상 원본 파일은 ZIP에 없으며 영상 재생에는 해당 파일 경로 연결이 추가로 필요하다. 공정 값은 원본의 시연용 값이다.

원시 JSONL의 packet과 matching 형식은 유지하고, matching.result에는 원본 전이 ID 또는 거부 이유를 기록한다. 원본 History에는 Before → Interaction → Property change → After → State 기록이 함께 남는다.
이번 통합에서는 사용자 지시로 시나리오 실행·목업 테스트를 생략했다. 이전 간이 상태 모델의 검사 코드는 제거했다.

원본과 분리 범위는 [출처 기록](Docs/PROVENANCE.md)을 참고한다.

구현 참고 문서: [Bleak client](https://bleak.readthedocs.io/en/stable/api/client.html), [Bleak scanner](https://bleak.readthedocs.io/en/stable/api/scanner.html). 실제 연결과 실물 키 수신은 2026-12-03 관측했으며, 검사 범위와 결과는 Docs의 날짜별 기록을 따른다.
