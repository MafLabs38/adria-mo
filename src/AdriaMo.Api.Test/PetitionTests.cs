using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using AdriaMo.Api.Data;
using AdriaMo.Api.Mails;
using AdriaMo.Api.Petitions;
using AdriaMo.Api.Publishing;
using AdriaMo.Core.Petitions;
using AdriaMo.Core.Publishing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace AdriaMo.Api.Test;

/// <summary>The petitions (spec §14): signing on the public page, the mails, the proof, the withdrawal, the paper sheets.</summary>
[Trait("Category", "Integration")]
public sealed partial class PetitionTests
{
    private const string Origin = "https://residents.exemple.test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [GeneratedRegex("#confirmer=([A-Za-z0-9_-]+)")]
    private static partial Regex ConfirmLink();

    [GeneratedRegex("#retirer=([A-Za-z0-9_-]+)")]
    private static partial Regex WithdrawLink();

    [Fact]
    public async Task The_administration_of_petitions_is_for_signed_in_administrators_only()
    {
        await using var factory = new PetitionFactory();

        (await factory.Client().GetAsync("/api/v1/petitions", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.Client().PostAsJsonAsync("/api/v1/petitions", new { title = "T", text = "x" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.Client().GetAsync("/api/v1/petitions/1/report", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_petition_is_written_then_opened_and_its_text_is_frozen_with_a_fingerprint()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("redige");

        (await admin.PostAsJsonAsync("/api/v1/petitions", new { title = " ", text = "" }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var draft = await CreateAsync(admin);
        draft.Status.Should().Be("draft");
        draft.Fingerprint.Should().BeEmpty();
        (await admin.PutAsJsonAsync($"/api/v1/petitions/{draft.Id}", new { title = "Un ascenseur qui marche", text = "Nous demandons sa réparation avant l’hiver." }, Ct))
            .EnsureSuccessStatusCode();

        var open = await PostAsync<PetitionDto>(admin, $"/api/v1/petitions/{draft.Id}/open");

        open.Status.Should().Be("open");
        open.Fingerprint.Should().Be(PetitionRules.TextFingerprint("Un ascenseur qui marche", "Nous demandons sa réparation avant l’hiver."));
        open.OpenedAt.Should().NotBeNull();
        (await admin.PutAsJsonAsync($"/api/v1/petitions/{draft.Id}", new { title = "Autre", text = "Autre texte" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.DeleteAsync($"/api/v1/petitions/{draft.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.PostAsync($"/api/v1/petitions/{draft.Id}/open", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict, "it is already open");
        (await PostAsync<PetitionDto>(admin, $"/api/v1/petitions/{draft.Id}/close")).Status.Should().Be("closed");
        (await admin.PostAsync($"/api/v1/petitions/{draft.Id}/open", null, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict, "it does not open again");
    }

    [Fact]
    public async Task A_draft_can_be_deleted()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("supprime");
        var draft = await CreateAsync(admin);

        (await admin.DeleteAsync($"/api/v1/petitions/{draft.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await admin.GetFromJsonAsync<PetitionDto[]>("/api/v1/petitions", Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_petition_that_is_not_open_cannot_be_signed()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("brouillon");
        var draft = await CreateAsync(admin);

        (await Sign(factory, draft.Id)).StatusCode.Should().Be(HttpStatusCode.NotFound, "a draft is not public");
        (await Sign(factory, 999)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        factory.Transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_signature_counts_only_once_the_link_of_the_mail_is_used_and_the_receipt_is_the_proof()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "confirme");

        (await Sign(factory, petition.Id, email: "Marie.Dupont@Exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var mail = factory.Transport.Sent.Should().ContainSingle().Subject;
        mail.To.Should().Equal("marie.dupont@exemple.test");
        mail.Subject.Should().StartWith("Confirmez votre signature");
        mail.Body.Should().Contain("Bonjour Marie,").And.Contain($"https://exemple.test/constats/petition/?n={petition.Id}#confirmer=");
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(0, "nobody confirmed yet");

        var confirmed = await ConfirmAsync(factory, mail);

        confirmed.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await confirmed.Content.ReadFromJsonAsync<ConfirmedDto>(Ct))!;
        body.Reference.Should().Be($"P{petition.Id}-0001");
        body.ReceiptSent.Should().BeTrue();
        var receipt = factory.Transport.Sent[^1];
        receipt.Subject.Should().StartWith("Votre signature est enregistrée");
        receipt.Body.Should().Contain(body.Reference).And.Contain(petition.Fingerprint).And.Contain("Marie Dupont").And.Contain("décembre 2026");
        WithdrawLink().IsMatch(receipt.Body).Should().BeTrue();
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(1);
    }

    [Fact]
    public async Task The_link_works_twice_without_a_second_receipt()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "double");
        await Sign(factory, petition.Id);
        var mail = factory.Transport.Sent.Single();

        var first = await (await ConfirmAsync(factory, mail)).Content.ReadFromJsonAsync<ConfirmedDto>(Ct);
        var second = await ConfirmAsync(factory, mail);

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<ConfirmedDto>(Ct))!.Reference.Should().Be(first!.Reference);
        factory.Transport.Sent.Should().HaveCount(2, "the confirmation link and one receipt");
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(1);
    }

    [Fact]
    public async Task A_link_that_was_never_made_confirms_nothing()
    {
        await using var factory = new PetitionFactory();
        await OpenPetitionAsync(factory, "faux");

        (await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/confirm", new { token = "n-existe-pas" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/confirm", new { token = "" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token = "n-existe-pas" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_database_keeps_the_fingerprint_of_the_links_and_never_the_links()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "empreinte");
        await Sign(factory, petition.Id);
        var token = ConfirmLink().Match(factory.Transport.Sent.Single().Body).Groups[1].Value;

        var stored = await Stored(factory);

        stored.Single().ConfirmTokenHash.Should().Be(PetitionToken.Hash(token)).And.NotBe(token);
    }

    [Fact]
    public async Task A_second_request_at_once_sends_no_second_mail_and_a_later_one_replaces_the_link()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "relance");
        await Sign(factory, petition.Id);
        var firstMail = factory.Transport.Sent.Single();

        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Transport.Sent.Should().HaveCount(1, "a mail is not sent twice within two minutes");

        factory.Clock.Advance(PetitionRules.ResendDelay + TimeSpan.FromSeconds(1));
        await Sign(factory, petition.Id, firstName: "Marie-Claire");

        factory.Transport.Sent.Should().HaveCount(2);
        (await ConfirmAsync(factory, firstMail)).StatusCode.Should().Be(HttpStatusCode.NotFound, "the new link replaces the old one");
        var confirmed = await (await ConfirmAsync(factory, factory.Transport.Sent[1])).Content.ReadFromJsonAsync<ConfirmedDto>(Ct);
        confirmed!.FirstName.Should().Be("Marie-Claire", "the corrected spelling is the one kept");
        (await Stored(factory)).Should().HaveCount(1, "one signature per address");
    }

    [Fact]
    public async Task Someone_who_signs_again_is_told_they_have_already_signed_and_counts_once()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "deja");
        await Sign(factory, petition.Id);
        var reference = (await (await ConfirmAsync(factory, factory.Transport.Sent[0])).Content.ReadFromJsonAsync<ConfirmedDto>(Ct))!.Reference;
        factory.Clock.Advance(TimeSpan.FromMinutes(5));

        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var mail = factory.Transport.Sent[^1];
        mail.Subject.Should().StartWith("Vous avez déjà signé");
        mail.Body.Should().Contain(reference).And.NotContain("#confirmer").And.NotContain("#retirer");
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(1);
    }

    [Theory]
    [InlineData("", "Dupont", "marie@exemple.test", "firstName")]
    [InlineData("Marie", "", "marie@exemple.test", "lastName")]
    [InlineData("Marie", "Dupont", "", "email")]
    [InlineData("Marie", "Dupont", "pas-une-adresse", "email")]
    public async Task A_signature_with_a_missing_or_wrong_field_is_refused_and_no_mail_leaves(string first, string last, string email, string field)
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "refuse");

        var response = await Sign(factory, petition.Id, first, last, email);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain(field);
        factory.Transport.Sent.Should().BeEmpty();
        (await Stored(factory)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_robot_that_fills_the_hidden_field_is_answered_like_anyone_and_nothing_is_made()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "robot");

        var response = await factory.Client().PostAsJsonAsync(
            $"/api/v1/public/petitions/{petition.Id}/sign",
            new { firstName = "Marie", lastName = "Dupont", email = "marie@exemple.test", website = "http://spam.test" },
            Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Transport.Sent.Should().BeEmpty();
        (await Stored(factory)).Should().BeEmpty();
    }

    [Fact]
    public async Task Without_a_mail_server_signing_says_so_instead_of_pretending()
    {
        await using var factory = new PetitionFactory(configured: false);
        var petition = await OpenPetitionAsync(factory, "sans-mail");

        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await Stored(factory)).Should().BeEmpty();
    }

    [Fact]
    public async Task When_the_mail_server_fails_the_signer_is_told_and_trying_again_sends_the_mail()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "panne");
        factory.Transport.Failure = new IOException("unreachable");

        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.BadGateway);

        factory.Transport.Failure = null;
        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Transport.Sent.Should().ContainSingle("the failed attempt is not held against the signer");
    }

    [Fact]
    public async Task A_server_that_refuses_the_address_is_a_mail_that_did_not_leave_whatever_its_error()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "refus");
        factory.Transport.Failure = new FormatException("550 no such user");

        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task When_the_receipt_cannot_leave_the_signature_still_counts_and_the_link_used_again_sends_it()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "recu");
        await Sign(factory, petition.Id);
        factory.Transport.Failure = new FormatException("550 no such user");

        var first = await ConfirmAsync(factory, factory.Transport.Sent[0]);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await first.Content.ReadFromJsonAsync<ConfirmedDto>(Ct))!.ReceiptSent.Should().BeFalse();
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(1);

