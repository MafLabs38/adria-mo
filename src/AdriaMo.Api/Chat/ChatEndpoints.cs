using AdriaMo.Api.Accounts;
using AdriaMo.Api.Data;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Chat;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Chat;

/// <summary>A message of the thread, as the page shows it.</summary>
/// <param name="Id">The identifier; a bigger one is a newer message.</param>
/// <param name="Author">The user name of the author.</param>
/// <param name="Text">The text.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="Mine">Whether the reader wrote it.</param>
internal sealed record ChatMessageDto(int Id, string Author, string Text, DateTimeOffset CreatedAt, bool Mine);

/// <summary>What the reader has not read yet.</summary>
/// <param name="Unread">How many messages of the others they have not read.</param>
/// <param name="LastReadMessageId">The last message they read.</param>
internal sealed record ChatState(int Unread, int LastReadMessageId);

/// <summary>The reminder settings of the reader, and what the server can do about them.</summary>
/// <param name="ReminderMinutes">After how many minutes without reading a mail is sent, or <c>null</c> for never.</param>
/// <param name="Email">The address the reminder goes to, or <c>null</c>.</param>
/// <param name="MailAvailable">Whether the server can send mail at all.</param>
/// <param name="Delays">The delays that may be chosen, in minutes.</param>
/// <param name="ReminderError">Why the last reminder did not leave, or <c>null</c> when it left or none was tried.</param>
internal sealed record ChatSettings(int? ReminderMinutes, string? Email, bool MailAvailable, IReadOnlyList<int> Delays, string? ReminderError);

/// <summary>A message to send.</summary>
/// <param name="Text">The text.</param>
internal sealed record ChatMessageRequest(string? Text);

/// <summary>The messages the reader has seen.</summary>
/// <param name="UpTo">The last message they saw.</param>
internal sealed record ChatReadRequest(int UpTo);

/// <summary>The new reminder settings.</summary>
/// <param name="ReminderMinutes">The delay, or <c>null</c> for never.</param>
/// <param name="Email">The address to write to.</param>
internal sealed record ChatSettingsRequest(int? ReminderMinutes, string? Email);

/// <summary>The messaging between administrators (spec §15): one thread for all of them, a read marker for each.</summary>
internal static class ChatEndpoints
{
    /// <summary>The most messages one call returns.</summary>
    public const int PageSize = 200;

    /// <summary>Maps <c>/chat/*</c>.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <returns>The group, for chaining.</returns>
    public static RouteGroupBuilder MapChat(this RouteGroupBuilder api)
    {
        var chat = api.MapGroup("/chat").RequireAuthorization(AccountsSetup.EditorPolicy);
        chat.MapGet("/messages", ListAsync);
        chat.MapPost("/messages", PostAsync);
        chat.MapGet("/state", StateAsync);
        chat.MapPost("/read", ReadAsync);
        chat.MapGet("/settings", SettingsAsync);
        chat.MapPut("/settings", SaveSettingsAsync);
        return api;
    }

    private static async Task<Ok<ChatMessageDto[]>> ListAsync(
        int? after,
        HttpContext http,
        UserManager<AdriaMoUser> users,
        AdriaMoDbContext db,
        CancellationToken cancellationToken)
    {
        var me = users.GetUserId(http.User)!;
        var messages = from m in db.ChatMessages.AsNoTracking()
                       join u in db.Users on m.AuthorId equals u.Id
                       select new { m.Id, u.UserName, m.AuthorId, m.Text, m.CreatedAt };
        var rows = after is > 0
            ? await messages.Where(m => m.Id > after).OrderBy(m => m.Id).Take(PageSize).ToListAsync(cancellationToken)
            : (await messages.OrderByDescending(m => m.Id).Take(PageSize).ToListAsync(cancellationToken)).AsEnumerable().Reverse().ToList();
        return TypedResults.Ok(rows.Select(m => new ChatMessageDto(m.Id, m.UserName ?? "", m.Text, m.CreatedAt, m.AuthorId == me)).ToArray());
    }

