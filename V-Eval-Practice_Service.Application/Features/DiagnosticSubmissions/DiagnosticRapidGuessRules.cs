using System;
using System.Collections.Generic;
using System.Linq;
using V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions.DTOs;

namespace V_Eval_Practice_Service.Application.Features.DiagnosticSubmissions;

/// <summary>
/// Quy tắc backend xử lý câu trả lời quá nhanh (&lt; 5 giây) trong bài thi chẩn đoán đầu vào,
/// đồng bộ với bộ lọc rapid-guess bên AI Engine (a = 0.1) và BKT (pGuess = 0.60).
/// </summary>
public static class DiagnosticRapidGuessRules
{
    public const int RapidGuessThresholdSeconds = 5;
    public const double RapidGuessCorrectWeight = 0.25;

    public static bool IsRapidGuess(string? selectedOption, int timeSpentSeconds)
        => !string.IsNullOrWhiteSpace(selectedOption) && timeSpentSeconds < RapidGuessThresholdSeconds;

    public static double GetEffectiveCorrectWeight(bool isCorrect, bool isRapidGuess)
    {
        if (!isCorrect) return 0.0;
        return isRapidGuess ? RapidGuessCorrectWeight : 1.0;
    }

    public static double ComputeEffectiveCorrectRatio(IEnumerable<QuestionResultDto> questions)
    {
        var list = questions as ICollection<QuestionResultDto> ?? questions.ToList();
        if (list.Count == 0) return 0.5;

        double weightedSum = list.Sum(q => GetEffectiveCorrectWeight(q.IsCorrect, q.IsRapidGuess));
        return weightedSum / list.Count;
    }

    public static Dictionary<string, double> BuildEffectiveSkillRates(IEnumerable<QuestionResultDto> questions)
    {
        return questions
            .GroupBy(q => string.IsNullOrWhiteSpace(q.SkillId) ? "sk_default" : q.SkillId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => ComputeEffectiveCorrectRatio(g),
                StringComparer.OrdinalIgnoreCase);
    }

    public static List<SkillDiagnosticDto> BuildSkillBreakdowns(
        IReadOnlyList<QuestionResultDto> questionResults,
        bool includeEmptySkillAsDefault = false)
    {
        IEnumerable<QuestionResultDto> source = includeEmptySkillAsDefault
            ? questionResults
            : questionResults.Where(q => !string.IsNullOrEmpty(q.SkillId));

        return source
            .GroupBy(q => string.IsNullOrWhiteSpace(q.SkillId) ? "sk_default" : q.SkillId)
            .Select(g =>
            {
                var first = g.First();
                int count = g.Count();
                int correct = g.Count(x => x.IsCorrect);
                int rapidCount = g.Count(x => x.IsRapidGuess);
                double pct = Math.Round((correct / (double)count) * 100, 2);
                double effectivePct = Math.Round(ComputeEffectiveCorrectRatio(g) * 100, 2);

                return new SkillDiagnosticDto
                {
                    SkillId = g.Key,
                    SkillName = includeEmptySkillAsDefault && string.IsNullOrWhiteSpace(first.SkillName)
                        ? g.Key
                        : first.SkillName,
                    DomainId = first.DomainId,
                    DomainName = first.DomainName,
                    DomainCode = first.DomainCode,
                    SubjectName = first.SubjectName,
                    ChapterName = first.ChapterName,
                    LessonName = first.LessonName,
                    TotalQuestions = count,
                    CorrectCount = correct,
                    RapidGuessCount = rapidCount,
                    AccuracyPercentage = pct,
                    IsWeak = effectivePct < 60.0
                };
            })
            .ToList();
    }
}
