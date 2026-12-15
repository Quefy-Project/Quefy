using Quefy.Application.Ai;
using Quefy.Application.Dj;

namespace Quefy.Api.Tests;

public class DjMatchTests
{
    private static readonly DjPick TakeOnMe = new("a-ha", "Take On Me", "Bright new wave");

    [Fact]
    public void Original_beats_acoustic_and_remix_versions()
    {
        var acoustic = DjService.MatchScore(TakeOnMe, "Take On Me (2017 Acoustic)", "a-ha");
        var remix = DjService.MatchScore(TakeOnMe, "Take On Me (Extended Mix)", "a-ha");
        var remaster = DjService.MatchScore(TakeOnMe, "Take On Me (2015 Remaster)", "a-ha");
        var original = DjService.MatchScore(TakeOnMe, "Take On Me", "a-ha");
        var alternate = DjService.MatchScore(TakeOnMe, "Take On Me (Alternate Take / Remastered)", "a-ha");

        Assert.True(original > remaster && remaster > acoustic && remaster > remix && remaster > alternate, $"{original} {remaster} {acoustic} {remix} {alternate}");
    }

    [Fact]
    public void Requested_version_is_not_penalised()
    {
        var pick = new DjPick("Daft Punk", "One More Time (Radio Edit)", "");

        Assert.Equal(DjService.MatchScore(pick, "One More Time", "Daft Punk") - 0, DjService.MatchScore(pick, "One More Time (Radio Edit)", "Daft Punk"));
    }

    [Fact]
    public void Leading_the_in_the_artist_name_does_not_matter()
    {
        var pick = new DjPick("The Human League", "Don't You Want Me", "");

        var original = DjService.MatchScore(pick, "Don't You Want Me", "Human League");
        var remix = DjService.MatchScore(pick, "Don't You Want Me (Purple Disco Machine Extended Mix)", "The Human League");

        Assert.True(original > remix, $"{original} {remix}");
    }

    [Theory]
    [InlineData("Take On Me", "Weezer")]
    [InlineData("Hunting High and Low", "a-ha")]
    public void Wrong_artist_or_song_does_not_match(string title, string artist) =>
        Assert.Equal(0, DjService.MatchScore(TakeOnMe, title, artist));
}
