using AdriaMo.Api.Accounts;
using AdriaMo.Api.Data;
using AdriaMo.Api.Publishing;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Petitions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Petitions;

/// <summary>
/// The petitions (spec §14). The public part is five calls that need no account: get a puzzle, answer it, ask to sign, confirm, withdraw. Everything
/// else is the administration's.
/// </summary>
internal static class PetitionEndpoints
{
    /// <summary>The name of the rate limit on the public calls.</summary>
    public const string SignLimiter = "petition-sign";

    /// <summary>The name of the rate limit on the puzzle: a signature asks for a puzzle, answers it, and signs.</summary>
    public const string PuzzleLimiter = "petition-puzzle";

    /// <summary>The name of the CORS policy of the public calls, which names the only other site allowed.</summary>
    public const string CorsPolicy = "petitions";

    /// <summary>Maps <c>/public/petitions/*</c> (no account) and <c>/petitions/*</c> (administration).</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <returns>The group, for chaining.</returns>
    public static RouteGroupBuilder MapPetitions(this RouteGroupBuilder api)
    {
        var puzzle = api.MapGroup("/public/petitions/puzzle").RequireRateLimiting(PuzzleLimiter).RequireCors(CorsPolicy);
        puzzle.MapGet("/", NewPuzzle);
        puzzle.MapPost("/{id}/answer", AnswerPuzzle);

        var open = api.MapGroup("/public/petitions").RequireRateLimiting(SignLimiter).RequireCors(CorsPolicy);
        open.MapPost("/{id:int}/sign", SignAsync);
        open.MapPost("/confirm", ConfirmAsync);
        open.MapPost("/withdraw", WithdrawAsync);

        var admin = api.MapGroup("/petitions").RequireAuthorization(AccountsSetup.EditorPolicy);
        admin.MapGet("/", ListAsync);
        admin.MapPost("/", CreateAsync);
        admin.MapPut("/{id:int}", UpdateAsync);
        admin.MapDelete("/{id:int}", DeleteAsync);
        admin.MapPost("/{id:int}/open", OpenAsync);
        admin.MapPost("/{id:int}/close", CloseAsync);
        admin.MapGet("/{id:int}/signatures", SignaturesAsync);
        admin.MapPost("/{id:int}/signatures", AddPaperAsync);
        admin.MapDelete("/{id:int}/signatures/{signatureId:int}", RemoveSignatureAsync);
        admin.MapGet("/{id:int}/report", ReportAsync);
        return api;
    }

    // ---- public ----

    private static Results<Ok<PuzzleDto>, ProblemHttpResult> NewPuzzle(PetitionPuzzles puzzles, HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return puzzles.Issue() is { } puzzle
            ? TypedResults.Ok(puzzle)
            : Problem(StatusCodes.Status503ServiceUnavailable, "Busy", "Beaucoup de personnes signent en ce moment.");
    }

    private static Results<Ok<PuzzleTicketDto>, ProblemHttpResult> AnswerPuzzle(string id, PuzzleAnswer answer, PetitionPuzzles puzzles) =>
        puzzles.Answer(id, answer)
            ? TypedResults.Ok(new PuzzleTicketDto(id))
            : PuzzleRefused();

