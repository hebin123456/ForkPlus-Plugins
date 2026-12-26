using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;
using System.Text;
using SharpCompress.Archives;
using SharpCompress.Common;
using CryptographicException = SharpCompress.Common.CryptographicException;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.Xz;
using SharpCompress.Compressors.ZStandard;
using SharpCompress.Readers;
using SC = SharpCompress.Compressors;

namespace ForkPlus.Plugins.Archive
{
	/// <summary>
	/// 用 SharpCompress（MIT）把压缩包「列表化」成条目树——逐个条目标取路径 / 目录 / 大小 /
	/// 是否加密，并按额度为文件条目计算内容 MD5；对比视图据此呈现「压缩包里有什么、各部分是否一致」。
	/// 整包 MD5 直接对压缩包原始字节计算；条目内容 MD5 走有界解压，受条目数 / 字节额度限制。
	///
	/// 处理分两路：
	/// <list type="bullet">
	/// <item>压缩包本体（zip / 7z / rar / tar，及 jar / war / apk / nupkg / whl）：直接交给
	/// <see cref="ArchiveFactory"/> 识别并按条目建树。</item>
	/// <item>流式压缩（gz / bz2 / xz / zst，含 gzip 等）先解压：若内容为 tar（或文件名形如
	/// .tar.gz / .tgz）则按 tar 建树，否则视为「单文件压缩流」给出唯一一条条目。</item>
	/// </list>
	/// 带密码的压缩包（如做了头部加密的 7z / rar）解不动时归类为需要 / 密码错误，交由视图提示并输入。
	/// </summary>
	internal static class ArchiveContentExtractor
	{
		/// <summary>渲染 / 建树的条目上限，超出仅保留前 N 条并标记截断（防止超大包卡死 UI）。</summary>
		private const int MaxEntries = 20000;

		/// <summary>解压 sniff / 建树时允许的最大解压体积（防止压缩炸弹撑爆内存）。</summary>
		private const long MaxDecompressedBytes = 512L * 1024 * 1024;

		/// <summary>sniff 解压流的字节数（够判定 tar 头即可）。</summary>
		private const int SniffBytes = 512;

		/// <summary>单条内容参与 MD5 计算的最大字节数，超出即放弃该条（不让单个大文件吃掉全部额度）。</summary>
		private const long MaxEntryHashBytes = 16L * 1024 * 1024;

		/// <summary>按扩展名 + 内容把一侧压缩包展开成条目树。取消时停止读取，其他失败归类到 <see cref="ArchiveModel.Error"/>。</summary>
		public static ArchiveModel Extract(string path, byte[] bytes, string password, CancellationToken token = default)
		{
			token.ThrowIfCancellationRequested();
			if (bytes == null || bytes.Length == 0)
			{
				return ArchiveModel.Failed(ArchiveError.Corrupt, "no bytes");
			}
			// 整包 MD5 直接对压缩包原始字节算，稳定且无需解压。
			string archiveMd5 = Md5Hex(bytes);
			string pw = string.IsNullOrEmpty(password) ? null : password;
			string fileName = Path.GetFileName(path) ?? string.Empty;
			string ext = Extension(path);

			if (IsWrapper(ext))
			{
				byte[] head;
				try
				{
					head = Sniff(ext, bytes);
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					return ArchiveModel.Failed(ArchiveError.Corrupt, ex.Message);
				}
				bool isTar = LooksLikeTar(head) || IsTarName(fileName);
				if (isTar)
				{
					byte[] inner;
					try
					{
						inner = DecompressAll(ext, bytes, token);
					}
					catch (Exception ex) when (ex is not OperationCanceledException)
					{
						return ArchiveModel.Failed(ArchiveError.Corrupt, ex.Message);
					}
					return FromArchive(inner, pw, "TAR · " + CompressionName(ext), archiveMd5, token);
				}
				return SingleStream(fileName, ext, bytes, archiveMd5, token);
			}

			return FromArchive(bytes, pw, FormatForExtension(ext), archiveMd5, token);
		}

		// ---- 压缩包本体 ----

