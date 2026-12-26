using System;
using StoneForge;

namespace StoneshardMP.Net;

// A setting that's the host's word: one setting's value the server's rules carry to the session, registered as
// the setting is made (MpSettings) - the list ServerSettings reads, the packet traveling a key and a value to
// each rule (HostSettingsPacket). Read from our settings, written from what's heard, said in the log's word -
// and, where a mode says so, following a value of its own: the two lengths follow the players in the world
// while the "Turn multiplier" is automatic (the count ServerSettings writes in at the tick, each saying what a
// move of it makes).
// A rule is made off one of the mod's settings (StoneForge's ModSetting) - the setting's own key on the wire,
// its label on the page its name in the log's word, its Value read and written, its Changed wired to the
// handler ServerSettings gives it. What a setting can't say, the making adds: how to say the value in the log's
// word ("x2.0", "automatic"), and - where a mode says so - the following (whether the rule follows, and what a
// following move says).
public sealed class ServerRule
{
    // A slider's rule: the value as the setting holds it (a double), put back as it is.
    public ServerRule(ModSetting<double> setting, Func<double, string> describe, Func<bool>? follows = null, Func<double, string>? followed = null)
    {
        Key = setting.Key;
        Name = setting.Label;
        Read = () => setting.Value;
        Write = value => setting.Value = value;
        Describe = describe;
        Follows = follows;
        Followed = followed;
        Watch = on => setting.Changed += on;
    }

    // (A choice's value is the chosen option's index - an int - and its Changed carries it as one; the rule's
    // world is the value as a double, put back as the index.)
    public ServerRule(ModSetting<int> setting, Func<double, string> describe, Func<bool>? follows = null, Func<double, string>? followed = null)
    {
        Key = setting.Key;
        Name = setting.Label;
        Read = () => setting.Value;
        Write = value => setting.Value = (int)value;
        Describe = describe;
        Follows = follows;
        Followed = followed;
        Watch = on => setting.Changed += value => on(value);
    }

    // The rule's key on the wire - the setting's own ("dayLength") - and its name in the log's word (the
    // setting's label on the page).
    public string Key { get; init; }
    public string Name { get; init; }
    // The value as our settings hold it, and putting a value - heard from the host, or the party's count while
    // the rule follows - into them.
    public Func<double> Read { get; init; }
    public Action<double> Write { get; init; }
    // The value in the log's word ("x2.0", "automatic").
    public Func<double, string> Describe { get; init; }
    // Whether the rule follows at all - its mode's word, read off the settings - and what a following move says
    // in the log's word (the day's turns it makes, the blessing's turns it stretches). Null for a rule that
    // follows nothing.
    public Func<bool>? Follows { get; init; }
    public Func<double, string>? Followed { get; init; }
    // The setting's own Changed, wired to the given handler when the session's rules are made (ServerSettings
    // hands each rule its RuleChanged).
    public Action<Action<double>> Watch { get; init; }
    // What was there before the following took it over (kept for manual's word and the session's end to find
    // again), and whether it's following now - ServerSettings's to keep.
    public double Kept;
    public bool Following;
}