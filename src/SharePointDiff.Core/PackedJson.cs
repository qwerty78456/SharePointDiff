using System.Runtime.InteropServices;
using System.Text.Json;

namespace SharePointDiff.Core;

/// <summary>One or two immutable JSON values kept as their UTF-8 text. A JsonElement of its own costs its text plus 12 bytes per token plus the
/// document object, about 1.8 times the text, for every file of a scan and every manifest record. Every read of <see cref="First"/> or
/// <see cref="Second"/> parses: read it once into a local.</summary>
internal readonly struct PackedJson : IEquatable<PackedJson>
{
    private readonly byte[]? utf8;
    private readonly int split; // length of the first value; an undefined element has length 0
    public PackedJson(JsonElement first, JsonElement second = default)
    {
        var a = Raw(first); var b = Raw(second);
        utf8 = new byte[a.Length + b.Length]; split = a.Length;
        a.CopyTo(utf8); b.CopyTo(utf8.AsSpan(split));
    }
    public JsonElement First => Parse(FirstText.Span);
    public JsonElement Second => Parse(SecondText.Span);
    private ReadOnlyMemory<byte> FirstText => utf8.AsMemory(0, split);
    private ReadOnlyMemory<byte> SecondText => utf8.AsMemory(split);
    private static ReadOnlySpan<byte> Raw(JsonElement element) => element.ValueKind == JsonValueKind.Undefined ? default : JsonMarshal.GetRawUtf8Value(element);
    private static JsonElement Parse(ReadOnlySpan<byte> text) => text.IsEmpty ? default : JsonElement.Parse(text);
    public void WriteFirst(Utf8JsonWriter writer) => Write(FirstText, writer);
    public void WriteSecond(Utf8JsonWriter writer) => Write(SecondText, writer);
    /// <summary>Goes through the writer instead of copying the text, so the files keep exactly the bytes a JsonElement gives
    /// (indentation, escaping), whatever form the value was read in.</summary>
    private static void Write(ReadOnlyMemory<byte> text, Utf8JsonWriter writer)
    {
        if (text.IsEmpty) { default(JsonElement).WriteTo(writer); return; } // undefined: the same fault as before
        using var document = JsonDocument.Parse(text);
        document.RootElement.WriteTo(writer);
    }
    /// <summary>Same JSON values: identical text, or else (another formatting) equal content. A value that only one side has is a difference.</summary>
    public bool Matches(PackedJson other) => Matches(FirstText.Span, other.FirstText.Span) && Matches(SecondText.Span, other.SecondText.Span);
    private static bool Matches(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => a.SequenceEqual(b) || !a.IsEmpty && !b.IsEmpty && JsonElement.DeepEquals(Parse(a), Parse(b));
    /// <summary>Record equality compares the text only.</summary>
    public bool Equals(PackedJson other) => split == other.split && utf8.AsSpan().SequenceEqual(other.utf8);
    public override bool Equals(object? obj) => obj is PackedJson other && Equals(other);
    public override int GetHashCode() { var hash = new HashCode(); hash.Add(split); hash.AddBytes(utf8); return hash.ToHashCode(); }
}
