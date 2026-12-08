# 게임 프로필 (game-profile.json)

세이브 편집과 실행 중 편집의 **진행 데이터** 버튼은 게임마다 다른 정보가 필요합니다. 그 정보를 게임 폴더의
`Il2CppDumper_mods\game-profile.json`에 적습니다. 이 파일은 그 게임 폴더에만 있고, 프로그램에는 어떤 게임의 키나
클래스 이름도 들어 있지 않습니다.

```json
{
  "saves": {
    "folder": "SaveData",
    "key": { "password": "암호 문자열", "salt": "솔트 문자열", "iterations": 1000 },
    "files": [
      { "name": "slot1", "encrypted": true,  "rootType": "Game.SlotData" },
      { "name": "slot2", "encrypted": true,  "rootType": "Game.SlotData" },
      { "name": "config", "encrypted": false, "rootType": "Game.ConfigData" }
    ]
  },
  "progressData": {
    "rootType": "Game.SlotData",
    "path": [
      { "static": "Game.SlotManager", "field": "_instance" },
      { "dictionary": "_slots", "key": "_currentSlot" },
      { "field": "_data" }
    ]
  }
}
```

두 부분(`saves`, `progressData`)은 각각 없어도 됩니다. 프로필을 바꾼 뒤에는 게임을 다시 여세요.

## saves

| 항목 | 뜻 |
|---|---|
| `folder` | 게임 폴더 기준 세이브 폴더. 게임 폴더 밖(`..`, 절대 경로)은 받지 않습니다. |
| `key` | 암호화된 파일의 키. PBKDF2-SHA1(`password`, UTF-8 `salt`, `iterations`)로 16바이트 AES 키, 이어서 16바이트 IV를 만듭니다(AES-CBC, PKCS7). |
| `files[].name` | 세이브 파일 이름 |
| `files[].encrypted` | `true`면 AES로 풀고, `false`면 zlib 압축만 풉니다. |
| `files[].rootType` | 파일 맨 위에 직렬화된 `[MessagePackObject]` 클래스의 전체 이름(탐색 화면에 보이는 이름. 중첩 클래스는 `Outer.Inner`). |

세이브 편집은 `rootType` 클래스가 모두 게임에 있고 `[MessagePackObject]`가 붙어 있으며 `folder`가 있을 때만 켜집니다.

키를 찾는 방법: 탐색 화면에서 세이브를 쓰는 클래스(예: 이름에 `Save`, `AES`, `Crypt`가 들어간 클래스)를 찾고,
코드 보기에서 `Rfc2898DeriveBytes`를 만드는 곳에 넘기는 문자열을 확인합니다. 문자열은 검색창에서 바로 찾을 수 있습니다.

## progressData

실행 중인 게임에서 "지금 플레이 중인 슬롯의 데이터" 객체까지 가는 길입니다. 단계는 차례로 따라갑니다.

| 단계 | 뜻 |
|---|---|
| `{ "static": "클래스", "field": "필드" }` | 클래스의 정적 필드가 가리키는 객체 (`field`를 빼면 정적 필드 묶음 자체) |
| `{ "field": "필드" }` | 지금 객체의 필드가 가리키는 객체 |
| `{ "dictionary": "사전 필드", "key": "키 필드" }` | 지금 객체의 `키 필드` 값으로 `사전 필드`(Dictionary)에서 꺼낸 값 |

마지막에 닿은 객체의 클래스가 `rootType`과 같아야 합니다. `rootType`이 `saves`의 클래스와 같으면 필드 옆에 세이브의
`[Key(n)]` 번호가 함께 나옵니다.

## 안 될 때

프로필을 읽지 못하면 버튼에 마우스를 올렸을 때 이유가 나옵니다. 형식은 맞는데 동작이 이상하면 이 저장소의 Issues에
알려 주세요(게임 파일, 세이브, 키는 올리지 마세요).
