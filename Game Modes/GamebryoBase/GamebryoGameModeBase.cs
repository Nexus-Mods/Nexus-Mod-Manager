using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using ChinhDo.Transactions;
using Nexus.Client.Games.Gamebryo.ModManagement;
using Nexus.Client.Games.Gamebryo.PluginManagement;
using Nexus.Client.Games.Gamebryo.PluginManagement.Sorter;
using Nexus.Client.Games.Gamebryo.PluginManagement.LoadOrder;
using Nexus.Client.Games.Gamebryo.PluginManagement.InstallationLog;
using Nexus.Client.Games.Gamebryo.PluginManagement.OrderLog;
using Nexus.Client.Games.Gamebryo.Settings;
using Nexus.Client.Games.Gamebryo.Settings.UI;
using Nexus.Client.Games.Gamebryo.Updating;
using Nexus.Client.ModManagement;
using Nexus.Client.ModManagement.InstallationLog;
using Nexus.Client.Mods;
using Nexus.Client.PluginManagement;
using Nexus.Client.PluginManagement.InstallationLog;
using Nexus.Client.PluginManagement.OrderLog;
using Nexus.Client.Plugins;
using Nexus.Client.Settings.UI;
using Nexus.Client.Updating;
using Nexus.Client.Util;

namespace Nexus.Client.Games.Gamebryo
{
	/// <summary>
	/// Provides information required for the programme to manage Gamebryo based game plugins and mods.
	/// </summary>
	public abstract class GamebryoGameModeBase : GameModeBase
	{
		private GamebryoPluginFactory m_pgfPluginFactory = null;
		private GamebryoActivePluginLogSerializer m_apsActivePluginLogSerializer = null;
		private GamebryoPluginDiscoverer m_pdvPluginDiscoverer = null;
		private GamebryoPluginOrderLogSerializer m_posPluginOrderSerializer = null;
		private GamebryoPluginOrderValidator m_povPluginOrderValidator = null;
		private const Int32 m_intMaxAllowedPlugins = 255;

		#region Properties

		/// <summary>
		/// Gets the list of possible script extender executable files for the game.
		/// </summary>
		/// <value>The list of possible script extender executable files for the game.</value>
		protected abstract string[] ScriptExtenderExecutables { get; }

		/// <summary>
		/// Gets the version of the installed game.
		/// </summary>
		/// <value>The version of the installed game.</value>
		public override Version GameVersion
		{
			get
			{
				string strFullPath = null;

				foreach (string strExecutable in GameExecutables)
				{
					strFullPath = Path.Combine(GameModeEnvironmentInfo.InstallationPath, strExecutable);

					if (File.Exists(strFullPath))
					{
						return new Version(FileVersionInfo.GetVersionInfo(strFullPath).FileVersion.Replace(", ", "."));
					}
                    else
                    {
                        Trace.TraceError("Could not find version of game executable \"{0}\", file could not be found.", strFullPath);
                    }
				}

				return null;
			}
		}

		/// <summary>
		/// Gets a list of paths to which the game mode writes.
		/// </summary>
		/// <value>A list of paths to which the game mode writes.</value>
		public override IEnumerable<string> WritablePaths
		{
			get
			{
				foreach (string strPlugin in Directory.GetFiles(PluginDirectory, "*.es?", SearchOption.TopDirectoryOnly))
					yield return strPlugin;
				foreach (string strPath in SettingsFiles)
					yield return strPath;
			}
		}

		/// <summary>
		/// Gets whether the game mode uses plugins.
		/// </summary>
		/// <remarks>
		/// This indicates whether the game mode used plugins that are
		/// installed by mods, or simply used mods, without
		/// plugins.
		/// 
		/// In games that use mods only, the installation of a mods package
		/// is sufficient to add the functionality to the game. The game
		/// will often have no concept of managable game modifications.
		/// 
		/// In games that use plugins, mods can install files that directly
		/// affect the game (similar to the mod-free use case), but can also
		/// install plugins that can be managed (for example activated/reordered)
		/// after the mod is installed.
		/// </remarks>
		/// <value>Whether the game mode uses plugins.</value>
		public override bool UsesPlugins
		{
			get
			{
				return true;
			}
		}

