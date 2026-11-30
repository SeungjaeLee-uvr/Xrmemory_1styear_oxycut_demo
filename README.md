# Mockup BLE Link

기존 OxyCut 데모와 분리한 Unity 프로젝트. 3D 목업을 표시하고 실물 목업의 BLE 원시 입력을 수신하는 범위까지만 구현한다.

**버튼 매칭·공정 동작·버튼 하이라이트는 미구현이다. 테스트, Play Mode 실행, 빌드, 보드 업로드 및 실제 BLE 연결 검증은 이번 작업에서 생략했다.**

## 구성

`물리 버튼 보드 → 기존 Wi-Fi TCP → TFT 수신 보드 → BLE → PC 브리지 → 로컬 UDP 19760 → Unity 원시 입력 표시`

- Unity: 6000.3.12f1. Python: 3.10 이상. Bleak: 기존 프로젝트와 같은 3.0.2.
- 씬: `Assets/MockupBleLink/Scenes/MockupBleLink.unity`.
- 화면: BLE 연결 상태, 장치, 마지막 KEY 번호/표기/순번, 최근 원시 입력, 수신·누락 개수.
- 로그: `Application.persistentDataPath/RawBleLogs/*.jsonl`. 수신 UTC 시각과 원본 패킷을 기록.
- 마우스 우클릭 회전, 가운데 드래그 이동, 휠 확대/축소는 시점 조작만 수행.
- 기존 모델은 표시용이다. 매칭 파일, 공정 컨트롤러, Quest 전달, 기존 데모 자동 부착 코드는 포함하지 않는다.
- 독립된 productGUID·제품명·앱 식별자와 UDP 포트를 사용한다. 기존 프로젝트의 UDP 19750, 설정·로그 경로를 재사용하지 않는다.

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

## 다음 결정

[버튼 매칭 검토 목록](Docs/BUTTON_MATCHING_PLAN.md)에 방법·결정 사항·45개 키 후보를 기록했다. 해당 문서는 실행 코드가 읽지 않으며 매칭 반영은 명시적인 후속 요청까지 보류한다.

원본과 분리 범위는 [출처 기록](Docs/PROVENANCE.md)을 참고한다.

구현 참고 문서: [Bleak client](https://bleak.readthedocs.io/en/stable/api/client.html), [Bleak scanner](https://bleak.readthedocs.io/en/stable/api/scanner.html). 실제 장치·런타임 동작은 검증 전이다.