        factory.Transport.Failure = null;
        var second = await (await ConfirmAsync(factory, factory.Transport.Sent[0])).Content.ReadFromJsonAsync<ConfirmedDto>(Ct);

        second!.ReceiptSent.Should().BeTrue("the receipt left this time");
        factory.Transport.Sent[^1].Subject.Should().StartWith("Votre signature est enregistrée");
        var third = await (await ConfirmAsync(factory, factory.Transport.Sent[0])).Content.ReadFromJsonAsync<ConfirmedDto>(Ct);
        third!.ReceiptSent.Should().BeTrue();
        factory.Transport.Sent.Should().HaveCount(2, "the confirmation link and one receipt: a third press sends nothing");
    }

    [Fact]
    public async Task A_signature_nobody_confirms_is_forgotten_after_the_delay()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "oubli");
        await Sign(factory, petition.Id);
        var mail = factory.Transport.Sent.Single();

        factory.Clock.Advance(TimeSpan.FromDays(8));

        (await ConfirmAsync(factory, mail)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Stored(factory)).Should().BeEmpty("the name and the address are not kept for nothing");
    }

    [Fact]
    public async Task Pending_signatures_that_expired_are_cleared_when_someone_else_signs()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "menage");
        await Sign(factory, petition.Id, email: "ancien@exemple.test");
        factory.Clock.Advance(TimeSpan.FromDays(8));

        await Sign(factory, petition.Id, email: "nouveau@exemple.test");

        (await Stored(factory)).Select(s => s.Email).Should().Equal("nouveau@exemple.test");
    }

    [Fact]
    public async Task A_closed_petition_takes_no_new_signature_and_no_confirmation_but_still_lets_a_signer_withdraw()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("clot");
        var petition = await OpenPetitionAsync(admin);
        await Sign(factory, petition.Id, email: "un@exemple.test");
        await Sign(factory, petition.Id, email: "deux@exemple.test");
        await ConfirmAsync(factory, factory.Transport.Sent[0]);
        var withdraw = WithdrawLink().Match(factory.Transport.Sent[^1].Body).Groups[1].Value;

        await PostAsync<PetitionDto>(admin, $"/api/v1/petitions/{petition.Id}/close");

        (await Sign(factory, petition.Id, email: "trois@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ConfirmAsync(factory, factory.Transport.Sent[1])).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token = withdraw }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var published = (await PublishAsync(factory)).Petitions.Single();
        published.Status.Should().Be("closed");
        published.Signatures.Should().Be(0);
    }

    [Fact]
    public async Task A_withdrawn_signature_is_erased_and_the_link_works_once()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "retire");
        await Sign(factory, petition.Id);
        await ConfirmAsync(factory, factory.Transport.Sent[0]);
        var token = WithdrawLink().Match(factory.Transport.Sent[^1].Body).Groups[1].Value;

        var response = await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<WithdrawnDto>(Ct))!.PetitionTitle.Should().Be("Un ascenseur qui marche");
        (await Stored(factory)).Should().BeEmpty("the name and the address are erased, not hidden");
        (await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(0);
    }

    [Fact]
    public async Task A_person_who_withdrew_may_sign_again()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "revient");
        await Sign(factory, petition.Id);
        await ConfirmAsync(factory, factory.Transport.Sent[0]);
        var token = WithdrawLink().Match(factory.Transport.Sent[^1].Body).Groups[1].Value;
        await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token }, Ct);

        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ConfirmAsync(factory, factory.Transport.Sent[^1])).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(1);
    }

    [Fact]
    public async Task The_published_snapshot_holds_the_text_and_the_count_and_no_name_or_address()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "public");
        await Sign(factory, petition.Id, "Zoé", "Quenouille", "zoe.quenouille@exemple.test", "cage B");
        await ConfirmAsync(factory, factory.Transport.Sent[0]);

        await PublishAsync(factory);

        var text = await File.ReadAllTextAsync(Path.Join(factory.PublishFolder, SnapshotPublisher.SnapshotFile), Ct);
        text.Should().Contain("\"signatures\":1").And.Contain(petition.Fingerprint).And.Contain("Un ascenseur qui marche");
        text.Should().NotContain("Zoé").And.NotContain("Quenouille").And.NotContain("zoe.quenouille").And.NotContain("cage B");
    }

    [Fact]
    public async Task A_paper_signature_is_entered_by_an_administrator_counted_and_listed_as_paper()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("papier");
        var petition = await OpenPetitionAsync(admin);

        var response = await admin.PostAsJsonAsync($"/api/v1/petitions/{petition.Id}/signatures", new { firstName = " Fatou ", lastName = "Diallo", place = "cage A, 2ᵉ" }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var line = (await response.Content.ReadFromJsonAsync<SignatureDto>(Ct))!;
        line.Source.Should().Be("paper");
        line.FirstName.Should().Be("Fatou");
        line.Email.Should().BeNull();
        line.ConfirmedAt.Should().NotBeNull();
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(1);
        var listed = (await admin.GetFromJsonAsync<PetitionDto[]>("/api/v1/petitions", Ct))!.Single();
        (listed.Confirmed, listed.Paper, listed.Pending).Should().Be((1, 1, 0));
    }

    [Fact]
    public async Task A_paper_signature_needs_both_names_and_an_open_petition()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("papier2");
        var draft = await CreateAsync(admin);

        (await admin.PostAsJsonAsync($"/api/v1/petitions/{draft.Id}/signatures", new { firstName = "Fatou", lastName = "Diallo" }, Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var open = await PostAsync<PetitionDto>(admin, $"/api/v1/petitions/{draft.Id}/open");
        (await admin.PostAsJsonAsync($"/api/v1/petitions/{open.Id}/signatures", new { firstName = "Fatou", lastName = "" }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_list_to_hand_over_carries_the_fingerprint_of_the_text_and_of_the_list_and_changes_when_a_name_is_removed()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("liste");
        var petition = await OpenPetitionAsync(admin);
        await Sign(factory, petition.Id, email: "un@exemple.test");
        await ConfirmAsync(factory, factory.Transport.Sent[0]);
        var paper = (await (await admin.PostAsJsonAsync($"/api/v1/petitions/{petition.Id}/signatures", new { firstName = "Fatou", lastName = "Diallo" }, Ct))
            .Content.ReadFromJsonAsync<SignatureDto>(Ct))!;
        await Sign(factory, petition.Id, email: "attend@exemple.test");

        var before = (await admin.GetFromJsonAsync<ReportDto>($"/api/v1/petitions/{petition.Id}/report", Ct))!;

        before.Signatures.Should().HaveCount(2, "the person who did not confirm is not on the list");
        before.Signatures.Select(s => s.Reference).Should().BeInAscendingOrder();
        before.Petition.Fingerprint.Should().Be(petition.Fingerprint);
        before.ListFingerprint.Should().Be(PetitionRules.ListFingerprint(
            petition.Fingerprint,
            before.Signatures.Select(s => new SignedLine(s.Reference, s.FirstName, s.LastName, s.ConfirmedAt!.Value, s.Source == "paper"))));

        (await admin.DeleteAsync($"/api/v1/petitions/{petition.Id}/signatures/{paper.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = (await admin.GetFromJsonAsync<ReportDto>($"/api/v1/petitions/{petition.Id}/report", Ct))!;
        after.Signatures.Should().HaveCount(1);
        after.ListFingerprint.Should().NotBe(before.ListFingerprint);
    }

    [Fact]
    public async Task A_draft_has_no_list_and_an_unknown_petition_is_not_found()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("inconnue");
        var draft = await CreateAsync(admin);

        (await admin.GetAsync($"/api/v1/petitions/{draft.Id}/report", Ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.GetAsync("/api/v1/petitions/999/report", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.GetAsync("/api/v1/petitions/999/signatures", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.DeleteAsync("/api/v1/petitions/999/signatures/1", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.PostAsync("/api/v1/petitions/999/close", null, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_administration_sees_the_waiting_signatures_with_their_address()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("attente");
        var petition = await OpenPetitionAsync(admin);
        await Sign(factory, petition.Id, email: "attend@exemple.test");

        var lines = (await admin.GetFromJsonAsync<SignatureDto[]>($"/api/v1/petitions/{petition.Id}/signatures", Ct))!;

        lines.Should().ContainSingle().Which.Should().Match<SignatureDto>(s => s.ConfirmedAt == null && s.Email == "attend@exemple.test" && s.Source == "web");
        (await admin.GetFromJsonAsync<PetitionDto[]>("/api/v1/petitions", Ct))!.Single().Pending.Should().Be(1);
    }

    [Fact]
    public async Task The_number_of_signatures_asked_from_one_address_is_limited()
    {
        await using var factory = new PetitionFactory(perMinute: 2);
        var petition = await OpenPetitionAsync(factory, "limite");

        (await Sign(factory, petition.Id, email: "a@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await Sign(factory, petition.Id, email: "b@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await Sign(factory, petition.Id, email: "c@exemple.test")).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task The_public_calls_need_the_header_of_the_application_like_every_call_that_changes_something()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "entete");
        using var bare = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        var response = await bare.PostAsJsonAsync($"/api/v1/public/petitions/{petition.Id}/sign", new { firstName = "A", lastName = "B", email = "a@exemple.test" }, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_site_named_in_the_settings_may_sign_from_another_address_and_no_other_site_may()
    {
        await using var factory = new PetitionFactory(origin: Origin);
        var petition = await OpenPetitionAsync(factory, "origine");
        var url = $"/api/v1/public/petitions/{petition.Id}/sign";

        var allowed = await Preflight(factory, url, Origin);
        var other = await Preflight(factory, url, "https://pirate.exemple.test");

        allowed.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal(Origin);
        allowed.Headers.GetValues("Access-Control-Allow-Headers").Single().Should().Contain("X-Adria-Mo", Exactly.Once());
        allowed.Headers.Contains("Access-Control-Allow-Credentials").Should().BeFalse("no cookie travels with a signature");
        other.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task The_administration_and_the_rest_of_the_api_stay_closed_to_other_sites()
    {
        await using var factory = new PetitionFactory(origin: Origin);

        var admin = await Preflight(factory, "/api/v1/petitions", Origin);
        var answer = await factory.Client().SendAsync(WithOrigin(HttpMethod.Get, "/api/v1/info", Origin), Ct);

        admin.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
        answer.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task Without_a_named_site_no_other_address_is_allowed()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "meme-adresse");

        var answer = await Preflight(factory, $"/api/v1/public/petitions/{petition.Id}/sign", Origin);

        answer.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task A_link_sent_again_late_in_the_delay_still_works_for_the_full_delay()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "tard");
        await Sign(factory, petition.Id);
        factory.Clock.Advance(TimeSpan.FromDays(6));
        await Sign(factory, petition.Id);

        factory.Clock.Advance(TimeSpan.FromDays(2));

        (await ConfirmAsync(factory, factory.Transport.Sent[1])).StatusCode.Should().Be(HttpStatusCode.OK, "the new link is two days old, not eight");
    }

    [Fact]
    public async Task Someone_who_signed_asks_again_at_once_and_no_mail_is_repeated()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "repete");
        await Sign(factory, petition.Id);
        await ConfirmAsync(factory, factory.Transport.Sent[0]);
        factory.Clock.Advance(PetitionRules.ResendDelay + TimeSpan.FromSeconds(1));
        await Sign(factory, petition.Id);
        var count = factory.Transport.Sent.Count;

        (await Sign(factory, petition.Id)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        factory.Transport.Sent.Should().HaveCount(count, "the answer to a second request is not repeated within the delay");
    }

    [Fact]
    public async Task The_petitions_send_no_more_than_the_mails_an_hour_allows_whoever_asks()
    {
        await using var factory = new PetitionFactory(mailsPerHour: 2);
        var petition = await OpenPetitionAsync(factory, "plafond");

        (await Sign(factory, petition.Id, email: "a@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await Sign(factory, petition.Id, email: "b@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var refused = await Sign(factory, petition.Id, email: "c@exemple.test");

        refused.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await refused.Content.ReadAsStringAsync(Ct)).Should().Contain("Busy");
        factory.Transport.Sent.Should().HaveCount(2);
        (await Stored(factory)).Should().HaveCount(2, "the refused request made nothing");

        factory.Clock.Advance(TimeSpan.FromMinutes(61));
        (await Sign(factory, petition.Id, email: "c@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task A_mail_asked_again_and_again_for_the_same_addresses_uses_the_hours_budget_each_time()
    {
        await using var factory = new PetitionFactory(mailsPerHour: 3);
        var petition = await OpenPetitionAsync(factory, "boucle");

        (await Sign(factory, petition.Id, email: "a@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Clock.Advance(PetitionRules.ResendDelay + TimeSpan.FromSeconds(1));
        (await Sign(factory, petition.Id, email: "a@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Clock.Advance(PetitionRules.ResendDelay + TimeSpan.FromSeconds(1));
        (await Sign(factory, petition.Id, email: "a@exemple.test")).StatusCode.Should().Be(HttpStatusCode.Accepted);
        factory.Clock.Advance(PetitionRules.ResendDelay + TimeSpan.FromSeconds(1));

        (await Sign(factory, petition.Id, email: "a@exemple.test")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "one row, but three mails already sent");
        factory.Transport.Sent.Should().HaveCount(3);
    }

    [Fact]
    public async Task The_receipt_uses_the_budget_too_and_the_link_used_again_sends_it_when_the_hour_has_passed()
    {
        await using var factory = new PetitionFactory(mailsPerHour: 1);
        var petition = await OpenPetitionAsync(factory, "recu-plafond");
        await Sign(factory, petition.Id);

        var first = await (await ConfirmAsync(factory, factory.Transport.Sent[0])).Content.ReadFromJsonAsync<ConfirmedDto>(Ct);

        first!.ReceiptSent.Should().BeFalse("the hour's only mail was the confirmation");
        (await PublishAsync(factory)).Petitions.Single().Signatures.Should().Be(1, "the signature counts all the same");
        factory.Clock.Advance(TimeSpan.FromMinutes(61));
        var second = await (await ConfirmAsync(factory, factory.Transport.Sent[0])).Content.ReadFromJsonAsync<ConfirmedDto>(Ct);
        second!.ReceiptSent.Should().BeTrue();
        factory.Transport.Sent[^1].Subject.Should().StartWith("Votre signature est enregistrée");
    }

    [Fact]
    public async Task A_link_opened_twice_at_once_sends_one_receipt_and_its_withdraw_link_works()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "scanner");
        await Sign(factory, petition.Id);
        var mail = factory.Transport.Sent[0];

        var answers = await Task.WhenAll(ConfirmAsync(factory, mail), ConfirmAsync(factory, mail));

        answers.Select(a => a.StatusCode).Should().AllBeEquivalentTo(HttpStatusCode.OK);
        var receipts = factory.Transport.Sent.Where(m => m.Subject.StartsWith("Votre signature est enregistrée", StringComparison.Ordinal)).ToList();
        receipts.Should().ContainSingle("the second request does not make a second link");
        var token = WithdrawLink().Match(receipts[0].Body).Groups[1].Value;
        (await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token }, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_signature_without_a_solved_puzzle_is_refused_and_nothing_is_made()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "sans-puzzle");
        var url = $"/api/v1/public/petitions/{petition.Id}/sign";
        var form = new { firstName = "Marie", lastName = "Dupont", email = "marie.dupont@exemple.test" };

        var without = await factory.Client().PostAsJsonAsync(url, form, Ct);
        var made_up = await factory.Client().PostAsJsonAsync(url, new { form.firstName, form.lastName, form.email, ticket = "inventé" }, Ct);

        without.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await without.Content.ReadAsStringAsync(Ct)).Should().Contain("Puzzle");
        made_up.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.Transport.Sent.Should().BeEmpty();
        (await Stored(factory)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_solved_puzzle_pays_for_one_signature_only()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "une-fois");
        var ticket = await SolvePuzzleAsync(factory);
        var url = $"/api/v1/public/petitions/{petition.Id}/sign";

        var first = await factory.Client().PostAsJsonAsync(url, new { firstName = "A", lastName = "B", email = "a@exemple.test", ticket }, Ct);
        var again = await factory.Client().PostAsJsonAsync(url, new { firstName = "C", lastName = "D", email = "c@exemple.test", ticket }, Ct);

        first.StatusCode.Should().Be(HttpStatusCode.Accepted);
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest, "a robot cannot solve one puzzle and sign a thousand times");
    }

    [Fact]
    public async Task A_typo_in_the_form_does_not_cost_the_signer_their_puzzle()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "faute");
        var ticket = await SolvePuzzleAsync(factory);
        var url = $"/api/v1/public/petitions/{petition.Id}/sign";

        var typo = await factory.Client().PostAsJsonAsync(url, new { firstName = "A", lastName = "B", email = "pas-une-adresse", ticket }, Ct);
        var fixedForm = await factory.Client().PostAsJsonAsync(url, new { firstName = "A", lastName = "B", email = "a@exemple.test", ticket }, Ct);

        typo.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        fixedForm.StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Theory]
    [InlineData(40, 1500, 12, "a piece left far from its hole")]
    [InlineData(0, 100, 12, "a jump of a script, too quick for a hand")]
    [InlineData(0, 1500, 1, "a piece that went nowhere on the way")]
    public async Task A_wrong_answer_uses_the_puzzle_up_and_gives_no_ticket(int offset, int durationMs, int moves, string because)
    {
        await using var factory = new PetitionFactory();
        var puzzle = (await factory.Client().GetFromJsonAsync<PuzzleDto>("/api/v1/public/petitions/puzzle/", Ct))!;
        var target = factory.Services.GetRequiredService<PetitionPuzzles>().TargetOf(puzzle.Id)!.Value;

        var wrong = await AnswerAsync(factory, puzzle.Id, target + offset, durationMs, moves);
        var right = await AnswerAsync(factory, puzzle.Id, target);

        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest, because);
        right.StatusCode.Should().Be(HttpStatusCode.BadRequest, "one try per puzzle: positions cannot be tried one after the other");
    }

    [Fact]
    public async Task A_puzzle_and_its_ticket_are_forgotten_after_a_few_minutes()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "perime");
        var late = (await factory.Client().GetFromJsonAsync<PuzzleDto>("/api/v1/public/petitions/puzzle/", Ct))!;
        var target = factory.Services.GetRequiredService<PetitionPuzzles>().TargetOf(late.Id)!.Value;
        var ticket = await SolvePuzzleAsync(factory);

        factory.Clock.Advance(PetitionPuzzle.Lifetime + TimeSpan.FromSeconds(1));

        (await AnswerAsync(factory, late.Id, target)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var response = await factory.Client().PostAsJsonAsync(
            $"/api/v1/public/petitions/{petition.Id}/sign", new { firstName = "A", lastName = "B", email = "a@exemple.test", ticket }, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_puzzle_is_two_pictures_the_size_the_rules_say_and_never_given_twice()
    {
        await using var factory = new PetitionFactory();
        var first = (await factory.Client().GetFromJsonAsync<PuzzleDto>("/api/v1/public/petitions/puzzle/", Ct))!;
        var second = (await factory.Client().GetFromJsonAsync<PuzzleDto>("/api/v1/public/petitions/puzzle/", Ct))!;

        using var background = SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(first.Background));
        using var piece = SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(first.Piece));

        (background.Width, background.Height).Should().Be((PetitionPuzzle.Width, PetitionPuzzle.Height));
        (piece.Width, piece.Height).Should().Be((PetitionPuzzle.PieceWidth, PetitionPuzzle.Height));
        first.Id.Should().NotBe(second.Id);
        first.Background.Should().NotBe(second.Background);
        var solid = Enumerable.Range(0, piece.Width).SelectMany(x => Enumerable.Range(0, piece.Height).Select(y => piece.GetPixel(x, y).Alpha)).Count(a => a == 255);
        solid.Should().BeInRange(1500, PetitionPuzzle.Body * PetitionPuzzle.PieceWidth, "the piece is a square and a tab, the rest is transparent");
    }

    [Fact]
    public void The_hole_is_drawn_where_the_server_checks_and_the_piece_holds_what_is_under_it()
    {
        const int target = 100;
        const int top = 20;

        var (background, piece) = PetitionPuzzleImages.Draw(target, top);

        using var picture = SkiaSharp.SKBitmap.Decode(background);
        using var part = SkiaSharp.SKBitmap.Decode(piece);
        // The corner of the hole and the corner of the piece are both the white edge, at the same row.
        picture.GetPixel(target, top).Should().Be(new SkiaSharp.SKColor(255, 255, 255));
        part.GetPixel(0, top).Should().Be(new SkiaSharp.SKColor(255, 255, 255));
        // Inside, the hole is the piece darkened: the picture under the piece is what the piece shows.
        var inHole = picture.GetPixel(target + 20, top + 20);
        var inPiece = part.GetPixel(20, top + 20);
        (inHole.Red + inHole.Green + inHole.Blue).Should().BeLessThan((inPiece.Red + inPiece.Green + inPiece.Blue) * 3 / 4);
        // Nothing of the piece is drawn above or below it, and the picture outside the hole is untouched (not white, not dark).
        part.GetPixel(20, top - 1).Alpha.Should().Be(0);
        part.GetPixel(20, top + PetitionPuzzle.Body).Alpha.Should().Be(0);
    }

    [Fact]
    public void No_more_puzzles_than_the_capacity_wait_at_once_and_the_expired_ones_make_room()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero));
        var puzzles = new PetitionPuzzles(clock, capacity: 2);

        puzzles.Issue().Should().NotBeNull();
        puzzles.Issue().Should().NotBeNull();
        puzzles.Issue().Should().BeNull("the third has no room");

        clock.Advance(PetitionPuzzle.Lifetime + TimeSpan.FromSeconds(1));

        puzzles.Issue().Should().NotBeNull("the expired ones were forgotten");
    }

    [Fact]
    public async Task The_puzzle_is_limited_per_address_like_the_other_public_calls_but_leaves_room_for_a_signature()
    {
        await using var factory = new PetitionFactory(perMinute: 1);
        var client = factory.Client();

        for (var i = 0; i < 3; i++)
        {
            (await client.GetAsync("/api/v1/public/petitions/puzzle/", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await client.GetAsync("/api/v1/public/petitions/puzzle/", Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Two_requests_at_once_for_the_same_address_make_one_signature_and_both_are_answered()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "ensemble");

        var answers = await Task.WhenAll(Sign(factory, petition.Id), Sign(factory, petition.Id));

        answers.Select(a => a.StatusCode).Should().AllBeEquivalentTo(HttpStatusCode.Accepted);
        (await Stored(factory)).Should().ContainSingle();
    }

    [Fact]
    public async Task The_confirmation_and_the_withdrawal_ask_for_a_new_publication_of_the_count()
    {
        await using var factory = new PetitionFactory();
        var petition = await OpenPetitionAsync(factory, "publie-seul");
        await Sign(factory, petition.Id);

        await ConfirmAsync(factory, factory.Transport.Sent[0]);
        await WaitForPublishedCountAsync(factory, 1);

        var token = WithdrawLink().Match(factory.Transport.Sent[^1].Body).Groups[1].Value;
        await factory.Client().PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token }, Ct);
        await WaitForPublishedCountAsync(factory, 0);
    }

    [Fact]
    public async Task Opening_closing_and_the_paper_list_ask_for_a_new_publication_as_well()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("publie-admin");
        var petition = await OpenPetitionAsync(admin);
        await WaitForPublishedStatusAsync(factory, "open");

        var paper = (await (await admin.PostAsJsonAsync($"/api/v1/petitions/{petition.Id}/signatures", new { firstName = "Fatou", lastName = "Diallo" }, Ct))
            .Content.ReadFromJsonAsync<SignatureDto>(Ct))!;
        await WaitForPublishedCountAsync(factory, 1);

        await admin.DeleteAsync($"/api/v1/petitions/{petition.Id}/signatures/{paper.Id}", Ct);
        await WaitForPublishedCountAsync(factory, 0);

        await PostAsync<PetitionDto>(admin, $"/api/v1/petitions/{petition.Id}/close");
        await WaitForPublishedStatusAsync(factory, "closed");
    }

    [Fact]
    public async Task The_administration_clears_the_signatures_nobody_confirmed_when_it_looks_at_the_petitions()
    {
        await using var factory = new PetitionFactory();
        var admin = await factory.AdminAsync("menage-admin");
        var petition = await OpenPetitionAsync(admin);
        await Sign(factory, petition.Id);
        factory.Clock.Advance(TimeSpan.FromDays(8));

        var listed = (await admin.GetFromJsonAsync<PetitionDto[]>("/api/v1/petitions", Ct))!;

        listed.Single().Pending.Should().Be(0);
        (await Stored(factory)).Should().BeEmpty("a closed petition would otherwise keep them for ever");
    }

    [Fact]
    public async Task The_confirmation_and_the_withdrawal_are_limited_like_the_request_to_sign()
    {
        await using var factory = new PetitionFactory(perMinute: 2);
        await OpenPetitionAsync(factory, "limite-liens");
        var client = factory.Client();

        (await client.PostAsJsonAsync("/api/v1/public/petitions/confirm", new { token = "inconnu-1" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token = "inconnu-2" }, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await client.PostAsJsonAsync("/api/v1/public/petitions/confirm", new { token = "inconnu-3" }, Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await client.PostAsJsonAsync("/api/v1/public/petitions/withdraw", new { token = "inconnu-4" }, Ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    // ---- helpers ----

    private static async Task<HttpResponseMessage> Sign(
        PetitionFactory factory, int id, string firstName = "Marie", string lastName = "Dupont", string email = "marie.dupont@exemple.test", string? place = null)
    {
        var ticket = await SolvePuzzleAsync(factory);
        return await factory.Client().PostAsJsonAsync($"/api/v1/public/petitions/{id}/sign", new { firstName, lastName, email, place, ticket }, Ct);
    }

    /// <summary>Gets a puzzle and slides the piece where the hole is, like a hand: the test knows where it is, a robot does not.</summary>
    private static async Task<string> SolvePuzzleAsync(PetitionFactory factory)
    {
        var puzzle = (await factory.Client().GetFromJsonAsync<PuzzleDto>("/api/v1/public/petitions/puzzle/", Ct))!;
        var answer = await AnswerAsync(factory, puzzle.Id, factory.Services.GetRequiredService<PetitionPuzzles>().TargetOf(puzzle.Id)!.Value);
        answer.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await answer.Content.ReadFromJsonAsync<PuzzleTicketDto>(Ct))!.Ticket;
    }

    private static Task<HttpResponseMessage> AnswerAsync(PetitionFactory factory, string id, int x, int durationMs = 1500, int moves = 12) =>
        factory.Client().PostAsJsonAsync($"/api/v1/public/petitions/puzzle/{id}/answer", new { x, durationMs, moves }, Ct);

    private static Task<HttpResponseMessage> ConfirmAsync(PetitionFactory factory, OutgoingMail mail) =>
        factory.Client().PostAsJsonAsync("/api/v1/public/petitions/confirm", new { token = ConfirmLink().Match(mail.Body).Groups[1].Value }, Ct);

    private static Task<PetitionDto> CreateAsync(HttpClient admin) =>
        PostAsync<PetitionDto>(admin, "/api/v1/petitions", new { title = "Un ascenseur qui marche", text = "Nous demandons sa réparation avant l’hiver." });

    private static async Task<PetitionDto> OpenPetitionAsync(PetitionFactory factory, string userName) =>
        await OpenPetitionAsync(await factory.AdminAsync(userName));

    private static async Task<PetitionDto> OpenPetitionAsync(HttpClient admin)
    {
        var draft = await CreateAsync(admin);
        return await PostAsync<PetitionDto>(admin, $"/api/v1/petitions/{draft.Id}/open");
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string url, object? body = null)
    {
        var response = body is null ? await client.PostAsync(url, null, Ct) : await client.PostAsJsonAsync(url, body, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    /// <summary>Waits for the publication the application asks for by itself (the test calls nothing), then reads the file.</summary>
    private static async Task WaitForPublishedCountAsync(PetitionFactory factory, int signatures) =>
        await WaitForSnapshotAsync(factory, p => p.Count == 0 ? signatures == 0 : p.Single().Signatures == signatures, $"{signatures} signature(s)");

    private static async Task WaitForPublishedStatusAsync(PetitionFactory factory, string status) =>
        await WaitForSnapshotAsync(factory, p => p.Count == 1 && p.Single().Status == status, status);

    private static async Task WaitForSnapshotAsync(PetitionFactory factory, Func<IReadOnlyList<PublicPetition>, bool> isExpected, string what)
    {
        var file = Path.Join(factory.PublishFolder, SnapshotPublisher.SnapshotFile);
        for (var i = 0; i < 200; i++)
        {
            if (File.Exists(file))
            {
                var snapshot = System.Text.Json.JsonSerializer.Deserialize<PublicSnapshot>(
                    await File.ReadAllTextAsync(file, Ct), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
                if (isExpected(snapshot.Petitions))
                {
                    return;
                }
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail($"The snapshot never showed {what}: the publication was not asked for.");
    }

    private static Task<PublicSnapshot> PublishAsync(PetitionFactory factory) =>
        factory.Services.GetRequiredService<SnapshotPublisher>().PublishAsync(Ct);

    private static async Task<List<PetitionSignature>> Stored(PetitionFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AdriaMoDbContext>().PetitionSignatures.AsNoTracking().ToListAsync(Ct);
    }

    private static HttpRequestMessage WithOrigin(HttpMethod method, string url, string origin)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Origin", origin);
        return request;
    }

    private static async Task<HttpResponseMessage> Preflight(PetitionFactory factory, string url, string origin)
    {
        var request = WithOrigin(HttpMethod.Options, url, origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,x-adria-mo");
        return await factory.Client().SendAsync(request, Ct);
    }

    private sealed class FakeMailTransport : IMailTransport
    {
        public List<OutgoingMail> Sent { get; } = [];

        /// <summary>What the server does with the next mails: an exception, as an unreachable or a refusing server would.</summary>
        public Exception? Failure { get; set; }

        public Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
        {
            if (Failure is { } failure)
            {
                throw failure;
            }

            Sent.Add(mail);
            return Task.CompletedTask;
        }
    }

    /// <summary>Thursday 3 December 2026, a mail server set up (or not), and a transport that keeps what it is given.</summary>
    private sealed class PetitionFactory(bool configured = true, int perMinute = 1000, string? origin = null, int mailsPerHour = 1000) : AdriaMoFactory
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero));

        public FakeMailTransport Transport { get; } = new();

        protected override IDictionary<string, string?> Settings
        {
            get
            {
                var settings = new Dictionary<string, string?>
                {
                    ["Petitions:SignaturesPerMinute"] = perMinute.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["Petitions:MailsPerHour"] = mailsPerHour.ToString(System.Globalization.CultureInfo.InvariantCulture),
                };
                if (configured)
                {
                    settings["Mail:Host"] = "smtp.exemple.test";
                    settings["Mail:From"] = "asso@exemple.test";
                    settings["Mail:PublicUrl"] = "https://exemple.test/constats";
                }

                if (origin is not null)
                {
                    settings["Petitions:PublicOrigin"] = origin;
                }

                return settings;
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton<IMailTransport>(Transport);
            });
        }
    }
}
