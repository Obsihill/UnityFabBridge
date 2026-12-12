# UnityFabBridge

Unity Technologies 및 Epic Games의 후원이나 인증을 받지 않은 비공식 커뮤니티 확장 도구입니다.

**v0.4.0 Public Beta** · [English](README.md) · [변경 내역](CHANGELOG.md) · [Fab 연동 조건](Documentation~/FAB.md)

![Unity Dark 테마 설정 화면](Documentation~/Images/import-dark.png)

Fab의 Quixel Megascans 모델과 로컬 FBX를 Unity에서 찾아 미리 보고, 드래그 앤 드롭으로 URP 또는 HDRP Lit 프리팹을 생성하는 Editor 전용 UPM 패키지입니다.

## 설치

Package Manager에서 **Install package from git URL**을 선택하고 다음 주소를 붙여 넣으세요.

```text
https://github.com/Obsihill/UnityFabBridge.git#v0.4.0
```

1. Unity **2021.2 이상**의 URP 또는 HDRP 프로젝트를 엽니다. HDRP는 프로젝트의 색 공간을 **Linear**로 설정합니다.
2. **Window → Package Manager** 또는 **Window → Package Management → Package Manager**를 엽니다. 배포 파일로 설치할 때는 **Install package from tarball**에서 `.tgz`를 선택하세요. 소스 폴더에서 설치하려면 **Install package from disk**에서 `package.json`을 선택합니다.
3. **Window → UnityFabBridge**를 엽니다.

기존 FabBridge 사용자는 `Packages/manifest.json`에서 `com.unityfab.bridge`의 주소만 위 URL로 변경하세요. 기존 설정과 캐시는 유지됩니다.

## 에셋 브라우저

처음 열면 **Quixel Online**에서 시작합니다. 탭, 썸네일 크기, 미리보기 분할선 위치, 해상도와 LOD 설정은 프로젝트별로 기억합니다. 오른쪽 위에 현재 프로젝트의 렌더 파이프라인이 표시됩니다. **No SRP**가 표시되면 URP 또는 HDRP를 활성화해야 임포트할 수 있습니다.

| 조작 | 동작 |
| --- | --- |
| 아래쪽 슬라이더 | 썸네일 크기를 바꿉니다. 맨 왼쪽은 한 줄 목록입니다. |
| 클릭 / 방향키 | 에셋을 선택합니다. 미리보기는 넓은 창에서 오른쪽, 560pt 미만에서 아래쪽에 열립니다. 높이가 부족하면 미리보기를 닫아 목록으로 돌아갑니다. |
| 더블클릭 / Enter | 선택한 모델을 3D로 미리 봅니다. 온라인 무료 모델은 필요 시 FBX를 다운로드합니다. |
| 우클릭 | 미리보기, 임포트, Project 또는 파일 탐색기에서 위치 확인, Fab 페이지 열기 등 가능한 작업을 표시합니다. |
| Ctrl+F / Cmd+F | 현재 탭의 검색창으로 이동합니다. |
| Shift+클릭 / Shift+방향키 | Local Library에서 첫 선택부터 현재 항목까지 연속으로 선택합니다. |
| Ctrl 또는 Cmd+클릭 | Local Library에서 개별 항목을 선택하거나 해제합니다. |
| Ctrl+A / Cmd+A | 로컬 목록에 포커스가 있을 때 현재 검색 결과 전체를 선택합니다. |
| Esc | 연결 설정, 임포트 설정, 선택한 에셋 순으로 닫습니다. 텍스트 입력 중에는 입력창 동작이 우선합니다. |
| Delete | 로컬 목록에 포커스가 있을 때 선택한 에셋을 숨깁니다. |

카드 오른쪽 위의 상태 아이콘에 마우스를 올리면 다운로드 여부, 현재 설정으로 생성된 프리팹의 경로 또는 오류 원인을 확인할 수 있습니다. 하단 메시지를 누르면 전체 내용을 볼 수 있습니다. 창이 좁으면 **Local Library**와 **Settings**가 **Local**과 **…**로 표시됩니다.

## Quixel Online

