using AdriaMo.Core.Mails;

namespace AdriaMo.Core.Test;

public sealed class MailRoutineRulesTests
{
    private static readonly MailSchedule Weekly = new(MailFrequency.Weekly, DayOfWeek.Monday, 1, new TimeOnly(9, 0));

    private static RoutineCheck Check(
        string? name = "Point du lundi",
        string? to = "gestion@exemple.test",
        string? cc = null,
        string? bcc = null,
        string? subject = "Constats du {{date}}",
        string? body = "{{nombreOuverts}} constats ouverts.",
        MailSchedule? schedule = null) =>
        MailRoutineRules.Check(name, to, cc, bcc, subject, body, schedule ?? Weekly);

    [Fact]
    public void A_complete_routine_is_accepted_and_its_addresses_normalised()
    {
        var check = Check(to: "Gestion@Exemple.test, gestion@exemple.test", cc: "suivi@exemple.test", bcc: "moi@exemple.test");

        check.Errors.Should().BeEmpty();
        check.To.Should().Equal("gestion@exemple.test");
        check.Cc.Should().Equal("suivi@exemple.test");
        check.Bcc.Should().Equal("moi@exemple.test");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void A_name_a_subject_and_a_body_are_required(string? blank)
    {
        var check = Check(name: blank, subject: blank, body: blank);

        check.Errors.Keys.Should().BeEquivalentTo(["name", "subject", "body"]);
        check.Errors["name"].Should().Equal("Required");
    }

    [Fact]
    public void The_limits_of_length_are_inclusive()
    {
        Check(name: new string('x', 80), subject: new string('x', 200), body: new string('x', 5000)).Errors.Should().BeEmpty();

        var check = Check(name: new string('x', 81), subject: new string('x', 201), body: new string('x', 5001));
        check.Errors["name"].Should().Equal("TooLong");
        check.Errors["subject"].Should().Equal("TooLong");
        check.Errors["body"].Should().Equal("TooLong");
    }

    [Fact]
    public void A_misspelt_variable_is_refused_and_named()
    {
        var check = Check(subject: "Le {{datte}}", body: "{{nombreOuvert}} et {{date}}");

        check.Errors["subject"].Should().Equal("UnknownPlaceholder:datte");
        check.Errors["body"].Should().Equal("UnknownPlaceholder:nombreOuvert");
    }

    [Fact]
    public void At_least_one_recipient_is_required_but_copies_are_optional()
    {
        Check(to: " ").Errors["to"].Should().Equal("Required");
        Check(to: null, cc: null).Errors.Keys.Should().BeEquivalentTo(["to"]);
    }

    [Fact]
    public void An_entry_that_is_not_an_address_is_named()
    {
        var check = Check(to: "gestion@exemple.test oups", cc: "x@y");

        check.Errors["to"].Should().Equal("Invalid:oups");
        check.Errors["cc"].Should().Equal("Invalid:x@y");
    }

    [Fact]
    public void Twenty_addresses_are_accepted_and_twenty_one_are_too_many()
    {
        string List(int count) => string.Join(' ', Enumerable.Range(1, count).Select(i => $"a{i}@exemple.test"));

        Check(to: List(20)).Errors.Should().BeEmpty();
        Check(to: List(21)).Errors["to"].Should().Equal("TooMany");
    }

    [Fact]
    public void The_problems_of_the_schedule_are_reported_with_the_others()
    {
        var check = Check(name: "", schedule: new MailSchedule(MailFrequency.Monthly, DayOfWeek.Monday, 31, new TimeOnly(9, 0)));

        check.Errors.Keys.Should().BeEquivalentTo(["name", "dayOfMonth"]);
    }
}
