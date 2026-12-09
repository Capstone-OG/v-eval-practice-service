using System;
using System.Collections.Generic;
using Xunit;
using V_Eval_Practice_Service.Application.Common.Adaptive;

namespace V_Eval_Practice_Service.Tests.Adaptive;

public class ZpdQuestionSelectorTests
{
    private readonly ZpdQuestionSelector _sut = new();

    [Fact]
    public void CalculateIrt2PlProbability_WhenThetaEqualsItemDifficulty_ShouldReturnFiftyPercent()
    {
        // Arrange: Khi năng lực học sinh đúng bằng độ khó câu hỏi (theta = b)
        double theta = 1.0;
        double a = 1.5;
        double b = 1.0;

        // Act: P = 1 / (1 + exp(-a * (theta - b))) = 1 / (1 + exp(0)) = 0.50
        double probability = _sut.CalculateIrt2PlProbability(theta, a, b);

        // Assert
        Assert.Equal(0.50, probability, precision: 4);
    }

    [Fact]
    public void CalculateIrt2PlProbability_BakerLogisticMetric_IncreasesSlopeWithHigherDiscrimination()
    {
        double theta = 0.8;
        double b = -0.2; // theta - b = +1.0

        double pLow = _sut.CalculateIrt2PlProbability(theta, 0.65, b);
        double pStandard = _sut.CalculateIrt2PlProbability(theta, 1.20, b);
        double pHigh = _sut.CalculateIrt2PlProbability(theta, 1.55, b);
        double pVeryHigh = _sut.CalculateIrt2PlProbability(theta, 1.85, b);

        Assert.Equal(1.0 / (1.0 + Math.Exp(-0.65)), pLow, precision: 6);
        Assert.Equal(1.0 / (1.0 + Math.Exp(-1.20)), pStandard, precision: 6);
        Assert.Equal(1.0 / (1.0 + Math.Exp(-1.55)), pHigh, precision: 6);
        Assert.Equal(1.0 / (1.0 + Math.Exp(-1.85)), pVeryHigh, precision: 6);
        Assert.True(pLow < pStandard && pStandard < pHigh && pHigh < pVeryHigh);
    }

    [Fact]
    public void SelectNextQuestion_UsesItemDiscriminationToEnterZpdBand()
    {
        // studentPlt = 0.50 => theta = 0.0; both items have b = -0.5 => theta - b = +0.5
        // For a = 0.65: P = 1 / (1 + exp(-0.325)) ≈ 0.5805 (outside [0.60, 0.75])
        // For a = 1.55: P = 1 / (1 + exp(-0.775)) ≈ 0.6846 (inside ZPD [0.60, 0.75])
        var qLowDisc = new CandidateQuestion(
            Guid.NewGuid(), "Low a", Array.Empty<CandidateQuestionOption>(), 2, -0.5, 0.65, Guid.NewGuid(), "Skill");
        var qHighDisc = new CandidateQuestion(
            Guid.NewGuid(), "High a", Array.Empty<CandidateQuestionOption>(), 2, -0.5, 1.55, Guid.NewGuid(), "Skill");

        var selected = _sut.SelectNextQuestion(0.50, new[] { qLowDisc, qHighDisc }, new HashSet<Guid>());

        Assert.NotNull(selected);
        Assert.Equal(qHighDisc.QuestionId, selected!.QuestionId);
    }
}
