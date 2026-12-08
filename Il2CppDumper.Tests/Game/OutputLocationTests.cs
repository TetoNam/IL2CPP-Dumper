using Il2CppDumper.Game;

namespace Il2CppDumper.Tests.Game;

public class OutputLocationTests
{
    [Fact]
    public void DefaultFor_is_next_to_binary()
        => Assert.Equal(@"C:\G\Il2CppDumper_output\", OutputLocation.DefaultFor(@"C:\G\GameAssembly.dll"));

    [Fact]
    public void FolderName_is_fixed()
        => Assert.Equal("Il2CppDumper_output", OutputLocation.FolderName);
}
