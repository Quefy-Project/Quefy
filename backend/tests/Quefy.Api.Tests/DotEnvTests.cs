using Quefy.Api.Infrastructure;

namespace Quefy.Api.Tests;

public class DotEnvTests
{
    [Fact]
    public void Parses_common_dotenv_syntax()
    {
        var values = DotEnv.Parse([
            "# comment",
            "",
            "OPENROUTER_API_KEY=sk-or-v1-abc",
            "export QUOTED=\"with spaces # not a comment\"",
            "SINGLE='x=y'",
            "TRAILING=value # comment",
            "not a pair",
        ]).ToDictionary(p => p.Key, p => p.Value);

        Assert.Equal("sk-or-v1-abc", values["OPENROUTER_API_KEY"]);
        Assert.Equal("with spaces # not a comment", values["QUOTED"]);
        Assert.Equal("x=y", values["SINGLE"]);
        Assert.Equal("value", values["TRAILING"]);
        Assert.Equal(4, values.Count);
    }
}
