using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Nexus.Client.Games.ManagedContent;
using Nexus.Client.ModManagement;
using Nexus.Client.Mods;
using Nexus.Client.Util;
using Nexus.Client.Util.Localization;

namespace Nexus.Client.Games.DataDriven
{
	/// <summary>Deploys TPUP inputs through NMM's ordinary file ownership and keeps the executable directory separate.</summary>
	internal sealed class DataDrivenDarkSoulsRemasteredGameMode : DataDrivenGameMode, IReviewedBasicInstallMappingProvider
	{
		internal const string Profile = "darksoulsremastered";
		internal const string GameId = "DarkSoulsRemastered";
		internal const string ExecutableName = "DarkSoulsRemastered.exe";
		internal const string InputPath = @"{LocalApplicationData}\NMMCE\{ModeId}\Texture Inputs";
		internal const string OverrideFolder = "Texture Override";

		private static readonly HashSet<string> IgnoredFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			"readme.txt", "read me.txt", "readme.md", "license.txt", "changelog.txt", "desktop.ini"
		};

		/// <summary>Uses the shared data-driven discovery, launcher and settings.</summary>
		public DataDrivenDarkSoulsRemasteredGameMode(IEnvironmentInfo environment, FileUtil fileUtility, GameModeDefinition definition)
			: base(environment, fileUtility, definition)
		{
		}

		/// <summary>Validates the operation before native registration or scripted execution.</summary>
		internal static void RequireTextureInstall(IMod mod, ModInstallContext context, bool hasRecipe)
		{
			if (mod.HasInstallScript || hasRecipe || context.InstallRoot != ModInstallRoot.Data)
				throw new InvalidDataException(LanguageManager.Get("DarkSoulsRemastered.Install.BasicOnly",
					"This game mode installs loose TPUP texture packs. Scripted installers, recipes and game-root installs are unsupported."));
			if (String.Equals(mod.Id, "9", StringComparison.Ordinal))
				throw new InvalidDataException(LanguageManager.Get("DarkSoulsRemastered.Install.UseToolSetup",
					"Use TPUP setup from Supported Tools to install the packer itself."));
		}

		/// <summary>Maps the complete selected pack to normalized TPUP paths for either install method.</summary>
		public IReadOnlyList<KeyValuePair<string, string>> MapBasicInstallFiles(IMod mod, ModInstallContext installContext,
			IEnumerable<KeyValuePair<string, string>> selectedFiles)
		{
			RequireTextureInstall(mod, installContext, false);
			ManagedContentInstallSelection selection = ManagedContentInstallSelection.Create(mod, installContext, selectedFiles, ModeId);
			return MapTextures(selection.Files, GameModeEnvironmentInfo.ExecutablePath);
		}

		/// <summary>Recognizes one common archive wrapper and preserves every container and texture name.</summary>
		internal static IReadOnlyList<KeyValuePair<string, string>> MapTextures(
			IEnumerable<KeyValuePair<string, string>> files, string gameRoot)
		{
			var containers = DarkSoulsRemasteredGameFiles.Read(gameRoot).Containers;
			var payload = new List<KeyValuePair<string, string[]>>();
			foreach (KeyValuePair<string, string> file in files)
			{
				string[] parts;
				if (!ManagedContentPath.TryParse(file.Value ?? file.Key, out parts))
					throw InvalidTexture(file.Key);
				if (IgnoredFileNames.Contains(parts[parts.Length - 1]))
					continue;
				if (!IsTexture(parts[parts.Length - 1]) && !IsPng(parts[parts.Length - 1]))
					throw InvalidTexture(file.Key);
				payload.Add(new KeyValuePair<string, string[]>(file.Key, parts));
			}
			if (!payload.Any(file => IsTexture(file.Value[file.Value.Length - 1])))
				throw new InvalidDataException(LanguageManager.Get("DarkSoulsRemastered.Install.NoTextures",
					"The pack contains no DDS or DDS2 textures that TPUP can apply."));

			// A FOMOD import may already have removed the common wrapper. Try the intact layout first.
			for (int offset = 0; offset <= 2; offset++)
			{
				if (payload.Any(file => file.Value.Length <= offset + 1) ||
					payload.Any(file => !file.Value.Take(offset).SequenceEqual(payload[0].Value.Take(offset), StringComparer.OrdinalIgnoreCase)))
					break;

				int start = offset + (String.Equals(payload[0].Value[offset], OverrideFolder, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
				var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				var mapped = new List<KeyValuePair<string, string>>();
				var unusedImages = new List<string>();
				foreach (KeyValuePair<string, string[]> file in payload)
				{
					if (file.Value.Length < start + 2 ||
						(start > offset && !String.Equals(file.Value[offset], OverrideFolder, StringComparison.OrdinalIgnoreCase)))
						break;
					string target = String.Join("\\", file.Value.Skip(start));
					if (!containers.ContainsKey(Path.GetDirectoryName(target)))
						break;
					// Maps Part 01 includes a PNG alongside its DDS inputs. Stock TPUP only opens DDS or DDS2.
					if (IsPng(target))
					{
						unusedImages.Add(file.Key);
						continue;
					}
					if (!targets.Add(TextureIdentity(target)))
						throw InvalidTexture(target);
					mapped.Add(new KeyValuePair<string, string>(file.Key, target));
				}
				if (mapped.Count + unusedImages.Count == payload.Count)
				{
					foreach (string path in unusedImages)
						Trace.TraceInformation("Leaving PNG outside TPUP deployment because stock TPUP does not read it: {0}", path);
					return mapped.AsReadOnly();
				}
			}
			throw InvalidTexture(payload[0].Key);
		}

		/// <summary>Preserves saved native targets during uninstall and relinking without inspecting the archive again.</summary>
		public override string GetModFormatAdjustedPath(IModFormat format, string path, bool ignoreIfPresent)
		{
			string[] parts;
			return ManagedContentPath.TryParse(path, out parts) && parts.Length > 1 && IsTexture(parts[parts.Length - 1])
				? String.Join("\\", parts) : String.Empty;
		}

		/// <summary>Uses the same canonical destination for mod-aware native operations.</summary>
		public override string GetModFormatAdjustedPath(IModFormat format, string path, IMod mod, bool ignoreIfPresent)
		{
			return GetModFormatAdjustedPath(format, path, ignoreIfPresent);
		}

		/// <summary>Recognizes the formats the stock TPUP matcher reads.</summary>
		internal static bool IsTexture(string path)
		{
			return path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ||
				path.EndsWith(".dds2", StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>Recognizes loose PNG images that TPUP skips in a verified texture container folder.</summary>
		private static bool IsPng(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

		/// <summary>Identifies both supported extensions as the same texture slot.</summary>
		internal static string TextureIdentity(string path)
		{
			return path.EndsWith(".dds2", StringComparison.OrdinalIgnoreCase) ? path.Substring(0, path.Length - 1) : path;
		}

		/// <summary>Reports an unrecognized or conflicting selected payload.</summary>
		private static InvalidDataException InvalidTexture(string path)
		{
			return new InvalidDataException(LanguageManager.Format("DarkSoulsRemastered.Install.UnsupportedTexture",
				"The archive is not a supported TPUP texture pack. Check for duplicate textures, packed game files or an unrecognized texture path. File: {0}", path));
		}
	}
}
