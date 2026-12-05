// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data.GameData;
using LibreLancer.Data.Schema.Missions;

namespace LibreLancer;

// A [Char] of a base scene that the room shows: its actor, its specific NPC, its spot, its costume and its fidget.
internal sealed record StoryCharPlacement(string Actor, string Npc, string Spot, Costume Costume, string? Fidget);

// Gives the spot and the costume of each [Char] of a base scene (OL-0094).
// Retail rules: a [Reserve] spot counts only when the room has it, and retail drops an unknown spot with no message.
// Retail reads a [Char] spot that the room does not have as no spot. The specific NPC of a [Char] is the one that npc
// names, else the one with the name of the actor.
// Crash guards: the engine stopped on an unknown spot, on too few [Reserve] spots and on an unknown NPC. Retail still
// makes a character with no spot, but the engine needs a spot. So the engine drops such a [Char] with a warning, and
// it drops a [Char] without an actor or a known NPC.
internal static class StoryCharPlacements
{
    // scene is the path of the base scene file for the warnings. roomHasSpot tells if the room scene has an object
    // with the name. costumeOfNpc gives the costume of the specific NPC with the name, or null.
    // The result keeps the order of the [Char] sections. A [Char] without its own spot takes the next free [Reserve]
    // spot.
    public static List<StoryCharPlacement> Place(
        string scene,
        IEnumerable<StoryChar> chars,
        IEnumerable<string> reserveSpots,
        Func<string, bool> roomHasSpot,
        Func<string, Costume?> costumeOfNpc)
    {
        var free = new Queue<string>(reserveSpots.Where(spot => !string.IsNullOrEmpty(spot) && roomHasSpot(spot)));
        var placements = new List<StoryCharPlacement>();
        foreach (var character in chars)
        {
            if (string.IsNullOrEmpty(character.Actor))
            {
                FLLog.Warning("Thn", $"{scene}: a [Char] has no actor. The room does not show it.");
                continue;
            }

            if (NpcOf(character, costumeOfNpc) is not (var npc, var costume))
            {
                FLLog.Warning("Thn",
                    $"{scene}: the [Char] {character.Actor} has the NPC '{character.Npc}', which is not a specific " +
                    "NPC with a costume. The room does not show it.");
                continue;
            }

            var spot = character.Spot;
            if (!string.IsNullOrEmpty(spot) && !roomHasSpot(spot))
            {
                FLLog.Warning("Thn",
                    $"{scene}: the room has no spot {spot} for the [Char] {character.Actor}. It takes a [Reserve] spot.");
                spot = null;
            }

            if (string.IsNullOrEmpty(spot) && !free.TryDequeue(out spot))
            {
                FLLog.Warning("Thn",
                    $"{scene}: no free [Reserve] spot is left for the [Char] {character.Actor}. The room does not show it.");
                continue;
            }

            placements.Add(new StoryCharPlacement(character.Actor, npc, spot, costume, character.Fidget));
        }

        return placements;
    }

    // The npc value wins over the actor name, as in retail.
    private static (string Npc, Costume Costume)? NpcOf(StoryChar character, Func<string, Costume?> costumeOfNpc)
    {
        foreach (var name in (string?[])[character.Npc, character.Actor])
        {
            if (!string.IsNullOrEmpty(name) && costumeOfNpc(name) is { } costume)
            {
                return (name, costume);
            }
        }

        return null;
    }
}
