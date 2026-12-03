using AdriaMo.Core.Constats;
using AdriaMo.Core.Mails;

namespace AdriaMo.Core.Test;

public sealed class MailDigestTests
{
    private const string Paris = "Europe/Paris";

    private static readonly DateTimeOffset Now = new(2026, 12, 3, 8, 0, 0, TimeSpan.FromHours(1));

    private static int _photoNumber;

    private static PiecePhoto NewPhoto()
    {
        var n = ++_photoNumber;
        return new PiecePhoto($"sha{n}", $"o{n}.jpg", $"pub{n}.jpg", $"th{n}.jpg", 1600, 1200);
    }

    private static PiecePhoto NamedPhoto(int number) => new($"sha{number}", $"o{number}.jpg", $"pub-{number}.jpg", $"th-{number}.jpg", 1600, 1200);

    private static Constat Constat(int id, string title, DateTimeOffset created, string? location = null, ConstatStatus status = ConstatStatus.Open, bool isPublic = true)
    {
        var constat = ConstatTests.NewConstat(id, isPublic);
        constat.Title = title;
        constat.Location = location;
        constat.CreatedAt = created;
        constat.Status = status;
        return constat;
    }

    private static DigestRequest Request(DateTimeOffset? since = null, string? url = "https://exemple.test/constats", int maxPhotos = 10, long maxBytes = 1_000, Func<PiecePhoto, long?>? sizeOf = null) =>
        new(since, Now, Paris, url, maxPhotos, maxBytes, sizeOf ?? (_ => 100));

    [Fact]
    public void The_variables_are_exactly_the_ones_a_template_may_use()
    {
        var content = MailDigest.Build([], Request());

        content.Values.Keys.Should().BeEquivalentTo(MailText.Placeholders);
        content.Values["date"].Should().Be("jeudi 3 décembre 2026");
        content.Values["nouveauxConstats"].Should().Be("(aucun)");
        content.Values["constatsOuverts"].Should().Be("(aucun)");
        content.Values["nombreNouveaux"].Should().Be("0");
        content.ConstatIds.Should().BeEmpty();
        content.Attachments.Should().BeEmpty();
    }

    [Fact]
    public void A_routine_that_never_sent_calls_every_constat_new()
    {
        var content = MailDigest.Build([Constat(1, "Porte", Now.AddDays(-90)), Constat(2, "Ampoule", Now.AddDays(-3))], Request(since: null));

        content.Values["nombreNouveaux"].Should().Be("2");
    }

    [Fact]
    public void Only_constats_created_after_the_last_send_are_new()
    {
        var constats = new[] { Constat(1, "Porte", Now.AddDays(-9)), Constat(2, "Ampoule", Now.AddDays(-2)) };

        var content = MailDigest.Build(constats, Request(since: Now.AddDays(-7)));

        content.Values["nombreNouveaux"].Should().Be("1");
        content.Values["nouveauxConstats"].Should().Contain("n° 2 : Ampoule").And.NotContain("Porte");
    }

    [Fact]
    public void A_line_shows_the_number_title_location_and_the_public_link()
    {
        var content = MailDigest.Build([Constat(12, "Porte du hall forcée", Now.AddDays(-1), location: "Hall B")], Request(since: Now.AddDays(-7)));

        content.Values["nouveauxConstats"].Should().Be("- n° 12 : Porte du hall forcée (Hall B)\n  https://exemple.test/constats/constat/?n=12");
    }

    [Fact]
    public void Without_a_public_address_the_lines_carry_no_link()
    {
        var content = MailDigest.Build([Constat(12, "Porte", Now.AddDays(-1))], Request(url: null));

        content.Values["nouveauxConstats"].Should().Be("- n° 12 : Porte");
        content.Values["lienPublic"].Should().BeEmpty();
    }

    [Fact]
    public void Open_constats_come_oldest_first_with_their_age_in_calendar_days_of_the_building()
    {
        var recent = Constat(1, "Récent", Now.AddDays(-2));
        var old = Constat(2, "Ancien", Now.AddDays(-94));
        var resolved = Constat(3, "Réparé", Now.AddDays(-50), status: ConstatStatus.Resolved);
        var closed = Constat(4, "Clos", Now.AddDays(-50), status: ConstatStatus.Closed);
        var reopened = Constat(5, "Revenu", Now.AddDays(-10), status: ConstatStatus.Reopened);

        var content = MailDigest.Build([recent, old, resolved, closed, reopened], Request(since: Now));

        content.Values["nombreOuverts"].Should().Be("3");
        var lines = content.Values["constatsOuverts"].Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToArray();
        lines.Should().HaveCount(3);
        lines[0].Should().Contain("Ancien").And.Contain("ouvert depuis 94 jours");
        lines[1].Should().Contain("Revenu").And.Contain("ouvert depuis 10 jours");
        lines[2].Should().Contain("Récent").And.Contain("ouvert depuis 2 jours");
    }

    [Fact]
    public void The_age_counts_days_of_the_building_and_not_of_utc()
    {
        // 23:30 UTC on 2 December is 00:30 on 3 December in Paris: the same day as the mail, so open "aujourd'hui".
        var constat = Constat(1, "Porte", new DateTimeOffset(2026, 12, 2, 23, 30, 0, TimeSpan.Zero));

        MailDigest.Build([constat], Request()).Values["constatsOuverts"].Should().Contain("ouvert aujourd'hui");
    }

