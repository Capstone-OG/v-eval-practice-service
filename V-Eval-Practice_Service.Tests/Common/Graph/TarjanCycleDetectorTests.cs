using System;
using System.Collections.Generic;
using V_Eval_Practice_Service.Application.Common.Graph;
using Xunit;

namespace V_Eval_Practice_Service.Tests.Common.Graph;

public class TarjanCycleDetectorTests
{
    [Fact]
    public void DetectCycles_ValidAcyclicDag_ShouldReturnEmpty()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var graph = new Dictionary<Guid, List<Guid>>
        {
            [a] = new() { b },
            [b] = new() { c },
            [c] = new()
        };

        var detector = new TarjanCycleDetector();
        var cycles = detector.DetectCycles(graph);

        Assert.Empty(cycles);
    }

    [Fact]
    public void DetectCycles_DiamondDag_ShouldReturnEmpty()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();
        var graph = new Dictionary<Guid, List<Guid>>
        {
            [a] = new() { b, c },
            [b] = new() { d },
            [c] = new() { d },
            [d] = new()
        };

        var detector = new TarjanCycleDetector();
        var cycles = detector.DetectCycles(graph);

        Assert.Empty(cycles);
    }

    [Fact]
    public void DetectCycles_DirectTwoNodeCycle_ShouldDetectCycle()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var graph = new Dictionary<Guid, List<Guid>>
        {
            [a] = new() { b },
            [b] = new() { a }
        };

        var detector = new TarjanCycleDetector();
        var cycles = detector.DetectCycles(graph);

        Assert.Single(cycles);
        Assert.Equal(2, cycles[0].Count);
        Assert.Contains(a, cycles[0]);
        Assert.Contains(b, cycles[0]);
    }

    [Fact]
    public void DetectCycles_IndirectThreeNodeCycle_ShouldDetectCycle()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var graph = new Dictionary<Guid, List<Guid>>
        {
            [a] = new() { b },
            [b] = new() { c },
            [c] = new() { a }
        };

        var detector = new TarjanCycleDetector();
        var cycles = detector.DetectCycles(graph);

        Assert.Single(cycles);
        Assert.Equal(3, cycles[0].Count);
    }

    [Fact]
    public void DetectCycles_SelfLoopEdge_ShouldDetectCycle()
    {
        var a = Guid.NewGuid();
        var graph = new Dictionary<Guid, List<Guid>>
        {
            [a] = new() { a }
        };

        var detector = new TarjanCycleDetector();
        var cycles = detector.DetectCycles(graph);

        Assert.Single(cycles);
        Assert.Contains(a, cycles[0]);
    }
}
