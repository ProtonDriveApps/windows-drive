using System.Text.Json.Serialization;
using Proton.Drive.Shared.Text.Serialization;

namespace Proton.Drive.Sdk.Sync.Client.Contracts;

public sealed class CommonExtendedAttributes
{
    public long? Size { get; set; }

    [JsonPropertyName("ModificationTime")]
    [JsonConverter(typeof(UtcDateTimeJsonConverter))]
    public DateTime? LastWriteTime { get; set; }

    public IEnumerable<int>? BlockSizes { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FileContentDigests? Digests { get; set; }
}
