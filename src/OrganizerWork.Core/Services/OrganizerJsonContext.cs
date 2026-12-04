using System.Text.Json.Serialization;
using OrganizerWork.Core.Models;

namespace OrganizerWork.Core.Services;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkspaceCatalog))]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class OrganizerJsonContext : JsonSerializerContext
{
}
