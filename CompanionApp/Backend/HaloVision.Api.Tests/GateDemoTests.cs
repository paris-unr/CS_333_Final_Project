namespace HaloVision.Api.Tests;

// TEMPORARY: demonstrates that CI blocks a merge when a test fails. Do not merge.
public class GateDemoTests
{
    [Fact]
    public void Deliberately_failing_test()
    {
        Assert.True(false, "This test fails on purpose to show the CI gate blocks the merge.");
    }
}