    private static async Task<Results<Accepted, NotFound, ValidationProblem, ProblemHttpResult>> SignAsync(
        int id,
        SignRequest request,
        PetitionSigning signing,
        PetitionPuzzles puzzles,
        CancellationToken cancellationToken)
    {
        // A field no person sees: only a robot fills it. It is answered like a success, so it learns nothing.
        if (!string.IsNullOrWhiteSpace(request.Website))
        {
            return TypedResults.Accepted((string?)null);
        }

        var check = PetitionRules.CheckSignature(request.FirstName, request.LastName, request.Email, request.Place, emailRequired: true);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors);
        }

        // After the fields: a typo in the address does not cost the signer their puzzle.
        if (!puzzles.Spend(request.Ticket))
        {
            return PuzzleRefused();
        }

        return await signing.RequestAsync(id, check, cancellationToken) switch
        {
            SignOutcome.Accepted => TypedResults.Accepted((string?)null),
            SignOutcome.NotFound => TypedResults.NotFound(),
            SignOutcome.Closed => Problem(StatusCodes.Status409Conflict, "PetitionClosed", "Cette pétition est terminée."),
            SignOutcome.MailUnavailable => Problem(StatusCodes.Status503ServiceUnavailable, "MailUnavailable", "L’envoi de mails n’est pas disponible."),
            SignOutcome.Busy => Problem(StatusCodes.Status503ServiceUnavailable, "Busy", "Beaucoup de personnes signent en ce moment."),
            _ => Problem(StatusCodes.Status502BadGateway, "MailFailed", "Le mail n’a pas pu partir. Réessayez dans un moment."),
        };
    }

    private static async Task<Results<Ok<ConfirmedDto>, NotFound, ProblemHttpResult>> ConfirmAsync(
        TokenRequest request,
        PetitionSigning signing,
        CancellationToken cancellationToken)
    {
        var (outcome, confirmed) = await signing.ConfirmAsync(request.Token, cancellationToken);
        return outcome switch
        {
            ConfirmOutcome.Confirmed => TypedResults.Ok(confirmed!),
            ConfirmOutcome.Closed => Problem(StatusCodes.Status409Conflict, "PetitionClosed", "Cette pétition est terminée."),
            _ => TypedResults.NotFound(),
        };
    }

    private static async Task<Results<Ok<WithdrawnDto>, NotFound>> WithdrawAsync(
        TokenRequest request,
        PetitionSigning signing,
        CancellationToken cancellationToken) =>
        await signing.WithdrawAsync(request.Token, cancellationToken) is { } title
            ? TypedResults.Ok(new WithdrawnDto(title))
            : TypedResults.NotFound();

    // ---- administration ----

    private static async Task<Ok<PetitionDto[]>> ListAsync(
        AdriaMoDbContext db, IOptions<PetitionOptions> options, TimeProvider time, CancellationToken cancellationToken)
    {
        // Opening the list is also the housekeeping of what nobody confirmed (spec §14.4): there is no background job.
        await PetitionRetention.ForgetExpiredAsync(db, time.GetUtcNow(), options.Value.PendingDays, cancellationToken);
        var petitions = await db.Petitions.AsNoTracking().OrderByDescending(p => p.Id).ToListAsync(cancellationToken);
        var counts = await db.PetitionSignatures.AsNoTracking()
            .GroupBy(s => new { s.PetitionId, Confirmed = s.ConfirmedAt != null, s.Source })
            .Select(g => new { g.Key.PetitionId, g.Key.Confirmed, g.Key.Source, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(petitions.Select(p => ToDto(p, counts.Where(c => c.PetitionId == p.Id).ToList() switch
        {
            var mine => new Counts(
                mine.Where(c => c.Confirmed).Sum(c => c.Count),
                mine.Where(c => !c.Confirmed).Sum(c => c.Count),
                mine.Where(c => c.Confirmed && c.Source == SignatureSource.Paper).Sum(c => c.Count)),
        })).ToArray());
    }

    private static async Task<Results<Created<PetitionDto>, ValidationProblem>> CreateAsync(
        PetitionRequest request,
        AdriaMoDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var check = PetitionRules.CheckPetition(request.Title, request.Text);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors);
        }

        var petition = new Petition { Title = request.Title!.Trim(), Text = request.Text!.Trim(), CreatedAt = time.GetUtcNow() };
        db.Petitions.Add(petition);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/v1/petitions/{petition.Id}", ToDto(petition, new Counts(0, 0, 0)));
    }

    private static async Task<Results<Ok<PetitionDto>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        int id,
        PetitionRequest request,
        AdriaMoDbContext db,
        CancellationToken cancellationToken)
    {
        var check = PetitionRules.CheckPetition(request.Title, request.Text);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors);
        }

        var petition = await db.Petitions.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (petition is null)
        {
            return TypedResults.NotFound();
        }

        if (petition.Status != PetitionStatus.Draft)
        {
            // What people signed does not change: that is what the fingerprint in their receipt means.
            return Problem(StatusCodes.Status409Conflict, "TextFrozen", "Le texte d’une pétition ouverte ne change plus.");
        }

        petition.Title = request.Title!.Trim();
        petition.Text = request.Text!.Trim();
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToDto(petition, new Counts(0, 0, 0)));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteAsync(int id, AdriaMoDbContext db, CancellationToken cancellationToken)
    {
        var petition = await db.Petitions.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (petition is null)
        {
            return TypedResults.NotFound();
        }

        if (petition.Status != PetitionStatus.Draft)
        {
            return Problem(StatusCodes.Status409Conflict, "NotADraft", "Seule une pétition qui n’est pas ouverte peut être supprimée.");
        }

        db.Petitions.Remove(petition);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static Task<Results<Ok<PetitionDto>, NotFound, ProblemHttpResult>> OpenAsync(
        int id, AdriaMoDbContext db, PublishQueue queue, TimeProvider time, CancellationToken cancellationToken) =>
        MoveAsync(id, PetitionStatus.Open, db, queue, time, cancellationToken);

    private static Task<Results<Ok<PetitionDto>, NotFound, ProblemHttpResult>> CloseAsync(
        int id, AdriaMoDbContext db, PublishQueue queue, TimeProvider time, CancellationToken cancellationToken) =>
        MoveAsync(id, PetitionStatus.Closed, db, queue, time, cancellationToken);

    private static async Task<Results<Ok<PetitionDto>, NotFound, ProblemHttpResult>> MoveAsync(
        int id,
        PetitionStatus to,
        AdriaMoDbContext db,
        PublishQueue queue,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var petition = await db.Petitions.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (petition is null)
        {
            return TypedResults.NotFound();
        }

        if (!PetitionRules.CanMove(petition.Status, to))
        {
            return Problem(StatusCodes.Status409Conflict, "WrongStatus", "Cette pétition ne peut pas passer à cet état.");
        }

        var now = time.GetUtcNow();
        if (to == PetitionStatus.Open)
        {
            petition.Fingerprint = PetitionRules.TextFingerprint(petition.Title, petition.Text);
            petition.OpenedAt = now;
        }
        else
        {
            petition.ClosedAt = now;
        }

        petition.Status = to;
        await db.SaveChangesAsync(cancellationToken);
        queue.Request();
        return TypedResults.Ok(ToDto(petition, await CountsAsync(db, id, cancellationToken)));
    }

    private static async Task<Results<Ok<SignatureDto[]>, NotFound>> SignaturesAsync(int id, AdriaMoDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Petitions.AnyAsync(p => p.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var rows = await db.PetitionSignatures.AsNoTracking().Where(s => s.PetitionId == id).OrderBy(s => s.Id).ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(ToDto).ToArray());
    }

    private static async Task<Results<Created<SignatureDto>, NotFound, ValidationProblem, ProblemHttpResult>> AddPaperAsync(
        int id,
        PaperRequest request,
        AdriaMoDbContext db,
        PublishQueue queue,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var petition = await db.Petitions.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (petition is null)
        {
            return TypedResults.NotFound();
        }

        if (petition.Status != PetitionStatus.Open)
        {
            return Problem(StatusCodes.Status409Conflict, "NotOpen", "On ne peut ajouter une signature qu’à une pétition ouverte.");
        }

        var check = PetitionRules.CheckSignature(request.FirstName, request.LastName, null, request.Place, emailRequired: false);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors);
        }

        var now = time.GetUtcNow();
        var signature = new PetitionSignature
        {
            PetitionId = id,
            FirstName = check.FirstName,
            LastName = check.LastName,
            Place = check.Place,
            Source = SignatureSource.Paper,
            CreatedAt = now,
            ConfirmedAt = now,
        };
        db.PetitionSignatures.Add(signature);
        await db.SaveChangesAsync(cancellationToken);
        queue.Request();
        return TypedResults.Created($"/api/v1/petitions/{id}/signatures/{signature.Id}", ToDto(signature));
    }

    private static async Task<Results<NoContent, NotFound>> RemoveSignatureAsync(
        int id, int signatureId, AdriaMoDbContext db, PublishQueue queue, CancellationToken cancellationToken)
    {
        var signature = await db.PetitionSignatures.FirstOrDefaultAsync(s => s.Id == signatureId && s.PetitionId == id, cancellationToken);
        if (signature is null)
        {
            return TypedResults.NotFound();
        }

        db.PetitionSignatures.Remove(signature);
        await db.SaveChangesAsync(cancellationToken);
        queue.Request();
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<ReportDto>, NotFound, ProblemHttpResult>> ReportAsync(
        int id, AdriaMoDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var petition = await db.Petitions.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (petition is null)
        {
            return TypedResults.NotFound();
        }

        if (petition.Status == PetitionStatus.Draft)
        {
            return Problem(StatusCodes.Status409Conflict, "NotOpen", "Une pétition qui n’est pas ouverte n’a pas de liste.");
        }

        var confirmed = await db.PetitionSignatures.AsNoTracking()
            .Where(s => s.PetitionId == id && s.ConfirmedAt != null)
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken);
        var lines = confirmed.Select(s => new SignedLine(s.Reference, s.FirstName, s.LastName, s.ConfirmedAt!.Value, s.Source == SignatureSource.Paper)).ToList();
        var signatures = confirmed.Select(ToDto).ToArray();
        return TypedResults.Ok(new ReportDto(
            ToDto(petition, new Counts(confirmed.Count, 0, confirmed.Count(s => s.Source == SignatureSource.Paper))),
            signatures,
            PetitionRules.ListFingerprint(petition.Fingerprint, lines),
            time.GetUtcNow()));
    }

    // ---- helpers ----

    private static async Task<Counts> CountsAsync(AdriaMoDbContext db, int id, CancellationToken cancellationToken)
    {
        var rows = await db.PetitionSignatures.AsNoTracking().Where(s => s.PetitionId == id).Select(s => new { Confirmed = s.ConfirmedAt != null, s.Source }).ToListAsync(cancellationToken);
        return new Counts(rows.Count(r => r.Confirmed), rows.Count(r => !r.Confirmed), rows.Count(r => r.Confirmed && r.Source == SignatureSource.Paper));
    }

    private static ProblemHttpResult PuzzleRefused() => Problem(StatusCodes.Status400BadRequest, "Puzzle", "Le puzzle n’est pas réussi.");

    private static ProblemHttpResult Problem(int status, string code, string detail) =>
        TypedResults.Problem(detail: detail, statusCode: status, extensions: new Dictionary<string, object?> { ["errors"] = new Dictionary<string, string[]> { [""] = [code] } });

    private static PetitionDto ToDto(Petition p, Counts counts) => new(
        p.Id, p.Title, p.Text, PetitionStatusKey(p.Status), p.Fingerprint, p.CreatedAt, p.OpenedAt, p.ClosedAt, counts.Confirmed, counts.Pending, counts.Paper);

    private static SignatureDto ToDto(PetitionSignature s) => new(
        s.Id, s.Reference, s.FirstName, s.LastName, s.Place, s.Email, s.Source == SignatureSource.Paper ? "paper" : "web", s.CreatedAt, s.ConfirmedAt);

    private static string PetitionStatusKey(PetitionStatus status) => status switch
    {
        PetitionStatus.Draft => "draft",
        PetitionStatus.Open => "open",
        _ => "closed",
    };

    private readonly record struct Counts(int Confirmed, int Pending, int Paper);
}