		/// <summary>
		/// Gets whether the game mode supports the automatic sorting
		/// functionality for plugins.
		/// </summary>
		/// <summary>
		/// Gets the plugin-management policy used by Gamebryo plugin discovery, validation, and persistence.
		/// </summary>
		public override PluginManagementPolicy PluginManagementPolicy
		{
			get
			{
				PluginManagementPolicy policy = base.PluginManagementPolicy;
				ApplyGamebryoPersistencePolicy(policy);
				return policy;
			}
		}

		private void ApplyGamebryoPersistencePolicy(PluginManagementPolicy policy)
		{
			if (policy == null)
				return;

			policy.AppDataGameFolderName = ModeId;
			policy.UseTimestampOrder = false;
			policy.IgnoreOfficialPlugins = false;
			policy.ForcedReadOnly = false;
			policy.SingleFileManagement = false;
			policy.OfficialPluginsAreImplicitlyActive = false;
			policy.LoadOrderInPluginDirectory = false;
			policy.ShowStarfieldCustomPluginsHeader = false;
			if (String.IsNullOrEmpty(policy.ActiveMarker))
				policy.ActiveMarker = "*";

			switch (ModeId)
			{
				case "Oblivion":
				case "Fallout3":
				case "FalloutNV":
					policy.PersistenceStrategy = "timestamp";
					policy.UseTimestampOrder = true;
					break;
				case "Skyrim":
				case "Enderal":
					policy.PersistenceStrategy = "loadorder";
					break;
				case "Fallout4":
					ApplyFallout4PersistencePolicy(policy);
					break;
				case "Fallout4VR":
					policy.PersistenceStrategy = "singleFile";
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = true;
					break;
				case "SkyrimSE":
					policy.AddForcedActivePlugin("_ResourcePack.esl");
					policy.PersistenceStrategy = "singleFile";
					policy.AppDataGameFolderName = "Skyrim Special Edition";
					policy.IgnoreOfficialPlugins = true;
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = true;
					break;
				case "SkyrimGOG":
					policy.AddForcedActivePlugin("_ResourcePack.esl");
					policy.PersistenceStrategy = "singleFile";
					policy.AppDataGameFolderName = "Skyrim Special Edition GOG";
					policy.IgnoreOfficialPlugins = true;
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = true;
					break;
				case "SkyrimVR":
					policy.PersistenceStrategy = "singleFile";
					policy.AppDataGameFolderName = "Skyrim VR";
					policy.IgnoreOfficialPlugins = true;
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = true;
					break;
				case "enderalspecialedition":
					policy.PersistenceStrategy = "singleFile";
					policy.AppDataGameFolderName = "Enderal Special Edition";
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = true;
					break;
				case "Starfield":
					policy.PersistenceStrategy = "singleFile";
					policy.AppDataGameFolderName = "Starfield";
					policy.IgnoreOfficialPlugins = true;
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = true;
					ApplyStarfieldPersistencePolicy(policy);
					break;
				case "OblivionRemastered":
					policy.PersistenceStrategy = "pluginDirectory";
					policy.OfficialPluginsAreImplicitlyActive = true;
					policy.LoadOrderInPluginDirectory = true;
					break;
			}
		}

		private void ApplyFallout4PersistencePolicy(PluginManagementPolicy policy)
		{
			try
			{
				policy.PersistenceStrategy = "singleFile";
				policy.IgnoreOfficialPlugins = true;
				if (GameVersion >= new Version(1, 5, 0, 0))
				{
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = GameVersion >= new Version(1, 5, 154, 0);
					policy.ForcedReadOnly = GameVersion < new Version(1, 5, 154, 0);
				}
				else if (GameVersion < new Version(1, 0, 0, 0))
				{
					policy.SingleFileManagement = true;
					policy.OfficialPluginsAreImplicitlyActive = true;
					policy.ForcedReadOnly = false;
				}
				else
				{
					policy.PersistenceStrategy = "loadorder";
					policy.SingleFileManagement = false;
					policy.OfficialPluginsAreImplicitlyActive = false;
					policy.ForcedReadOnly = true;
				}
			}
			catch (ArgumentNullException e)
			{
				FileNotFoundException ex = new FileNotFoundException("Could not initialize Fallout4 Game Mode: Could not find the Fallout 4 executable.", Path.Combine(ExecutablePath, "Fallout4.exe"), e);
				TraceUtil.TraceException(ex);
				throw ex;
			}
		}

