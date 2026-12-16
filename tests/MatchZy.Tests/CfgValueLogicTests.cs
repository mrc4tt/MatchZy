using System.Collections.Generic;
using MatchZy;

namespace MatchZy.Tests;

public class CfgValueLogicTests
{
    private static KeyValuePair<string, string> V(string name, string value) => new(name, value);

    [Fact]
    public void ReplacesTheLineThatSetsTheConvar()
    {
        string cfg = "// Knife round\n// Default: true\nmatchzy_knife_enabled_default true\n\nmatchzy_other 1\n";
        string result = CfgValueLogic.SetValues(cfg, new[] { V("matchzy_knife_enabled_default", "false") });
        Assert.Equal("// Knife round\n// Default: true\nmatchzy_knife_enabled_default false\n\nmatchzy_other 1\n", result);
    }

    [Fact]
    public void LeavesCommentsAndLongerNamesAlone()
    {
        string cfg = "// matchzy_knife true\nmatchzy_knife_side_vote false\n";
        string result = CfgValueLogic.SetValues(cfg, new[] { V("matchzy_knife", "true") });
        Assert.Equal("// matchzy_knife true\nmatchzy_knife_side_vote false\n\nmatchzy_knife true\n", result);
    }

    [Fact]
    public void AddsAMissingConvarAtTheEnd()
    {
        string result = CfgValueLogic.SetValues("matchzy_a 1\n", new[] { V("matchzy_b", "true") });
        Assert.Equal("matchzy_a 1\n\nmatchzy_b true\n", result);
    }

    [Fact]
    public void KeepsWindowsLineEndingsAndIndent()
    {
        string result = CfgValueLogic.SetValues("  matchzy_a\t1\r\nmatchzy_b 2\r\n", new[] { V("matchzy_a", "0") });
        Assert.Equal("matchzy_a 0\r\nmatchzy_b 2\r\n", result);
    }

    [Fact]
    public void EmptyFileGetsTheLines()
    {
        Assert.Equal("matchzy_a 1\n", CfgValueLogic.SetValues("", new[] { V("matchzy_a", "1") }));
    }
}
