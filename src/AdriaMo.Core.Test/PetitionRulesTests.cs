using AdriaMo.Core.Petitions;

namespace AdriaMo.Core.Test;

public sealed class PetitionRulesTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void A_petition_needs_a_title_and_a_text()
    {
        PetitionRules.CheckPetition("  ", null).Errors.Should().ContainKey("title").And.ContainKey("text");
        PetitionRules.CheckPetition("Un ascenseur qui marche", "Nous demandons la réparation.").Errors.Should().BeEmpty();
    }

    [Fact]
    public void A_petition_refuses_a_title_or_a_text_that_is_too_long()
    {
        var check = PetitionRules.CheckPetition(new string('a', PetitionRules.TitleMaxLength + 1), new string('b', PetitionRules.TextMaxLength + 1));
        check.Errors["title"].Should().Equal("TooLong");
        check.Errors["text"].Should().Equal("TooLong");
    }

    [Fact]
    public void A_signature_is_cleaned_and_the_address_lower_cased()
    {
        var check = PetitionRules.CheckSignature("  Marie   Claire ", " Dupont ", " Marie.Dupont@Exemple.TEST ", "  cage B,   3ᵉ ", emailRequired: true);

        check.Errors.Should().BeEmpty();
        check.FirstName.Should().Be("Marie Claire");
        check.LastName.Should().Be("Dupont");
        check.Email.Should().Be("marie.dupont@exemple.test");
        check.Place.Should().Be("cage B, 3ᵉ");
    }

    [Fact]
    public void A_signature_needs_both_names_and_an_address_when_it_comes_from_the_web()
    {
        var check = PetitionRules.CheckSignature("", " ", "", null, emailRequired: true);

        check.Errors.Keys.Should().BeEquivalentTo(["firstName", "lastName", "email"]);
        check.Errors["email"].Should().Equal("Required");
    }

    [Fact]
    public void A_paper_signature_needs_no_address_but_a_given_one_must_be_valid()
    {
        PetitionRules.CheckSignature("Ali", "Ben", null, null, emailRequired: false).Errors.Should().BeEmpty();
        PetitionRules.CheckSignature("Ali", "Ben", "pas-une-adresse", null, emailRequired: false).Errors["email"].Should().Equal("Invalid");
    }

    [Theory]
    [InlineData("a@b.test c@d.test")]
    [InlineData("a@b.test, c@d.test")]
    [InlineData("sans-point@hote")]
    public void Exactly_one_address_is_taken(string email) =>
        PetitionRules.CheckSignature("Ali", "Ben", email, null, emailRequired: true).Errors["email"].Should().Equal("Invalid");

    [Theory]
    [InlineData("Ali2")]
    [InlineData("ali@exemple.test")]
    [InlineData("Visitez http://spam.test")]
    [InlineData("www.piege.fr")]
    [InlineData("piege.fr/compte")]
    [InlineData("compte.piege")]
    public void A_name_that_looks_like_a_robot_or_a_mistake_is_refused(string name)
    {
        var check = PetitionRules.CheckSignature(name, "Ben", "ali@exemple.test", null, emailRequired: true);
        check.Errors["firstName"].Should().Equal("Invalid");
    }

    [Theory]
    [InlineData("Jean-Éric", "N'Diaye")]
    [InlineData("Marie-Claire", "de la Fontaine")]
    [InlineData("J.-P.", "Dupont")]
    [InlineData("J.P.", "Dupont")]
    [InlineData("Anne", "St. Jean")]
    public void A_name_with_an_apostrophe_a_hyphen_an_accent_or_an_initial_is_taken(string first, string last) =>
        PetitionRules.CheckSignature(first, last, "j@exemple.test", null, emailRequired: true).Errors.Should().BeEmpty();

    [Fact]
    public void Names_and_place_have_a_limit()
    {
        var check = PetitionRules.CheckSignature(new string('a', PetitionRules.NameMaxLength + 1), "Ben", "a@b.test", new string('c', PetitionRules.PlaceMaxLength + 1), emailRequired: true);
        check.Errors["firstName"].Should().Equal("TooLong");
        check.Errors["place"].Should().Equal("TooLong");
    }

    [Fact]
    public void The_text_fingerprint_ignores_line_endings_and_outer_spaces_but_not_a_word()
    {
        var one = PetitionRules.TextFingerprint("Titre", "Ligne un\r\nLigne deux");
        PetitionRules.TextFingerprint(" Titre ", "Ligne un\nLigne deux\n").Should().Be(one);
        PetitionRules.TextFingerprint("Titre", "Ligne un\nLigne trois").Should().NotBe(one);
        PetitionRules.TextFingerprint("Autre", "Ligne un\nLigne deux").Should().NotBe(one);
        one.Should().MatchRegex("^[0-9a-f]{64}$");
    }

    [Fact]
    public void The_list_fingerprint_does_not_depend_on_the_order_but_on_every_signature()
    {
        var text = PetitionRules.TextFingerprint("T", "x");
        var a = new SignedLine("P1-0001", "Ali", "Ben", At, OnPaper: false);
        var b = new SignedLine("P1-0002", "Cora", "Diop", At.AddMinutes(5), OnPaper: true);

        var list = PetitionRules.ListFingerprint(text, [a, b]);

        PetitionRules.ListFingerprint(text, [b, a]).Should().Be(list);
        PetitionRules.ListFingerprint(text, [a]).Should().NotBe(list, "a name removed");
        PetitionRules.ListFingerprint(text, [a, b with { LastName = "Diop2" }]).Should().NotBe(list, "a name changed");
        PetitionRules.ListFingerprint(text, [a, b with { OnPaper = false }]).Should().NotBe(list, "the way it was collected");
        PetitionRules.ListFingerprint(PetitionRules.TextFingerprint("T", "y"), [a, b]).Should().NotBe(list, "another text");
    }

    [Fact]
    public void The_list_fingerprint_does_not_depend_on_the_offset_the_time_is_written_in() =>
        PetitionRules.ListFingerprint("t", [new SignedLine("P1-0001", "A", "B", At, false)])
            .Should().Be(PetitionRules.ListFingerprint("t", [new SignedLine("P1-0001", "A", "B", At.ToUniversalTime(), false)]));

    [Fact]
    public void A_reference_names_the_petition_and_the_signature() =>
        PetitionRules.Reference(3, 42).Should().Be("P3-0042");

    [Theory]
    [InlineData(PetitionStatus.Draft, PetitionStatus.Open, true)]
    [InlineData(PetitionStatus.Open, PetitionStatus.Closed, true)]
    [InlineData(PetitionStatus.Draft, PetitionStatus.Closed, false)]
    [InlineData(PetitionStatus.Open, PetitionStatus.Draft, false)]
    [InlineData(PetitionStatus.Closed, PetitionStatus.Open, false)]
    public void A_petition_goes_from_written_to_open_to_over_and_never_back(PetitionStatus from, PetitionStatus to, bool allowed) =>
        PetitionRules.CanMove(from, to).Should().Be(allowed);

    [Fact]
    public void A_mail_may_leave_again_only_after_the_resend_delay()
    {
        PetitionRules.MaySendAgain(null, At).Should().BeTrue("none has left");
        PetitionRules.MaySendAgain(At.AddSeconds(-119), At).Should().BeFalse();
        PetitionRules.MaySendAgain(At.AddSeconds(-120), At).Should().BeTrue();
    }

    [Fact]
    public void An_unconfirmed_signature_is_forgotten_when_its_last_link_is_older_than_the_delay()
    {
        PetitionRules.IsExpired(At.AddDays(-7), At, 7).Should().BeFalse("exactly seven days: the link still works");
        PetitionRules.IsExpired(At.AddDays(-7).AddSeconds(-1), At, 7).Should().BeTrue();
        PetitionRules.IsExpired(At.AddDays(-1), At, 7).Should().BeFalse();
        PetitionRules.ExpiryLimit(At, 7).Should().Be(At.AddDays(-7));
    }

    [Theory]
    [InlineData(PetitionStatus.Draft, false)]
    [InlineData(PetitionStatus.Open, true)]
    [InlineData(PetitionStatus.Closed, false)]
    public void Only_an_open_petition_takes_signatures(PetitionStatus status, bool open) =>
        PetitionRules.IsOpenForSignatures(status).Should().Be(open);

    [Fact]
    public void A_token_is_long_unique_and_safe_in_a_link()
    {
        var one = PetitionToken.Create();
        var two = PetitionToken.Create();

        one.Should().NotBe(two).And.MatchRegex("^[A-Za-z0-9_-]{32}$");
        PetitionToken.Hash(one).Should().MatchRegex("^[0-9a-f]{64}$").And.NotBe(PetitionToken.Hash(two));
        PetitionToken.Hash(one).Should().Be(PetitionToken.Hash(one));
    }
}
