using Ferry.Helper.Host;

namespace Ferry.Helper.Tests;

// Only the pure value is tested: the tests never write the Run key.
public class StartWithWindowsTests
{
    [Fact]
    public void Run_value_is_the_quoted_exe_path()
    {
        string path = Path.Combine(Path.GetTempPath(), "x y", "Ferry.Helper.exe");

        Assert.Equal("\"" + path + "\"", StartWithWindows.RunValueFor(path));
    }
}
