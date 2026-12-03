using AdriaMo.Core.Mails;

namespace AdriaMo.Core.Test;

public sealed class MailScheduleTests
{
    private static readonly TimeOnly Nine = new(9, 0);

    // 2026-12-03 is a Thursday.
    private static readonly DateTime ThursdayNoon = new(2026, 12, 3, 12, 0, 0);

    private static MailSchedule Working() => new(MailFrequency.WorkingDays, DayOfWeek.Monday, 1, Nine);

    private static MailSchedule Weekly(DayOfWeek day) => new(MailFrequency.Weekly, day, 1, Nine);

    private static MailSchedule Monthly(int day) => new(MailFrequency.Monthly, DayOfWeek.Monday, day, Nine);

    [Fact]
    public void A_working_day_routine_sends_from_monday_to_friday_only()
    {
        var schedule = Working();
        Enumerable.Range(0, 7).Select(i => new DateOnly(2026, 11, 30).AddDays(i)).Where(schedule.Occurs)
            .Select(d => d.DayOfWeek).Should().Equal(
                DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday);
    }

    [Fact]
    public void A_weekly_routine_sends_on_its_day_and_a_monthly_one_on_its_date()
    {
        Weekly(DayOfWeek.Thursday).Occurs(new DateOnly(2026, 12, 3)).Should().BeTrue();
        Weekly(DayOfWeek.Thursday).Occurs(new DateOnly(2026, 12, 4)).Should().BeFalse();
        Monthly(15).Occurs(new DateOnly(2026, 12, 15)).Should().BeTrue();
        Monthly(15).Occurs(new DateOnly(2026, 12, 14)).Should().BeFalse();
    }

    [Fact]
    public void Before_its_time_the_latest_send_is_the_previous_occurrence()
    {
        var beforeNine = new DateTime(2026, 12, 3, 8, 59, 0);
        Working().LatestSlot(beforeNine).Should().Be(new DateOnly(2026, 12, 2));
        Working().LatestSlot(new DateTime(2026, 12, 3, 9, 0, 0)).Should().Be(new DateOnly(2026, 12, 3));
    }

    [Fact]
    public void On_a_monday_morning_the_latest_working_day_send_is_the_friday()
    {
        var mondayEarly = new DateTime(2026, 12, 7, 8, 0, 0);
        Working().LatestSlot(mondayEarly).Should().Be(new DateOnly(2026, 12, 4));
        Working().LatestSlot(new DateTime(2026, 12, 6, 23, 0, 0)).Should().Be(new DateOnly(2026, 12, 4));
    }

    [Fact]
    public void A_monthly_routine_looks_back_to_the_previous_month()
    {
        Monthly(28).LatestSlot(new DateTime(2026, 12, 3, 12, 0, 0)).Should().Be(new DateOnly(2026, 11, 28));
        Monthly(1).LatestSlot(new DateTime(2026, 12, 1, 8, 0, 0)).Should().Be(new DateOnly(2026, 11, 1));
    }

    [Fact]
    public void A_send_is_due_once_its_time_has_come_and_not_before_or_after()
    {
        var schedule = Working();
        var yesterday = new DateOnly(2026, 12, 2);
        schedule.IsDue(new DateTime(2026, 12, 3, 8, 59, 0), yesterday).Should().BeFalse();
        schedule.IsDue(new DateTime(2026, 12, 3, 9, 0, 0), yesterday).Should().BeTrue();
        schedule.IsDue(new DateTime(2026, 12, 3, 17, 0, 0), new DateOnly(2026, 12, 3)).Should().BeFalse();
    }

    [Fact]
    public void Several_missed_sends_leave_one_send_due_and_it_clears_the_lot()
    {
        var schedule = Working();
        var lastWeek = new DateOnly(2026, 11, 26);
        schedule.IsDue(ThursdayNoon, lastWeek).Should().BeTrue();
        // Marking the latest slot as done is enough: the days in between are not replayed.
        schedule.IsDue(ThursdayNoon, schedule.LatestSlot(ThursdayNoon)).Should().BeFalse();
    }

