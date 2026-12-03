using AdriaMo.Core.Mails;

namespace AdriaMo.Core.Test;

public sealed class MailTextTests
{
    [Fact]
    public void A_template_is_filled_with_the_values_whatever_the_spaces_in_the_braces()
    {
        var values = new Dictionary<string, string> { ["nombreOuverts"] = "4", ["date"] = "jeudi 3 décembre 2026" };
        MailText.Render("Bonjour, le {{date}} : {{ nombreOuverts }} constats.", values)
            .Should().Be("Bonjour, le jeudi 3 décembre 2026 : 4 constats.");
    }

    [Fact]
    public void A_name_without_a_value_is_left_as_typed()
    {
        MailText.Render("{{inconnu}}", new Dictionary<string, string>()).Should().Be("{{inconnu}}");
    }

    [Fact]
    public void A_value_that_looks_like_a_placeholder_is_not_filled_again()
    {
        var values = new Dictionary<string, string> { ["nouveauxConstats"] = "- n° 1 : {{date}}", ["date"] = "jeudi" };
        MailText.Render("{{nouveauxConstats}}", values).Should().Be("- n° 1 : {{date}}");
    }

    [Fact]
    public void Unknown_names_are_listed_once_and_known_ones_are_not()
    {
        MailText.UnknownPlaceholders("{{date}} {{datte}} {{datte}} {{nombreNouveaux}} {{x}}").Should().Equal("datte", "x");
        MailText.UnknownPlaceholders(null).Should().BeEmpty();
        MailText.UnknownPlaceholders("rien").Should().BeEmpty();
    }

    [Fact]
    public void Every_listed_placeholder_is_known_and_unique() =>
        MailText.Placeholders.Should().OnlyHaveUniqueItems().And.AllSatisfy(name => MailText.UnknownPlaceholders("{{" + name + "}}").Should().BeEmpty());

    [Theory]
    [InlineData(2026, 12, 3, "jeudi 3 décembre 2026")]
    [InlineData(2026, 8, 1, "samedi 1 août 2026")]
    [InlineData(2027, 2, 28, "dimanche 28 février 2027")]
    public void A_date_is_written_in_french(int year, int month, int day, string expected) =>
        MailText.LongDate(new DateOnly(year, month, day)).Should().Be(expected);

    [Theory]
    [InlineData(0, "ouvert aujourd'hui")]
    [InlineData(1, "ouvert depuis 1 jour")]
    [InlineData(94, "ouvert depuis 94 jours")]
    public void An_age_is_worded_as_on_the_public_page(int days, string expected) => MailText.OpenSince(days).Should().Be(expected);

    [Fact]
    public void A_negative_age_is_refused() =>
        FluentActions.Invoking(() => MailText.OpenSince(-1)).Should().Throw<ArgumentOutOfRangeException>();

    [Fact]
    public void A_typed_list_is_split_lower_cased_and_stripped_of_duplicates()
    {
        var (valid, invalid) = MailText.ParseAddresses("Gestion@Exemple.test; gestion@exemple.test,\n suivi@exemple.test\tpas-une-adresse @@ x@y");
        valid.Should().Equal("gestion@exemple.test", "suivi@exemple.test");
        invalid.Should().Equal("pas-une-adresse", "@@", "x@y");
    }

    [Fact]
    public void An_empty_list_has_no_address_and_no_error()
    {
        var (valid, invalid) = MailText.ParseAddresses("  ");
        valid.Should().BeEmpty();
        invalid.Should().BeEmpty();
        MailText.ParseAddresses(null).Valid.Should().BeEmpty();
    }

    [Fact]
    public void A_name_with_an_address_in_angle_brackets_is_not_accepted_as_a_bare_address() =>
        MailText.ParseAddresses("Eric <eric@exemple.test>").Invalid.Should().NotBeEmpty();

    [Fact]
    public void A_subject_is_one_line_whatever_a_title_holds()
    {
        MailText.SingleLine("Constats\r\nBcc: x@exemple.test\n du jour ").Should().Be("Constats Bcc: x@exemple.test du jour");
        MailText.SingleLine(null).Should().BeEmpty();
    }
}