		private static ArchiveModel FromArchive(byte[] bytes, string password, string formatOverride, string archiveMd5, CancellationToken token)
		{
			try
			{
				using (MemoryStream stream = new MemoryStream(bytes))
				using (IArchive archive = ArchiveFactory.Open(stream, new ReaderOptions { Password = password, LeaveStreamOpen = true }))
				{
					string format = formatOverride ?? FormatForArchiveType(archive.Type);
					var root = new TreeNode(string.Empty, string.Empty, true);
					var budget = new HashBudget();
					int nodes = 0;
					bool truncated = false;
					foreach (IArchiveEntry entry in archive.Entries)
					{
						token.ThrowIfCancellationRequested();
						var item = RawEntry.From(entry);
						TreeNode node = root;
						foreach (string part in Normalize(item.Key).Split('/', StringSplitOptions.RemoveEmptyEntries))
						{
							if (!node.TryGetOrAdd(part, ref nodes, out var child))
							{
								truncated = true;
								break;
							}
							node = child;
						}
						if (truncated) break;
						if (node == root) continue;
						node.IsDirectory = item.IsDirectory;
						node.Size = item.Size;
						node.CompressedSize = item.CompressedSize;
						node.IsEncrypted = item.IsEncrypted;
						node.Md5 = item.IsDirectory || item.IsEncrypted ? null : HashEntry(entry, item.Size, budget, token);
					}
					return Build(format, root, archiveMd5, budget, truncated, token);
				}
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				return ArchiveModel.Failed(ClassifyFailure(ex, password), ex.Message);
			}
		}

		/// <summary>
		/// 把 SharpCompress 抛出的异常归类成视图可用的错误类别：
		/// <list type="bullet">
		/// <item><see cref="CryptographicException"/>：头部 / 内容加密，未给密码或密码错；</item>
		/// <item><c>DataErrorException</c>（LZMA 解密失败，SharpCompress 中为 internal，无法按类型捕获）：
		/// 7z 密码错误——按异常类型名识别，未给密码时归为「需要密码」；</item>
		/// <item><see cref="InvalidOperationException"/>：宿主尚未支持该格式；</item>
		/// <item>其余（含 <c>ArchiveException</c> 系列）：视为压缩包损坏。</item>
		/// </list>
		/// </summary>
		private static ArchiveError ClassifyFailure(Exception ex, string password)
		{
			if (ex is CryptographicException)
			{
				return password == null ? ArchiveError.PasswordRequired : ArchiveError.PasswordIncorrect;
			}
			if (string.Equals(ex.GetType().Name, "DataErrorException", StringComparison.Ordinal))
			{
				return password == null ? ArchiveError.PasswordRequired : ArchiveError.PasswordIncorrect;
			}
			if (ex is InvalidOperationException)
			{
				return ArchiveError.Unsupported;
			}
			return ArchiveError.Corrupt;
		}

		/// <summary>一条原始条目（建树前的扁平投影）。大小字段读取出错时降级为 null，不让整包失败。</summary>
		private sealed class RawEntry
		{
			public string Key;
			public bool IsDirectory;
			public long? Size;
			public long? CompressedSize;
			public bool IsEncrypted;

			public static RawEntry From(IArchiveEntry entry)
			{
				RawEntry result = new RawEntry
				{
					Key = entry.Key ?? string.Empty,
					IsDirectory = entry.IsDirectory,
					IsEncrypted = SafeEncrypted(entry),
				};
				if (!entry.IsDirectory)
				{
					result.Size = SafeLong(delegate { return entry.Size; });
					result.CompressedSize = SafeLong(delegate { return entry.CompressedSize; });
				}
				return result;
			}

			private static bool SafeEncrypted(IArchiveEntry entry)
			{
				try
				{
					return entry.IsEncrypted;
				}
				catch (Exception)
				{
					return false;
				}
			}

			private static long? SafeLong(Func<long> read)
			{
				try
				{
					return read();
				}
				catch (Exception)
				{
					return null;
				}
			}
		}

		// ---- 内容 MD5 ----

		/// <summary>
		/// 条目内容 MD5 的额度控制：对「条目数」与「解压总字节」双上限，超出即停止计算其余条目，
		/// 避免对超大 / 超多条目压缩包做全量解压（既慢又可能触发压缩炸弹）。整包 MD5 不受此限。
		/// </summary>
		private sealed class HashBudget
		{
			/// <summary>最多计算多少个条目的内容 MD5。</summary>
			private const int MaxEntries = 2000;

