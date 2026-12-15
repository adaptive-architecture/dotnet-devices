using AdaptArch.Devices.Printing;
using AdaptArch.Devices.Printing.Ipp;
using SharpIpp.Protocol.Models;
using Xunit;

namespace AdaptArch.Devices.UnitTests.Printing.Ipp;

public class IppJobMapperTests
{
    [Theory]
    [InlineData(JobState.Pending, PrintJobState.Queued)]
    [InlineData(JobState.PendingHeld, PrintJobState.Paused)]
    [InlineData(JobState.Processing, PrintJobState.Printing)]
    [InlineData(JobState.ProcessingStopped, PrintJobState.Paused)]
    [InlineData(JobState.Completed, PrintJobState.Completed)]
    [InlineData(JobState.Canceled, PrintJobState.Canceled)]
    [InlineData(JobState.Aborted, PrintJobState.Failed)]
    public void MapState_FollowsTheSpecTable(JobState ipp, PrintJobState expected) =>
        Assert.Equal(expected, IppJobStateMapper.Map(ipp));

    [Fact]
    public void MapState_ReportsQueuedForNoState() =>
        Assert.Equal(PrintJobState.Queued, IppJobStateMapper.Map(null));

    [Fact]
    public void Map_ReadsTheProgressCounters()
    {
        JobDescriptionAttributes attributes = new()
        {
            JobId = 42,
            JobName = "label.zpl",
            JobState = JobState.Processing,
            JobImpressions = 10,
            JobImpressionsCompleted = 4,
            JobStateReasons = Array.Empty<JobStateReason>(),
        };

        var job = IppJobMapper.Map(PrinterId.ForRaw("printer.local"), attributes);

        Assert.NotNull(job);
        Assert.Equal("42", job.JobId);
        Assert.Equal("label.zpl", job.JobName);
        Assert.Equal(PrintJobState.Printing, job.State);
        Assert.Equal(4, job.ImpressionsCompleted);
        Assert.Equal(10, job.TotalImpressions);
    }

    // "job-impressions" is integer(0:MAX), so a negative count is not one.
    [Theory]
    [InlineData(Int32.MinValue)]
    [InlineData(-1)]
    public void Map_ReadsNoCountFromANegativeImpression(int impressions)
    {
        JobDescriptionAttributes attributes = new()
        {
            JobId = 49,
            JobState = JobState.Aborted,
            JobImpressions = impressions,
            JobImpressionsCompleted = impressions,
            JobStateReasons = Array.Empty<JobStateReason>(),
        };

        var job = IppJobMapper.Map(PrinterId.ForRaw("printer.local"), attributes);

        Assert.NotNull(job);
        Assert.Null(job.TotalImpressions);
        Assert.Null(job.ImpressionsCompleted);
    }

    // A printer answers "job-impressions" out of band, as 'unknown', on a job it failed
    // before the first page. That is no count, not a count of zero.
    [Fact]
    public void Map_ReadsNoCountFromAnOutOfBandImpression()
    {
        JobDescriptionAttributes attributes = new()
        {
            JobId = 49,
            JobState = JobState.Aborted,
            JobImpressions = NoValue.Instance,
            JobImpressionsCompleted = NoValue.Instance,
        };

        var job = IppJobMapper.Map(PrinterId.ForRaw("printer.local"), attributes);

        Assert.NotNull(job);
        Assert.Null(job.TotalImpressions);
        Assert.Null(job.ImpressionsCompleted);
    }

    [Fact]
    public void Map_ReturnsNullForAJobWithoutAnIdentifier()
    {
        JobDescriptionAttributes attributes = new() { JobState = JobState.Pending };

        Assert.Null(IppJobMapper.Map(PrinterId.ForRaw("printer.local"), attributes));
    }
}
