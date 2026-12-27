using System.Text.Json;
using System.Text.Json.Serialization;

namespace PortfolioAi.Contracts.Models;

/// <summary>
/// Tolerates JSON null (or numeric strings like "0.9") from smaller local LLMs (e.g. Ollama llama3.2:3b)
/// so one null confidence field never discards an entire extracted resume profile.
/// </summary>
public sealed class LenientDoubleConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number => reader.TryGetDouble(out var n) ? n : 0.0,
            JsonTokenType.Null => 0.0,
            JsonTokenType.String => double.TryParse(reader.GetString(), out var s) ? s : 0.0,
            _ => 0.0
        };
    }

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value);
}
