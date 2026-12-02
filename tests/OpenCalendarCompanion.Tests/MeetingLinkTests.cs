using Xunit;

namespace OpenCalendarCompanion.Tests;

public class MeetingLinkTests
{
    [Theory]
    [InlineData("https://zoom.us/j/123")]
    [InlineData("https://company.zoom.us/j/123")]
    [InlineData("https://webex.com/meet/room")]
    [InlineData("https://company.webex.com/meet/room")]
    [InlineData("https://gotomeeting.com/join/123")]
    [InlineData("https://app.gotomeeting.com/join/123")]
    [InlineData("https://chime.aws/123")]
    public void RecognizesSupportedMeetingHosts(string url)
    {
        Assert.Equal(url, OutlookRestSource.FindJoinUrl($"Join: {url}."));
    }

    [Theory]
    [InlineData("https://attackerzoom.us/j/123")]
    [InlineData("https://attackerwebex.com/meet/room")]
    [InlineData("https://attackergotomeeting.com/join/123")]
    [InlineData("https://attackerchime.aws/123")]
    [InlineData("https://zoom.us.attacker.com/j/123")]
    public void RejectsLookalikeHosts(string url)
    {
        Assert.Null(OutlookRestSource.FindJoinUrl(url));
    }
}
