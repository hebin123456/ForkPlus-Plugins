using System.Threading;
using System.Threading.Tasks;
using ForkPlus.Plugins.Abstractions;

namespace ForkPlus.Plugins;

// Linked into the plugins which need it. Does not change the host SDK contract.
internal static class PluginLfsReader
{
    internal static async Task<(byte[] Bytes, string Error)> ReadAsync(
        IDiffViewHost host, LfsRef lfs, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The host calls completed on the UI thread. Only hand off the result
        // here. Copy potentially large buffers on the background continuation.
        var ready = new TaskCompletionSource<LfsSmudgeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => ready.TrySetCanceled(token));
        using var subscription = host.RunLfsSmudge(lfs, null, result => ready.TrySetResult(result));
        var result = await ready.Task.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (result?.Succeeded == true && result.Data != null)
            return (result.Data.ToArray(), null);
        return (null, result?.Error);
    }
}