/// <summary>What the public page sends to sign.</summary>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="Email">The address.</param>
/// <param name="Place">Where the signer lives in the building, or empty.</param>
/// <param name="Website">A field a person does not see: a robot fills it.</param>
/// <param name="Ticket">The proof that the puzzle was solved.</param>
internal sealed record SignRequest(string? FirstName, string? LastName, string? Email, string? Place, string? Website, string? Ticket);

/// <summary>The secret of the link of a mail.</summary>
/// <param name="Token">The token.</param>
internal sealed record TokenRequest(string? Token);

/// <summary>A petition as an administrator writes it.</summary>
/// <param name="Title">The title.</param>
/// <param name="Text">The text.</param>
internal sealed record PetitionRequest(string? Title, string? Text);

/// <summary>A signature collected on paper.</summary>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="Place">Where the signer lives, or empty.</param>
internal sealed record PaperRequest(string? FirstName, string? LastName, string? Place);

/// <summary>A petition for the administration.</summary>
/// <param name="Id">Its number.</param>
/// <param name="Title">Its title.</param>
/// <param name="Text">Its text.</param>
/// <param name="Status">"draft", "open" or "closed".</param>
/// <param name="Fingerprint">The fingerprint of the text, empty while it is a draft.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="OpenedAt">When it opened.</param>
/// <param name="ClosedAt">When it closed.</param>
/// <param name="Confirmed">The confirmed signatures.</param>
/// <param name="Pending">The signatures waiting for their mail to be confirmed.</param>
/// <param name="Paper">How many of the confirmed ones come from paper.</param>
internal sealed record PetitionDto(
    int Id,
    string Title,
    string Text,
    string Status,
    string Fingerprint,
    DateTimeOffset CreatedAt,
    DateTimeOffset? OpenedAt,
    DateTimeOffset? ClosedAt,
    int Confirmed,
    int Pending,
    int Paper);

