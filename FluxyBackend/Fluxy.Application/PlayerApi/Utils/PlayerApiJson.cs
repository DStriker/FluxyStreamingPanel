using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fluxy.Application.PlayerApi.Utils
{
    /// <summary>
    /// Renders Player API read models as plain snake_case JSON with every declared key present.
    /// </summary>
    /// <remarks>
    /// Success bodies are not enveloped: there is no <c>code</c>/<c>message</c> wrapper around a
    /// Player API object or array. <see cref="JsonSerializerOptions.DefaultIgnoreCondition"/> is
    /// <see cref="JsonIgnoreCondition.Never"/> so nullable keys appear with <c>null</c> and empty
    /// arrays serialize as <c>[]</c>. UUIDs become lower-case hyphenated strings, timestamps
    /// ISO-8601 with offset and dates <c>yyyy-MM-dd</c> with the built-in System.Text.Json
    /// behaviour; no custom converter is registered.
    /// </remarks>
    public static class PlayerApiJson
    {
        /// <summary>The single serializer configuration every Player API answer uses.</summary>
        public static JsonSerializerOptions Options { get; } = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };

        /// <summary>Serializes one Player API value to the wire JSON text.</summary>
        /// <typeparam name="T">Read model or array item type.</typeparam>
        /// <param name="value">Value to serialize.</param>
        public static string Serialize<T>(T value)
            => JsonSerializer.Serialize(value, Options);
    }
}
