namespace Nexus.Client
{
	using System;
	using System.Collections.Generic;
	using System.Collections.Specialized;
	using System.ComponentModel;
	using System.Data.SQLite;
	using System.Diagnostics;
	using System.Drawing;
	using System.IO;
	using System.Linq;
	using System.Text;
	using System.Threading.Tasks;
	using System.Windows.Forms;

	using DevExpress.XtraBars;
	using DevExpress.XtraEditors.Controls;
	using DevExpress.XtraEditors.Repository;
	using DevExpress.XtraSplashScreen;

	using Nexus.Client.BackgroundTasks;
	using Nexus.Client.BackgroundTasks.UI;
	using Nexus.Client.Commands;
	using Nexus.Client.CollectionManagement;
	using Nexus.Client.CollectionManagement.UI;
	using Nexus.Client.DownloadMonitoring.UI;
	using Nexus.Client.UI.Controls;
	using Nexus.Client.Games;
	using Nexus.Client.Games.ManagedContent;
	using Nexus.Client.ModManagement.ManagedContent.UI;
	using Nexus.Client.Games.Settings;
	using Nexus.Client.Games.Tools;
	using Nexus.Client.ModActivationMonitoring.UI;
	using Nexus.Client.ModManagement;
	using Nexus.Client.ModManagement.UI;
	using Nexus.Client.ModManagement.Witcher3.UI;
	using Nexus.Client.ModRepositories;
	using Nexus.Client.Mods;
	using Nexus.Client.Mods.Formats.FOMod;
	using Nexus.Client.PluginManagement.UI;
	using Nexus.Client.Settings.UI;
	using Nexus.Client.SSO;
	using Nexus.Client.UI;
	using Nexus.Client.Util;
	using Nexus.Client.Util.Collections;
	using Nexus.Client.Util.Localization;
	using Nexus.UI.Controls;

	using DevExpress.LookAndFeel;
	using DevExpress.Skins;

	using DevExpress.XtraEditors;

	/// <summary>
	/// The main form of the mod manager.
	/// </summary>
	public partial class MainForm : ManagedFontXtraForm
	{
		private MainFormVM _viewModel;
		private bool _persistentSessionShell;
		private readonly EnvironmentInfo _shellEnvironmentInfo;
		private FormWindowState _lastWindowState = FormWindowState.Normal;
		private IModManagerView _modManagerControl;
		private PluginManagerDXControl _pluginManagerControl;
		private DownloadMonitorControl _downloadMonitorControl;
		private ModActivationMonitorControl _modActivationMonitorControl;
		private CategoryManagerControl _categoryManagerControl;
		private FileManagerControl _fileManagerControl;
		private CollectionsPreviewControl _collectionsPreviewControl;
		private Wabbajack.UI.WabbajackGalleryControl _wabbajackGalleryControl;
		private Witcher3LoadOrderControl _witcher3LoadOrderControl;
		private ManagedContentComponentsControl _managedContentComponentsControl;
		private ModManagement.LoadOrder.UI.LoadOrderControl _loadOrderControl;
		private readonly Timer _activePluginsProfileSaveTimer = new Timer();
		private bool _activePluginsProfileSavePending;
		private readonly List<ITool> _boundGameTools = new List<ITool>();

		// Localized status text used by frequently-fired UI update paths. Resolve once
		// when the MainForm is constructed so normal counters/refresher events never
		// perform localization lookups.
		private string _statusTotalPluginsPrefix;
		private string _statusActivePluginsPrefix;
		private string _statusTotalModsPrefix;
		private string _statusInstalledModsPrefix;
		private string _statusActiveModsPrefix;
		private string _statusDownloadProgressLabel;
		private string _statusFileSingular;
		private string _statusFilePlural;
		private string _statusTooManyPluginsHintFormat;
		private string _statusNotLoggedIn;
		private string _statusLoginHint;
		private string _statusLogoutHint;
		private string _statusActivationInstalling;
		private string _statusActivationUninstalling;
		private string _statusActivationUpgrading;

		private const string DevExpressSkinSettingsKey = "mainForm.DevExpressSkin";

		private BarStaticItem _devExpressSkinLabel;
		private BarEditItem _devExpressSkinComboBox;
		private RepositoryItemComboBox _devExpressSkinRepository;
		private bool _updatingDevExpressSkinSelector;

		public string OptionalPremiumMessage = string.Empty;

		FormWindowState LastWindowState = FormWindowState.Minimized;

		private static string L(string key, string fallback)
		{
			return LanguageManager.Get(key, fallback);
		}

		private void InitializeMainLocalizationCache()
		{
			_statusTotalPluginsPrefix = L("MainForm.Status.TotalPlugins", "  Total plugins: ");
			_statusActivePluginsPrefix = L("MainForm.Status.ActivePlugins", "     Active plugins: ");
			_statusTotalModsPrefix = L("MainForm.Status.TotalMods", "  Total mods: ");
			_statusInstalledModsPrefix = L("MainForm.Status.InstalledMods", "     Installed mods: ");
			_statusActiveModsPrefix = L("MainForm.Status.ActiveMods", "     Active mods: ");
			_statusDownloadProgressLabel = L("MainForm.Status.DownloadProgress", "Download Progress:");
			_statusFileSingular = L("MainForm.Status.FileSingular", "File");
			_statusFilePlural = L("MainForm.Status.FilePlural", "Files");
			_statusTooManyPluginsHintFormat = LanguageManager.GetFormat("MainForm.Status.TooManyActivePlugins", "There may be too many active plugins. {0} might not start!");
			_statusNotLoggedIn = L("MainForm.Status.NotLoggedIn", "You are not logged in.");
			_statusLoginHint = L("MainForm.Status.Login", "Login");
			_statusLogoutHint = L("MainForm.Status.Logout", "Logout");
			_statusActivationInstalling = L("MainForm.Status.ModActivation.Installing", "Mod Activation: Installing ");
			_statusActivationUninstalling = L("MainForm.Status.ModActivation.Uninstalling", "Mod Activation: Uninstalling ");
			_statusActivationUpgrading = L("MainForm.Status.ModActivation.Upgrading", "Mod Activation: Upgrading ");
		}


		#region Properties

		/// <summary>
		/// Gets or sets the view model that provides the data and operations for this view.
		/// </summary>
		/// <value>The view model that provides the data and operations for this view.</value>
		[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
		protected MainFormVM ViewModel
		{
			get => _viewModel;
			set
			{
				_viewModel = value;

				_viewModel.ProfileManager.ModProfiles.CollectionChanged += ModProfiles_CollectionChanged;
				_viewModel.ProfileSwitching += ViewModel_ProfileSwitching;
				_viewModel.AbortedProfileSwitch += ViewModel_AbortedProfileSwitch;
				_viewModel.ProfileDownloading += ViewModel_ProfileDownloading;
				_viewModel.ProfileSharing += ViewModel_ProfileSharing;
				_viewModel.MigratingMods += ViewModel_MigratingMods;
				_viewModel.ModManager.VirtualModActivator.ModActivationChanged += VirtualModActivator_ModActivationChanged;
				_viewModel.ModManager.VirtualModActivator.VirtualStoreMutationEnded += VirtualModActivator_VirtualStoreMutationEnded;
				_viewModel.CheckingOnlineProfileIntegrity += ViewModel_CheckingOnlineProfileIntegrity;
				_viewModel.ProfileManager.CheckOnlineProfileIntegrityStarted += ViewModel_CheckingOnlineProfileIntegrity;
				_viewModel.ApplyingImportedLoadOrder += ViewModel_ApplyingImportedLoadOrder;
				_viewModel.CreatingBackup += ViewModel_CreatingBackup;
				_viewModel.RestoringBackup += ViewModel_RestoringBackup;
				_viewModel.PurgingLooseFiles += ViewModel_PurgingLooseFiles;
				_viewModel.ConfigFilesFixing += ViewModel_ConfigFilesFixing;
				_viewModel.ModManagerVM.ProfileSwitchSettingUp += ModManagerVM_ProfileSwitchSettingUp;
				_modManagerControl.ViewModel = _viewModel.ModManagerVM;

				_categoryManagerControl.ViewModel = _viewModel.ModManagerVM;

				if (ViewModel.UsesPlugins)
				{
					_pluginManagerControl.ViewModel = _viewModel.PluginManagerVM;
					_pluginManagerControl.PluginManager = _viewModel.PluginManager;
					_viewModel.PluginManager.ActivePlugins.CollectionChanged += ActivePlugins_CollectionChanged;
					_pluginManagerControl.ViewModel.PluginMoved += pmcPluginManager_PluginMoved;
					_pluginManagerControl.ViewModel.ApplyingImportedLoadOrder += ViewModel_ApplyingImportedLoadOrder;
				}

				_modActivationMonitorControl.ViewModel = _viewModel.ModActivationMonitorVM;
				_fileManagerControl.ViewModel = _viewModel.ModManagerVM;
				if (_viewModel.Witcher3ModSettingsLifecycle != null)
					_witcher3LoadOrderControl.Initialize(_viewModel, () => IsMainDocumentActive(_witcher3LoadOrderControl));
				if (_viewModel.GameMode is IManagedContentComponentProvider)
					_managedContentComponentsControl.Initialize(_viewModel, () => IsMainDocumentActive(_managedContentComponentsControl),
						owner => _witcher3LoadOrderControl.AutofixMissingEntriesAsync(owner));
				if (_viewModel.NativeLoadOrder != null)
					_loadOrderControl.Initialize(_viewModel, () => IsMainDocumentActive(_loadOrderControl));
				_viewModel.ConfirmLoadOrderLeave = ConfirmLoadOrderLeave;
				_collectionsPreviewControl.Initialize(_viewModel.CollectionNxmDispatcher, _viewModel.CollectionWorkflow,
					_viewModel.CollectionCaptureWorkflow, _viewModel.CollectionManagementWorkflow, _viewModel.CollectionReplacementWorkflow,
					_viewModel.CollectionRevisionUpdateWorkflow);
				_wabbajackGalleryControl.Initialize(_viewModel.WabbajackGallery, _viewModel,
					(collection, settingsDirectory) => _collectionsPreviewControl.OpenPreparedWabbajackAsync(collection, settingsDirectory));
				_downloadMonitorControl.ViewModel = _viewModel.DownloadMonitorVM;
				_downloadMonitorControl.ViewModel.ActiveTasks.CollectionChanged += ActiveTasks_CollectionChanged;
				_downloadMonitorControl.ViewModel.Tasks.CollectionChanged += Tasks_CollectionChanged;
				_downloadMonitorControl.ViewModel.PropertyChanged += ActiveTasks_PropertyChanged;

				ViewModel.ModRepository.UserStatusUpdate += ModRepository_UserStatusUpdate;

				ApplyTheme(_viewModel.ModeTheme);

				Text = _viewModel.Title;

				_viewModel.ConfirmUpdaterAction = ConfirmUpdaterAction;
				_viewModel.UpdateDialogOwner = this;

				ClearTransientPopupItems(popupHelp);
				foreach (HelpInformation.HelpLink helpLink in _viewModel.HelpInfo.HelpLinks)
				{
					BarButtonItem helpItem = new BarButtonItem(barManagerMain, GetHelpLinkCaption(helpLink.Name))
					{
						Tag = helpLink,
						Hint = helpLink.Url
					};
					helpItem.ItemClick += HelpItem_ItemClick;
					popupHelp.AddItem(helpItem);
				}


				SetBarItemVisible(tsbSkyrimDownloads, _viewModel.ModManagerVM.HasDownloadModeChoice);

				if (_viewModel.ModManagerVM.HasDownloadModeChoice)
				{
					tsbSkyrimDownloads.Caption = _viewModel.ModManagerVM.DownloadModeFeedback;
					_modManagerControl.ViewModel.DownloadModeChanged += ViewModel_SwitchingSkyrimDownloadMode;
				}

				BindCommands();
				RefreshInstallMethodSelector();
			}
		}

		private static string GetHelpLinkCaption(string name)
		{
			switch (name)
			{
				case "Support and Feedback (Official NMM Discord)":
					return L("MainForm.Help.SupportFeedback", "Support and Feedback (Official NMM Discord)");
				case "Beta Wiki":
					return L("MainForm.Help.BetaWiki", "Beta Wiki");
				case "Report a Bug":
					return L("MainForm.Help.ReportBug", "Report a Bug");
				default:
					return name;
			}
		}

		private void ViewModel_SwitchingSkyrimDownloadMode(object sender, EventArgs e)
		{
			tsbSkyrimDownloads.Caption = _viewModel.ModManagerVM.DownloadModeFeedback;
		}

		private void ModManagerVM_ProfileSwitchSettingUp(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ModManagerVM_ProfileSwitchSettingUp, sender, e);
				return;
			}
			_modManagerControl.ToggleDisabledSummary(true);
			DialogResult setupResult = ProgressDialog.ShowDialog(this, e.Argument);
			_modManagerControl.ToggleDisabledSummary(false);

			if (setupResult != DialogResult.OK || e.Argument.Status != BackgroundTasks.TaskStatus.Complete)
			{
				HandleFailedProfileSwitch(GetBackgroundTaskError(e.Argument, L("Profiles.Switch.SetupFailed", "The selected profile could not be prepared.")));
				return;
			}

			ViewModel.ExecuteProfileSwitch(this);
		}

		#endregion

		#region Constructors

		/// <summary>
		/// A simple constructor that initializes the view with its dependencies.
		/// </summary>
		/// <param name="viewModel">The view model that provides the data and operations for this view.</param>
		public MainForm(MainFormVM viewModel, GameModeRegistry supportedGames = null)
		{
			if (viewModel == null) throw new ArgumentNullException(nameof(viewModel));
			// The process bootstrap supplies the concrete environment; the VM exposes only IEnvironmentInfo.
			_shellEnvironmentInfo = viewModel.EnvironmentInfo as EnvironmentInfo
				?? throw new ArgumentException("The main window requires the application EnvironmentInfo.", nameof(viewModel));
			IconOptions.Icon = Properties.Resources.NMM_CE_P_Logo;
			_gameDiscoveryRegistry = supportedGames;

			// Restore the global skin before any DevExpress controls are created.
			InitializeDevExpressLookAndFeel(_shellEnvironmentInfo);
			InitializeGameDiscoveryDocument();
			InitializeMainLocalizationCache();

			InitializeComponent();
			InitializeMainBars();
			InitializeDevExpressSkinSelector();
			InitializeDevExpressDisplaySelector(_shellEnvironmentInfo);
			BuildMainToolbarLinks();

			FormClosing += CheckDownloadsOnClosing;
			FormClosing += MainForm_FormClosing;

			ResizeEnd += MainForm_ResizeEnd;
			ResizeBegin += MainForm_ResizeBegin;
			Resize += MainForm_Resize;
			Shown += MainForm_Shown;
			_activePluginsProfileSaveTimer.Interval = 250;
			_activePluginsProfileSaveTimer.Tick += ActivePluginsProfileSaveTimer_Tick;

			InitializeGameSurfaceControls(viewModel, true);
			ViewModel = viewModel;
			_gameDiscoveryDocument.SetSessionReady();
			ShowEmbeddedDockContents();
			ApplyDevExpressDisplaySettingsToSurfaces();

			try
			{
				InitializeDocuments();
			}
			catch
			{
				ResetUI();
			}

			viewModel.EnvironmentInfo.Settings.WindowPositions.GetWindowPosition("MainForm", this);
			_lastWindowState = WindowState;
		}



		/// <summary>Creates a fresh set of per-game surfaces. The host is process-scoped;</summary>
		/// <remarks>The first-session path adds monitor docks to the already-created shell.</remarks>
		private void InitializeGameSurfaceControls(MainFormVM viewModel, bool createDockHost)
		{
			_pluginManagerControl = new PluginManagerDXControl();
			_modManagerControl = new ModManagerDXControl();
			_downloadMonitorControl = new DownloadMonitorControl();
			_modActivationMonitorControl = new ModActivationMonitorControl();
			_categoryManagerControl = new CategoryManagerControl();
			_categoryManagerControl.CollapseAllCategoriesRequested += CategoryManagerControl_CollapseAllCategoriesRequested;
			_categoryManagerControl.ExpandAllCategoriesRequested += CategoryManagerControl_ExpandAllCategoriesRequested;
			_fileManagerControl = new FileManagerControl();
			_collectionsPreviewControl = new CollectionsPreviewControl();
			_wabbajackGalleryControl = new Wabbajack.UI.WabbajackGalleryControl();
			_witcher3LoadOrderControl = new Witcher3LoadOrderControl();
			_managedContentComponentsControl = new ManagedContentComponentsControl();
			_loadOrderControl = viewModel.NativeLoadOrder == null ? null : new ModManagement.LoadOrder.UI.LoadOrderControl();
			_collectionsPreviewControl.PreviewActivated += CollectionsPreviewControl_PreviewActivated;
			_collectionsPreviewControl.ManagedModRequested += CollectionsPreviewControl_ManagedModRequested;
			_collectionsPreviewControl.ManagedAssociationsChanged += CollectionsPreviewControl_ManagedAssociationsChanged;
			if (createDockHost)
				InitializeMainDockingInfrastructure();
			else
			{
				// A restored DevExpress layout can replace DockPanel objects.
				RefreshMonitorDockPanelReferences();
				if (_downloadMonitorDockPanel == null || _modActivationMonitorDockPanel == null)
					CreateMonitorDockPanels();
				else
				{
					// Same process-scoped dock panels, fresh game-scoped monitor controls.
					_downloadMonitorControl.TextChanged += DownloadMonitor_TextChanged;
					_modActivationMonitorControl.TextChanged += ModActivationMonitor_TextChanged;
					EnsureMonitorDockContent(_downloadMonitorDockPanel, _downloadMonitorControl);
					EnsureMonitorDockContent(_modActivationMonitorDockPanel, _modActivationMonitorControl);
					_downloadMonitorDockPanel.Visibility = DevExpress.XtraBars.Docking.DockVisibility.Visible;
					_modActivationMonitorDockPanel.Visibility = DevExpress.XtraBars.Docking.DockVisibility.Visible;
				}
			}
			_modManagerControl.SetTextBoxFocus += MmgModManagerControlSetTextBoxFocus;
			_modManagerControl.ResetSearchBox += MmgModManagerControlResetSearchBox;
			_modManagerControl.UpdateModsCount += MmgModManagerControlUpdateModsCount;
			_modManagerControl.UninstallModFromProfiles += ModManagerControlUninstallModFromProfiles;
			_modManagerControl.UninstalledAllMods += MmgModManagerControlUninstalledAllMods;
			_downloadMonitorControl.SetTextBoxFocus += DmcDownloadMonitorControlSetTextBoxFocus;
			_pluginManagerControl.UpdatePluginsCount += PmcPluginManagerControlUpdatePluginsCount;
			_pluginManagerControl.PluginMoved += pmcPluginManager_PluginMoved;
			_modActivationMonitorControl.UpdateBottomBarFeedback += MacModActivationMonitorControlUpdateBottomBarFeedback;
			viewModel.ModManager.LoginTask.PropertyChanged += LoginTask_PropertyChanged;
			viewModel.ModRepository.RateLimitExceeded += ModRepository_RateLimitExceeded;

			if (viewModel.GameMode.SupportedToolsLauncher != null)
			{
				viewModel.GameMode.SupportedToolsLauncher.ChangedToolPath += SupportedTools_ChangedToolPath;
			}

		}

