using AdriaMo.Core.Visio;

namespace AdriaMo.Core.Test;

public sealed class VisioRulesTests
{
    [Theory]
    [InlineData("offer")]
    [InlineData("answer")]
    [InlineData("candidate")]
    public void A_signalling_message_of_a_known_kind_with_something_in_it_is_accepted(string type)
    {
        VisioRules.CheckSignal(type, "{\"sdp\":\"v=0\"}").Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hangup")]
    [InlineData("OFFER")]
    public void A_signalling_message_of_an_unknown_kind_is_refused(string? type)
    {
        VisioRules.CheckSignal(type, "x")["type"].Should().Equal("Unknown");
    }

    [Fact]
    public void A_signalling_message_must_carry_something_of_reasonable_length()
    {
        VisioRules.CheckSignal("offer", null)["data"].Should().Equal("Required");
        VisioRules.CheckSignal("offer", "")["data"].Should().Equal("Required");
        VisioRules.CheckSignal("offer", new string('a', VisioRules.MaxSignalLength)).Should().BeEmpty();
        VisioRules.CheckSignal("offer", new string('a', VisioRules.MaxSignalLength + 1))["data"].Should().Equal("TooLong");
    }

    [Fact]
    public void A_browser_is_in_the_room_until_it_has_been_silent_longer_than_the_limit()
    {
        var seen = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

        VisioRules.IsPresent(seen, seen.AddSeconds(5)).Should().BeTrue();
        VisioRules.IsPresent(seen, seen + VisioRules.SilenceLimit).Should().BeTrue("exactly the limit is still in");
        VisioRules.IsPresent(seen, seen + VisioRules.SilenceLimit + TimeSpan.FromSeconds(1)).Should().BeFalse();
    }
}
