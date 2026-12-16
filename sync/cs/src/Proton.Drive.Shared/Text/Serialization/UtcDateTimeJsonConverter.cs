using System.Text.Json;
using System.Text.Json.Serialization;

namespace Proton.Drive.Shared.Text.Serialization;

/// <summary>
/// Reads an ISO 8601 date and time as UTC, whatever offset it carries.
/// The default converter turns a time with an offset other than Z into local time.
/// </summary>
public sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var dateTime = reader.GetDateTime();

        return dateTime.Kind switch
        {
            DateTimeKind.Utc => dateTime,

            // Without an offset, the time is taken as UTC, as it was before offsets were written
            DateTimeKind.Unspecified => DateTime.SpecifyKind(dateTime, DateTimeKind.Utc),

            // Read the value again with its offset, because the local time is clamped to the DateTime range,
            // so converting it back to UTC is wrong near the range limits
            _ => reader.GetDateTimeOffset().UtcDateTime,
        };
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value);
    }
}
