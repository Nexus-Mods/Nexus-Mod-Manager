using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Nexus.Client.Games.ManagedContent;
using Nexus.Client.ModManagement;
using Nexus.Client.Mods;
using Nexus.Client.Util.Localization;

namespace Nexus.Client.Games.DataDriven
{
	/// <summary>Exports committed texture winners and records enough evidence to guide stock TPUP Restore safely.</summary>
	internal sealed class DarkSoulsRemasteredRepack
	{
		private sealed class State
		{
			public int Version { get; set; }
			public string ExecutableHash { get; set; }
			public bool Pending { get; set; }
			public Dictionary<string, string> Inputs { get; set; } = NewManifest();
			public Dictionary<string, string> Originals { get; set; } = NewManifest();
			public Dictionary<string, string> Outputs { get; set; } = NewManifest();
			public Dictionary<string, string> Before { get; set; } = NewManifest();
			public Dictionary<string, string> Export { get; set; } = NewManifest();
		}

		private readonly DataDrivenDarkSoulsRemasteredGameMode _mode;
		private readonly ModManager _mods;
		private State _state;
		private string _statePath;
		private Dictionary<string, string> _inputs;
		private HashSet<string> _targets;

		public string GameRoot { get; private set; }
		public string OverridePath { get; private set; }
		public bool RestoreFirst { get; private set; }
		public bool HasTextures => _inputs.Count > 0;
		public bool IsCurrent { get; private set; }

		/// <summary>Binds the operation to the current native install services.</summary>
		public DarkSoulsRemasteredRepack(DataDrivenDarkSoulsRemasteredGameMode mode, ModManager mods)
		{
			_mode = mode;
			_mods = mods;
		}

		/// <summary>Checks game state and prepares a fresh copy without changing game files.</summary>
		public void Prepare()
		{
			RequireClosed();
			DarkSoulsRemasteredGameFiles game = DarkSoulsRemasteredGameFiles.Read(_mode.ExecutablePath);
			GameRoot = game.Root;
			var sources = GetWinners();
			var slots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			_inputs = NewManifest();
			_targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (KeyValuePair<string, string> entry in sources)
			{
				if (!slots.Add(DataDrivenDarkSoulsRemasteredGameMode.TextureIdentity(entry.Key)) ||
					!game.Containers.TryGetValue(Path.GetDirectoryName(entry.Key), out List<string> targets))
					throw ReviewRequired(entry.Key);
				_targets.UnionWith(targets);
				_inputs.Add(entry.Key, DarkSoulsRemasteredGameFiles.HashFile(entry.Value));
			}

			string executableHash = DarkSoulsRemasteredGameFiles.HashFile(Path.Combine(GameRoot, DataDrivenDarkSoulsRemasteredGameMode.ExecutableName));
			string directory = GetWorkspace(GameRoot);
			Directory.CreateDirectory(directory);
			DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(directory);
			_statePath = Path.Combine(directory, "state.json");
			_state = ReadState(executableHash);
			bool sameExecutable = _state.ExecutableHash == executableHash;
			if (sameExecutable && _state.Pending && game.Backups.SetEquals(_state.Originals.Keys) &&
				_state.Before.Concat(_state.Outputs).All(file => Matches(GameRoot, file.Key, file.Value)) &&
				_state.Originals.All(file => Matches(GameRoot, file.Key + DarkSoulsRemasteredGameFiles.BackupSuffix, file.Value)))
			{
				_state.Pending = false;
				_state.Before.Clear();
				WriteState();
			}
			else if (sameExecutable && _state.Pending && game.Backups.Count == 0 &&
				_state.Originals.Concat(_state.Before.Where(file => !_state.Originals.ContainsKey(file.Key)))
					.All(file => Matches(GameRoot, file.Key, file.Value)))
			{
				_state = new State { Version = 1, ExecutableHash = executableHash, Export = _state.Export };
				WriteState();
			}
			if (_state.Pending || (!sameExecutable && game.Backups.Count != 0) || !game.Backups.SetEquals(_state.Originals.Keys))
				throw ReviewRequired(GameRoot);
			_state.ExecutableHash = executableHash;
			foreach (KeyValuePair<string, string> original in _state.Originals)
				if (!Matches(GameRoot, original.Key + DarkSoulsRemasteredGameFiles.BackupSuffix, original.Value) ||
					!_state.Outputs.TryGetValue(original.Key, out string output) || !Matches(GameRoot, original.Key, output))
					throw ReviewRequired(original.Key);

			IsCurrent = SameManifest(_inputs, _state.Inputs);
			RestoreFirst = _state.Inputs.Keys.Any(path => !_inputs.ContainsKey(path)) && _state.Originals.Count > 0;
			if (IsCurrent)
				return;

			OverridePath = Path.Combine(directory, DataDrivenDarkSoulsRemasteredGameMode.OverrideFolder);
			if (RestoreFirst)
				return;

			RequireSpace(GameRoot, _targets.Sum(path => new FileInfo(Path.Combine(GameRoot, path)).Length));
			Export(directory, sources);
		}

