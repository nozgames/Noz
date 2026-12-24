//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

public static class JsonArrayExtensions
{
    // JsonArray.Add(node) without the generic Add<T>(T) that C# picks for a JsonObject argument:
    // that one is marked unsafe for trimming and native AOT (it may build a JsonValue by
    // reflection), which the analyzers report; a node needs none of it.
    public static void AddNode(this JsonArray array, JsonNode? node) => array.Add(node);
}
