namespace Nexus.Client
{
	using System;
	using System.Collections.Generic;
	using System.ComponentModel;
	using System.Drawing;
	using System.IO;
	using System.Linq;
	using System.Windows.Forms;
	using DevExpress.XtraEditors;
	using Nexus.Client.BackgroundTasks;
	using Nexus.Client.DownloadMonitoring;
	using Nexus.Client.DownloadMonitoring.UI;
	using Nexus.Client.Commands;
	using Nexus.Client.CollectionManagement;
	using Nexus.Client.Games;
	using Nexus.Client.Games.DataDriven;
	using Nexus.Client.Games.Tools;
	using Nexus.Client.ModActivationMonitoring;
	using Nexus.Client.ModActivationMonitoring.UI;
	using Nexus.Client.ModManagement;
	using Nexus.Client.ModManagement.UI;
	using Nexus.Client.ModManagement.Witcher3;
	using Nexus.Client.ModManagement.ManagedContent;
	using Nexus.Client.ModRepositories;
	using Nexus.Client.OnlineServices.NexusMods.Collections;
	using Nexus.Client.Mods;
	using Nexus.Client.Plugins;
	using Nexus.Client.PluginManagement;
	using Nexus.Client.PluginManagement.UI;
	using Nexus.Client.Settings;
	using Nexus.Client.Settings.UI;
	using Nexus.Client.UI;
	using Nexus.Client.Updating;
	using Nexus.Client.Util;
	using Nexus.Client.Util.Collections;
	using Nexus.Client.Util.Localization;
	using Nexus.Client.Commands.Generic;
	using Nexus.UI.Controls;
	using System.Configuration;

	/// <summary>
	/// This class encapsulates the data and the operations presented by UI
	/// elements that display the main form.
	/// </summary>
	public class MainFormVM
	{
		#region ProfileSwitchToken
		/// <summary>
		/// Stores the target and rollback state for an in-progress profile switch.
		/// </summary>
		protected class ProfileSwitchToken
		{
			#region Properties

			public bool IsSilent { get; }

			public bool IsRestoring { get; }

			public IModProfile Profile { get; }

			/// <summary>
			/// Gets the profile that was active before the switch started.
			/// </summary>
			public IModProfile PreviousProfile { get; }

			public List<IVirtualModLink> VirtualLinks { get; }

			/// <summary>
			/// Gets the virtual-link snapshot that was active before the switch started.
			/// </summary>
			public List<IVirtualModLink> PreviousVirtualLinks { get; }

			/// <summary>
			/// Gets the method-neutral deployment state requested by the target profile.
			/// </summary>
			public ProfileDeploymentManifest DeploymentManifest { get; }

			/// <summary>
			/// Gets the deployment state captured for the previous profile.
			/// </summary>
			public ProfileDeploymentManifest PreviousDeploymentManifest { get; }

			public List<IVirtualModInfo> MissingMods { get; }

			public List<string> ScriptedMismatchList { get; }

			/// <summary>
			/// Gets scripted variants that must be restored if the switch is rolled back.
			/// </summary>
			public List<string> RollbackScriptedMismatchList { get; }

			public Dictionary<string, string> ProfileDictionary { get; }

			/// <summary>
			/// Gets the serialized settings of the profile that was active before the switch started.
			/// </summary>
			public Dictionary<string, string> PreviousProfileDictionary { get; }

			/// <summary>
			/// Gets the live plugin order and active state captured before the switch started.
			/// </summary>
			public string PreviousLoadOrder { get; }

			/// <summary>Live native order-policy state captured before any outgoing mod is changed.</summary>
			public byte[] PreviousNativeOrder { get; set; }

			#endregion

			/// <summary>
			/// Initializes the state required to complete or roll back a profile switch.
			/// </summary>
			/// <param name="isSilent">Whether the profile switch suppresses normal user prompts.</param>
			/// <param name="isRestoring">Whether the switch is restoring a backup profile.</param>
			/// <param name="modProfile">The target profile.</param>
			/// <param name="previousProfile">The profile active before the switch.</param>
			/// <param name="virtualLinks">The virtual links required by the target profile.</param>
			/// <param name="previousVirtualLinks">The virtual links active before the switch.</param>
			/// <param name="scriptedMismatch">The scripted installers that require reconciliation.</param>
			/// <param name="rollbackScriptedMismatch">The scripted installers that require reconciliation when rolling back.</param>
			/// <param name="missingMods">The target profile mods whose deployed files are missing.</param>
			/// <param name="profiles">The serialized target profile files.</param>
			/// <param name="previousProfiles">The serialized previous profile files.</param>
			/// <param name="previousLoadOrder">The live plugin order and active state captured before switching.</param>
			public ProfileSwitchToken(bool isSilent, bool isRestoring, IModProfile modProfile, IModProfile previousProfile, List<IVirtualModLink> virtualLinks, List<IVirtualModLink> previousVirtualLinks, ProfileDeploymentManifest deploymentManifest, ProfileDeploymentManifest previousDeploymentManifest, List<string> scriptedMismatch, List<string> rollbackScriptedMismatch, List<IVirtualModInfo> missingMods, Dictionary<string, string> profiles, Dictionary<string, string> previousProfiles, string previousLoadOrder)
			{
				IsSilent = isSilent;
				IsRestoring = isRestoring;
				Profile = modProfile;
				PreviousProfile = previousProfile;
				VirtualLinks = virtualLinks;
				PreviousVirtualLinks = previousVirtualLinks;
				DeploymentManifest = deploymentManifest;
				PreviousDeploymentManifest = previousDeploymentManifest;
				MissingMods = missingMods;
				ScriptedMismatchList = scriptedMismatch;
				RollbackScriptedMismatchList = rollbackScriptedMismatch;
				ProfileDictionary = profiles;
				PreviousProfileDictionary = previousProfiles;
				PreviousLoadOrder = previousLoadOrder;
			}
		}

		#endregion

		private const string CHANGE_DEFAULT_GAME_MODE = "__changedefaultgamemode";
		private const string RESCAN_INSTALLED_GAMES = "__rescaninstalledgames";
		private bool m_booIsSwitching;
		private UpdateTask _programUpdateTask;

		#region Events

		/// <summary>
		/// Raised when the program is being updated.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> Updating = delegate { };

		/// <summary>
		/// Raised when switching profiles.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> ProfileSwitching = delegate { };

		/// <summary>
		/// Raised when switching profiles.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> MigratingMods = delegate { };

		/// <summary>
		/// Raised when backuping.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> CreatingBackup = delegate { };

		/// <summary>
		/// Raised when restoring the backup.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> RestoringBackup = delegate { };

		/// <summary>
		/// Raised when Purging Loose Files.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> PurgingLooseFiles = delegate { };

		/// <summary>
		/// Raised when downloading profiles.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> ProfileDownloading = delegate { };

		/// <summary>
		/// Raised when downloading profiles.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> ProfileSharing = delegate { };

		/// <summary>
		/// Raised when rename profiles.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> ProfileRenaming = delegate { };

		/// <summary>
		/// Raised when remove profiles.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> ConfigFilesFixing = delegate { };

		/// <summary>
		/// Raised when remove profiles.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> ProfileRemoving = delegate { };

		/// <summary>
		/// Raised when Check the Online Profile Integrity.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> CheckingOnlineProfileIntegrity = delegate { };

		/// <summary>
		/// Raised when applying an imported loadorder.
		/// </summary>
		public event EventHandler<EventArgs<IBackgroundTask>> ApplyingImportedLoadOrder = delegate { };

		public event EventHandler<EventArgs> AbortedProfileSwitch = delegate { };


		#endregion

		#region Delegates

		/// <summary>
		/// Called when an updater's action needs to be confirmed.
		/// </summary>
		public ConfirmActionMethod ConfirmUpdaterAction = delegate { return true; };

		/// <summary>
		/// Called when an updater's action needs to be confirmed.
		/// </summary>
		public ConfirmRememberedActionMethod ConfirmCloseAfterGameLaunch = delegate (out bool x) { x = false; return true; };

		#endregion

		#region Properties

		#region Commands

		/// <summary>
		/// Gets the command to update the program.
		/// </summary>
		/// <value>The command to update the program.</value>
		public Command UpdateCommand { get; private set; }

		/// <summary>
		/// Gets the command to log in/out of the current mod repository.
		/// </summary>
		/// <value>The command to in/out of the current mod repository.</value>
		public Command ToggleLoginCommand { get; private set; }

		/// <summary>
		/// Gets the commands to change the managed game mode.
		/// </summary>
		/// <value>The commands to change the managed game mode.</value>
		public IEnumerable<Command> ChangeGameModeCommands { get; }

		#endregion

		protected ProfileSwitchToken profileSwitchToken { get; private set; }

		/// <summary>
		/// Gets the update manager to use to perform updates.
		/// </summary>
		/// <value>The update manager to use to perform updates.</value>
		protected UpdateManager UpdateManager { get; private set; }

		internal Form UpdateDialogOwner { get; set; }

		/// <summary>
		/// Gets the profile manager to use to switch mod profiles.
		/// </summary>
		/// <value>The profile manager to use to switch mod profiles.</value>
		public ProfileManager ProfileManager { get; private set; }

