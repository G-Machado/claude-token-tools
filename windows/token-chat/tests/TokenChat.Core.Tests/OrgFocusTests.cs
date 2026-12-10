namespace TokenChat.Core.Tests;

public class OrgFocusTests
{
    static OrgNode Session(string title = "build 63", string sid = "35fb950b-1111-2222") => new()
    {
        Kind = OrgKind.Session, Key = sid, Title = title,
        Session = new OrgSession(sid, title, @"C:\Work\Pancreas-Trial-LFS\"),
    };

    [Fact]
    public void Session_line_names_project_title_and_short_sid() =>
        Assert.Equal("about: Pancreas-Trial-LFS · \"build 63\" (sid 35fb950b) — ", OrgFocus.Line(Session()));

    [Fact]
    public void Project_and_parked_lines()
    {
        Assert.Equal(@"about: HOS (C:\Work\HOS) — ",
            OrgFocus.Line(new OrgNode { Kind = OrgKind.Project, Key = "p", Title = "HOS", Cwd = @"C:\Work\HOS" }));
        Assert.Equal("about: HOS · parked \"intro\" — ", OrgFocus.Line(new OrgNode
            { Kind = OrgKind.Parked, Key = "k", Title = "intro", Parked = new OrgParked("HOS", "intro", @"C:\Work\HOS", 5) }));
    }

    [Fact]
    public void Manager_more_and_comment_cards_have_no_line()
    {
        Assert.Null(OrgFocus.Line(new OrgNode { Kind = OrgKind.Manager, Key = "m", Title = "manager" }));
        Assert.Null(OrgFocus.Line(new OrgNode { Kind = OrgKind.More, Key = "x", Title = "+3" }));
    }

    [Fact]
    public void Empty_draft_gets_the_line_with_the_caret_at_its_end()
    {
        var (text, caret) = OrgFocus.Apply("", "about: A — ");
        Assert.Equal("about: A — ", text);
        Assert.Equal(text.Length, caret);
    }

    [Fact]
    public void A_typed_draft_stays_under_the_line() =>
        Assert.Equal("about: A — \nwhy is it slow", OrgFocus.Apply("why is it slow", "about: A — ").Text);

    [Fact]
    public void An_earlier_focus_line_is_replaced_not_stacked()
    {
        Assert.Equal("about: B — \nnote", OrgFocus.Apply("about: A — what now\nnote", "about: B — ").Text);
        Assert.Equal("about: B — ", OrgFocus.Apply("about: A — ", "about: B — ").Text);
    }
}
