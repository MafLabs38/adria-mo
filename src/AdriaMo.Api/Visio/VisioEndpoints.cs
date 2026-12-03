using AdriaMo.Api.Accounts;
using AdriaMo.Api.Data;
using AdriaMo.Api.Mails;
using AdriaMo.Api.Settings;
using AdriaMo.Core.Visio;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AdriaMo.Api.Visio;

/// <summary>One ICE server the browsers use to find a route to each other.</summary>
/// <param name="Urls">Its addresses.</param>
/// <param name="UserName">The login, for a relay.</param>
/// <param name="Credential">The password, for a relay.</param>
internal sealed record VisioIceServer(string[] Urls, string? UserName, string? Credential);

/// <summary>What a browser needs to start a call.</summary>
/// <param name="IceServers">The STUN and TURN servers, possibly none.</param>
/// <param name="MaxParticipants">The most people in the room.</param>
/// <param name="Occupants">Who is in the room now.</param>
internal sealed record VisioConfig(IReadOnlyList<VisioIceServer> IceServers, int MaxParticipants, IReadOnlyList<string> Occupants);

/// <summary>The answer to joining.</summary>
/// <param name="PeerId">The identifier of this browser tab in the room.</param>
/// <param name="Peers">Who was already there.</param>
internal sealed record VisioJoined(string PeerId, IReadOnlyList<VisioPeer> Peers);

/// <summary>A signalling message to send.</summary>
/// <param name="To">The addressee's browser tab.</param>
/// <param name="Type">The kind: offer, answer or candidate.</param>
/// <param name="Data">What it carries.</param>
internal sealed record VisioSignalRequest(string? To, string? Type, string? Data);

/// <summary>The video room of the administrators (spec §16): who is in, and the messages two browsers use to link up.</summary>
internal static class VisioEndpoints
{
    /// <summary>Maps <c>/visio/*</c>.</summary>
    /// <param name="api">The <c>/api/v1</c> group.</param>
    /// <returns>The group, for chaining.</returns>
    public static RouteGroupBuilder MapVisio(this RouteGroupBuilder api)
    {
        var visio = api.MapGroup("/visio").RequireAuthorization(AccountsSetup.EditorPolicy);
        visio.MapGet("/config", ConfigAsync);
        visio.MapPost("/peers", Join);
        visio.MapGet("/peers/{peerId}", Poll);
        visio.MapPost("/peers/{peerId}/signals", Send);
        visio.MapDelete("/peers/{peerId}", Leave);
        return api;
    }

    private static async Task<Ok<VisioConfig>> ConfigAsync(IOptions<VisioOptions> options, VisioRoom room, CancellationToken cancellationToken)
    {
        var visio = options.Value;
        var servers = new List<VisioIceServer>();
        if (visio.Stun().Count > 0)
        {
            servers.Add(new VisioIceServer([.. visio.Stun()], null, null));
        }

        if (visio.Turn().Count > 0)
        {
            var password = await SmtpMailTransport.ReadPasswordAsync(visio.TurnPasswordFile!, cancellationToken);
            servers.Add(new VisioIceServer([.. visio.Turn()], visio.TurnUserName, password));
        }

        return TypedResults.Ok(new VisioConfig(servers, VisioRules.MaxParticipants, room.Occupants()));
    }

    private static Results<Ok<VisioJoined>, Conflict<string>> Join(HttpContext http, UserManager<AdriaMoUser> users, VisioRoom room)
    {
        var joined = room.Join(users.GetUserId(http.User)!, http.User.Identity?.Name ?? "");
        return joined is { } entered
            ? TypedResults.Ok(new VisioJoined(entered.PeerId, entered.Others))
            : TypedResults.Conflict("Full");
    }

    private static Results<Ok<VisioNews>, NotFound> Poll(string peerId, int? after, HttpContext http, UserManager<AdriaMoUser> users, VisioRoom room) =>
        room.Poll(peerId, users.GetUserId(http.User)!, after ?? 0) is { } news ? TypedResults.Ok(news) : TypedResults.NotFound();

    private static Results<NoContent, NotFound, ValidationProblem> Send(
        string peerId,
        VisioSignalRequest request,
        HttpContext http,
        UserManager<AdriaMoUser> users,
        VisioRoom room)
    {
        var check = VisioRules.CheckSignal(request.Type, request.Data);
        if (check.Count > 0)
        {
            return TypedResults.ValidationProblem(check.ToDictionary(e => e.Key, e => e.Value));
        }

        var result = room.Send(peerId, users.GetUserId(http.User)!, request.To ?? "", request.Type!, request.Data!);
        return result == VisioSendResult.Sent ? TypedResults.NoContent() : TypedResults.NotFound();
    }

    private static NoContent Leave(string peerId, HttpContext http, UserManager<AdriaMoUser> users, VisioRoom room)
    {
        room.Leave(peerId, users.GetUserId(http.User)!);
        return TypedResults.NoContent();
    }
}