		/// <summary>
		/// Gets the mod manager to use to manage mods.
		/// </summary>
		/// <value>The mod manager to use to manage mods.</value>
		public ModManager ModManager { get; private set; }

		/// <summary>
		/// Gets the mod activation monitor.
		/// </summary>
		/// <value>The mod activation monitor.</value>
		public ModActivationMonitor ModActivationMonitor { get; private set; }

		/// <summary>
		/// Gets the virtual mod activator.
		/// </summary>
		/// <value>The virtual mod activator.</value>
		public IVirtualModActivator VirtualModActivator => ModManager.VirtualModActivator;

		/// <summary>
		/// Gets the backup manager.
		/// </summary>
		/// <value>The backup manager.</value>
		public BackupManager BackupManager { get; private set; }

		/// <summary>
		/// Gets the plugin manager to use.
		/// </summary>
		/// <value>The plugin manager to use.</value>
		public IPluginManager PluginManager { get; private set; }

		/// <summary>
		/// Gets the repository we are logging in to.
		/// </summary>
		/// <value>The repository we are logging in to.</value>
		public IModRepository ModRepository { get; private set; }

		/// <summary>
		/// Gets the read-only incoming Nexus Collection NXM dispatcher shared with the application protocol listener.
		/// </summary>
		public NexusCollectionNxmDispatcher CollectionNxmDispatcher { get; private set; }

		/// <summary>
		/// Gets the application-level additive Collections workflow service for the active game mode.
		/// </summary>
		public CollectionAdditiveApplicationService CollectionWorkflow { get; private set; }

		/// <summary>
		/// Supplies the application-level additive Collections workflow after the profile manager has been constructed.
		/// </summary>
		public void InitializeCollectionWorkflow(CollectionAdditiveApplicationService collectionWorkflow)
		{
			if (collectionWorkflow == null)
				throw new ArgumentNullException(nameof(collectionWorkflow));
			if (CollectionWorkflow != null && !ReferenceEquals(CollectionWorkflow, collectionWorkflow))
				throw new InvalidOperationException("The additive Collections workflow has already been initialized.");
			CollectionWorkflow = collectionWorkflow;
		}

		/// <summary>Game-file order observation and explicit publication/recovery boundary; null for other games.</summary>
		public ManagedContentOrderService ManagedContentOrder { get; private set; }

		/// <summary>Configured native module order service; null when the capability is absent.</summary>
		public Nexus.Client.ModManagement.LoadOrder.NativeLoadOrderService NativeLoadOrder { get; private set; }

		/// <summary>Allows the host to preserve unsaved order edits before a profile deploys different mods.</summary>
		public Func<bool> ConfirmLoadOrderLeave { get; set; }

		/// <summary>Binds native order publication to the same current services as installation and Collections.</summary>
		public void InitializeNativeLoadOrder(Nexus.Client.ModManagement.LoadOrder.NativeLoadOrderService service)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (NativeLoadOrder != null || service.ModeId != GameMode.ModeId || !Nexus.Client.ModManagement.LoadOrder.NativeLoadOrderService.Supports(GameMode))
				throw new InvalidOperationException("The native load-order service does not match the current capability.");
			NativeLoadOrder = service;
		}