		/// <summary>Checks the persisted result against current deployed inputs without scanning the game or exporting files.</summary>
		public bool HasPendingTextures()
		{
			_statePath = Path.Combine(GetWorkspace(_mode.ExecutablePath), "state.json");
			State state = ReadState(null);
			var sources = GetWinners();
			return state.Pending || sources.Count != state.Inputs.Count || sources.Any(file =>
				!state.Inputs.TryGetValue(file.Key, out string hash) ||
				DarkSoulsRemasteredGameFiles.HashFile(file.Value, FileShare.ReadWrite | FileShare.Delete) != hash);
		}

		/// <summary>Uses the discovered physical game root to keep its evidence separate from another installation.</summary>
		private string GetWorkspace(string gameRoot)
		{
			string canonicalRoot = Path.GetFullPath(gameRoot).TrimEnd('\\').ToUpperInvariant();
			using (SHA256 hash = SHA256.Create())
			{
				string key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(canonicalRoot))).Replace("-", "");
				return Path.Combine(_mode.GameModeEnvironmentInfo.InstallInfoDirectory, "DSR-TPUP", key);
			}
		}

		/// <summary>Reads currently deployed owners from both Direct and Virtual installation records.</summary>
		private Dictionary<string, string> GetWinners()
		{
			var targets = new HashSet<ModDeploymentTarget>(_mods.DeploymentManager.GetPromotedTargets());
			foreach (var link in _mods.VirtualModActivator.GetReadSnapshotForCollections().Links)
				if (link.Active && _mods.DeploymentManager.GetOwnerMod(link.OwnerKey) is IMod owner && _mods.ActiveMods.Contains(owner))
					targets.Add(link.Target);

			var sources = NewManifest();
			string root = _mode.InstallationPath;
			DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(root);
			foreach (ModDeploymentTarget target in targets)
			{
				if (target.Root != ModDeploymentRoot.Data ||
					!DataDrivenDarkSoulsRemasteredGameMode.IsTexture(target.RelativePath))
					continue;
				var owner = _mods.DeploymentManager.GetOwnerMod(_mods.DeploymentManager.GetCurrentOwnerKey(target));
				if (owner == null || !_mods.ActiveMods.Contains(owner))
					continue;
				string source = _mods.DeploymentManager.GetDeploymentPath(target);
				// The leaf may be a Virtual link. The game and workspace paths must be physical.
				DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(Path.GetDirectoryName(source));
				sources.Add(target.RelativePath, source);
			}
			return sources;
		}

		/// <summary>Replaces only a previously verified export and retains an unfamiliar folder under a separate name.</summary>
		private void Export(string directory, Dictionary<string, string> sources)
		{
			var staging = Path.Combine(directory, ".export-" + Guid.NewGuid().ToString("N"));
			RequireSpace(directory, sources.Values.Sum(path => new FileInfo(path).Length));
			Directory.CreateDirectory(staging);
			try
			{
				foreach (KeyValuePair<string, string> pair in sources)
				{
					string destination = Path.Combine(staging, pair.Key);
					Directory.CreateDirectory(Path.GetDirectoryName(destination));
					File.Copy(pair.Value, destination);
					File.SetAttributes(destination, FileAttributes.Normal);
					if (DarkSoulsRemasteredGameFiles.HashFile(destination) != _inputs[pair.Key])
						throw ReviewRequired(pair.Key);
				}

				string previous = null;
				bool disposable = false;
				if (Directory.Exists(OverridePath))
				{
					DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(OverridePath);
					disposable = DirectoryMatches(OverridePath, _state.Export);
					previous = Path.Combine(directory, "Previous Override " + Guid.NewGuid().ToString("N"));
					Directory.Move(OverridePath, previous);
				}
				try
				{
					Directory.Move(staging, OverridePath);
				}
				catch
				{
					if (previous != null)
						Directory.Move(previous, OverridePath);
					throw;
				}
				_state.Export = _inputs;
				WriteState();
				if (disposable)
					Directory.Delete(previous, true);
			}
			finally
			{
				if (Directory.Exists(staging))
					Directory.Delete(staging, true);
			}
		}

		/// <summary>Checks every existing workspace entry when deciding whether it is safe to remove a prior export.</summary>
		private static bool DirectoryMatches(string root, Dictionary<string, string> expected)
		{
			var directories = new Stack<string>();
			directories.Push(root);
			int files = 0;
			while (directories.Count > 0)
			{
				foreach (string entry in Directory.EnumerateFileSystemEntries(directories.Pop()))
				{
					FileAttributes attributes = File.GetAttributes(entry);
					if ((attributes & FileAttributes.ReparsePoint) != 0)
						return false;
					if ((attributes & FileAttributes.Directory) != 0)
						directories.Push(entry);
					else
					{
						string relative = entry.Substring(root.Length + 1);
						if (!expected.TryGetValue(relative, out string hash) || DarkSoulsRemasteredGameFiles.HashFile(entry) != hash)
							return false;
						files++;
					}
				}
			}
			return files == expected.Count;
		}

		/// <summary>Records the intended live operation before allowing the external program to write.</summary>
		public void Begin()
		{
			RequireClosed();
			var game = DarkSoulsRemasteredGameFiles.Read(GameRoot);
			if (!game.Backups.SetEquals(_state.Originals.Keys) ||
				_state.ExecutableHash != DarkSoulsRemasteredGameFiles.HashFile(Path.Combine(GameRoot, DataDrivenDarkSoulsRemasteredGameMode.ExecutableName)))
				throw ReviewRequired(GameRoot);
			foreach (var original in _state.Originals)
				if (!Matches(GameRoot, original.Key + DarkSoulsRemasteredGameFiles.BackupSuffix, original.Value) ||
					!Matches(GameRoot, original.Key, _state.Outputs[original.Key]))
					throw ReviewRequired(original.Key);
			if (!RestoreFirst)
			{
				DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(OverridePath);
				if (!DirectoryMatches(OverridePath, _inputs))
					throw ReviewRequired(OverridePath);
			}

			_state.Before = RestoreFirst ? NewManifest() : _targets.ToDictionary(path => path,
				path => DarkSoulsRemasteredGameFiles.HashFile(Path.Combine(GameRoot, path)), StringComparer.OrdinalIgnoreCase);
			_state.Pending = true;
			WriteState();
		}

		/// <summary>Checks the outcome after the user confirms the TPUP log.</summary>
		public void Confirm()
		{
			var game = DarkSoulsRemasteredGameFiles.Read(GameRoot);
			if (_state.ExecutableHash != DarkSoulsRemasteredGameFiles.HashFile(Path.Combine(GameRoot, DataDrivenDarkSoulsRemasteredGameMode.ExecutableName)))
				throw ReviewRequired(GameRoot);

			if (RestoreFirst)
			{
				if (game.Backups.Count != 0 || _state.Originals.Any(pair => !Matches(GameRoot, pair.Key, pair.Value)))
					throw ReviewRequired(GameRoot);
				_state.Originals.Clear();
				_state.Outputs.Clear();
				_state.Inputs = NewManifest();
			}
			else
			{
				if (game.Backups.Count == 0 || !_state.Originals.Keys.All(game.Backups.Contains))
					throw ReviewRequired(GameRoot);

				var originals = NewManifest();
				var outputs = NewManifest();
				foreach (string file in game.Backups)
				{
					if ((!_state.Originals.TryGetValue(file, out string original) && !_state.Before.TryGetValue(file, out original)) ||
						!Matches(GameRoot, file + DarkSoulsRemasteredGameFiles.BackupSuffix, original))
						throw ReviewRequired(file);
					originals.Add(file, original);
					outputs.Add(file, DarkSoulsRemasteredGameFiles.HashFile(Path.Combine(GameRoot, file)));
				}
				foreach (var file in _state.Before)
					if (!originals.ContainsKey(file.Key) && !Matches(GameRoot, file.Key, file.Value))
						throw ReviewRequired(file.Key);

				_state.Originals = originals;
				_state.Outputs = outputs;
				_state.Inputs = _inputs;
			}

			_state.Pending = false;
			_state.Before.Clear();
			WriteState();
		}

		/// <summary>Blocks stock TPUP while the game or another TPUP session is open.</summary>
		internal static void RequireClosed()
		{
			foreach (string name in new[] { "DarkSoulsRemastered", "DSR-TPUP" })
			{
				Process[] running = Process.GetProcessesByName(name);
				try
				{
					if (running.Length > 0)
						throw new InvalidOperationException(LanguageManager.Format("DarkSoulsRemastered.Repack.CloseProcess",
							"Close {0} before using this action.", name));
				}
				finally
				{
					foreach (Process process in running)
						process.Dispose();
				}
			}
		}

		/// <summary>Checks the volume containing a contemplated output before copying.</summary>
		private static void RequireSpace(string path, long bytes)
		{
			if (new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace < bytes)
				throw new IOException(LanguageManager.Format("DarkSoulsRemastered.Repack.DiskSpace",
					"There is insufficient free space for the texture operation on {0}.", Path.GetPathRoot(path)));
		}

		/// <summary>Loads the local evidence without treating an invalid record as a clean game.</summary>
		private State ReadState(string executableHash)
		{
			if (!File.Exists(_statePath))
				return new State { Version = 1, ExecutableHash = executableHash };
			DarkSoulsRemasteredGameFiles.RequireUnlinkedPath(_statePath);
			State state = JsonConvert.DeserializeObject<State>(File.ReadAllText(_statePath));
			if (state == null || state.Version != 1)
				throw ReviewRequired(_statePath);
			state.Inputs = ValidateManifest(state.Inputs);
			state.Originals = ValidateManifest(state.Originals);
			state.Outputs = ValidateManifest(state.Outputs);
			state.Before = ValidateManifest(state.Before);
			state.Export = ValidateManifest(state.Export);
			return state;
		}

		/// <summary>Validates recorded paths before resolving any filesystem access.</summary>
		private Dictionary<string, string> ValidateManifest(Dictionary<string, string> stored)
		{
			if (stored == null)
				throw ReviewRequired(_statePath);
			var result = NewManifest();
			foreach (var pair in stored)
			{
				if (!ManagedContentPath.TryParse(pair.Key, out string[] parts) || pair.Key != String.Join("\\", parts) ||
					pair.Value == null || pair.Value.Length != 64 || result.ContainsKey(pair.Key))
					throw ReviewRequired(_statePath);
				result.Add(pair.Key, pair.Value);
			}
			return result;
		}

		/// <summary>Atomically publishes the operation state in the same directory.</summary>
		private void WriteState()
		{
			string temporary = _statePath + "." + Guid.NewGuid().ToString("N");
			try
			{
				File.WriteAllText(temporary, JsonConvert.SerializeObject(_state), Encoding.UTF8);
				if (File.Exists(_statePath))
					File.Replace(temporary, _statePath, null);
				else
					File.Move(temporary, _statePath);
			}
			finally
			{
				File.Delete(temporary);
			}
		}

		private static Dictionary<string, string> NewManifest() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		private static bool SameManifest(Dictionary<string, string> left, Dictionary<string, string> right)
		{
			return left.Count == right.Count && left.All(file => right.TryGetValue(file.Key, out string hash) && hash == file.Value);
		}

		private static bool Matches(string root, string relative, string hash)
		{
			string path = Path.Combine(root, relative);
			return File.Exists(path) && DarkSoulsRemasteredGameFiles.HashFile(path) == hash;
		}

		private static InvalidDataException ReviewRequired(string path)
		{
			return new InvalidDataException(LanguageManager.Format("DarkSoulsRemastered.Repack.ReviewRequired",
				"The game files or TPUP backups require review. Preserve your backups and check the game installation before retrying. Location: {0}", path));
		}
	}
}