			/// <summary>参与计算的内容总字节上限（按未压缩大小累计）。</summary>
			private const long MaxTotalBytes = 64L * 1024 * 1024;

			private int _entries;

			private long _bytes;

			public long Remaining => Math.Min(MaxEntryHashBytes, MaxTotalBytes - _bytes);

			// Reuse one buffer per archive, including entries with an unknown length.
			private byte[] _buffer;
			public byte[] Buffer => _buffer ??= new byte[64 * 1024];

			/// <summary>额度用尽（或遇到无法读取的条目）后为 true，其余条目不再计算 MD5。</summary>
			public bool Truncated { get; private set; }

			/// <summary>仍有额度时返回 true；否则标记截断并返回 false。</summary>
			public bool TryReserve()
			{
				if (Truncated || _entries >= MaxEntries || _bytes >= MaxTotalBytes)
				{
					Truncated = true;
					return false;
				}
				return true;
			}

			/// <summary>一条内容计算完成，计入额度。</summary>
			public void Account(long bytes)
			{
				_entries++;
				_bytes += bytes;
			}

			/// <summary>遇到超限 / 读取失败，停止后续计算。</summary>
			public void Stop()
			{
				Truncated = true;
			}
		}

		/// <summary>读取一条目的解压内容并算 MD5；无额度 / 超单条上限 / 读取失败都返回 null（并停止后续）。</summary>
		private static string HashEntry(IArchiveEntry entry, long? size, HashBudget budget, CancellationToken token)
		{
			if (!budget.TryReserve()) return null;
			if (size > budget.Remaining)
			{
				budget.Stop();
				return null;
			}
			try
			{
				using var source = entry.OpenEntryStream();
				string hash = HashStream(source, budget.Buffer, budget.Remaining, token, out long length);
				if (hash == null) budget.Stop();
				else budget.Account(length);
				return hash;
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				budget.Stop();
				return null;
			}
		}

		// Check the bytes actually read as well as the declared length. Probe at
		// most one extra byte to distinguish an exact fit from a truncated hash.
		private static string HashStream(Stream source, byte[] buffer, long limit, CancellationToken token, out long length)
		{
			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
			length = 0;
			while (true)
			{
				token.ThrowIfCancellationRequested();
				int count = (int)Math.Min(buffer.Length, limit - length + 1);
				int read = source.Read(buffer, 0, count);
				if (read == 0) return Convert.ToHexStringLower(hash.GetHashAndReset());
				length += read;
				if (length > limit) return null;
				hash.AppendData(buffer, 0, read);
			}
		}

		private static string Md5Hex(byte[] bytes) => Convert.ToHexStringLower(MD5.HashData(bytes));

		private static ArchiveModel Build(string format, TreeNode root, string archiveMd5, HashBudget budget,
			bool truncated, CancellationToken token)
		{
			var flat = new List<ArchiveEntryNode>();
			int directories = 0, files = 0, hashed = 0;
			long total = 0;
			bool encrypted = false;
			var pending = new Stack<(TreeNode Node, int Depth)>();
			root.PushChildren(pending, 0);
			while (pending.TryPop(out var next))
			{
				token.ThrowIfCancellationRequested();
				var (child, depth) = next;
				flat.Add(new ArchiveEntryNode(child.Path, child.Name, child.IsDirectory, child.Size, child.CompressedSize, child.IsEncrypted, depth, child.Md5));
				encrypted |= child.IsEncrypted;
				if (child.IsDirectory)
				{
					directories++;
					child.PushChildren(pending, depth + 1);
				}
				else
				{
					files++;
					total += child.Size ?? 0L;
					if (!string.IsNullOrEmpty(child.Md5)) hashed++;
				}
			}
			return new ArchiveModel(format, flat, files, directories, total, encrypted, truncated, ArchiveError.None,
				null, archiveMd5, hashed, budget.Truncated);
		}

		private sealed class TreeNode
		{
			private Dictionary<string, TreeNode> _children;

			public TreeNode(string name, string path, bool isDirectory)
			{
				Name = name;
				Path = path;
				IsDirectory = isDirectory;
			}

			public string Name { get; }

			public string Path { get; }

			public bool IsDirectory { get; set; }

			public long? Size { get; set; }

