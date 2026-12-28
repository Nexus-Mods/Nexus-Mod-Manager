using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Client.DownloadManagement;
using Nexus.Client.Games.ManagedContent;
using Nexus.Client.ModRepositories;
using Nexus.Client.OnlineServices.NexusMods.V1;
using Nexus.Client.Settings;
using Nexus.Client.Util.Localization;
using TaskStatus = Nexus.Client.BackgroundTasks.TaskStatus;

namespace Nexus.Client.Games.DataDriven
{
	/// <summary>Acquires and validates the published TPUP release without promoting it into mod ownership.</summary>
	internal sealed class DarkSoulsRemasteredTool
	{
		internal const string ToolId = "DSR-TPUP";
		internal const string Exe = "DSR-TPUP.exe";
		internal const string Domain = "darksoulsremastered";
		internal const string FilesUrl = "https://www.nexusmods.com/darksoulsremastered/mods/9?tab=files";
		internal const string TexturesUrl = "https://www.nexusmods.com/darksoulsremastered/mods/220?tab=files";
		private const string Mod = "9";
		private const string FileId = "258";
		private const string ReleaseDirectoryPrefix = "TPUP-1.5-";
		private const long MaximumArchiveSize = 4 * 1024 * 1024;

		// File identities measured from the author's DSR.Texture.Packer.Unpacker.1.5.zip release.
		// Validate the contents as well as the Nexus identity, so equivalent ZIP packaging works.
		private static readonly Dictionary<string, string> ReleaseFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			{ @"bin\texconv.exe", "06532EF243E34A983DCF2447B2C4B28C5A8102A04B709A03DA6837A9F7D3DEAA" },
			{ "dsfix.txt", "28E1E003AD4146D590EE68E77DCFF301AB12B0E567A17380980BB300AEF75F66" },
			{ Exe, "B84D5F3956C47936309F9F00D6B136C2D9D5347292F61059806D1A23BB6D4539" },
			{ Exe + ".config", "B590DE38A4DC61A8E8D843F4E00E3D964E9D42D25BC15CB1A0B11C1D37E3B400" },
			{ "DSR-TPUP.pdb", "929CBB509E66E5AC11E7E34E8006A287D2FD9CB28ADAD941E4922A5BE59D2D04" },
			{ "readme.txt", "5D4BE77518FEEA108237EA86960E235795AF2338CE9E0D0FB56110C8BF478B05" }
		};
		private static readonly string[] RequiredFiles = { Exe, Exe + ".config", @"bin\texconv.exe" };
		private readonly IModRepository _repository;
		private readonly ISettings _settings;
		private readonly string _gameDriveToolsRoot;