    [Fact]
    public void A_routine_that_never_sent_is_due_at_the_first_slot()
    {
        Working().IsDue(ThursdayNoon, null).Should().BeTrue();
    }

    [Fact]
    public void A_schedule_is_accepted_with_a_day_of_month_up_to_28()
    {
        Monthly(1).Check().Should().BeEmpty();
        Monthly(28).Check().Should().BeEmpty();
        Monthly(0).Check()["dayOfMonth"].Should().Equal("OutOfRange");
        Monthly(29).Check()["dayOfMonth"].Should().Equal("OutOfRange");
    }

    [Fact]
    public void The_day_of_month_only_counts_for_a_monthly_routine()
    {
        new MailSchedule(MailFrequency.Weekly, DayOfWeek.Friday, 99, Nine).Check().Should().BeEmpty();
        new MailSchedule(MailFrequency.WorkingDays, DayOfWeek.Friday, 0, Nine).Check().Should().BeEmpty();
    }

    [Fact]
    public void An_unknown_frequency_or_weekday_is_refused_and_never_sends()
    {
        var bad = new MailSchedule((MailFrequency)9, DayOfWeek.Monday, 1, Nine);
        bad.Check().Should().ContainKey("frequency");
        bad.Occurs(new DateOnly(2026, 12, 3)).Should().BeFalse();
        bad.LatestSlot(ThursdayNoon).Should().BeNull();
        bad.IsDue(ThursdayNoon, null).Should().BeFalse();
        new MailSchedule(MailFrequency.Weekly, (DayOfWeek)9, 1, Nine).Check().Should().ContainKey("weekday");
    }

    [Fact]
    public void The_next_send_is_today_when_its_time_has_not_come_and_the_next_occurrence_otherwise()
    {
        Working().NextSend(new DateTime(2026, 12, 3, 8, 0, 0)).Should().Be(new DateTime(2026, 12, 3, 9, 0, 0));
        Working().NextSend(new DateTime(2026, 12, 3, 9, 0, 0)).Should().Be(new DateTime(2026, 12, 4, 9, 0, 0));
        Working().NextSend(new DateTime(2026, 12, 4, 10, 0, 0)).Should().Be(new DateTime(2026, 12, 7, 9, 0, 0));
        Monthly(1).NextSend(new DateTime(2026, 12, 3, 8, 0, 0)).Should().Be(new DateTime(2027, 1, 1, 9, 0, 0));
        new MailSchedule((MailFrequency)9, DayOfWeek.Monday, 1, Nine).NextSend(ThursdayNoon).Should().BeNull();
    }

    [Theory]
    [InlineData("working-days", MailFrequency.WorkingDays)]
    [InlineData("weekly", MailFrequency.Weekly)]
    [InlineData("monthly", MailFrequency.Monthly)]
    public void A_frequency_has_a_kebab_case_key_that_reads_back(string key, MailFrequency frequency)
    {
        MailFrequencyKey.Of(frequency).Should().Be(key);
        MailFrequencyKey.TryParse(key, out var parsed).Should().BeTrue();
        parsed.Should().Be(frequency);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Weekly")]
    [InlineData("daily")]
    public void A_number_or_another_name_is_not_a_frequency(string? key) => MailFrequencyKey.TryParse(key, out _).Should().BeFalse();

    [Fact]
    public void A_schedule_forgets_the_fields_its_frequency_does_not_use()
    {
        var working = new MailSchedule(MailFrequency.WorkingDays, DayOfWeek.Friday, 17, Nine).Normalized();
        working.Should().Be(new MailSchedule(MailFrequency.WorkingDays, DayOfWeek.Monday, 1, Nine));

        var weekly = new MailSchedule(MailFrequency.Weekly, DayOfWeek.Friday, 17, Nine).Normalized();
        weekly.Should().Be(new MailSchedule(MailFrequency.Weekly, DayOfWeek.Friday, 1, Nine));

        var monthly = new MailSchedule(MailFrequency.Monthly, DayOfWeek.Friday, 17, Nine).Normalized();
        monthly.Should().Be(new MailSchedule(MailFrequency.Monthly, DayOfWeek.Monday, 17, Nine));
    }
}
