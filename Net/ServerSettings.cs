using System;
using System.Collections.Generic;
using System.Linq;
using StoneForge;
using StoneshardMP.Features.Clock;

namespace StoneshardMP.Net;

// The rules of the game as the host's settings have them. The rules are the server's to set: every game runs them
// as the host has them, so a session behaves the same on every screen and one player's toggle can't quietly differ
// from another's.
// The rules are a list, not a fixed three: each is one setting's value with how to read it, how to put a heard
// value in and how to say it, and the packet travels a key and a value to each (HostSettingsPacket) - the sync,
// the publish, the give-back and the debounce all work off the list. The settings register their rules as the
// settings are made (MpSettings), and the list comes in whole: a build that adds a setting registers its rule
// there, and none of this knows them by name.
// The settings themselves carry the word: the host puts a change of one out as it's applied, and to each player as
// they join; a client that receives it has the same value put in its own settings - its page shows the session's
// rules, and one of those rules touched while we're in the host's game goes back to the host's word. When the
// session is over, what the settings hold is ours again.
public sealed class ServerSettings
{
    private readonly Session _session;
    private readonly List<ServerRule> _rules = new();
    private readonly Action<string>? _log;
    // The host's last word on the rules, as a client heard it - nothing until the first packet comes (ours till
    // then). It is what a touched rule goes back to, so our touch of it never stands.
    private Dictionary<ServerRule, double>? _heard;
    // What we've put out as the host (also what a joiner is told): our settings as of the last look.
    private HostRuleValue[] _published = Array.Empty<HostRuleValue>();
    // (Putting the host's word into the settings raises their Changed: not the host applying one - nothing to put
    // out, and none to go back.)
    private bool _syncing;
    // A change of ours isn't yet the word - it's a drag's middle step, most likely. The word goes when the value
    // has stood this long: the applied value, one packet, however many steps led to it.
    private const long ApplyAfterMs = 500;
    private bool _dirty;
    private long _dirtyAt;
    // What our own settings held before the host's word went into them (a client's): given back when the session
    // is over, so a game of our own runs by ours again.
    private Dictionary<ServerRule, double>? _own;

    public ServerSettings(Session session, MpSettings settings, Action<string>? log = null)
    {
        _session = session;
        _log = log;
        // The rules as the settings made them (each registered as its setting is made, MpSettings): each wired to
        // our change handler - the rule's Watch doing the wiring to the setting's own Changed.
        foreach (ServerRule rule in settings.ServerRules)
        {
            rule.Watch(_ => RuleChanged());
            _rules.Add(rule);
        }
        _published = Snapshot();
        // (A joiner starts the rules fresh: the host's word, before their first tick with us is done. Ours to
        // send only as the host - a client's PlayerJoined is the others' arrivals, nobody's to school.)
        _session.PlayerJoined += player =>
        {
            if (_session.Mode == Session.SessionMode.Host)
                _session.Send(new HostSettingsPacket(_published), player.Slot);
        };
        _session.On<HostSettingsPacket>((_, packet) =>
        {
            var heard = new Dictionary<ServerRule, double>();
            foreach (var entry in packet.Rules)
            {
                // (A rule of a build that knows more than this one: not ours to read - the protocol's number
                // keeps such a build out of the session alike.)
                ServerRule? rule = _rules.FirstOrDefault(r => r.Key == entry.Key);
                if (rule is not null)
                    heard[rule] = entry.Value;
            }
            if (heard.Count == 0)
                return;
            // (Our own settings, before the host's word goes into them - kept for the session's end to give back.)
            if (_session.Mode == Session.SessionMode.Client)
                _own ??= _rules.ToDictionary(rule => rule, rule => rule.Read());
            _heard = heard;
            Sync();
            _log?.Invoke($"The host's rules: {string.Join(", ", heard.Select(entry => $"{entry.Key.Name} {entry.Key.Describe(entry.Value)}"))}.");
        });
    }

    // How many players are in the world now: us, and everyone else in it with a state (as TurnTime counted them
    // for the sharing of a turn's time) - at least us, whatever the session holds.
    private int Players => Math.Max(1, 1 + _session.Players.Count(p => p.State != null));

    // The host's word made ours: each rule's setting takes the value heard, so the settings page shows the
    // session's rules, and every game runs them off the same values.
    private void Sync()
    {
        if (_heard is not { } heard)
            return;
        _syncing = true;
        try
        {
            foreach (var (rule, value) in heard)
                rule.Write(value);
        }
        finally { _syncing = false; }
    }