		/// <summary>
		/// Constructs a lightweight, game-independent MainForm. Game services and large mod
		/// controls are intentionally not created. The session controller will attach them
		/// in the following implementation stage.
		/// </summary>
		public MainForm(EnvironmentInfo environmentInfo)
		{
			_persistentSessionShell = true;
			_shellEnvironmentInfo = environmentInfo ?? throw new ArgumentNullException(nameof(environmentInfo));
			// Windows sees the shell before a game attaches, so its taskbar icon must already be assigned.
			IconOptions.Icon = Properties.Resources.NMM_CE_P_Logo;
			InitializeDevExpressLookAndFeel(_shellEnvironmentInfo);
			InitializeGameDiscoveryDocument();
			InitializeMainLocalizationCache();
			InitializeComponent();
			InitializeMainBars();
			InitializeDevExpressSkinSelector();
			InitializeDevExpressDisplaySelector(_shellEnvironmentInfo);
			BuildMainToolbarLinks();

			FormClosing += MainForm_FormClosing;
			Shown += MainForm_Shown;
			InitializeNoGameDocuments();
			InitializeMainDockingInfrastructure();
			EnsureMainDocuments();
			DisableGameDependentBars();
			ApplyDevExpressDisplaySettingsToSurfaces();
			Text = MainFormVM.FormatTitle(_shellEnvironmentInfo.ApplicationVersion);
			_shellEnvironmentInfo.Settings.WindowPositions.GetWindowPosition("MainForm", this);
			_lastWindowState = WindowState;
		}

		private void ModRepository_RateLimitExceeded(object sender, RateLimitExceededArgs args)
		{
			if (IsDisposed || Disposing || !IsHandleCreated) return;
			try
			{
				BeginInvoke((MethodInvoker)(() =>
				{
					if (!IsDisposed && !Disposing && Object.ReferenceEquals(sender, ViewModel?.ModRepository))
						OnRateLimitExceeded(args);
				}));
			}
			catch (InvalidOperationException) { }
		}

