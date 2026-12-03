using System.Security.Cryptography;
using AdriaMo.Core.Visio;
using Microsoft.AspNetCore.WebUtilities;

namespace AdriaMo.Api.Visio;

/// <summary>Someone in the room, as the others see them.</summary>
/// <param name="PeerId">The identifier of their browser tab in the room.</param>
/// <param name="UserName">Their account.</param>
internal sealed record VisioPeer(string PeerId, string UserName);

/// <summary>A signalling message waiting for a browser.</summary>
/// <param name="Id">Its number: they grow, so a browser says up to which one it has them.</param>
/// <param name="From">The browser that sent it.</param>
/// <param name="Type">The kind: offer, answer or candidate.</param>
/// <param name="Data">What it carries.</param>
internal sealed record VisioSignal(int Id, string From, string Type, string Data);

/// <summary>What a browser gets when it asks for news.</summary>
/// <param name="Peers">Who is in the room now, itself excluded.</param>
/// <param name="Signals">The messages for it since the last it had.</param>
internal sealed record VisioNews(IReadOnlyList<VisioPeer> Peers, IReadOnlyList<VisioSignal> Signals);

/// <summary>What happens to a signalling message.</summary>
internal enum VisioSendResult
{
    /// <summary>It is waiting for its addressee.</summary>
    Sent,

    /// <summary>The sender is not in the room, or is not this account's.</summary>
    UnknownSender,

    /// <summary>The addressee has left.</summary>
    UnknownTarget,
}

/// <summary>
/// The room of the administrators' video calls (spec §16), kept in memory: it is a meeting place, not a record, and a restart
/// empties it. It holds who is in and the signalling messages in transit; the pictures never come here.
/// </summary>
/// <param name="time">The clock.</param>
internal sealed class VisioRoom(TimeProvider time)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Peer> _peers = [];
    private int _lastSignal;

    /// <summary>A browser tab that has joined.</summary>
    private sealed class Peer(string id, string userId, string userName, DateTimeOffset seen)
    {
        public string Id { get; } = id;

        public string UserId { get; } = userId;

        public string UserName { get; } = userName;

        public DateTimeOffset LastSeen { get; set; } = seen;

        public List<VisioSignal> Queue { get; } = [];
    }

    /// <summary>Enters the room.</summary>
    /// <param name="userId">The account.</param>
    /// <param name="userName">The user name shown to the others.</param>
    /// <returns>The identifier of the new browser tab and who was already there, or <c>null</c> when the room is full.</returns>
    public (string PeerId, IReadOnlyList<VisioPeer> Others)? Join(string userId, string userName)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            Purge(now);
            if (_peers.Count >= VisioRules.MaxParticipants)
            {
                return null;
            }

            var others = _peers.Values.Select(p => new VisioPeer(p.Id, p.UserName)).ToArray();
            var peer = new Peer(WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(12)), userId, userName, now);
            _peers[peer.Id] = peer;
            return (peer.Id, others);
        }
    }

    /// <summary>Asks for news; that also tells the room the browser is still there.</summary>
    /// <param name="peerId">The browser tab.</param>
    /// <param name="userId">The account asking: it must be the one that joined.</param>
    /// <param name="after">The last message it already has.</param>
    /// <returns>The news, or <c>null</c> when that browser is not in the room (it left, or was silent too long).</returns>
    public VisioNews? Poll(string peerId, string userId, int after)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            Purge(now);
            if (!_peers.TryGetValue(peerId, out var peer) || peer.UserId != userId)
            {
                return null;
            }

            peer.LastSeen = now;
            peer.Queue.RemoveAll(s => s.Id <= after);
            return new VisioNews(
                _peers.Values.Where(p => p.Id != peerId).Select(p => new VisioPeer(p.Id, p.UserName)).ToArray(),
                peer.Queue.ToArray());
        }
    }

    /// <summary>Hands a signalling message to another browser of the room.</summary>
    /// <param name="peerId">The sender's browser tab.</param>
    /// <param name="userId">The account sending: it must be the one that joined.</param>
    /// <param name="to">The addressee's browser tab.</param>
    /// <param name="type">The kind of message.</param>
    /// <param name="data">What it carries.</param>
    /// <returns>What became of it.</returns>
    public VisioSendResult Send(string peerId, string userId, string to, string type, string data)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            Purge(now);
            if (!_peers.TryGetValue(peerId, out var sender) || sender.UserId != userId)
            {
                return VisioSendResult.UnknownSender;
            }

            sender.LastSeen = now;
            if (to == peerId || !_peers.TryGetValue(to, out var target))
            {
                return VisioSendResult.UnknownTarget;
            }

            target.Queue.Add(new VisioSignal(++_lastSignal, peerId, type, data));
            if (target.Queue.Count > VisioRules.MaxQueuedSignals)
            {
                target.Queue.RemoveRange(0, target.Queue.Count - VisioRules.MaxQueuedSignals);
            }

            return VisioSendResult.Sent;
        }
    }

    /// <summary>Leaves the room.</summary>
    /// <param name="peerId">The browser tab.</param>
    /// <param name="userId">The account: it must be the one that joined.</param>
    public void Leave(string peerId, string userId)
    {
        lock (_gate)
        {
            if (_peers.TryGetValue(peerId, out var peer) && peer.UserId == userId)
            {
                _peers.Remove(peerId);
            }
        }
    }

    /// <summary>Who is in the room now, for a page that is not in it.</summary>
    /// <returns>The user names, one per browser tab.</returns>
    public IReadOnlyList<string> Occupants()
    {
        lock (_gate)
        {
            Purge(time.GetUtcNow());
            return _peers.Values.Select(p => p.UserName).Order(StringComparer.Ordinal).ToArray();
        }
    }

    private void Purge(DateTimeOffset now)
    {
        foreach (var id in _peers.Values.Where(p => !VisioRules.IsPresent(p.LastSeen, now)).Select(p => p.Id).ToArray())
        {
            _peers.Remove(id);
        }
    }
}
