> **Fork notice:** This is an upgraded fork of [Il2CppDumper](https://github.com/Perfare/Il2CppDumper) by Perfare (MIT License). It targets .NET 10 and aims to support Unity 6.x metadata. Original copyright notice is kept in `LICENSE`.

## GUI 사용법 (Il2CppDumper.Gui)

1. 빌드: `dotnet publish Il2CppDumper.Gui -c Release -o publish/gui` (.NET 10 Desktop Runtime 필요)
2. `publish/gui/Il2CppDumper.Gui.exe` 실행
3. 게임 폴더(게임 `.exe`가 있는 폴더)를 창에 끌어다 놓거나 **게임 열기**로 고릅니다. `GameAssembly.dll`과 `global-metadata.dat`은 자동으로 찾습니다.
4. 처음 연 게임은 결과 파일을 **게임 폴더 안 `Il2CppDumper_output`** 에 만들고 바로 탐색 화면으로 넘어갑니다. 최근 게임 목록에서 다시 열면 결과 파일을 다시 만들지 않습니다(**다시 덤프**로 새로 만들 수 있음).
5. 탐색 화면
   - 왼쪽: 어셈블리 → 네임스페이스 → 클래스 트리, 위쪽 검색창은 클래스·메서드·필드·프로퍼티 이름과 게임 속 문자열을 한 번에 검색
   - 오른쪽 위: 선택한 클래스의 필드(오프셋), 프로퍼티, 메서드(RVA)
   - 오른쪽 아래: 메서드의 x86/x64 코드(호출 대상과 참조 문자열·타입을 이름으로 표시, 이름을 누르면 이동), 이 메서드를 호출하는 곳, 문자열을 쓰는 메서드(직접 참조만)
6. **설정**에서 dump.cs에 넣을 내용과 함께 만들 파일을 고릅니다. GUI 설정은 `%APPDATA%\Il2CppDumper\settings.json`에 저장되고, 명령줄의 `config.json`과는 따로입니다.

`Il2CppDumper.Gui.exe <게임 폴더>`로 실행하면 그 게임을 바로 엽니다.

### 게임 파일 수정 (수정 탭)

탐색 화면 오른쪽 아래 **수정** 탭에서 게임 파일을 바꿀 수 있습니다. 바꾼 내용은 수정 목록에 쌓였다가 **게임에 적용**을 누를 때 한 번에 쓰입니다.

- **문자열**: 검색에서 문자열을 열고 "문자열 사용처" 탭의 **이 문자열 수정** (메타데이터 v108 게임). 길이 제한이 없습니다.
- **번역**: **번역 내보내기**로 CSV를 만들고, 엑셀에서 '번역' 칸을 채워 **CSV UTF-8(쉼표로 분리)** 로 저장한 뒤 **번역 불러오기**. 원문이 바뀐 줄은 건너뜁니다.
- **코드** (64비트 Windows 게임): 메서드 줄의 **항상 값 반환**, 코드 보기 줄의 **숫자 바꾸기** / **분기 항상** / **분기 안 함**. 원래 자리에 안 들어가는 큰 숫자는 실행 파일에 붙인 우회 코드(`.il2dmp` 섹션)로 처리합니다.
- **백업과 되돌리기**: 처음 적용할 때 원본 두 파일을 `<게임 폴더>\Il2CppDumper_mods\backup`에 백업하고, **원본으로 되돌리기**로 언제든 돌아갑니다. 적용은 항상 백업 원본에서 다시 만들고, 실패하면 적용 전 상태로 돌립니다. 게임이 실행 중이면 적용하지 않습니다. 세이브는 건드리지 않습니다.
- 게임이 업데이트되면 수정마다 원문·원래 바이트를 확인해서 맞는 것만 다시 적용하고, 나머지는 이유와 함께 알려 줍니다.

### 세이브 편집 (게임 프로필이 있는 게임)

세이브 파일의 위치와 암호는 게임마다 다르므로, 게임 폴더의 `Il2CppDumper_mods\game-profile.json`(게임 프로필)에 적어 두면 위쪽 **세이브 편집** 버튼이 켜집니다. 프로필이 없거나 맞지 않으면 꺼져 있고, 버튼에 마우스를 올리면 이유가 나옵니다. 프로필 형식은 [게임 프로필](docs/game-profile.md)을 보세요.

지원하는 세이브: MessagePack(`[MessagePackObject]`, `[Key(n)]` 배열) → zlib → (선택) AES-CBC(PBKDF2-SHA1 키). 다른 형식은 아직 지원하지 않습니다.

- 프로필에 적은 세이브 파일을 골라 엽니다. 모든 항목이 `[Key(n)]` 번호, 필드 이름, 형식과 함께 나옵니다. 숫자로 저장된 enum 항목은 이름도 함께 보여 줍니다.
- 값은 바로 고칩니다. 목록·사전은 ▸로 펼쳐서 **+ 추가** / **빼기**로 항목을 넣고 뺍니다. 형식 범위를 벗어난 값은 거절합니다.
- **저장**하면 원래 파일을 `<게임 폴더>\Il2CppDumper_mods\saves`에 백업한 뒤 씁니다. 고치지 않은 부분은 바이트 그대로 남습니다. **백업에서 되돌리기…** 로 언제든 돌아갑니다. 게임이 실행 중이면 저장하지 않습니다.

### 실행 중 편집 (Unity 6000.6 · 64비트 게임)

게임을 켠 채로 위쪽 **실행 중 편집**을 누르면, GUI가 바깥에서 게임 메모리를 읽고 씁니다. 게임 파일이나 게임 프로세스 안에는 아무것도 넣지 않습니다.

- **진행 데이터** (게임 프로필에 `progressData`가 있는 게임): 지금 플레이 중인 슬롯의 세이브 데이터 객체를 찾아 세이브의 `[Key(n)]` 번호와 함께 보여 주고 바로 고칩니다.
- **클래스로 찾기**: 클래스 전체 이름(예: `Game.PlayerData`)을 넣으면 그 클래스의 정적 필드와 메모리에 있는 객체들을 찾아 줍니다. 객체를 골라 필드를 보고 고치고, 참조는 **열기**로 따라갑니다.
- **고정**: 줄마다 **고정**을 켜면 게임이 값을 바꿔도 0.1초마다 되돌립니다. 창을 닫으면 풀립니다.
- 숫자, bool, enum, `Nullable` 값을 고칠 수 있습니다. 문자열, 참조, 목록 항목 넣기·빼기는 실행 중에 하지 않습니다(목록은 세이브 편집으로).
- 연 게임 폴더의 실행 파일로 뜬 프로세스에만 붙습니다. 안티치트가 있는 게임에는 붙지 않습니다.

찾은 정보로 게임 값을 바꾸는 방법 전체는 [게임 데이터 수정 가이드](docs/game-data-modification-guide.md)를 보세요.

지금까지 한 게임(Unity 6000.6, 메타데이터 v108, 64비트 Windows)에서 확인했습니다. 다른 게임에서 안 되는 기능이 있으면 이 저장소의 **Issues**에 Unity 버전, 메타데이터 버전, 화면에 나온 오류 문구를 적어 알려 주세요. 게임 파일이나 세이브는 올리지 마세요.

명령줄 실행 파일(`Il2CppDumper.exe <GameAssembly.dll> <global-metadata.dat> [출력 폴더]`)도 그대로 쓸 수 있습니다. 출력 폴더를 주지 않으면 `GameAssembly.dll` 옆의 `Il2CppDumper_output`에 씁니다.

# Il2CppDumper

[![Build status](https://ci.appveyor.com/api/projects/status/anhqw33vcpmp8ofa?svg=true)](https://ci.appveyor.com/project/Perfare/il2cppdumper/branch/master/artifacts)

中文说明请戳[这里](README.zh-CN.md)

Unity il2cpp reverse engineer

## Features

* Complete DLL restore (except code), can be used to extract `MonoBehaviour` and `MonoScript`
* Supports ELF, ELF64, Mach-O, PE, NSO and WASM format
* Supports Unity 5.3 - 2022.2
* Supports generate IDA, Ghidra and Binary Ninja scripts to help them better analyze il2cpp files
* Supports generate structures header file
* Supports Android memory dumped `libil2cpp.so` file to bypass protection
* Support bypassing simple PE protection

## Usage

Run `Il2CppDumper.exe` and choose the il2cpp executable file and `global-metadata.dat` file, then enter the information as prompted

The program will then generate all the output files in current working directory

### Command-line

```
Il2CppDumper.exe <executable-file> <global-metadata> <output-directory>
```

### Outputs

#### DummyDll

Folder, containing all restored dll files

Use [dnSpy](https://github.com/0xd4d/dnSpy), [ILSpy](https://github.com/icsharpcode/ILSpy) or other .Net decompiler tools to view

Can be used to extract Unity `MonoBehaviour` and `MonoScript`, for [UtinyRipper](https://github.com/mafaca/UtinyRipper), [UABE](https://7daystodie.com/forums/showthread.php?22675-Unity-Assets-Bundle-Extractor)

#### ida.py

For IDA

#### ida_with_struct.py

For IDA, read il2cpp.h file and apply structure information in IDA

#### il2cpp.h

structure information header file

#### ghidra.py

For Ghidra

#### Il2CppBinaryNinja

For BinaryNinja

#### ghidra_wasm.py

For Ghidra, work with [ghidra-wasm-plugin](https://github.com/nneonneo/ghidra-wasm-plugin)

#### script.json

For ida.py, ghidra.py and Il2CppBinaryNinja

#### stringliteral.json

Contains all stringLiteral information

### Configuration

All the configuration options are located in `config.json`

Available options:

* `DumpMethod`, `DumpField`, `DumpProperty`, `DumpAttribute`, `DumpFieldOffset`, `DumpMethodOffset`, `DumpTypeDefIndex`
  * Whether to output these information to dump.cs

* `GenerateDummyDll`, `GenerateScript`
  * Whether to generate these things

* `DummyDllAddToken`
  * Whether to add token in DummyDll

* `RequireAnyKey`
  * Whether to press any key to exit at the end

* `ForceIl2CppVersion`, `ForceVersion`
  * If `ForceIl2CppVersion` is `true`, the program will use the version number specified in `ForceVersion` to choose parser for il2cpp binaries (does not affect the choice of metadata parser). This may be useful on some older il2cpp version (e.g. the program may need to use v16 parser on il2cpp v20 (Android) binaries in order to work properly)

* `ForceDump`
  * Force files to be treated as dumped

* `NoRedirectedPointer`
  * Treat pointers in dumped files as unredirected, This option needs to be `true` for files dumped from some devices

## Common errors

#### `ERROR: Metadata file supplied is not valid metadata file.`  

Make sure you choose the correct file. Sometimes games may obfuscate this file for content protection purposes and so on. Deobfuscating of such files is beyond the scope of this program, so please **DO NOT** file an issue regarding to deobfuscating.

If your file is `libil2cpp.so` and you have a rooted Android phone, you can try my other project [Zygisk-Il2CppDumper](https://github.com/Perfare/Zygisk-Il2CppDumper), it can bypass this protection.

#### `ERROR: Can't use auto mode to process file, try manual mode.`

Please note that the executable file for the PC platform is `GameAssembly.dll` or `*Assembly.dll`

You can open a new issue and upload the file, I will try to solve.

#### `ERROR: This file may be protected.`

Il2CppDumper detected that the executable file has been protected, use `GameGuardian` to dump `libil2cpp.so` from the game memory, then use Il2CppDumper to load and follow the prompts, can bypass most protections.

If you have a rooted Android phone, you can try my other project [Zygisk-Il2CppDumper](https://github.com/Perfare/Zygisk-Il2CppDumper), it can bypass almost all protections.

## Credits

- Jumboperson - [Il2CppDumper](https://github.com/Jumboperson/Il2CppDumper)