		private void ApplyStarfieldPersistencePolicy(PluginManagementPolicy policy)
		{
			try
			{
				policy.ShowStarfieldCustomPluginsHeader = GameVersion >= new Version(1, 12, 30, 0);
			}
			catch (ArgumentNullException e)
			{
				FileNotFoundException ex = new FileNotFoundException("Could not initialize Starfield Game Mode: Could not find the Starfield executable.", Path.Combine(ExecutablePath, "Starfield.exe"), e);
				TraceUtil.TraceException(ex);
				throw ex;
			}
		}
		public override bool SupportsPluginAutoSorting
		{
			get
			{
				return true;
			}
		}

		/// <summary>
		/// Gets the installed version of the script extender.
		/// </summary>
		/// <remarks>
		/// <c>null</c> is returned if the script extender is not installed.
		/// </remarks>
		/// <value>The installed version of the script extender.</value>
		public virtual Version ScriptExtenderVersion
		{
			get
			{
				string strFullPath = null;

				foreach (string strExecutable in ScriptExtenderExecutables)
				{
					strFullPath = Path.Combine(GameModeEnvironmentInfo.InstallationPath, strExecutable);

					if (File.Exists(strFullPath))
                    {
						return new Version(FileVersionInfo.GetVersionInfo(strFullPath).FileVersion.Replace(", ", "."));
					}
                    else
                    {
                        Trace.TraceError("Could not find version of script extender \"{0}\", file could not be found.", strFullPath);
                    }
				}

				return null;
			}
		}

		/// <summary>
		/// Gets the path to the per user game data.
		/// </summary>
		/// <value>The path to the per user game data.</value>
		public abstract string UserGameDataPath { get; }

		/// <summary>Recognizes this game's configured script extender among exact outputs already prepared by a Collection.</summary>
		public bool IsScriptExtenderPrepared(IModInstallationConditionEnvironment environment)
		{
			if (environment == null) return false;
			foreach (string executable in ScriptExtenderExecutables)
			{
				bool exists;
				if (environment.TryGetDataFileExists(ModDeploymentRoot.GameRoot, executable, out exists) && exists) return true;
			}
			return false;
		}
        		
		/// <summary>
		/// Gets the max allowed number of active plugins.
		/// </summary>
		/// <value>The max allowed number of active plugins (0 if there's no limit).</value>
		public override Int32 MaxAllowedActivePluginsCount
		{
			get
			{
				return m_intMaxAllowedPlugins;
			}
		}

		/// <summary>
		/// Gets the paths of the INI files that can be edited while managing the game.
		/// </summary>
		/// <value>The paths of the INI files that can be edited while managing the game.</value>
		public GamebryoSettingsFiles SettingsFiles { get; private set; }

		/// <summary>
		/// Gets the plugin sorter.
		/// </summary>
		/// <value>The plugin sorter.</value>
		protected PluginSorter PluginSorter { get; private set; }

		/// <summary>
		/// Gets the plugin loadorder manager.
		/// </summary>
		/// <value>The plugin loadorder manager.</value>
		public override ILoadOrderManager LoadOrderManager
		{
			get
			{
				return PluginOrderManager;
			}
		}

		/// <summary>
		/// Gets the plugin loadorder manager.
		/// </summary>
		/// <value>The plugin loadorder manager.</value>
		protected PluginOrderManager PluginOrderManager { get; private set; }

		/// <summary>
		/// Whether the plugin sorter is properly initialized.
		/// </summary>
		public override bool PluginSorterInitialized
		{
			get
			{
				return PluginSorter.Initialized;
			}
		}

		#endregion

		#region Constructors

		/// <summary>
		/// A simple constructor that initializes the object with the given values.
		/// </summary>
		/// <param name="p_eifEnvironmentInfo">The application's environment info.</param>
		/// <param name="p_futFileUtility">The file utility class to be used by the game mode.</param>
		public GamebryoGameModeBase(IEnvironmentInfo p_eifEnvironmentInfo, FileUtil p_futFileUtility)
			: base(p_eifEnvironmentInfo)
		{
			SettingsFiles = CreateSettingsFileContainer();
			SetupSettingsFiles();
			SettingsGroupViews = new List<ISettingsGroupView>();
			GeneralSettingsGroup gsgGeneralSettings = new GeneralSettingsGroup(p_eifEnvironmentInfo, this);
			((List<ISettingsGroupView>)SettingsGroupViews).Add(new GeneralSettingsPage(gsgGeneralSettings));
			SetupPluginManagement(p_futFileUtility);
		}

		#endregion

		#region Initialization

		/// <summary>
		/// Instantiates the container to use to store the list of settings files.
		/// </summary>
		/// <returns>The container to use to store the list of settings files.</returns>
		protected abstract GamebryoSettingsFiles CreateSettingsFileContainer();