    // A rule's setting was changed: as the host, ours are the rules - the change waits to stand (Tick), then out
    // to everyone; in the host's game, a rule of theirs isn't ours to set - theirs goes back in. With no session,
    // ours is ours: nothing.
    private void RuleChanged()
    {
        if (_syncing)
            return;
        if (_session.Mode == Session.SessionMode.Client)
            Sync();
        else
        {
            // (Not out yet: a drag's steps land one on another, and the word goes when the value has stood.)
            _dirty = true;
            _dirtyAt = Environment.TickCount64;
        }
    }

    // Our settings as the rules stand now: a key and a value to each rule, in the list's order.
    private HostRuleValue[] Snapshot() => _rules.Select(rule => new HostRuleValue(rule.Key, (float)rule.Read())).ToArray();

    // Whether our settings have moved since the last word out (a look costs nothing, and the events might be
    // missed - the settings' own Changed says so, but a divergence is a change the same as a drag).
    private bool Diverged()
    {
        if (_published.Length != _rules.Count)
            return true;
        for (int at = 0; at < _rules.Count; at++)
            if ((float)_rules[at].Read() != _published[at].Value)
                return true;
        return false;
    }

    // Host: our settings are the rules - any change of them out to everyone (none: nothing).
    private void Publish()
    {
        if (_session.Mode != Session.SessionMode.Host || _syncing)
            return;
        HostRuleValue[] now = Snapshot();
        if (now.SequenceEqual(_published))
            return;
        _published = now;
        _session.Send(new HostSettingsPacket(now));
        _log?.Invoke($"Rules now: {string.Join(", ", _rules.Select((rule, at) => $"{rule.Name} {rule.Describe(now[at].Value)}"))}.");
    }

    // Host or client, a look as each tick goes by. The host's automatic lengths ride here: the players now
    // written into the settings of whichever rule follows them as the session's size moves - what was there first
    // kept for Manual, and given back when the session is over (the rules ours again) or automatic is off. A join
    // and a leave is a change of the statuses' length then (the status-length rule rescales the ones on by the
    // share between the words), and the word out to the others carries the players in it, as the day's does.
    // (!Rooms.IsChanging: while the game is between rooms a player's state hides, and the count flaps - each flap
    // a rescale of the lengths (the ones on too, by the share between the words) and a word of it, four lines a
    // crossing. A few frames late is nothing; a flap rescaling every blessing on is.) A client leaves its sliders
    // as the host's word put them (Sync) while the session stands, and its own go back as it ends.
    public void Tick()
    {
        foreach (ServerRule rule in _rules)
        {
            bool follows = _session.Mode == Session.SessionMode.Host && rule.Follows?.Invoke() == true;
            if (follows)
            {
                if (Rooms.IsChanging)
                    continue;
                // (The players in the world now - the value every following rule takes.)
                double players = Players;
                if (!rule.Following)
                {
                    rule.Kept = rule.Read();
                    rule.Following = true;
                    _log?.Invoke($"{rule.Name}: automatic - follows the players in the world (x{players:0} now).");
                }
                if (rule.Read() != players)
                {
                    rule.Write(players);
                    if (rule.Followed is { } followed)
                        _log?.Invoke(followed(players));
                }
            }
            else if (rule.Following)
            {
                // (Manual's word, or the session's end: what was there before the following, back.)
                rule.Write(rule.Kept);
                rule.Following = false;
                _log?.Invoke(_session.Mode == Session.SessionMode.Host
                    ? $"{rule.Name}: manual - back at x{rule.Kept:0.0#}."
                    : $"The session over - {rule.Name} back at x{rule.Kept:0.0#}.");
            }
        }
        // (A client's own settings, the host's word went into: given back as the session ends, so the next game
        // of our own runs by ours.)
        if (_own is not null && _session.Mode != Session.SessionMode.Client)
        {
            foreach (var (rule, value) in _own)
                rule.Write(value);
            _log?.Invoke($"The session over - our own settings back: {string.Join(", ", _own.Select(entry => $"{entry.Key.Name} {entry.Key.Describe(entry.Value)}"))}.");
            _own = null;
        }
        // (The word waits for the value to stand, then goes once - however many steps, the player's or the
        // automatic's, led to it.)
        if (!_dirty && _session.Mode == Session.SessionMode.Host && Diverged())
            RuleChanged();
        if (_dirty && Environment.TickCount64 - _dirtyAt >= ApplyAfterMs)
        {
            _dirty = false;
            Publish();
        }
    }
}