    [Fact]
    public void A_constat_the_administrator_keeps_private_is_nowhere_in_the_mail()
    {
        var secret = Constat(7, "Secret", Now.AddDays(-1), isPublic: false);
        secret.Pieces.Add(ConstatTests.NewPiece(null, Now.AddHours(-1), id: 1, photo: NewPhoto()));

        var content = MailDigest.Build([secret], Request());

        content.Values["nombreNouveaux"].Should().Be("0");
        content.Values["nombreOuverts"].Should().Be("0");
        content.ConstatIds.Should().BeEmpty();
        content.Attachments.Should().BeEmpty();
    }

    [Fact]
    public void New_photos_are_attached_oldest_first_and_older_ones_are_not()
    {
        var constat = Constat(1, "Porte", Now.AddDays(-30));
        var old = NewPhoto();
        var first = NewPhoto();
        var second = NewPhoto();
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-20), id: 1, photo: old));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-1), id: 3, photo: second));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-2), id: 2, photo: first));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-2), id: 4, text: "un texte, pas de photo"));

        var content = MailDigest.Build([constat], Request(since: Now.AddDays(-7)));

        content.Attachments.Select(a => a.Photo).Should().Equal(first, second);
        content.Values["photosJointes"].Should().Be("2");
        content.Values["photosRestees"].Should().Be("0");
    }

    [Fact]
    public void Photos_beyond_the_count_limit_are_counted_as_left_out()
    {
        var constat = Constat(1, "Porte", Now.AddDays(-30));
        for (var i = 1; i <= 4; i++)
        {
            constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-i), id: i, photo: NamedPhoto(5 - i)));
        }

        var content = MailDigest.Build([constat], Request(maxPhotos: 3));

        content.Attachments.Select(a => a.Photo.PublishedFileName).Should().Equal("pub-2.jpg", "pub-3.jpg", "pub-4.jpg");
        content.Values["photosRestees"].Should().Be("1", "the oldest is the one left out");
        content.PhotosLeftOut.Should().Be(1);
    }

    [Fact]
    public void Photos_beyond_the_weight_limit_are_counted_as_left_out_and_a_smaller_one_after_them_still_fits()
    {
        var constat = Constat(1, "Porte", Now.AddDays(-30));
        var big = NewPhoto();
        var small = NewPhoto();
        var heavy = NewPhoto();
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-4), id: 1, photo: big));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-3), id: 2, photo: heavy));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-2), id: 3, photo: small));
        long? SizeOf(PiecePhoto photo) => photo == heavy ? 900 : photo == big ? 600 : 100;

        var content = MailDigest.Build([constat], Request(maxBytes: 800, sizeOf: SizeOf));

        content.Attachments.Select(a => a.Photo).Should().Equal(big, small);
        content.Values["photosRestees"].Should().Be("1");
    }

    [Fact]
    public void A_photo_whose_file_is_missing_is_ignored_and_not_counted()
    {
        var constat = Constat(1, "Porte", Now.AddDays(-30));
        var missing = NewPhoto();
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-2), id: 1, photo: missing));

        var content = MailDigest.Build([constat], Request(sizeOf: _ => null));

        content.Attachments.Should().BeEmpty();
        content.Values["photosRestees"].Should().Be("0");
    }

    [Fact]
    public void The_constats_the_mail_speaks_of_are_listed_once_in_ascending_order()
    {
        var withPhoto = Constat(9, "Photographié", Now.AddDays(-40), status: ConstatStatus.Resolved);
        withPhoto.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-1), id: 1, photo: NewPhoto()));
        var open = Constat(3, "Ouvert", Now.AddDays(-30));
        var fresh = Constat(5, "Neuf", Now.AddDays(-1));

        var content = MailDigest.Build([withPhoto, open, fresh], Request(since: Now.AddDays(-7)));

        content.ConstatIds.Should().Equal(3, 5, 9);
    }

    [Fact]
    public void An_attachment_is_named_after_its_constat_and_its_place_among_the_photos_of_that_constat()
    {
        var constat = Constat(12, "Porte", Now.AddDays(-30));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-20), id: 1, photo: NewPhoto()));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-19), id: 2, text: "un texte"));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-2), id: 3, photo: NewPhoto()));

        // The first photo was sent before: the new one is still the second of its constat, not "the first of this mail".
        var content = MailDigest.Build([constat], Request(since: Now.AddDays(-7)));

        content.Attachments.Should().ContainSingle().Which.FileName.Should().Be("constat-12-2.jpg");
    }

    [Fact]
    public void Attachments_are_in_order_of_date_whatever_the_order_they_were_picked_in()
    {
        var constat = Constat(1, "Porte", Now.AddDays(-30));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-1), id: 2, photo: NamedPhoto(2)));
        constat.Pieces.Add(ConstatTests.NewPiece(null, Now.AddDays(-3), id: 1, photo: NamedPhoto(1)));

        MailDigest.Build([constat], Request()).Attachments.Select(a => a.FileName).Should().Equal("constat-1-1.jpg", "constat-1-2.jpg");
    }
}
