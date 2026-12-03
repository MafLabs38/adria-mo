using AdriaMo.Core.Chat;

namespace AdriaMo.Core.Test;

public sealed class ChatRulesTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_message_is_trimmed_and_cannot_be_empty_or_too_long()
    {
        ChatRules.CheckMessage("  Bonjour à tous  ").Text.Should().Be("Bonjour à tous");
        ChatRules.CheckMessage(" \n ").Errors["text"].Should().Equal("Required");
        ChatRules.CheckMessage(null).Errors["text"].Should().Equal("Required");
        ChatRules.CheckMessage(new string('a', ChatRules.MessageMaxLength)).Errors.Should().BeEmpty();
        ChatRules.CheckMessage(new string('a', ChatRules.MessageMaxLength + 1)).Errors["text"].Should().Equal("TooLong");
    }

    [Fact]
    public void A_reminder_takes_one_of_the_delays_and_an_address()
    {
        var check = ChatRules.CheckReminder(60, " Eric@Exemple.TEST ");

        check.Errors.Should().BeEmpty();
        check.Minutes.Should().Be(60);
        check.Email.Should().Be("eric@exemple.test");
    }

    [Fact]
    public void No_reminder_needs_no_address_and_a_reminder_needs_one()
    {
        ChatRules.CheckReminder(null, null).Errors.Should().BeEmpty();
        ChatRules.CheckReminder(null, "eric@exemple.test").Email.Should().Be("eric@exemple.test", "the address is kept for when the reminder is turned on");
        ChatRules.CheckReminder(15, " ").Errors["email"].Should().Equal("Required");
    }

    [Fact]
    public void A_reminder_refuses_an_unknown_delay_and_a_bad_address()
    {
        ChatRules.CheckReminder(7, "eric@exemple.test").Errors["reminderMinutes"].Should().Equal("Unknown");
        ChatRules.CheckReminder(15, "pas une adresse").Errors["email"].Should().Equal("Invalid");
        ChatRules.CheckReminder(15, "a@exemple.test b@exemple.test").Errors["email"].Should().Equal("Invalid"); // one address, not a list
    }

    [Fact]
    public void A_reminder_is_due_once_the_oldest_unread_message_has_waited_the_delay()
    {
        var written = Noon.AddMinutes(-20);

        ChatRules.ReminderDue(written, null, Noon, 15).Should().BeTrue();
        ChatRules.ReminderDue(written, null, Noon, 60).Should().BeFalse("it has waited 20 minutes, not an hour");
        ChatRules.ReminderDue(Noon.AddMinutes(-15), null, Noon, 15).Should().BeTrue("exactly the delay is enough");
    }

    [Fact]
    public void Nothing_is_due_without_unread_messages_or_without_a_reminder()
    {
        ChatRules.ReminderDue(null, null, Noon, 15).Should().BeFalse();
        ChatRules.ReminderDue(Noon.AddHours(-5), null, Noon, null).Should().BeFalse();
    }

    [Fact]
    public void A_run_of_unread_messages_gives_one_reminder()
    {
        var written = Noon.AddMinutes(-30);

        ChatRules.ReminderDue(written, Noon.AddMinutes(-10), Noon, 15).Should().BeFalse("already reminded since that message");
        ChatRules.ReminderDue(Noon.AddMinutes(-20), Noon.AddMinutes(-25), Noon, 15).Should().BeTrue("a newer run began after the last reminder");
    }
}