    private static async Task<Results<Created<ChatMessageDto>, ValidationProblem>> PostAsync(
        ChatMessageRequest request,
        HttpContext http,
        UserManager<AdriaMoUser> users,
        AdriaMoDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var check = ChatRules.CheckMessage(request.Text);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors.ToDictionary(e => e.Key, e => e.Value));
        }

        var me = users.GetUserId(http.User)!;
        var message = new ChatMessage { AuthorId = me, Text = check.Text, CreatedAt = time.GetUtcNow() };
        db.ChatMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken);

        // Writing is reading: whatever came before has been seen by whoever answers.
        var member = await MemberAsync(db, me, cancellationToken);
        member.LastReadMessageId = message.Id;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created((string?)null, new ChatMessageDto(message.Id, http.User.Identity?.Name ?? "", message.Text, message.CreatedAt, true));
    }

    private static async Task<Ok<ChatState>> StateAsync(HttpContext http, UserManager<AdriaMoUser> users, AdriaMoDbContext db, CancellationToken cancellationToken)
    {
        var me = users.GetUserId(http.User)!;
        var lastRead = await db.ChatMembers.AsNoTracking().Where(m => m.UserId == me).Select(m => m.LastReadMessageId).FirstOrDefaultAsync(cancellationToken);
        var unread = await db.ChatMessages.CountAsync(m => m.Id > lastRead && m.AuthorId != me, cancellationToken);
        return TypedResults.Ok(new ChatState(unread, lastRead));
    }

    private static async Task<NoContent> ReadAsync(ChatReadRequest request, HttpContext http, UserManager<AdriaMoUser> users, AdriaMoDbContext db, CancellationToken cancellationToken)
    {
        var me = users.GetUserId(http.User)!;
        var newest = await db.ChatMessages.MaxAsync(m => (int?)m.Id, cancellationToken) ?? 0;
        var member = await MemberAsync(db, me, cancellationToken);
        // Never backwards, and never past the last message that exists.
        member.LastReadMessageId = Math.Max(member.LastReadMessageId, Math.Min(request.UpTo, newest));
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<ChatSettings>> SettingsAsync(
        HttpContext http,
        UserManager<AdriaMoUser> users,
        AdriaMoDbContext db,
        IOptions<MailOptions> mail,
        CancellationToken cancellationToken)
    {
        var me = users.GetUserId(http.User)!;
        var member = await db.ChatMembers.AsNoTracking().FirstOrDefaultAsync(m => m.UserId == me, cancellationToken);
        return TypedResults.Ok(SettingsOf(member, mail.Value));
    }

    private static async Task<Results<Ok<ChatSettings>, ValidationProblem>> SaveSettingsAsync(
        ChatSettingsRequest request,
        HttpContext http,
        UserManager<AdriaMoUser> users,
        AdriaMoDbContext db,
        IOptions<MailOptions> mail,
        CancellationToken cancellationToken)
    {
        var check = ChatRules.CheckReminder(request.ReminderMinutes, request.Email);
        if (check.Errors.Count > 0)
        {
            return TypedResults.ValidationProblem(check.Errors.ToDictionary(e => e.Key, e => e.Value));
        }

        var member = await MemberAsync(db, users.GetUserId(http.User)!, cancellationToken);
        var addressChanged = member.ReminderEmail != check.Email;
        if (addressChanged || member.ReminderMinutes != check.Minutes)
        {
            // What the administrator changed answers the failure shown; a corrected address is tried for the messages that wait.
            member.ReminderError = null;
        }

        if (addressChanged)
        {
            member.LastRemindedAt = null;
        }

        member.ReminderMinutes = check.Minutes;
        member.ReminderEmail = check.Email;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(SettingsOf(member, mail.Value));
    }

    private static ChatSettings SettingsOf(ChatMember? member, MailOptions mail) =>
        new(member?.ReminderMinutes, member?.ReminderEmail, mail.IsConfigured, ChatRules.ReminderDelays, member?.ReminderError);

    /// <summary>The row of an administrator, created the first time they use the thread.</summary>
    private static async Task<ChatMember> MemberAsync(AdriaMoDbContext db, string userId, CancellationToken cancellationToken)
    {
        var member = await db.ChatMembers.FirstOrDefaultAsync(m => m.UserId == userId, cancellationToken);
        if (member is null)
        {
            member = new ChatMember { UserId = userId };
            db.ChatMembers.Add(member);
        }

        return member;
    }
}