		/// <summary>
		/// Adds the settings files to the game mode's list.
		/// </summary>
		protected virtual void SetupSettingsFiles()
		{
			SettingsFiles.RendererFilePath = Path.Combine(UserGameDataPath, "RendererInfo.txt");
			SettingsFiles.PluginsFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), String.Format("{0}/plugins.txt", ModeId));
			if (!File.Exists(SettingsFiles.PluginsFilePath))
			{
				string strDirectory = Path.GetDirectoryName(SettingsFiles.PluginsFilePath);
				if (!Directory.Exists(strDirectory))
					Directory.CreateDirectory(strDirectory);
				File.Create(SettingsFiles.PluginsFilePath).Close();
			}
		}

		/// <summary>
		/// Setup for the plugin management libraries.
		/// </summary>
		protected virtual void SetupPluginManagement(FileUtil p_futFileUtility)
		{
			string strPath = EnvironmentInfo.ApplicationPersonalDataFolderPath;
			strPath = Path.Combine(Path.Combine(Path.Combine(strPath, "loot"), ModeId), "masterlist.yaml");

			if (SupportsPluginAutoSorting)
			{
				ManageMasterlistFile(strPath, false);

				try
				{
					PluginSorter = new PluginSorter(EnvironmentInfo, this, p_futFileUtility, strPath);
				}
				catch (NotSupportedException)
				{
					ManageMasterlistFile(strPath, true);
					PluginSorter = new PluginSorter(EnvironmentInfo, this, p_futFileUtility, strPath);
				}
			}

			PluginOrderManager = new PluginOrderManager(EnvironmentInfo, this, p_futFileUtility);
		}

		private void ManageMasterlistFile(string p_strPath, bool p_booOverwrite)
		{
			if (p_booOverwrite)
				if (File.Exists(p_strPath))
					FileUtil.ForceDelete(p_strPath);

			if (!File.Exists(p_strPath))
			{
				if (!Directory.Exists(p_strPath))
					Directory.CreateDirectory(Path.GetDirectoryName(p_strPath));

				using (Stream masterlist = new MemoryStream(Properties.Resources.masterlist))
				{
					using (ZipArchive archive = new ZipArchive(masterlist, ZipArchiveMode.Read))
					{
						archive.GetEntry(String.Format("{0}.yaml", ModeId.ToLower())).ExtractToFile(p_strPath);
					}
				}
			}
		}

		#endregion

		#region Plugin Management

		/// <summary>
		/// Gets the factory that builds plugins for this game mode.
		/// </summary>
		/// <returns>The factory that builds plugins for this game mode.</returns>
		public override IPluginFactory GetPluginFactory()
		{
			if (m_pgfPluginFactory == null)
				m_pgfPluginFactory = new GamebryoPluginFactory(PluginDirectory, LoadOrderManager, PluginManagementPolicy);
			return m_pgfPluginFactory;
		}

		/// <summary>
		/// Gets the serailizer that serializes and deserializes the list of active plugins
		/// for this game mode.
		/// </summary>
		/// <param name="p_polPluginOrderLog">The <see cref="IPluginOrderLog"/> tracking plugin order for the current game mode.</param>
		/// <returns>The serailizer that serializes and deserializes the list of active plugins
		/// for this game mode.</returns>
		public override IActivePluginLogSerializer GetActivePluginLogSerializer(IPluginOrderLog p_polPluginOrderLog)
		{
			if (m_apsActivePluginLogSerializer == null)
				m_apsActivePluginLogSerializer = new GamebryoActivePluginLogSerializer(this, p_polPluginOrderLog, PluginOrderManager);
			return m_apsActivePluginLogSerializer;
		}

		/// <summary>
		/// Gets the discoverer to use to find the plugins managed by this game mode.
		/// </summary>
		/// <returns>The discoverer to use to find the plugins managed by this game mode.</returns>
		public override IPluginDiscoverer GetPluginDiscoverer()
		{
			if (m_pdvPluginDiscoverer == null)
				m_pdvPluginDiscoverer = new GamebryoPluginDiscoverer(PluginDirectory);
			return m_pdvPluginDiscoverer;
		}

		/// <summary>
		/// Gets the serializer that serializes and deserializes the plugin order
		/// for this game mode.
		/// </summary>
		/// <returns>The serailizer that serializes and deserializes the plugin order
		/// for this game mode.</returns>
		public override IPluginOrderLogSerializer GetPluginOrderLogSerializer()
		{
			if (m_posPluginOrderSerializer == null)
				m_posPluginOrderSerializer = new GamebryoPluginOrderLogSerializer(PluginOrderManager, PluginSorter);
			return m_posPluginOrderSerializer;
		}

		/// <summary>
		/// Gets the object that validates plugin order for this game mode.
		/// </summary>
		/// <returns>The object that validates plugin order for this game mode.</returns>
		public override IPluginOrderValidator GetPluginOrderValidator()
		{
			if (m_povPluginOrderValidator == null)
				m_povPluginOrderValidator = new GamebryoPluginOrderValidator(OrderedCriticalPluginNames);
			return m_povPluginOrderValidator;
		}

		#endregion

		#region Game Specific Value Management

		/// <summary>
		/// Gets the installer to use to install game specific values.
		/// </summary>
		/// <param name="p_modMod">The mod being installed.</param>
		/// <param name="p_ilgInstallLog">The install log to use to log the installation of the game specific values.</param>
		/// <param name="p_tfmFileManager">The transactional file manager to use to interact with the file system.</param>
		/// <returns>The installer to use to manage game specific values, or <c>null</c> if the game mode does not
		/// install any game specific values.</returns>
		/// <param name="p_futFileUtility">The file utility class.</param>
		/// <param name="p_dlgOverwriteConfirmationDelegate">The method to call in order to confirm an overwrite.</param>
		public override IGameSpecificValueInstaller GetGameSpecificValueInstaller(IMod p_modMod, IInstallLog p_ilgInstallLog, TxFileManager p_tfmFileManager, FileUtil p_futFileUtility, ConfirmItemOverwriteDelegate p_dlgOverwriteConfirmationDelegate)
		{
			return new GamebryoGameSpecificValueInstaller(p_modMod, GameModeEnvironmentInfo, p_ilgInstallLog, p_tfmFileManager, p_futFileUtility, p_dlgOverwriteConfirmationDelegate);
		}

		/// <summary>
		/// Gets the installer to use to upgrade game specific values.
		/// </summary>
		/// <param name="p_modMod">The mod being upgraded.</param>
		/// <param name="p_ilgInstallLog">The install log to use to log the installation of the game specific values.</param>
		/// <param name="p_tfmFileManager">The transactional file manager to use to interact with the file system.</param>
		/// <returns>The installer to use to manage game specific values, or <c>null</c> if the game mode does not
		/// install any game specific values.</returns>
		/// <param name="p_futFileUtility">The file utility class.</param>
		/// <param name="p_dlgOverwriteConfirmationDelegate">The method to call in order to confirm an overwrite.</param>
		public override IGameSpecificValueInstaller GetGameSpecificValueUpgradeInstaller(IMod p_modMod, IInstallLog p_ilgInstallLog, TxFileManager p_tfmFileManager, FileUtil p_futFileUtility, ConfirmItemOverwriteDelegate p_dlgOverwriteConfirmationDelegate)
		{
			return new GamebryoGameSpecificValueInstaller(p_modMod, GameModeEnvironmentInfo, p_ilgInstallLog, p_tfmFileManager, p_futFileUtility, p_dlgOverwriteConfirmationDelegate);
		}

		#endregion

		/// <summary>
		/// Gets the updaters used by the game mode.
		/// </summary>
		/// <returns>The updaters used by the game mode.</returns>
		public override IEnumerable<IUpdater> GetUpdaters()
		{
			PluginSorterUpdater pupUpdater = new PluginSorterUpdater(EnvironmentInfo, PluginSorter);
			yield return pupUpdater;
		}

		public override bool SupportsGameRootModInstall
		{
			get
			{
				return true;
			}
		}

		/// <summary>
		/// Adjusts the given path to be relative to the installation path of the game mode.
		/// </summary>
		/// <remarks>
		/// This is basically a hack to allow older FOMod/OMods to work. Older FOMods assumed
		/// the installation path of Fallout games to be &lt;games>/data, but this new manager specifies
		/// the installation path to be &lt;games>. This breaks the older FOMods, so this method can detect
		/// the older FOMods (or other mod formats that needs massaging), and adjusts the given path
		/// to be relative to the new instaalation path to make things work.
		/// </remarks>
		/// <param name="p_mftModFormat">The mod format for which to adjust the path.</param>
		/// <param name="p_strPath">The path to adjust</param>
		/// <param name="p_booIgnoreIfPresent">Whether to ignore the path if the specific root is already present</param>
		/// <returns>The given path, adjusted to be relative to the installation path of the game mode.</returns>
		public override string GetModFormatAdjustedPath(IModFormat p_mftModFormat, string p_strPath, bool p_booIgnoreIfPresent)
		{
			if ((p_mftModFormat != null) && (p_mftModFormat.Id.Equals("FOMod") || p_mftModFormat.Id.Equals("OMod")))
			{
				if (p_booIgnoreIfPresent && !String.IsNullOrEmpty(p_strPath) && (p_strPath.StartsWith("Data" + Path.DirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase) || p_strPath.StartsWith("Data" + Path.AltDirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase)))
					return p_strPath.Substring(5);
				else if (!p_booIgnoreIfPresent && !String.IsNullOrEmpty(p_strPath) && !p_strPath.StartsWith("Data" + Path.DirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase) && !p_strPath.StartsWith("Data" + Path.AltDirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase))
					return Path.Combine("Data", p_strPath ?? "");
				else if (!p_booIgnoreIfPresent && String.IsNullOrEmpty(p_strPath))
					return Path.Combine("Data", p_strPath ?? "");
			}
			else if (p_mftModFormat == null)
			{
				if (p_booIgnoreIfPresent && !String.IsNullOrEmpty(p_strPath) && (p_strPath.StartsWith("Data" + Path.DirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase) || p_strPath.StartsWith("Data" + Path.AltDirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase)))
					return p_strPath.Substring(5);
				else if (!p_booIgnoreIfPresent && !String.IsNullOrEmpty(p_strPath) && !p_strPath.StartsWith("Data" + Path.DirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase) && !p_strPath.StartsWith("Data" + Path.AltDirectorySeparatorChar, System.StringComparison.InvariantCultureIgnoreCase))
					return Path.Combine("Data", p_strPath ?? "");
				else if (!p_booIgnoreIfPresent && String.IsNullOrEmpty(p_strPath))
					return Path.Combine("Data", p_strPath ?? "");
			}

			return p_strPath;
		}

		/// <summary>
		/// Sorts the plugins.
		/// </summary>
		/// <param name="p_lstPlugins">The list of plugin to order.</param>
		public override string[] SortPlugins(IList<Plugin> p_lstPlugins)
		{
			string strPath = EnvironmentInfo.ApplicationPersonalDataFolderPath;
			strPath = Path.Combine(Path.Combine(Path.Combine(strPath, "loot"), ModeId), "masterlist.yaml");
			if (File.Exists(strPath))
			{
				return m_posPluginOrderSerializer.SortPlugins(p_lstPlugins);
			}

			return null;
		}

		/// <summary>
		/// Checks whether the file's type requires a hardlink for the current game mode.
		/// </summary>
		/// <returns>Whether the file's type requires a hardlink for the current game mode.</returns>
		/// <param name="p_strFileName">The filename.</param>
		public override bool HardlinkRequiredFilesType(string p_strFileName)
		{
			string strFileType = Path.GetExtension(p_strFileName);
			return (strFileType.Equals(".esp", StringComparison.InvariantCultureIgnoreCase) || strFileType.Equals(".esl", StringComparison.InvariantCultureIgnoreCase) || strFileType.Equals(".esm", StringComparison.InvariantCultureIgnoreCase)
				|| strFileType.Equals(".bsa", StringComparison.InvariantCultureIgnoreCase) || strFileType.Equals(".mp3", StringComparison.InvariantCultureIgnoreCase) || strFileType.Equals(".BGSM", StringComparison.InvariantCultureIgnoreCase)
				|| strFileType.Equals(".BGEM", StringComparison.InvariantCultureIgnoreCase) || strFileType.Equals(".wav", StringComparison.InvariantCultureIgnoreCase) || strFileType.Equals(".ogg", StringComparison.InvariantCultureIgnoreCase)
				|| strFileType.Equals(".xwm", StringComparison.InvariantCultureIgnoreCase));
		}

		/// <summary>
		/// Disposes of the unamanged resources.
		/// </summary>
		/// <param name="p_booDisposing">Whether the method is being called from the <see cref="IDisposable.Dispose()"/> method.</param>
		protected override void Dispose(bool p_booDisposing)
		{
			if (PluginOrderManager != null)
				PluginOrderManager.Dispose();
		}
	}
}
