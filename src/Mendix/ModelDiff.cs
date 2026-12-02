using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TributaryGit.Mendix
{
    /// <summary>One entry of Studio Pro's `ModelChanges` list. Property order mirrors Studio Pro's JSON.</summary>
    public sealed class ModelChange
    {
        public string Status { get; set; } = string.Empty;
        public string UnitID { get; set; } = string.Empty;
        public string UnitType { get; set; } = string.Empty;
        public string UnitName { get; set; } = string.Empty;
        public string Module { get; set; } = string.Empty;

        [JsonIgnore]
        public string FriendlyType => MendixProject.FriendlyType(UnitType);

        [JsonIgnore]
        public string StatusGlyph => Status switch
        {
            "Added" => "+",
            "Deleted" => "−",
            "Moved" => "→",
            _ => "~",
        };

        [JsonIgnore]
        public string DisplayName => string.IsNullOrEmpty(UnitName) ? $"({FriendlyType})" : UnitName;
    }

    /// <summary>The JSON Studio Pro stores per commit under refs/notes/mx_metadata.</summary>
    public sealed class MetadataNote
    {
        public string BranchName { get; set; } = string.Empty;
        public string ModelerVersion { get; set; } = string.Empty;
        public List<ModelChange> ModelChanges { get; set; } = new();
        public List<JsonElement> RelatedStories { get; set; } = new();

        /// <summary>Written by Studio Pro 9 and older only.</summary>
        [JsonPropertyName("isWebModelerCommit")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? IsWebModelerCommit { get; set; }

        public string SolutionVersion { get; set; } = string.Empty;

        /// <summary>Written by Studio Pro 10 and newer only.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string MPRFormatVersion { get; set; }
        public bool HasModelerVersion { get; set; }

        public static MetadataNote TryParse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;
            try
            {
                return JsonSerializer.Deserialize(json.Trim(), MendixJsonContext.Default.MetadataNote);
            }
            catch
            {
                return null;
            }
        }

        public string ToJson() => JsonSerializer.Serialize(this, MendixJsonContext.Default.MetadataNote);
    }

    [JsonSourceGenerationOptions(WriteIndented = false)]
    [JsonSerializable(typeof(MetadataNote))]
    internal partial class MendixJsonContext : JsonSerializerContext
    {
    }

    public static class ModelDiff
    {
        /// <summary>
        ///     Compares two model snapshots using the Unit table (`ContentsHash`), so only the changed units'
        ///     contents are ever read. <paramref name="oldSnap"/> may be null (everything is Added).
        /// </summary>
        public static List<ModelChange> Compute(ModelSnapshot oldSnap, ModelSnapshot newSnap)
        {
            var result = new List<ModelChange>();
            var oldUnits = oldSnap?.Mpr.Units ?? new Dictionary<Guid, UnitRow>();
            var newUnits = newSnap?.Mpr.Units ?? new Dictionary<Guid, UnitRow>();

            foreach (var (id, row) in newUnits)
            {
                if (!oldUnits.TryGetValue(id, out var before))
                    result.Add(Make("Added", newSnap.Describe(id)));
                else if (!string.Equals(before.ContentsHash, row.ContentsHash, StringComparison.Ordinal))
                    result.Add(Make("Modified", newSnap.Describe(id)));
                else if (before.ContainerId != row.ContainerId)
                    result.Add(Make("Moved", newSnap.Describe(id))); // same contents, different folder/module
            }

            // Studio Pro only lists the top-most deleted unit: deleting a module yields one entry for the module,
            // not one per document inside it. So skip deleted units whose container was deleted as well.
            foreach (var (id, row) in oldUnits)
            {
                if (newUnits.ContainsKey(id))
                    continue;
                if (oldUnits.ContainsKey(row.ContainerId) && !newUnits.ContainsKey(row.ContainerId))
                    continue;
                result.Add(Make("Deleted", oldSnap.Describe(id)));
            }

            result.RemoveAll(c => IsIgnoredType(c.UnitType));
            result.Sort((a, b) =>
            {
                var c = string.Compare(a.Module, b.Module, StringComparison.OrdinalIgnoreCase);
                if (c != 0)
                    return c;
                c = string.Compare(a.UnitType, b.UnitType, StringComparison.Ordinal);
                if (c != 0)
                    return c;
                return string.Compare(a.UnitName, b.UnitName, StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        /// <summary>Units Studio Pro never reports (identified by comparing against real Studio Pro notes).</summary>
        private static bool IsIgnoredType(string type) => type == "Projects$ProjectConversion";

        private static ModelChange Make(string status, UnitInfo info) => new()
        {
            Status = status,
            UnitID = info.Id.ToString("D"),
            UnitType = info.Type,
            UnitName = info.Name,
            Module = info.Module,
        };
    }
}
