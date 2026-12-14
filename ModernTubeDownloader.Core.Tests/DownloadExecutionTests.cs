using ModernTubeDownloader.Models;
using Xunit;

namespace ModernTubeDownloader.Core.Tests;

public sealed class DownloadExecutionTests
{
    [Theory]
    [InlineData(DownloadJobState.Queued, DownloadJobState.Running, true)]
    [InlineData(DownloadJobState.Queued, DownloadJobState.Completed, false)]
    [InlineData(DownloadJobState.Running, DownloadJobState.Completed, false)]
    [InlineData(DownloadJobState.Running, DownloadJobState.Interrupted, true)]
    [InlineData(DownloadJobState.Publishing, DownloadJobState.Completed, true)]
    [InlineData(DownloadJobState.Publishing, DownloadJobState.Cancelled, false)]
    [InlineData(DownloadJobState.Completed, DownloadJobState.Cancelled, false)]
    [InlineData(DownloadJobState.Completed, DownloadJobState.Queued, false)]
    [InlineData(DownloadJobState.Failed, DownloadJobState.Queued, true)]
    [InlineData(DownloadJobState.Interrupted, DownloadJobState.Queued, true)]
    public void StateGraphAllowsOnlyExplicitTransitions(DownloadJobState from, DownloadJobState to, bool allowed) =>
        Assert.Equal(allowed, DownloadJobTransitions.Allows(from, to));

    [Fact]
    public void OldAttemptCannotMutateRetryOrCompletedJob()
    {
        var first = DownloadAttempt.Start(Guid.NewGuid());
        var retry = DownloadAttempt.Start(first.JobId);
        Assert.True(DownloadJobTransitions.Owns(retry, first.JobId, retry.AttemptId, DownloadJobState.Running));
        Assert.False(DownloadJobTransitions.Owns(first, first.JobId, retry.AttemptId, DownloadJobState.Running));
        Assert.False(DownloadJobTransitions.Owns(retry, first.JobId, retry.AttemptId, DownloadJobState.Completed));
    }

    [Fact]
    public void UnknownTotalHasNoPercentage()
    {
        Assert.Null(new DownloadTransfer(50, null, null, null).Percent);
        Assert.Equal(50, new DownloadTransfer(50, 100, null, null).Percent);
        Assert.Equal(100, new DownloadTransfer(110, 100, null, null).Percent);
    }
}
