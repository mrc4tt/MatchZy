using MatchZy;

namespace MatchZy.Tests;

public class ModeCfgMergeTests
{
    private const string Previous =
        "mp_buytime 15\n" +
        "sv_showimpacts \"1\"   // impacts\n" +
        "sv_grenade_trajectory_prac_pipreview \"true\"\n" +
        "mp_warmup_start\n";

    [Fact]
    public void NoBaselineChangesNothing()
    {
        var result = ModeCfgMerge.Merge("mp_buytime 15\n", null, "mp_buytime 20\nmp_new 1\n");

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void SameDefaultsChangeNothing()
    {
        var result = ModeCfgMerge.Merge("mp_buytime 99\n", Previous, Previous);

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void ValueStillAtThePreviousDefaultIsUpdated()
    {
        string next = Previous.Replace("mp_buytime 15", "mp_buytime 20");

        var result = ModeCfgMerge.Merge(Previous, Previous, next);

        Assert.NotNull(result.NewContent);
        Assert.Contains("mp_buytime 20", result.NewContent);
        Assert.DoesNotContain("mp_buytime 15", result.NewContent);
        Assert.Single(result.Updated);
        Assert.Equal("15", result.Updated[0].OldValue);
        Assert.Empty(result.Appended);
    }

    [Fact]
    public void ValueTheAdminChangedIsKept()
    {
        string mine = Previous.Replace("mp_buytime 15", "mp_buytime 45");
        string next = Previous.Replace("mp_buytime 15", "mp_buytime 20");

        var result = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void QuotesAndTrueFalseAreNotADifference()
    {
        // The admin's file writes the previous default another way: still the previous default.
        string mine = "sv_grenade_trajectory_prac_pipreview 1\n";
        string next = Previous.Replace("pipreview \"true\"", "pipreview \"false\"");

        var result = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.NotNull(result.NewContent);
        Assert.Contains("sv_grenade_trajectory_prac_pipreview \"false\"", result.NewContent);
    }

    [Fact]
    public void RewordedDefaultWithTheSameValueIsNotAnUpdate()
    {
        string next = Previous.Replace("pipreview \"true\"", "pipreview 1");

        var result = ModeCfgMerge.Merge(Previous, Previous, next);

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void NewSettingIsAppendedUnderOneHeader()
    {
        string mine = "mp_buytime 45\n";
        string next = Previous + "mp_new_thing 3 // new\n";

        var first = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.NotNull(first.NewContent);
        Assert.Contains("mp_buytime 45", first.NewContent);
        Assert.Contains(ModeCfgMerge.UpdateHeader, first.NewContent);
        Assert.Contains("mp_new_thing 3 // new", first.NewContent);
        Assert.Single(first.Appended);

        string next2 = next + "mp_newer_thing 4\n";
        var second = ModeCfgMerge.Merge(first.NewContent!, next, next2);

        Assert.NotNull(second.NewContent);
        Assert.Equal(1, second.NewContent!.Split(ModeCfgMerge.UpdateHeader).Length - 1);
        Assert.Contains("mp_newer_thing 4", second.NewContent);
    }

    [Fact]
    public void SettingTheAdminRemovedIsNotPutBack()
    {
        string mine = "mp_buytime 15\n";
        string next = Previous.Replace("sv_showimpacts \"1\"", "sv_showimpacts \"2\"");

        var result = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void CommentedOutSettingIsNotAppended()
    {
        string mine = "mp_buytime 15\n// mp_new_thing 9\n";
        string next = Previous + "mp_new_thing 3\n";

        var result = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void LineWithSeveralCommandsIsLeftAlone()
    {
        string mine = "mp_buytime 15; mp_new_thing 9\n";
        string next = Previous.Replace("mp_buytime 15", "mp_buytime 20") + "mp_new_thing 3\n";

        var result = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void SettingOnTwoLinesIsLeftAlone()
    {
        string mine = "mp_buytime 15\nmp_buytime 15\n";
        string next = Previous.Replace("mp_buytime 15", "mp_buytime 20");

        var result = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.Null(result.NewContent);
    }

    [Fact]
    public void CommandsWithoutAValueAndSemicolonsInQuotesAreHandled()
    {
        string previous = "mp_ct_default_grenades \"a b\";\nmp_warmup_start\n";
        string next = "mp_ct_default_grenades \"a b c\";\nmp_warmup_start\nsay \"x; y\"\n";

        var result = ModeCfgMerge.Merge(previous, previous, next);

        Assert.NotNull(result.NewContent);
        Assert.Contains("mp_ct_default_grenades \"a b c\";", result.NewContent);
        Assert.Contains("say \"x; y\"", result.NewContent);
        Assert.Single(result.Updated);
        Assert.Single(result.Appended);
    }

    [Fact]
    public void WindowsLineEndingsAreKept()
    {
        string mine = "mp_buytime 15\r\nsv_showimpacts 1\r\n";
        string next = Previous.Replace("mp_buytime 15", "mp_buytime 20");

        var result = ModeCfgMerge.Merge(mine, Previous, next);

        Assert.NotNull(result.NewContent);
        Assert.Contains("mp_buytime 20\r\nsv_showimpacts 1\r\n", result.NewContent);
    }
}