		private static string LocalToolsRoot => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NMMCE",
			DataDrivenDarkSoulsRemasteredGameMode.GameId, "Tools");

		/// <summary>Use the repository for the authenticated game session and its ordinary tool settings.</summary>
		public DarkSoulsRemasteredTool(IModRepository repository, ISettings settings, string gameRoot)
		{
			_repository = repository;
			_settings = settings;
			_gameDriveToolsRoot = GetGameDriveToolsRoot(gameRoot);
		}

		public bool CanDownload => !_repository.IsOffline && _repository.UserStatus?.IsPremium == true &&
			String.Equals(_repository.GameDomainName, Domain, StringComparison.OrdinalIgnoreCase);

		public string DirectoryPath
		{
			get
			{
				string path;
				var tools = _settings.SupportedTools[DataDrivenDarkSoulsRemasteredGameMode.GameId];
				return tools != null && tools.TryGetValue(ToolId, out path) && !String.IsNullOrWhiteSpace(path) &&
					File.Exists(Path.Combine(path, Exe)) ? path : null;
			}
		}

		/// <summary>Offers to copy an existing NMM-managed local installation when the game is on another drive.</summary>
		public bool CanCopyToGameDrive => IsLocalManagedCopy(DirectoryPath) && _gameDriveToolsRoot != null &&
			!String.Equals(Path.GetPathRoot(_gameDriveToolsRoot), Path.GetPathRoot(LocalToolsRoot), StringComparison.OrdinalIgnoreCase);

		/// <summary>Uses the volume of the executable directory and the usual NMMCE storage layout.</summary>
		internal static string GetGameDriveToolsRoot(string gameRoot)
		{
			if (String.IsNullOrWhiteSpace(gameRoot))
				return null;
			string volume = Path.GetPathRoot(gameRoot);
			if (String.IsNullOrEmpty(volume) || volume.Length != 3 || volume[1] != ':' || volume[2] != '\\')
				return null;

			string game = Path.GetFullPath(gameRoot).TrimEnd('\\');
			string tools = Path.Combine(volume, "Games", "NMMCE", DataDrivenDarkSoulsRemasteredGameMode.GameId, "Tools");
			return (tools + "\\").StartsWith(game + "\\", StringComparison.OrdinalIgnoreCase) ||
				   game.StartsWith(tools + "\\", StringComparison.OrdinalIgnoreCase) ? null : tools;
		}

		/// <summary>Recognizes the versioned folder created by NMM's original AppData installer.</summary>
		private static bool IsLocalManagedCopy(string directory)
		{
			if (String.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory))
				return false;
			string fullPath = Path.GetFullPath(directory).TrimEnd('\\');
			string name = Path.GetFileName(fullPath);
			return String.Equals(Path.GetDirectoryName(fullPath), LocalToolsRoot, StringComparison.OrdinalIgnoreCase) &&
				name.StartsWith(ReleaseDirectoryPrefix, StringComparison.OrdinalIgnoreCase) &&
				Guid.TryParseExact(name.Substring(ReleaseDirectoryPrefix.Length), "N", out _);
		}

		/// <summary>Publishes a verified copy on the game drive without moving the original tool or its workspace.</summary>
		public string CopyToGameDrive(CancellationToken cancellation)
		{
			string source = DirectoryPath;
			if (!CanCopyToGameDrive)
				throw new InvalidOperationException(LanguageManager.Get("DarkSoulsRemastered.Tool.CopyUnavailable",
					"An NMM-managed TPUP copy on another drive is required for this action."));
			ValidateTool(source);
			return InstallManagedCopy(_gameDriveToolsRoot, false, cancellation, staging =>
			{
				foreach (KeyValuePair<string, string> releaseFile in ReleaseFiles)
				{
					cancellation.ThrowIfCancellationRequested();
					string path = Path.Combine(source, releaseFile.Key);
					if (!File.Exists(path))
						continue;
					DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(path);
					if (new FileInfo(path).Length > MaximumArchiveSize || DarkSoulsRemasteredGameFiles.HashFile(path) != releaseFile.Value)
						continue;
					string destination = Path.Combine(staging, releaseFile.Key);
					Directory.CreateDirectory(Path.GetDirectoryName(destination));
					File.Copy(path, destination);
					if (DarkSoulsRemasteredGameFiles.HashFile(destination) != releaseFile.Value)
						throw UnknownRelease();
				}
			});
		}

		/// <summary>Downloads the reviewed Nexus release using the current account and existing downloader.</summary>
		public string DownloadAndInstall(CancellationToken cancellation, Action<long, long> progress)
		{
			if (!CanDownload)
				throw new InvalidOperationException(LanguageManager.Get("DarkSoulsRemastered.Tool.PremiumRequired",
					"Sign in to a Nexus Mods Premium account to download TPUP automatically."));
			var repository = _repository as NexusModsApiRepository;
			var metadata = repository?.GetDarkSoulsRemasteredFilesAsync(9, cancellation).GetAwaiter().GetResult();
			if (metadata == null || metadata.Count(file => file.Category == NexusV1FileCategory.Main &&
				file.FileId.ToString(System.Globalization.CultureInfo.InvariantCulture) == FileId) != 1 || !CanDownload)
				throw UnknownRelease();
			var link = _repository.GetFilePartInfo(Mod, FileId)?.FirstOrDefault(candidate =>
				candidate.Uri != null && candidate.Uri.IsAbsoluteUri && candidate.Uri.Scheme == Uri.UriSchemeHttps &&
				String.IsNullOrEmpty(candidate.Uri.UserInfo));
			if (link == null)
				throw new IOException(LanguageManager.Get("DarkSoulsRemastered.Tool.DownloadUnavailable",
					"Nexus did not return a download link for TPUP 1.5. You can import the archive from its Files page."));

			string temporary = Path.Combine(Path.GetTempPath(), "NMM-TPUP-" + Guid.NewGuid().ToString("N") + ".zip");
			try
			{
				cancellation.ThrowIfCancellationRequested();
				using (var download = new FileDownloadTask(_repository, 1, 512 * 1024, _repository.UserAgent))
				{
					var completion = new TaskCompletionSource<TaskStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
					download.TaskEnded += (sender, args) => completion.TrySetResult(args.Status);
					download.PropertyChanged += (sender, args) =>
					{
						progress?.Invoke(download.OverallProgress, download.OverallProgressMaximum);
						if (download.OverallProgress > MaximumArchiveSize || download.OverallProgressMaximum > MaximumArchiveSize)
							download.Cancel();
					};
					using (cancellation.Register(download.Cancel))
					{
						cancellation.ThrowIfCancellationRequested();
						download.DownloadAsync(link.Uri, temporary, false);
						if (cancellation.IsCancellationRequested)
							download.Cancel();
						TaskStatus status = completion.Task.GetAwaiter().GetResult();
						cancellation.ThrowIfCancellationRequested();
						if (status != TaskStatus.Complete || !File.Exists(temporary))
							throw new IOException(LanguageManager.Get("DarkSoulsRemastered.Tool.DownloadFailed", "The TPUP download failed."));
					}
				}
				return InstallArchive(temporary, cancellation);
			}
			finally
			{
				File.Delete(temporary);
			}
		}

		/// <summary>Extracts only reviewed release files to a fresh directory, then publishes the completed tool.</summary>
		public string InstallArchive(string archivePath, CancellationToken cancellation)
		{
			var archiveInfo = new FileInfo(archivePath);
			if (archiveInfo.Length > MaximumArchiveSize)
				throw UnknownRelease();
			return InstallManagedCopy(_gameDriveToolsRoot, true, cancellation, staging => ExtractArchive(archivePath, staging, cancellation));
		}

		/// <summary>Stages a new tool on the selected volume before publishing its final directory.</summary>
		private static string InstallManagedCopy(string preferredRoot, bool allowLocalFallback, CancellationToken cancellation, Action<string> populate)
		{
			cancellation.ThrowIfCancellationRequested();
			string root = preferredRoot ?? LocalToolsRoot;
			string id = Guid.NewGuid().ToString("N");
			string staging;
			try
			{
				staging = CreateStagingDirectory(root, id);
			}
			catch (Exception error) when (allowLocalFallback && preferredRoot != null &&
				(error is IOException || error is UnauthorizedAccessException))
			{
				Trace.TraceWarning("Could not prepare TPUP storage at {0}: {1}", root, error.Message);
				root = LocalToolsRoot;
				staging = CreateStagingDirectory(root, id);
			}
			string destination = Path.Combine(root, ReleaseDirectoryPrefix + id);
			try
			{
				populate(staging);
				ValidateTool(staging);
				cancellation.ThrowIfCancellationRequested();
				Directory.Move(staging, destination);
				return destination;
			}
			finally
			{
				if (Directory.Exists(staging))
					Directory.Delete(staging, true);
			}
		}

		/// <summary>Creates a private staging folder under a physical NMM tool directory.</summary>
		private static string CreateStagingDirectory(string root, string id)
		{
			string parent = root;
			while (!Directory.Exists(parent))
				parent = Path.GetDirectoryName(parent) ?? throw new DirectoryNotFoundException(root);
			DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(parent);
			string staging = Path.Combine(root, ".install-" + id);
			Directory.CreateDirectory(staging);
			return staging;
		}

		/// <summary>Extracts only reviewed release files with their verified names and bounds.</summary>
		private static void ExtractArchive(string archivePath, string staging, CancellationToken cancellation)
		{
			using (ZipArchive archive = ZipFile.OpenRead(archivePath))
			{
				if (archive.Entries.Count > 24)
					throw UnknownRelease();
				var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				long totalLength = 0;
				string wrapper = null;
				foreach (ZipArchiveEntry entry in archive.Entries)
				{
					cancellation.ThrowIfCancellationRequested();
					string name = entry.FullName.Replace('/', '\\');
					bool directory = name.EndsWith("\\", StringComparison.Ordinal);
					if (!ManagedContentPath.TryParse(directory ? name.TrimEnd('\\') : name, out string[] parts) || !entries.Add(name))
						throw UnknownRelease();
					if (directory)
					{
						if (entry.Length != 0)
							throw UnknownRelease();
						continue;
					}
					if (wrapper == null)
						wrapper = ReleaseFiles.ContainsKey(name) ? String.Empty : parts[0] + "\\";
					if (!name.StartsWith(wrapper, StringComparison.OrdinalIgnoreCase))
						throw UnknownRelease();
					string relative = name.Substring(wrapper.Length);
					if (!ReleaseFiles.TryGetValue(relative, out string expected) || entry.Length > MaximumArchiveSize - totalLength)
						throw UnknownRelease();
					totalLength += entry.Length;
					string file = Path.Combine(staging, relative);
					Directory.CreateDirectory(Path.GetDirectoryName(file));
					using (Stream input = entry.Open())
					using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
					{
						byte[] buffer = new byte[65536];
						long remaining = entry.Length;
						int count;
						while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
						{
							cancellation.ThrowIfCancellationRequested();
							if (count > remaining)
								throw UnknownRelease();
							output.Write(buffer, 0, count);
							remaining -= count;
						}
						if (remaining != 0)
							throw UnknownRelease();
					}
					if (DarkSoulsRemasteredGameFiles.HashFile(file) != expected)
						throw UnknownRelease();
				}
			}
		}

		/// <summary>Revalidates the executables and their configuration before registration and launch.</summary>
		public static void ValidateTool(string directory)
		{
			foreach (string name in RequiredFiles)
			{
				string path = Path.Combine(directory, name);
				if (!File.Exists(path))
					throw UnknownRelease();
				DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(path);
				if (DarkSoulsRemasteredGameFiles.HashFile(path) != ReleaseFiles[name])
					throw UnknownRelease();
			}
		}

		/// <summary>Saves the selected tool only after validation succeeds.</summary>
		public void Register(string directory)
		{
			ValidateTool(directory);
			string mode = DataDrivenDarkSoulsRemasteredGameMode.GameId;
			if (_settings.SupportedTools[mode] == null)
				_settings.SupportedTools[mode] = new KeyedSettings<string>();
			_settings.SupportedTools[mode][ToolId] = directory;
			_settings.Save();
		}

		/// <summary>Explains the supported release for both installation routes.</summary>
		private static InvalidDataException UnknownRelease()
		{
			return new InvalidDataException(LanguageManager.Get("DarkSoulsRemastered.Tool.UnknownRelease",
				"Select the original DSR Texture Packer and Unpacker 1.5 ZIP or its unmodified installation folder."));
		}
	}
}