			public long? CompressedSize { get; set; }

			public bool IsEncrypted { get; set; }

			public string Md5 { get; set; }

			public bool TryGetOrAdd(string name, ref int count, out TreeNode child)
			{
				_children ??= new Dictionary<string, TreeNode>(StringComparer.Ordinal);
				if (_children.TryGetValue(name, out child)) return true;
				if (count >= MaxEntries) return false;
				child = new TreeNode(name, Path.Length == 0 ? name : Path + "/" + name, true);
				_children.Add(name, child);
				count++;
				return true;
			}

			public void PushChildren(Stack<(TreeNode, int)> pending, int depth)
			{
				if (_children == null) return;
				var children = new List<TreeNode>(_children.Values);
				children.Sort(static (left, right) =>
				{
					if (left.IsDirectory != right.IsDirectory) return left.IsDirectory ? -1 : 1;
					int byName = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
					return byName != 0 ? byName : StringComparer.Ordinal.Compare(left.Name, right.Name);
				});
				for (int i = children.Count - 1; i >= 0; i--) pending.Push((children[i], depth));
			}
		}

		// ---- 单文件压缩流 ----

		private static ArchiveModel SingleStream(string fileName, string ext, byte[] bytes, string archiveMd5, CancellationToken token)
		{
			string name = StripCompressionExt(fileName, ext);
			long? size = TryUncompressedSize(ext, bytes);
			string md5 = null;
			bool hashTruncated = false;
			// 单文件压缩流只有一条条目；为之算内容 MD5 需要解压一次（有单条上限，超限即放弃）。
			try
			{
				using (MemoryStream source = new MemoryStream(bytes))
				using (Stream inner = Wrap(ext, source))
				{
					md5 = HashStream(inner, new byte[64 * 1024], MaxEntryHashBytes, token, out long length);
					if (md5 != null) size = length;
					else hashTruncated = true;
				}
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				hashTruncated = true;
			}
			List<ArchiveEntryNode> flat = new List<ArchiveEntryNode>
			{
				new ArchiveEntryNode(name, name, false, size, bytes.Length, false, 0, md5)
			};
			return new ArchiveModel(CompressionName(ext), flat, 1, 0, size ?? 0L, false, false, ArchiveError.None, null, archiveMd5, md5 == null ? 0 : 1, hashTruncated);
		}

		/// <summary>gzip 的未压缩大小可由末尾 4 字节 ISIZE 直接读出，无需为「大小」整包解压（内容 MD5 另走一次有界解压）。</summary>
		private static long? TryUncompressedSize(string ext, byte[] bytes)
		{
			if ((ext == "gz" || ext == "gzip") && bytes.Length >= 4)
			{
				int i = bytes.Length - 4;
				uint isize = (uint)(bytes[i] | (bytes[i + 1] << 8) | (bytes[i + 2] << 16) | (bytes[i + 3] << 24));
				return isize;
			}
			return null;
		}

		// ---- 压缩流解包 ----

		private static bool IsWrapper(string ext)
		{
			switch (ext)
			{
				case "gz":
				case "gzip":
				case "tgz":
				case "taz":
				case "bz2":
				case "bzip2":
				case "tbz":
				case "tbz2":
				case "xz":
				case "txz":
				case "zst":
				case "zstd":
				case "tzst":
					return true;
				default:
					return false;
			}
		}

		private static Stream Wrap(string ext, Stream source)
		{
			switch (ext)
			{
				case "gz":
				case "gzip":
				case "tgz":
				case "taz":
					return new GZipStream(source, CompressionMode.Decompress);
				case "bz2":
				case "bzip2":
				case "tbz":
				case "tbz2":
					return new BZip2Stream(source, SC.CompressionMode.Decompress, false);
				case "xz":
				case "txz":
					return new XZStream(source);
				case "zst":
				case "zstd":
				case "tzst":
					return new DecompressionStream(source);
				default:
					throw new InvalidDataException("not a compression wrapper: " + ext);
			}
		}

		private static byte[] Sniff(string ext, byte[] bytes)
		{
			using (MemoryStream source = new MemoryStream(bytes))
			using (Stream inner = Wrap(ext, source))
			{
				return ReadUpTo(inner, SniffBytes);
			}
		}