		/// <summary>Binds the opt-in order writer to the same current native services as the Components page.</summary>
		public void InitializeManagedContentOrder(ManagedContentOrderService service)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (!ManagedContentOrderService.Supports(GameMode) || service.ModeId != GameMode.ModeId || ManagedContentOrder != null)
				throw new InvalidOperationException("The configured order service does not match the current capability.");
			ManagedContentOrder = service;
		}

		/// <summary>Gets the existing Witcher-specific edition, observation and publication policy.</summary>
		public Witcher3ModSettingsLifecycleService Witcher3ModSettingsLifecycle { get; private set; }

		/// <summary>Attaches the Witcher-only lifecycle service after game-mode initialization.</summary>
		public void InitializeWitcher3ModSettingsLifecycle(Witcher3ModSettingsLifecycleService lifecycle)
		{
			if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));
			if (!Witcher3ModSettingsLifecycleService.SupportsMode(GameMode.ModeId) ||
				!String.Equals(GameMode.ModeId, lifecycle.ModeId, StringComparison.OrdinalIgnoreCase))
				throw new InvalidOperationException("The Witcher load-order lifecycle cannot be attached to a different game.");
			if (Witcher3ModSettingsLifecycle != null && !ReferenceEquals(Witcher3ModSettingsLifecycle, lifecycle))
				throw new InvalidOperationException("The Witcher load-order lifecycle has already been initialized.");
			Witcher3ModSettingsLifecycle = lifecycle;
		}

		/// <summary>Gets the application-level C10 Collection revision-update workflow for the active game mode.</summary>
		public CollectionRevisionUpdateApplicationService CollectionRevisionUpdateWorkflow { get; private set; }

		/// <summary>Supplies the application-level C10 revision-update workflow after native services have been constructed.</summary>
		public void InitializeCollectionRevisionUpdateWorkflow(CollectionRevisionUpdateApplicationService revisionUpdateWorkflow)
		{
			if (revisionUpdateWorkflow == null)
				throw new ArgumentNullException(nameof(revisionUpdateWorkflow));
			if (CollectionRevisionUpdateWorkflow != null && !ReferenceEquals(CollectionRevisionUpdateWorkflow, revisionUpdateWorkflow))
				throw new InvalidOperationException("The Collection revision-update workflow has already been initialized.");
			CollectionRevisionUpdateWorkflow = revisionUpdateWorkflow;
		}

		/// <summary>Gets the application-level replacement Collections workflow for the active game mode.</summary>
		public CollectionReplacementApplicationService CollectionReplacementWorkflow { get; private set; }

		/// <summary>Supplies the application-level replacement Collections workflow after native services have been constructed.</summary>
		public void InitializeCollectionReplacementWorkflow(CollectionReplacementApplicationService replacementWorkflow)
		{
			if (replacementWorkflow == null)
				throw new ArgumentNullException(nameof(replacementWorkflow));
			if (CollectionReplacementWorkflow != null && !ReferenceEquals(CollectionReplacementWorkflow, replacementWorkflow))
				throw new InvalidOperationException("The replacement Collections workflow has already been initialized.");
			CollectionReplacementWorkflow = replacementWorkflow;
		}

		/// <summary>Gets the application-level Local Collection capture workflow for the active game mode.</summary>
		public CollectionLocalCaptureApplicationService CollectionCaptureWorkflow { get; private set; }

		/// <summary>Gets the basic installed-Collection management workflow for the active game mode.</summary>
		public CollectionManagementApplicationService CollectionManagementWorkflow { get; private set; }

		/// <summary>Supplies the Local Collection capture workflow after native services have been constructed.</summary>
		public void InitializeCollectionCaptureWorkflow(CollectionLocalCaptureApplicationService captureWorkflow)
		{
			if (captureWorkflow == null)
				throw new ArgumentNullException(nameof(captureWorkflow));
			if (CollectionCaptureWorkflow != null && !ReferenceEquals(CollectionCaptureWorkflow, captureWorkflow))
				throw new InvalidOperationException("The Local Collection capture workflow has already been initialized.");
			CollectionCaptureWorkflow = captureWorkflow;
		}

		/// <summary>Supplies the installed-Collection management workflow after native services have been constructed.</summary>
		public void InitializeCollectionManagementWorkflow(CollectionManagementApplicationService managementWorkflow)
		{
			if (managementWorkflow == null)
				throw new ArgumentNullException(nameof(managementWorkflow));
			if (CollectionManagementWorkflow != null && !ReferenceEquals(CollectionManagementWorkflow, managementWorkflow))
				throw new InvalidOperationException("The Collection management workflow has already been initialized.");
			CollectionManagementWorkflow = managementWorkflow;
		}

		/// <summary>
		/// Gets the view model that encapsulates the data
		/// and operations for displaying the mod manager.
		/// </summary>
		/// <value>The view model that encapsulates the data
		/// and operations for displaying the mod manager.</value>
		public ModManagerVM ModManagerVM { get; private set; }

		/// <summary>
		/// Gets the view model that encapsulates the data
		/// and operations for displaying the plugin manager.
		/// </summary>
		/// <value>The view model that encapsulates the data
		/// and operations for displaying the plugin manager.</value>
		public PluginManagerVM PluginManagerVM { get; private set; }

		/// <summary>
		/// Gets the view model that encapsulates the data
		/// and operations for displaying the download monitor.
		/// </summary>
		/// <value>The view model that encapsulates the data
		/// and operations for displaying the download monitor.</value>
		public DownloadMonitorVM DownloadMonitorVM { get; private set; }

		/// <summary>
		/// Gets the view model that encapsulates the data
		/// and operations for displaying the mod activation monitor.
		/// </summary>
		/// <value>The view model that encapsulates the data
		/// and operations for displaying the mod activation monitor.</value>
		public ModActivationMonitorVM ModActivationMonitorVM { get; private set; }

		/// <summary>
		/// Gets the view model that encapsulates the data
		/// and operations for displaying the settings view.
		/// </summary>
		/// <value>The view model that encapsulates the data
		/// and operations for displaying the settings view.</value>
		public SettingsFormVM SettingsFormVM { get; private set; }

		/// <summary>
		/// Gets the command to show the tip.
		/// </summary>
		/// <remarks>
		/// The commands takes an argument to show the tip.
		/// </remarks>
		/// <value>The command to tag a mod.</value>
		public Command<string> TipsCommand { get; set; }

		/// <summary>
		/// Gets the id of the game mode to which to change, if a game mode change
		/// has been requested.
		/// </summary>
		/// <remarks>
		/// This value is <c>null</c> if no game mode change has been requested.
		/// </remarks>
		/// <value>The id of the game mode to which to change, if a game mode change
		/// has been requested.</value>
		public string RequestedGameMode { get; private set; }

		/// <summary>
		/// Gets whether a default game mode change has been requested.
		/// </summary>
		/// <value>Whether a default game mode change has been requested.</value>
		public bool DefaultGameModeChangeRequested { get; private set; }

		/// <summary>
		/// Gets the game mode currently being managed.
		/// </summary>
		/// <value>The game mode currently being managed.</value>
		public IGameMode GameMode { get; private set; }

		/// <summary>Gets the active game's optional configuration for the shared Wabbajack gallery.</summary>
		public GameModeWabbajackDefinition WabbajackGallery { get; private set; }

		/// <summary>
		/// Gets the name of the currently managed game mode.
		/// </summary>
		/// <value>The name of the currently managed game mode.</value>
		public string CurrentGameModeName => GameMode.Name;

		/// <summary>
		/// Gets the help information.
		/// </summary>
		/// <value>The help information.</value>
		public HelpInformation HelpInfo { get; private set; }

		/// <summary>
		/// Gets the title of the form.
		/// </summary>
		/// <value>The title of the form.</value>
		public string Title => FormatTitle(EnvironmentInfo.ApplicationVersion, GameMode);

		/// <summary>Formats the shell and loaded-game captions without requiring game version metadata to be available.</summary>
		internal static string FormatTitle(Version applicationVersion, IGameMode gameMode = null)
		{
			string title = $"NMM ({applicationVersion})";
			if (gameMode == null) return title;

			Version gameVersion = null;
			try { gameVersion = gameMode.GameVersion; }
			catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
				error is System.Security.SecurityException || error is Win32Exception || error is ArgumentException ||
				error is FormatException || error is NotSupportedException)
			{
				System.Diagnostics.Trace.TraceWarning("Could not read the game version for the window title: {0}", error.Message);
			}
			return $"{title} - {gameMode.Name} ({gameVersion?.ToString() ?? LanguageManager.Get("Common.Value.Unknown", "unknown")})";
		}

		/// <summary>
		/// Gets the current game mode theme.
		/// </summary>
		/// <value>The current game mode theme.</value>
		public Theme ModeTheme => GameMode.ModeTheme;

		/// <summary>
		/// Gets the game launcher for the currently manage game.
		/// </summary>
		/// <value>The game launcher for the currently manage game.</value>
		public IGameLauncher GameLauncher => GameMode.GameLauncher;

		/// <summary>
		/// Gets the tool launcher for the currently manage game.
		/// </summary>
		/// <value>The tool launcher for the currently manage game.</value>
		public IToolLauncher GameToolLauncher => GameMode.GameToolLauncher;

		/// <summary>
		/// Gets the SupportedTools launcher for the currently manage game.
		/// </summary>
		/// <value>The SupportedTools launcher for the currently manage game.</value>
		public ISupportedToolsLauncher SupportedToolsLauncher => GameMode.SupportedToolsLauncher;

		/// <summary>
		/// Gets the id of the selected game launch command.
		/// </summary>
		/// <value>The id of the selected game launch command.</value>
		public string SelectedGameLaunchCommandId
		{
			get => EnvironmentInfo.Settings.SelectedLaunchCommands[GameMode.ModeId];
			set
			{
				EnvironmentInfo.Settings.SelectedLaunchCommands[GameMode.ModeId] = value;
				EnvironmentInfo.Settings.Save();
			}
		}

		/// <summary>
		/// Gets the application's environment info.
		/// </summary>
		/// <value>The application's environment info.</value>
		public IEnvironmentInfo EnvironmentInfo { get; private set; }

		/// <summary>
		/// Gets whether the game mode uses plugins.
		/// </summary>
		/// <value>Whether the game mode uses plugins.</value>
		public bool UsesPlugins => GameMode.UsesPlugins;

		/// <summary>
		/// Gets whether the manager is in offline mode.
		/// </summary>
		/// <value>Whether the manager is in offline mode.</value>
		public bool OfflineMode => ModRepository.IsOffline;

		/// <summary>
		/// Gets the Game root folder.
		/// </summary>
		/// <value>The path to the game folder.</value>
		public string GamePath => GameMode is DataDrivenDarkSoulsRemasteredGameMode
			? GameMode.GameModeEnvironmentInfo.ExecutablePath : GameMode.GameModeEnvironmentInfo.InstallationPath;

		/// <summary>
		/// Gets NMM's mods folder.
		/// </summary>
		/// <value>The path to NMM's mods folder.</value>
		public string ModsPath => GameMode.GameModeEnvironmentInfo.ModDirectory;

		/// <summary>
		/// Gets NMM's cache folder.
		/// </summary>
		/// <value>The path to NMM's cache folder.</value>
		public string CachePath => GameMode.GameModeEnvironmentInfo.ModCacheDirectory;

		/// <summary>
		/// Gets NMM's Install Info folder.
		/// </summary>
		/// <value>The path to NMM's Install Info folder.</value>
		public string InstallInfoPath => GameMode.GameModeEnvironmentInfo.InstallInfoDirectory;

		/// <summary>
		/// Gets NMM's Config folder.
		/// </summary>
		/// <value>The path to NMM's Config folder.</value>
		public string ConfigPath => Path.GetDirectoryName(ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath);

		/// <summary>
		/// Gets the user membership status.
		/// </summary>
		/// <value>Gets the user membership status.</value>
		public RepositoryUserStatus UserStatus => ModRepository.UserStatus;

		/// <summary>
		/// Gets whether the manager is currently installing/uninstalling a mod.
		/// </summary>
		/// <value>Whether  the manager is currently installing/uninstalling a mod.</value>
		public bool IsInstalling => ModActivationMonitor.IsInstalling;

		/// <summary>
		/// Whether the plugin sorter is properly initialized.
		/// </summary>
		public bool PluginSorterInitialized => GameMode.PluginSorterInitialized;

		/// <summary>
		/// Whether the current game mode support the automatic plugin sorting.
		/// </summary>
		public bool SupportsPluginAutoSorting => GameMode.SupportsPluginAutoSorting;

		public bool IsSwitching
		{
			get => m_booIsSwitching;
			set => m_booIsSwitching = value;
		}

		public bool UsesModLoadOrder => GameMode.UsesModLoadOrder;

		#endregion

		#region Settings

		public string RequiresStartupWarning()
		{
			return Nexus.Client.Games.DataDriven.GameModeRuntimeConfiguration.StartupNotice(GameMode, EnvironmentInfo.Settings);
		}

		#endregion

		#region Constructors

		/// <summary>
		/// A simple constructor that initializes the object with the given dependencies.
		/// </summary>
		/// <param name="p_eifEnvironmentInfo">The application's envrionment info.</param>
		/// <param name="p_gmrInstalledGames">The registry of insalled games.</param>
		/// <param name="p_gmdGameMode">The game mode currently being managed.</param>
		/// <param name="p_mrpModRepository">The repository we are logging in to.</param>
		/// <param name="p_dmtMonitor">The download monitor to use to track task progress.</param>
		/// <param name="p_umgUpdateManager">The update manager to use to perform updates.</param>
		/// <param name="p_mmgModManager">The <see cref="ModManager"/> to use to manage mods.</param>
		/// <param name="p_pmgPluginManager">The <see cref="PluginManager"/> to use to manage plugins.</param>
		public MainFormVM(IEnvironmentInfo p_eifEnvironmentInfo, GameModeRegistry p_gmrInstalledGames, IGameMode p_gmdGameMode, IModRepository p_mrpModRepository, DownloadMonitor p_dmtMonitor, ModActivationMonitor p_mamMonitor, ModManager p_mmgModManager, IPluginManager p_pmgPluginManager)
			: this(p_eifEnvironmentInfo, p_gmrInstalledGames, p_gmdGameMode, p_mrpModRepository, p_dmtMonitor, p_mamMonitor, p_mmgModManager, p_pmgPluginManager, null)
		{
		}

		/// <summary>
		/// Initializes the main form view model with the read-only incoming Collection NXM dispatcher.
		/// </summary>
		public MainFormVM(IEnvironmentInfo p_eifEnvironmentInfo, GameModeRegistry p_gmrInstalledGames, IGameMode p_gmdGameMode, IModRepository p_mrpModRepository, DownloadMonitor p_dmtMonitor, ModActivationMonitor p_mamMonitor, ModManager p_mmgModManager, IPluginManager p_pmgPluginManager, NexusCollectionNxmDispatcher p_collectionNxmDispatcher)
			: this(p_eifEnvironmentInfo, p_gmrInstalledGames, p_gmdGameMode, p_mrpModRepository, p_dmtMonitor, p_mamMonitor, p_mmgModManager, p_pmgPluginManager, p_collectionNxmDispatcher, null)
		{
		}

		internal MainFormVM(IEnvironmentInfo p_eifEnvironmentInfo, GameModeRegistry p_gmrInstalledGames, IGameMode p_gmdGameMode, IModRepository p_mrpModRepository, DownloadMonitor p_dmtMonitor, ModActivationMonitor p_mamMonitor, ModManager p_mmgModManager, IPluginManager p_pmgPluginManager, NexusCollectionNxmDispatcher p_collectionNxmDispatcher,
			ModManagerVM.PreparedModCategories preparedCategories)
		{
			EnvironmentInfo = p_eifEnvironmentInfo;
			GameMode = p_gmdGameMode;
			WabbajackGallery = (p_gmrInstalledGames.GetGameMode(GameMode.ModeId) as DataDrivenGameModeFactory)?.Definition.Wabbajack;
			GameMode.GameLauncher.GameLaunching += new CancelEventHandler(GameLauncher_GameLaunching);
			ModManager = p_mmgModManager;
			PluginManager = p_pmgPluginManager;
			ProfileManager = new ProfileManager(ModManager.VirtualModActivator, ModManager, p_mrpModRepository, p_eifEnvironmentInfo.Settings.ModFolder[GameMode.ModeId], GameMode.UsesPlugins);
			ModManager.SetProfileManager(ProfileManager);
			ModRepository = p_mrpModRepository;
			CollectionNxmDispatcher = p_collectionNxmDispatcher;
			UpdateManager = new UpdateManager(GameMode, EnvironmentInfo);
			BackupManager = new BackupManager(ModManager, ProfileManager);
			ModManagerVM = new ModManagerVM(p_mmgModManager, ProfileManager, p_eifEnvironmentInfo.Settings, p_gmdGameMode.ModeTheme, preparedCategories);
			DownloadMonitorVM = new DownloadMonitorVM(p_dmtMonitor, p_eifEnvironmentInfo.Settings, p_mmgModManager, p_mrpModRepository);
			ModActivationMonitor = p_mamMonitor;
			ModActivationMonitorVM = new ModActivationMonitorVM(p_mamMonitor, p_eifEnvironmentInfo.Settings, p_mmgModManager);

			if (GameMode.UsesPlugins)
			{
				PluginManagerVM = new PluginManagerVM(p_pmgPluginManager, p_eifEnvironmentInfo.Settings, p_gmdGameMode, p_mamMonitor, ModManager.VirtualModActivator);
			}

			HelpInfo = new HelpInformation(p_eifEnvironmentInfo);

			var gsgGeneralSettings = new GeneralSettingsGroup(p_eifEnvironmentInfo);
			var gsgAssociationSettings = new OsSettingsGroup(p_eifEnvironmentInfo);

			foreach (var mftFormat in p_mmgModManager.ModFormats)
			{
				gsgAssociationSettings.AddFileAssociation(mftFormat.Extension, mftFormat.Name);
			}

			var mosModOptions = new ModOptionsSettingsGroup(p_eifEnvironmentInfo);

			var lstSettingGroups = new List<ISettingsGroupView>
			{
				new GeneralSettingsPage(gsgGeneralSettings),
				new OsSettingsPage(gsgAssociationSettings),
				new ModOptionsPage(mosModOptions)
			};

			var dsgDownloadSettings = new DownloadSettingsGroup(p_eifEnvironmentInfo, ModRepository);
			lstSettingGroups.Add(new DownloadSettingsPage(dsgDownloadSettings));

			if (p_gmdGameMode.SettingsGroupViews != null)
			{
				lstSettingGroups.AddRange(p_gmdGameMode.SettingsGroupViews);
			}

			SettingsFormVM = new SettingsFormVM(p_gmdGameMode, p_eifEnvironmentInfo, lstSettingGroups);

			UpdateCommand = new Command(LanguageManager.Get("MainForm.Commands.Update.Name", "Update App"), LanguageManager.Format("MainForm.Commands.Update.Description", "Update {0}", CommonData.ModManagerName), UpdateProgram);
			ToggleLoginCommand = new Command(LanguageManager.Get("MainForm.Commands.LoginToggle.Name", "ToggleLogin"), LanguageManager.Get("MainForm.Commands.LoginToggle.Description", "Login/Logout"), ToggleLogin);

			var lstChangeGameModeCommands = new List<Command>();
			var lstSortedModes = new List<IGameModeDescriptor>(p_gmrInstalledGames.RegisteredGameModes);
			lstSortedModes.Sort((x, y) => x.Name.CompareTo(y.Name));

			foreach (var gmdInstalledGame in lstSortedModes)
			{
				var strId = gmdInstalledGame.ModeId;
				var strName = gmdInstalledGame.Name;
				var strDescription = LanguageManager.Format("MainForm.ChangeGameMode.ChangeTo", "Change game to {0}", gmdInstalledGame.Name);
				Image imgCommandIcon = new Icon(gmdInstalledGame.ModeTheme.Icon, 32, 32).ToBitmap();
				lstChangeGameModeCommands.Add(new Command(strId, strName, strDescription, imgCommandIcon, () => ChangeGameMode(strId), true));
			}

			lstChangeGameModeCommands.Add(new Command(LanguageManager.Get("MainForm.ChangeGameMode.ChangeDefault.Name", "Change Default Game..."), LanguageManager.Get("MainForm.ChangeGameMode.ChangeDefault.Description", "Change Default Game"), () => ChangeGameMode(CHANGE_DEFAULT_GAME_MODE)));
			lstChangeGameModeCommands.Add(new Command(LanguageManager.Get("MainForm.ChangeGameMode.Rescan.Name", "Rescan Installed Games..."), LanguageManager.Get("MainForm.ChangeGameMode.Rescan.Description", "Rescan Installed Games"), () => ChangeGameMode(RESCAN_INSTALLED_GAMES)));
			ChangeGameModeCommands = lstChangeGameModeCommands;
		}

		#endregion

		#region New Mod Install Migration

		public bool RequiresModMigration()
		{
			if ((!ModManager.VirtualModActivator.Initialized || Directory.Exists(ModManager.VirtualModActivator.VirtualPath) && Directory.GetDirectories(ModManager.VirtualModActivator.VirtualPath).Length == 0) && ModManager.InstallationLog.ActiveMods.Count > 0)
			{
				return true;
			}

			if (!ModManager.VirtualModActivator.Initialized)
			{
				ModManager.VirtualModActivator.Setup();
			}

			return false;
		}

		#endregion

		/// <summary>
		/// Requests a game mode change.
		/// </summary>
		private void ChangeGameMode(string gameModeId)
		{
			switch (gameModeId)
			{
				case CHANGE_DEFAULT_GAME_MODE:
					DefaultGameModeChangeRequested = true;
					break;
				case RESCAN_INSTALLED_GAMES:
					EnvironmentInfo.Settings.InstalledGamesDetected = false;
					EnvironmentInfo.Settings.Save();
					DefaultGameModeChangeRequested = true;
					break;
				default:
					RequestedGameMode = gameModeId;
					break;
			}
		}

		/// <summary>
		/// Updates the program.
		/// </summary>
		private void UpdateProgram()
		{
			UpdateProgram(false);
		}

		/// <summary>
		/// Automatically sorts the plugin list.
		/// </summary>
		public void SortPlugins()
		{
			if (GameMode.UsesPlugins)
			{
				PluginManagerVM.SortPlugins();
			}
		}

		/// <summary>
		/// The Automatic Download.
		/// </summary>
		public void AutomaticDownload(List<string> missingMods, ProfileManager profileManager)
		{
			ModManagerVM.AutomaticDownload(missingMods, profileManager);
		}

		/// <summary>
		/// Download the profile.
		/// </summary>
		public void CheckOnlineProfileIntegrity(IModProfile profile, Dictionary<string, string> missingMods, string gameModeID)
		{
			if (!ModRepository.IsOffline)
			{
				CheckingOnlineProfileIntegrity(this, new EventArgs<IBackgroundTask>(ProfileManager.CheckOnlineProfileIntegrity(profile, missingMods, gameModeID, ConfirmUpdaterAction)));
			}
			else
			{
				ModManager.Login();
				ProfileManager.AsyncCheckOnlineProfileIntegrity(profile, missingMods, gameModeID, ConfirmUpdaterAction);
			}
		}

		public void FixConfigFiles(List<string> files, IModProfile profile)
		{
			ConfigFilesFixing(this, new EventArgs<IBackgroundTask>(VirtualModActivator.FixConfigFiles(files, profile, ConfirmUpdaterAction)));
		}

		/// <summary>
		/// Updates the program.
		/// </summary>
		/// <param name="isAutoCheck">Whether the check is automatic or user requested.</param>
		private void UpdateProgram(bool isAutoCheck)
		{
			if (_programUpdateTask?.IsActive == true)
				return;

			UpdateTask task = UpdateManager.CreateUpdateTask(isAutoCheck);
			task.DialogOwner = UpdateDialogOwner;
			// The modal progress window is only needed after the user accepts a startup update.
			bool deferProgress = isAutoCheck && UpdateDialogOwner != null;
			if (deferProgress)
				task.ShowInstallationProgress = () => Updating(this, new EventArgs<IBackgroundTask>(task));

			_programUpdateTask = task;
			task.Update(ConfirmUpdaterAction);
			if (!deferProgress)
				Updating(this, new EventArgs<IBackgroundTask>(task));
		}

		/// <summary>
		/// Switches the active profile.
		/// </summary>
		public void ProfileSwitch(IModProfile profile, IList<IVirtualModLink> newLinks, IList<IVirtualModLink> removeLinks, bool startupMigration, bool restoring)
		{
			ProfileDeploymentManifest manifest = profileSwitchToken == null ? null : profileSwitchToken.DeploymentManifest;
			ProfileSwitching(this, new EventArgs<IBackgroundTask>(ProfileManager.SwitchProfile(profile, ModManager, newLinks, removeLinks, startupMigration, restoring, ConfirmUpdaterAction, manifest)));
		}

		/// <summary>
		/// Performs the startup mod migration.
		/// </summary>
		public void MigrateMods(IModManagerView modManagerControl, bool migrate)
		{
			MigratingMods(this, new EventArgs<IBackgroundTask>(ModMigration(modManagerControl, migrate)));
		}

		public void RequestGameMode(string gameModeId)
		{
			RequestedGameMode = gameModeId;
		}

		#region Backup Management

		/// <summary>
		/// Opens the create backup form.
		/// </summary>
		public void CreateBackup(MainForm mainForm)
		{
			BackupManager.Initialize();
			var bnfBackupForm = new BackupManagerForm(BackupManager);
			bnfBackupForm.ShowDialog();

			if (bnfBackupForm.DialogResult == DialogResult.OK)
			{
				bnfBackupForm.Close();
				CreateBackup(mainForm, BackupManager);
			}
			else
			{
				bnfBackupForm.Close();
			}
		}

		/// <summary>
		/// Performs the destination folder selection.
		/// </summary>
		public void CreateBackup(MainForm mainForm, BackupManager p_bmBackupManager)
		{
			using (var fbd = new XtraFolderBrowserDialog())
			{
				fbd.Description = LanguageManager.Format("Backup.SelectDestination.Description", "Select the folder where {0} will save the Backup Archive.", CommonData.ModManagerName);
				fbd.ShowNewFolderButton = true;

				fbd.ShowDialog(mainForm);

				if (!string.IsNullOrWhiteSpace(fbd.SelectedPath))
				{
					var directoryInfo = new DirectoryInfo(fbd.SelectedPath);

					foreach (Environment.SpecialFolder folder in Enum.GetValues(typeof(Environment.SpecialFolder)))
					{
						if (string.Equals(directoryInfo.FullName, Environment.GetFolderPath(folder), StringComparison.OrdinalIgnoreCase))
						{
							var drResult = ExtendedMessageBox.Show(null, LanguageManager.Get("GameSettings.VirtualFolders.SystemFolder.Message", "You cannot select a system folder!"), LanguageManager.Get("GameSettings.VirtualFolders.SystemFolder.Title", "Wrong folder."), "", MessageBoxButtons.OK, MessageBoxIcon.Warning);
							CreateBackup(mainForm, p_bmBackupManager);
							break;
						}
					}

					CreatingBackup(this, new EventArgs<IBackgroundTask>(CreateBackupTask(fbd.SelectedPath, p_bmBackupManager)));
				}
			}
		}

		/// <summary>
		/// Sets up the create backup task.
		/// </summary>
		private IBackgroundTask CreateBackupTask(string p_strSelectedPath, BackupManager p_bmBackupManager)
		{
			var bmtBackupManagerTask = new CreateBackupTask(ModManager.VirtualModActivator, ModManager, EnvironmentInfo, PluginManagerVM, PluginManager, ProfileManager, p_strSelectedPath, p_bmBackupManager, ConfirmUpdaterAction);
			bmtBackupManagerTask.Update(ConfirmUpdaterAction);
			return bmtBackupManagerTask;
		}

		/// <summary>
		/// Performs the restore backup form.
		/// </summary>
		public void RestoreBackup(IModManagerView p_mmgModManager)
		{
			var rbfRestoreForm = new RestoreBackupForm(ModManager, ProfileManager);
			rbfRestoreForm.ShowDialog();

			if (rbfRestoreForm.DialogResult == DialogResult.Cancel)
			{
				rbfRestoreForm.Close();
			}
			else if (!string.IsNullOrEmpty(rbfRestoreForm.Text))
			{
				rbfRestoreForm.Close();

				if (rbfRestoreForm.DialogResult == DialogResult.Yes)
				{
					if (ProfileManager.CurrentProfile != null)
					{
						ProfileManager.RemoveProfile(ProfileManager.CurrentProfile);
					}
					else
					{
						ProfileManager.SetCurrentProfile(null);
					}
				}

				ProfileManager.SetCurrentProfile(null);
				p_mmgModManager.DeactivateAllMods(true, true);
				RestoreBackup(rbfRestoreForm, rbfRestoreForm.DialogResult == DialogResult.Yes);
			}
		}

		public void RestoreBackup(RestoreBackupForm p_rbfRestoreForm, bool p_booPurgeFolders)
		{
			RestoringBackup(this, new EventArgs<IBackgroundTask>(RestoreBackup(p_rbfRestoreForm.strText, p_booPurgeFolders)));
		}

		/// <summary>
		/// Sets up the restore backup task.
		/// </summary>
		private IBackgroundTask RestoreBackup(string p_strFileName, bool p_booPurgeFolders)
		{
			var bmtBackupManagerTask = new RestoreBackupTask(ModManager.VirtualModActivator, ModManager, ProfileManager, EnvironmentInfo, p_strFileName, p_booPurgeFolders, ConfirmUpdaterAction);
			bmtBackupManagerTask.Update(ConfirmUpdaterAction);
			return bmtBackupManagerTask;
		}

		public void PurgeLooseFiles()
		{
			PurgingLooseFiles(this, new EventArgs<IBackgroundTask>(PurgeLooseFiles(BackupManager)));
		}

		/// <summary>
		/// Sets up the restore backup task.
		/// </summary>
		private IBackgroundTask PurgeLooseFiles(BackupManager p_BackupManager)
		{
			var plfPurgeLooseFilesTask = new PurgeLooseFilesTask(p_BackupManager, ConfirmUpdaterAction);
			plfPurgeLooseFilesTask.Update(ConfirmUpdaterAction);
			return plfPurgeLooseFilesTask;
		}

		#endregion

		/// <summary>
		/// Sets up the mod migration task.
		/// </summary>
		private IBackgroundTask ModMigration(IModManagerView modManagerControl, bool migrate)
		{
			var mmtModMigrationTask = new ModMigrationTask(this, modManagerControl, migrate, ConfirmUpdaterAction);

			if (VirtualModActivator.GameMode.LoadOrderManager != null)
			{
				VirtualModActivator.GameMode.LoadOrderManager.MonitorExternalTask(mmtModMigrationTask);
			}
			else
			{
				mmtModMigrationTask.Update(ConfirmUpdaterAction);
			}

			return mmtModMigrationTask;
		}

		/// <summary>
		/// Applies the load order specified by the given list of registered plugins
		/// </summary>
		/// <param name="p_kvpRegisteredPlugins">The list of registered plugins.</param>
		/// <param name="p_booSortingOnly">Whether we just want to apply the sorting.</param>
		public void ApplyLoadOrder(Dictionary<Plugin, string> p_kvpRegisteredPlugins, bool p_booSortingOnly)
		{
			ApplyingImportedLoadOrder(this, new EventArgs<IBackgroundTask>(PluginManager.ApplyLoadOrder(p_kvpRegisteredPlugins, p_booSortingOnly)));
		}

		/// <summary>
		/// Gets the load order from the profile.
		/// </summary>
		public Dictionary<Plugin, string> ImportProfileLoadOrder()
		{
			IModProfile impProfile = profileSwitchToken == null ? ProfileManager.CurrentProfile : profileSwitchToken.Profile;
			Dictionary<string, string> dicProfile = profileSwitchToken == null ? null : profileSwitchToken.ProfileDictionary;
			return ParseProfileLoadOrder(impProfile, dicProfile);
		}

		/// <summary>
		/// Parses a profile's stored load order without changing the current plugin state.
		/// </summary>
		/// <param name="p_impProfile">The profile whose load order should be parsed.</param>
		/// <param name="p_dicProfile">The already loaded profile files, when available.</param>
		/// <returns>The registered plugins and requested active states, or <c>null</c> when the profile has no load order.</returns>
		private Dictionary<Plugin, string> ParseProfileLoadOrder(IModProfile p_impProfile, Dictionary<string, string> p_dicProfile)
		{
			if (p_impProfile == null)
				return null;

			if (p_impProfile.LoadOrder != null && p_impProfile.LoadOrder.Count > 0)
				return PluginManagerVM.ParseLoadOrderFromDictionary(p_impProfile.LoadOrder);

			Dictionary<string, string> dicProfile = p_dicProfile;
			if (dicProfile == null)
				ProfileManager.LoadProfile(p_impProfile, out dicProfile);

			return dicProfile != null && dicProfile.ContainsKey("loadorder")
				? PluginManagerVM.ParseLoadOrderFromString(dicProfile["loadorder"])
				: null;
		}

		/// <summary>
		/// Applies the pending profile's complete plugin order and active state.
		/// </summary>
		/// <returns>The background task applying the profile state, or <c>null</c> when the profile contains no load order.</returns>
		public IBackgroundTask ApplyPendingProfileLoadOrder()
		{
			Dictionary<Plugin, string> dicLoadOrder = ImportProfileLoadOrder();
			return dicLoadOrder == null || dicLoadOrder.Count == 0
				? null
				: PluginManager.ApplyLoadOrder(dicLoadOrder, false, true);
		}

		/// <summary>
		/// Restores the complete plugin order and active state saved before the pending profile switch.
		/// </summary>
		/// <returns>The background task restoring the previous profile state, or <c>null</c> when no previous load order is available.</returns>
		public IBackgroundTask ApplyPreviousProfileLoadOrder()
		{
			if (profileSwitchToken == null)
				return null;

			Dictionary<Plugin, string> dicLoadOrder = !String.IsNullOrWhiteSpace(profileSwitchToken.PreviousLoadOrder)
				? PluginManagerVM.ParseLoadOrderFromString(profileSwitchToken.PreviousLoadOrder)
				: ParseProfileLoadOrder(profileSwitchToken.PreviousProfile, profileSwitchToken.PreviousProfileDictionary);
			return dicLoadOrder == null || dicLoadOrder.Count == 0
				? null
				: PluginManager.ApplyLoadOrder(dicLoadOrder, false, true);
		}

		/// <summary>Applies configured native order only after the target profile's mods have been deployed.</summary>
		public IBackgroundTask ApplyPendingNativeProfileOrder()
		{
			if (NativeLoadOrder == null || profileSwitchToken?.ProfileDictionary == null ||
				!profileSwitchToken.ProfileDictionary.TryGetValue(Nexus.Client.ModManagement.LoadOrder.NativeOrderProfileState.DictionaryKey, out string state)) return null;
			var task = new Nexus.Client.ModManagement.LoadOrder.NativeOrderProfileRestoreTask(NativeLoadOrder, System.Text.Encoding.UTF8.GetBytes(state));
			task.Update(ConfirmUpdaterAction); return task;
		}

		/// <summary>Restores the live pre-switch native order policy after compensating mod deployment.</summary>
		public IBackgroundTask ApplyPreviousNativeProfileOrder()
		{
			if (NativeLoadOrder == null || profileSwitchToken?.PreviousNativeOrder == null) return null;
			var task = new Nexus.Client.ModManagement.LoadOrder.NativeOrderProfileRestoreTask(NativeLoadOrder, profileSwitchToken.PreviousNativeOrder);
			task.Update(ConfirmUpdaterAction); return task;
		}

		/// <summary>
		/// Waits for queued load-order persistence work to complete.
		/// </summary>
		/// <param name="p_strErrorMessage">The write failure or timeout message.</param>
		/// <returns><c>true</c> when all writes completed successfully; otherwise, <c>false</c>.</returns>
		public bool WaitForPendingLoadOrderWrites(out string p_strErrorMessage)
		{
			if (GameMode.LoadOrderManager == null)
			{
				p_strErrorMessage = null;
				return true;
			}

			return GameMode.LoadOrderManager.WaitForPendingWrites(30000, out p_strErrorMessage);
		}

		/// <summary>
		/// Commits the pending profile as the current profile after every switch phase succeeds.
		/// </summary>
		public void CommitProfileSwitch()
		{
			if (profileSwitchToken == null)
				return;

			ProfileManager.NativeOrderCaptureSuspended = false;
			ProfileManager.SetCurrentProfile(profileSwitchToken.Profile);
			ProfileManager.UpdateCurrentDeploymentManifest();
			profileSwitchToken = null;
		}

		/// <summary>
		/// Starts compensating mod-level install/uninstall work performed while setting up a profile switch.
		/// </summary>
		/// <returns>The compensation task, or <c>null</c> when mod membership, method, and root already match the previous profile.</returns>
		public IBackgroundTask RollbackProfileSetup()
		{
			if (profileSwitchToken == null || profileSwitchToken.PreviousProfile == null)
				return null;

			ProfileDeploymentPlan rollbackPlan = ProfileManager.CreateDeploymentPlan(
				profileSwitchToken.PreviousProfile,
				profileSwitchToken.PreviousDeploymentManifest,
				profileSwitchToken.RollbackScriptedMismatchList);
			if (rollbackPlan.ModsToDeactivate.Count == 0 && rollbackPlan.ModsToInstall.Count == 0)
				return null;

			ModManager.VirtualModActivator.DisableLinkCreation = true;
			var modsToDeactivate = new ReadOnlyObservableList<IMod>(new ThreadSafeObservableList<IMod>(rollbackPlan.ModsToDeactivate));
			return ModManager.ProfileSwitchSetup(
				modsToDeactivate,
				rollbackPlan.ModsToInstall,
				ProfileManager,
				profileSwitchToken.PreviousProfile,
				profileSwitchToken.PreviousProfile,
				true,
				ConfirmUpdaterAction,
				ModManagerVM.ConfirmItemOverwrite);
		}

		/// <summary>
		/// Starts a best-effort restoration of the virtual links and settings that existed before the switch.
		/// </summary>
		/// <returns>The rollback task, or <c>null</c> when no virtual-link changes need to be restored.</returns>
		public IBackgroundTask RollbackProfileSwitch()
		{
			if (profileSwitchToken == null)
				return null;

			ApplyProfileConfiguration(profileSwitchToken.PreviousProfileDictionary);
			ModManager.VirtualModActivator.DisableLinkCreation = false;

			List<IVirtualModLink> lstCurrentLinks = new List<IVirtualModLink>(VirtualModActivator.VirtualLinks);
			List<IVirtualModLink> lstLinksToRestore = profileSwitchToken.PreviousVirtualLinks.Except(lstCurrentLinks, new VirtualModLinkEqualityComparer()).ToList();
			List<IVirtualModLink> lstLinksToRemove = lstCurrentLinks.Except(profileSwitchToken.PreviousVirtualLinks, new VirtualModLinkEqualityComparer()).ToList();

			if (lstLinksToRestore.Count == 0 && lstLinksToRemove.Count == 0)
				return null;

			return ProfileManager.SwitchProfile(profileSwitchToken.PreviousProfile, ModManager, lstLinksToRestore, lstLinksToRemove, false, false, ConfirmUpdaterAction, profileSwitchToken.PreviousDeploymentManifest);
		}

		/// <summary>
		/// Restores the previous profile selection and clears the pending switch state after rollback.
		/// </summary>
		public void CompleteProfileRollback()
		{
			ProfileManager.NativeOrderCaptureSuspended = false;
			if (profileSwitchToken != null)
				ProfileManager.SetCurrentProfile(profileSwitchToken.PreviousProfile);

			ModManager.VirtualModActivator.RestoreIniEdits();
			profileSwitchToken = null;
			m_booIsSwitching = false;
		}

		/// <summary>
		/// Applies the INI edits and optional files serialized for a profile.
		/// </summary>
		/// <param name="p_dicProfile">The serialized profile files.</param>
		private void ApplyProfileConfiguration(Dictionary<string, string> p_dicProfile)
		{
			ModManager.VirtualModActivator.PurgeIniEdits();

			if (p_dicProfile != null && p_dicProfile.ContainsKey("iniEdits"))
				ModManager.VirtualModActivator.ImportIniEdits(p_dicProfile["iniEdits"]);

			if (!GameMode.RequiresOptionalFilesCheckOnProfileSwitch || p_dicProfile == null || !p_dicProfile.ContainsKey("optional"))
				return;

			string[] strFiles = p_dicProfile["optional"].Split("#".ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
			if (strFiles.Length > 0)
				GameMode.SetOptionalFilesList(strFiles);

			if (PluginManager == null)
				return;

			foreach (string strFile in strFiles)
			{
				if (PluginManager.IsActivatiblePluginFile(strFile))
					PluginManager.AddPlugin(strFile);
			}
		}

		/// <summary>
		/// Notifies the view model that the view has been displayed.
		/// </summary>
		public void ViewIsShown()
		{
			if (EnvironmentInfo.Settings.CheckForUpdatesOnStartup)
			{
				if (string.IsNullOrEmpty(EnvironmentInfo.Settings.LastUpdateCheckDate))
				{
					UpdateProgram(true);
					EnvironmentInfo.Settings.LastUpdateCheckDate = DateTime.Today.ToShortDateString();
					EnvironmentInfo.Settings.Save();
				}
				else
				{
					try
					{
						if ((DateTime.Today - Convert.ToDateTime(EnvironmentInfo.Settings.LastUpdateCheckDate)).TotalDays >= EnvironmentInfo.Settings.UpdateCheckInterval)
						{
							UpdateProgram(true);
							EnvironmentInfo.Settings.LastUpdateCheckDate = DateTime.Today.ToShortDateString();
							EnvironmentInfo.Settings.Save();
						}
					}
					catch
					{
						EnvironmentInfo.Settings.LastUpdateCheckDate = "";
						EnvironmentInfo.Settings.Save();
					}
				}
			}
		}

		public void DownloadProfileMissingMods(Form p_frmParent, IModProfile p_impProfile)
		{
		}

		/// <summary>
		/// Profile switch initialization.
		/// </summary>
		/// <param name="p_frmParent">The form who should be the owner of an eventual message box (sadly this gimmick is required to prevent the message to appear beneath the main form).</param>
		/// <param name="p_impProfile">The profile we want to switch to.</param>
		/// <param name="p_booSilentInstall">Whether this switch is part of an automated procedure and thus should not provide any feedback to the user.</param>
		/// <param name="p_booRestoring">Whether we're restoring a backup profile.</param>
		public void SwitchProfile(Form p_frmParent, IModProfile p_impProfile, bool p_booSilentInstall, bool p_booRestoring)
		{
			// It's an automatic procedure? Otherwise the switch is allowed only when there's no active profile or
			// the profile we're switching to is not the same as the active one.
			if (p_booSilentInstall || ProfileManager.CurrentProfile == null || p_impProfile.Id != ProfileManager.CurrentProfile.Id)
			{
				if (ConfirmLoadOrderLeave != null && !ConfirmLoadOrderLeave()) return;
				List<IVirtualModLink> lstVirtualLinks = new List<IVirtualModLink>();
				List<string> lstScriptedMismatch = new List<string>();
				List<string> lstRollbackScriptedMismatch = new List<string>();
				List<IVirtualModInfo> lstMissingModInfo = new List<IVirtualModInfo>();

				// Checks whether there's any inconsistecies in scripted installers between the active and the profile we're switching to.
				if (!p_booSilentInstall || ProfileManager.CurrentProfile != null)
				{
					lstScriptedMismatch = ProfileManager.CheckScriptedInstallersIntegrity(ProfileManager.CurrentProfile, p_impProfile);
				}

				// Loads all the info necessary for the profile switch to the new profile inside a dictionary.
				Dictionary<string, string> profiles;
				IModProfile impPreviousProfile = ProfileManager.CurrentProfile;
				Dictionary<string, string> dicPreviousProfile = null;
				byte[] previousNativeOrder;
				try
				{
					ProfileManager.LoadProfile(p_impProfile, out profiles);
					byte[] nativeTargetOrder = profiles != null && profiles.ContainsKey(Nexus.Client.ModManagement.LoadOrder.NativeOrderProfileState.DictionaryKey)
						? System.Text.Encoding.UTF8.GetBytes(profiles[Nexus.Client.ModManagement.LoadOrder.NativeOrderProfileState.DictionaryKey]) : null;
					NativeLoadOrder?.ValidateProfileState(nativeTargetOrder);
					previousNativeOrder = NativeLoadOrder?.CaptureProfileState();
					if (impPreviousProfile != null) ProfileManager.LoadProfile(impPreviousProfile, out dicPreviousProfile);
				}
				catch (Exception error) when (NativeLoadOrder != null && (error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException ||
					error is Newtonsoft.Json.JsonException || error is System.Xml.XmlException || error is ArgumentException || error is InvalidOperationException))
				{
					System.Diagnostics.Trace.TraceWarning("Native profile preflight failed: {0}", error);
					if (!p_booSilentInstall) ExtendedMessageBox.Show(p_frmParent, LanguageManager.Format("Profiles.NativeOrder.PreflightFailed", "The profile's game load order could not be prepared: {0}", error.Message), CommonData.ModManagerName, MessageBoxButtons.OK, MessageBoxIcon.Error);
					AbortedProfileSwitch?.Invoke(this, new EventArgs());
					return;
				}

				if (profiles != null && profiles.Count > 0 && profiles.ContainsKey("modlist"))
				{
					lstVirtualLinks = ModManager.VirtualModActivator.LoadImportedList(profiles["modlist"], ProfileManager.GetProfilePath(p_impProfile));
					ModManager.VirtualModActivator.CheckLinkListIntegrity(lstVirtualLinks, out lstMissingModInfo, lstScriptedMismatch);
				}

				if (impPreviousProfile != null)
				{
					lstRollbackScriptedMismatch = ProfileManager.CheckScriptedInstallersIntegrity(p_impProfile, impPreviousProfile);
				}

				List<IVirtualModLink> lstPreviousVirtualLinks = new List<IVirtualModLink>(VirtualModActivator.VirtualLinks);
				ProfileDeploymentManifest deploymentManifest = ProfileManager.LoadDeploymentManifest(p_impProfile, lstVirtualLinks);
				ProfileDeploymentManifest previousDeploymentManifest = null;
				if (impPreviousProfile != null)
				{
					ProfileManager.UpdateCurrentDeploymentManifest();
					previousDeploymentManifest = ProfileManager.LoadDeploymentManifest(impPreviousProfile, lstPreviousVirtualLinks);
				}
				string strPreviousLoadOrder = GameMode.UsesPlugins && PluginManagerVM != null
					? System.Text.Encoding.UTF8.GetString(PluginManagerVM.ExportLoadOrder())
					: null;
				profileSwitchToken = new ProfileSwitchToken(p_booSilentInstall, p_booRestoring, p_impProfile, impPreviousProfile, lstVirtualLinks, lstPreviousVirtualLinks, deploymentManifest, previousDeploymentManifest, lstScriptedMismatch, lstRollbackScriptedMismatch, lstMissingModInfo, profiles, dicPreviousProfile, strPreviousLoadOrder);
				profileSwitchToken.PreviousNativeOrder = previousNativeOrder;
				ProfileManager.NativeOrderCaptureSuspended = NativeLoadOrder != null;

				// Deprecated, online profiles are no longer supported by NexusMods.
				/*
				if (!p_booSilentInstall && lstMissingModInfo.Count > 0 && p_impProfile.IsOnline && !string.IsNullOrEmpty(p_impProfile.OnlineID))
				{
					Dictionary<string, string> missingMods = new Dictionary<string, string>();

					foreach (var vmi in lstMissingModInfo)
					{
						List<IMod> lstManagedMods = new List<IMod>(ModManager.ManagedMods.ToList());
						IMod modMod = lstManagedMods.Find(x => GetIsSameMod(x, vmi));

                        if (modMod == null)
                        {
                            missingMods.Add(vmi.ModFileName, vmi.DownloadId);
                        }
                    }

					if (missingMods.Count > 0)
					{
						bool booLoaded = ProfileManager.LoadProfileFileList(p_impProfile);

						if (booLoaded)
                        {
                            CheckOnlineProfileIntegrity(p_impProfile, missingMods, ModManager.GameMode.ModeId);
                        }

                        return;
					}
				}*/

				SetupProfileSwitch(p_frmParent);
			}
		}

		/// <summary>
		/// Determines whether the planned profile switch can require creating or restoring a Virtual link in MultiHD mode.
		/// </summary>
		private bool ProfileSwitchRequiresVirtualElevation(ProfileDeploymentPlan p_pdpPlan, ProfileDeploymentManifest p_pdmManifest)
		{
			if (!ModManager.VirtualModActivator.MultiHDMode || UacUtil.IsElevated)
				return false;

			if (p_pdpPlan.ModsToInstall.Any(x => x.Context.Method == ModInstallMethod.Virtual))
				return true;

			var linkComparer = new VirtualModLinkEqualityComparer();
			if (profileSwitchToken != null && profileSwitchToken.VirtualLinks.Any(desired => desired.Active &&
				!VirtualModActivator.VirtualLinks.Any(current => current.Active && linkComparer.Equals(desired, current))))
				return true;

			foreach (IMod mod in p_pdpPlan.ModsToDeactivate)
			{
				if (ModManager.InstallationLog.GetModInstallMethod(mod) == ModInstallMethod.Virtual)
					return true;

				string modKey = ModManager.InstallationLog.GetModKey(mod);
				if (String.IsNullOrWhiteSpace(modKey))
					continue;
				foreach (ModDeploymentTarget target in ModManager.InstallationLog.GetDeploymentTargetsForMod(modKey))
				{
					IReadOnlyList<string> owners = ModManager.DeploymentManager.GetOwnerKeys(target);
					if (owners.Count == 0 || !owners[owners.Count - 1].Equals(modKey, StringComparison.OrdinalIgnoreCase) || owners.Count < 2)
						continue;
					string fallbackOwner = owners[owners.Count - 2];
					if (!fallbackOwner.Equals(ModManager.InstallationLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase) &&
						ModManager.InstallationLog.GetModInstallMethod(fallbackOwner) == ModInstallMethod.Virtual)
						return true;
				}
			}

			if (p_pdmManifest == null)
				return false;
			var profileMods = p_pdmManifest.Mods.ToDictionary(x => x.ProfileModId, StringComparer.OrdinalIgnoreCase);
			foreach (ProfileDeploymentTargetState targetState in p_pdmManifest.Targets)
			{
				if (targetState.Owners.Count == 0)
					continue;
				ProfileDeploymentOwner desiredWinner = targetState.Owners[targetState.Owners.Count - 1];
				ProfileDeploymentMod desiredMod;
				if (desiredWinner.IsOriginal || String.IsNullOrWhiteSpace(desiredWinner.ProfileModId) ||
					!profileMods.TryGetValue(desiredWinner.ProfileModId, out desiredMod) || desiredMod.Method != ModInstallMethod.Virtual)
					continue;

				IReadOnlyList<string> currentOwners = ModManager.DeploymentManager.GetOwnerKeys(targetState.Target);
				if (currentOwners.Count == 0)
					return true;
				IMod currentWinner = ModManager.DeploymentManager.GetOwnerMod(currentOwners[currentOwners.Count - 1]);
				if (currentWinner == null || !Path.GetFileName(currentWinner.Filename).Equals(desiredMod.FileName, StringComparison.OrdinalIgnoreCase))
					return true;
			}

			return false;
		}

		/// <summary>
		/// Executes the profile switch.
		/// </summary>
		/// <param name="parent"></param>
		/// <param name="restoring"></param>
		public void SetupProfileSwitch(Form parent)
		{
			m_booIsSwitching = true;
			IModProfile currentProfile = ProfileManager.CurrentProfile;
			ProfileDeploymentPlan deploymentPlan;

			try
			{
				deploymentPlan = ProfileManager.CreateDeploymentPlan(
					profileSwitchToken.Profile,
					profileSwitchToken.DeploymentManifest,
					profileSwitchToken.ScriptedMismatchList);
			}
			catch (Exception ex)
			{
				bool silent = profileSwitchToken.IsSilent;
				ModManager.VirtualModActivator.DisableLinkCreation = false;
				m_booIsSwitching = false;
				ProfileManager.SetCurrentProfile(currentProfile);
				ProfileManager.NativeOrderCaptureSuspended = false;
				profileSwitchToken = null;
				if (!silent)
					ExtendedMessageBox.Show(parent, ex.Message, CommonData.ModManagerName, MessageBoxButtons.OK, MessageBoxIcon.Error);
				AbortedProfileSwitch(this, new EventArgs());
				return;
			}

			if (ProfileSwitchRequiresVirtualElevation(deploymentPlan, profileSwitchToken.DeploymentManifest))
			{
				bool silent = profileSwitchToken.IsSilent;
				ModManager.VirtualModActivator.DisableLinkCreation = false;
				m_booIsSwitching = false;
				ProfileManager.SetCurrentProfile(currentProfile);
				ProfileManager.NativeOrderCaptureSuspended = false;
				profileSwitchToken = null;
				if (!silent)
					ExtendedMessageBox.Show(parent, LanguageManager.Get("Mods.MultiHd.AdminRequired.Message", "It looks like MultiHD mode is enabled but you're not running NMM as Administrator, you will be unable to install/activate mods or switch profiles." + Environment.NewLine + Environment.NewLine + "Close NMM and run it as Administrator to fix this."), LanguageManager.Get("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
				AbortedProfileSwitch(this, new EventArgs());
				return;
			}

			if (deploymentPlan.ModsToDeactivate.Count == 0 && deploymentPlan.ModsToInstall.Count == 0)
			{
				ExecuteProfileSwitch(parent);
				return;
			}

			ModManager.VirtualModActivator.DisableLinkCreation = true;
			var modsToDeactivate = new ReadOnlyObservableList<IMod>(new ThreadSafeObservableList<IMod>(deploymentPlan.ModsToDeactivate));
			ModManagerVM.ProfileSwitchSetup(modsToDeactivate, deploymentPlan.ModsToInstall, profileSwitchToken.Profile, currentProfile);
		}

		/// <summary>
		/// Executes the profile switch.
		/// </summary>
		/// <param name="parent"></param>
		/// <param name="restoring"></param>
		public void ExecuteProfileSwitch(Form parent)
		{
			m_booIsSwitching = true;
			ApplyProfileConfiguration(profileSwitchToken.ProfileDictionary);

			var lstMissingLinks = profileSwitchToken.VirtualLinks.Except(VirtualModActivator.VirtualLinks, new VirtualModLinkEqualityComparer()).ToList();
			var lstUnneededLinks = VirtualModActivator.VirtualLinks.Except(profileSwitchToken.VirtualLinks, new VirtualModLinkEqualityComparer()).ToList();

			ModManager.VirtualModActivator.DisableLinkCreation = false;
			ProfileSwitch(profileSwitchToken.Profile, lstMissingLinks, lstUnneededLinks, profileSwitchToken.IsSilent, profileSwitchToken.IsRestoring);
		}

		private bool GetIsSameMod(IMod p_modMod, IVirtualModInfo p_vmiModInfo)
		{
			var strFilename = Path.GetFileName(p_modMod.Filename);

			if (strFilename.Equals(p_vmiModInfo.ModFileName, StringComparison.InvariantCultureIgnoreCase))
			{
				return true;
			}

			if (!string.IsNullOrEmpty(p_modMod.DownloadId) && !string.IsNullOrEmpty(p_vmiModInfo.DownloadId))
			{
				if (p_modMod.DownloadId.Equals(p_vmiModInfo.DownloadId))
				{
					return true;
				}
			}

			return !string.IsNullOrEmpty(p_modMod.DownloadId) && !string.IsNullOrEmpty(p_vmiModInfo.UpdatedDownloadId) && p_modMod.DownloadId.Equals(p_vmiModInfo.UpdatedDownloadId);
		}

		public bool? CheckAlreadyDownloading(string p_strUrl, string p_strKey)
		{
			foreach (var adtTask in DownloadMonitorVM.Tasks)
			{
				if (!string.IsNullOrEmpty(adtTask.DescriptorSourcePath))
				{
					if (Path.GetFileName(adtTask.DescriptorSourcePath).Equals(p_strKey, StringComparison.OrdinalIgnoreCase))
					{
						return adtTask.Status == TaskStatus.Incomplete || adtTask.Status == TaskStatus.Paused
							? (bool?)null
							: true;
					}

					if (adtTask.SourceUri.Equals(p_strUrl) && adtTask.Status == TaskStatus.Paused)
					{
						return null;
					}
				}
				else if (adtTask.SourceUri.Equals(p_strUrl) && adtTask.Status == TaskStatus.Paused)
				{
					return null;
				}
			}

			return false;
		}

		public void ResumeIncompleteDownloads(List<string> p_lstIncompleteDownloads)
		{
			var lstAddModTask = new List<AddModTask>();

			foreach (var adtTask in DownloadMonitorVM.Tasks)
			{
				if (adtTask.ReturnValue != null && p_lstIncompleteDownloads.Contains(adtTask.ReturnValue.ToString(), StringComparer.OrdinalIgnoreCase) && (adtTask.Status == TaskStatus.Incomplete || adtTask.Status == TaskStatus.Paused))
				{
					lstAddModTask.Add(adtTask);
				}
			}

			if (lstAddModTask.Count > 0)
			{
				DownloadMonitorVM.ResumeAllTasks(lstAddModTask);
			}
		}

		private class VirtualModLinkEqualityComparer : IEqualityComparer<IVirtualModLink>
		{
			public bool Equals(IVirtualModLink x, IVirtualModLink y)
			{
				if (ReferenceEquals(x, y))
				{
					return true;
				}

				if (x == null || y == null)
				{
					return false;
				}

				return x.RealModPath.Equals(y.RealModPath, StringComparison.InvariantCultureIgnoreCase) && x.VirtualModPath.Equals(y.VirtualModPath, StringComparison.InvariantCultureIgnoreCase);
			}

			public int GetHashCode(IVirtualModLink obj)
			{
				return obj.RealModPath.GetHashCode();
			}
		}

		/// <summary>
		/// Handles the <see cref="IGameLauncher.GameLaunching"/> event of the game launcher.
		/// </summary>
		/// <remarks>This displays, as appropriate, a message asking if the user wants the application to close
		/// after game launch.</remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="CancelEventArgs"/> describing the event arguments.</param>
		private void GameLauncher_GameLaunching(object sender, CancelEventArgs e)
		{
			if (!EnvironmentInfo.Settings.CloseModManagerAfterGameLaunchIsRemembered)
			{
				var booClose = ConfirmCloseAfterGameLaunch(out var booRemember);
				EnvironmentInfo.Settings.CloseModManagerAfterGameLaunchIsRemembered = booRemember;
				EnvironmentInfo.Settings.CloseModManagerAfterGameLaunch = booClose;
				EnvironmentInfo.Settings.Save();
			}
		}

		/// <summary>
		/// Logs in/out of all mod repositories.
		/// </summary>
		private void ToggleLogin()
		{
			lock (ModRepository)
			{
				if (ModRepository.IsOffline)
				{
					ModManager.Login();
				}
				else
				{
					try
					{
						ModRepository.Logout();
					}
					finally
					{
						ModManager.Logout();
					}
				}
			}
		}
	}
}
