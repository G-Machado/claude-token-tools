namespace TokenChat.Core.Tests;

public class CloseRequestTests
{
    static readonly string?[] Open = ["1911fdb1-8e20-40b8-9def-0173ea72c8d3", "1911fdb2-0000-0000-0000-000000000000", null, "abcdef12-3456"];

    [Theory]
    [InlineData("1911fdb1-8e20-40b8-9def-0173ea72c8d3", "1911fdb1-8e20-40b8-9def-0173ea72c8d3", false)]
    [InlineData("1911FDB1", "1911fdb1-8e20-40b8-9def-0173ea72c8d3", false)]
    [InlineData("abcdef12", "abcdef12-3456", false)]
    [InlineData("1911fdb", null, false)]   // under 8: exact only
    [InlineData("ffffffff", null, false)]
    public void Match_exact_or_unique_8_prefix(string key, string? expected, bool ambiguous)
    {
        Assert.Equal(expected, new CloseRequest(key).Match(Open, out var amb));
        Assert.Equal(ambiguous, amb);
    }

    [Fact]
    public void Two_ids_under_one_prefix_are_ambiguous()
    {
        Assert.Null(new CloseRequest("1911fdb1").Match(["1911fdb1-a", "1911fdb1-b"], out var amb));
        Assert.True(amb);
    }

    [Fact]
    public void Pipe_json_carries_the_close()
    {
        var r = System.Text.Json.JsonSerializer.Deserialize<LaunchRequest>("""{"Close":{"SessionId":"abcdef12"}}""");
        Assert.Equal("abcdef12", r!.Close!.SessionId);
        Assert.Null(r.Poke);
    }
}
