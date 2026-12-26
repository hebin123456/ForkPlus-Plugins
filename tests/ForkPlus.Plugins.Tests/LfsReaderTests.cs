using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ForkPlus.Plugins.Abstractions;
using Xunit;

namespace ForkPlus.Plugins.Tests;

public class LfsReaderTests
{
    private sealed class Host : IDiffViewHost, IDisposable
    {
        public Action<LfsSmudgeResult> Complete;
        public int Disposals;
        public Action OnSubscribe;
        public IDisposable RunLfsSmudge(LfsRef lfs, Action<double?> progress, Action<LfsSmudgeResult> completed)
        {
            Complete = completed;
            OnSubscribe?.Invoke();
            return this;
        }

        public void Dispose() => Disposals++;
        public MemoryStream PrepareImageStream(string path, MemoryStream raw) => throw new NotSupportedException();
        public MemoryStream GetCachedLfsData(LfsRef lfs) => throw new NotSupportedException();
        public bool SaveFileAs(string suggestedFileName, MemoryStream data) => throw new NotSupportedException();
        public void ShowError(string message) => throw new NotSupportedException();
    }

    [Fact]
    public async Task CancellationBeforeStartingDoesNotSubscribe()
    {
        var host = new Host();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PluginLfsReader.ReadAsync(host, null, new CancellationToken(true)));
        Assert.Null(host.Complete);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationAndLateCompletionDisposeOnlyOnce(bool duringSubscribe)
    {
        using var source = new CancellationTokenSource();
        var host = new Host();
        if (duringSubscribe) host.OnSubscribe = source.Cancel;
        var task = PluginLfsReader.ReadAsync(host, null, source.Token);
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        host.Complete(LfsSmudgeResult.Success(new MemoryStream([1, 2])));
        Assert.Equal(1, host.Disposals);
    }

    [Fact]
    public async Task ReturnsWholeContentAndPreservesErrors()
    {
        var host = new Host();
        var task = PluginLfsReader.ReadAsync(host, null, CancellationToken.None);
        host.Complete(LfsSmudgeResult.Success(new MemoryStream([1, 2]) { Position = 1 }));
        Assert.Equal(new byte[] { 1, 2 }, (await task).Bytes);
        Assert.Equal(1, host.Disposals);
        var second = PluginLfsReader.ReadAsync(host, null, CancellationToken.None);
        host.Complete(LfsSmudgeResult.Failure("unavailable"));
        Assert.Equal("unavailable", (await second).Error);
        Assert.Equal(2, host.Disposals);
    }
}
