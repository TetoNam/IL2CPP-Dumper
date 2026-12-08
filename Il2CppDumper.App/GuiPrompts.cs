using System.Globalization;

namespace Il2CppDumper.App;

/// <summary>The engine's questions asked through dialogs. Cancel or unparsable input is "no answer" (null).</summary>
public sealed class GuiPrompts(IAppDialogs dialogs) : IDumpPrompts
{
    public ulong? AskDumpAddress()
        => Hex(dialogs.AskText("덤프 주소", "이 파일은 메모리 덤프로 보입니다. il2cpp 덤프 주소(16진수)를 입력하세요. 0이면 그대로 진행합니다."));

    public (ulong CodeRegistration, ulong MetadataRegistration)? AskRegistrations()
    {
        var code = Hex(dialogs.AskText("수동 입력", "자동 검색에 실패했습니다. CodeRegistration 주소(16진수)를 입력하세요."));
        if (code == null)
        {
            return null;
        }
        var meta = Hex(dialogs.AskText("수동 입력", "MetadataRegistration 주소(16진수)를 입력하세요."));
        return meta == null ? null : (code.Value, meta.Value);
    }

    public int? AskFatIndex(IReadOnlyList<string> choices) => dialogs.Choose("아키텍처 선택", choices);

    private static ulong? Hex(string? text)
    {
        var t = text?.Trim();
        if (t != null && t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            t = t[2..];
        }
        return ulong.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
