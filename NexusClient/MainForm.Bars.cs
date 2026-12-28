namespace Nexus.Client
{
	using System;
	using System.Collections.Generic;
	using System.Drawing;
	using System.Windows.Forms;

	using DevExpress.XtraBars;
	using DevExpress.XtraEditors.Controls;
	using DevExpress.XtraEditors.Repository;

	using Nexus.Client.Commands;
	using Nexus.Client.Games.Tools;
	using Nexus.Client.ModManagement;
	using Nexus.Client.Settings;
	using Nexus.Client.UI;

	public partial class MainForm
	{
		private BarManager barManagerMain;
		private Bar barMainToolbar;
		private Bar barStatus;
		private StandaloneBarDockControl barMainToolbarHost;
		private StandaloneBarDockControl barStatusHost;

		private const int MainToolbarHeight = 43;
		private const int MainToolbarImageSize = 36;
		private const int StatusBarHeight = 24;
		private const int StatusBarImageSize = 16;

		private BarButtonItem spbLaunch;
		private BarButtonItem spbProfiles;
		private BarStaticItem _installMethodLabel;
		private BarEditItem _installMethodSelector;
		private RepositoryItemComboBox _installMethodRepository;
		private bool _updatingInstallMethodSelector;
		private BarButtonItem spbHelp;
		private BarButtonItem spbChangeMode;
		private BarButtonItem toolStripSplitButtonTools;
		private BarButtonItem spbFolders;
		private BarButtonItem tsbSettings;
		private BarButtonItem spbSupportedTools;
		private BarButtonItem _darkSoulsRepack;
		private BarEditItem toolStripTextBoxFind;
		private RepositoryItemTextEdit repositoryFind;
		private BarButtonItem tsbUpdate;
		private BarButtonItem tsbYouTube;
		private BarButtonItem tsbDiscord;
		private BarButtonItem spbSocial;
		private BarButtonItem spbSupportNMM;
		private BarButtonItem tsbiPatreon;
		private BarButtonItem tsbiKofi;

		private PopupMenu popupLaunch;
		private PopupMenu popupProfiles;
		private PopupMenu popupHelp;
		private PopupMenu popupChangeMode;
		private PopupMenu popupTools;
		private PopupMenu popupFolders;
		private PopupMenu popupSupportedTools;
		private PopupMenu popupSupportNMM;
		private PopupMenu popupSocial;

		private BarButtonItem toolStripButtonOnlineStatus;
		private BarStaticItem toolStripLabelDownloads;
		private DownloadProgressBarItem toolStripProgressBarDownloadSpeed;
		private BarButtonItem toolStripButtonGoPremium;
		private BarStaticItem toolStripLabelLoginMessage;
		private BarButtonItem toolStripButtonRateLimit;
		private BarStaticItem toolStripLabelBottomBarFeedback;
		private BarStaticItem toolStripLabelBottomBarFeedbackCounter;
		private BarButtonItem toolStripButtonLoader;
		private BarStaticItem toolStripLabelPluginsCounter;
		private BarStaticItem toolStripLabelActivePluginsCounter;
		private BarStaticItem tlbModsCounter;
		private BarStaticItem tsbSkyrimDownloads;

		private BarButtonItem _launchDefaultItem;
		private BarItem _profileDefaultItem;
		private Dictionary<BarItem, DevExpressBarItemCommandBinding> _mainBarCommandBindings;
		private List<Command> _changeModeCommandsWithExecutedHandler;

		/// <summary>
		/// Creates the DevExpress main toolbar and status bar items.
		/// </summary>
		private void InitializeMainBars()
		{
			barManagerMain = new BarManager
			{
				Form = this,
				AllowCustomization = false
			};
			components.Add(barManagerMain);
			_mainBarCommandBindings = new Dictionary<BarItem, DevExpressBarItemCommandBinding>();
			_changeModeCommandsWithExecutedHandler = new List<Command>();

			InitializeBarHosts();

			barMainToolbar = new Bar(barManagerMain, "Main Toolbar")
			{
				DockStyle = BarDockStyle.Standalone,
				StandaloneBarDockControl = barMainToolbarHost
			};
			barMainToolbar.OptionsBar.AllowQuickCustomization = false;
			barMainToolbar.OptionsBar.DisableClose = true;
			barMainToolbar.OptionsBar.DisableCustomization = true;
			barMainToolbar.OptionsBar.DrawDragBorder = false;
			barMainToolbar.OptionsBar.UseWholeRow = true;

			barStatus = new Bar(barManagerMain, "Status Bar")
			{
				DockStyle = BarDockStyle.Standalone,
				StandaloneBarDockControl = barStatusHost
			};
			barStatus.OptionsBar.AllowQuickCustomization = false;
			barStatus.OptionsBar.DisableClose = true;
			barStatus.OptionsBar.DisableCustomization = true;
			barStatus.OptionsBar.DrawDragBorder = false;
			barStatus.OptionsBar.UseWholeRow = true;
			barStatus.OptionsBar.MultiLine = false;
			barStatus.BarItemVertIndent = 2;
			barManagerMain.StatusBar = barStatus;

			InitializeMainToolbarItems();
			InitializeStatusBarItems();
		}

		/// <summary>
		/// Adds the toolbar links after the skin and display selectors have been created.
		/// </summary>
		private void BuildMainToolbarLinks()
		{
			barMainToolbar.ClearLinks();
			AddMainToolbarItem(spbLaunch);
			AddMainToolbarItem(spbProfiles);
			AddMainToolbarItem(_installMethodLabel, true);
			AddMainToolbarItem(_installMethodSelector);
			AddMainToolbarItem(toolStripSplitButtonTools, true);
			AddMainToolbarItem(spbFolders);
			AddMainToolbarItem(tsbSettings);
			AddMainToolbarItem(_devExpressSkinLabel, true);
			AddMainToolbarItem(_devExpressSkinComboBox);
			AddMainToolbarItem(_devExpressDisplayButton);
			AddMainToolbarItem(spbSupportedTools, true);
			AddMainToolbarItem(_darkSoulsRepack);
			AddMainToolbarItem(toolStripTextBoxFind);

			AddMainToolbarItem(spbSupportNMM, true);
			AddMainToolbarItem(spbSocial);
			AddMainToolbarItem(tsbUpdate);
			AddMainToolbarItem(spbChangeMode);
			AddMainToolbarItem(spbHelp);

			NmmIconProvider.BindBar(barMainToolbar, NmmButtonPresentationScope.MainBar, false);
		}

		/// <summary>
		/// Adds a single item to the main toolbar.
		/// </summary>
		/// <param name="item">The item to add.</param>
		/// <param name="beginGroup">Whether a separator should precede the item.</param>
		private void AddMainToolbarItem(BarItem item, bool beginGroup = false)
		{
			if (item == null)
				return;

			BarItemLink link = barMainToolbar.AddItem(item);
			link.BeginGroup = beginGroup;
		}

		/// <summary>
		/// Creates standalone bar hosts with a fixed toolbar height and a content-sized status bar.
		/// </summary>
		private void InitializeBarHosts()
		{
			barMainToolbarHost = new StandaloneBarDockControl
			{
				CausesValidation = false,
				Dock = DockStyle.Top,
				Height = MainToolbarHeight,
				MinimumSize = new Size(0, MainToolbarHeight),
				MaximumSize = new Size(0, MainToolbarHeight)
			};

			barStatusHost = new StandaloneBarDockControl
			{
				CausesValidation = false,
				Dock = DockStyle.Bottom,
				AutoSize = true,
				Height = StatusBarHeight
			};

			Controls.Add(barStatusHost);
			Controls.Add(barMainToolbarHost);
			barManagerMain.DockControls.Add(barMainToolbarHost);
			barManagerMain.DockControls.Add(barStatusHost);
			barMainToolbarHost.BringToFront();
			barStatusHost.BringToFront();
		}

		/// <summary>
		/// Creates the fixed main-toolbar actions and their popup menus.
		/// </summary>
		private void InitializeMainToolbarItems()
		{
			popupLaunch = new PopupMenu(barManagerMain);
			popupProfiles = new PopupMenu(barManagerMain);
			popupHelp = new PopupMenu(barManagerMain);
			popupChangeMode = new PopupMenu(barManagerMain);
			popupChangeMode.BeforePopup += (sender, args) =>
			{
				if (_persistentSessionShell) BindChangeModeCommands();
				// Rebuilt game entries did not exist when the global display settings were applied.
				DevExpressDisplaySettingsApplier.ApplyToBarManager(barManagerMain, _devExpressDisplaySettings);
			};
			popupTools = new PopupMenu(barManagerMain);
			popupFolders = new PopupMenu(barManagerMain);
			popupSupportedTools = new PopupMenu(barManagerMain);
			popupSupportNMM = new PopupMenu(barManagerMain);
			popupSocial = new PopupMenu(barManagerMain);

			spbLaunch = CreateDropDownButton(L("MainForm.Toolbar.LaunchGame", "Launch Game"), popupLaunch, false, BarItemPaintStyle.CaptionGlyph);
			spbLaunch.ItemClick += SpbLaunch_ItemClick;

			spbProfiles = CreateDropDownButton(L("MainForm.Toolbar.Profiles", "Profiles"), popupProfiles, false, BarItemPaintStyle.CaptionGlyph);
			spbProfiles.ItemClick += SpbProfiles_ItemClick;

			_installMethodLabel = new BarStaticItem
			{
				Manager = barManagerMain,
				Caption = L("MainForm.InstallMethod.Label", "Install:")
			};
			_installMethodRepository = new RepositoryItemComboBox
			{
				TextEditStyle = TextEditStyles.DisableTextEditor
			};
			_installMethodRepository.Items.Add(L("MainForm.InstallMethod.Virtual", "Virtual"));
			_installMethodRepository.Items.Add(L("MainForm.InstallMethod.Direct", "Direct"));
			barManagerMain.RepositoryItems.Add(_installMethodRepository);
			_installMethodSelector = new BarEditItem(barManagerMain, _installMethodRepository)
			{
				EditWidth = 82,
				Hint = L("MainForm.InstallMethod.Hint", "Preferred install method for new mod installations")
			};
			_installMethodSelector.EditValueChanged += InstallMethodSelector_EditValueChanged;

			spbHelp = CreateDropDownButton(L("MainForm.Toolbar.Help", "Help"), popupHelp, true, BarItemPaintStyle.Standard);
			spbHelp.Alignment = BarItemLinkAlignment.Right;

			spbChangeMode = CreateDropDownButton(L("MainForm.Toolbar.ChangeGameMode", "Switch Game"), popupChangeMode, true, BarItemPaintStyle.Standard);
			spbChangeMode.Alignment = BarItemLinkAlignment.Right;
			spbChangeMode.Hint = L("MainForm.Toolbar.SwitchGame.Hint", "Switch to another managed game");

			toolStripSplitButtonTools = CreateDropDownButton(L("MainForm.Toolbar.Tools", "Tools"), popupTools, true, BarItemPaintStyle.Standard);

			spbFolders = CreateDropDownButton(L("MainForm.Toolbar.OpenFolders", "Open folders"), popupFolders, true, BarItemPaintStyle.Standard);

			tsbSettings = new BarButtonItem(barManagerMain, L("MainForm.Toolbar.Settings", "Settings"))
			{
				PaintStyle = BarItemPaintStyle.Standard
			};
			tsbSettings.ItemClick += (sender, args) => tsbSettings_Click(sender, EventArgs.Empty);

			spbSupportedTools = CreateDropDownButton(L("MainForm.Toolbar.SupportedTools", "Supported Tools"), popupSupportedTools, true, BarItemPaintStyle.Standard);
			_darkSoulsRepack = new BarButtonItem(barManagerMain, L("DarkSoulsRemastered.UI.Repack", "Repack textures…"))
			{
				Visibility = BarItemVisibility.Never,
				PaintStyle = BarItemPaintStyle.Standard
			};
			_darkSoulsRepack.ItemClick += (sender, args) => ShowDarkSoulsTextureTools(true);

			repositoryFind = new RepositoryItemTextEdit();
			repositoryFind.KeyUp += tstFind_KeyUp;
			barManagerMain.RepositoryItems.Add(repositoryFind);
			toolStripTextBoxFind = new BarEditItem(barManagerMain, repositoryFind)
			{
				EditWidth = 120,
				EditValue = String.Empty,
				Visibility = BarItemVisibility.Never
			};

			tsbUpdate = new BarButtonItem(barManagerMain, L("MainForm.Toolbar.CheckForUpdates", "Update App"))
			{
				Alignment = BarItemLinkAlignment.Right,
				PaintStyle = BarItemPaintStyle.Standard
			};

			tsbDiscord = new BarButtonItem(barManagerMain, L("MainForm.Toolbar.Discord", "Discord"))
			{
				Hint = L("MainForm.Toolbar.Discord.Hint", "Join the Official NMM Community Discord"),
				PaintStyle = BarItemPaintStyle.Standard
			};
			tsbDiscord.ImageOptions.Image = ScaleBarImage(Properties.Resources.discord_logo_512, StatusBarImageSize);
			tsbDiscord.ItemClick += (sender, args) => tsbDiscord_Click(sender, EventArgs.Empty);

			tsbYouTube = new BarButtonItem(barManagerMain, L("MainForm.Toolbar.YouTube", "YouTube"))
			{
				Hint = L("MainForm.Toolbar.YouTube.Hint", "Watch the official NMM Community Edition YouTube channel"),
				PaintStyle = BarItemPaintStyle.Standard
			};
			tsbYouTube.ImageOptions.Image = ScaleBarImage(Properties.Resources.youtube_logo_512, StatusBarImageSize);
			tsbYouTube.ItemClick += (sender, args) => tsbYouTube_Click(sender, EventArgs.Empty);

			spbSocial = CreateDropDownButton(L("MainForm.Toolbar.Social", "Social"), popupSocial, false, BarItemPaintStyle.Standard);
			spbSocial.Alignment = BarItemLinkAlignment.Right;
			spbSocial.Hint = L("MainForm.Toolbar.Discord.Hint", "Join the Official NMM Community Discord");
			spbSocial.ImageOptions.Image = ScaleBarImage(Properties.Resources.discord_logo_512, MainToolbarImageSize);
			spbSocial.ItemClick += (sender, args) => tsbDiscord_Click(sender, EventArgs.Empty);
			popupSocial.AddItem(tsbDiscord);
			popupSocial.AddItem(tsbYouTube);

			spbSupportNMM = CreateDropDownButton(L("MainForm.Toolbar.SupportDevelopment", "Support the devs"), popupSupportNMM, false, BarItemPaintStyle.Standard);
			spbSupportNMM.Alignment = BarItemLinkAlignment.Right;
			spbSupportNMM.ImageOptions.Image = ScaleBarImage(Properties.Resources.kofi_button, MainToolbarImageSize);
			spbSupportNMM.ItemClick += (sender, args) => spbSupportNMM_ButtonClick(sender, EventArgs.Empty);

			tsbiPatreon = new BarButtonItem(barManagerMain, L("MainForm.Toolbar.DonatePatreon", "Donate on Patreon"));
			tsbiPatreon.ImageOptions.Image = ScaleBarImage(Properties.Resources.Digital_Patreon_Logo_FieryCoral, StatusBarImageSize);
			tsbiPatreon.ItemClick += (sender, args) => tsbiPatreon_Click(sender, EventArgs.Empty);
			popupSupportNMM.AddItem(tsbiPatreon);

			tsbiKofi = new BarButtonItem(barManagerMain, L("MainForm.Toolbar.DonateKofi", "Donate on Ko-fi"));
			tsbiKofi.ImageOptions.Image = ScaleBarImage(Properties.Resources.kofi_button, StatusBarImageSize);
			tsbiKofi.ItemClick += (sender, args) => tsbiKofi_Click(sender, EventArgs.Empty);
			popupSupportNMM.AddItem(tsbiKofi);

			NmmIconProvider.Bind(spbLaunch, NmmIconAction.Launch);
			NmmIconProvider.Bind(spbProfiles, NmmIconAction.Profiles);
			NmmIconProvider.Bind(spbHelp, NmmIconAction.Help);
			NmmIconProvider.Bind(spbChangeMode, NmmIconAction.ChangeGame);
			NmmIconProvider.Bind(toolStripSplitButtonTools, NmmIconAction.Tools);
			NmmIconProvider.Bind(spbFolders, NmmIconAction.OpenFolder);
			NmmIconProvider.Bind(tsbSettings, NmmIconAction.Settings);
			NmmIconProvider.Bind(spbSupportedTools, NmmIconAction.SupportedTools);
			NmmIconProvider.Bind(_darkSoulsRepack, NmmIconAction.Sync);
			NmmIconProvider.Bind(tsbUpdate, NmmIconAction.UpdateApplication);

			// Brand imagery remains native, but still follows Text/Icon toolbar presentation.
			NmmIconProvider.BindPresentationOnly(spbSupportNMM);
			NmmIconProvider.BindPresentationOnly(spbSocial);
		}

		/// <summary>
		/// Creates a DevExpress toolbar button with an associated popup menu.
		/// </summary>
		/// <param name="caption">The button caption.</param>
		/// <param name="popupMenu">The menu displayed by the drop-down portion.</param>
		/// <param name="actAsDropDown">Whether the whole button should open the menu.</param>
		/// <param name="paintStyle">The toolbar paint style.</param>
		/// <returns>The configured bar button item.</returns>
		private BarButtonItem CreateDropDownButton(string caption, PopupMenu popupMenu, bool actAsDropDown, BarItemPaintStyle paintStyle)
		{
			return new BarButtonItem(barManagerMain, caption)
			{
				ButtonStyle = BarButtonStyle.DropDown,
				DropDownControl = popupMenu,
				ActAsDropDown = actAsDropDown,
				PaintStyle = paintStyle
			};
		}

		/// <summary>
		/// Creates the DevExpress status-bar items.
		/// </summary>
		private void InitializeStatusBarItems()
		{
			toolStripButtonOnlineStatus = new BarButtonItem(barManagerMain, L("MainForm.Status.Login", "Login"))
			{
				PaintStyle = BarItemPaintStyle.Standard
			};
			toolStripButtonOnlineStatus.ImageOptions.Image = ScaleBarImage(Properties.Resources.loggedout_flat, StatusBarImageSize);

			toolStripLabelDownloads = new BarStaticItem
			{
				Manager = barManagerMain,
				Caption = String.Empty,
				Border = BorderStyles.NoBorder
			};

			toolStripProgressBarDownloadSpeed = new DownloadProgressBarItem(barManagerMain)
			{
				Maximum = 100,
				Value = 0,
				OptionalValue = 0,
				ShowOptionalProgress = true,
				ColorFillMode = DownloadProgressBarItem.FillType.Fixed,
				Visible = false
			};

			toolStripButtonGoPremium = new BarButtonItem(barManagerMain, String.Empty) { Visibility = BarItemVisibility.Never };
			toolStripLabelLoginMessage = new BarStaticItem { Manager = barManagerMain, Border = BorderStyles.NoBorder };
			toolStripButtonRateLimit = new BarButtonItem(barManagerMain, L("MainForm.Status.RateLimit", "Rate Limit"))
			{
				PaintStyle = BarItemPaintStyle.Standard
			};
			toolStripButtonRateLimit.ImageOptions.Image = ScaleBarImage(Properties.Resources.token_info, StatusBarImageSize);
			toolStripButtonRateLimit.ItemClick += (sender, args) => ToolStripButtonRateLimitOnClick(sender, EventArgs.Empty);

			toolStripLabelBottomBarFeedback = new BarStaticItem { Manager = barManagerMain, Border = BorderStyles.NoBorder, Visibility = BarItemVisibility.Never };
			toolStripLabelBottomBarFeedbackCounter = new BarStaticItem { Manager = barManagerMain, Border = BorderStyles.NoBorder, Visibility = BarItemVisibility.Never };
			toolStripButtonLoader = new BarButtonItem(barManagerMain, L("MainForm.Status.Activity", "Activity"))
			{
				PaintStyle = BarItemPaintStyle.Standard,
				Visibility = BarItemVisibility.Never
			};
			toolStripButtonLoader.ImageOptions.Image = ScaleBarImage(Properties.Resources.round_loading, StatusBarImageSize);

			toolStripLabelPluginsCounter = new BarStaticItem
			{
				Manager = barManagerMain,
				Caption = L("MainForm.Status.PluginsSummary", "Total plugins    Active plugins"),
				Border = BorderStyles.NoBorder
			};
			toolStripLabelActivePluginsCounter = new BarStaticItem { Manager = barManagerMain, Border = BorderStyles.NoBorder };
			tlbModsCounter = new BarStaticItem
			{
				Manager = barManagerMain,
				Caption = L("MainForm.Status.ModsSummary", "Total mods    Active mods"),
				Border = BorderStyles.NoBorder
			};
			tsbSkyrimDownloads = new BarStaticItem
			{
				Manager = barManagerMain,
				Caption = L("MainForm.Status.SkyrimDownloads", "Skyrim Downloads"),
				Border = BorderStyles.NoBorder,
				Visibility = BarItemVisibility.Never
			};

			barStatus.AddItem(toolStripButtonOnlineStatus);
			barStatus.AddItem(toolStripLabelDownloads);
			barStatus.AddItem(toolStripProgressBarDownloadSpeed);
			barStatus.AddItem(toolStripButtonGoPremium);
			barStatus.AddItem(toolStripLabelLoginMessage);
			barStatus.AddItem(toolStripButtonRateLimit);
			barStatus.AddItem(toolStripLabelBottomBarFeedback);
			barStatus.AddItem(toolStripLabelBottomBarFeedbackCounter);
			barStatus.AddItem(toolStripButtonLoader);

			tlbModsCounter.Alignment = BarItemLinkAlignment.Right;
			toolStripLabelPluginsCounter.Alignment = BarItemLinkAlignment.Right;
			toolStripLabelActivePluginsCounter.Alignment = BarItemLinkAlignment.Right;
			tsbSkyrimDownloads.Alignment = BarItemLinkAlignment.Right;

			barStatus.AddItem(tlbModsCounter);
			barStatus.AddItem(toolStripLabelPluginsCounter).BeginGroup = true;
			barStatus.AddItem(toolStripLabelActivePluginsCounter);
			barStatus.AddItem(tsbSkyrimDownloads).BeginGroup = true;
		}

		/// <summary>
		/// Creates a bounded bitmap for a DevExpress bar item so large source resources cannot resize the host bar.
		/// </summary>
		/// <param name="image">The source image.</param>
		/// <param name="size">The square target size in pixels.</param>
		/// <returns>A scaled bitmap, or <c>null</c> when no source image is supplied.</returns>
		private static Image ScaleBarImage(Image image, int size)
		{
			if (image == null)
				return null;

			return new Bitmap(image, new Size(size, size));
		}

		/// <summary>
		/// Executes the currently selected default launch command.
		/// </summary>
		private void SpbLaunch_ItemClick(object sender, ItemClickEventArgs e)
		{
			Command command = _launchDefaultItem?.Tag as Command;
			command?.Execute();
		}

		/// <summary>
		/// Reloads the per-game install method into the main toolbar selector.
		/// </summary>
		private void RefreshInstallMethodSelector()
		{
			if (_installMethodSelector == null || ViewModel?.ModManagerVM == null)
				return;

			_updatingInstallMethodSelector = true;
			try
			{
				_installMethodSelector.Enabled = !ViewModel.EnvironmentInfo.Settings.IsVirtualInstallDisabled(ViewModel.GameMode.ModeId);
				_installMethodSelector.EditValue = ViewModel.ModManagerVM.PreferredInstallMethod == ModInstallMethod.Direct
					? L("MainForm.InstallMethod.Direct", "Direct")
					: L("MainForm.InstallMethod.Virtual", "Virtual");
			}
			finally
			{
				_updatingInstallMethodSelector = false;
			}
		}

		/// <summary>
		/// Persists a toolbar install-method change for the current game.
		/// </summary>
		private void InstallMethodSelector_EditValueChanged(object sender, EventArgs e)
		{
			if (_updatingInstallMethodSelector || ViewModel?.ModManagerVM == null)
				return;
			if (ViewModel.EnvironmentInfo.Settings.IsVirtualInstallDisabled(ViewModel.GameMode.ModeId))
			{
				RefreshInstallMethodSelector();
				return;
			}

			string selected = Convert.ToString(_installMethodSelector.EditValue);
			ViewModel.ModManagerVM.PreferredInstallMethod = String.Equals(selected, L("MainForm.InstallMethod.Direct", "Direct"), StringComparison.CurrentCultureIgnoreCase)
				? ModInstallMethod.Direct
				: ModInstallMethod.Virtual;
		}

		/// <summary>
		/// Executes the currently selected default profile entry when one is available.
		/// </summary>
		private void SpbProfiles_ItemClick(object sender, ItemClickEventArgs e)
		{
			if (_profileDefaultItem == null || !_profileDefaultItem.Enabled)
				return;

			HandleProfileItemClick(_profileDefaultItem);
		}

		/// <summary>
		/// Focuses the DevExpress find editor in the main toolbar.
		/// </summary>
		private void FocusMainFindEditor()
		{
			foreach (BarItemLink link in toolStripTextBoxFind.Links)
			{
				BarEditItemLink editLink = link as BarEditItemLink;
				if (editLink == null || !editLink.Visible)
					continue;

				editLink.Focus();
				return;
			}
		}

		/// <summary>
		/// Binds an existing DevExpress bar item to a command, replacing any previous binding.
		/// </summary>
		/// <param name="item">The existing bar item.</param>
		/// <param name="command">The command to bind.</param>
		private void BindExistingBarItem(BarItem item, Command command)
		{
			if (item == null)
				throw new ArgumentNullException(nameof(item));
			if (command == null)
				throw new ArgumentNullException(nameof(command));

			DevExpressBarItemCommandBinding existingBinding;
			if (_mainBarCommandBindings.TryGetValue(item, out existingBinding))
				existingBinding.Unbind();

			_mainBarCommandBindings[item] = new DevExpressBarItemCommandBinding(item, command);
		}

		/// <summary>
		/// Creates a DevExpress button bound to an NMM command.
		/// </summary>
		/// <param name="command">The command represented by the button.</param>
		/// <param name="image">An optional image that overrides a missing command image.</param>
		/// <returns>The bound DevExpress button.</returns>
		private BarButtonItem CreateCommandBarButton(Command command, Image image = null)
		{
			if (command == null)
				throw new ArgumentNullException(nameof(command));

			BarButtonItem item = new BarButtonItem(barManagerMain, command.Name)
			{
				Tag = command
			};

			BindExistingBarItem(item, command);

			if (item.ImageOptions.Image == null && image != null)
				item.ImageOptions.Image = ScaleBarImage(image, StatusBarImageSize);

			return item;
		}

		/// <summary>
		/// Creates a DevExpress command button using the shared semantic SVG family.
		/// </summary>
		private BarButtonItem CreateCommandBarButton(Command command, NmmIconAction iconAction)
		{
			BarButtonItem item = CreateCommandBarButton(command);
			NmmIconProvider.Bind(item, iconAction, command.Image);
			return item;
		}

		/// <summary>
		/// Clears and disposes transient items in a popup menu, including command bindings and nested popups.
		/// </summary>
		/// <param name="popupMenu">The popup menu whose transient items should be released.</param>
		private void ClearTransientPopupItems(PopupMenu popupMenu)
		{
			if (popupMenu == null)
				return;

			List<BarItem> items = new List<BarItem>();
			foreach (BarItemLink link in popupMenu.ItemLinks)
			{
				if (link.Item != null && !items.Contains(link.Item))
					items.Add(link.Item);
			}

			popupMenu.ClearLinks();
			foreach (BarItem item in items)
				DisposeTransientBarItem(item);
		}

		/// <summary>
		/// Releases one transient bar item and any nested popup items it owns.
		/// </summary>
		/// <param name="item">The transient item to release.</param>
		private void DisposeTransientBarItem(BarItem item)
		{
			if (item == null)
				return;

			BarSubItem subItem = item as BarSubItem;
			if (subItem != null)
			{
				List<BarItem> childItems = new List<BarItem>();
				foreach (BarItemLink childLink in subItem.ItemLinks)
				{
					if (childLink.Item != null && !childItems.Contains(childLink.Item))
						childItems.Add(childLink.Item);
				}

				subItem.ClearLinks();
				foreach (BarItem childItem in childItems)
					DisposeTransientBarItem(childItem);
			}

			BarButtonItem buttonItem = item as BarButtonItem;
			PopupMenu nestedPopup = buttonItem?.DropDownControl as PopupMenu;
			if (nestedPopup != null)
			{
				ClearTransientPopupItems(nestedPopup);
				nestedPopup.Dispose();
			}

			DevExpressBarItemCommandBinding binding;
			if (_mainBarCommandBindings != null && _mainBarCommandBindings.TryGetValue(item, out binding))
			{
				binding.Unbind();
				_mainBarCommandBindings.Remove(item);
			}

			item.Dispose();
		}

		/// <summary>
		/// Releases command and tool event subscriptions owned by the main DevExpress bars.
		/// </summary>
		private void DisposeMainBarResources()
		{
			if (_changeModeCommandsWithExecutedHandler != null)
			{
				foreach (Command command in _changeModeCommandsWithExecutedHandler)
					command.Executed -= ChangeGameModeCommand_Executed;
				_changeModeCommandsWithExecutedHandler.Clear();
			}

			foreach (ITool tool in _boundGameTools)
			{
				tool.DisplayToolView -= Tool_DisplayToolView;
				tool.CloseToolView -= Tool_CloseToolView;
			}
			_boundGameTools.Clear();

			if (_mainBarCommandBindings != null)
			{
				foreach (DevExpressBarItemCommandBinding binding in _mainBarCommandBindings.Values)
					binding.Unbind();
				_mainBarCommandBindings.Clear();
			}
		}

		/// <summary>
		/// Sets a bar item's visibility using the DevExpress visibility model.
		/// </summary>
		private static void SetBarItemVisible(BarItem item, bool visible)
		{
			if (item != null)
				item.Visibility = visible ? BarItemVisibility.Always : BarItemVisibility.Never;
		}

		/// <summary>
		/// Gets the effective font used by a DevExpress bar item.
		/// </summary>
		private Font GetBarItemFont(BarItem item)
		{
			return item?.ItemAppearance?.Normal?.Font ?? Font;
		}

		/// <summary>
		/// Applies a font style while preserving the effective bar-item font family and size.
		/// </summary>
		private void SetBarItemFontStyle(BarItem item, FontStyle style)
		{
			if (item == null)
				return;

			Font currentFont = GetBarItemFont(item);
			item.ItemAppearance.Normal.Font = new Font(currentFont, style);
			item.ItemAppearance.Normal.Options.UseFont = true;
		}

		/// <summary>
		/// Applies or clears a foreground-color override for a DevExpress bar item.
		/// </summary>
		private static void SetBarItemForeColor(BarItem item, Color color)
		{
			if (item == null)
				return;

			item.ItemAppearance.Normal.ForeColor = color;
			item.ItemAppearance.Normal.Options.UseForeColor = !color.IsEmpty;
		}

		/// <summary>
		/// Gets the current text from the DevExpress find editor.
		/// </summary>
		private string MainFindText => Convert.ToString(toolStripTextBoxFind.EditValue) ?? String.Empty;
	}
}