		private void OnRateLimitExceeded(RateLimitExceededArgs args)
		{
			if (args?.RateLimit == null)
			{
				XtraMessageBox.Show(this, L("MainForm.RateLimit.Exceeded.UnknownMessage", "The Nexus Mods API reported that the request limit was exceeded. Try again later."), L("MainForm.RateLimit.Exceeded.Title", "API Rate Limit exceeded"), MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
				return;
			}

			var minutes = Math.Max(0, Math.Floor((args.RateLimit.HourlyReset - DateTimeOffset.UtcNow).TotalMinutes));
			XtraMessageBox.Show(this, LanguageManager.Format("MainForm.RateLimit.Exceeded.Message", "You've reached your daily and hourly limit. Try again in {0} minutes.", minutes), L("MainForm.RateLimit.Exceeded.Title", "API Rate Limit exceeded"), MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
		}

		private void ToolStripButtonRateLimitOnClick(object sender, EventArgs e)
		{
			if (ViewModel.UserStatus != null)
			{
				var rateLimit = ViewModel.ModRepository.RateLimit;
				if (rateLimit == null)
				{
					XtraMessageBox.Show(this, L("MainForm.RateLimit.Unavailable", "Rate limit information is not available yet."), L("MainForm.RateLimit.Status.Title", "API Rate Limit status"), MessageBoxButtons.OK, MessageBoxIcon.Information);
					return;
				}

				var dailyReset = rateLimit.DailyReset - DateTimeOffset.UtcNow;

				var info = LanguageManager.Format("MainForm.RateLimit.Status.Message", "Daily: {0}/{1} requests left (resets in {2}h {3} m)\nHourly: {4}/{5} requests left (resets in {6} m)",
					rateLimit.DailyRemaining, rateLimit.DailyLimit, dailyReset.Hours, dailyReset.Minutes,
					rateLimit.HourlyRemaining, rateLimit.HourlyLimit, Math.Floor((rateLimit.HourlyReset - DateTimeOffset.UtcNow).TotalMinutes));
				XtraMessageBox.Show(this, info, L("MainForm.RateLimit.Status.Title", "API Rate Limit status"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			else
			{
				XtraMessageBox.Show(this, L("MainForm.RateLimit.LoginRequired", "You need to be logged in to view rate limits."), L("MainForm.RateLimit.Status.Title", "API Rate Limit status"), MessageBoxButtons.OK, MessageBoxIcon.Hand);
			}
		}

		#endregion

		#region Startup Checks

		/// <summary>
		/// Checks whether legacy install-log state needs user attention.
		/// </summary>
		private void ModMigrationCheck()
		{
			if (ViewModel.ProfileManager?.CurrentProfile != null)
			{
				ViewModel.ModManager.VirtualModActivator.Initialize();

				if (!ViewModel.ModManager.VirtualModActivator.Initialized)
				{
					ViewModel.ModManager.VirtualModActivator.Setup();
				}

				return;
			}

			if (ViewModel.RequiresModMigration())
			{
				var strMigrationWarning = LanguageManager.Format("MainForm.Startup.LegacyInstall.Message", "NMM found an old install-log setup for this game mode." + Environment.NewLine + Environment.NewLine +
					"The legacy migration tool used to reinstall or uninstall every active mod automatically. That process is no longer run at startup because it can remove working files without enough user control." + Environment.NewLine + Environment.NewLine +
					"Detected active install-log entries: {0}" + Environment.NewLine +
					"Virtual install folder: {1}" + Environment.NewLine + Environment.NewLine +
					"NMM will keep the existing files in place. Some profile and virtual-install features may not work correctly until this setup is repaired manually." + Environment.NewLine + Environment.NewLine +
					"Recommended recovery path:" + Environment.NewLine +
					"1. Back up the game folder, NMM config folder, and mod archives." + Environment.NewLine +
					"2. Verify that the Mods folder and Virtual Install folder in Settings point to the correct locations." + Environment.NewLine +
					"3. Reinstall or reactivate the affected mods manually once the folders are correct.",
					ViewModel.ModManager.InstallationLog.ActiveMods.Count, ViewModel.ModManager.VirtualModActivator.VirtualPath);

				ExtendedMessageBox.Show(this, strMigrationWarning, L("MainForm.Startup.LegacyInstall.Title", "Legacy install setup detected"), MessageBoxButtons.OK, MessageBoxIcon.Warning);

				if (!ViewModel.ModManager.VirtualModActivator.Initialized)
				{
					ViewModel.ModManager.VirtualModActivator.Setup();
				}
			}
		}

		/// <summary>
		/// Checks whether to show a game specific disclaimer.
		/// </summary>
		private void ShowGameSpecificDisclaimer()
		{
			string warning = ViewModel.RequiresStartupWarning();
			if (!string.IsNullOrEmpty(warning))
			{
				ExtendedMessageBox.Show(this, warning, L("MainForm.Startup.GameDisclaimer.Title", "New game version disclaimer"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private void ConfigFilesCheck()
		{
			var lstConfigFiles = new List<string>();

			var strVirtualConfigFile = ViewModel.VirtualModActivator.RequiresFixing();

			if (!string.IsNullOrEmpty(strVirtualConfigFile))
			{
				lstConfigFiles.Add(strVirtualConfigFile);
			}

			var strCurrentProfile = ViewModel.VirtualModActivator.RequiresFixing(ViewModel.ProfileManager.GetProfileModListPath(ViewModel.ProfileManager.CurrentProfile));

			if (!string.IsNullOrEmpty(strCurrentProfile))
			{
				lstConfigFiles.Add(strCurrentProfile);
			}

			if (lstConfigFiles.Count > 0)
			{
				ViewModel.FixConfigFiles(lstConfigFiles, null);
			}
		}

		#endregion

		#region DevExpress Skin

		private static void InitializeDevExpressLookAndFeel(EnvironmentInfo environmentInfo)
		{
			SkinManager.EnableFormSkins();

			if (environmentInfo?.Settings?.DockPanelLayouts == null)
				return;

			if (!environmentInfo.Settings.DockPanelLayouts.ContainsKey(
					DevExpressSkinSettingsKey))
			{
				return;
			}

			string savedSkin =
				environmentInfo.Settings.DockPanelLayouts[
					DevExpressSkinSettingsKey];

			if (String.IsNullOrWhiteSpace(savedSkin))
				return;

			bool skinExists = SkinManager.Default.Skins
				.Cast<SkinContainer>()
				.Any(
					skin => String.Equals(
						skin.SkinName,
						savedSkin,
						StringComparison.OrdinalIgnoreCase));

			if (skinExists)
				UserLookAndFeel.Default.SetSkinStyle(savedSkin);
		}

		/// <summary>
		/// Creates the native DevExpress skin selector used by the main toolbar.
		/// </summary>
		private void InitializeDevExpressSkinSelector()
		{
			_devExpressSkinLabel = new BarStaticItem
			{
				Manager = barManagerMain,
				Caption = L("MainForm.Skin.Caption", "UI Skin:")
			};

			_devExpressSkinRepository = new RepositoryItemComboBox
			{
				TextEditStyle = TextEditStyles.DisableTextEditor
			};
			barManagerMain.RepositoryItems.Add(_devExpressSkinRepository);

			_devExpressSkinComboBox = new BarEditItem(barManagerMain, _devExpressSkinRepository)
			{
				EditWidth = 165,
				Hint = L("MainForm.Skin.Hint", "Select the appearance of DevExpress controls")
			};

			_updatingDevExpressSkinSelector = true;
			try
			{
				IEnumerable<string> availableSkins = SkinManager.Default.Skins.Cast<SkinContainer>()
					.Select(skin => skin.SkinName)
					.Where(name => !String.IsNullOrWhiteSpace(name))
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase);

				foreach (string skinName in availableSkins)
					_devExpressSkinRepository.Items.Add(skinName);

				string currentSkin = UserLookAndFeel.Default.SkinName;
				string selectedSkin = _devExpressSkinRepository.Items.Cast<object>()
					.Select(Convert.ToString)
					.FirstOrDefault(item => String.Equals(item, currentSkin, StringComparison.OrdinalIgnoreCase));

				if (selectedSkin == null && _devExpressSkinRepository.Items.Count > 0)
					selectedSkin = Convert.ToString(_devExpressSkinRepository.Items[0]);

				_devExpressSkinComboBox.EditValue = selectedSkin;
			}
			finally
			{
				_updatingDevExpressSkinSelector = false;
			}

			_devExpressSkinComboBox.EditValueChanged += DevExpressSkinComboBox_EditValueChanged;
		}

		/// <summary>
		/// Applies and persists a skin selected from the DevExpress toolbar editor.
		/// </summary>
		private void DevExpressSkinComboBox_EditValueChanged(object sender, EventArgs e)
		{
			if (_updatingDevExpressSkinSelector)
				return;

			string skinName = Convert.ToString(_devExpressSkinComboBox.EditValue);
			if (String.IsNullOrWhiteSpace(skinName) || String.Equals(UserLookAndFeel.Default.SkinName, skinName, StringComparison.OrdinalIgnoreCase))
				return;

			UserLookAndFeel.Default.SetSkinStyle(skinName);
			_modManagerControl?.ForceListRefresh();
			ApplyDevExpressDisplaySettingsToSurfaces();

			if (_shellEnvironmentInfo?.Settings?.DockPanelLayouts != null)
			{
				_shellEnvironmentInfo.Settings.DockPanelLayouts[DevExpressSkinSettingsKey] = skinName;
				_shellEnvironmentInfo.Settings.Save();
			}

			_devExpressSkinComboBox.Hint = LanguageManager.Format("MainForm.Skin.Current", "Current skin: {0}", skinName);
		}

		#endregion

		/// <summary>
		/// Initializes the main UI components.
		/// </summary>
		/// <remarks>
		/// If the metrics of the various UI components have been saved, they are loaded. Otherwise,
		/// the default layout is applied.
		/// </remarks>
		protected void InitializeDocuments()
		{
			EnsureMainDocuments();
			RestoreMainDockingLayout();

			if (ViewModel.UsesPlugins)
			{
				toolStripLabelPluginsCounter.Caption = _statusTotalPluginsPrefix + ViewModel.PluginManagerVM.ManagedPlugins.Count + _statusActivePluginsPrefix;

				var myFontFamily = new FontFamily(GetBarItemFont(toolStripLabelActivePluginsCounter).Name);

				int limitedPluginsCount = ViewModel.PluginManagerVM.ActivePlugins.Count(x => x != null && !x.IgnoreIndexing);

				if (ViewModel.PluginManagerVM.MaxAllowedActivePluginsCount > 0 && limitedPluginsCount > ViewModel.PluginManagerVM.MaxAllowedActivePluginsCount)
				{
					var icoIcon = new Icon(SystemIcons.Warning, 16, 16);
					toolStripLabelActivePluginsCounter.ImageOptions.Image = icoIcon.ToBitmap();
					SetBarItemForeColor(toolStripLabelActivePluginsCounter, Color.Red);

					if (myFontFamily.IsStyleAvailable(FontStyle.Bold))
					{
						SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Bold);
					}
					else if (myFontFamily.IsStyleAvailable(FontStyle.Regular))
					{
						SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Regular);
					}

					toolStripLabelActivePluginsCounter.Caption = limitedPluginsCount.ToString() + " (" + ViewModel.PluginManagerVM.ActivePlugins.Count(x => x != null).ToString() + ")";
					toolStripLabelActivePluginsCounter.Hint = String.Format(_statusTooManyPluginsHintFormat, ViewModel.CurrentGameModeName);
				}
				else
				{
					toolStripLabelActivePluginsCounter.ImageOptions.Image = null;
					SetBarItemForeColor(toolStripLabelActivePluginsCounter, Color.Empty);

					if (myFontFamily.IsStyleAvailable(FontStyle.Regular))
					{
						SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Regular);
					}
					else if (myFontFamily.IsStyleAvailable(FontStyle.Bold))
					{
						SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Bold);
					}

					toolStripLabelActivePluginsCounter.Caption = limitedPluginsCount.ToString() + " (" + ViewModel.PluginManagerVM.ActivePlugins.Count(x => x != null).ToString() + ")";
				}

			}
			else
			{
				SetBarItemVisible(toolStripLabelPluginsCounter, false);
			}

			UpdateModsFeedback();
			UserStatusFeedback();
		}

		/// <summary>
		/// Sets the UI elements providing feedback on the user online status.
		/// </summary>
		protected void UserStatusFeedback()
		{
			SetBarItemVisible(toolStripLabelLoginMessage, true);

			if (ViewModel.OfflineMode)
			{
				if (toolStripProgressBarDownloadSpeed != null)
				{
					toolStripProgressBarDownloadSpeed.Visible = false;
				}

				toolStripLabelLoginMessage.Caption = _statusNotLoggedIn;
				SetBarItemFontStyle(toolStripLabelLoginMessage, FontStyle.Bold);
				SetBarItemVisible(toolStripButtonGoPremium, false);
				toolStripButtonOnlineStatus.ImageOptions.Image = ScaleBarImage(Properties.Resources.loggedout_flat, StatusBarImageSize);
				SetBarItemVisible(toolStripLabelDownloads, false);
			}
			else
			{
				toolStripButtonOnlineStatus.ImageOptions.Image = ScaleBarImage(Properties.Resources.loggedin_flat, StatusBarImageSize);

				// We no longer give a damn about a user's Nexus status
				//if (ViewModel.UserStatus.IsPremium)
				//{
				SetBarItemVisible(toolStripButtonGoPremium, false);
				OptionalPremiumMessage = string.Empty;
				toolStripButtonGoPremium.Enabled = false;

				if (toolStripProgressBarDownloadSpeed != null)
				{
					toolStripProgressBarDownloadSpeed.Maximum = 100;
					toolStripProgressBarDownloadSpeed.Value = 0;
					toolStripProgressBarDownloadSpeed.ColorFillMode = DownloadProgressBarItem.FillType.Ascending;
					toolStripProgressBarDownloadSpeed.ShowOptionalProgress = true;
				}
				toolStripLabelDownloads.Tag = _statusDownloadProgressLabel;
				//}
				//else
				//{
				//                toolStripButtonGoPremium.Visible = true;
				//                toolStripButtonGoPremium.Enabled = true;
				//                OptionalPremiumMessage = " Not a Premium Member.";

				//                if (toolStripProgressBarDownloadSpeed != null)
				//                {
				//		// Disabled for the time being since there's currently no way to check whether an user is browsing the Nexus with an active adblocker
				//                    toolStripProgressBarDownloadSpeed.Maximum = (ViewModel.UserStatus.IsSupporter) ? 2048 : 2048;
				//                    toolStripProgressBarDownloadSpeed.Value = 0;
				//                    toolStripProgressBarDownloadSpeed.ColorFillMode = DownloadProgressBarItem.FillType.Descending;
				//                    toolStripProgressBarDownloadSpeed.ShowOptionalProgress = false;
				//                }

				//                toolStripLabelDownloads.Tag = "Download Speed:";
				//}

				if (toolStripProgressBarDownloadSpeed != null && _downloadMonitorControl.ViewModel.ActiveTasks.Count > 0)
				{
					toolStripProgressBarDownloadSpeed.Visible = true;
				}

				toolStripLabelDownloads.Caption = $"{toolStripLabelDownloads.Tag} ({_downloadMonitorControl.ViewModel.ActiveTasks.Count} {(_downloadMonitorControl.ViewModel.ActiveTasks.Count == 1 ? _statusFileSingular : _statusFilePlural)}) ";
			}
		}

		/// <summary>
		/// Resets the UI layout to the default.
		/// </summary>
		protected void ResetUI()
		{
			ResetMainDockingLayout();

			try
			{
				_modManagerControl.ResetColumns();
			}
			catch { }
		}

		/// <summary>
		/// Repairs the cached FOMOD info.xml (name/version/description) for mods that
		/// currently show up as uncategorized, by restoring it from each mod's legacy
		/// loose cache folder when one is still present on disk.
		/// </summary>
		protected async void RepairFomodInfoCache()
		{
			var targetMods = ViewModel.ModManagerVM.ManagedMods
				.Where(mod => (mod.CategoryId == 0) && (mod.CustomCategoryId == -1))
				.ToList();

			if (targetMods.Count == 0)
			{
				XtraMessageBox.Show(this, L("MainForm.RepairFomodCache.NothingToRepair", "No uncategorized mods were found - nothing to repair."),
					L("MainForm.RepairFomodCache.Title", "Repair FOMOD Info Cache"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			// Snapshot everything the background thread needs before leaving the UI
			// thread - ManagedMods is UI-bound and must not be touched off-thread.
			var cacheDirectory = ViewModel.GameMode.GameModeEnvironmentInfo.ModCacheDirectory;
			var archivePaths = targetMods.Select(mod => mod.ModArchivePath).ToList();

			SplashScreenManager.ShowDefaultWaitForm(L("MainForm.RepairFomodCache.Title", "Repair FOMOD Info Cache"),
				LanguageManager.Format("MainForm.RepairFomodCache.Checking", "Checking {0} uncategorized mod(s)...", targetMods.Count));

			FOModCacheRepairTool.RepairResult result;
			try
			{
				result = await Task.Run(() => FOModCacheRepairTool.RepairFromLegacyCache(cacheDirectory, archivePaths));
			}
			catch (Exception e)
			{
				TraceUtil.TraceException(e);
				XtraMessageBox.Show(this, LanguageManager.Format("MainForm.RepairFomodCache.Failed", "The repair could not be completed: {0}", e.Message),
					L("MainForm.RepairFomodCache.Title", "Repair FOMOD Info Cache"), MessageBoxButtons.OK, MessageBoxIcon.Error);
				return;
			}
			finally
			{
				SplashScreenManager.CloseDefaultWaitForm();
			}

			foreach (var error in result.Errors)
			{
				Trace.TraceWarning("RepairFomodInfoCache: " + error);
			}

			var message = LanguageManager.Format("MainForm.RepairFomodCache.Summary", "Checked {0} uncategorized mod(s).{1}Restored info for {2} mod(s) from the legacy cache. If the mod cache was restored the program will automatically restart.",
				targetMods.Count, Environment.NewLine, result.FixedCount);

			if (result.Errors.Count > 0)
			{
				message += LanguageManager.Format("MainForm.RepairFomodCache.IssuesLogged", "{0}{0}{1} issue(s) were logged to the trace log.", Environment.NewLine, result.Errors.Count);
			}

			XtraMessageBox.Show(this, message, L("MainForm.RepairFomodCache.Title", "Repair FOMOD Info Cache"), MessageBoxButtons.OK, MessageBoxIcon.Information);

			if (result.FixedCount > 0)
			{
				var reloadGameModeCommand = ViewModel.ChangeGameModeCommands
					.FirstOrDefault(cmd => ViewModel.GameMode.ModeId.Equals(cmd?.Id, StringComparison.OrdinalIgnoreCase));

				if (reloadGameModeCommand != null)
				{
					reloadGameModeCommand.Execute();
				}
				else
					XtraMessageBox.Show(this, L("MainForm.RepairFomodCache.RestartFailed", "Unable to restart. Please close and restart manually to complete the cache restore process."), L("MainForm.RepairFomodCache.Title", "Repair FOMOD Info Cache"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		/// <summary>
		/// Automatically sorts the plugin list.
		/// </summary>
		protected void SortPlugins()
		{
			if (ViewModel.SupportsPluginAutoSorting && ViewModel.PluginSorterInitialized)
			{
				ViewModel.SortPlugins();
			}
			else
			{
				XtraMessageBox.Show(L("MainForm.PluginSorting.Unavailable", "Nexus Mod Manager was unable to properly initialize the Automatic Sorting functionality." +
								Environment.NewLine + Environment.NewLine + "This game is not supported or something is wrong with your loadorder.txt or plugins.txt files," +
								Environment.NewLine + "or one or more plugins are corrupt/broken."),
					L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		/// <summary>
		/// Disable all active mods.
		/// </summary>
		protected void DisableAllMods()
		{
			_modManagerControl.DisableAllMods(false);
		}

		/// <summary>
		/// Uninstall all active mods.
		/// </summary>
		protected void UninstallAllMods()
		{
			UninstallAllMods(false, false);
		}

		/// <summary>
		/// Purge Loose Files.
		/// </summary>
		protected void PurgeLooseFiles()
		{
			if (ViewModel.UsesPlugins)
			{
				var drPurgeLooseFiles = ExtendedMessageBox.Show(this, L("MainForm.PurgeUnmanagedFiles.Confirm", "USE THIS FUNCTION AT YOUR OWN RISK: Would you like to clean your game folder from unmanaged files (not installed by NMM and not official game files)? Legit files may be lost if the mod manager doesn't recognize them as official game files."), L("MainForm.Tools.PurgeUnmanagedFiles.Name", "Purge Unmanaged Files"), MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation);

				if (drPurgeLooseFiles == DialogResult.Yes)
				{
					ViewModel.PurgeLooseFiles();
				}
			}
		}

		/// <summary>
		/// Adds the backup profile to the profile list.
		/// </summary>
		protected void RestoreBackupProfile()
		{
			if (ViewModel.ProfileManager.RestoreBackupProfile(ViewModel.GameMode.ModeId, out var error) == false)
			{
				XtraMessageBox.Show(LanguageManager.Format("Profiles.BackupRestore.Failed", "Nexus Mod Manager was unable to restore your backup profile." + Environment.NewLine + Environment.NewLine + "{0}", error),
					L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
			else
			{
				XtraMessageBox.Show(LanguageManager.Format("Profiles.BackupRestore.Success", "{0} has been successfully added to your profile list.", error),
					L("Profiles.BackupRestore.RestoredTitle", "Restored"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		protected void CreateBackup()
		{
			ViewModel.CreateBackup(this);
		}

		protected void RestoreBackup()
		{
			ViewModel.RestoreBackup(_modManagerControl);
		}

		/// <summary>
		/// Uninstall all active mods.
		/// </summary>
		protected void UninstallAllMods(bool forceUninstall, bool silent)
		{
			_modManagerControl.DeactivateAllMods(forceUninstall, silent);
		}

		/// <summary>
		/// This will show the Virtual folders settings.
		/// </summary>
		protected void ChangeVirtualFolders()
		{
			var vmlSetup = new VirtualDirectoriesSetupVM(ViewModel.EnvironmentInfo, ViewModel.GameMode, ViewModel.ModManager.VirtualModActivator);
			var frmSetup = new VirtualDirectoriesSetupForm(vmlSetup);

			if (frmSetup.ShowDialog(this) == DialogResult.OK)
			{
				RefreshInstallMethodSelector();
				if (!vmlSetup.StoragePathsChanged)
					return;

				if (ViewModel.ProfileManager.CurrentProfile == null)
				{
					byte[] bteLoadOrder = null;

					if (ViewModel.GameMode.UsesPlugins)
					{
						bteLoadOrder = ViewModel.PluginManagerVM.ExportLoadOrder();
					}

					var bteModList = ViewModel.ModManager.InstallationLog.GetXmlModList();
					var bteIniList = ViewModel.ModManager.InstallationLog.GetXmlIniList();
					var intModCount = ViewModel.ModManager.ActiveMods.Count;
					AddNewProfile(bteModList, bteIniList, bteLoadOrder, intModCount, true);

					UninstallAllMods(true, true);

					ViewModel.ModManager.VirtualModActivator.Reset();

					AddNewProfile(bteModList, bteIniList, bteLoadOrder, intModCount, false);
					ViewModel.SwitchProfile(this, ViewModel.ProfileManager.CurrentProfile, true, false);
				}
				else
				{
					var impCurrentProfile = ViewModel.ProfileManager.CurrentProfile;
					ViewModel.ProfileManager.SetCurrentProfile(null);

					UninstallAllMods(true, true);

					ViewModel.ModManager.VirtualModActivator.Reset();

					ViewModel.SwitchProfile(this, impCurrentProfile, true, false);
				}
			}
		}

		private void LoginTask_PropertyChanged(object sender, EventArgs e)
		{
			var authenticationFormTask = (AuthenticationFormTask)sender;

			if (authenticationFormTask.OverallMessage != null && authenticationFormTask.OverallMessage.Contains("Logged in"))
			{
				toolStripLabelLoginMessage.Caption = $"{authenticationFormTask.OverallMessage}{OptionalPremiumMessage}";
				toolStripButtonOnlineStatus.Hint = _statusLogoutHint;
			}
			else
			{
				toolStripLabelLoginMessage.Caption = authenticationFormTask.OverallMessage;
				toolStripButtonOnlineStatus.Hint = _statusLoginHint;
			}
		}

		/// <summary>
		/// Opens the selected game folder.
		/// </summary>
		protected void OpenGameFolder()
		{
			if (FileUtil.IsValidPath(ViewModel.GamePath))
			{
				Process.Start(ViewModel.GamePath);
			}
		}

		/// <summary>
		/// Checks if there are any active downloads before closing the mod manager.
		/// </summary>
		/// <remarks>
		/// If there's an active download, the program will ask the user if he really wants to close it.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="FormClosingEventArgs"/> describing the event arguments.</param>
		private void CheckDownloadsOnClosing(object sender, FormClosingEventArgs e)
		{
			if (ViewModel.DownloadMonitorVM.ActiveTasks.Count > 0)
			{
				var drFormClose = XtraMessageBox.Show(LanguageManager.Format("MainForm.Close.DownloadInProgress", "There is an ongoing download, are you sure you want to close {0}?", Application.ProductName), L("MainForm.Close.Title", "Closing"), MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation);

				if (drFormClose != DialogResult.Yes)
				{
					e.Cancel = true;
				}
			}

			if (ViewModel.IsInstalling)
			{
				var drFormClose = XtraMessageBox.Show(LanguageManager.Format("MainForm.Close.ModOperationInProgress", "There is an ongoing mod install/uninstall, are you sure you want to close {0}?", Application.ProductName), L("MainForm.Close.Title", "Closing"), MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation);

				if (drFormClose != DialogResult.Yes)
				{
					e.Cancel = true;
				}
			}
		}

		/// <summary>
		/// The Main Form resizeEnd event.
		/// </summary>
		private void MainForm_ResizeEnd(object sender, EventArgs e)
		{
		}

		/// <summary>
		/// The Main Form resizeBegin event.
		/// </summary>
		private void MainForm_ResizeBegin(object sender, EventArgs e)
		{
		}

		/// <summary>
		/// The Main Form resize event.
		/// </summary>
		private void MainForm_Resize(object sender, EventArgs e)
		{
			if (WindowState != LastWindowState)
			{
				LastWindowState = WindowState;
			}
		}

		private async void MainForm_Shown(object sender, EventArgs e)
		{
			// Catalog loading/quick detection begin after first paint, without a disk crawl.
			_ = RefreshGameDiscoveryAsync();
			if (ViewModel == null)
				return;
			ShowEmbeddedDockContents();
			ApplyDefaultMonitorPanelSizes();
			RestoreMonitorColumnWidths();

			_mainDocumentPersistenceEnabled = true;

			ModMigrationCheck();
			ShowGameSpecificDisclaimer();
			ConfigFilesCheck();

			if (IsMainDocumentActive(_fileManagerControl))
				await _fileManagerControl.EnsureInitialLoadAsync().ConfigureAwait(true);
			if (ViewModel.Witcher3ModSettingsLifecycle != null && IsMainDocumentActive(_witcher3LoadOrderControl))
				await _witcher3LoadOrderControl.RefreshOnActivateAsync().ConfigureAwait(true);
			if (ViewModel.GameMode is IManagedContentComponentProvider && IsMainDocumentActive(_managedContentComponentsControl))
				await _managedContentComponentsControl.RefreshOnActivateAsync().ConfigureAwait(true);
			if (ViewModel.NativeLoadOrder != null && IsMainDocumentActive(_loadOrderControl))
				await _loadOrderControl.RefreshOnActivateAsync().ConfigureAwait(true);
		}

		/// <summary>
		/// Updates the Mods Counter
		/// </summary>
		private void MmgModManagerControlUpdateModsCount(object sender, EventArgs e)
		{
			UpdateModsFeedback();
		}

		/// <summary>
		/// Updates the Mods Counter
		/// </summary>
		private void UpdateModsFeedback()
		{
			ScheduleGameStatistics();
			tlbModsCounter.Caption = _statusTotalModsPrefix + ViewModel.ModManagerVM.ManagedMods.Count + _statusInstalledModsPrefix + ViewModel.ModManager.ActiveMods.Count + _statusActiveModsPrefix + ViewModel.ModManager.VirtualModActivator.ActiveModList.Count();
		}

		/// <summary>
		/// Updates the Plugins Counter
		/// </summary>
		private void PmcPluginManagerControlUpdatePluginsCount(object sender, EventArgs e)
		{
			ScheduleGameStatistics();
			toolStripLabelPluginsCounter.Caption = _statusTotalPluginsPrefix + ViewModel.PluginManagerVM.ManagedPlugins.Count + _statusActivePluginsPrefix;
			var myFontFamily = new FontFamily(GetBarItemFont(toolStripLabelActivePluginsCounter).Name);

			int limitedPluginsCount = ViewModel.PluginManagerVM.ActivePlugins.Count(x => x != null && !x.IgnoreIndexing);

			if (ViewModel.PluginManagerVM.MaxAllowedActivePluginsCount > 0 && limitedPluginsCount > ViewModel.PluginManagerVM.MaxAllowedActivePluginsCount)
			{
				var icoIcon = new Icon(SystemIcons.Warning, 16, 16);
				toolStripLabelActivePluginsCounter.ImageOptions.Image = icoIcon.ToBitmap();
				SetBarItemForeColor(toolStripLabelActivePluginsCounter, Color.Red);

				if (myFontFamily.IsStyleAvailable(FontStyle.Bold))
				{
					SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Bold);
				}
				else if (myFontFamily.IsStyleAvailable(FontStyle.Regular))
				{
					SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Regular);
				}

				toolStripLabelActivePluginsCounter.Caption = limitedPluginsCount.ToString() + " (" + ViewModel.PluginManagerVM.ActivePlugins.Count(x => x != null).ToString() + ")";
				toolStripLabelActivePluginsCounter.Hint = String.Format(_statusTooManyPluginsHintFormat, ViewModel.CurrentGameModeName);
			}
			else
			{
				toolStripLabelActivePluginsCounter.ImageOptions.Image = null;

				if (myFontFamily.IsStyleAvailable(FontStyle.Regular))
				{
					SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Regular);
				}
				else if (myFontFamily.IsStyleAvailable(FontStyle.Bold))
				{
					SetBarItemFontStyle(toolStripLabelActivePluginsCounter, FontStyle.Bold);
				}

				SetBarItemForeColor(toolStripLabelActivePluginsCounter, Color.Empty);
				toolStripLabelActivePluginsCounter.Caption = limitedPluginsCount.ToString() + " (" + ViewModel.PluginManagerVM.ActivePlugins.Count(x => x != null).ToString() + ")";
			}
		}

		/// <summary>
		/// Schedules the current plugin load order to be saved to the active profile after a plugin ordering change.
		/// </summary>
		/// <param name="sender">The event sender.</param>
		/// <param name="e">The event arguments.</param>
		private void pmcPluginManager_PluginMoved(object sender, EventArgs e)
		{
			if (ViewModel == null ||
				ViewModel.IsSwitching ||
				!ViewModel.GameMode.UsesPlugins ||
				ViewModel.ProfileManager.CurrentProfile == null)
			{
				return;
			}

			ScheduleActivePluginsProfileSave();
			ScheduleGameStatistics();
		}

		/// <summary>
		/// Set the focus to the Search Textbox.
		/// </summary>
		private void MmgModManagerControlSetTextBoxFocus(object sender, EventArgs e)
		{
			FocusMainFindEditor();
		}

		/// <summary>
		/// The Main Form resetSearchBox event.
		/// </summary>
		private void MmgModManagerControlResetSearchBox(object sender, EventArgs e)
		{
			toolStripTextBoxFind.EditValue = String.Empty;
		}

		/// <summary>
		/// Handles the <see cref="ModManagerControl.UninstallModFromProfiles"/> of the opening
		/// of the ReaMe file.
		/// </summary>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="ModEventArgs"/> describing the event arguments.</param>
		private void ModManagerControlUninstallModFromProfiles(object sender, ModEventArgs e)
		{
			var mods = new List<IMod> { e.Mod };

			if (ViewModel.ProfileManager != null && ViewModel.ProfileManager.Initialized)
			{
				ViewModel.ProfileManager.PurgeModsFromProfiles(mods);
			}
		}

		/// <summary>
		/// Refreshes plugins and cleans profile records after bulk mod removal.
		/// </summary>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="EventArgs"/> describing the event arguments.</param>
		private void MmgModManagerControlUninstalledAllMods(object sender, EventArgs e)
		{
			if (ViewModel.UsesPlugins)
				_pluginManagerControl.RefreshAfterNativeChanges();

			if (ViewModel.ModManager.ActiveMods.Count == 0 && ViewModel.ProfileManager?.CurrentProfile != null)
			{
				ViewModel.ProfileManager.PurgeProfileXMLInstalledFile();
			}
		}

		/// <summary>
		/// Set the focus to the Search Textbox.
		/// </summary>
		private void DmcDownloadMonitorControlSetTextBoxFocus(object sender, EventArgs e)
		{
			if (IsMainDocumentActive((Control)_modManagerControl))
			{
				FocusMainFindEditor();
			}
		}

		/// <summary>
		/// Updates the Bottom Bar Queue Feedback
		/// </summary>
		private void MacModActivationMonitorControlUpdateBottomBarFeedback(object sender, EventArgs e)
		{
			UpgradeBottomBarFeedbackCounter();
			IBackgroundTaskSet completedTask = (sender as ModActivationMonitorRow)?.Task ?? (sender as ModActivationMonitorListViewItem)?.Task;
			if (ViewModel.UsesPlugins && completedTask != null && completedTask.IsCompleted)
				_pluginManagerControl.RefreshAfterNativeChanges();
			if (IsDarkSoulsRemastered && completedTask is ModInstallerBase dsrTask && completedTask.IsCompleted &&
				dsrTask.OperationResult?.ReportedStatus == Nexus.Client.ModManagement.Operations.ModOperationReportedStatus.Succeeded)
				MarkDarkSoulsTexturesPending();

			if (sender != null)
			{
				if (ViewModel.IsInstalling)
				{
					IBackgroundTaskSet task = null;
					if (sender is ModActivationMonitorRow row)
						task = row.Task;
					else if (sender is ModActivationMonitorListViewItem listViewItem)
						task = listViewItem.Task;

					if (task != null)
					{
						SetBarItemVisible(toolStripButtonLoader, true);
						SetBarItemVisible(toolStripLabelBottomBarFeedbackCounter, true);

						if (!task.IsQueued)
						{
							if (task.GetType() == typeof(ModInstaller))
							{
								toolStripLabelBottomBarFeedback.Caption = _statusActivationInstalling;
							}
							else if (task.GetType() == typeof(ModUninstaller))
							{
								toolStripLabelBottomBarFeedback.Caption = _statusActivationUninstalling;
							}
							else if (task.GetType() == typeof(ModUpgrader))
							{
								toolStripLabelBottomBarFeedback.Caption = _statusActivationUpgrading;
							}
						}

						SetBarItemVisible(toolStripLabelBottomBarFeedback, !String.IsNullOrEmpty(toolStripLabelBottomBarFeedback.Caption));
					}
					else
					{
						toolStripLabelBottomBarFeedback.Caption = String.Empty;
						SetBarItemVisible(toolStripLabelBottomBarFeedback, false);
						SetBarItemVisible(toolStripButtonLoader, false);
					}
				}
				else
				{
					SetBarItemVisible(toolStripButtonLoader, false);
					SetBarItemVisible(toolStripLabelBottomBarFeedbackCounter, false);
					SetBarItemVisible(toolStripLabelBottomBarFeedback, false);
					toolStripLabelBottomBarFeedback.Caption = String.Empty;
				}
			}
		}

		/// <summary>
		/// Updates the Bottom Bar Queue Counter
		/// </summary>
		private void UpgradeBottomBarFeedbackCounter()
		{
			var intCompletedTasks = _modActivationMonitorControl.ViewModel.Tasks.Count(x => x.IsCompleted);

			if (_modActivationMonitorControl.ViewModel.Tasks.Count == 0)
			{
				toolStripLabelBottomBarFeedbackCounter.Caption = "";
				toolStripLabelBottomBarFeedback.Caption = "";
				SetBarItemVisible(toolStripLabelBottomBarFeedback, false);
				SetBarItemVisible(toolStripLabelBottomBarFeedbackCounter, false);
				SetBarItemVisible(toolStripButtonLoader, false);
			}
			else
			{
				toolStripLabelBottomBarFeedbackCounter.Caption = $"({intCompletedTasks}/{_modActivationMonitorControl.ViewModel.Tasks.Count})";
				SetBarItemVisible(toolStripLabelBottomBarFeedbackCounter, true);
			}
		}

		/// <summary>
		/// Opens NMM's mods folder for the current game.
		/// </summary>
		protected void OpenModsFolder()
		{
			if (FileUtil.IsValidPath(ViewModel.ModsPath))
			{
				Process.Start(ViewModel.ModsPath);
			}
		}

		/// <summary>
		/// Opens NMM's cache folder for the current game.
		/// </summary>
		protected void OpenCacheFolder()
		{
			if (FileUtil.IsValidPath(ViewModel.CachePath))
			{
				Process.Start(ViewModel.CachePath);
			}
		}

		/// <summary>
		/// The Find KeyUp event.
		/// </summary>
		private void tstFind_KeyUp(object sender, KeyEventArgs e)
		{
			_modManagerControl.FindItemWithText(MainFindText);
		}

		/// <summary>
		/// Opens NMM's install info folder for the current game.
		/// </summary>
		protected void OpenInstallFolder()
		{
			if (FileUtil.IsValidPath(ViewModel.InstallInfoPath))
			{
				Process.Start(ViewModel.InstallInfoPath);
			}
		}

		/// <summary>
		/// Opens NMM's config folder.
		/// </summary>
		protected void OpenConfigFolder()
		{
			if (FileUtil.IsValidPath(ViewModel.ConfigPath))
			{
				Process.Start(ViewModel.ConfigPath);
			}
		}

		#region Binding Helpers

		/// <summary>
		/// Binds the commands to the UI.
		/// </summary>
		protected void BindCommands()
		{
			ViewModel.Updating -= ViewModel_Updating;
			ViewModel.Updating += ViewModel_Updating;
			BindExistingBarItem(tsbUpdate, ViewModel.UpdateCommand);

			ViewModel.ToggleLoginCommand.BeforeExecute -= LogoutCommand_BeforeExecute;
			ViewModel.ToggleLoginCommand.BeforeExecute += LogoutCommand_BeforeExecute;
			BindExistingBarItem(toolStripButtonOnlineStatus, ViewModel.ToggleLoginCommand);

			BindLaunchCommands();
			BindProfileCommands();
			BindSupportedToolsCommands();
			BindToolCommands();
			BindFolderCommands();
			BindChangeModeCommands();
			if (IsDarkSoulsRemastered)
			{
				ViewModel.ModManagerVM.ActivatingMod -= DarkSoulsVirtualActivationStarted;
				ViewModel.ModManagerVM.ActivatingMod += DarkSoulsVirtualActivationStarted;
				RefreshDarkSoulsTextureStatus();
			}
		}

		#region Logout

		/// <summary>
		/// Handles the <see cref="Command.BeforeExecute"/> event of the logout command.
		/// </summary>
		/// <remarks>
		/// This confirms whether the user wants to logout.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="CancelEventArgs"/> describing the event arguments.</param>
		private void LogoutCommand_BeforeExecute(object sender, CancelEventArgs e)
		{
			if (!ViewModel.OfflineMode)
			{
				if (ExtendedMessageBox.Show(this, L("MainForm.Logout.Confirm", "Do you want to logout? This will require you to authorize NMM again the next time you try to log in."), L("MainForm.Status.Logout", "Logout"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
				{
					e.Cancel = true;
				}
			}
		}

		#endregion

		#region Change Game Mode

		/// <summary>
		/// Handles the <see cref="Command.Executed"/> event of the change game mode command.
		/// </summary>
		/// <remarks>
		/// This closes the application.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="EventArgs"/> describing the event arguments.</param>
		private void ChangeGameModeCommand_Executed(object sender, EventArgs e)
		{
			if (_persistentSessionShell)
			{
				// Reload/profile-restore requests must not close the process-scoped window.
				// Legacy rescan/default flags are deliberately NOT interpreted as a disk scan.
				if (!String.IsNullOrWhiteSpace(ViewModel?.RequestedGameMode))
					ManageGameRequested?.Invoke(this, new Games.UI.GameDiscoveryGameRequestedEventArgs(ViewModel.RequestedGameMode,
						reload: String.Equals(ViewModel.GameMode.ModeId, ViewModel.RequestedGameMode, StringComparison.OrdinalIgnoreCase)));
				else
					_mainTabbedView?.ActivateDocument(_gameDiscoveryDocument);
				return;
			}
			Close();
		}

		#endregion

		#region Tasks

		/// <summary>
		/// Handles the <see cref="INotifyCollectionChanged.CollectionChanged"/> event of the view model's
		/// active mod list.
		/// </summary>
		/// <remarks>
		/// This updates the list of mods to refelct changes to which mods are active.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="NotifyCollectionChangedEventArgs"/> describing the event arguments.</param>
		private void ActivePlugins_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, NotifyCollectionChangedEventArgs>)ActivePlugins_CollectionChanged, sender, e);
				return;
			}

			ScheduleActivePluginsProfileSave();
			ScheduleGameStatistics();
		}

		private void ScheduleActivePluginsProfileSave()
		{
			DeferActivePluginsProfileSave();
		}

		private void DeferActivePluginsProfileSave()
		{
			_activePluginsProfileSavePending = true;
			_activePluginsProfileSaveTimer.Stop();
			_activePluginsProfileSaveTimer.Start();
		}

		private void VirtualModActivator_VirtualStoreMutationEnded(object sender, EventArgs e)
		{
			if (InvokeRequired)
			{
				BeginInvoke((MethodInvoker)(() => VirtualModActivator_VirtualStoreMutationEnded(sender, e)));
				return;
			}

			if (_activePluginsProfileSavePending)
				DeferActivePluginsProfileSave();
		}

		private void ActivePluginsProfileSaveTimer_Tick(object sender, EventArgs e)
		{
			_activePluginsProfileSaveTimer.Stop();
			SaveActivePluginsToCurrentProfile();
		}

		private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
		{
			if (!e.Cancel && !ConfirmLoadOrderLeave()) { e.Cancel = true; return; }
			if (IsFirstSessionLoading)
			{
				e.Cancel = true; // Native initializer has no safe immediate-abort contract.
				SetGameLoadMessage(L("GameDiscovery.LoadCloseBlocked", "Finish game initialization before closing NMM."));
				return;
			}
			if (!e.Cancel)
			{
				_gameDiscoveryCancellation?.Cancel();
				_gameDiscoveryScanCancellation?.Cancel();
			}
			if (ViewModel == null)
			{
				// Placeholders must never overwrite an existing game's layout/profile state.
				_shellEnvironmentInfo.Settings.Save();
				return;
			}
			if (!e.Cancel)
			{
				SaveMainDocumentOrder();
				_mainDocumentPersistenceEnabled = false;
			}
			(_modManagerControl as ModManagerDXControl)?.SavePersistedLayout();
			ViewModel.EnvironmentInfo.Settings.Save();
			_activePluginsProfileSaveTimer.Stop();
			SaveActivePluginsToCurrentProfile();
		}

		private void SaveActivePluginsToCurrentProfile()
		{
			if (!_activePluginsProfileSavePending)
				return;

			if (ShouldDeferActivePluginsProfileSave())
			{
				DeferActivePluginsProfileSave();
				return;
			}

			_activePluginsProfileSavePending = false;

			if (ViewModel.ProfileManager.CurrentProfile != null)
			{
				string[] strOptionalFiles = null;

				if (ViewModel.GameMode.UsesPlugins)
				{
					if (ViewModel.GameMode.RequiresOptionalFilesCheckOnProfileSwitch)
					{
						if (ViewModel.PluginManager?.ActivePlugins != null && ViewModel.PluginManager.ActivePlugins.Count > 0)
						{
							strOptionalFiles = ViewModel.GameMode.GetOptionalFilesList(ViewModel.PluginManager.ActivePlugins.Where(p => p != null).Select(x => x.Filename).ToArray());
						}
					}

					try
					{
						var bteLoadOrder = ViewModel.PluginManagerVM.ExportLoadOrder();
						ViewModel.ProfileManager.UpdateProfile(ViewModel.ProfileManager.CurrentProfile, null, bteLoadOrder, strOptionalFiles, out var strError);

						if (!string.IsNullOrEmpty(strError))
						{
							strError = LanguageManager.Format("Profiles.SaveFailed.Message", "{0}" + Environment.NewLine + Environment.NewLine + "Unable to automatically save the profile file, please close the program blocking the reported file and manually click on Save Profile from the profiles context menu", strError);
							XtraMessageBox.Show(strError, L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
						}
					}
					catch (SQLiteException ex)
					{
						if (!IsTransientSQLiteBusy(ex))
							throw;

						Trace.TraceWarning("Deferred automatic profile save because the virtual mod SQLite store is busy: {0}", ex.Message);
						DeferActivePluginsProfileSave();
					}
					catch (IOException ex)
					{
						string strError = LanguageManager.Format("Profiles.SaveFailed.Message", "{0}" + Environment.NewLine + Environment.NewLine + "Unable to automatically save the profile file, please close the program blocking the reported file and manually click on Save Profile from the profiles context menu", ex.Message);
						XtraMessageBox.Show(strError, L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
					}
				}
			}
		}

		private bool ShouldDeferActivePluginsProfileSave()
		{
			if (ViewModel == null)
				return false;

			if (ViewModel.IsInstalling || ViewModel.IsSwitching)
				return true;

			return ViewModel.VirtualModActivator != null && ViewModel.VirtualModActivator.IsVirtualStoreMutationInProgress;
		}

		private static bool IsTransientSQLiteBusy(SQLiteException ex)
		{
			return ex.ResultCode == SQLiteErrorCode.Busy || ex.ResultCode == SQLiteErrorCode.Locked;
		}

		/// <summary>
		/// Handles the <see cref="ModRepository.UserStatusUpdate"/> event of the tasks list.
		/// </summary>
		/// <remarks>
		/// Updates the UI elements.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void ModRepository_UserStatusUpdate(object sender, EventArgs e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs>)ModRepository_UserStatusUpdate, sender, e);
				return;
			}

			UserStatusFeedback();
		}

		/// <summary>
		/// Handles the <see cref="INotifyCollectionChanged.CollectionChanged"/> event of the tasks list.
		/// </summary>
		/// <remarks>
		/// Displays the activity monitor.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="NotifyCollectionChangedEventArgs"/> describing the event arguments.</param>
		private void Tasks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, NotifyCollectionChangedEventArgs>)Tasks_CollectionChanged, sender, e);
				return;
			}

			ShowDownloadMonitorPanel();

			if (!ViewModel.OfflineMode)
			{
				toolStripLabelDownloads.Caption = String.Format("{0} ({1} {2}) ", toolStripLabelDownloads.Tag, _downloadMonitorControl.ViewModel.ActiveTasks.Count, _downloadMonitorControl.ViewModel.ActiveTasks.Count == 1 ? _statusFileSingular : _statusFilePlural);
				if (_downloadMonitorControl.ViewModel.ActiveTasks.Count <= 0)
				{
					UpdateProgressBarSpeed("TotalSpeed", true);
				}
			}
		}

		/// <summary>
		/// Handles the <see cref="INotifyCollectionChanged.CollectionChanged"/> event of the active tasks list.
		/// </summary>
		/// <remarks>
		/// Displays the activity monitor.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="NotifyCollectionChangedEventArgs"/> describing the event arguments.</param>
		private void ActiveTasks_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, NotifyCollectionChangedEventArgs>)ActiveTasks_CollectionChanged, sender, e);
				return;
			}

			ShowDownloadMonitorPanel();

			if (!ViewModel.OfflineMode)
			{
				if (e.OldItems != null && e.OldItems.Count > 0)
				{
					foreach (AddModTask Task in e.OldItems)
						if (!String.IsNullOrEmpty(Task.ErrorCode) && Task.ErrorCode == "666" && !(Task.Status == BackgroundTasks.TaskStatus.Cancelling || Task.Status == BackgroundTasks.TaskStatus.Cancelled || Task.Status == BackgroundTasks.TaskStatus.Complete))
						{
							XtraMessageBox.Show(LanguageManager.Format("MainForm.WebServices.Disabled", "The NMM web services have currently been disabled by staff of the sites."
								+ " This is NOT an error with NMM and you DO NOT need to report this error to us."
								+ " This is normally a temporary problem so please try again a bit later on in the day." + Environment.NewLine
								+ "If the staff have provided a reason for this down time we'll display it below: {0}", Environment.NewLine + Environment.NewLine + Task.ErrorInfo), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
						}
				}
				toolStripLabelDownloads.Caption = String.Format("{0} ({1} {2}) ", toolStripLabelDownloads.Tag, _downloadMonitorControl.ViewModel.ActiveTasks.Count, _downloadMonitorControl.ViewModel.ActiveTasks.Count == 1 ? _statusFileSingular : _statusFilePlural);
				if (_downloadMonitorControl.ViewModel.ActiveTasks.Count <= 0)
					UpdateProgressBarSpeed("TotalSpeed", true);
			}
		}

		/// <summary>
		/// Handles the <see cref="System.ComponentModel.ProgressChangedEventHandler"/> event of the active tasks list.
		/// </summary>
		/// <remarks>
		/// Checks the current downloading speed.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="System.ComponentModel.PropertyChangedEventArgs"/> describing the event arguments.</param>
		private void ActiveTasks_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, System.ComponentModel.PropertyChangedEventArgs>)ActiveTasks_PropertyChanged, sender, e);
				return;
			}

			UpdateProgressBarSpeed(e.PropertyName, false);
		}

		/// <summary>
		/// Checks if the downloading speed progress bar needs to be updated.
		/// </summary>
		/// <param name="PropertyName">The property name.</param>
		/// <param name="OverrideSpeed">If true the speed value is overridden with a 0.</param>
		private void UpdateProgressBarSpeed(string PropertyName, bool OverrideSpeed)
		{
			if (toolStripProgressBarDownloadSpeed?.IsValid == true && (PropertyName == "TotalSpeed" || PropertyName == "TotalProgress"))
			{
				if (OverrideSpeed)
				{
					toolStripProgressBarDownloadSpeed.Value = 0;

					if (toolStripProgressBarDownloadSpeed.ColorFillMode == DownloadProgressBarItem.FillType.Fixed)
					{
						toolStripProgressBarDownloadSpeed.Maximum = 1;
					}

					toolStripProgressBarDownloadSpeed.Visible = false;
				}
				else switch (toolStripProgressBarDownloadSpeed.ColorFillMode)
					{
						case DownloadProgressBarItem.FillType.Fixed:
							toolStripProgressBarDownloadSpeed.Visible = true;
							toolStripProgressBarDownloadSpeed.Maximum = _downloadMonitorControl.ViewModel.TotalSpeed > 0 ? _downloadMonitorControl.ViewModel.TotalSpeed : 1;
							toolStripProgressBarDownloadSpeed.Value = toolStripProgressBarDownloadSpeed.Maximum;
							break;
						case DownloadProgressBarItem.FillType.Ascending:
							{
								toolStripProgressBarDownloadSpeed.Visible = true;

								if (_downloadMonitorControl.ViewModel.TotalMaxProgress > 0)
								{
									toolStripProgressBarDownloadSpeed.Value = Convert.ToInt32(Convert.ToSingle(_downloadMonitorControl.ViewModel.TotalProgress) / Convert.ToSingle(_downloadMonitorControl.ViewModel.TotalMaxProgress) * 100);
									toolStripProgressBarDownloadSpeed.OptionalValue = _downloadMonitorControl.ViewModel.TotalSpeed;
								}

								break;
							}
						case DownloadProgressBarItem.FillType.Descending:
							{
								toolStripProgressBarDownloadSpeed.Visible = true;
								// Disabled for the time being since there's currently no way to check whether an user is browsing the Nexus with an active adblocker
								toolStripProgressBarDownloadSpeed.Value = _downloadMonitorControl.ViewModel.TotalSpeed <= 1024 ? _downloadMonitorControl.ViewModel.TotalSpeed : (ViewModel.UserStatus.IsSupporter ? 2048 : 2048);
								break;
							}
					}
			}
		}

		#endregion

		#endregion

		#region Control Metrics Serialization

		/// <summary>
		/// Raises the <see cref="Form.Closed"/> event of the form.
		/// </summary>
		/// <remarks>
		/// This saves the form's metrics.
		/// </remarks>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		protected override void OnClosed(EventArgs e)
		{
			SaveGameStatistics();
			if (!DesignMode)
			{
				SaveMainDockingLayout();
				_shellEnvironmentInfo.Settings.Save();
			}

			base.OnClosed(e);
		}

		#endregion

		#region Maintenance Binding Helpers

		/// <summary>
		/// Handles the <see cref="MainFormVM.Updating"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_Updating(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_Updating, sender, e);
				return;
			}

			if (!IsDisposed && !Disposing && ReferenceEquals(sender, ViewModel) && e.Argument.IsActive)
				ProgressDialog.ShowDialog(this, e.Argument);
		}

		/// <summary>
		/// Handles the <see cref="ToolStripItem.Click"/> event of the setting button.
		/// </summary>
		/// <remarks>Displays the settings form.</remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void tsbSettings_Click(object sender, EventArgs e)
		{
			var frmSettings = new SettingsForm(ViewModel.SettingsFormVM);

			if (frmSettings.ShowDialog(this) == DialogResult.OK)
			{
				_modManagerControl.ForceListRefresh();

				if (ViewModel.SupportedToolsLauncher != null)
				{
					ViewModel.SupportedToolsLauncher.SetupCommands();
					BindSupportedToolsCommands();
				}
			}
		}

		/// <summary>
		/// This asks the user to confirm an updater action.
		/// </summary>
		/// <param name="p_strMessage">The message describing the action to confirm.</param>
		/// <param name="p_strTitle">The title of the action to confirm.</param>
		/// <returns><c>true</c> if the action has been confirmed;
		/// <c>false</c> otherwise.</returns>
		private bool ConfirmUpdaterAction(string p_strMessage, string p_strTitle)
		{
			if (InvokeRequired)
			{
				return (bool)Invoke((ConfirmActionMethod)ConfirmUpdaterAction, p_strMessage, p_strTitle);
			}

			return XtraMessageBox.Show(this, p_strMessage, p_strTitle, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;
		}

		#endregion

		#region Change Game Mode Binding Helpers

		/// <summary>
		/// Binds the change game mode commands to the UI.
		/// </summary>
		protected void BindChangeModeCommands()
		{
			ClearTransientPopupItems(popupChangeMode);
			foreach (Command previouslyBoundCommand in _changeModeCommandsWithExecutedHandler)
				previouslyBoundCommand.Executed -= ChangeGameModeCommand_Executed;
			_changeModeCommandsWithExecutedHandler.Clear();

			if (_persistentSessionShell)
			{
				BindSessionGameSwitchItems();
				return;
			}

			IEnumerable<Command> commands = ViewModel.ChangeGameModeCommands
				.OrderByDescending(command => ViewModel.GameMode.ModeId.Equals(command?.Id, StringComparison.OrdinalIgnoreCase));
			bool addedReloadCommand = false;

			foreach (Command changeCommand in commands)
			{
				bool isReloadCommand = ViewModel.GameMode.ModeId.Equals(changeCommand?.Id, StringComparison.OrdinalIgnoreCase);
				changeCommand.Executed += ChangeGameModeCommand_Executed;
				_changeModeCommandsWithExecutedHandler.Add(changeCommand);
				BarButtonItem item = changeCommand.Image != null
					? CreateCommandBarButton(changeCommand)
					: CreateCommandBarButton(changeCommand, NmmIconAction.ChangeGame);
				if (isReloadCommand)
				{
					item.Caption = LanguageManager.Format("MainForm.ChangeGameMode.Reload", "Reload {0}", changeCommand.Name);
					item.Hint = LanguageManager.Format("MainForm.ChangeGameMode.Reload", "Reload {0}", changeCommand.Name);
				}
				BarItemLink link = popupChangeMode.AddItem(item);

				if (!isReloadCommand && addedReloadCommand)
				{
					link.BeginGroup = true;
					addedReloadCommand = false;
				}
				else if (changeCommand.Name.Equals("Change Default Game...", StringComparison.OrdinalIgnoreCase))
				{
					link.BeginGroup = true;
				}

				if (isReloadCommand)
					addedReloadCommand = true;
			}
		}

		/// <summary>Lists the active game first for reload, then other managed games in catalog order.</summary>
		private void BindSessionGameSwitchItems()
		{
			if (GameDiscoveryCatalog == null) return;
			string activeModeId = ViewModel?.GameMode.ModeId;
			foreach (Games.GameDiscoveryEntry entry in GameDiscoveryCatalog.Managed
				.OrderByDescending(game => String.Equals(activeModeId, game.ModeId, StringComparison.OrdinalIgnoreCase)))
			{
				string modeId = entry.ModeId;
				bool isReload = String.Equals(activeModeId, modeId, StringComparison.OrdinalIgnoreCase);
				string caption = isReload
					? LanguageManager.Format("MainForm.ChangeGameMode.Reload", "Reload {0}", entry.Name)
					: entry.Name;
				BarButtonItem item = new BarButtonItem(barManagerMain, caption)
				{
					Enabled = !IsFirstSessionLoading && Games.GameSessionEntryGate.CanManage(entry),
					Hint = caption
				};
				Icon gameIcon = GameDiscoveryRegistry?.GetGameMode(modeId)?.GameModeDescriptor.ModeTheme.Icon;
				if (gameIcon != null)
				{
					Image menuImage;
					using (Icon sizedIcon = new Icon(gameIcon, StatusBarImageSize, StatusBarImageSize))
						menuImage = sizedIcon.ToBitmap();
					item.ImageOptions.Image = menuImage;
					item.Disposed += (sender, args) => menuImage.Dispose();
				}
				else
					NmmIconProvider.Bind(item, NmmIconAction.ChangeGame);
				item.ItemClick += (sender, args) =>
				{
					SelectGameInDiscovery(modeId);
					ManageGameRequested?.Invoke(this, new Games.UI.GameDiscoveryGameRequestedEventArgs(modeId, reload: isReload));
				};
				popupChangeMode.AddItem(item);
			}
		}

		/// <summary>
		/// Handles the <see cref="ToolStripItem.Click"/> event of the change game mode button.
		/// </summary>
		/// <remarks>
		/// This displays the list of game modes when the button is clicked.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void spbChangeMode_ButtonClick(object sender, EventArgs e)
		{
			popupChangeMode.ShowPopup(Control.MousePosition);
		}

		#endregion

		#region Tools Binding Helpers

		/// <summary>
		/// Binds the tool launch commands to the UI.
		/// </summary>
		protected void BindToolCommands()
		{
			ClearTransientPopupItems(popupTools);
			foreach (ITool previouslyBoundTool in _boundGameTools)
			{
				previouslyBoundTool.DisplayToolView -= Tool_DisplayToolView;
				previouslyBoundTool.CloseToolView -= Tool_CloseToolView;
			}
			_boundGameTools.Clear();

			Command resetUiCommand = new Command(L("MainForm.Tools.ResetUI.Name", "Reset UI"), L("MainForm.Tools.ResetUI.Description", "Resets the UI to the default layout."), ResetUI);
			popupTools.AddItem(CreateCommandBarButton(resetUiCommand, NmmIconAction.Reset));

			Command repairFomodInfoCacheCommand = new Command(L("MainForm.Tools.RepairFomodCache.Name", "Repair FOMOD Info Cache"), L("MainForm.Tools.RepairFomodCache.Description", "Restores mod info (name, version, description) for uncategorized mods from the legacy FOMOD cache, where available."), RepairFomodInfoCache);
			popupTools.AddItem(CreateCommandBarButton(repairFomodInfoCacheCommand, NmmIconAction.Repair));

			Command disableAllModsCommand = new Command(L("MainForm.Tools.DisableAllMods.Name", "Disable all active mods"), L("MainForm.Tools.DisableAllMods.Description", "Disables all active mods."), DisableAllMods);
			popupTools.AddItem(CreateCommandBarButton(disableAllModsCommand, NmmIconAction.Disable));

			Command uninstallAllModsCommand = new Command(L("MainForm.Tools.UninstallAllMods.Name", "Uninstall all active mods"), L("MainForm.Tools.UninstallAllMods.Description", "Uninstalls all active mods."), UninstallAllMods);
			popupTools.AddItem(CreateCommandBarButton(uninstallAllModsCommand, NmmIconAction.Uninstall));

			Command purgeLooseFilesCommand = new Command(L("MainForm.Tools.PurgeUnmanagedFiles.Name", "Purge Unmanaged Files"), L("MainForm.Tools.PurgeUnmanagedFiles.Description", "Purge Unmanaged Files."), PurgeLooseFiles);
			popupTools.AddItem(CreateCommandBarButton(purgeLooseFilesCommand, NmmIconAction.Purge));

			BarSubItem backupMenu = new BarSubItem(barManagerMain, L("MainForm.Tools.BackupRestore", "Backup and Restore"));
			NmmIconProvider.Bind(backupMenu, NmmIconAction.Backup);
			Command createBackupCommand = new Command(L("MainForm.Tools.CreateBackup.Name", "Create Mod Installation backup."), L("MainForm.Tools.CreateBackup.Description", "Create Mod Installation backup."), CreateBackup);
			Command restoreBackupCommand = new Command(L("MainForm.Tools.RestoreBackup.Name", "Restore Mod Installation backup"), L("MainForm.Tools.RestoreBackup.Description", "Restore Mod Installation backup."), RestoreBackup);
			Command restoreBackupProfileCommand = new Command(L("MainForm.Tools.RestoreBackupProfile.Name", "Restore the backup profile"), L("MainForm.Tools.RestoreBackupProfile.Description", "Adds the backup profile to the profile list."), RestoreBackupProfile);
			backupMenu.AddItem(CreateCommandBarButton(createBackupCommand, NmmIconAction.Backup));
			backupMenu.AddItem(CreateCommandBarButton(restoreBackupCommand, NmmIconAction.Restore));
			backupMenu.AddItem(CreateCommandBarButton(restoreBackupProfileCommand, NmmIconAction.Restore));
			popupTools.AddItem(backupMenu);

			Command configureVirtualFoldersCommand = new Command(L("MainForm.Tools.GameStorageManager.Name", "Game Storage Manager..."), L("MainForm.Tools.GameStorageManager.Description", "Configure storage folders and the preferred install method for this game."), ChangeVirtualFolders);
			popupTools.AddItem(CreateCommandBarButton(configureVirtualFoldersCommand, NmmIconAction.OpenFolder));

			if (ViewModel.UsesPlugins && ViewModel.SupportsPluginAutoSorting)
			{
				Command sortPluginsCommand = new Command(L("MainForm.Tools.AutoSortPlugins.Name", "Automatic Plugin Sorting"), L("MainForm.Tools.AutoSortPlugins.Description", "Automatically sorts the plugin list."), SortPlugins);
				popupTools.AddItem(CreateCommandBarButton(sortPluginsCommand, NmmIconAction.Sort));
			}

			foreach (ITool tool in ViewModel.GameToolLauncher.Tools)
			{
				BarButtonItem toolItem = CreateCommandBarButton(tool.LaunchCommand, NmmIconAction.Tools);
				toolItem.Tag = tool;
				tool.DisplayToolView += Tool_DisplayToolView;
				tool.CloseToolView += Tool_CloseToolView;
				_boundGameTools.Add(tool);
				popupTools.AddItem(toolItem);
			}
		}

		private void SupportedTools_ChangedToolPath(object sender, EventArgs e)
		{
			ViewModel.SupportedToolsLauncher.SetupCommands();
			BindSupportedToolsCommands();
		}

		/// <summary>
		/// Handles the <see cref="ITool.CloseToolView"/> event of a tool.
		/// </summary>
		/// <remarks>
		/// This closes the tool's view.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="DisplayToolViewEventArgs"/> describing the event arguments.</param>
		private void Tool_CloseToolView(object sender, DisplayToolViewEventArgs e)
		{
			((Form)e.ToolView).Close();
		}

		/// <summary>
		/// Handles the <see cref="ITool.DisplayToolView"/> event of a tool.
		/// </summary>
		/// <remarks>
		/// This shows the tool's view.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="DisplayToolViewEventArgs"/> describing the event arguments.</param>
		private void Tool_DisplayToolView(object sender, DisplayToolViewEventArgs e)
		{
			if (e.IsModal)
			{
				((Form)e.ToolView).ShowDialog(this);
			}
			else
			{
				((Form)e.ToolView).Show(this);
			}
		}

		/// <summary>
		/// Handles the <see cref="ToolStripItem.Click"/> event of the tools button.
		/// </summary>
		/// <remarks>
		/// This displays the list of tools when the button is clicked.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void spbTools_ButtonClick(object sender, EventArgs e)
		{
			popupTools.ShowPopup(Control.MousePosition);
		}

		#endregion

		#region Open Folders Helpers

		/// <summary>
		/// Binds the tool launch commands to the UI.
		/// </summary>
		protected void BindFolderCommands()
		{
			ClearTransientPopupItems(popupFolders);

			Command cmdGameFolder = new Command(L("MainForm.Folders.Game.Name", "Open Game Folder"), L("MainForm.Folders.Game.Description", "Open the game's root folder in the explorer window."), OpenGameFolder);
			Command cmdModsFolder = new Command(L("MainForm.Folders.Mods.Name", "Open NMM's Mods Folder"), L("MainForm.Folders.Mods.Description", "Open NMM's mods folder in the explorer window."), OpenModsFolder);
			Command cmdCacheFolder = new Command(L("MainForm.Folders.Cache.Name", "Open NMM's Cache Folder"), L("MainForm.Folders.Cache.Description", "Open NMM's cache folder in the explorer window."), OpenCacheFolder);
			Command cmdInstallFolder = new Command(L("MainForm.Folders.InstallInfo.Name", "Open NMM's Install Info Folder"), L("MainForm.Folders.InstallInfo.Description", "Open NMM's install info folder in the explorer window."), OpenInstallFolder);
			Command cmdConfigFolder = new Command(L("MainForm.Folders.Config.Name", "Open NMM's Config Folder"), L("MainForm.Folders.Config.Description", "Open NMM's config in the explorer window."), OpenConfigFolder);

			popupFolders.AddItem(CreateCommandBarButton(cmdGameFolder, NmmIconAction.OpenFolder));
			popupFolders.AddItem(CreateCommandBarButton(cmdModsFolder, NmmIconAction.OpenFolder));
			popupFolders.AddItem(CreateCommandBarButton(cmdCacheFolder, NmmIconAction.OpenFolder));
			popupFolders.AddItem(CreateCommandBarButton(cmdInstallFolder, NmmIconAction.OpenFolder));
			popupFolders.AddItem(CreateCommandBarButton(cmdConfigFolder, NmmIconAction.OpenFolder));
		}

		/// <summary>
		/// Handles the <see cref="ToolStripItem.Click"/> event of the tools button.
		/// </summary>
		/// <remarks>
		/// This displays the list of tools when the button is clicked.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void spbFolders_ButtonClick(object sender, EventArgs e)
		{
			popupFolders.ShowPopup(Control.MousePosition);
		}

		#endregion

		#region Help Links Binding Helpers

		/// <summary>
		/// Handles the <see cref="ToolStripItem.Click"/> event of the help button.
		/// </summary>
		/// <remarks>
		/// This displays the list of help items when the button is clicked.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void spbHelp_ButtonClick(object sender, EventArgs e)
		{
			popupHelp.ShowPopup(Control.MousePosition);
		}

		/// <summary>
		/// Handles the <see cref="ToolStripItem.Click"/> event of the help links.
		/// </summary>
		/// <remarks>
		/// This launches the link in the user's browser.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void HelpItem_ItemClick(object sender, ItemClickEventArgs e)
		{
			HelpInformation.HelpLink helpLink = e.Item.Tag as HelpInformation.HelpLink;
			if (helpLink == null)
				return;

			try
			{
				Process.Start(helpLink.Url);
			}
			catch (Win32Exception)
			{
				XtraMessageBox.Show(this, LanguageManager.Format("MainForm.Help.OpenFailed", "Cannot find program to open: {0}", helpLink.Url), L("Common.Dialog.ErrorTitle", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
				Trace.WriteLine("Cannot find program to open: " + helpLink.Url);
			}
		}

		#endregion

		#region Task Set Handling

		/// <summary>
		/// Handles the <see cref="MainFormVM.ProfileSwitching"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_ProfileSwitching(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_ProfileSwitching, sender, e);
				return;
			}

			DialogResult drProfileSwitch = ProgressDialog.ShowDialog(this, e.Argument, false);
			if (drProfileSwitch != DialogResult.OK || e.Argument.Status != BackgroundTasks.TaskStatus.Complete)
			{
				HandleFailedProfileSwitch(GetBackgroundTaskError(e.Argument, L("Profiles.Switch.ActivationFailed", "The selected profile could not be activated.")));
				return;
			}

			if (!ViewModel.WaitForPendingLoadOrderWrites(out string strWriteError))
			{
				HandleFailedProfileSwitch(strWriteError);
				return;
			}

			if (ViewModel.GameMode.UsesPlugins)
			{
				IBackgroundTask bgtLoadOrder = ViewModel.ApplyPendingProfileLoadOrder();
				if (bgtLoadOrder != null)
				{
					DialogResult drLoadOrder = ProgressDialog.ShowDialog(this, bgtLoadOrder, false);
					if (drLoadOrder != DialogResult.OK || bgtLoadOrder.Status != BackgroundTasks.TaskStatus.Complete)
					{
						HandleFailedProfileSwitch(GetBackgroundTaskError(bgtLoadOrder, L("Profiles.Switch.PluginStateInvalid", "The profile plugin state is invalid and could not be applied.")));
						return;
					}

					if (!ViewModel.WaitForPendingLoadOrderWrites(out strWriteError))
					{
						HandleFailedProfileSwitch(strWriteError);
						return;
					}
				}
			}

			IBackgroundTask nativeOrder = ViewModel.ApplyPendingNativeProfileOrder();
			if (nativeOrder != null && (ProgressDialog.ShowDialog(this, nativeOrder, false) != DialogResult.OK || nativeOrder.Status != BackgroundTasks.TaskStatus.Complete))
			{
				HandleFailedProfileSwitch(GetBackgroundTaskError(nativeOrder, L("Profiles.Switch.NativeOrderFailed", "The profile's game load order could not be restored.")));
				return;
			}
			ViewModel.CommitProfileSwitch();
			if (IsDarkSoulsRemastered)
				MarkDarkSoulsTexturesPending();
			ViewModel.ModManager.VirtualModActivator.RestoreIniEdits();

			var strOptionalToolPath = ViewModel.GameMode.PostProfileSwitchTool(out var message);

			if (!string.IsNullOrEmpty(strOptionalToolPath) && File.Exists(strOptionalToolPath) && ExtendedMessageBox.Show(this, message, L("Profiles.Switch.OptionalTool.Title", "Optional tool detected"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
			{
				ViewModel.GameMode.SupportedToolsLauncher.LaunchDefaultCommand();
			}

			ViewModel.IsSwitching = false;
			ViewModel.ProfileManager.UpdateProfile(ViewModel.ProfileManager.CurrentProfile, null, null, null, out _);
			ViewModel.ProfileManager.SetDefaultProfile(ViewModel.ProfileManager.CurrentProfile);
			ViewModel.ProfileManager.SaveConfig();
			_modManagerControl.ForceListRefresh();
			BindProfileCommands();
			UpdateModsFeedback();
			_loadOrderControl?.ProfileChanged();

			if (e.Argument?.ReturnValue is bool && (bool)e.Argument.ReturnValue)
			{
				XtraMessageBox.Show(L("Profiles.Restore.CompleteRestart", "Restore Complete! NMM will restart automatically to apply the changes."), L("Profiles.Restore.CompleteTitle", "Restore Complete"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				ViewModel.RequestGameMode(ViewModel.GameMode.ModeId);
				ChangeGameModeCommand_Executed(sender, new EventArgs());
			}
		}

		/// <summary>
		/// Rolls back a failed profile switch and reports whether the previous state was restored completely.
		/// </summary>
		/// <param name="p_strFailureMessage">The failure that caused the profile switch to abort.</param>
		private void HandleFailedProfileSwitch(string p_strFailureMessage)
		{
			List<string> lstRollbackErrors = new List<string>();
			try
			{
				IBackgroundTask bgtSetupRollback = ViewModel.RollbackProfileSetup();
				if (bgtSetupRollback != null)
				{
					DialogResult drSetupRollback = ProgressDialog.ShowDialog(this, bgtSetupRollback, false);
					if (drSetupRollback != DialogResult.OK || bgtSetupRollback.Status != BackgroundTasks.TaskStatus.Complete)
						lstRollbackErrors.Add(GetBackgroundTaskError(bgtSetupRollback, L("Profiles.Switch.RollbackModsFailed", "The previous profile's installed mods could not be fully restored.")));
				}
			}
			catch (Exception ex)
			{
				lstRollbackErrors.Add(ex.Message);
			}

			IBackgroundTask bgtRollback = ViewModel.RollbackProfileSwitch();

			if (bgtRollback != null)
			{
				DialogResult drRollback = ProgressDialog.ShowDialog(this, bgtRollback, false);
				if (drRollback != DialogResult.OK || bgtRollback.Status != BackgroundTasks.TaskStatus.Complete)
					lstRollbackErrors.Add(GetBackgroundTaskError(bgtRollback, L("Profiles.Switch.RollbackFilesFailed", "The previous profile's deployed files could not be fully restored.")));
			}

			if (!ViewModel.WaitForPendingLoadOrderWrites(out string strRollbackWriteError))
				lstRollbackErrors.Add(strRollbackWriteError);

			if (ViewModel.GameMode.UsesPlugins)
			{
				IBackgroundTask bgtPreviousLoadOrder = ViewModel.ApplyPreviousProfileLoadOrder();
				if (bgtPreviousLoadOrder != null)
				{
					DialogResult drPreviousLoadOrder = ProgressDialog.ShowDialog(this, bgtPreviousLoadOrder, false);
					if (drPreviousLoadOrder != DialogResult.OK || bgtPreviousLoadOrder.Status != BackgroundTasks.TaskStatus.Complete)
						lstRollbackErrors.Add(GetBackgroundTaskError(bgtPreviousLoadOrder, L("Profiles.Switch.RollbackPluginsFailed", "The previous plugin state could not be fully restored.")));
				}

				if (!ViewModel.WaitForPendingLoadOrderWrites(out strRollbackWriteError))
					lstRollbackErrors.Add(strRollbackWriteError);
			}

			IBackgroundTask previousNativeOrder = ViewModel.ApplyPreviousNativeProfileOrder();
			if (previousNativeOrder != null && (ProgressDialog.ShowDialog(this, previousNativeOrder, false) != DialogResult.OK || previousNativeOrder.Status != BackgroundTasks.TaskStatus.Complete))
				lstRollbackErrors.Add(GetBackgroundTaskError(previousNativeOrder, L("Profiles.Switch.NativeOrderRollbackFailed", "The previous profile's game load order could not be restored.")));
			ViewModel.CompleteProfileRollback();
			_loadOrderControl?.ProfileChanged();
			_modManagerControl.ForceListRefresh();
			BindProfileCommands();
			UpdateModsFeedback();

			bool booRollbackSucceeded = lstRollbackErrors.Count == 0;
			string strResult = booRollbackSucceeded
				? L("Profiles.Switch.RollbackSucceeded", "The previous profile was restored.")
				: L("Profiles.Switch.RollbackIncomplete", "NMM could not fully restore the previous profile. Review the active mods and plugins before launching the game.");

			if (!booRollbackSucceeded)
				strResult += Environment.NewLine + Environment.NewLine + String.Join(Environment.NewLine, lstRollbackErrors.Where(x => !String.IsNullOrWhiteSpace(x)).Distinct());

			XtraMessageBox.Show(
				(String.IsNullOrWhiteSpace(p_strFailureMessage) ? L("Profiles.Switch.Failed", "The profile switch failed.") : p_strFailureMessage) + Environment.NewLine + Environment.NewLine + strResult,
				L("Profiles.Switch.FailedTitle", "Profile switch failed"),
				MessageBoxButtons.OK,
				MessageBoxIcon.Warning);
		}

		/// <summary>
		/// Gets a useful error message from a failed background task.
		/// </summary>
		/// <param name="p_bgtTask">The failed task.</param>
		/// <param name="p_strFallback">The fallback message.</param>
		/// <returns>The task error message or the fallback text.</returns>
		private static string GetBackgroundTaskError(IBackgroundTask p_bgtTask, string p_strFallback)
		{
			Exception expFailure = p_bgtTask == null ? null : p_bgtTask.ReturnValue as Exception;
			return expFailure == null || String.IsNullOrWhiteSpace(expFailure.Message)
				? p_strFallback
				: expFailure.Message;
		}

		/// <summary>
		/// Handles the <see cref="MainFormVM.ProfileDownloading"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_ProfileDownloading(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_ProfileDownloading, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, true);
		}

		/// <summary>
		/// Handles the <see cref="MainFormVM.ConfigFilesFixing"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_ConfigFilesFixing(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_ConfigFilesFixing, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, true);

			if (e.Argument.ReturnValue != null)
			{
				if (e.Argument.ReturnValue.GetType() == typeof(ModProfile))
				{
					IModProfile ModProfile = (IModProfile)e.Argument.ReturnValue;
					ViewModel.SwitchProfile(this, ModProfile, false, false);
				}
			}
		}

		#region DEPRECATED: Profile Sharing is no longer supported

		/// <summary>
		/// Handles the <see cref="MainFormVM.ProfileDownloading"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_CheckingOnlineProfileIntegrity(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_CheckingOnlineProfileIntegrity, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, true);

			Dictionary<string, string> missingInfoDictionary;

			if (e.Argument.ReturnValue != null)
			{
				var error = e.Argument.ReturnValue.ToString();

				if (e.Argument.ReturnValue is string)
				{
					ExtendedMessageBox.Show(this, error, L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
					return;
				}

				missingInfoDictionary = (Dictionary<string, string>)e.Argument.ReturnValue;

				if (!missingInfoDictionary.Any())
				{
					ViewModel.ExecuteProfileSwitch(this);
					return;
				}
			}
			else
			{
				ViewModel.ExecuteProfileSwitch(this);
				return;
			}

			var sbMessage = new StringBuilder();
			var sbDetails = new StringBuilder();

			sbMessage.AppendLine(L("Profiles.Switch.MissingMods.Header", "Some mods required by the profile are missing: "));

			var tslMissingMods = new ThreadSafeObservableList<string>();
			var intNewVersions = 0;
			var intMissing = 0;

			foreach (var kvp in missingInfoDictionary)
			{
				var value = kvp.Value;

				if (!string.IsNullOrEmpty(value) && value.Contains("@"))
				{
					intNewVersions++;
					tslMissingMods.Add(value.Substring(1));
					sbDetails.AppendLine(LanguageManager.Format("Profiles.Switch.MissingMods.MismatchedDetail", "MISMATCHED: {0}", value + "#" + kvp.Key));
				}
				else if (string.IsNullOrEmpty(value))
				{
					intMissing++;
					sbDetails.AppendLine(LanguageManager.Format("Profiles.Switch.MissingMods.MissingDetail", "MISSING: {0}", kvp.Key));
				}
				else
				{
					tslMissingMods.Add(value);
				}
			}

			var lstMissingMods = new List<string>();
			var lstIncompleteMods = new List<string>();

			var strKey = string.Empty;

			foreach (var url in tslMissingMods)
			{
				if (missingInfoDictionary.ContainsValue(url))
				{
					strKey = missingInfoDictionary.FirstOrDefault(x => x.Value == url).Key;
				}

				var booCheck = ViewModel.CheckAlreadyDownloading(url, strKey);

				if (booCheck == false)
				{
					lstMissingMods.Add(url);
				}
				else if (booCheck == null)
				{
					lstIncompleteMods.Add(url);
				}
			}

			if (lstMissingMods.Count <= 0 && lstIncompleteMods.Count <= 0)
			{
				ExtendedMessageBox.Show(this, L("Profiles.Switch.DownloadsInProgress.Message", "The mod files required by this profile are still being downloaded, please wait for the downloads to complete before activating this profile."), L("Profiles.Switch.PleaseWaitTitle", "Please wait.."), null, MessageBoxButtons.OK, MessageBoxIcon.Information);

				if (ViewModel.ProfileManager.CurrentProfile != null)
				{
					ViewModel.ProfileManager.SetCurrentProfile(ViewModel.ProfileManager.CurrentProfile);
				}

				BindProfileCommands();
				return;
			}
			else if (lstMissingMods.Count <= 0 && lstIncompleteMods.Count > 0)
			{
				var sbIncomplete = new StringBuilder();

				foreach (var File in lstIncompleteMods)
				{
					sbIncomplete.AppendLine(File);
				}

				var strIncomplete = sbIncomplete.ToString();
				var drIncomplete = ExtendedMessageBox.Show(this, L("Profiles.Switch.ResumeIncomplete.Message", "Some mods required by this profile were not completely downloaded or the download was paused, Nexus Mod Manager will now try to resume their download."), CommonData.ModManagerName, strIncomplete, MessageBoxButtons.OK, MessageBoxIcon.Information);

				if (drIncomplete == DialogResult.OK)
				{
					ViewModel.ResumeIncompleteDownloads(lstIncompleteMods);
				}

				return;
			}

			if (intNewVersions > 0)
			{
				sbMessage.AppendLine(LanguageManager.Format("Profiles.Switch.MissingMods.NewVersionCount", "- {0} only got a new version of the file.", intNewVersions));
			}

			if (intMissing > 0)
			{
				sbMessage.AppendLine(LanguageManager.Format("Profiles.Switch.MissingMods.NoLongerOnNexusCount", "- {0} are no longer present on the Nexus.", intMissing));
			}

			sbMessage.AppendLine().AppendLine(L("Profiles.Switch.MissingMods.Warning", "This may cause the resulting profile installation to be broken or requiring some tweaks to work."));
			sbMessage.AppendLine(L("Profiles.Switch.MissingMods.HowProceed", "How would you like to proceed?")).AppendLine().AppendLine();
			sbMessage.AppendLine(L("Profiles.Switch.MissingMods.YesAction", "Click YES if you want to automatically download the mods missing from your PC (you will have to manually switch profile when all the downloads completes)."));
			sbMessage.AppendLine(L("Profiles.Switch.MissingMods.NoAction", "Click NO if you want to switch to the new profile without these mods, your game will most likely be unable to start without these mods or heavy tweaking."));
			sbMessage.AppendLine(L("Profiles.Switch.MissingMods.CancelAction", "Click CANCEL if you want to abort the profile switch."));

			var details = sbDetails.ToString();

			var drResult = ExtendedMessageBox.Show(this, sbMessage.ToString(), CommonData.ModManagerName, details, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

			if (drResult == DialogResult.Yes)
			{
				if (ViewModel.ProfileManager.CurrentProfile != null)
				{
					ViewModel.ProfileManager.SetCurrentProfile(ViewModel.ProfileManager.CurrentProfile);
				}

				BindProfileCommands();

				if (lstIncompleteMods.Count > 0)
				{
					ViewModel.ResumeIncompleteDownloads(lstIncompleteMods);
				}

				ViewModel.AutomaticDownload(lstMissingMods, ViewModel.ProfileManager);

				return;
			}

			if (drResult == DialogResult.No)
			{
				ViewModel.ExecuteProfileSwitch(this);
			}

			if (drResult == DialogResult.Cancel)
			{
				if (ViewModel.ProfileManager.CurrentProfile != null)
				{
					ViewModel.ProfileManager.SetCurrentProfile(ViewModel.ProfileManager.CurrentProfile);
				}

				BindProfileCommands();
			}

		}

		#endregion

		/// <summary>
		/// Handles the <see cref="MainFormVM.ProfileSharing"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_ProfileSharing(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_ProfileSharing, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, true);
		}

		/// <summary>
		/// Handles the <see cref="MainFormVM.AbortedProfileSwitch"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_AbortedProfileSwitch(object sender, EventArgs e)
		{
			BindProfileCommands();
		}

		/// <summary>
		/// Handles the <see cref="MainFormVM.ProfileRenaming"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_RenamingBackedProfile(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_RenamingBackedProfile, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, true);

			var strResult = e.Argument.ReturnValue.ToString();

			if (!strResult.Contains("ERROR"))
			{
				var bpBackedProfile = ViewModel.ProfileManager.ModBackedProfiles.FirstOrDefault(x => String.Equals(Path.GetFileName(x.OnlineID), ((ModProfile)sender).OnlineID, StringComparison.InvariantCultureIgnoreCase));

				if (bpBackedProfile != null)
				{
					ViewModel.ProfileManager.ModBackedProfiles.Remove(bpBackedProfile);
					ViewModel.ProfileManager.ModBackedProfiles.Add(new ModProfile(((ModProfile)bpBackedProfile).Id, strResult, ViewModel.ModRepository.GameDomainName.ToString(), ((ModProfile)bpBackedProfile).ModCount, false, ((ModProfile)bpBackedProfile).OnlineID, ((ModProfile)bpBackedProfile).Name, System.DateTime.Now.ToShortDateString(), ((ModProfile)bpBackedProfile).IsShared, ((ModProfile)bpBackedProfile).Version.ToString(), ((ModProfile)bpBackedProfile).Author, ((ModProfile)bpBackedProfile).WorksWithSaves, false));
					ViewModel.ProfileManager.SaveOnlineConfig();
				}
			}
			else
			{
				XtraMessageBox.Show(strResult, L("Common.Dialog.InformationTitle", "Information"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		/// <summary>
		/// Handles the <see cref="MainFormVM.MigratingMods"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_MigratingMods(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_MigratingMods, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, false);

			if (ViewModel.ProfileManager.CurrentProfile != null)
			{
				ViewModel.SwitchProfile(this, ViewModel.ProfileManager.CurrentProfile, true, false);
			}
			else
			{
				BindProfileCommands();
			}
		}

		/// <summary>
		/// Handles the <see cref="VirtualModActivator.ModActivationChanged"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		private void VirtualModActivator_ModActivationChanged(object sender, EventArgs e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs>)VirtualModActivator_ModActivationChanged, sender, e);
				return;
			}

			if (!ViewModel.IsSwitching)
			{
				UpdateModsFeedback();

				if (ViewModel.ProfileManager.CurrentProfile != null)
				{
					var bteIniEdits = ViewModel.ModManager.InstallationLog.GetXmlIniList();

					ViewModel.ProfileManager.UpdateProfile(ViewModel.ProfileManager.CurrentProfile, bteIniEdits, null, null, out var error);

					if (!string.IsNullOrEmpty(error))
					{
						error = LanguageManager.Format("Profiles.SaveFailed.Message", "{0}" + Environment.NewLine + Environment.NewLine + "Unable to automatically save the profile file, please close the program blocking the reported file and manually click on Save Profile from the profiles context menu", error);
						XtraMessageBox.Show(error, L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
					}

					_modManagerControl.SetCommandExecutableStatus();
					BindProfileCommands();
				}
			}
		}

		/// <summary>
		/// Handles the <see cref="PluginManagerVM.ApplyingImportedLoadOrder"/> event of the view model.
		/// </summary>
		/// <remarks>
		/// This displays the progress dialog.
		/// </remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">An <see cref="EventArgs{IBackgroundTask}"/> describing the event arguments.</param>
		private void ViewModel_ApplyingImportedLoadOrder(object sender, EventArgs<IBackgroundTask> e)
		{
			if (IsDisposed || Disposing || e == null || e.Argument == null)
				return;

			if (InvokeRequired)
			{
				try
				{
					Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_ApplyingImportedLoadOrder, sender, e);
				}
				catch (ObjectDisposedException)
				{
				}
				catch (InvalidOperationException)
				{
				}

				return;
			}

			if (IsDisposed || Disposing || !IsHandleCreated)
				return;

			ProgressDialog.ShowDialog(this, e.Argument, false);
		}

		private void ViewModel_CreatingBackup(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_CreatingBackup, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, false);

			if (e.Argument.ReturnValue != null)
			{
				XtraMessageBox.Show(LanguageManager.Format("Backup.Create.Failed", "Unable to create the backup: {0}", e.Argument.ReturnValue.ToString()), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
			else
			{
				XtraMessageBox.Show(L("Backup.Create.CompleteMessage", "Backup Complete!"), L("Backup.Create.CompleteTitle", "Backup Complete"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private void ViewModel_RestoringBackup(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_RestoringBackup, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, false);

			if ((e.Argument.ReturnValue != null) && (e.Argument.ReturnValue is ModProfile modProfile))
			{
				ViewModel.SwitchProfile(this, modProfile, true, true);
			}
			else
			{
				if ((e.Argument.ReturnValue != null) && (e.Argument.ReturnValue is string error))
				{
					XtraMessageBox.Show(error);
				}
				else
				{
					XtraMessageBox.Show(L("Backup.Restore.Failed", "An error occured during the Restore!"));
				}
			}
		}

		private void ViewModel_PurgingLooseFiles(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, EventArgs<IBackgroundTask>>)ViewModel_PurgingLooseFiles, sender, e);
				return;
			}

			ProgressDialog.ShowDialog(this, e.Argument, false);

			if (e.Argument.ReturnValue != null)
			{
				XtraMessageBox.Show(L("Backup.Purge.CompleteMessage", "Purge Complete!"), L("Backup.Purge.CompleteTitle", "Purge Complete"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		#endregion

		#region Game Launch Binding Helpers

		/// <summary>
		/// Binds the game launch commands to the UI.
		/// </summary>
		protected void BindLaunchCommands()
		{
			ClearTransientPopupItems(popupLaunch);
			_launchDefaultItem = null;
			Command defaultCommand = ResolveDefaultLaunchCommand(ViewModel.GameLauncher, _viewModel.SelectedGameLaunchCommandId);

			foreach (Command launchCommand in ViewModel.GameLauncher.LaunchCommands)
			{
				Command command = IsDarkSoulsRemastered
					? new Command(launchCommand.Id, launchCommand.Name, launchCommand.Description, launchCommand.Image,
						() => LaunchDarkSoulsRemastered(launchCommand), launchCommand.CanExecute)
					: launchCommand;
				BarButtonItem launchItem = CreateCommandBarButton(command, NmmIconAction.Launch);
				launchItem.ItemClick += LaunchMenuItem_ItemClick;
				popupLaunch.AddItem(launchItem);

				if (ReferenceEquals(launchCommand, defaultCommand))
					SetDefaultLaunchItem(launchItem);
			}

			if (_launchDefaultItem == null && popupLaunch.ItemLinks.Count > 0)
				SetDefaultLaunchItem(popupLaunch.ItemLinks[0].Item as BarButtonItem);

			if (_launchDefaultItem == null)
			{
				spbLaunch.Caption = L("MainForm.Toolbar.LaunchGame", "Launch Game");
				spbLaunch.ImageOptions.Image = null;
				spbLaunch.Enabled = false;
			}
			else
			{
				spbLaunch.Enabled = true;
			}

			ViewModel.ConfirmCloseAfterGameLaunch = ConfirmCloseAfterGameLaunch;
			ViewModel.GameLauncher.GameLaunched -= GameLauncher_GameLaunched;
			ViewModel.GameLauncher.GameLaunched += GameLauncher_GameLaunched;
		}

		/// <summary>Prefers an explicit menu default, such as an installed extender, before restoring a saved launch choice.</summary>
		internal static Command ResolveDefaultLaunchCommand(IGameLauncher launcher, string selectedCommandId)
		{
			List<Command> commands = launcher.LaunchCommands.ToList();
			return commands.FirstOrDefault(command => ReferenceEquals(command, launcher.DefaultLaunchCommand)) ??
				commands.FirstOrDefault(command => String.Equals(command.Id, selectedCommandId, StringComparison.OrdinalIgnoreCase)) ??
				commands.FirstOrDefault();
		}

		/// <summary>
		/// Binds the game profiles commands to the UI.
		/// </summary>
		protected void BindProfileCommands()
		{
			ClearTransientPopupItems(popupProfiles);
			_profileDefaultItem = null;

			if (!ViewModel.ProfileManager.Initialized)
			{
				SetBarItemVisible(spbProfiles, false);
				return;
			}

			popupProfiles.AddItem(CreateProfileCommandItem("New", L("MainForm.Profiles.New", "New Profile")));
			popupProfiles.AddItem(CreateProfileCommandItem("Rename", L("MainForm.Profiles.RenameCurrent", "Rename Current Profile")));
			popupProfiles.AddItem(CreateProfileCommandItem("Remove", L("MainForm.Profiles.RemoveCurrent", "Remove Current Profile")));
			popupProfiles.AddItem(CreateProfileCommandItem("Save", L("MainForm.Profiles.SaveCurrent", "Save Current Profile")));

			bool beginProfileGroup = true;
			if (ViewModel.ProfileManager.CurrentProfile != null)
			{
				IModProfile currentProfile = ViewModel.ProfileManager.CurrentProfile;
				string currentName = GetCompactProfileName(currentProfile.Name);
				BarButtonItem currentItem = new BarButtonItem(barManagerMain, $"{currentName} ({currentProfile.ModCount})")
				{
					Tag = currentProfile,
					Enabled = false
				};
				NmmIconProvider.Bind(currentItem, NmmIconAction.Profiles);
				popupProfiles.AddItem(currentItem).BeginGroup = beginProfileGroup;
				beginProfileGroup = false;

				if (currentProfile.IsDefault)
				{
					_profileDefaultItem = currentItem;
					spbProfiles.Caption = currentName;
				}
			}

			foreach (ModProfile profile in ViewModel.ProfileManager.ModProfiles.OrderBy(item => item.Name))
			{
				if (profile == ViewModel.ProfileManager.CurrentProfile)
					continue;

				string profileName = GetCompactProfileName(profile.Name);
				PopupMenu profileActions = new PopupMenu(barManagerMain);
				BarButtonItem profileItem = new BarButtonItem(barManagerMain, $"{profileName} ({profile.ModCount})")
				{
					Tag = profile,
					ButtonStyle = BarButtonStyle.DropDown,
					DropDownControl = profileActions,
					ActAsDropDown = false
				};
				profileItem.ItemClick += ProfileMenuItem_ItemClick;
				NmmIconProvider.Bind(profileItem, NmmIconAction.Profiles);
				popupProfiles.AddItem(profileItem).BeginGroup = beginProfileGroup;
				beginProfileGroup = false;

				AddProfileAction(profileActions, profile, "RenameProfile", L("MainForm.Profiles.Rename", "Rename Profile"));
				AddProfileAction(profileActions, profile, "RemoveProfile", L("MainForm.Profiles.Remove", "Remove Profile"));
				if (ViewModel.GameMode.UsesPlugins)
					AddProfileAction(profileActions, profile, "ImportLoadorder", L("MainForm.Profiles.ImportLoadOrder", "Import Profile's Load Order"));

				if (profile.IsDefault)
				{
					_profileDefaultItem = profileItem;
					spbProfiles.Caption = profileName;
				}
			}

			if (_profileDefaultItem == null && popupProfiles.ItemLinks.Count > 0)
			{
				_profileDefaultItem = popupProfiles.ItemLinks[0].Item;
				spbProfiles.Caption = _profileDefaultItem.Caption;
			}

			SetBarItemVisible(spbProfiles, true);
		}

		/// <summary>
		/// Sets the default launch action represented by the main Launch button.
		/// </summary>
		private void SetDefaultLaunchItem(BarButtonItem item)
		{
			if (item == null)
				return;

			_launchDefaultItem = item;
			spbLaunch.Caption = item.Caption;

			Command command = item.Tag as Command;
			NmmIconProvider.Bind(spbLaunch, NmmIconAction.Launch, command == null ? null : command.Image);
			spbLaunch.Hint = command == null ? item.Hint : command.Description;
			spbLaunch.ShowToolTip = true;
		}

		/// <summary>
		/// Creates one of the fixed profile-management commands.
		/// </summary>
		private BarButtonItem CreateProfileCommandItem(string command, string caption)
		{
			BarButtonItem item = new BarButtonItem(barManagerMain, caption)
			{
				Tag = command
			};
			item.ItemClick += ProfileMenuItem_ItemClick;
			NmmIconProvider.Bind(item, GetProfileCommandIcon(command));
			return item;
		}

		/// <summary>
		/// Adds a profile-specific action to a profile's drop-down menu.
		/// </summary>
		private void AddProfileAction(PopupMenu menu, ModProfile profile, string command, string caption)
		{
			BarButtonItem item = new BarButtonItem(barManagerMain, caption)
			{
				Tag = command
			};
			item.ItemClick += (sender, args) => HandleProfileSubItemClick(profile, Convert.ToString(args.Item.Tag));
			NmmIconProvider.Bind(item, GetProfileCommandIcon(command));
			menu.AddItem(item);
		}

		private static NmmIconAction GetProfileCommandIcon(string command)
		{
			switch (command)
			{
				case "New":
					return NmmIconAction.Add;
				case "Rename":
				case "RenameProfile":
					return NmmIconAction.Rename;
				case "Remove":
				case "RemoveProfile":
					return NmmIconAction.Delete;
				case "Save":
					return NmmIconAction.Save;
				case "ImportLoadorder":
					return NmmIconAction.Import;
				default:
					return NmmIconAction.Profiles;
			}
		}

		/// <summary>
		/// Returns a toolbar-safe profile caption without changing the underlying profile name.
		/// </summary>
		private static string GetCompactProfileName(string profileName)
		{
			if (String.IsNullOrEmpty(profileName) || profileName.Length <= 64)
				return profileName ?? String.Empty;

			return profileName.Substring(0, 62) + "..";
		}

		/// <summary>
		/// Routes a DevExpress profile-menu click through the existing profile workflow.
		/// </summary>
		private void ProfileMenuItem_ItemClick(object sender, ItemClickEventArgs e)
		{
			HandleProfileItemClick(e.Item);
		}

		/// <summary>
		/// Binds the SupportedTools launch commands to the UI.
		/// </summary>
		protected void BindSupportedToolsCommands()
		{
			ClearTransientPopupItems(popupSupportedTools);
			SetBarItemVisible(_darkSoulsRepack, IsDarkSoulsRemastered);
			if (IsDarkSoulsRemastered)
			{
				string text = L("DarkSoulsRemastered.UI.ToolSetup", "TPUP setup…");
				popupSupportedTools.AddItem(CreateCommandBarButton(new Command(text, text,
					() => ShowDarkSoulsTextureTools(false)), NmmIconAction.SupportedTools));
				text = L("DarkSoulsRemastered.UI.Repack", "Repack textures…");
				popupSupportedTools.AddItem(CreateCommandBarButton(new Command(text, text,
					() => ShowDarkSoulsTextureTools(true)), NmmIconAction.Sync));
			}
			else if (ViewModel.SupportedToolsLauncher != null)
			{
				foreach (Command launchCommand in ViewModel.SupportedToolsLauncher.LaunchCommands)
				{
					BarButtonItem launchItem = CreateCommandBarButton(launchCommand, NmmIconAction.SupportedTools);
					launchItem.ItemRightClick += SupportedToolItem_ItemRightClick;
					popupSupportedTools.AddItem(launchItem);
				}
			}

			CollectionManagementApplicationService collectionManagement = ViewModel.CollectionManagementWorkflow;
			if (collectionManagement != null)
			{
				try
				{
					int toolOrdinal = 0;
					foreach (CollectionManagementTool tool in collectionManagement.GetCollectionTools())
					{
						CollectionManagementTool capturedTool = tool;
						string label = tool.Name + " [" + tool.CollectionDisplayName + "]";
						string description = tool.CanLaunch
							? L("Collections.Tools.LaunchDescription", "Launches the Collection-defined tool using its reviewed game-relative executable and arguments.")
							: L("Collections.Tools.MissingDescription", "The Collection-defined tool executable or working directory is not currently available.");
						var command = new Command("CollectionTool#" + tool.AssociationId.ToString("N") + "#" + toolOrdinal++,
							label, description, null, () => LaunchCollectionTool(capturedTool), tool.CanLaunch);
						popupSupportedTools.AddItem(CreateCommandBarButton(command, NmmIconAction.SupportedTools));
					}
				}
				catch (Exception ex)
				{
					Trace.TraceWarning("Could not bind Collection-defined tools: " + ex.Message);
				}
			}

			spbSupportedTools.Caption = L("MainForm.Toolbar.SupportedTools", "Supported Tools");
			NmmIconProvider.Bind(spbSupportedTools, NmmIconAction.SupportedTools);
			SetBarItemVisible(spbSupportedTools, popupSupportedTools.ItemLinks.Count > 0);
		}

		private void LaunchCollectionTool(CollectionManagementTool tool)
		{
			try
			{
				ViewModel.CollectionManagementWorkflow.LaunchCollectionTool(tool);
			}
			catch (Exception ex)
			{
				Trace.TraceError("Collection tool launch failed: " + ex);
				XtraMessageBox.Show(this, ex.Message, L("Collections.Tools.LaunchFailed", "Collection tool launch failed"),
					MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		/// <summary>
		/// Configures a supported tool when its DevExpress menu item is right-clicked.
		/// </summary>
		/// <param name="sender">The bar item that raised the event.</param>
		/// <param name="e">The item-click event data.</param>
		private void SupportedToolItem_ItemRightClick(object sender, ItemClickEventArgs e)
		{
			Command command = e.Item.Tag as Command;
			if (command == null)
				return;

			popupSupportedTools.HidePopup();
			ViewModel.SupportedToolsLauncher.ConfigCommand(command.Id);
		}

		/// <summary>
		/// Selects a launch command as the main Launch action after its popup item is clicked.
		/// </summary>
		/// <param name="sender">The bar item that raised the event.</param>
		/// <param name="e">The item-click event data.</param>
		private void LaunchMenuItem_ItemClick(object sender, ItemClickEventArgs e)
		{
			BarButtonItem item = e.Item as BarButtonItem;
			Command command = item?.Tag as Command;
			if (item == null || command == null)
				return;

			SetDefaultLaunchItem(item);
			_viewModel.SelectedGameLaunchCommandId = command.Id;
		}

		/// <summary>
		/// Opens the Supported Tools popup.
		/// </summary>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">The event data.</param>
		private void spbSupportedTools_ButtonClick(object sender, EventArgs e)
		{
			BindSupportedToolsCommands();
			popupSupportedTools.ShowPopup(Control.MousePosition);
		}

		/// <summary>
		/// Executes a profile-specific popup action.
		/// </summary>
		/// <param name="profile">The profile targeted by the action.</param>
		/// <param name="command">The profile action identifier.</param>
		private void HandleProfileSubItemClick(ModProfile profile, string command)
		{
			if (profile == null || String.IsNullOrWhiteSpace(command))
				return;

			switch (command)
			{
				case "RenameProfile":
					PromptDialog renameDialog = PromptDialog.ShowDialog(PromptDialogMode.RenameLocal, L("Profiles.Dialog.RenameOnline", "Rename Online"), this, L("Profiles.Dialog.TypeNewName", "Type the new name:"), L("Profiles.Dialog.RenameLocal", "Rename Local"), profile.Name, null, null);
					if (renameDialog == null || String.IsNullOrEmpty(renameDialog.EnteredText) || renameDialog.EnteredText.Equals(profile.Name, StringComparison.InvariantCulture))
						return;

					if (renameDialog.EnteredText.Length > 64)
					{
						XtraMessageBox.Show(L("Profiles.Validation.RenameTooLong", "Unable to rename the profile!" + Environment.NewLine + Environment.NewLine + "The new profile name is too long, maximum 64 characters."), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
						return;
					}

					if (String.IsNullOrWhiteSpace(renameDialog.EnteredText.Replace("|", String.Empty)))
					{
						XtraMessageBox.Show(L("Profiles.Validation.RenameInvalid", "Unable to rename the profile!" + Environment.NewLine + Environment.NewLine + "The new profile name is empty or contains unsupported special characters (eg. | )."), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
						return;
					}

					profile.Name = renameDialog.EnteredText;
					ViewModel.ProfileManager.RenameProfile(profile, profile.Name);
					BindProfileCommands();
					break;

				case "RemoveProfile":
					PromptDialog removeDialog = PromptDialog.ShowDialog(PromptDialogMode.RemoveLocal, L("Profiles.Dialog.RemoveOnline", "Remove Online"), this, LanguageManager.Format("Profiles.Dialog.RemoveCurrentPrompt", "Are you sure you want to remove the current profile: {0}", profile.Name), L("Profiles.Dialog.RemoveLocal", "Remove Local"), null, null, null);
					if (removeDialog != null)
						ViewModel.ProfileManager.RemoveProfile(profile);
					break;

				case "ImportLoadorder":
					if (String.IsNullOrEmpty(profile.Id))
						return;

					DialogResult result = ExtendedMessageBox.Show(this, LanguageManager.Format("Profiles.ImportLoadOrder.Confirm", "Are you sure you want to import this profile's loadorder? '{0}'", profile.Name), L("Profiles.ImportLoadOrder.Title", "Import Loadorder"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
					if (result != DialogResult.Yes)
						return;

					if (profile.LoadOrder == null)
					{
						ViewModel.ProfileManager.LoadProfile(profile, out var profileData);
						if (profileData != null && profileData.Count > 0 && profileData.ContainsKey("loadorder"))
							ViewModel.PluginManagerVM.ImportLoadOrderFromString(profileData["loadorder"]);
					}
					else
					{
						ViewModel.PluginManagerVM.ImportLoadOrderFromDictionary(profile.LoadOrder);
					}
					break;
			}
		}

		/// <summary>
		/// Handles a main profile command or switches to a selected profile.
		/// </summary>
		/// <param name="clickedItem">The DevExpress menu item selected by the user.</param>
		private void HandleProfileItemClick(BarItem clickedItem)
		{
			if (clickedItem == null)
				return;

			if (clickedItem.Tag != null)
			{
				if (clickedItem.Tag is string)
				{
					var strCommand = clickedItem.Tag.ToString();

					switch (strCommand)
					{
						case "New":
							byte[] bteLoadOrder = null;

							if (ViewModel.GameMode.UsesPlugins)
							{
								bteLoadOrder = ViewModel.PluginManagerVM.ExportLoadOrder();
							}

							AddNewProfile(bteLoadOrder);
							var mopCurrentProfile = (ModProfile)ViewModel.ProfileManager.CurrentProfile;

							if (mopCurrentProfile != null)
							{
								var pdDialog = PromptDialog.ShowDialog(PromptDialogMode.SetProfileName, string.Empty, this, L("Profiles.Dialog.TypeProfileName", "Type the profile name:"), L("Profiles.Dialog.SetProfileName", "Set the Profile name"), mopCurrentProfile.Name, null, null);

								if (pdDialog != null)
								{
									if (!string.IsNullOrEmpty(pdDialog.EnteredText) && !pdDialog.EnteredText.Equals(mopCurrentProfile.Name, StringComparison.InvariantCulture))
									{
										if (pdDialog.EnteredText.Length > 64)
										{
											ExtendedMessageBox.Show(this, L("Profiles.Validation.SetTooLong", "Unable to set the profile name!" + Environment.NewLine + Environment.NewLine + "The profile name is too long, maximum 64 characters."), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
											return;
										}

										if (string.IsNullOrWhiteSpace(pdDialog.EnteredText.Replace("|", string.Empty)))
										{
											ExtendedMessageBox.Show(this, L("Profiles.Validation.SetInvalid", "Unable to set the profile name!" + Environment.NewLine + Environment.NewLine + "The profile name is empty or contains unsupported special characters (eg. | )."), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
											return;
										}

										mopCurrentProfile.Name = pdDialog.EnteredText;
										ViewModel.ProfileManager.UpdateProfile(mopCurrentProfile, null, null, null, out var error);
									}
								}
							}
							break;
						case "Rename":
							var mopCurrent = (ModProfile)ViewModel.ProfileManager.CurrentProfile;

							if (mopCurrent != null)
							{
								var pdDialog = PromptDialog.ShowDialog(PromptDialogMode.RenameLocal, L("Profiles.Dialog.RenameOnline", "Rename Online"), this, L("Profiles.Dialog.TypeNewName", "Type the new name:"), L("Profiles.Dialog.RenameLocal", "Rename Local"), mopCurrent.Name, null, null);

								if (pdDialog != null)
								{
									if (!string.IsNullOrEmpty(pdDialog.EnteredText) && !pdDialog.EnteredText.Equals(mopCurrent.Name, StringComparison.InvariantCulture))
									{
										if (pdDialog.EnteredText.Length > 64)
										{
											ExtendedMessageBox.Show(this, L("Profiles.Validation.RenameTooLong", "Unable to rename the profile!" + Environment.NewLine + Environment.NewLine + "The new profile name is too long, maximum 64 characters."), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
											return;
										}

										if (string.IsNullOrWhiteSpace(pdDialog.EnteredText.Replace("|", string.Empty)))
										{
											ExtendedMessageBox.Show(this, L("Profiles.Validation.RenameInvalid", "Unable to rename the profile!" + Environment.NewLine + Environment.NewLine + "The new profile name is empty or contains unsupported special characters (eg. | )."), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
											return;
										}

										mopCurrent.Name = pdDialog.EnteredText;
										ViewModel.ProfileManager.UpdateProfile(mopCurrent, null, null, null, out var error);

										if (!string.IsNullOrEmpty(error))
										{
											error = LanguageManager.Format("Profiles.SaveFailed.Message", "{0}" + Environment.NewLine + Environment.NewLine + "Unable to automatically save the profile file, please close the program blocking the reported file and manually click on Save Profile from the profiles context menu", error);
											XtraMessageBox.Show(error, L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
										}

										BindProfileCommands();
									}
								}
							}
							break;
						case "Remove":
							var mopProfile = (ModProfile)ViewModel.ProfileManager.CurrentProfile;

							if (mopProfile != null)
							{
								var pdDialog = PromptDialog.ShowDialog(PromptDialogMode.RemoveLocal, L("Profiles.Dialog.RemoveOnline", "Remove Online"), this, LanguageManager.Format("Profiles.Dialog.RemoveCurrentPrompt", "Are you sure you want to remove the current profile: {0}", mopProfile.Name), L("Profiles.Dialog.RemoveLocal", "Remove Local"), null, null, null);

								if (pdDialog != null)
								{
									ViewModel.ProfileManager.RemoveProfile(mopProfile);
								}
							}
							break;
						case "Save":
							var mopUpdate = (ModProfile)ViewModel.ProfileManager.CurrentProfile;

							if (mopUpdate != null)
							{
								byte[] bteNewLoadOrder = null;

								if (ViewModel.GameMode.UsesPlugins)
								{
									bteNewLoadOrder = ViewModel.PluginManagerVM.ExportLoadOrder();
								}

								var bteIniEdits = ViewModel.ModManager.InstallationLog.GetXmlIniList();

								string[] optionalFiles = null;

								if (ViewModel.GameMode.RequiresOptionalFilesCheckOnProfileSwitch)
								{
									if (ViewModel.PluginManager?.ActivePlugins != null && ViewModel.PluginManager.ActivePlugins.Count > 0)
									{
										optionalFiles = ViewModel.GameMode.GetOptionalFilesList(ViewModel.PluginManager.ActivePlugins.Select(x => x.Filename).ToArray());
									}
								}

								ViewModel.ProfileManager.UpdateProfile(mopUpdate, bteIniEdits, bteNewLoadOrder, optionalFiles, out var error);

								if (!string.IsNullOrEmpty(error))
								{
									error = LanguageManager.Format("Profiles.SaveFailed.Message", "{0}" + Environment.NewLine + Environment.NewLine + "Unable to automatically save the profile file, please close the program blocking the reported file and manually click on Save Profile from the profiles context menu", error);
									XtraMessageBox.Show(error, L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
								}

								BindProfileCommands();
							}
							break;
					}
				}
				else
				{
					_profileDefaultItem = clickedItem;
					spbProfiles.Caption = clickedItem.Caption;

					var impProfile = (IModProfile)clickedItem.Tag;

					if (impProfile != null)
					{
						var lstConfigFiles = new List<string>();

						var strProfilePath = ViewModel.VirtualModActivator.RequiresFixing(ViewModel.ProfileManager.GetProfileModListPath(impProfile));

						if (!string.IsNullOrEmpty(strProfilePath))
						{
							lstConfigFiles.Add(strProfilePath);
							ViewModel.FixConfigFiles(lstConfigFiles, impProfile);
						}
						else
						{
							ViewModel.SwitchProfile(this, impProfile, false, false);
							BindProfileCommands();
						}
					}
				}
			}
		}

		/// <summary>
		/// Handle the ModProfiles_CollectionChanged event
		/// </summary>
		private void ModProfiles_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (InvokeRequired)
			{
				Invoke((Action<object, NotifyCollectionChangedEventArgs>)ModProfiles_CollectionChanged, sender, e);
				return;
			}

			BindProfileCommands();
		}

		/// <summary>
		/// The Add New Profile function in the Main Form.
		/// </summary>
		private void AddNewProfile(byte[] p_bteLoadOrder)
		{
			AddNewProfile(null, null, p_bteLoadOrder, -1, false);
		}

		/// <summary>
		/// The Add New Profile function in the Main Form.
		/// </summary>
		private void AddNewProfile(byte[] modList, byte[] iniList, byte[] loadOrder, int modCount, bool backup)
		{
			string[] optionalFiles = null;

			if (ViewModel.GameMode.RequiresOptionalFilesCheckOnProfileSwitch && ViewModel.PluginManager?.ActivePlugins != null && ViewModel.PluginManager.ActivePlugins.Count > 0)
			{
				optionalFiles = ViewModel.GameMode.GetOptionalFilesList(ViewModel.PluginManager.ActivePlugins.Select(x => x.Filename).ToArray());
			}

			if (backup)
			{
				ViewModel.ProfileManager.BackupProfile(modList, iniList, loadOrder, ViewModel.GameMode.ModeId, modCount, optionalFiles);
			}
			else
			{
				try
				{
					ViewModel.ProfileManager.AddProfile(modList, iniList, loadOrder, ViewModel.GameMode.ModeId, modCount, optionalFiles);
				}
				catch (Exception e)
				{
					XtraMessageBox.Show(LanguageManager.Format("Profiles.SaveCurrent.Failed", "There were issues saving the current profile: " + Environment.NewLine + Environment.NewLine + "{0}" + Environment.NewLine, e.Message), L("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
				}
			}

			BindProfileCommands();
		}

		/// <summary>
		/// Confirms if the manager should close after launching the game.
		/// </summary>
		/// <param name="rememberSelection">Whether the selected response should be remembered.</param>
		/// <returns><c>true</c> if the manager should close after game launch;
		/// <c>false</c> otherwise.</returns>
		private bool ConfirmCloseAfterGameLaunch(out bool rememberSelection)
		{
			var close = ExtendedMessageBox.Show(this, LanguageManager.Format("MainForm.Launch.CloseAfter.Message", "Would you like {0} to close after launching the game?", CommonData.ModManagerName), L("MainForm.Launch.CloseAfter.Title", "Close"), L("Common.Button.Details", "Details"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, out var remember) == DialogResult.Yes;
			rememberSelection = remember;

			return close;
		}

		/// <summary>
		/// Handles the <see cref="IGameLauncher.GameLaunched"/> event of the game launcher.
		/// </summary>
		/// <remarks>This displays any message resulting from the game launch. If the launch was successful, the
		/// form is closed.</remarks>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">A <see cref="GameLaunchEventArgs"/> describing the event arguments.</param>
		private void GameLauncher_GameLaunched(object sender, GameLaunchEventArgs e)
		{
			if (!e.Launched)
			{
				XtraMessageBox.Show(this, e.Message, L("Common.Dialog.ErrorTitle", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			else
			{
				RecordGameActivity(ViewModel?.GameMode?.ModeId);
				if (ViewModel.EnvironmentInfo.Settings.CloseModManagerAfterGameLaunch)
					Close();
			}
		}

		#endregion

		/// <summary>
		/// Applies the given theme to the form.
		/// </summary>
		/// <param name="theme">The theme to apply.</param>
		protected void ApplyTheme(Theme theme)
		{
			IconOptions.Icon = Properties.Resources.NMM_CE_P_Logo;

			// The Change Game action now uses the shared semantic SVG palette.
			// Do not rasterize/tint it here; skin and accessibility colors are resolved centrally.
		}

		#region Form Events

		/// <summary>
		/// Raises the <see cref="Form.Closing"/> event.
		/// </summary>
		/// <remarks>
		/// This saves the current window position.
		/// </remarks>
		/// <param name="e">A <see cref="CancelEventArgs"/> describing the event arguments.</param>
		protected override void OnClosing(CancelEventArgs e)
		{
			base.OnClosing(e);
			if (!e.Cancel)
				_shellEnvironmentInfo.Settings.WindowPositions.SetWindowPosition("MainForm", this);
		}

		/// <summary>
		/// Raises the <see cref="Control.Resize"/> event.
		/// </summary>
		/// <remarks>
		/// This saves the last window state before the form was minimized.
		/// </remarks>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		protected override void OnResize(EventArgs e)
		{
			base.OnResize(e);

			if (WindowState != FormWindowState.Minimized)
			{
				_lastWindowState = WindowState;
			}
		}

		/// <summary>
		/// Raises the <see cref="Form.Shown"/> event.
		/// </summary>
		/// <remarks>
		/// This notifies the view model the view is visible.
		/// </remarks>
		/// <param name="e">An <see cref="EventArgs"/> describing the event arguments.</param>
		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			ShowStartupMessage();
			if (ViewModel == null)
				return;
			ViewModel.ViewIsShown();

			if (ViewModel.ModRepository.IsOffline && !ViewModel.ModManager.LoginTask.LoggingIn)
			{
				ViewModel.ModManager.LoginTask.TokenLogin();
			}
		}

		#endregion

		/// <summary>
		/// Shows a startup message if needed.
		/// </summary>
		private void ShowStartupMessage()
		{
		}

		/// <summary>
		/// Restores focus to the form.
		/// </summary>
		public void RestoreFocus()
		{
			WindowState = _lastWindowState;
			Activate();
		}

		private void toolStripButtonOnlineStatus_Click(object sender, EventArgs e)
		{

		}

		private void tsbDiscord_Click(object sender, EventArgs e)
		{
			XtraMessageBox.Show(this, L("MainForm.ExternalLinks.Discord.Message", "NMM will open the official NMM Discord server invitation in your default browser."), L("MainForm.ExternalLinks.Discord.Title", "NMM Official Discord"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			Process.Start("https://discord.gg/JZ4tZ5KFQX");
		}

		private void tsbiPatreon_Click(object sender, EventArgs e)
		{
			XtraMessageBox.Show(this, L("MainForm.ExternalLinks.Patreon.Message", "NMM will open the official NMM Patreon page in your default browser."), L("MainForm.ExternalLinks.Patreon.Title", "NMM Official Patreon"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			Process.Start("https://www.patreon.com/NMMCE");
		}

		private void tsbiKofi_Click(object sender, EventArgs e)
		{
			XtraMessageBox.Show(this, L("MainForm.ExternalLinks.Kofi.Message", "NMM will open the official Ko-fi page in your default browser."), L("MainForm.ExternalLinks.Kofi.Title", "NMM Official Ko-fi"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			Process.Start("https://ko-fi.com/duskdweller");
		}

		private void spbSupportNMM_ButtonClick(object sender, EventArgs e)
		{
			XtraMessageBox.Show(this, L("MainForm.ExternalLinks.Kofi.Message", "NMM will open the official Ko-fi page in your default browser."), L("MainForm.ExternalLinks.Kofi.Title", "NMM Official Ko-fi"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			Process.Start("https://ko-fi.com/duskdweller");
		}

		private bool IsFileManagerAvailable()
		{
			Type type = ViewModel == null || ViewModel.GameMode == null ? null : ViewModel.GameMode.GetType();
			while (type != null)
			{
				if (String.Equals(type.Name, "GamebryoGameModeBase", StringComparison.OrdinalIgnoreCase))
					return true;

				type = type.BaseType;
			}

			return false;
		}

		private void tsbYouTube_Click(object sender, EventArgs e)
		{
			Process.Start(
				"https://www.youtube.com/channel/UCguaVgGHs4Xeknas--3YUsQ/videos");
		}

		private void CollectionsPreviewControl_ManagedAssociationsChanged(object sender, EventArgs e)
		{
			if (InvokeRequired)
			{
				BeginInvoke((Action<object, EventArgs>)CollectionsPreviewControl_ManagedAssociationsChanged, sender, e);
				return;
			}
			_fileManagerControl.NotifyCollectionSourcesChanged();
			if (ViewModel.UsesPlugins)
				_pluginManagerControl.RefreshAfterNativeChanges();
			ScheduleGameStatistics(true);
			BindSupportedToolsCommands();
		}

		private void CollectionsPreviewControl_ManagedModRequested(object sender, CollectionManagedModRequestEventArgs e)
		{
			if (InvokeRequired)
			{
				BeginInvoke((Action<object, CollectionManagedModRequestEventArgs>)CollectionsPreviewControl_ManagedModRequested, sender, e);
				return;
			}

			if (e == null || e.Mod == null)
				return;
			ActivateModsDocument();
			_modManagerControl.FocusMod(e.Mod);
		}

		private void CollectionsPreviewControl_PreviewActivated(object sender, EventArgs e)
		{
			if (InvokeRequired)
			{
				BeginInvoke((Action<object, EventArgs>)CollectionsPreviewControl_PreviewActivated, sender, e);
				return;
			}

			ActivateCollectionsDocument();
		}

		private void CategoryManagerControl_CollapseAllCategoriesRequested(object sender, EventArgs e)
		{
			(_modManagerControl as ModManagerDXControl)?.CollapseAllCategories();
		}

		private void CategoryManagerControl_ExpandAllCategoriesRequested(object sender, EventArgs e)
		{
			(_modManagerControl as ModManagerDXControl)?.ExpandAllCategories();
		}
	}
}
