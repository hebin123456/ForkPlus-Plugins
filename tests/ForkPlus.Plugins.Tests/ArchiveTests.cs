using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using ForkPlus.Plugins.Archive;
using Xunit;
using Xunit.Abstractions;

namespace ForkPlus.Plugins.Tests;

public class ArchiveTests(ITestOutputHelper output)
{
    private static byte[] Zip(Action<ZipArchive> fill)
    {
        using var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, true)) fill(zip);
        return data.ToArray();
    }

    private static void Write(ZipArchive zip, string path, byte[] bytes)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Fastest).Open();
        stream.Write(bytes);
    }

    [Fact]
    public void TreePreservesCaseDirectoriesOrderingAndContents()
    {
        var data = Encoding.UTF8.GetBytes("中文\n");
        var bytes = Zip(zip =>
        {
            Write(zip, "z", []);
            Write(zip, "D/sub/A", data);
            Write(zip, "D/sub/a", []);
            Write(zip, "d/x", []);
            zip.CreateEntry("D/");
        });
        var model = ArchiveContentExtractor.Extract("example.zip", bytes, null);
        Assert.Equal(ArchiveError.None, model.Error);
        Assert.Equal(new[] { "D", "D/sub", "D/sub/A", "D/sub/a", "d", "d/x", "z" }, model.Entries.Select(x => x.Path));
        Assert.Equal(4, model.FileCount);
        Assert.Equal(3, model.DirectoryCount);
        Assert.Equal(4, model.HashedEntryCount);
        Assert.Equal(Convert.ToHexStringLower(MD5.HashData(data)), model.Entries[2].Md5);
        Assert.Equal(Convert.ToHexStringLower(MD5.HashData(bytes)), model.Md5);
    }

    [Fact]
    public void TotalHashBudgetNeverIncludesAPartialOrOverBudgetFile()
    {
        var bytes = Zip(zip =>
        {
            byte[] block = new byte[15 * 1024 * 1024];
            for (int n = 0; n < 5; n++) Write(zip, n + ".bin", block);
        });
        var model = ArchiveContentExtractor.Extract("budget.zip", bytes, null);
        Assert.Equal(5, model.FileCount);
        Assert.Equal(4, model.HashedEntryCount);
        Assert.Null(model.Entries[^1].Md5);
        Assert.True(model.HashTruncated);
    }

    [Fact]
    public void LargeFlatZip()
    {
        var bytes = Zip(zip =>
        {
            for (int n = 9999; n >= 0; --n) Write(zip, $"file-{n:D5}", [(byte)n]);
        });
        for (int run = 0; run < 4; ++run)
        {
            var watch = Stopwatch.StartNew();
            long start = GC.GetAllocatedBytesForCurrentThread();
            var model = ArchiveContentExtractor.Extract("wide.zip", bytes, null);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            watch.Stop();
            output.WriteLine($"10000 entries: {watch.Elapsed.TotalMilliseconds:F2} ms, {allocated} allocated bytes");
            Assert.Equal(10000, model.FileCount);
            Assert.Equal(2000, model.HashedEntryCount);
            Assert.True(model.HashTruncated);
            Assert.False(model.Truncated);
            Assert.Equal("file-00000", model.Entries[0].Path);
            Assert.Equal("file-09999", model.Entries[^1].Path);
        }
    }

    [Fact]
    public void CancelledLoadDoesNotReturnAnArchiveError()
    {
        Assert.Throws<OperationCanceledException>(() =>
            ArchiveContentExtractor.Extract("cancel.zip", [], null, new CancellationToken(true)));
    }

    [Fact]
    public void EntryLimitIncludesImplicitDirectoriesAndStopsBeforeSorting()
    {
        var bytes = Zip(zip =>
        {
            for (int n = 0; n < 19999; n++) zip.CreateEntry($"dir/d{n:D5}/");
            zip.CreateEntry("aaa/");
        });
        var model = ArchiveContentExtractor.Extract("tree.zip", bytes, null);
        Assert.Equal(20000, model.Entries.Count);
        Assert.True(model.Truncated);
        Assert.Equal("dir", model.Entries[0].Path);
        Assert.Equal("dir/d19998", model.Entries[^1].Path);
    }

    [Theory]
    [InlineData(16777216, true)]
    [InlineData(16777217, false)]
    public void SingleStreamRespectsExactPerEntryLimit(int length, bool hashed)
    {
        var data = new byte[length];
        using var src = new MemoryStream();
        using (var gzip = new GZipStream(src, CompressionLevel.Fastest, true)) gzip.Write(data);
        var model = ArchiveContentExtractor.Extract("sample.txt.gz", src.ToArray(), null);
        var file = Assert.Single(model.Entries);
        Assert.Equal(length, file.Size);
        Assert.Equal(!hashed, model.HashTruncated);
        Assert.Equal(hashed ? Convert.ToHexStringLower(MD5.HashData(data)) : null, file.Md5);
    }
}