		private static byte[] DecompressAll(string ext, byte[] bytes, CancellationToken token)
		{
			using (MemoryStream source = new MemoryStream(bytes))
			using (Stream inner = Wrap(ext, source))
			using (MemoryStream output = new MemoryStream())
			{
				byte[] buffer = new byte[81920];
				long total = 0L;
				int read;
				while ((read = inner.Read(buffer, 0, buffer.Length)) > 0)
				{
					token.ThrowIfCancellationRequested();
					total += read;
					if (total > MaxDecompressedBytes)
					{
						throw new InvalidDataException("decompressed stream too large");
					}
					output.Write(buffer, 0, read);
				}
				return output.ToArray();
			}
		}

		private static byte[] ReadUpTo(Stream stream, int count)
		{
			byte[] buffer = new byte[count];
			int total = 0;
			while (total < count)
			{
				int read = stream.Read(buffer, total, count - total);
				if (read <= 0)
				{
					break;
				}
				total += read;
			}
			if (total == count)
			{
				return buffer;
			}
			byte[] smaller = new byte[total];
			Array.Copy(buffer, smaller, total);
			return smaller;
		}

		/// <summary>tar 判定：POSIX ustar 魔数位于第 257 字节起。</summary>
		private static bool LooksLikeTar(byte[] head)
		{
			if (head == null || head.Length < 263)
			{
				return false;
			}
			return head[257] == (byte)'u' && head[258] == (byte)'s' && head[259] == (byte)'t'
				&& head[260] == (byte)'a' && head[261] == (byte)'r';
		}

		private static bool IsTarName(string fileName)
		{
			string lower = (fileName ?? string.Empty).ToLowerInvariant();
			string[] suffixes = new string[]
			{
				".tar.gz", ".tar.gzip", ".tar.bz2", ".tar.bzip2", ".tar.xz", ".tar.zst", ".tar.zstd",
				".tgz", ".taz", ".tbz", ".tbz2", ".txz", ".tzst"
			};
			foreach (string suffix in suffixes)
			{
				if (lower.EndsWith(suffix, StringComparison.Ordinal))
				{
					return true;
				}
			}
			return false;
		}

		private static string StripCompressionExt(string fileName, string ext)
		{
			string suffix = "." + ext;
			if (fileName.Length > suffix.Length && fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
			{
				return fileName.Substring(0, fileName.Length - suffix.Length);
			}
			return fileName;
		}

		private static string CompressionName(string ext)
		{
			switch (ext)
			{
				case "gz":
				case "gzip":
				case "tgz":
				case "taz":
					return "GZIP";
				case "bz2":
				case "bzip2":
				case "tbz":
				case "tbz2":
					return "BZIP2";
				case "xz":
				case "txz":
					return "XZ";
				case "zst":
				case "zstd":
				case "tzst":
					return "ZSTD";
				default:
					return "COMPRESSED";
			}
		}

		private static string Extension(string path)
		{
			return (Path.GetExtension(path) ?? string.Empty).ToLowerInvariant().TrimStart('.');
		}

		/// <summary>包容器格式名（zip 系容器按扩展名细分展示）。</summary>
		private static string FormatForExtension(string ext)
		{
			switch (ext)
			{
				case "jar":
					return "JAR";
				case "war":
					return "WAR";
				case "apk":
					return "APK";
				case "nupkg":
					return "NUPKG";
				case "whl":
					return "WHEEL";
				default:
					return null;
			}
		}

		private static string FormatForArchiveType(ArchiveType type)
		{
			switch (type)
			{
				case ArchiveType.Zip:
					return "ZIP";
				case ArchiveType.SevenZip:
					return "7-Zip";
				case ArchiveType.Rar:
					return "RAR";
				case ArchiveType.Tar:
					return "TAR";
				case ArchiveType.GZip:
					return "GZIP";
				default:
					return type.ToString();
			}
		}

		private static string Normalize(string key)
		{
			if (string.IsNullOrEmpty(key))
			{
				return string.Empty;
			}
			string normalized = key.Replace('\\', '/').Trim();
			while (normalized.StartsWith("./", StringComparison.Ordinal))
			{
				normalized = normalized.Substring(2);
			}
			normalized = normalized.TrimStart('/');
			return normalized.TrimEnd('/');
		}
	}
}