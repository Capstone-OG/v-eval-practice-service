using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace V_Eval_Practice_Service.Application.Features.Predictions.DTOs;

/// <summary>
/// Dạng bài tối ưu trong Toa thuốc bù điểm Knapsack ROI (Core Flow 6)
/// </summary>
public class PrescriptionItemDto
{
    [JsonPropertyName("pattern_id")]
    public string PatternId { get; set; } = string.Empty;

    [JsonPropertyName("pattern_name")]
    public string PatternName { get; set; } = string.Empty;

    [JsonPropertyName("skill_id")]
    public Guid SkillId { get; set; }

    [JsonPropertyName("delta_score")]
    public double DeltaScore { get; set; }

    [JsonPropertyName("study_hours_needed")]
    public double StudyHoursNeeded { get; set; }

    [JsonPropertyName("roi_score")]
    public double RoiScore { get; set; }

    [JsonPropertyName("priority_rank")]
    public int PriorityRank { get; set; }

    [JsonPropertyName("is_remedied")]
    public bool IsRemedied { get; set; } = false;

    [JsonPropertyName("roadmap_node_id")]
    public Guid? RoadmapNodeId { get; set; }

    [JsonPropertyName("prescription_status")]
    public string PrescriptionStatus { get; set; } = "RECOMMENDED";

    [JsonPropertyName("is_in_roadmap")]
    public bool IsInRoadmap { get; set; } = false;

    [JsonPropertyName("is_reopened")]
    public bool IsReopened { get; set; } = false;

    /// <summary>
    /// Đọc danh sách PrescriptionItemDto tương thích ngược cả JSON snake_case, camelCase và PascalCase
    /// (tránh mất dữ liệu khi đọc các bản ghi ScorePredictions cũ lưu theo PascalCase/camelCase).
    /// </summary>
    public static List<PrescriptionItemDto> DeserializeList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new List<PrescriptionItemDto>();

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return new List<PrescriptionItemDto>();

            var result = new List<PrescriptionItemDto>();
            int idx = 0;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                idx++;
                if (el.ValueKind != JsonValueKind.Object) continue;

                var item = new PrescriptionItemDto
                {
                    PatternId = ReadString(el, "pattern_id", "patternId", "PatternId") ?? string.Empty,
                    PatternName = ReadString(el, "pattern_name", "patternName", "PatternName") ?? string.Empty,
                    SkillId = ReadGuid(el, "skill_id", "skillId", "SkillId"),
                    DeltaScore = ReadDouble(el, "delta_score", "deltaScore", "DeltaScore"),
                    StudyHoursNeeded = ReadDouble(el, "study_hours_needed", "studyHoursNeeded", "StudyHoursNeeded"),
                    RoiScore = ReadDouble(el, "roi_score", "roiScore", "RoiScore"),
                    PriorityRank = ReadInt(el, "priority_rank", "priorityRank", "PriorityRank", idx),
                    IsRemedied = ReadBool(el, "is_remedied", "isRemedied", "IsRemedied"),
                    RoadmapNodeId = ReadNullableGuid(el, "roadmap_node_id", "roadmapNodeId", "RoadmapNodeId"),
                    PrescriptionStatus = ReadString(el, "prescription_status", "prescriptionStatus", "PrescriptionStatus") ?? "RECOMMENDED",
                    IsInRoadmap = ReadBool(el, "is_in_roadmap", "isInRoadmap", "IsInRoadmap"),
                    IsReopened = ReadBool(el, "is_reopened", "isReopened", "IsReopened")
                };

                if (item.RoiScore <= 0 && item.DeltaScore > 0 && item.StudyHoursNeeded > 0)
                {
                    item.RoiScore = Math.Round(item.DeltaScore / item.StudyHoursNeeded, 2);
                }

                result.Add(item);
            }

            return result;
        }
        catch
        {
            return new List<PrescriptionItemDto>();
        }
    }

    private static bool TryGetProp(JsonElement el, out JsonElement val, params string[] names)
    {
        foreach (var name in names)
        {
            if (el.TryGetProperty(name, out val)) return true;
        }
        foreach (var prop in el.EnumerateObject())
        {
            foreach (var name in names)
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    val = prop.Value;
                    return true;
                }
            }
        }
        val = default;
        return false;
    }

    private static string? ReadString(JsonElement el, params string[] names)
        => TryGetProp(el, out var v, names) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double ReadDouble(JsonElement el, params string[] names)
    {
        if (!TryGetProp(el, out var v, names)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), out var ds)) return ds;
        return 0;
    }

    private static int ReadInt(JsonElement el, string n1, string n2, string n3, int fallback = 0)
    {
        if (!TryGetProp(el, out var v, n1, n2, n3)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)) return (int)Math.Round(d);
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s)) return s;
        return fallback;
    }

    private static bool ReadBool(JsonElement el, params string[] names)
    {
        if (!TryGetProp(el, out var v, names)) return false;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b)) return b;
        return false;
    }

    private static Guid ReadGuid(JsonElement el, params string[] names)
    {
        var s = ReadString(el, names);
        return Guid.TryParse(s, out var g) ? g : Guid.Empty;
    }

    private static Guid? ReadNullableGuid(JsonElement el, params string[] names)
    {
        var s = ReadString(el, names);
        return Guid.TryParse(s, out var g) && g != Guid.Empty ? g : null;
    }
}