1. **Quixel Online** 탭을 열면 Quixel Megascans의 FBX 모델 목록을 바로 불러옵니다. 상단 태그 또는 **More**에서 선택하면 Fab에서 해당 목록을 다시 조회합니다. 키워드 검색을 조합할 수도 있습니다.
2. 카드 이미지를 클릭하면 Fab 이미지를 크게 볼 수 있습니다. **Preview FBX**로 회전 가능한 3D 미리보기를 열고 **Show Image**로 원래 이미지로 돌아갑니다.
3. 카드의 썸네일이나 큰 Fab 이미지를 Project 폴더나 Scene으로 직접 끌어 놓습니다. 무료 모델은 필요한 경우 다운로드한 뒤 URP 또는 HDRP Lit 프리팹으로 설치합니다. 첫 다운로드에서 프로젝트별 Fab EULA 동의를 받습니다.

다운로드한 버전은 프로젝트의 `Library/UnityFabBridge/Quixel`에 캐시합니다. 다운로드 도중 **Cancel**을 누르면 미완료 파일을 정리합니다. **Retry**는 다운로드를 처음부터 다시 시작하며 원래 드롭한 폴더 또는 Scene과 위치를 유지합니다. 대상이 사라졌거나 파이프라인이 바뀌었다면 다시 드롭하세요. Unity의 로컬 임포트 단계에서는 취소할 수 없습니다. 완료 후 **Show in Project**로 프리팹을 찾을 수 있습니다. 유료 상품은 **Fab ↗**에서 확인합니다. [Fab Agent API 문서](https://www.fab.com/llms.txt)

## 임포트 설정

![Unity Light 테마 설정 화면](Documentation~/Images/import-light.png)

그리드 위의 **Import Settings** 또는 해상도·LOD 요약을 펼칩니다. 다운로드한 모델은 확인 가능한 원본 LOD를 미리보기 정보에 표시합니다. 선택한 단계가 없으면 설정이 자동으로 열립니다. 유효한 단계로 바꾼 뒤 **Retry**를 누르세요.

### Fab 다운로드 품질과 LOD

Quixel Online의 **Fab** 드롭다운으로 원본 패키지를 고릅니다. **Textures**는 Unity로 가져올 때의 최대 텍스처 크기입니다. 예를 들어 Raw 메시를 받으면서 텍스처는 1K로 제한할 수 있습니다.

| Fab 설정 | 동작 |
| --- | --- |
| **Fab LODs** | 서로 다른 품질의 FBX를 Unity LOD 단계로 사용합니다. **All Fab levels**는 제공되는 전체 품질, **LOD range**는 해당 범위, **LOD1 · High** 같은 단일 선택은 그 품질만 가져옵니다. |
| **Raw / High / Medium / Low** | 선택한 ZIP 한 개를 받습니다. 해당 품질을 제공하지 않으면 오류를 표시합니다. 이 모드의 LOD는 그 ZIP 안의 원본 FBX 단계입니다. Raw 한 개만 원하면 **Raw → Use source LODs**를 사용하세요. |
| **Auto** | 텍스처 상한에 맞춰 512·1K는 Low, 2K는 Medium, 4K는 High, 8K는 Raw를 요청합니다. 8K 이외에는 가까운 품질로 대체할 수 있습니다. LOD1~3 또는 해당 단계를 포함하는 범위를 요청했는데 FBX 자체에 여러 단계가 없으면 Fab 품질별 파일을 추가로 가져옵니다. |

**Fab LODs**에서 이 패키지가 사용하는 순서는 **LOD0 = Raw, LOD1 = High, LOD2 = Medium(Mid), LOD3 = Low**입니다. 예를 들어 LOD 1–2는 High와 Medium만 받아 하나의 LODGroup으로 만듭니다. Unity는 그룹에 포함된 첫 단계를 0번 슬롯부터 표시합니다. 각 단계는 자체 텍스처와 Lit 머티리얼을 사용합니다. 한 ZIP에 여러 원본 LOD가 있으면 해당 ZIP에서 가장 세밀한 단계를 사용합니다. 미리보기에는 선택한 범위 중 가장 상세한 모델이 표시됩니다.

전체 또는 범위에서 공급되지 않는 품질은 건너뛰고, 선택한 단계가 하나도 없으면 알려줍니다. 로컬 탭에서 단일 LOD의 Quixel 모델에 다른 단계를 요청할 때는 현재 목록에 있는 같은 상품의 품질을 조합합니다. 필요한 품질이 없다면 Quixel Online에서 받으세요.

### Unity 임포트

- **Textures**에서 512, 1K, 2K, 4K, 8K 중 최대 해상도를 선택합니다. 원본 텍스처가 더 작으면 그대로 사용합니다. Raw 파일의 텍스처도 상품에 따라 4K 이하일 수 있습니다.
- **LOD**에서 **Use source LODs**를 선택하면 FBX 내부 그룹을 보존하고, 같은 이름에 `_LOD0`, `_LOD1` 등이 붙은 별도 FBX 또는 Launcher가 전달한 LOD도 그룹으로 가져옵니다. **Off (highest detail)**는 가장 상세한 단계만 사용하고, **LOD0 only** 등은 지정한 단계만 사용합니다. 원본이 제공하는 단계 중에서 선택할 수 있습니다.
- **LOD range**를 선택하면 **From LOD**와 **To LOD** 사이에 실제로 있는 단계로 Unity `LODGroup`을 만들고 거리 전환 기준을 자동 설정합니다. 범위에 해당하는 메시가 없으면 원본에서 사용할 수 있는 단계를 표시합니다.
- 설정은 썸네일 드래그와 **Import prefab**에 적용됩니다. 선택한 설정에 해당하는 프리팹이 없으면 새로 생성합니다.

## Launcher 연결

1. Epic Games Launcher의 Fab 탭에서 보유 에셋을 엽니다.
2. 내보내기 대상으로 **Custom (socket port)**를 선택합니다. Unity의 **Settings → Launcher connection…**에서 같은 포트로 설정합니다. 기본값은 **31337**입니다. 연결을 멈추거나 재개하려면 **Pause** 또는 **Listen**을 누릅니다.
3. 형식으로 **FBX**를 선택하고 **Export**를 누릅니다. Unity 창을 열어 두면 받은 모델이 목록에 표시됩니다.
4. 모델의 썸네일을 Project의 폴더에 놓으면 그 폴더 아래에 설치됩니다. Scene에 놓으면 프리팹을 설치하고 드롭 위치에 배치합니다. **Import prefab** 버튼과 Scene 드롭의 기본 폴더는 `Assets/Fab Imports`입니다.

## 다운로드 폴더 라이브러리

1. Fab 웹에서 **Download → FBX**로 받은 ZIP을 다운로드 폴더 안에 풉니다.
2. Unity의 UnityFabBridge에서 **Folder…**를 눌러 해당 폴더를 등록합니다. 등록한 경로는 다시 열어도 기억하며, 하위 폴더에 추가되거나 삭제된 FBX도 자동으로 목록에 반영합니다.
3. **All types**, **All tags**, 키워드 검색을 조합해 찾습니다. Fab JSON이 FBX의 파일명이나 에셋 ID와 매칭되면 이름, 종류, 태그를 읽습니다. JSON에 종류가 없으면 첫 번째 하위 폴더 이름을 사용하고, 하위 폴더 이름은 태그로도 검색할 수 있습니다.
4. 썸네일을 클릭하면 모델을 미리 볼 수 있고, 썸네일을 직접 끌어 Project 또는 Scene으로 가져올 수 있습니다. **Search Fab**은 입력한 키워드로 기본 브라우저에서 Fab 검색을 엽니다.

목록에서 에셋을 선택하고 **Remove from Library**를 누르면 현재 프로젝트의 Local Library에서 숨깁니다. 여러 항목을 선택한 경우 **Remove Selected**, 하단 **Remove (개수)**, 우클릭 메뉴 또는 **Delete**를 사용하세요. 검색이나 필터로 제외된 항목은 함께 제거되지 않습니다. 직후에 **Undo**로 한 번에 복원하거나 **Removed** 메뉴에서 개별 복원할 수 있습니다. 다운로드 파일과 임포트한 프리팹은 그대로 보관됩니다.

**Settings → Open FBX…**로 파일 하나를 직접 열 수도 있습니다. 패키지는 파일명 규칙으로 모델 옆과 `textures`, `maps`, `images` 폴더의 텍스처를 찾습니다.

## 지원 범위와 알려진 제한

- Unity 2021.2 이상과 URP 또는 HDRP가 필요합니다. Built-in은 지원하지 않습니다. 2021.1 이하에는 이 패키지가 사용하는 Project·Scene 드롭 등록 API가 없습니다.
- [버전별 검증 범위](Documentation~/Compatibility.md)에서 참조 DLL 컴파일과 실제 에디터 테스트를 구분해 확인할 수 있습니다.
- 원본에 없는 LOD나 텍스처 디테일은 생성하지 않습니다. LOD가 부족하면 선택한 품질과 제공되는 FBX를 확인하세요.
- HTTP 429가 발생하면 안내된 시간만큼 기다리세요. 상품이나 라이선스 확인이 실패하면 Fab에서 확인하세요. 로컬 라이브러리는 계속 사용할 수 있습니다.
- Epic의 Agent API 문서는 에이전트를 대상으로 합니다. 독립 Unity 플러그인 공개 배포에 대한 Epic의 확인은 받지 않았습니다. [약관 검토 내용](Documentation~/FAB.md)

온라인 기능은 실험 단계인 Fab Agent API를 이용합니다. 라이선스 정보가 없거나 지원하지 않는 계약인 경우 다운로드를 중단합니다. 유료 상품과 별도 계약은 Fab에서 확인하세요. 코드에는 [MIT 라이선스](LICENSE)가 적용되며 Fab 콘텐츠의 권리는 각 상품 약관을 따릅니다. UnityFabBridge는 Unity Technologies 및 Epic Games와 독립적으로 개발한 도구입니다.

- 모델별로 원본 FBX, 텍스처, Lit 머티리얼과 프리팹을 저장합니다. Quixel Online에서 같은 에셋을 같은 파이프라인, 해상도 및 LOD 설정으로 드롭하면 Unity를 다시 열어도 기존 프리팹을 재사용합니다. Project 드롭은 지정한 폴더를 기준으로 하고, Scene 드롭은 프로젝트에서 일치하는 프리팹을 찾습니다. 이전 버전에서 만든 프리팹은 일치하는 임포트 기록이 남아 있을 때 재사용 정보가 추가됩니다.
- Base Color, Normal, Metallic, Roughness 또는 Smoothness, AO, Opacity의 알파 컷아웃, Emission을 처리합니다. Launcher의 맵 정보와 노멀 반전 플래그를 우선 사용합니다. ORM 텍스처의 R/G/B는 AO/Roughness/Metallic으로 읽습니다.
- FBX에 여러 머티리얼이 있으면 이름으로 텍스처 세트를 맞춥니다. 매칭이 모호한 슬롯은 기본 Lit 머티리얼을 생성하고 완료 메시지에 표시합니다.
- 설치 전 미리보기는 FBX 형상과 Unity가 읽은 기본 머티리얼을 사용합니다. 최종 Lit 머티리얼은 설치할 때 적용됩니다. 임시 `Assets/__UnityFabPreview*` 폴더는 선택을 바꾸거나 창을 닫으면 정리됩니다.
- 지원하는 재질 워크플로는 URP·HDRP Lit의 표준 PBR 맵입니다.

[Fab Launcher 커스텀 내보내기 문서](https://dev.epicgames.com/documentation/en-us/fab/exporting-assets-from-fab-in-launcher#custom-export-workflow)

## 개발용 테스트

Unity Test Framework를 설치한 프로젝트에서 `Packages/manifest.json`의 최상위 `testables` 배열에 `"com.unityfab.bridge"`를 추가하면 Test Runner의 EditMode에서 `UnityFab.Bridge.Editor.Tests`를 실행할 수 있습니다. 목록 재활용, 진행 상태 전환, 닫힌 Scene의 재시도 차단과 프리팹 설정 키를 네트워크 없이 확인합니다.

