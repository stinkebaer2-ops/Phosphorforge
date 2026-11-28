using PhosphorForge.Core;

namespace PhosphorForge.Tests.Core;

public class AppInfoTests
{
    [Fact]
    public void Version_comes_from_central_props_and_has_three_parts()
    {
        AppInfo.Version.Split('.').Should().HaveCount(3);
        AppInfo.Version.Should().NotContain("+");
    }
}
