using System;
using System.Collections.Generic;
using System.Linq;

namespace AlwaysBeCasting.Analysis;

/// <summary>A moment in the life of one of the player's actions.</summary>
public enum TraceKind
{
    /// <summary>The player pressed its button (it may then wait in the game's queue).</summary>
    Pressed,

    /// <summary>The game used it: a cast starts, and the request goes to the server.</summary>
    Used,

    /// <summary>The server's message that the cast started: its reply to the request.</summary>
    CastConfirmed,

    /// <summary>The server's result: its reply to the request for an instant action, the cast's end for a cast.</summary>
    Answered,

    /// <summary>The cast bar ended.</summary>
    CastEnded,

    /// <summary>The cast stopped before its end (seen by the game).</summary>
    Cancelled,

    /// <summary>The server's message that it cancelled the cast.</summary>
    ServerCancelled,

    /// <summary>The server refused the action: it didn't happen.</summary>
    Rejected,

    /// <summary>The animation lock ended: the player could act again.</summary>
    Unlocked,

    /// <summary>It stopped channelling: its buff was gone, or the player used something else.</summary>
    ChannelEnded,
}

/// <summary>One moment, in seconds from the fight's start.</summary>
public readonly record struct TraceEvent(TraceKind Kind, double Time);

/// <summary>Everything seen of one action, from the press on, in time order.</summary>
public static class ActionTrace
{
    public static List<TraceEvent> Of(ActionRecord action)
    {
        var events = new List<TraceEvent>();
        if (action.PressedAt is { } pressed) {
            events.Add(new TraceEvent(TraceKind.Pressed, pressed));
        }

        events.Add(new TraceEvent(TraceKind.Used, action.Time));
        if (action.CastConfirmedAt is { } confirmed) {
            events.Add(new TraceEvent(TraceKind.CastConfirmed, confirmed));
        }

        if (action.AnsweredAt is { } answered) {
            events.Add(new TraceEvent(TraceKind.Answered, answered));
        }

        // Not of a cast only the server knew of: the game never started a cast bar for it.
        if (action is { CastTime: > 0, Cancelled: false, CastByServerOnly: false }) {
            events.Add(new TraceEvent(TraceKind.CastEnded, action.WaitStart));
        }

        if (action.RejectedAt is { } rejected) {
            events.Add(new TraceEvent(TraceKind.Rejected, rejected));
        }
        else if (action.Cancelled && action.CancelledAt is { } cancelled) {
            events.Add(new TraceEvent(TraceKind.Cancelled, cancelled));
        }

        if (action.ServerCancelledAt is { } serverCancelled) {
            events.Add(new TraceEvent(TraceKind.ServerCancelled, serverCancelled));
        }

        // Free once the lock is over, and not before the cast bar ends.
        if (!action.Cancelled && action.LockedUntil is { } until) {
            events.Add(new TraceEvent(TraceKind.Unlocked, Math.Max(until, action.WaitStart)));
        }

        if (action.ChannelledUntil is { } channelled) {
            events.Add(new TraceEvent(TraceKind.ChannelEnded, channelled));
        }

        return [.. events.OrderBy(e => e.Time).ThenBy(e => e.Kind)];
    }
}
