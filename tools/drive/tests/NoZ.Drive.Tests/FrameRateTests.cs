//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.Drive.Tests;

// frame_rate's numbers (Driver.FrameRate.cs): from a file of frames to what is said.
public class FrameRateTests
{
    private static List<Driver.PerfFrame> Read(string text)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, text);
            return Driver.ReadPerfLog(file, 10);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void TheFramesOfALogAreReadWithWhatGrewInALongOne()
    {
        var frames = Read("frame,timeMs,frameMs,cpuWorkMs,cpu_draw,drv_fenceWait,gpuMs,gpuOthers,spike,events\n" +
            "1,0,4,1,0.5,3,3.9,-1,0,\n2,4,4,1,0.5,3,3.9,0.25,0,\n3,8,20,17,16,3,3.9,0.75,1,\"pso shell3d 15, mesh\"\n4,28,4,1,0.5,3,3.9,0.5,0,\n5,32");
        Assert.Equal(4, frames.Count);      // the line cut short is no frame
        Assert.Equal(10.008, frames[2].At, 6);
        Assert.True(frames[2].Spike);
        Assert.Equal("cpu_draw", frames[2].Cause);
        Assert.Equal("pso shell3d 15, mesh", frames[2].Events);
        Assert.Equal(0.5, Driver.SumFrames(frames).Others, 6);      // of the frames that know it
    }

    // A game of an engine that doesn't write the others' share yet.
    [Fact]
    public void ALogWithoutTheOthersShareIsReadToo()
    {
        var sum = Driver.SumFrames(Read("frame,timeMs,frameMs,cpuWorkMs,cpu_draw,gpuMs,spike,events\n1,0,4,1,0.5,3.9,0,\n"));
        Assert.Equal((1, "the card"), (sum.Frames, sum.Bound));
        Assert.True(double.IsNaN(sum.Others));
    }

    [Fact]
    public void TheSlowestHundredthAndWhatSetsThePace()
    {
        var frames = Enumerable.Range(0, 200).Select(i => new Driver.PerfFrame(0, i < 198 ? 4 : 10, 1, 3.8, false, "", "")).ToList();
        var sum = Driver.SumFrames(frames);
        Assert.Equal(100, sum.LowFps, 6);
        Assert.Equal(4, sum.P50);
        Assert.Equal(10, sum.Worst);
        Assert.Equal("the card", sum.Bound);
        Assert.Equal("the card, shared", Driver.SumFrames([.. frames.Select(f => f with { Others = 0.4 })]).Bound);
        Assert.Equal("the processor", Driver.SumFrames([.. frames.Select(f => f with { Work = 4, Gpu = 1 })]).Bound);
        Assert.Equal("waiting", Driver.SumFrames([.. frames.Select(f => f with { Gpu = 1 })]).Bound);
        Assert.Equal(0, Driver.SumFrames([]).Frames);
    }

    // A machine that slows down while it is measured: each run is held against its neighbours, not against the first.
    [Fact]
    public void APartIsHeldAgainstTheRunsBesideIt()
    {
        Driver.FrameRateSum Mean(double ms) => Driver.SumFrames([new(0, ms, 1, ms - 1, false, "", "")]);
        List<(string, Driver.FrameRateSum)> runs = [("everything", Mean(4)), ("grass", Mean(3.5)), ("everything", Mean(5)), ("low", Mean(2)), ("everything", Mean(6)), ("grass", Mean(5.5)), ("everything", Mean(7))];
        var grass = Driver.FrameRateCosts(runs, "grass");
        Assert.Equal([1.0, 1.0], grass.Select(c => Math.Round(c.Ms, 6)));
        Assert.Equal([1.0, 1.0], grass.Select(c => Math.Round(c.Gpu, 6)));
        Assert.Equal(3.5, Assert.Single(Driver.FrameRateCosts(runs, "low")).Ms, 6);
    }

    [Fact]
    public void PartsByNameAndByLine()
    {
        Assert.Equal([("grass", "grass 0", "grass 1"), ("crowd 0.5", "crowd 0.5", "crowd 1")], Driver.FrameRateWithout("grass, crowd 0.5 / crowd 1"));
        Assert.Equal(2, Driver.FrameRateWithout("all").Count);
        Assert.Empty(Driver.FrameRateWithout(null));
        Assert.Contains("grass, low, all", Assert.Throws<ToolException>(() => Driver.FrameRateWithout("lawn")).Message);
    }

    [Fact]
    public void TheToolIsThereForAGameWithAPlan()
    {
        Assert.Contains("a walk round the yard", Driver.All.Single(t => t.Name == "frame_rate").Description);
        Assert.Contains(Driver.FrameRateHere, Instances.Names);
    }
}
