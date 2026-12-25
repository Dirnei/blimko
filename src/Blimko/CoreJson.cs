using System.Text.Json.Serialization;
using Blimko.Activity;
using Blimko.Link;
using Blimko.Ssh;

namespace Blimko;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ActivityEntry))]
[JsonSerializable(typeof(ControlMessage))]
[JsonSerializable(typeof(Settings))]
public sealed partial class CoreJson : JsonSerializerContext;
