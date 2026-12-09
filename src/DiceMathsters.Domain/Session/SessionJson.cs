using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiceMathsters.Domain.Session
{
    /// <summary>
    /// JSON for session snapshots and events, shared by servers and clients so
    /// both sides read and write the same shape.
    /// </summary>
    /// <remarks>
    /// Property names are camelCase and enums are written as names (for
    /// example <c>"roundActive"</c>). Events carry a <c>"type"</c> discriminator.
    /// Uses only <c>System.Text.Json</c>, which ships with .NET, so the Domain
    /// keeps no package dependencies.
    /// </remarks>
    public static class SessionJson
    {
        /// <summary>
        /// The serializer options used for session data. Pass these to
        /// <see cref="JsonSerializer"/> when serializing other types that
        /// contain session data (such as transport messages).
        /// </summary>
        public static JsonSerializerOptions Options { get; } = CreateOptions();

        /// <summary>Serializes a snapshot.</summary>
        public static string Serialize(GameSessionSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return JsonSerializer.Serialize(snapshot, Options);
        }

        /// <summary>Reads a snapshot written by <see cref="Serialize(GameSessionSnapshot)"/>.</summary>
        /// <exception cref="JsonException">Thrown when the JSON is malformed or describes invalid data.</exception>
        public static GameSessionSnapshot DeserializeSnapshot(string json)
        {
            ArgumentNullException.ThrowIfNull(json);
            return Deserialize<GameSessionSnapshot>(json, "snapshot");
        }

        /// <summary>Serializes one event, including its <c>"type"</c> discriminator.</summary>
        public static string Serialize(SessionEvent sessionEvent)
        {
            ArgumentNullException.ThrowIfNull(sessionEvent);
            return JsonSerializer.Serialize(sessionEvent, Options);
        }

        /// <summary>Serializes a list of events as a JSON array.</summary>
        public static string Serialize(IReadOnlyList<SessionEvent> events)
        {
            ArgumentNullException.ThrowIfNull(events);
            return JsonSerializer.Serialize(events, Options);
        }

        /// <summary>Reads one event written by <see cref="Serialize(SessionEvent)"/>.</summary>
        /// <exception cref="JsonException">Thrown when the JSON is malformed or describes invalid data.</exception>
        public static SessionEvent DeserializeEvent(string json)
        {
            ArgumentNullException.ThrowIfNull(json);
            return Deserialize<SessionEvent>(json, "event");
        }

        /// <summary>Reads a JSON array of events.</summary>
        /// <exception cref="JsonException">Thrown when the JSON is malformed or describes invalid data.</exception>
        public static IReadOnlyList<SessionEvent> DeserializeEvents(string json)
        {
            ArgumentNullException.ThrowIfNull(json);
            return Deserialize<List<SessionEvent>>(json, "event list");
        }

        /// <summary>
        /// Deserializes <paramref name="json"/> as <typeparamref name="T"/> with
        /// <see cref="Options"/>. Domain types validate themselves as they are
        /// built, so invalid values (a d6 showing 9, say) are reported as a
        /// <see cref="JsonException"/> rather than an argument exception.
        /// </summary>
        /// <exception cref="JsonException">Thrown when the JSON is malformed, null, or describes invalid data.</exception>
        public static T Deserialize<T>(string json, string? what = null) where T : class
        {
            ArgumentNullException.ThrowIfNull(json);
            what ??= typeof(T).Name;

            T? value;
            try
            {
                value = JsonSerializer.Deserialize<T>(json, Options);
            }
            catch (ArgumentException ex)
            {
                throw new JsonException($"The {what} contains invalid data: {ex.Message}", ex);
            }

            return value ?? throw new JsonException($"Expected a {what}, but the JSON was null.");
        }

        private static JsonSerializerOptions CreateOptions()
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                // Accept a "type" discriminator anywhere in the object, not only first,
                // so JSON from other tools or languages reads back too.
                AllowOutOfOrderMetadataProperties = true,
                RespectNullableAnnotations        = true,
                RespectRequiredConstructorParameters = true,
            };
            options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            options.MakeReadOnly(populateMissingResolver: true);
            return options;
        }
    }
}
