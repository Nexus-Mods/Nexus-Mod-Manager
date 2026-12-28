using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Nexus.Client.Games.DataDriven
{
	/// <summary>Inventories the stock TPUP 1.5 container candidates and its backup files without following junctions.</summary>
	internal sealed class DarkSoulsRemasteredGameFiles
	{
		internal const string BackupSuffix = ".tpupbak";

		private static readonly HashSet<string> ContainerExtensions = new HashSet<string>(StringComparer.Ordinal)
		{
			".chrbnd", ".ffxbnd", ".fgbnd", ".objbnd", ".partsbnd", ".tpf", ".tpfbhd"
		};

		public string Root { get; private set; }
		public Dictionary<string, List<string>> Containers { get; } = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
		public HashSet<string> Backups { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		/// <summary>Resolves candidates the way TPUP searches them, including paired data files.</summary>
		public static DarkSoulsRemasteredGameFiles Read(string gameRoot)
		{
			if (String.IsNullOrWhiteSpace(gameRoot) || !Path.IsPathRooted(gameRoot))
				throw new DirectoryNotFoundException(DataDrivenDarkSoulsRemasteredGameMode.ExecutableName);
			var files = new DarkSoulsRemasteredGameFiles { Root = Path.GetFullPath(gameRoot).TrimEnd('\\') };
			RequireUnlinkedPath(files.Root);
			RequireUnlinkedPath(Path.Combine(files.Root, DataDrivenDarkSoulsRemasteredGameMode.ExecutableName));
			foreach (string file in EnumerateFiles(files.Root))
			{
				string relative = file.Substring(files.Root.Length + 1);
				if (relative.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase))
				{
					files.Backups.Add(relative.Substring(0, relative.Length - BackupSuffix.Length));
					continue;
				}

				string container = StripDcx(relative);
				string extension = Path.GetExtension(container);
				if (!ContainerExtensions.Contains(extension))
					continue;

				string stem = Path.ChangeExtension(container, null);
				List<string> targets;
				if (!files.Containers.TryGetValue(stem, out targets))
				{
					targets = new List<string>();
					files.Containers.Add(stem, targets);
				}
				targets.Add(relative);
				string sidecar = extension == ".tpfbhd" ? Path.ChangeExtension(relative, ".tpfbdt") :
					extension == ".chrbnd" ? stem + ".chrtpfbdt" : null;
				if (sidecar != null && File.Exists(Path.Combine(files.Root, sidecar)))
					targets.Add(sidecar);
			}
			return files;
		}

		/// <summary>Matches TPUP's handling of an optional compression suffix.</summary>
		private static string StripDcx(string path)
		{
			return path.EndsWith(".dcx", StringComparison.Ordinal) ? Path.ChangeExtension(path, null) : path;
		}

		/// <summary>Enumerates a physical tree without following reparse points.</summary>
		private static IEnumerable<string> EnumerateFiles(string root)
		{
			var pending = new Stack<string>();
			pending.Push(root);
			while (pending.Count > 0)
			{
				string directory = pending.Pop();
				foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
				{
					FileAttributes attributes = File.GetAttributes(entry);
					if ((attributes & FileAttributes.ReparsePoint) != 0)
						throw new IOException(entry);
					if ((attributes & FileAttributes.Directory) != 0)
						pending.Push(entry);
					else
						yield return entry;
				}
			}
		}

		/// <summary>Verifies the path and its existing parents do not redirect to another physical location.</summary>
		internal static void RequireUnlinkedPath(string path)
		{
			for (string current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
				if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
					throw new IOException(current);
		}

		/// <summary>Returns a file identity without granting write access.</summary>
		internal static string HashFile(string path, FileShare share = FileShare.Read)
		{
			using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, share, 128 * 1024, FileOptions.SequentialScan))
			using (SHA256 hash = SHA256.Create())
				return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
		}
	}
}
