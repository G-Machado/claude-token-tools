namespace TokenChat.Core.Tests;

public class UnityEvalTests
{
    [Fact]
    public void AProjectIsTheNearestFolderUpWithAssetsAndProjectSettings()
    {
        var root = Directory.CreateTempSubdirectory("tc-unity-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Assets", "Scripts"));
            Assert.Null(UnityEval.ProjectRoot(root));
            Directory.CreateDirectory(Path.Combine(root, "ProjectSettings"));
            Assert.Equal(Path.TrimEndingDirectorySeparator(root), UnityEval.ProjectRoot(Path.Combine(root, "Assets", "Scripts")));
            Assert.Equal(Path.TrimEndingDirectorySeparator(root), UnityEval.ProjectRoot(root + "\\"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void NoFolderIsNoProject()
    {
        Assert.Null(UnityEval.ProjectRoot(null));
        Assert.Null(UnityEval.ProjectRoot(""));
    }

    [Fact]
    public void FirstJsonSkipsANoticeAndATrailingObjectAndBracesInStrings()
    {
        const string s = "notice: update available\n{\"a\":\"}{\\\"\",\"b\":{\"c\":1}}\n{\"second\":true}";
        Assert.Equal("{\"a\":\"}{\\\"\",\"b\":{\"c\":1}}", UnityEval.FirstJson(s));
        Assert.Null(UnityEval.FirstJson("no json"));
        Assert.Null(UnityEval.FirstJson("{\"open\":"));
    }

    [Fact]
    public void ReadsTheValueFromTheFullEnvelope()
    {
        // as the CLI printed it on FlightLander, 2026-11-05: data.result.result
        const string s = """{"success":true,"command":"command eval","data":{"command":"eval","parameters":{"code":"return 1;"},"result":{"output":null,"diagnostics":[],"success":true,"result":"{\"x\":1}"}}}""";
        var o = UnityEval.ReadEval(s);
        Assert.True(o.Ok);
        Assert.Equal("{\"x\":1}", o.Value);
    }

    [Fact]
    public void ReadsTheValueFromAResultOnlyPrint()
    {
        var o = UnityEval.ReadEval("""{"output":null,"diagnostics":[],"success":true,"result":"42"}""");
        Assert.Equal("42", o.Value);
    }

    [Fact]
    public void ACompileErrorIsTheError()
    {
        var o = UnityEval.ReadEval("""{"output":null,"diagnostics":[{"message":"(1,5): error CS1002: ; expected"}],"success":false,"result":null}""");
        Assert.False(o.Ok);
        Assert.Contains("CS1002", o.Error);
    }

    [Fact]
    public void ACliErrorIsTheError()
    {
        var o = UnityEval.ReadEval("""{"success":false,"command":"status","data":{"count":0,"instances":[]},"errors":[{"code":"STATUS_NO_INSTANCES","message":"No Unity Editor instances found"}]}""");
        Assert.Equal("No Unity Editor instances found", o.Error);
    }

    [Fact]
    public void PicksTheInstanceWhosePathIsTheProject()
    {
        const string s = """{"success":true,"data":{"count":2,"instances":[{"pid":11,"state":"ready","projectPath":"C:/Other"},{"pid":22,"state":"ready","projectPath":"c:\\work\\Game","batchmode":true}]}}""";
        Assert.Equal((22, "ready", true), UnityEval.PickInstance(s, @"C:\Work\Game"));
    }

    [Fact]
    public void WithNoPathToMatchTheFirstInstanceServes()
    {
        Assert.Equal((7, "busy", false), UnityEval.PickInstance("""{"data":{"instances":[{"pid":7,"state":"busy"}]}}""", @"C:\Work\Game"));
        Assert.Null(UnityEval.PickInstance("""{"data":{"instances":[]}}""", @"C:\Work\Game"));
    }

    [Fact]
    public void ScriptsCarryTheirArgumentsAsCSharp()
    {
        Assert.Contains("string outPath = \"C:/Users/x/a \\\"b\\\".png\";", UnityEval.SnapshotScript(@"C:\Users\x\a ""b"".png"));
        Assert.StartsWith("int id = -2268;", UnityEval.InspectScript(-2268));
        Assert.EndsWith("return sb.ToString();", UnityEval.InspectScript(1));
        Assert.StartsWith("string path = \"Assets/A \\\"x\\\".unity\";", UnityEval.OpenSceneScript("Assets/A \"x\".unity"));
    }

    [Fact]
    public void NoScriptUsesSystemTuple()
    {
        // Unity 6000.0's ExCSS.Unity also defines System.Tuple: CS0433, the snapshot never compiled there (2026-12-04)
        foreach (var s in new[] { UnityEval.SnapshotScript("C:/x.png"), UnityEval.InspectScript(1), UnityEval.OpenSceneScript("Assets/a.unity") })
            foreach (var use in new[] { "Tuple<", "Tuple.Create", "ValueTuple" })
                Assert.DoesNotContain(use, s);
    }

    [Fact]
    public void ACompileWarningIsNotTheErrorButACompileErrorIs()
    {
        // the shape the CLI returns: outer success true, result null, errors and warnings side by side
        const string s = """{"success":true,"data":{"result":{"output":null,"diagnostics":[{"severity":"error","message":"The type 'Tuple<T1, T2>' exists in both","line":43,"id":"CS0433"},{"severity":"warning","message":"Unreachable code detected","line":65}],"success":true,"result":null}}}""";
        var o = UnityEval.ReadEval(s);
        Assert.False(o.Ok);
        Assert.Equal("the script did not compile: The type 'Tuple<T1, T2>' exists in both (line 43)", o.Error);
        var w = UnityEval.ReadEval("""{"output":null,"diagnostics":[{"severity":"warning","message":"Unreachable code detected"}],"success":true,"result":"42"}""");
        Assert.True(w.Ok);
        Assert.Equal("42", w.Value);
    }
}