/// <summary>A signature for the administration.</summary>
/// <param name="Id">Its identifier.</param>
/// <param name="Reference">Its reference.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="Place">Where the signer lives, or <c>null</c>.</param>
/// <param name="Email">The address, or <c>null</c> for a paper signature.</param>
/// <param name="Source">"web" or "paper".</param>
/// <param name="CreatedAt">When it was asked or entered.</param>
/// <param name="ConfirmedAt">When it was confirmed; <c>null</c> while it waits.</param>
internal sealed record SignatureDto(
    int Id,
    string Reference,
    string FirstName,
    string LastName,
    string? Place,
    string? Email,
    string Source,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ConfirmedAt);

/// <summary>The list to hand over.</summary>
/// <param name="Petition">The petition.</param>
/// <param name="Signatures">The confirmed signatures.</param>
/// <param name="ListFingerprint">The fingerprint of the list.</param>
/// <param name="GeneratedAt">When the list was made.</param>
internal sealed record ReportDto(PetitionDto Petition, SignatureDto[] Signatures, string ListFingerprint, DateTimeOffset GeneratedAt);

/// <summary>What a signer sees once confirmed.</summary>
/// <param name="PetitionTitle">The petition.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="Reference">The reference.</param>
/// <param name="ConfirmedAt">When.</param>
/// <param name="ReceiptSent">Whether the receipt mail left.</param>
internal sealed record ConfirmedDto(string PetitionTitle, string FirstName, string LastName, string Reference, DateTimeOffset ConfirmedAt, bool ReceiptSent);

/// <summary>What a signer sees once they have withdrawn.</summary>
/// <param name="PetitionTitle">The petition.</param>
internal sealed record WithdrawnDto(string PetitionTitle);
