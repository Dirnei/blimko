using System.Text.Json.Serialization;
using Blimko.Core.Activity;
using Blimko.Core.Control;

namespace Blimko.Core;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ActivityEntry))]
[JsonSerializable(typeof(ControlMessage))]
[JsonSerializable(typeof(Settings))]
public sealed partial class CoreJson : JsonSerializerContext;
