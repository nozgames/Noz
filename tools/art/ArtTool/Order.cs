//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which call may begin while others are at work or wait before it, for the program that stays (Server) and for a client's calls on
//  their way to it (Mcp). What changes something waits for all before it and holds up all after it, so that a look after an edit shows the edit.
//

using System.Text.Json.Nodes;

namespace NoZ.Art;

public enum Turn
{
    Free,                                               // words alone: at once
    Reads,                                              // beside others that read
    Saves,                                              // the same mesh in another place: whoever reads one goes on meanwhile
    Alone,
}

public static class Order
{
    public static Turn Of(Game game, string name, JsonObject values, string from) =>
        name == Guide.Call.Name ? Turn.Free
        : Calls.Beside(game, name, values, from) ? Turn.Reads
        : name == Edit.SaveCall.Name && !new Args(values, from).Has("import") ? Turn.Saves : Turn.Alone;

    // Whether a call has to wait for one that came before it and isn't done. Two of `ready` write what they found in one place.
    public static bool Waits(Turn turn, string name, Turn before, string its) => (before, turn) switch
    {
        (Turn.Free, _) or (_, Turn.Free) or (Turn.Reads, Turn.Saves) => false,
        (Turn.Reads, Turn.Reads) => name == Ready.Call.Name && its == name,
        _ => true,
    };
}
