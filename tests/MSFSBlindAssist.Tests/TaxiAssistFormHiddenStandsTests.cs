using MSFSBlindAssist.Forms;

namespace MSFSBlindAssist.Tests;

/// <summary>"20 listed, 151 hidden (occupied by traffic)." stayed on the status line after Hide occupied stands was
/// unticked and all 171 stands were in the list (heard at OMDB, 2026-12-24).</summary>
public class TaxiAssistFormHiddenStandsTests
{
    private const string Hidden = "20 listed, 151 hidden (occupied by traffic).";

    [Theory]
    [InlineData(Hidden, 171, "171 listed.")]
    [InlineData(Hidden, 0, "")]                                        // a runway, a pad or a place is chosen now
    [InlineData("Guidance stopped.", 171, "Guidance stopped.")]        // another message is not ours to change
    public void The_hidden_count_leaves_the_status_line_with_the_filter(string status, int stands, string expected)
        => Assert.Equal(expected, TaxiAssistForm.StatusWithoutHiddenStands(status, Hidden, stands));
}
