#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimSharp.Models {
  internal static class ModelSerializer {
    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions {
      PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
      WriteIndented = true,
      DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
      // files may be edited by hand
      ReadCommentHandling = JsonCommentHandling.Skip,
      AllowTrailingCommas = true,
      AllowOutOfOrderMetadataProperties = true,
      // a property with a typing error must not be ignored
      UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
      Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static SimulationModel Read(string json) {
      // The version comes first, because the properties of others are not known
      var documentOptions = new JsonDocumentOptions { CommentHandling = Options.ReadCommentHandling, AllowTrailingCommas = Options.AllowTrailingCommas };
      using (var document = JsonDocument.Parse(json, documentOptions)) {
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("version", out var version))
          throw new JsonException("This is not a model, because it does not have a version.");
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != SimulationModel.CurrentVersion)
          throw new JsonException("The version " + version + " of the model is not supported, only " + SimulationModel.CurrentVersion + ".");
      }
      try {
        return JsonSerializer.Deserialize<SimulationModel>(json, Options);
      } catch (NotSupportedException e) {
        // a node or duration without a type
        throw new JsonException(e.Message, e);
      }
    }

    public static string Write(SimulationModel model) => JsonSerializer.Serialize(model, Options);

    /// <summary>Whether all settings are the same.</summary>
    public static bool AreEqual<T>(T first, T second) => JsonSerializer.Serialize(first, Options) == JsonSerializer.Serialize(second, Options);
  }
}
