using AdriaMo.Core.Mails;

namespace AdriaMo.Core.Test;

public sealed class MailRetryTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 40)]
    public void The_wait_doubles_from_ten_minutes(int failures, int minutes) =>
        MailRetry.DelayAfter(failures).Should().Be(TimeSpan.FromMinutes(minutes));

    [Theory]
    [InlineData(0, 10)]
    [InlineData(4, 40)]
    [InlineData(100, 40)]
    public void The_wait_stays_between_ten_and_forty_minutes_whatever_the_count(int failures, int minutes) =>
        MailRetry.DelayAfter(failures).Should().Be(TimeSpan.FromMinutes(minutes));

    [Fact]
    public void A_send_that_has_not_failed_may_be_tried()
    {
        MailRetry.MayTry(null, 0, null, Now, Today).Should().BeTrue();
        MailRetry.MayTry(Today, 0, Now, Now, Today).Should().BeTrue();
    }

    [Fact]
    public void A_failure_of_an_earlier_slot_does_not_hold_the_slot_that_is_due()
    {
        MailRetry.MayTry(Today.AddDays(-1), 4, Now.AddMinutes(-1), Now, Today).Should().BeTrue();
    }

    [Fact]
    public void A_failing_send_waits_the_delay_of_its_count_since_its_last_try()
    {
        MailRetry.MayTry(Today, 2, Now.AddMinutes(-19), Now, Today).Should().BeFalse();
        MailRetry.MayTry(Today, 2, Now.AddMinutes(-20), Now, Today).Should().BeTrue();
        MailRetry.MayTry(Today, 3, Now.AddMinutes(-39), Now, Today).Should().BeFalse();
        MailRetry.MayTry(Today, 3, Now.AddMinutes(-40), Now, Today).Should().BeTrue();
    }

    [Fact]
    public void A_send_that_used_its_four_tries_is_not_tried_again_however_long_it_waits()
    {
        MailRetry.MayTry(Today, 4, Now.AddDays(-1), Now, Today).Should().BeFalse();
        MailRetry.IsExhausted(Today, 4, Today).Should().BeTrue();
        MailRetry.IsExhausted(Today, 3, Today).Should().BeFalse();
        MailRetry.IsExhausted(Today.AddDays(-1), 4, Today).Should().BeFalse("the next slot starts again");
        MailRetry.IsExhausted(null, 0, Today).Should().BeFalse();
    }

    [Fact]
    public void A_failing_send_with_no_known_last_try_may_be_tried()
    {
        MailRetry.MayTry(Today, 1, null, Now, Today).Should().BeTrue();
    }
}
