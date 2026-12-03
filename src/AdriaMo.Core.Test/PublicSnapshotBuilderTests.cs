using AdriaMo.Core.Constats;
using AdriaMo.Core.Petitions;
using AdriaMo.Core.Publishing;

namespace AdriaMo.Core.Test;

public sealed class PublicSnapshotBuilderTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 14, 5, 0, TimeSpan.FromHours(1));

    private static readonly PiecePhoto Photo = new("0a1b", "0a1b.jpg", "pub1.jpg", "thumb1.jpg", 1600, 1200);

    [Fact]
    public void Only_public_constats_are_published()
    {
        var snapshot = PublicSnapshotBuilder.Build(
            [ConstatTests.NewConstat(1), ConstatTests.NewConstat(2, isPublic: false)], Now, "Europe/Paris");

        snapshot.Constats.Select(c => c.Number).Should().Equal(1);
        snapshot.Version.Should().Be(1, "petitions are a field added: a page built before them still reads the snapshot");
        snapshot.PublishedAt.Should().Be(Now);
        snapshot.TimeZone.Should().Be("Europe/Paris");
    }

    [Fact]
    public void The_most_recently_changed_constat_comes_first_then_the_highest_number()
    {
        var older = ConstatTests.NewConstat(1);
        var newer = ConstatTests.NewConstat(2);
        var sameAsNewer = ConstatTests.NewConstat(3);
        older.UpdatedAt = Now.AddDays(-2);
        newer.UpdatedAt = Now;
        sameAsNewer.UpdatedAt = Now;

        PublicSnapshotBuilder.Build([older, newer, sameAsNewer], Now, "Europe/Paris")
            .Constats.Select(c => c.Number).Should().Equal(3, 2, 1);
    }

    [Fact]
    public void A_constat_shows_its_label_status_first_observation_and_pieces_oldest_first()
    {
        var constat = ConstatTests.NewConstat(7);
        constat.Location = "Hall bât. B";
        constat.Status = ConstatStatus.ReportedToLandlord;
        constat.Pieces.Add(ConstatTests.NewPiece(Now.AddDays(-1), Now, id: 2, text: "Toujours cassée"));
        constat.Pieces.Add(ConstatTests.NewPiece(Now.AddDays(-5), Now, id: 1, photo: Photo));

        var published = PublicSnapshotBuilder.Build([constat], Now, "Europe/Paris").Constats.Single();

        published.Title.Should().Be("Porte du hall forcée");
        published.Category.Should().Be("Portes et fermetures");
        published.CategoryKey.Should().Be("portes");
        published.Location.Should().Be("Hall bât. B");
        published.Status.Should().Be("reported-to-landlord");
        published.FirstObservedAt.Should().Be(Now.AddDays(-5));
        published.UpdatedAt.Should().Be(constat.UpdatedAt);
        published.Pieces.Should().HaveCount(2);
        published.Pieces[0].Photo.Should().Be(new PublicPhoto("photos/pub1.jpg", "photos/thumb1.jpg", 1600, 1200));
        published.Pieces[0].Text.Should().BeNull();
        published.Pieces[1].Text.Should().Be("Toujours cassée");
        published.Pieces[1].Photo.Should().BeNull();
    }

    [Fact]
    public void Pieces_seen_at_the_same_instant_keep_the_order_they_were_added()
    {
        var constat = ConstatTests.NewConstat();
        constat.Pieces.Add(ConstatTests.NewPiece(Now, Now, id: 9, text: "second"));
        constat.Pieces.Add(ConstatTests.NewPiece(Now, Now, id: 4, text: "first"));

        PublicSnapshotBuilder.Build([constat], Now, "Europe/Paris").Constats.Single()
            .Pieces.Select(p => p.Text).Should().Equal("first", "second");
    }

    [Fact]
    public void An_open_constat_has_the_status_open() =>
        PublicSnapshotBuilder.Build([ConstatTests.NewConstat()], Now, "Europe/Paris").Constats.Single().Status.Should().Be("open");

    [Fact]
    public void An_unknown_category_key_is_shown_as_it_is()
    {
        var constat = ConstatTests.NewConstat();
        constat.Category = "ancienne";

        PublicSnapshotBuilder.Build([constat], Now, "Europe/Paris").Constats.Single().Category.Should().Be("ancienne");
    }

    [Fact]
    public void The_published_files_are_the_photos_of_public_constats_only()
    {
        var shown = ConstatTests.NewConstat(1);
        shown.Pieces.Add(ConstatTests.NewPiece(Now, Now, photo: Photo));
        shown.Pieces.Add(ConstatTests.NewPiece(Now, Now, text: "sans photo"));
        var hidden = ConstatTests.NewConstat(2, isPublic: false);
        hidden.Pieces.Add(ConstatTests.NewPiece(Now, Now, photo: Photo with { PublishedFileName = "secret.jpg", ThumbnailFileName = "secret-t.jpg" }));

        PublicSnapshotBuilder.PublishedFiles([shown, hidden]).Should().BeEquivalentTo(["pub1.jpg", "thumb1.jpg"]);
    }

    [Fact]
    public void A_photo_whose_files_are_missing_is_left_out_but_its_piece_stays()
    {
        var constat = ConstatTests.NewConstat();
        constat.Pieces.Add(ConstatTests.NewPiece(Now, Now, id: 1, photo: Photo, text: "Gond arraché"));
        constat.Pieces.Add(ConstatTests.NewPiece(Now, Now, id: 2, photo: Photo with { PublishedFileName = "ok.jpg", ThumbnailFileName = "ok-t.jpg" }));
        bool Available(PiecePhoto photo) => photo.PublishedFileName == "ok.jpg";

        var pieces = PublicSnapshotBuilder.Build([constat], Now, "Europe/Paris", Available).Constats.Single().Pieces;

        pieces[0].Photo.Should().BeNull();
        pieces[0].Text.Should().Be("Gond arraché");
        pieces[1].Photo!.Src.Should().Be("photos/ok.jpg");
        PublicSnapshotBuilder.PublishedFiles([constat], Available).Should().BeEquivalentTo(["ok.jpg", "ok-t.jpg"]);
    }

    [Fact]
    public void Arguments_are_checked()
    {
        var noConstats = () => PublicSnapshotBuilder.Build(null!, Now, "Europe/Paris");
        var noZone = () => PublicSnapshotBuilder.Build([], Now, " ");
        var noFiles = () => PublicSnapshotBuilder.PublishedFiles(null!);

        noConstats.Should().Throw<ArgumentNullException>();
        noZone.Should().Throw<ArgumentException>();
        noFiles.Should().Throw<ArgumentNullException>();
    }

    private static PetitionState Petition(int id, PetitionStatus status, int signatures, DateTimeOffset? openedAt) =>
        new(id, $"Pétition {id}", "Texte", "f".PadRight(64, 'f'), status, signatures, openedAt, status == PetitionStatus.Closed ? Now : null);

    [Fact]
    public void An_open_or_closed_petition_is_published_with_its_count_and_a_draft_is_not()
    {
        var snapshot = PublicSnapshotBuilder.Build(
            [],
            Now,
            "Europe/Paris",
            petitions:
            [
                Petition(1, PetitionStatus.Closed, 12, Now.AddDays(-30)),
                Petition(2, PetitionStatus.Draft, 0, null),
                Petition(3, PetitionStatus.Open, 7, Now.AddDays(-2)),
            ]);

        snapshot.Petitions.Select(p => (p.Id, p.Status, p.Signatures)).Should().Equal((3, "open", 7), (1, "closed", 12));
        snapshot.Petitions[1].ClosedAt.Should().Be(Now);
    }

    [Fact]
    public void A_snapshot_with_no_petition_has_an_empty_list() =>
        PublicSnapshotBuilder.Build([], Now, "Europe/Paris").Petitions.Should().BeEmpty();

    [Fact]
    public void The_published_petition_has_no_field_that_could_hold_a_name()
    {
        var fields = typeof(PublicPetition).GetProperties().Select(p => p.Name);

        fields.Should().BeEquivalentTo("Id", "Title", "Text", "Fingerprint", "Status", "Signatures", "OpenedAt", "ClosedAt");
    }
}
