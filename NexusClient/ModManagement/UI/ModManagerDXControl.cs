namespace Nexus.Client.ModManagement.UI
{
	using System;
	using System.Collections.Generic;
	using System.Collections.Specialized;
	using System.ComponentModel;
	using System.Drawing;
	using System.Drawing.Drawing2D;
	using System.Globalization;
	using System.IO;
	using System.Linq;
	using System.Text;
	using System.Windows.Forms;

	using DevExpress.XtraBars;
	using DevExpress.XtraEditors;
	using DevExpress.Utils;
	using DevExpress.Utils.Menu;
	using DevExpress.XtraEditors.Controls;
	using DevExpress.XtraEditors.Drawing;
	using ButtonEdit = DevExpress.XtraEditors.ButtonEdit;
	using TextEdit = DevExpress.XtraEditors.TextEdit;
	using DevExpress.XtraEditors.Repository;
	using DevExpress.XtraEditors.ViewInfo;
	using DevExpress.XtraGrid;
	using DevExpress.XtraGrid.Columns;
	using DevExpress.XtraGrid.Views.Grid;
	using DevExpress.XtraGrid.Views.Grid.ViewInfo;
	using DevExpress.XtraTreeList;

	using Nexus.Client.BackgroundTasks;
	using Nexus.Client.BackgroundTasks.UI;
	using Nexus.Client.Commands;
	using Nexus.Client.Commands.Generic;
	using Nexus.Client.ModManagement;
	using Nexus.Client.ModRepositories;
	using Nexus.Client.Mods;
	using Nexus.Client.UI;
	using Nexus.Client.UI.Controls;
	using Nexus.Client.Util;
	using Nexus.Client.Util.Collections;
	using Nexus.Client.Util.Localization;
	using Nexus.UI.Controls;
	using WeifenLuo.WinFormsUI.Docking;

	/// <summary>
	/// DevExpress XtraGrid-based mod list panel.
	/// Implements <see cref="IModManagerView"/> so it is a drop-in replacement for
	/// the legacy <see cref="ModManagerControl"/> inside <see cref="MainForm"/>.
	/// </summary>
	public partial class ModManagerDXControl : ManagedFontDockContent, IModManagerView
	{
		// ── fields ──────────────────────────────────────────────────────────

		private ModManagerVM _viewModel;
		private ReadOnlyObservableList<IMod> _subscribedActiveMods;
		private readonly ModGridDXControl _modGridControl;
		private readonly GridModListSurface _gridModListSurface;
		private ModCategoryTreeDXControl _modCategoryTreeControl;
		private TreeModListSurface _categoryModListSurface;
		private IModListSurface _activeModListSurface;
		private bool _flatGridCategoryDataDirty;
		private string _currentTextFilter = String.Empty;
		private bool _disableSummary;
		private bool _showUpdatesOnly;
		private ModViewMode _viewMode = ModViewMode.Default;
		private bool IsCategoryViewActive => _viewMode == ModViewMode.Category;

		// Transitional aliases keep the existing GridView-specific rendering/event code
		// stable while ownership of the default frontend moves to ModGridDXControl.
		private GridControl gridControl => _modGridControl.GridControl;
		private GridView gridView => _modGridControl.GridView;
		private bool _restoringGridLayout;
		private int _focusFirstVisibleGeneration;
		private bool _pendingCategoryFocusTopAfterInstallDateChange;
		private IMod _pendingCategoryFocusTopAfterInstallDateChangeMod;
		private bool _pendingCategoryFocusTopAfterSorting;

		// lazy-initialised flat warning-triangle icon drawn in GetWarningIcon()
		private Bitmap _warningIcon;
		private Bitmap _inlineEditIcon;
		private Bitmap _inlineAcceptIcon;
		private Bitmap _inlineCancelIcon;
		private RepositoryItemButtonEdit _renameButtonEdit;
		private RepositoryItemSpinEdit _sortNumberSpinEdit;
		private readonly ToolTip _missingArchiveToolTip;
		private Control _renameActiveEditor;
		private BarSubItem _displayOptionsButton;
		private BarButtonItem _toggleColouredCategoriesMenuItem;
		private BarButtonItem _toggleRowHighlightsMenuItem;
		private BarButtonItem _toggleActiveModsBoldMenuItem;
		private BarButtonItem _latestColumnOpensModPageMenuItem;
		private BarButtonItem _focusTopRowAfterSortingMenuItem;
		private BarButtonItem _focusTopRowAfterInstallDateChangeMenuItem;
		private IMod _renameMod;
		private string _renameOriginalName;
		private int _renameRowHandle = DevExpress.XtraGrid.GridControl.InvalidRowHandle;
		private bool _renamingModName;
		private bool _cancelRenameEdit;
		private bool _editingSortNumber;
		private IMod _sortEditMod;
		private int? _sortEditOriginalValue;
		private long _editorSessionGeneration;
		private long _sortEditSessionGeneration;
		private bool _refreshAfterRename;
		private bool _suppressNextDoubleClick;
		private bool _testingRenameButtonHit;
		private bool _missingArchiveScanQueued;
		private int _missingArchiveToolTipRowHandle = DevExpress.XtraGrid.GridControl.InvalidRowHandle;
		private bool _missingArchiveRescanRequested;
		private bool _rebindingRestoredArchive;
		private string _gridFontFamilyName = DefaultGridFontFamily;
		private float _gridFontSizePt = DefaultGridFontSizePt;
		private string _gridDensity = DefaultGridDensity;
		private bool _showColouredCategories = true;
		private bool _showRowHighlights = true;
		private bool _showActiveModsInBold;
		private bool _latestColumnOpensModPage;
		private bool _focusTopRowAfterSorting = true;
		private bool _focusTopRowAfterInstallDateChange;
		private bool _lastFindPanelVisible;
		private bool _restoringFindPanelVisibility;
		private bool _toolbarPositionLeft;
		private readonly string _categoryNodeCountFormat;
		private readonly string _modCountFormat;
		private readonly string _downloadModeCaptionFormat;
		private readonly string _downloadModeHintFormat;
		private readonly string _installedActiveStatusText;
		private readonly string _installedUnlinkedStatusText;
		private readonly string _uninstalledStatusText;
		private readonly string _directInstallMethodText;
		private readonly string _virtualInstallMethodText;
		private readonly string _missingArchiveToolTipText;
		private BarButtonItem _toolbarPositionButton;
		private BarStaticItem _toolbarSeparatorAfterDisable;
		private BarStaticItem _toolbarSeparatorAfterEndorse;
		private BarStaticItem _toolbarSeparatorAfterCategoryView;
		private PopupMenu _gridPopupMenu;
		private readonly List<ICommandBinding> _toolbarCommandBindings = new List<ICommandBinding>();
		private bool _restoringGridSort;
		private string _lastGridSortSignature = string.Empty;
		private readonly ModListPresentationState _presentationState = new ModListPresentationState();
		private Image _modInstalledDisabledIcon;
		private Image _modInstalledActiveIcon;

		// Cached resources used by hot grid paint/data callbacks.
		private Font _gridRegularFont;
		private Font _gridBoldFont;
		private Font _gridUnderlineFont;
		private Font _gridBoldUnderlineFont;
		private Font _gridSecondaryFont;
		private Font _gridSecondaryBoldFont;
		private Font _gridHeaderFont;
		private Font _gridBadgeFont;
		private readonly List<Font> _retiredGridFonts = new List<Font>();
		private Image _endorsedYesImage;
		private Image _endorsedNoImage;
		private bool _usesLightRowPalette;
		private NmmColorPalette _colorPalette;
		private Color _latestVersionForeColor = Color.FromArgb(37, 99, 235);
		private Color _outdatedVersionForeColor = Color.FromArgb(200, 40, 40);
		private Timer _gridLayoutSaveTimer;

		private readonly Dictionary<string, Color> _categoryColorCache =
			new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, Size> _categoryTextSizeCache =
			new Dictionary<string, Size>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<int, SolidBrush> _categoryBrushCache =
			new Dictionary<int, SolidBrush>();

		/// <summary>
		/// Flat list that backs both the DevExpress grid and internal row lookups.
		/// Using a plain List&lt;IMod&gt; (not BindingList) is intentional:
		/// BindingList&lt;T&gt; subscribes to every item's INotifyPropertyChanged and then fires
		/// ListChanged on whichever thread raises the event.  When the mod installer sets
		/// a property from a background thread DevExpress detects the cross-thread call and
		/// throws InvalidOperationException.  With a plain List we push all mutations and
		/// RefreshDataSource calls through the UI thread ourselves, so DevExpress never sees
		/// a background-thread notification.
		/// </summary>
		private readonly List<IMod> _modList = new List<IMod>();

		// column field-name constants (used as column names, not as PropertyDescriptor field names)

		private const string ColModStatus = "ModStatus";
		private const string ColInstallMethod = "InstallMethod";
		private const string ColModName = "ModName";
		private const string ColSortNumber = "SortNumber";
		private const string ColVersion = "HumanReadableVersion";
		private const string ColLastKnown = "LastKnownVersion";
		private const string ColAuthor = "Author";
		private const string ColCategory = "CategoryId";
		private const string ColInstallDate = "InstallDate";
		private const string ColUninstallDate = "UninstallDate";
		private const string ColDownloadDate = "DownloadDate";
		private const string ColEndorsed = "IsEndorsed";
		private const string ColDownloadId = "DownloadId";
		private const string GridLayoutKey = "modManagerDXGrid";
		private const string GridColumnWidthsKey = GridLayoutKey + ".ColumnWidths";
		private const string GridFindPanelVisibleKey = GridLayoutKey + ".FindPanelVisible";
		private const string CategoryTreeLayoutKey = "modManagerDXCategoryTree";
		private const string CategoryTreeFindPanelVisibleKey = CategoryTreeLayoutKey + ".FindPanelVisible";
		private const string CategoryTreeCollapsedCategoriesKey = CategoryTreeLayoutKey + ".CollapsedCategories";
		private const string CategoryTreeHideDefaultNexusCategoriesKey = CategoryTreeLayoutKey + ".HideDefaultNexusCategories";
		private const string CategoryTreeShowModCountIconsKey = CategoryTreeLayoutKey + ".ShowModCountIcons";
		private const string GridSortKey = GridLayoutKey + ".Sort";
		private const string GridFontKey = GridLayoutKey + ".Font";
		private const string GridFontSizeKey = GridLayoutKey + ".FontSize";
		private const string GridDensityKey = GridLayoutKey + ".Density";
		private const string GridColouredCategoriesKey = GridLayoutKey + ".ColouredCategories";
		private const string GridRowHighlightsKey = GridLayoutKey + ".RowHighlights";
		private const string GridActiveModsBoldKey = GridLayoutKey + ".ActiveModsBold";
		private const string GridLatestColumnOpensModPageKey = GridLayoutKey + ".LatestColumnOpensModPage";
		private const string ModViewModeKey = "modManagerDX.ViewMode";
		private const string LegacyGridCategoryViewKey = GridLayoutKey + ".CategoryView";
		private const string LegacyGridCollapsedCategoriesKey = GridLayoutKey + ".CollapsedCategories";
		private const string GridFocusTopAfterSortKey = GridLayoutKey + ".FocusTopAfterSort";
		private const string GridFocusTopAfterInstallDateChangeKey = GridLayoutKey + ".FocusTopAfterInstallDateChange";
		private const string GridToolbarPositionKey = GridLayoutKey + ".ToolbarLeft";
		private const bool DefaultToolbarPositionLeft = true;
		private const bool LegacyDefaultToolbarPositionLeft = false;
		private const string DefaultGridFontFamily = "Segoe UI";
		private const float DefaultGridFontSizePt = 9f;
		private const string DefaultGridDensity = "Compact";
		private enum ColumnSizingRole
		{
			Fixed,
			Bounded,
			FlexiblePrimary,
			FlexibleSecondary,
		}

		private sealed class ColumnSizingDefinition
		{
			public string FieldName { get; }
			public ColumnSizingRole Role { get; }
			public int DefaultWidth { get; }
			public int MinimumWidth { get; }
			public int MaximumWidth { get; }
			public ColumnSizingDefinition(string fieldName, ColumnSizingRole role, int defaultWidth, int minimumWidth, int maximumWidth) { FieldName = fieldName; Role = role; DefaultWidth = defaultWidth; MinimumWidth = minimumWidth; MaximumWidth = maximumWidth; }
		}

		private static readonly ColumnSizingDefinition[] GridColumnSizingDefinitions =
		{
			new ColumnSizingDefinition(ColModStatus, ColumnSizingRole.Fixed, 58, 48, 80), new ColumnSizingDefinition(ColInstallMethod, ColumnSizingRole.Fixed, 80, 64, 100), new ColumnSizingDefinition(ColModName, ColumnSizingRole.FlexiblePrimary, 220, 100, 0), new ColumnSizingDefinition(ColSortNumber, ColumnSizingRole.Fixed, 72, 58, 100), new ColumnSizingDefinition(ColVersion, ColumnSizingRole.Fixed, 70, 60, 110), new ColumnSizingDefinition(ColLastKnown, ColumnSizingRole.Fixed, 70, 60, 110), new ColumnSizingDefinition(ColAuthor, ColumnSizingRole.Bounded, 128, 90, 240), new ColumnSizingDefinition(ColCategory, ColumnSizingRole.Bounded, 90, 80, 220), new ColumnSizingDefinition(ColInstallDate, ColumnSizingRole.Bounded, 180, 100, 0), new ColumnSizingDefinition(ColUninstallDate, ColumnSizingRole.Bounded, 180, 100, 0), new ColumnSizingDefinition(ColDownloadDate, ColumnSizingRole.Bounded, 180, 100, 0), new ColumnSizingDefinition(ColDownloadId, ColumnSizingRole.Fixed, 80, 70, 120), new ColumnSizingDefinition(ColEndorsed, ColumnSizingRole.Fixed, 70, 50, 90),
		};
		private const int ModStatusIconSize = 20;
		private const int InlineEditIconSize = 18;
		private const int GridLayoutSaveDelayMs = 400;
		private const string RenameButtonActionRename = "Rename";
		private const string RenameButtonActionAccept = "Accept";
		private const string RenameButtonActionCancel = "Cancel";
		private static readonly string[] GridFontChoices = { "Segoe UI", "Corbel", "Calibri", "Tahoma", "Verdana" };
		private static readonly string[] GridFontSizeChoices = { "8 pt", "9 pt", "10 pt", "11 pt", "12 pt" };
		private static readonly string[] GridDensityChoices = { "Compact", "Comfortable", "Spacious" };

		// ── IModManagerView events ────────────────────────────────────────────

		/// <inheritdoc/>
		public event EventHandler SetTextBoxFocus;
		/// <inheritdoc/>
		public event EventHandler ResetSearchBox;
		/// <inheritdoc/>
		public event EventHandler UpdateModsCount;
		/// <inheritdoc/>
		public event EventHandler<ModEventArgs> UninstallModFromProfiles;
		/// <inheritdoc/>
		public event EventHandler UninstalledAllMods;

		// ── constructor ──────────────────────────────────────────────────────

		public ModManagerDXControl()
		{
			_categoryNodeCountFormat = LanguageManager.GetFormat("Mods.CategoryView.GroupCount", "{0}/{1} Mods");
			_modCountFormat = LanguageManager.GetFormat("Mods.Status.Count", "Mods: {0}");
			_downloadModeCaptionFormat = LanguageManager.GetFormat("Mods.DownloadMode.Caption", "Download Mode: {0}");
			_downloadModeHintFormat = LanguageManager.GetFormat("Mods.DownloadMode.DestinationTooltip", "Nexus downloads will go to: {0}. Click to switch edition.");
			_installedActiveStatusText = LanguageManager.Get("Mods.Values.InstalledActive", "Installed/Active");
			_installedUnlinkedStatusText = LanguageManager.Get("Mods.Values.InstalledUnlinked", "Installed/Unlinked");
			_uninstalledStatusText = LanguageManager.Get("Mods.Values.Uninstalled", "Uninstalled");
			_directInstallMethodText = LanguageManager.Get("MainForm.InstallMethod.Direct", "Direct");
			_virtualInstallMethodText = LanguageManager.Get("MainForm.InstallMethod.Virtual", "Virtual");
			_missingArchiveToolTipText = LanguageManager.Get("Mods.MissingArchive.Title", "Missing Mod Archive");
			InitializeComponent();
			Disposed += ModManagerDXControl_Disposed;
			_missingArchiveToolTip = new ToolTip(components) { ShowAlways = true };
			_modGridControl = new ModGridDXControl
			{
				Dock = DockStyle.Fill
			};
			viewHost.Controls.Add(_modGridControl);
			ApplyLocalization();
			InitializePerformanceResources();
			UpdateSkinPaletteCache();
			InitializeToolbarIcons();
			ApplyToolbarActionLabels();
			Text = LanguageManager.Get("Mods.Title", "Mods");
			InitializeInlineRenameEditor();
			InitializeSortNumberEditor();
			SetupGrid();
			ConfigureLocalFileDrop(gridControl);
			_gridModListSurface = new GridModListSurface(_modGridControl, _modList, ColModName);
			_activeModListSurface = _gridModListSurface;
			_activeModListSurface.SelectionChanged += (sender, args) => SetCommandExecutableStatus();
			InitializeNewModCategoryView();
			InitializeGridDisplayOptions();
			InitializeToolbarPositionButton();
			InitializeToolbarSeparators();
			RebuildToolbarLinks();
			NmmIconProvider.BindBar(barModActions, NmmButtonPresentationScope.Mods, _toolbarPositionLeft);
			DevExpressDisplaySettingsApplier.NormalizeBarItemImages(barManagerMods, new System.Drawing.Size(16, 16));
			UpdateSwitchViewText();

			Shown += (sender, args) =>
			{
				RestoreFindPanelVisibility();
				RestoreGridDisplayMetricsAndColumnWidths();
			};
		}

		protected override void OnLoad(EventArgs e)
		{
			base.OnLoad(e);
			NmmIconProvider.BindBar(barModActions, NmmButtonPresentationScope.Mods, _toolbarPositionLeft);
			UpdateToolbarSeparators(_toolbarPositionLeft);
		}

		/// <summary>
		/// Applies the MainForm-level Aa Display selection through the existing
		/// Mod Manager font, density and cached drawing resources.
		/// </summary>
		internal void ApplyDisplaySettings(DevExpressDisplaySettings settings)
		{
			if (settings == null) return;

			SelectGridDisplay(
				settings.FontFamilyName,
				settings.FontSizePt,
				settings.Density,
				false);
			DevExpressDisplaySettingsApplier.ApplyToBarManager(barManagerMods, settings);
			NmmIconProvider.BindBar(barModActions, NmmButtonPresentationScope.Mods, _toolbarPositionLeft);
			UpdateToolbarSeparators(_toolbarPositionLeft);
			UpdateSkinPaletteCache();
			RefreshSemanticCompatibilityIcons();
			ApplyCategoryTreePresentation();
			_activeModListSurface.InvalidateRows();
		}

		// ── IModManagerView : ViewModel ──────────────────────────────────────

		/// <inheritdoc/>
		[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
		public ModManagerVM ViewModel
		{
			get => _viewModel;
			set
			{
				if (_viewModel != null)
				{
					DetachNewModCategoryTracking();
					UnhookViewModel();
					_presentationState.Detach();
				}

				_viewModel = value;

				if (_viewModel != null)
				{
					_presentationState.Attach(_viewModel);
					HookViewModel();
					RestoreGridFont();
					RestoreGridDisplayOptions();
					AttachNewModCategoryTracking();
				}
			}
		}

		// ── IModManagerView : operations ─────────────────────────────────────

		/// <inheritdoc/>
		public void DeactivateAllMods(bool forceUninstall, bool silent)
		{
			_viewModel?.DeactivateMultipleMods(_viewModel.ActiveMods, forceUninstall, silent, false);
		}

		/// <inheritdoc/>
		public void DeactivateAllMods(IList<IMod> mods, bool forceUninstall, bool silent, bool filesOnly)
		{
			if (_viewModel == null) return;
			var oclMods = new ThreadSafeObservableList<IMod>(mods);
			_viewModel.DeactivateMultipleMods(new ReadOnlyObservableList<IMod>(oclMods), forceUninstall, silent, filesOnly);
		}

		/// <inheritdoc/>
		public void DisableAllMods(bool silent)
		{
			if (_viewModel == null) return;
			var enabled = _viewModel.ActiveMods
				.Where(x => _viewModel.VirtualModActivator.ActiveModList
					.Contains(Path.GetFileName(x.Filename).ToLowerInvariant()))
				.ToList();
			if (enabled.Count > 0)
				_viewModel.DisableMultipleMods(enabled, silent);
		}

		/// <inheritdoc/>
		public void ForceListRefresh()
		{
			if (InvokeRequired) { Invoke((MethodInvoker)ForceListRefresh); return; }

			UpdateSkinPaletteCache();
			_activeModListSurface.InvalidateRows();
			_activeModListSurface.InvalidateView();
		}

		/// <inheritdoc/>
		public void ResetColumns()
		{
			if (_viewModel?.Settings != null)
			{
				_viewModel.Settings.DockPanelLayouts.Remove(GridLayoutKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridColumnWidthsKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridSortKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridColouredCategoriesKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridRowHighlightsKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridActiveModsBoldKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridLatestColumnOpensModPageKey);
				_viewModel.Settings.DockPanelLayouts.Remove(ModViewModeKey);
				_viewModel.Settings.DockPanelLayouts.Remove(LegacyGridCategoryViewKey);
				_viewModel.Settings.DockPanelLayouts.Remove(LegacyGridCollapsedCategoriesKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridFocusTopAfterSortKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridFocusTopAfterInstallDateChangeKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridToolbarPositionKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridFindPanelVisibleKey);
				_viewModel.Settings.DockPanelLayouts.Remove(CategoryTreeLayoutKey);
				_viewModel.Settings.DockPanelLayouts.Remove(CategoryTreeFindPanelVisibleKey);
				_viewModel.Settings.DockPanelLayouts.Remove(CategoryTreeCollapsedCategoriesKey);
				_viewModel.Settings.DockPanelLayouts.Remove(CategoryTreeHideDefaultNexusCategoriesKey);
				_viewModel.Settings.DockPanelLayouts.Remove(CategoryTreeShowModCountIconsKey);
				_viewModel.Settings.Save();
			}

			_restoringGridLayout = true;
			gridView.Columns.Clear();
			BuildColumns();
			gridView.ClearSorting();
			_restoringGridLayout = false;
			SetColouredCategoriesVisible(true, false);
			SetRowHighlightsVisible(true, false);
			SetActiveModsBold(false, false);
			SetLatestColumnOpensModPage(false, false);
			SetFocusTopRowAfterSorting(true, false);
			SetFocusTopRowAfterInstallDateChange(false, false);
			SetHideDefaultNexusCategories(false, false);
			SetShowCategoryModCountIcons(false, false);
			SetToolbarPosition(DefaultToolbarPositionLeft, true);
			SetModViewMode(ModViewMode.Default, false);
			ApplyDefaultColumnSizing();
			if (_categoryModListSurface != null)
			{
				_categoryModListSurface.SetMods(_modList);
				_categoryModListSurface.ExpandAllCategories();
			}
			SaveGridLayout();
		}

		/// <inheritdoc/>
		public void SetCommandExecutableStatus()
		{
			if (_viewModel == null) return;
			var mod = SelectedMod;
			if (mod != null)
			{
				bool directInstalled = _viewModel.IsInstalledDirectMod(mod);
				bool active = !directInstalled && _viewModel.VirtualModActivator.ActiveModList
					.Contains(Path.GetFileName(mod.Filename).ToLowerInvariant());
				_viewModel.DisableModCommand.CanExecute = active;
				_viewModel.ActivateModCommand.CanExecute = !directInstalled && !active;
				_viewModel.DeleteModCommand.CanExecute = true;
				_viewModel.TagModCommand.CanExecute = true;
			}
			else
			{
				_viewModel.DisableModCommand.CanExecute = false;
				_viewModel.ActivateModCommand.CanExecute = false;
				_viewModel.DeleteModCommand.CanExecute = false;
				_viewModel.TagModCommand.CanExecute = false;
			}
			UpdateToolbarState();
		}

		/// <inheritdoc/>
		public void ToggleDisabledSummary(bool disabled)
		{
			_disableSummary = disabled;
		}

		/// <inheritdoc/>
		public void FindItemWithText(string filter)
		{
			_currentTextFilter = filter ?? String.Empty;
			_activeModListSurface.ApplyTextFilter(_currentTextFilter);
		}

		/// <inheritdoc/>
		public void SetSkyrimDownloadModeFeedback()
		{
			if (_viewModel == null || !_viewModel.HasDownloadModeChoice) return;
			if (tsbSkyrimDownloads.ImageOptions.SvgImage == null && _viewModel.IsSkyrimSEGameMode)
				tsbSkyrimDownloads.ImageOptions.Image = DevExpressDisplaySettingsApplier.ResizeBarItemImage(
					_viewModel.SkyrimDownloadImage, new Size(16, 16));
			tsbSkyrimDownloads.Caption = String.Format(_downloadModeCaptionFormat, _viewModel.DownloadModeLabel);
			tsbSkyrimDownloads.Hint = String.Format(_downloadModeHintFormat, _viewModel.DownloadModeDescriptor);
		}

		// ── public helpers ───────────────────────────────────────────────────

		/// <summary>Returns the currently focused mod, or <c>null</c>.</summary>
		public IMod SelectedMod => _activeModListSurface.FocusedMod;

		/// <summary>Returns all selected mods.</summary>
		public List<IMod> SelectedMods => new List<IMod>(_activeModListSurface.SelectedMods);

		/// <summary>Focuses and selects one managed mod in the active Mods surface.</summary>
		public void FocusMod(IMod mod)
		{
			if (mod == null) return;
			_activeModListSurface.FocusMod(mod);
			_activeModListSurface.ViewControl.Focus();
		}

		// ── ViewModel wiring ─────────────────────────────────────────────────

		private void HookViewModel()
		{
			_viewModel.UpdatingCategory += VM_UpdatingCategory;
			_viewModel.UpdatingMods += VM_UpdatingMods;
			_viewModel.UpdatingCategories += VM_UpdatingCategories;
			_viewModel.TogglingAllWarning += VM_TogglingAllWarning;
			_viewModel.TogglingModUpdateChecks += VM_TogglingModUpdateChecks;
			_viewModel.ReadMeManagerSetup += VM_ReadMeManagerSetup;
			_viewModel.AddingMod += VM_AddingMod;
			_viewModel.DeletingMod += VM_DeletingMod;
			_viewModel.ActivatingMultipleMods += VM_ActivatingMultipleMods;
			_viewModel.ActivatingMod += VM_ActivatingMod;
			_viewModel.ReinstallingMod += VM_ReinstallingMod;
			_viewModel.ReinstallCompleted += VM_ReinstallCompleted;
			_viewModel.DisablingMultipleMods += VM_DisablingMultipleMods;
			_viewModel.DeletingMultipleMods += VM_DeletingMultipleMods;
			_viewModel.DeactivatingMultipleMods += VM_DeactivatingMultipleMods;
			_viewModel.AutomaticDownloading += VM_AutomaticDownloading;
			_viewModel.ChangingModActivation += VM_ChangingModActivation;
			_viewModel.TaggingMod += VM_TaggingMod;
			_viewModel.ExportFailed += VM_ExportFailed;
			_viewModel.ExportSucceeded += VM_ExportSucceeded;

			_viewModel.ManagedMods.CollectionChanged += ManagedMods_CollectionChanged;
			_viewModel.ModManager.NativeStateReinitialized += ModManager_NativeStateReinitialized;
			RebindActiveModsCollection();
			if (_viewModel.CategoryManager != null)
				_viewModel.CategoryManager.CategoriesChanged += CategoryManager_CategoriesChanged;

			_viewModel.ConfirmModFileDeletion = ConfirmModFileDeletion;
			_viewModel.ConfirmModFileOverwrite = ConfirmModFileOverwrite;
			_viewModel.ConfirmItemOverwrite = ConfirmItemOverwrite;
			_viewModel.ConfirmModUpgrade = ConfirmModUpgrade;
			_viewModel.ParentForm = this;

			_viewModel.DeleteModCommand.CanExecute = false;
			_viewModel.ActivateModCommand.CanExecute = false;
			_viewModel.DisableModCommand.CanExecute = false;
			_viewModel.TagModCommand.CanExecute = false;

			DisposeToolbarCommandBindings();
			_toolbarCommandBindings.Add(new DevExpressBarItemCommandBinding<List<IMod>>(tsbActivate, _viewModel.ActivateModCommand, GetSelectedMods));
			ConfigureDeactivateDropDown();
			_toolbarCommandBindings.Add(new DevExpressBarItemCommandBinding<IMod>(tsbTagMod, _viewModel.TagModCommand, GetSelectedMod));
			_toolbarCommandBindings.Add(new DevExpressBarItemCommandBinding<string>(exportToTextFile, _viewModel.ExportModListToFileCommand, GetExportToFileArgs));
			_toolbarCommandBindings.Add(new DevExpressBarItemCommandBinding(exportToClipboard, _viewModel.ExportModListToClipboardCommand));

			_viewModel.ExportModListToFileCommand.CanExecute = _viewModel.CanExecuteExportCommands();
			_viewModel.ExportModListToClipboardCommand.CanExecute = _viewModel.CanExecuteExportCommands();

			tsbSkyrimDownloads.Visibility = _viewModel.HasDownloadModeChoice ? BarItemVisibility.Always : BarItemVisibility.Never;
			SetSkyrimDownloadModeFeedback();

			bool usesLoadOrder = _viewModel.ModManager.GameMode.UsesModLoadOrder;
			tsb_SaveModLoadOrder.Visibility = usesLoadOrder ? BarItemVisibility.Always : BarItemVisibility.Never;
			tsb_ModUpLoadOrder.Visibility = usesLoadOrder ? BarItemVisibility.Always : BarItemVisibility.Never;
			tsb_ModDownLoadOrder.Visibility = usesLoadOrder ? BarItemVisibility.Always : BarItemVisibility.Never;

			LoadMods();
		}

		/// <summary>
		/// Detaches all DevExpress toolbar command bindings owned by the current view model.
		/// </summary>
		private void DisposeToolbarCommandBindings()
		{
			foreach (ICommandBinding binding in _toolbarCommandBindings)
				binding.Unbind();
			_toolbarCommandBindings.Clear();
		}

		private void ModManagerDXControl_Disposed(object sender, EventArgs e)
		{
			if (_viewModel == null)
				return;

			_viewModel.ModManager.NativeStateReinitialized -= ModManager_NativeStateReinitialized;
			UnbindActiveModsCollection();
		}

		private void UnhookViewModel()
		{
			DisposeToolbarCommandBindings();
			_viewModel.UpdatingCategory -= VM_UpdatingCategory;
			_viewModel.UpdatingMods -= VM_UpdatingMods;
			_viewModel.UpdatingCategories -= VM_UpdatingCategories;
			_viewModel.TogglingAllWarning -= VM_TogglingAllWarning;
			_viewModel.TogglingModUpdateChecks -= VM_TogglingModUpdateChecks;
			_viewModel.ReadMeManagerSetup -= VM_ReadMeManagerSetup;
			_viewModel.AddingMod -= VM_AddingMod;
			_viewModel.DeletingMod -= VM_DeletingMod;
			_viewModel.ActivatingMultipleMods -= VM_ActivatingMultipleMods;
			_viewModel.ActivatingMod -= VM_ActivatingMod;
			_viewModel.ReinstallingMod -= VM_ReinstallingMod;
			_viewModel.ReinstallCompleted -= VM_ReinstallCompleted;
			_viewModel.DisablingMultipleMods -= VM_DisablingMultipleMods;
			_viewModel.DeletingMultipleMods -= VM_DeletingMultipleMods;
			_viewModel.DeactivatingMultipleMods -= VM_DeactivatingMultipleMods;
			_viewModel.AutomaticDownloading -= VM_AutomaticDownloading;
			_viewModel.ChangingModActivation -= VM_ChangingModActivation;
			_viewModel.TaggingMod -= VM_TaggingMod;
			_viewModel.ExportFailed -= VM_ExportFailed;
			_viewModel.ExportSucceeded -= VM_ExportSucceeded;

			_viewModel.ManagedMods.CollectionChanged -= ManagedMods_CollectionChanged;
			_viewModel.ModManager.NativeStateReinitialized -= ModManager_NativeStateReinitialized;
			UnbindActiveModsCollection();
			if (_viewModel.CategoryManager != null)
				_viewModel.CategoryManager.CategoriesChanged -= CategoryManager_CategoriesChanged;

			foreach (IMod mod in _modList)
				mod.PropertyChanged -= Mod_PropertyChanged;
			_modList.Clear();
			_presentationState.Clear();
			_gridModListSurface.RefreshDataSource();
			_categoryModListSurface?.SetAvailableCategories(Enumerable.Empty<IModCategory>(), false);
		}

		private void LoadMods()
		{
			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			RebindRestoredManagedMods(_viewModel.ManagedMods);
			RebuildVisibleModList();
			_presentationState.ClearDerivedCaches();
			RebuildActivationStateCache();
			QueueMissingArchiveScan(); // Physical file checks already run on the worker pool.
			long snapshotMilliseconds = stopwatch.ElapsedMilliseconds;

			// With large libraries, a data-source refresh followed by layout restoration,
			// sorting and then view-mode restoration can repeatedly rebuild DevExpress
			// rows. Defer bound-row processing until the initial layout/sort is stable.
			gridView.BeginDataUpdate();
			try
			{
				_gridModListSurface.RefreshDataSource();
				_flatGridCategoryDataDirty = false;
				RestoreGridLayout();
				RestoreGridSort();
			}
			finally
			{
				gridView.EndDataUpdate();
			}
			long gridMilliseconds = stopwatch.ElapsedMilliseconds - snapshotMilliseconds;

			// Category TreeList construction remains lazy for flat-list users. A saved
			// Category View is restored once after the grid's update transaction.
			ConfigureCategoryTreeCategories();
			RestoreModViewMode();

			if (IsHandleCreated)
			{
				BeginInvoke((MethodInvoker)RestoreFindPanelVisibility);
			}

			_lastGridSortSignature = GetGridSortSignature();
			UpdateModCountLabel();

			// Profile the actual library rather than promising that all game-specific
			// constructors are nonblocking. Report only measurable slow startup work.
			if (stopwatch.ElapsedMilliseconds >= 200)
				System.Diagnostics.Trace.TraceInformation(
					"Game Discovery: Mods UI attach ({0} mods): snapshot={1}ms, grid={2}ms, remaining={3}ms, total={4}ms",
					_modList.Count, snapshotMilliseconds, gridMilliseconds,
					stopwatch.ElapsedMilliseconds - snapshotMilliseconds - gridMilliseconds,
					stopwatch.ElapsedMilliseconds);
		}

		// ── Collection / property changed ────────────────────────────────────

		/// <summary>
		/// Invalidates category-derived grid values after category definitions change.
		/// </summary>
		private void CategoryManager_CategoriesChanged(object sender, EventArgs e)
		{
			if (IsDisposed || Disposing)
				return;
			if (InvokeRequired)
			{
				Invoke(new Action<object, EventArgs>(CategoryManager_CategoriesChanged), sender, e);
				return;
			}

			_presentationState.ClearCategoryCache();
			_categoryColorCache.Clear();
			_categoryTextSizeCache.Clear();

			// Category metadata does not change the flat grid's backing collection. When
			// Category View is active, defer even the value refresh until the flat grid is
			// shown again so hidden controls do not add latency to category operations.
			if (ReferenceEquals(_activeModListSurface, _gridModListSurface))
			{
				ModGridViewState gridState = CaptureModGridViewState();
				_gridModListSurface.RefreshData();
				RestoreModGridViewState(gridState, false);
				_flatGridCategoryDataDirty = false;
			}
			else
			{
				_flatGridCategoryDataDirty = true;
			}

			ConfigureCategoryTreeCategories();
			_categoryModListSurface?.InvalidateView();
		}

		private void ManagedMods_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (InvokeRequired) { Invoke(new Action(() => ManagedMods_CollectionChanged(sender, e))); return; }

			ModGridViewState gridState = CaptureModGridViewState();
			bool membershipChanged;
			if (e.Action == NotifyCollectionChangedAction.Reset)
			{
				RebuildVisibleModList();
				_categoryModListSurface?.SetMods(_modList);
				membershipChanged = true;
			}
			else
			{
				membershipChanged = ReconcileVisibleMods(e.OldItems);
				membershipChanged |= ReconcileVisibleMods(e.NewItems);
			}

			if (e.Action == NotifyCollectionChangedAction.Reset)
				RebindRestoredManagedMods(_viewModel.ManagedMods);
			else if (e.Action == NotifyCollectionChangedAction.Add || e.Action == NotifyCollectionChangedAction.Replace)
				RebindRestoredManagedMods(CastMods(e.NewItems));

			_presentationState.ClearDerivedCaches();
			RebuildActivationStateCache();
			QueueMissingArchiveScan();
			if (membershipChanged)
				_gridModListSurface.RefreshDataSource();
			else
				_gridModListSurface.RefreshData();

			RestoreModGridViewState(gridState, gridState.FocusedMod != null && FindVisibleModIndex(gridState.FocusedMod) < 0);
			UpdateNewModTracking(e);
			UpdateModCountLabel();
			UpdateModsCount?.Invoke(this, EventArgs.Empty);
		}

		private int GetFocusedVisibleIndex()
		{
			int rowHandle = gridView.FocusedRowHandle;
			return rowHandle >= 0 ? gridView.GetVisibleIndex(rowHandle) : -1;
		}

		/// <summary>
		/// Enumerates only mod instances from a non-generic collection-change payload.
		/// </summary>
		private static IEnumerable<IMod> CastMods(System.Collections.IList items)
		{
			if (items == null) yield break;
			foreach (object item in items)
				if (item is IMod mod) yield return mod;
		}

		/// <summary>
		/// Rebuilds the visible Mods collection as physical managed archives plus installed archives not currently managed.
		/// </summary>
		private void RebuildVisibleModList()
		{
			foreach (IMod mod in _modList)
				mod.PropertyChanged -= Mod_PropertyChanged;
			_modList.Clear();

			var archivePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (IMod mod in _viewModel.ManagedMods)
				AddVisibleMod(mod, archivePaths);
			foreach (IMod mod in _viewModel.ActiveMods)
				AddVisibleMod(mod, archivePaths);
		}

		/// <summary>
		/// Adds one mod to the visible collection when its archive identity has not already been represented.
		/// </summary>
		private void AddVisibleMod(IMod mod, HashSet<string> archivePaths)
		{
			if (mod == null || String.IsNullOrEmpty(mod.Filename) || !archivePaths.Add(mod.Filename))
				return;

			mod.PropertyChanged -= Mod_PropertyChanged;
			mod.PropertyChanged += Mod_PropertyChanged;
			_modList.Add(mod);
		}

		/// <summary>
		/// Reconciles changed archive identities against the current ManagedMods/ActiveMods union.
		/// </summary>
		private bool ReconcileVisibleMods(System.Collections.IList items)
		{
			bool changed = false;
			if (items == null) return false;

			var archivePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (IMod mod in CastMods(items))
			{
				if (String.IsNullOrEmpty(mod.Filename) || !archivePaths.Add(mod.Filename))
					continue;
				changed |= ReconcileVisibleMod(mod.Filename);
			}
			return changed;
		}

		/// <summary>
		/// Reconciles one archive path, preferring a physical managed archive over its InstallLog placeholder.
		/// </summary>
		private bool ReconcileVisibleMod(string archivePath)
		{
			if (String.IsNullOrEmpty(archivePath)) return false;

			IMod managedMod = FindModByArchivePath(_viewModel.ManagedMods, archivePath);
			IMod activeMod = FindModByArchivePath(_viewModel.ActiveMods, archivePath);
			IMod desiredMod = managedMod ?? activeMod;
			int existingIndex = FindVisibleModIndex(archivePath);
			IMod existingMod = existingIndex >= 0 ? _modList[existingIndex] : null;

			if (ReferenceEquals(existingMod, desiredMod))
				return false;

			if (existingMod != null)
				existingMod.PropertyChanged -= Mod_PropertyChanged;

			if (desiredMod == null)
			{
				_modList.RemoveAt(existingIndex);
				_categoryModListSurface?.RemoveMods(new[] { existingMod });
				return true;
			}

			desiredMod.PropertyChanged -= Mod_PropertyChanged;
			desiredMod.PropertyChanged += Mod_PropertyChanged;
			if (existingIndex >= 0)
			{
				_modList[existingIndex] = desiredMod;
				if (_categoryModListSurface != null)
				{
					_categoryModListSurface.RemoveMods(new[] { existingMod });
					_categoryModListSurface.AddMods(new[] { desiredMod });
				}
			}
			else
			{
				_modList.Add(desiredMod);
				_categoryModListSurface?.AddMods(new[] { desiredMod });
			}

			return true;
		}

		/// <summary>
		/// Rebinds InstallLog entries to newly available managed archive objects with the same stable archive path.
		/// </summary>
		private void RebindRestoredManagedMods(IEnumerable<IMod> managedMods)
		{
			if (managedMods == null || _viewModel?.ModManager?.InstallationLog == null) return;

			var activeByArchivePath = new Dictionary<string, IMod>(StringComparer.OrdinalIgnoreCase);
			foreach (IMod activeMod in _viewModel.ActiveMods)
			{
				if (activeMod != null && !String.IsNullOrEmpty(activeMod.Filename))
					activeByArchivePath[activeMod.Filename] = activeMod;
			}

			var replacements = new List<KeyValuePair<IMod, IMod>>();
			foreach (IMod managedMod in managedMods)
			{
				if (managedMod == null || String.IsNullOrEmpty(managedMod.Filename)) continue;

				IMod activeMod;
				if (activeByArchivePath.TryGetValue(managedMod.Filename, out activeMod) && !ReferenceEquals(activeMod, managedMod))
					replacements.Add(new KeyValuePair<IMod, IMod>(activeMod, managedMod));
			}

			if (replacements.Count == 0) return;

			_rebindingRestoredArchive = true;
			try
			{
				foreach (KeyValuePair<IMod, IMod> replacement in replacements)
					_viewModel.ModManager.InstallationLog.ReplaceActiveMod(replacement.Key, replacement.Value);
			}
			finally
			{
				_rebindingRestoredArchive = false;
			}
		}

		/// <summary>
		/// Finds a mod by its case-insensitive archive path.
		/// </summary>
		private static IMod FindModByArchivePath(IEnumerable<IMod> mods, string archivePath)
		{
			if (mods == null || String.IsNullOrEmpty(archivePath)) return null;
			return mods.FirstOrDefault(mod => mod != null && String.Equals(mod.Filename, archivePath, StringComparison.OrdinalIgnoreCase));
		}

		/// <summary>
		/// Finds the visible-row index for a mod using stable archive identity.
		/// </summary>
		private int FindVisibleModIndex(IMod mod)
		{
			return mod == null ? -1 : FindVisibleModIndex(mod.Filename);
		}

		/// <summary>
		/// Finds the visible-row index for a case-insensitive archive path.
		/// </summary>
		private int FindVisibleModIndex(string archivePath)
		{
			if (String.IsNullOrEmpty(archivePath)) return -1;
			for (int i = 0; i < _modList.Count; i++)
			{
				IMod mod = _modList[i];
				if (mod != null && String.Equals(mod.Filename, archivePath, StringComparison.OrdinalIgnoreCase))
					return i;
			}
			return -1;
		}

		/// <summary>
		/// Captures stable mod identities and viewport anchors before the flat grid data source is refreshed.
		/// </summary>
		private ModGridViewState CaptureModGridViewState()
		{
			int topVisibleIndex = Math.Max(0, gridView.TopRowIndex);
			int topRowHandle = gridView.RowCount > 0
				? gridView.GetVisibleRowHandle(Math.Min(topVisibleIndex, gridView.RowCount - 1))
				: DevExpress.XtraGrid.GridControl.InvalidRowHandle;

			return new ModGridViewState
			{
				FocusedMod = SelectedMod,
				SelectedMods = SelectedMods,
				FocusedVisibleIndex = GetFocusedVisibleIndex(),
				TopMod = GetModForRowHandle(topRowHandle),
				TopVisibleIndex = topVisibleIndex
			};
		}

		/// <summary>
		/// Restores flat-grid selection, focus and viewport after a collection refresh.
		/// </summary>
		private void RestoreModGridViewState(ModGridViewState state, bool restoreFocusByVisibleIndex)
		{
			if (state == null || _gridModListSurface.IsAutoFilterEditing)
				return;

			bool wasRestoring = _restoringGridLayout;
			_restoringGridLayout = true;
			try
			{
				// Selection is restored by mod identity because row handles and visible indexes
				// are not stable across RefreshDataSource() calls.
				gridView.ClearSelection();
				if (state.SelectedMods != null)
				{
					foreach (IMod selectedMod in state.SelectedMods)
					{
						int selectedRowHandle = GetModRowHandle(selectedMod);
						if (selectedRowHandle >= 0)
							gridView.SelectRow(selectedRowHandle);
					}
				}

				// When the focused mod was removed, fall back to its former visual position so
				// delete/uninstall operations do not unexpectedly jump to the top of the list.
				int focusedRowHandle = restoreFocusByVisibleIndex
					? GetNearestVisibleDataRowHandle(state.FocusedVisibleIndex)
					: GetModRowHandle(state.FocusedMod);

				if (focusedRowHandle < 0 && state.FocusedMod != null)
					focusedRowHandle = GetNearestVisibleDataRowHandle(state.FocusedVisibleIndex);

				if (focusedRowHandle >= 0)
				{
					gridView.FocusedRowHandle = focusedRowHandle;
					if (!gridView.IsRowSelected(focusedRowHandle))
						gridView.SelectRow(focusedRowHandle);
				}

				RestoreModGridViewport(state);
			}
			finally
			{
				_restoringGridLayout = wasRestoring;
			}
		}

		/// <summary>
		/// Restores the flat-grid viewport and keeps focus at the same visual row after a sorted value moves the focused mod.
		/// </summary>
		private void RestoreModGridVisualPosition(ModGridViewState state)
		{
			if (state == null || gridView.RowCount <= 0 || _gridModListSurface.IsAutoFilterEditing)
				return;

			bool wasRestoring = _restoringGridLayout;
			_restoringGridLayout = true;
			try
			{
				int focusedRowHandle = GetNearestVisibleDataRowHandle(state.FocusedVisibleIndex);
				gridView.ClearSelection();
				if (focusedRowHandle >= 0)
				{
					gridView.FocusedRowHandle = focusedRowHandle;
					gridView.SelectRow(focusedRowHandle);
				}

				gridView.TopRowIndex = Math.Max(0, Math.Min(state.TopVisibleIndex, gridView.RowCount - 1));
			}
			finally
			{
				_restoringGridLayout = wasRestoring;
			}
		}

		/// <summary>
		/// Restores the flat-grid top row using a surviving mod identity with an index fallback.
		/// </summary>
		private void RestoreModGridViewport(ModGridViewState state)
		{
			if (gridView.RowCount <= 0)
				return;

			int topRowHandle = GetModRowHandle(state.TopMod);
			int topVisibleIndex = topRowHandle >= 0 ? gridView.GetVisibleIndex(topRowHandle) : -1;

			gridView.TopRowIndex = topVisibleIndex >= 0
				? topVisibleIndex
				: Math.Max(0, Math.Min(state.TopVisibleIndex, gridView.RowCount - 1));
		}

		/// <summary>
		/// Resolves a flat-grid data row handle to its backing mod.
		/// </summary>
		private IMod GetModForRowHandle(int rowHandle)
		{
			if (rowHandle < 0)
				return null;

			int sourceIndex = gridView.GetDataSourceRowIndex(rowHandle);
			return sourceIndex >= 0 && sourceIndex < _modList.Count ? _modList[sourceIndex] : null;
		}

		/// <summary>
		/// Resolves a mod to its current flat-grid row handle.
		/// </summary>
		private int GetModRowHandle(IMod mod)
		{
			if (mod == null)
				return DevExpress.XtraGrid.GridControl.InvalidRowHandle;

			int sourceIndex = _modList.IndexOf(mod);
			if (sourceIndex < 0)
				sourceIndex = FindVisibleModIndex(mod);
			return sourceIndex >= 0
				? gridView.GetRowHandle(sourceIndex)
				: DevExpress.XtraGrid.GridControl.InvalidRowHandle;
		}

		/// <summary>
		/// Finds the nearest valid data row to a previous visible index after collection membership changes.
		/// </summary>
		private int GetNearestVisibleDataRowHandle(int preferredVisibleIndex)
		{
			if (gridView.RowCount <= 0)
				return DevExpress.XtraGrid.GridControl.InvalidRowHandle;

			int start = Math.Max(0, Math.Min(preferredVisibleIndex, gridView.RowCount - 1));
			for (int visibleIndex = start; visibleIndex < gridView.RowCount; visibleIndex++)
			{
				int rowHandle = gridView.GetVisibleRowHandle(visibleIndex);
				if (gridView.IsDataRow(rowHandle))
					return rowHandle;
			}

			for (int visibleIndex = start - 1; visibleIndex >= 0; visibleIndex--)
			{
				int rowHandle = gridView.GetVisibleRowHandle(visibleIndex);
				if (gridView.IsDataRow(rowHandle))
					return rowHandle;
			}

			return DevExpress.XtraGrid.GridControl.InvalidRowHandle;
		}

		/// <summary>Moves the UI subscription to the current ActiveMods collection after native authority reload.</summary>
		private void RebindActiveModsCollection()
		{
			ReadOnlyObservableList<IMod> current = _viewModel?.ActiveMods;
			if (ReferenceEquals(current, _subscribedActiveMods))
				return;

			if (_subscribedActiveMods != null)
				_subscribedActiveMods.CollectionChanged -= ActiveMods_CollectionChanged;
			_subscribedActiveMods = current;
			if (_subscribedActiveMods != null)
				_subscribedActiveMods.CollectionChanged += ActiveMods_CollectionChanged;
		}

		/// <summary>Detaches the UI from whichever ActiveMods instance it actually subscribed to.</summary>
		private void UnbindActiveModsCollection()
		{
			if (_subscribedActiveMods != null)
				_subscribedActiveMods.CollectionChanged -= ActiveMods_CollectionChanged;
			_subscribedActiveMods = null;
		}

		private void ModManager_NativeStateReinitialized(object sender, EventArgs e)
		{
			// Rebind synchronously: the native operation may mutate the replacement collection as soon as this event returns.
			RebindActiveModsCollection();

			if (IsDisposed || Disposing || !IsHandleCreated)
				return;

			Action refresh = () =>
			{
				if (_viewModel == null || IsDisposed || Disposing)
					return;
				ActiveMods_CollectionChanged(_subscribedActiveMods, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
			};
			if (InvokeRequired)
				BeginInvoke(refresh);
			else
				refresh();
		}

		private void ActiveMods_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (InvokeRequired) { Invoke(new Action(() => ActiveMods_CollectionChanged(sender, e))); return; }
			if (_rebindingRestoredArchive) return;

			ModGridViewState gridState = CaptureModGridViewState();
			bool membershipChanged;
			if (e.Action == NotifyCollectionChangedAction.Reset)
			{
				RebuildVisibleModList();
				_categoryModListSurface?.SetMods(_modList);
				membershipChanged = true;
			}
			else
			{
				membershipChanged = ReconcileVisibleMods(e.OldItems);
				membershipChanged |= ReconcileVisibleMods(e.NewItems);
			}

			RebuildActivationStateCache();
			QueueMissingArchiveScan();
			if (membershipChanged)
				_gridModListSurface.RefreshDataSource();
			else
				_gridModListSurface.RefreshData();
			_gridModListSurface.InvalidateRows();
			_categoryModListSurface?.RefreshData();
			RestoreModGridViewState(gridState, gridState.FocusedMod != null && FindVisibleModIndex(gridState.FocusedMod) < 0);
			SetCommandExecutableStatus();
			UpdateModCountLabel();
			UpdateModsCount?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Reads cached supplemental uninstall history without opening the archive.</summary>
		private DateTime? GetModUninstallDate(IMod mod)
		{
			return ModUninstallHistory.GetDate(_viewModel?.ModManager?.GameMode?.GameModeEnvironmentInfo?.InstallInfoDirectory, mod);
		}

		/// <summary>Refreshes the new date in both mod views after a successful uninstall.</summary>
		private void ModUninstallHistory_Changed(IMod mod)
		{
			if (IsDisposed || Disposing || !IsHandleCreated) return;
			if (InvokeRequired)
			{
				BeginInvoke(new Action<IMod>(ModUninstallHistory_Changed), mod);
				return;
			}
			if (_modList.Contains(mod))
				Mod_PropertyChanged(mod, new PropertyChangedEventArgs(ColUninstallDate));
		}

		private void Mod_PropertyChanged(object sender, PropertyChangedEventArgs e)
		{
			if (InvokeRequired) { Invoke(new Action(() => Mod_PropertyChanged(sender, e))); return; }
			bool focusTopAfterSortedPropertyChange = ShouldFocusTopAfterSortedPropertyChange(e.PropertyName);
			if (sender is IMod mod)
			{
				bool preserveFocusedVisualPosition = ShouldPreserveFocusedVisualPosition(mod, e.PropertyName);
				_presentationState.InvalidateMod(mod);

				if (preserveFocusedVisualPosition && ReferenceEquals(_activeModListSurface, _gridModListSurface))
				{
					ModGridViewState gridState = CaptureModGridViewState();
					_gridModListSurface.RefreshData();
					RestoreModGridVisualPosition(gridState);
				}
				else
				{
					_gridModListSurface.RefreshMod(mod, e.PropertyName);
				}

				_categoryModListSurface?.RefreshMod(mod, e.PropertyName);
			}

			if (focusTopAfterSortedPropertyChange)
				RequestCategoryAwareFocusAfterInstallDateChange(sender as IMod);
		}

		/// <summary>
		/// Determines whether the active flat grid should preserve the focused install-date row at its previous visual position.
		/// </summary>
		private bool ShouldPreserveFocusedVisualPosition(IMod mod, string propertyName)
		{
			if (!ReferenceEquals(_activeModListSurface, _gridModListSurface) ||
				_focusTopRowAfterInstallDateChange ||
				mod == null ||
				!string.Equals(propertyName, ColInstallDate, StringComparison.Ordinal) ||
				!ReferenceEquals(SelectedMod, mod))
			{
				return false;
			}

			List<IMod> selectedMods = SelectedMods;
			return selectedMods.Count == 1 &&
				ReferenceEquals(selectedMods[0], mod) &&
				IsGridSortedByColumn(ColInstallDate);
		}

		private bool ShouldFocusTopAfterSortedPropertyChange(string propertyName)
		{
			if (!_focusTopRowAfterInstallDateChange ||
				!string.Equals(propertyName, ColInstallDate, StringComparison.Ordinal))
				return false;

			if (ReferenceEquals(_activeModListSurface, _categoryModListSurface))
				return _categoryModListSurface != null && _categoryModListSurface.IsPrimarySortColumn(ModCategoryTreeColumns.InstallDate);

			return IsGridPrimarySortColumn(ColInstallDate);
		}

		private bool IsGridPrimarySortColumn(string fieldName)
		{
			return gridView.SortInfo.Count > 0 &&
				gridView.SortInfo[0].Column != null &&
				string.Equals(gridView.SortInfo[0].Column.FieldName, fieldName, StringComparison.Ordinal);
		}

		private bool IsGridSortedByColumn(string fieldName)
		{
			foreach (GridColumnSortInfo sortInfo in gridView.SortInfo)
			{
				if (sortInfo.Column != null && string.Equals(sortInfo.Column.FieldName, fieldName, StringComparison.Ordinal))
					return true;
			}
			return false;
		}

		private void QueueFocusFirstVisibleDataRow()
		{
			if (IsDisposed || !IsHandleCreated) return;

			int generation = ++_focusFirstVisibleGeneration;
			IModListSurface expectedSurface = _activeModListSurface;
			BeginInvoke(new MethodInvoker(() => FocusFirstVisibleDataRow(generation, expectedSurface)));
		}

		/// <summary>
		/// Requests install-date navigation without interrupting an active Category View editor or its deferred reconciliation.
		/// </summary>
		private void RequestCategoryAwareFocusAfterInstallDateChange(IMod mod)
		{
			if (!ReferenceEquals(_activeModListSurface, _categoryModListSurface))
			{
				QueueFocusFirstVisibleDataRow();
				return;
			}

			if (mod == null || !_modList.Contains(mod))
				return;

			if (ShouldDeferCategoryAutomaticNavigation())
			{
				_pendingCategoryFocusTopAfterInstallDateChange = true;
				_pendingCategoryFocusTopAfterInstallDateChangeMod = mod;
				return;
			}
			QueueFocusCategoryInstallDateMod(mod);
		}

		/// <summary>
		/// Queues Category View navigation to the mod whose install date changed.
		/// </summary>
		private void QueueFocusCategoryInstallDateMod(IMod mod)
		{
			if (IsDisposed || !IsHandleCreated || mod == null) return;

			int generation = ++_focusFirstVisibleGeneration;
			IModListSurface expectedSurface = _activeModListSurface;
			BeginInvoke(new MethodInvoker(() => FocusCategoryInstallDateMod(generation, expectedSurface, mod)));
		}

		/// <summary>
		/// Reveals and focuses the changed mod in Category View after revalidating the install-date option.
		/// </summary>
		private void FocusCategoryInstallDateMod(int generation, IModListSurface expectedSurface, IMod mod)
		{
			if (IsDisposed || generation != _focusFirstVisibleGeneration ||
				!ReferenceEquals(expectedSurface, _activeModListSurface) ||
				!ReferenceEquals(_activeModListSurface, _categoryModListSurface) ||
				mod == null || !_modList.Contains(mod) ||
				!ShouldFocusTopAfterSortedPropertyChange(ColInstallDate))
			{
				return;
			}

			_categoryModListSurface?.FocusMod(mod);
		}

		/// <summary>
		/// Requests post-sort navigation without interrupting an active Category View editor or its deferred reconciliation.
		/// </summary>
		private void RequestCategoryAwareFocusAfterSorting()
		{
			if (ShouldDeferCategoryAutomaticNavigation())
			{
				_pendingCategoryFocusTopAfterSorting = true;
				return;
			}
			QueueFocusFirstVisibleDataRow();
		}

		/// <summary>
		/// Gets whether Category View automatic navigation must wait for editor reconciliation.
		/// </summary>
		private bool ShouldDeferCategoryAutomaticNavigation()
		{
			return ReferenceEquals(_activeModListSurface, _categoryModListSurface) &&
				((_modCategoryTreeControl != null && _modCategoryTreeControl.HasActiveEditor) ||
				 (_categoryModListSurface != null && _categoryModListSurface.HasPendingDeferredUpdates));
		}

		/// <summary>
		/// Revalidates automatic Category View navigation only after the editor and all deferred surface work have settled.
		/// </summary>
		private void CategoryModListSurface_EditReconciliationCompleted(object sender, EventArgs e)
		{
			if (!_pendingCategoryFocusTopAfterInstallDateChange && !_pendingCategoryFocusTopAfterSorting)
				return;
			if (!ReferenceEquals(_activeModListSurface, _categoryModListSurface))
			{
				_pendingCategoryFocusTopAfterInstallDateChange = false;
				_pendingCategoryFocusTopAfterInstallDateChangeMod = null;
				_pendingCategoryFocusTopAfterSorting = false;
				return;
			}
			if (ShouldDeferCategoryAutomaticNavigation())
				return;

			IMod installDateMod = _pendingCategoryFocusTopAfterInstallDateChangeMod;
			bool shouldFocusInstallDateMod =
				_pendingCategoryFocusTopAfterInstallDateChange &&
				installDateMod != null && _modList.Contains(installDateMod) &&
				ShouldFocusTopAfterSortedPropertyChange(ColInstallDate);
			bool shouldFocusAfterSorting =
				_pendingCategoryFocusTopAfterSorting && _focusTopRowAfterSorting &&
				!_restoringGridLayout && !_restoringGridSort;
			_pendingCategoryFocusTopAfterInstallDateChange = false;
			_pendingCategoryFocusTopAfterInstallDateChangeMod = null;
			_pendingCategoryFocusTopAfterSorting = false;

			if (shouldFocusInstallDateMod)
				QueueFocusCategoryInstallDateMod(installDateMod);
			else if (shouldFocusAfterSorting)
				QueueFocusFirstVisibleDataRow();
		}

		/// <summary>
		/// Handles a genuine Category View sort change and coordinates optional navigation with editor deferral.
		/// </summary>
		private void ModCategoryTree_SortingCompleted(object sender, EventArgs e)
		{
			if (_focusTopRowAfterSorting && !_restoringGridLayout && !_restoringGridSort &&
				ReferenceEquals(_activeModListSurface, _categoryModListSurface))
			{
				RequestCategoryAwareFocusAfterSorting();
			}
		}

		/// <summary>
		/// Invalidates automatic navigation queued before a newer user navigation decision.
		/// </summary>
		private void InvalidateQueuedFocusFirstVisibleDataRow()
		{
			unchecked { _focusFirstVisibleGeneration++; }
			_pendingCategoryFocusTopAfterInstallDateChange = false;
			_pendingCategoryFocusTopAfterInstallDateChangeMod = null;
			_pendingCategoryFocusTopAfterSorting = false;
		}

		private void FocusFirstVisibleDataRow(int generation, IModListSurface expectedSurface)
		{
			if (IsDisposed || generation != _focusFirstVisibleGeneration ||
				!ReferenceEquals(expectedSurface, _activeModListSurface) ||
				(ReferenceEquals(_activeModListSurface, _gridModListSurface) && _gridModListSurface.IsAutoFilterEditing))
			{
				return;
			}

			if (ReferenceEquals(_activeModListSurface, _categoryModListSurface))
			{
				_categoryModListSurface?.FocusFirstVisibleMod();
				return;
			}

			if (gridView == null || gridView.RowCount <= 0) return;
			int rowHandle = GetFirstVisibleDataRowHandle();
			if (rowHandle >= 0)
				FocusGridRow(rowHandle);
		}

		// ── Grid setup ───────────────────────────────────────────────────────

		/// <summary>
		/// Applies the embedded SVG toolbar assets to the DevExpress mod actions.
		/// </summary>
		private void InitializeToolbarIcons()
		{
			NmmIconProvider.Bind(tsbAddMod, NmmIconAction.Add);
			NmmIconProvider.Bind(addModToolStripMenuItem, NmmIconAction.AddFile);
			NmmIconProvider.Bind(addModFromURLToolStripMenuItem, NmmIconAction.AddUrl);
			NmmIconProvider.Bind(tsbActivate, NmmIconAction.InstallEnable);
			NmmIconProvider.Bind(tsbDeactivate, NmmIconAction.Disable);
			NmmIconProvider.Bind(tsb_SaveModLoadOrder, NmmIconAction.Save);
			NmmIconProvider.Bind(tsb_ModUpLoadOrder, NmmIconAction.MoveUp);
			NmmIconProvider.Bind(tsb_ModDownLoadOrder, NmmIconAction.MoveDown);
			NmmIconProvider.Bind(tsbTagMod, NmmIconAction.GetModInfo);
			NmmIconProvider.Bind(tsbModOnlineChecks, NmmIconAction.CheckUpdates);
			NmmIconProvider.Bind(checkForModUpdateWithinTheLastDayToolStripMenuItem, NmmIconAction.CheckUpdates);
			NmmIconProvider.Bind(withinTheLastDayToolStripMenuItem, NmmIconAction.CheckUpdates);
			NmmIconProvider.Bind(withinTheLastWeekToolStripMenuItem, NmmIconAction.CheckUpdates);
			NmmIconProvider.Bind(withinTheLastMonthToolStripMenuItem, NmmIconAction.CheckUpdates);
			NmmIconProvider.Bind(fullModUpdates, NmmIconAction.FullUpdateCheck);
			NmmIconProvider.Bind(checkFileDownloadId, NmmIconAction.Repair);
			NmmIconProvider.Bind(checkMissingDownloadId, NmmIconAction.Repair);
			NmmIconProvider.Bind(tsbToggleEndorse, NmmIconAction.Endorse);
			NmmIconProvider.Bind(tsbResetCategories, NmmIconAction.Categories);
			NmmIconProvider.Bind(addNewCategory, NmmIconAction.Add);
			NmmIconProvider.Bind(collapseAllCategories, NmmIconAction.Collapse);
			NmmIconProvider.Bind(expandAllCategories, NmmIconAction.Expand);
			NmmIconProvider.Bind(updateNexusAndCustomCategories, NmmIconAction.Sync);
			NmmIconProvider.Bind(resetDefaultCategories, NmmIconAction.UpdateResetCategories);
			NmmIconProvider.Bind(resetUnassignedToDefaultCategories, NmmIconAction.ResetUnassigned);
			NmmIconProvider.Bind(resetModsCategory, NmmIconAction.ResetAll);
			NmmIconProvider.Bind(removeAllCategories, NmmIconAction.RemoveAll);
			NmmIconProvider.Bind(toggleHiddenCategories, NmmIconAction.Filter);
			NmmIconProvider.Bind(tsbSwitchView, NmmIconAction.SwitchView);
			NmmIconProvider.Bind(tsbExportModList, NmmIconAction.Export);
			NmmIconProvider.Bind(exportToTextFile, NmmIconAction.Export);
			NmmIconProvider.Bind(exportToClipboard, NmmIconAction.Copy);
			NmmIconProvider.Bind(tsbShowUpdatesOnly, NmmIconAction.Filter);
			NmmIconProvider.Bind(tsbSkyrimDownloads, NmmIconAction.DownloadMode);
		}

		private void ApplyLocalization()
		{
			barModActions.Text = LanguageManager.Get("Mods.Toolbar.Title", "Mod Actions");
			tsbAddMod.Caption = LanguageManager.Get("Mods.Actions.Add.Name", "Add Mod");
			tsbAddMod.Hint = LanguageManager.Get("Mods.Actions.Add.Tooltip", "Add a mod from a file");
			addModToolStripMenuItem.Caption = LanguageManager.Get("Mods.Actions.AddFromFile.Name", "Add Mod from File");
			addModFromURLToolStripMenuItem.Caption = LanguageManager.Get("Mods.Actions.AddFromUrl.Name", "Add Mod from URL");
			tsbActivate.Caption = LanguageManager.Get("Mods.Actions.InstallEnable.ToolbarName", "Install / Enable");
			tsbActivate.Hint = LanguageManager.Get("Mods.Actions.InstallEnable.Tooltip", "Install / enable the selected mod(s)");
			tsbDeactivate.Caption = LanguageManager.Get("Mods.Actions.Disable.Name", "Disable Mod");
			tsbDeactivate.Hint = LanguageManager.Get("Mods.Actions.Disable.Tooltip", "Disable the selected mod(s)");
			tsb_SaveModLoadOrder.Caption = LanguageManager.Get("Mods.Actions.SaveLoadOrder.Name", "Save mod load order");
			tsb_SaveModLoadOrder.Hint = LanguageManager.Get("Mods.Actions.SaveLoadOrder.Tooltip", "Save the current mod load order");
			tsb_ModUpLoadOrder.Caption = LanguageManager.Get("Mods.Actions.MoveUp.Name", "Move mod up");
			tsb_ModUpLoadOrder.Hint = LanguageManager.Get("Mods.Actions.MoveUp.Tooltip", "Moves mod up in the load order");
			tsb_ModDownLoadOrder.Caption = LanguageManager.Get("Mods.Actions.MoveDown.Name", "Move mod down");
			tsb_ModDownLoadOrder.Hint = LanguageManager.Get("Mods.Actions.MoveDown.Tooltip", "Moves mod down in the load order");
			tsbTagMod.Caption = LanguageManager.Get("Mods.Actions.GetInfo.Name", "Get Mod Info");
			tsbTagMod.Hint = LanguageManager.Get("Mods.Actions.GetInfo.Tooltip", "Get missing mod info");
			tsbModOnlineChecks.Caption = LanguageManager.Get("Mods.Actions.Updates.Name", "Updates");
			tsbModOnlineChecks.Hint = LanguageManager.Get("Mods.Actions.Updates.Tooltip", "Check for mod updates");
			checkForModUpdateWithinTheLastDayToolStripMenuItem.Caption = LanguageManager.Get("Mods.UpdateChecks.Interval.Name", "Check for Mod Updates Interval ...");
			withinTheLastDayToolStripMenuItem.Caption = LanguageManager.Get("Mods.UpdateChecks.LastDay.Name", "...within the last day");
			withinTheLastWeekToolStripMenuItem.Caption = LanguageManager.Get("Mods.UpdateChecks.LastWeek.Name", "...within the last week");
			withinTheLastMonthToolStripMenuItem.Caption = LanguageManager.Get("Mods.UpdateChecks.LastMonth.Name", "...within the last month");
			fullModUpdates.Caption = LanguageManager.Get("Mods.UpdateChecks.Full.Name", "...full (warning: uses more API requests!)");
			checkFileDownloadId.Caption = LanguageManager.Get("Mods.UpdateChecks.FixDownloadIds.Name", "Fix download IDs and Check for mod updates");
			checkMissingDownloadId.Caption = LanguageManager.Get("Mods.UpdateChecks.MissingDownloadIds.Name", "Just check for missing download IDs");
			tsbToggleEndorse.Caption = LanguageManager.Get("Mods.Actions.Endorse.Name", "Endorse");
			tsbToggleEndorse.Hint = LanguageManager.Get("Mods.Actions.Endorse.Tooltip", "Toggle mod endorsement");
			tsbResetCategories.Caption = LanguageManager.Get("Mods.Categories.Menu.Name", "Categories");
			tsbResetCategories.Hint = LanguageManager.Get("Mods.Categories.Menu.Tooltip", "Manage mod categories");
			addNewCategory.Caption = LanguageManager.Get("Mods.Categories.Add.Name", "Categories: add new category");
			collapseAllCategories.Caption = LanguageManager.Get("Mods.Categories.CollapseAll.FullName", "Categories: collapse all categories");
			expandAllCategories.Caption = LanguageManager.Get("Mods.Categories.ExpandAll.FullName", "Categories: expand all categories");
			updateNexusAndCustomCategories.Caption = LanguageManager.Get("Mods.Categories.UpdateNexusCustom.FullName", "Categories: Update Nexus and custom categories");
			resetDefaultCategories.Caption = LanguageManager.Get("Mods.Categories.ResetNexusDefaults.FullName", "Categories: Update and reset to Nexus site defaults");
			resetUnassignedToDefaultCategories.Caption = LanguageManager.Get("Mods.Categories.ResetUnassigned.FullName", "Categories: reset Unassigned mods to Nexus site defaults");
			resetModsCategory.Caption = LanguageManager.Get("Mods.Categories.ResetAllUnassigned.FullName", "Categories: reset all mods to unassigned");
			removeAllCategories.Caption = LanguageManager.Get("Mods.Categories.RemoveAll.FullName", "Categories: remove all categories");
			toggleHiddenCategories.Caption = LanguageManager.Get("Mods.Categories.ToggleHidden.FullName", "Categories: show empty categories");
			tsbSwitchView.Caption = LanguageManager.Get("Mods.CategoryView.SwitchCategory.Name", "Switch to Category View");
			tsbSwitchView.Hint = LanguageManager.Get("Mods.CategoryView.Switch.Tooltip", "Switches the Mod Manager views");
			tsbExportModList.Caption = LanguageManager.Get("Common.Action.Export", "Export");
			tsbExportModList.Hint = LanguageManager.Get("Mods.Actions.Export.Tooltip", "Export the current mod list");
			exportToTextFile.Caption = LanguageManager.Get("Common.Action.TextFile", "Text file");
			exportToClipboard.Caption = LanguageManager.Get("Common.Action.CopyToClipboard", "Copy to clipboard");
			tsbShowUpdatesOnly.Caption = LanguageManager.Get("Mods.Actions.UpdatesOnly.Name", "Updates Only");
			tsbShowUpdatesOnly.Hint = LanguageManager.Get("Mods.Actions.UpdatesOnly.Tooltip", "Toggles filtering the mod list showing only mods requiring an update");
			tsbSkyrimDownloads.Caption = LanguageManager.Get("Mods.DownloadMode.Name", "Download Mode");
			toolStripLabelModCount.Caption = String.Format(_modCountFormat, 0);
		}

		/// <summary>
		/// Restores the canonical action captions after command bindings update the toolbar.
		/// </summary>
		private void ApplyToolbarActionLabels()
		{
			tsbDeactivate.Caption = LanguageManager.Get("Mods.Actions.Disable.Name", "Disable Mod");
			tsbTagMod.Caption = LanguageManager.Get("Mods.Actions.GetInfo.Name", "Get Mod Info");
		}

		private void InitializePerformanceResources()
		{
			ModUninstallHistory.Changed += ModUninstallHistory_Changed;

			_gridLayoutSaveTimer = new Timer(components)
			{
				Interval = GridLayoutSaveDelayMs
			};
			_gridLayoutSaveTimer.Tick += GridLayoutSaveTimer_Tick;
		}

		private void UpdateSkinPaletteCache()
		{
			bool darkSurface = DevExpressDisplaySettingsApplier.IsDarkSkinSurface();
			_usesLightRowPalette = !darkSurface;
			_colorPalette = NmmColorPalette.Resolve(NmmIconProvider.CurrentColorProfile, darkSurface);
			_latestVersionForeColor = _colorPalette.ModLatestVersionForeColor;
			_outdatedVersionForeColor = _colorPalette.ModOutdatedVersionForeColor;
			_categoryColorCache.Clear();
			foreach (SolidBrush brush in _categoryBrushCache.Values)
				brush.Dispose();
			_categoryBrushCache.Clear();
		}

		/// <summary>
		/// Creates the DevExpress grid-display menu that controls mod-list visual options.
		/// </summary>
		private void InitializeGridDisplayOptions()
		{
			_displayOptionsButton = new BarSubItem(barManagerMods, LanguageManager.Get("Mods.GridOptions.Title", "View Options"))
			{
				Alignment = BarItemLinkAlignment.Right,
				Hint = LanguageManager.Get("Mods.GridOptions.Tooltip", "Mod view display options")
			};

			_toggleColouredCategoriesMenuItem = CreateCheckedDisplayOption(LanguageManager.Get("Mods.GridOptions.ColouredCategories.Option", "Toggle Coloured Categories"), _showColouredCategories,
				(sender, args) => SetColouredCategoriesVisible(_toggleColouredCategoriesMenuItem.Down, true));
			_toggleRowHighlightsMenuItem = CreateCheckedDisplayOption(LanguageManager.Get("Mods.GridOptions.RowHighlights.Option", "Toggle Row Highlights"), _showRowHighlights,
				(sender, args) => SetRowHighlightsVisible(_toggleRowHighlightsMenuItem.Down, true));
			_toggleActiveModsBoldMenuItem = CreateCheckedDisplayOption(LanguageManager.Get("Mods.GridOptions.ActiveBold.Option", "Show Active Mods in Bold"), _showActiveModsInBold,
				(sender, args) => SetActiveModsBold(_toggleActiveModsBoldMenuItem.Down, true));
			_latestColumnOpensModPageMenuItem = CreateCheckedDisplayOption(LanguageManager.Get("Mods.GridOptions.LatestColumnOpensModPage.Option", "Latest Column Opens Mod Page"), _latestColumnOpensModPage,
				(sender, args) => SetLatestColumnOpensModPage(_latestColumnOpensModPageMenuItem.Down, true));
			_focusTopRowAfterSortingMenuItem = CreateCheckedDisplayOption(LanguageManager.Get("Mods.GridOptions.FocusTopAfterSort.Option", "Focus top row after sorting"), _focusTopRowAfterSorting,
				(sender, args) => SetFocusTopRowAfterSorting(_focusTopRowAfterSortingMenuItem.Down, true));
			_focusTopRowAfterInstallDateChangeMenuItem = CreateCheckedDisplayOption(LanguageManager.Get("Mods.GridOptions.FocusTopAfterInstallDateChange.Option", "Focus top row after install date changes"), _focusTopRowAfterInstallDateChange,
				(sender, args) => SetFocusTopRowAfterInstallDateChange(_focusTopRowAfterInstallDateChangeMenuItem.Down, true));

			_displayOptionsButton.AddItem(_toggleColouredCategoriesMenuItem);
			_displayOptionsButton.AddItem(_toggleRowHighlightsMenuItem);
			_displayOptionsButton.AddItem(_toggleActiveModsBoldMenuItem);
			_displayOptionsButton.AddItem(_latestColumnOpensModPageMenuItem).BeginGroup = true;
			_displayOptionsButton.AddItem(_focusTopRowAfterSortingMenuItem).BeginGroup = true;
			_displayOptionsButton.AddItem(_focusTopRowAfterInstallDateChangeMenuItem);
			NmmIconProvider.Bind(_displayOptionsButton, NmmIconAction.Settings);
		}

		/// <summary>
		/// Creates one checkable DevExpress item for the grid-display menu.
		/// </summary>
		/// <param name="caption">The menu caption.</param>
		/// <param name="isChecked">The initial checked state.</param>
		/// <param name="handler">The action invoked after the item is toggled.</param>
		/// <returns>The configured checkable bar item.</returns>
		private BarButtonItem CreateCheckedDisplayOption(string caption, bool isChecked, ItemClickEventHandler handler)
		{
			var item = new BarButtonItem(barManagerMods, caption)
			{
				ButtonStyle = BarButtonStyle.Check,
				Down = isChecked
			};
			item.ItemClick += handler;
			return item;
		}

		private void RestoreGridDisplayOptions()
		{
			SetColouredCategoriesVisible(ReadGridDisplayOption(GridColouredCategoriesKey, true), false);
			SetRowHighlightsVisible(ReadGridDisplayOption(GridRowHighlightsKey, true), false);
			SetActiveModsBold(ReadGridDisplayOption(GridActiveModsBoldKey, false), false);
			SetLatestColumnOpensModPage(ReadGridDisplayOption(GridLatestColumnOpensModPageKey, false), false);
			SetFocusTopRowAfterSorting(ReadGridDisplayOption(GridFocusTopAfterSortKey, true), false);
			SetFocusTopRowAfterInstallDateChange(ReadGridDisplayOption(GridFocusTopAfterInstallDateChangeKey, false), false);
			SetHideDefaultNexusCategories(ReadGridDisplayOption(CategoryTreeHideDefaultNexusCategoriesKey, false), false);
			SetShowCategoryModCountIcons(ReadGridDisplayOption(CategoryTreeShowModCountIconsKey, false), false);
			SetToolbarPosition(RestoreToolbarPosition(), false);
		}

		/// <summary>
		/// Restores the Mods toolbar position while migrating the old implicit Top default.
		/// Existing DevExpress Mods users without an explicit toolbar setting keep Top;
		/// first-time users of the new Mods UI receive the canonical Left default.
		/// </summary>
		private bool RestoreToolbarPosition()
		{
			if (_viewModel?.Settings?.DockPanelLayouts == null)
				return DefaultToolbarPositionLeft;

			string persistedValue;
			bool persistedLeft;
			if (_viewModel.Settings.DockPanelLayouts.TryGetValue(GridToolbarPositionKey, out persistedValue) &&
				Boolean.TryParse(persistedValue, out persistedLeft))
			{
				return persistedLeft;
			}

			// Toolbar position used to default to Top without writing a setting. Detect an
			// already-used DX Mods UI by any of its persisted keys so an application update
			// does not silently move that user's toolbar. With no prior DX Mods state, this
			// is a first-use profile and should receive the new Left default.
			bool hasExistingModsUiState = _viewModel.Settings.DockPanelLayouts.Keys.Any(key =>
				!String.Equals(key, GridToolbarPositionKey, StringComparison.Ordinal) &&
				key.StartsWith("modManagerDX", StringComparison.Ordinal));
			bool toolbarLeft = hasExistingModsUiState
				? LegacyDefaultToolbarPositionLeft
				: DefaultToolbarPositionLeft;

			// Persist the resolved migration result once. From this point onward the position
			// is an explicit user/profile choice and is never affected by default changes.
			_viewModel.Settings.DockPanelLayouts[GridToolbarPositionKey] = toolbarLeft.ToString();
			_viewModel.Settings.Save();
			return toolbarLeft;
		}

		private bool ReadGridDisplayOption(string key, bool defaultValue)
		{
			if (_viewModel?.Settings?.DockPanelLayouts.ContainsKey(key) != true)
				return defaultValue;

			bool value;
			return bool.TryParse(_viewModel.Settings.DockPanelLayouts[key], out value) ? value : defaultValue;
		}

		private void SetColouredCategoriesVisible(bool visible, bool save)
		{
			_showColouredCategories = visible;
			if (_toggleColouredCategoriesMenuItem != null)
				_toggleColouredCategoriesMenuItem.Down = visible;

			RefreshGridDisplayStyles();
			SaveGridDisplayOption(GridColouredCategoriesKey, visible, save);
		}

		private void SetRowHighlightsVisible(bool visible, bool save)
		{
			_showRowHighlights = visible;
			if (_toggleRowHighlightsMenuItem != null)
				_toggleRowHighlightsMenuItem.Down = visible;

			RefreshGridDisplayStyles();
			SaveGridDisplayOption(GridRowHighlightsKey, visible, save);
		}

		private void SetActiveModsBold(bool visible, bool save)
		{
			_showActiveModsInBold = visible;
			if (_toggleActiveModsBoldMenuItem != null)
				_toggleActiveModsBoldMenuItem.Down = visible;

			RefreshGridDisplayStyles();
			SaveGridDisplayOption(GridActiveModsBoldKey, visible, save);
		}

		private void SetLatestColumnOpensModPage(bool enabled, bool save)
		{
			_latestColumnOpensModPage = enabled;
			if (_latestColumnOpensModPageMenuItem != null)
				_latestColumnOpensModPageMenuItem.Down = enabled;

			SaveGridDisplayOption(GridLatestColumnOpensModPageKey, enabled, save);
		}

		private void RefreshGridDisplayStyles()
		{
			if (gridView == null || gridControl == null || gridControl.IsDisposed)
				return;

			gridView.RefreshData();
			gridView.InvalidateRows();
			gridView.Invalidate();
			gridControl.Refresh();
		}

		private void SaveGridDisplayOption(string key, bool value, bool save)
		{
			if (!save || _viewModel?.Settings == null)
				return;

			_viewModel.Settings.DockPanelLayouts[key] = value.ToString();
			_viewModel.Settings.Save();
		}

		private void RestoreGridFont()
		{
			string fontName = DefaultGridFontFamily;
			float fontSize = DefaultGridFontSizePt;
			string density = DefaultGridDensity;

			if (_viewModel?.Settings?.DockPanelLayouts.ContainsKey(GridFontKey) == true)
				fontName = _viewModel.Settings.DockPanelLayouts[GridFontKey];
			if (_viewModel?.Settings?.DockPanelLayouts.ContainsKey(GridFontSizeKey) == true)
				fontSize = ParseGridFontSize(_viewModel.Settings.DockPanelLayouts[GridFontSizeKey]);
			if (_viewModel?.Settings?.DockPanelLayouts.ContainsKey(GridDensityKey) == true)
				density = ResolveGridDensity(_viewModel.Settings.DockPanelLayouts[GridDensityKey]);

			SelectGridDisplay(fontName, fontSize, density, false);
		}

		private void ResetGridDisplaySettings()
		{
			SelectGridDisplay(DefaultGridFontFamily, DefaultGridFontSizePt, DefaultGridDensity, true);
		}

		private void SelectGridDisplay(string fontName, float fontSize, string density, bool save)
		{
			string resolvedFontName = ResolveGridFontFamily(fontName);
			float resolvedFontSize = ResolveGridFontSize(fontSize);
			string resolvedDensity = ResolveGridDensity(density);
			bool fontChanged = _gridRegularFont == null ||
				!String.Equals(_gridFontFamilyName, resolvedFontName, StringComparison.OrdinalIgnoreCase) ||
				Math.Abs(_gridFontSizePt - resolvedFontSize) > 0.01f;

			_gridFontFamilyName = resolvedFontName;
			_gridFontSizePt = resolvedFontSize;
			_gridDensity = resolvedDensity;

			if (fontChanged)
			{
				ApplyGridFont(resolvedFontName);
			}
			else
			{
				// A skin refresh reapplies the same display settings. Update density
				// metrics without replacing fonts that DevExpress still references.
				gridView.RowHeight = GetGridRowHeight(_gridDensity, _gridFontSizePt);
				gridView.LayoutChanged();
				EnsureDateColumnsFitScaledContent();
				gridView.InvalidateRows();
			}

			if (save && _viewModel?.Settings != null)
			{
				_viewModel.Settings.DockPanelLayouts[GridFontKey] = resolvedFontName;
				_viewModel.Settings.DockPanelLayouts[GridFontSizeKey] = FormatGridFontSize(resolvedFontSize);
				_viewModel.Settings.DockPanelLayouts[GridDensityKey] = resolvedDensity;
				_viewModel.Settings.Save();
			}
		}

		private static string FormatGridFontSize(float fontSize)
		{
			return ((int)Math.Round(ResolveGridFontSize(fontSize))).ToString() + " pt";
		}

		private static float ParseGridFontSize(string fontSizeText)
		{
			if (string.IsNullOrWhiteSpace(fontSizeText))
				return DefaultGridFontSizePt;

			string digits = new string(fontSizeText.Where(char.IsDigit).ToArray());
			int fontSize;
			return int.TryParse(digits, out fontSize) ? ResolveGridFontSize(fontSize) : DefaultGridFontSizePt;
		}

		private static float ResolveGridFontSize(float fontSize)
		{
			if (fontSize < 8f) return 8f;
			if (fontSize > 12f) return 12f;
			return (float)Math.Round(fontSize);
		}

		private static string ResolveGridDensity(string density)
		{
			foreach (string choice in GridDensityChoices)
			{
				if (choice.Equals(density, StringComparison.OrdinalIgnoreCase))
					return choice;
			}

			return DefaultGridDensity;
		}

		private static int GetGridRowHeight(string density, float fontSize)
		{
			int baseHeight = (int)Math.Round(fontSize * 2.55f);
			if (string.Equals(density, "Comfortable", StringComparison.OrdinalIgnoreCase)) return baseHeight + 4;
			if (string.Equals(density, "Spacious", StringComparison.OrdinalIgnoreCase)) return baseHeight + 8;
			return baseHeight;
		}

		private static int GetGridColumnHeaderHeight(string density, float fontSize)
		{
			return GetGridRowHeight(density, fontSize) + 2;
		}

		private static float GetSecondaryGridFontSize(float fontSize)
		{
			return Math.Max(8f, fontSize - 0.75f);
		}

		private static float GetBadgeGridFontSize(float fontSize)
		{
			return Math.Max(7.5f, fontSize - 1f);
		}

		private static string ResolveGridFontFamily(string fontName)
		{
			if (string.IsNullOrWhiteSpace(fontName))
				return DefaultGridFontFamily;

			if (fontName.Equals("Aptos", StringComparison.OrdinalIgnoreCase))
				fontName = "Corbel";

			foreach (FontFamily family in FontFamily.Families)
			{
				if (family.Name.Equals(fontName, StringComparison.OrdinalIgnoreCase))
					return family.Name;
			}

			return DefaultGridFontFamily;
		}

		private void ApplyGridFont(string fontName)
		{
			if (gridControl == null || gridView == null)
				return;

			_gridFontFamilyName = ResolveGridFontFamily(fontName);

			Font newRegularFont = new Font(
				_gridFontFamilyName,
				_gridFontSizePt,
				FontStyle.Regular,
				GraphicsUnit.Point);
			Font newBoldFont = new Font(
				_gridFontFamilyName,
				_gridFontSizePt,
				FontStyle.Bold,
				GraphicsUnit.Point);
			Font newUnderlineFont = new Font(
				_gridFontFamilyName,
				_gridFontSizePt,
				FontStyle.Underline,
				GraphicsUnit.Point);
			Font newBoldUnderlineFont = new Font(
				_gridFontFamilyName,
				_gridFontSizePt,
				FontStyle.Bold | FontStyle.Underline,
				GraphicsUnit.Point);
			Font newSecondaryFont = new Font(
				_gridFontFamilyName,
				GetSecondaryGridFontSize(_gridFontSizePt),
				FontStyle.Regular,
				GraphicsUnit.Point);
			Font newSecondaryBoldFont = new Font(
				_gridFontFamilyName,
				GetSecondaryGridFontSize(_gridFontSizePt),
				FontStyle.Bold,
				GraphicsUnit.Point);
			Font newHeaderFont = new Font(
				_gridFontFamilyName,
				_gridFontSizePt,
				FontStyle.Regular,
				GraphicsUnit.Point);
			Font newBadgeFont = new Font(
				_gridFontFamilyName,
				GetBadgeGridFontSize(_gridFontSizePt),
				FontStyle.Regular,
				GraphicsUnit.Point);
			Font oldRegularFont = _gridRegularFont;
			Font oldBoldFont = _gridBoldFont;
			Font oldUnderlineFont = _gridUnderlineFont;
			Font oldBoldUnderlineFont = _gridBoldUnderlineFont;
			Font oldSecondaryFont = _gridSecondaryFont;
			Font oldSecondaryBoldFont = _gridSecondaryBoldFont;
			Font oldHeaderFont = _gridHeaderFont;
			Font oldBadgeFont = _gridBadgeFont;

			_gridRegularFont = newRegularFont;
			_gridBoldFont = newBoldFont;
			_gridUnderlineFont = newUnderlineFont;
			_gridBoldUnderlineFont = newBoldUnderlineFont;
			_gridSecondaryFont = newSecondaryFont;
			_gridSecondaryBoldFont = newSecondaryBoldFont;
			_gridHeaderFont = newHeaderFont;
			_gridBadgeFont = newBadgeFont;

			_categoryTextSizeCache.Clear();

			gridControl.Font = _gridRegularFont;
			gridView.RowHeight = GetGridRowHeight(_gridDensity, _gridFontSizePt);
			gridView.ColumnPanelRowHeight = -1;
			gridView.Appearance.Row.Font = _gridRegularFont;
			gridView.Appearance.EvenRow.Font = _gridRegularFont;
			gridView.Appearance.OddRow.Font = _gridRegularFont;
			gridView.Appearance.FocusedRow.Font = _gridRegularFont;
			gridView.Appearance.SelectedRow.Font = _gridRegularFont;
			gridView.Appearance.HideSelectionRow.Font = _gridRegularFont;
			gridView.Appearance.HeaderPanel.Font = _gridHeaderFont;
			gridView.Appearance.FilterPanel.Font = _gridRegularFont;

			gridView.LayoutChanged();
			EnsureDateColumnsFitScaledContent();
			gridView.InvalidateRows();

			// Appearance objects and in-place editors can keep using the old fonts
			// until the control is disposed, especially across a skin transition.
			Font[] retiredFonts =
			{
				oldRegularFont,
				oldBoldFont,
				oldUnderlineFont,
				oldBoldUnderlineFont,
				oldSecondaryFont,
				oldSecondaryBoldFont,
				oldHeaderFont,
				oldBadgeFont
			};

			foreach (Font retiredFont in retiredFonts)
			{
				if (retiredFont != null)
					_retiredGridFonts.Add(retiredFont);
			}
		}

		private static void DisposeFont(Font font)
		{
			if (font != null)
				font.Dispose();
		}

		private void SetupGrid()
		{
			// Use unbound mode so we supply cell values via CustomUnboundColumnData.
			// This avoids the issue where BindingList<IMod> (interface type) prevents
			// DevExpress from resolving property descriptors on the concrete mod type.
			gridView.OptionsView.ShowGroupPanel = false;
			gridView.OptionsView.ShowIndicator = false;
			gridView.OptionsView.ShowVerticalLines = DefaultBoolean.False;
			gridView.OptionsView.EnableAppearanceEvenRow = true;
			gridView.OptionsView.EnableAppearanceOddRow = true;

			// Editing is enabled only so explicit mod renames can use a native cell editor.
			gridView.OptionsBehavior.Editable = true;
			gridView.OptionsBehavior.ReadOnly = false;
			gridView.OptionsBehavior.EditorShowMode = EditorShowMode.Click;
			gridView.OptionsSelection.MultiSelect = true;
			gridView.OptionsSelection.MultiSelectMode = GridMultiSelectMode.RowSelect;
			gridView.OptionsSelection.EnableAppearanceFocusedCell = false;
			// The focused row is also the most recently selected row. Disabling its appearance hides
			// selection on uninstalled mods because they do not receive a custom installed-state colour.
			gridView.OptionsSelection.EnableAppearanceFocusedRow = true;
			gridView.OptionsCustomization.AllowColumnMoving = true;
			gridView.OptionsCustomization.AllowColumnResizing = true;
			gridView.OptionsCustomization.AllowSort = true;
			gridView.OptionsFind.AlwaysVisible = false;
			gridView.OptionsView.BestFitMaxRowCount = 50;
			gridView.OptionsView.ColumnAutoWidth = false;
			gridView.OptionsView.ShowColumnHeaders = true;
			DevExpressGridLayoutPersistence.ConfigureSessionOnlyFilters(gridView);
			gridView.OptionsView.ShowAutoFilterRow = true;
			gridView.OptionsView.ShowButtonMode = DevExpress.XtraGrid.Views.Base.ShowButtonModeEnum.ShowForFocusedRow;

			gridControl.DataSource = _modList;

			gridView.Columns.Clear();
			BuildColumns();
			ApplyAutoFilterDefaults();
			ApplyDateSortDefaults();

			_lastFindPanelVisible = gridView.IsFindPanelVisible;
			gridView.Layout += GridView_Layout;
			gridView.CustomUnboundColumnData += GridView_CustomUnboundColumnData;
			gridView.ShowingEditor += GridView_ShowingEditor;
			gridView.ShownEditor += GridView_ShownEditor;
			gridView.HiddenEditor += GridView_HiddenEditor;
			gridView.RowCellStyle += GridView_RowCellStyle;
			gridView.RowCellClick += GridView_RowCellClick;
			gridView.MouseDown += GridView_MouseDown;
			gridControl.MouseMove += GridControl_MouseMove;
			gridControl.MouseLeave += GridControl_MouseLeave;
			gridView.DoubleClick += GridView_DoubleClick;
			gridView.KeyDown += GridView_KeyDown;
			gridView.PopupMenuShowing += gridView_PopupMenuShowing;
			gridView.CustomDrawCell += GridView_CustomDrawCell;
			gridView.CustomDrawColumnHeader += GridView_CustomDrawColumnHeader;
			gridView.CustomColumnSort += GridView_CustomColumnSort;
			gridView.ColumnWidthChanged += (s, e) => QueueGridLayoutSave();
			gridView.ColumnPositionChanged += (s, e) => QueueGridLayoutSave();
			gridView.EndSorting += GridView_EndSorting;
		}

		private void GridView_Layout(object sender, EventArgs e)
		{
			if (_restoringGridLayout ||
				_restoringFindPanelVisibility ||
				_viewModel?.Settings == null)
			{
				return;
			}

			bool visible = gridView.IsFindPanelVisible;

			if (visible == _lastFindPanelVisible)
				return;

			_lastFindPanelVisible = visible;

			_viewModel.Settings.DockPanelLayouts[
				GridFindPanelVisibleKey] = visible.ToString();

			_viewModel.Settings.Save();
		}

		private void RestoreFindPanelVisibility()
		{
			if (_viewModel?.Settings == null)
				return;

			bool visible = gridView.IsFindPanelVisible;

			if (_viewModel.Settings.DockPanelLayouts.ContainsKey(
					GridFindPanelVisibleKey))
			{
				bool persistedVisibility;

				if (Boolean.TryParse(
						_viewModel.Settings.DockPanelLayouts[
							GridFindPanelVisibleKey],
						out persistedVisibility))
				{
					visible = persistedVisibility;
				}
			}

			_restoringFindPanelVisibility = true;

			try
			{
				// Never allow the serialized grid layout to make it permanently
				// visible and prevent the user's Hide action from taking effect.
				gridView.OptionsFind.AlwaysVisible = false;

				if (visible)
					gridView.ShowFindPanel();
				else
					gridView.HideFindPanel();

				_lastFindPanelVisible = visible;
			}
			finally
			{
				_restoringFindPanelVisibility = false;
			}
		}

		private void BuildColumns()
		{
			AddCol(ColModStatus, LanguageManager.Get("Common.Column.Status", "Status"), HorzAlignment.Center, true);
			AddCol(ColInstallMethod, LanguageManager.Get("Mods.Columns.InstallMethod.Header", "METHOD"), HorzAlignment.Center, true);
			GridColumn modNameCol = AddCol(ColModName, LanguageManager.Get("Mods.Columns.ModName.Header", "MOD NAME"), HorzAlignment.Default, true);
			GridColumn sortNumberCol = AddCol(ColSortNumber, LanguageManager.Get("Mods.Columns.SortNumber.Header", "SORT"), HorzAlignment.Center, true);
			ConfigureSortNumberColumn(sortNumberCol);
			AddCol(ColVersion, LanguageManager.Get("Mods.Columns.Version.Header", "VERSION"), HorzAlignment.Center, false);
			AddCol(ColLastKnown, LanguageManager.Get("Mods.Columns.Latest.Header", "LATEST"), HorzAlignment.Center, false);
			AddCol(ColAuthor, LanguageManager.Get("Mods.Columns.Author.Header", "AUTHOR"), HorzAlignment.Default, false);
			AddCol(ColCategory, LanguageManager.Get("Mods.Columns.Category.Header", "CATEGORY"), HorzAlignment.Default, false);
			AddCol(ColInstallDate, LanguageManager.Get("Mods.Columns.InstallDate.Header", "INSTALL DATE"), HorzAlignment.Center, false);
			AddCol(ColUninstallDate, LanguageManager.Get("Mods.Columns.UninstallDate.Header", "UNINSTALL DATE"), HorzAlignment.Center, false);
			AddCol(ColDownloadDate, LanguageManager.Get("Mods.Columns.DownloadDate.Header", "DOWNLOAD DATE"), HorzAlignment.Center, false);
			AddCol(ColDownloadId, LanguageManager.Get("Mods.Columns.DownloadId.Header", "DOWNLOAD ID"), HorzAlignment.Center, false);
			ConfigureModNameRenameColumn(modNameCol);
			ConfigureEndorsementColumn(AddCol(ColEndorsed, LanguageManager.Get("Mods.Columns.Endorsed.Header", "ENDORSED"), HorzAlignment.Center, false));
		}
		private GridColumn AddCol(string field, string caption, HorzAlignment align, bool pin)
		{
			ColumnSizingDefinition sizing = GetColumnSizingDefinition(field); GridColumn col = new GridColumn { FieldName = field, Caption = caption, Width = sizing.DefaultWidth, Fixed = pin ? FixedStyle.Left : FixedStyle.None, UnboundType = field == ColUninstallDate ? DevExpress.Data.UnboundColumnType.DateTime : DevExpress.Data.UnboundColumnType.String, OptionsColumn = { AllowEdit = false, AllowSort = DefaultBoolean.True, ReadOnly = true, FixedWidth = false }, AppearanceHeader = { TextOptions = { HAlignment = align } }, AppearanceCell = { TextOptions = { HAlignment = align } }, }; ApplyColumnSizingDefinition(col, sizing); if (field == ColInstallDate || field == ColUninstallDate || field == ColDownloadDate) col.SortMode = DevExpress.XtraGrid.ColumnSortMode.Custom; ApplyAutoFilterDefaults(col); gridView.Columns.Add(col); col.Visible = true; col.VisibleIndex = gridView.Columns.Count - 1; return col;
		}

		private void ConfigureModNameRenameColumn(GridColumn column)
		{
			if (column == null) return;
			column.ColumnEdit = _renameButtonEdit;
			column.OptionsColumn.AllowEdit = true;
			column.OptionsColumn.ReadOnly = false;
		}
		/// <summary>
		/// Configures the flat-grid Sort column as an editable nullable signed integer with custom sorting.
		/// </summary>
		private void ConfigureSortNumberColumn(GridColumn column)
		{
			if (column == null) return;
			column.UnboundType = DevExpress.Data.UnboundColumnType.Integer;
			column.ColumnEdit = _sortNumberSpinEdit;
			column.OptionsColumn.AllowEdit = true;
			column.OptionsColumn.ReadOnly = false;
			column.SortMode = DevExpress.XtraGrid.ColumnSortMode.Custom;
			column.OptionsFilter.AutoFilterCondition = AutoFilterCondition.Equals;
		}

		/// <summary>
		/// Restores non-layout editing and custom-sort invariants after a persisted grid layout is loaded.
		/// </summary>
		private void EnsureGridColumnInvariants()
		{
			if (gridView.Columns[ColUninstallDate] == null)
				AddCol(ColUninstallDate, LanguageManager.Get("Mods.Columns.UninstallDate.Header", "UNINSTALL DATE"), HorzAlignment.Center, false);
			ConfigureModNameRenameColumn(gridView.Columns[ColModName]);
			ConfigureSortNumberColumn(gridView.Columns[ColSortNumber]);
			ConfigureEndorsementColumn(gridView.Columns[ColEndorsed]);
		}

		/// <summary>Restores semantic endorsement filtering independently of the icon painted in each cell.</summary>
		private void ConfigureEndorsementColumn(GridColumn column)
		{
			if (column == null) return;
			column.ColumnEdit = null;
			column.UnboundType = DevExpress.Data.UnboundColumnType.String;
			column.FilterMode = DevExpress.XtraGrid.ColumnFilterMode.Value;
			column.OptionsFilter.AutoFilterCondition = AutoFilterCondition.Equals;
			column.OptionsFilter.AllowAutoFilter = true;
		}

		private void ApplyAutoFilterDefaults()
		{
			foreach (GridColumn col in gridView.Columns)
				ApplyAutoFilterDefaults(col);
		}

		private void ApplyDateSortDefaults()
		{
			GridColumn installDateColumn = gridView.Columns[ColInstallDate];
			if (installDateColumn != null)
				installDateColumn.SortMode = DevExpress.XtraGrid.ColumnSortMode.Custom;

			GridColumn uninstallDateColumn = gridView.Columns[ColUninstallDate];
			if (uninstallDateColumn != null)
			{
				uninstallDateColumn.UnboundType = DevExpress.Data.UnboundColumnType.DateTime;
				uninstallDateColumn.SortMode = DevExpress.XtraGrid.ColumnSortMode.Custom;
				uninstallDateColumn.DisplayFormat.FormatType = DevExpress.Utils.FormatType.DateTime;
				uninstallDateColumn.DisplayFormat.FormatString = "g";
			}

			GridColumn downloadDateColumn = gridView.Columns[ColDownloadDate];
			if (downloadDateColumn != null)
				downloadDateColumn.SortMode = DevExpress.XtraGrid.ColumnSortMode.Custom;
		}

		private void ApplyAutoFilterDefaults(GridColumn col)
		{
			if (col == null || col.FieldName == ColEndorsed) return;
			col.OptionsFilter.AutoFilterCondition = col.FieldName == ColSortNumber
				? AutoFilterCondition.Equals
				: AutoFilterCondition.Contains;
			col.OptionsFilter.AllowFilterModeChanging = DefaultBoolean.True;
		}

		private void GridView_CustomUnboundColumnData(object sender, DevExpress.XtraGrid.Views.Base.CustomColumnDataEventArgs e)
		{
			if (e.IsSetData && e.Column.FieldName == ColModName)
			{
				CommitInlineRenameValue(e.ListSourceRowIndex, e.Value);
				return;
			}
			if (e.IsSetData && e.Column.FieldName == ColSortNumber)
			{
				CommitSortNumberValue(e.Value);
				return;
			}

			if (!e.IsGetData) return;
			int idx = e.ListSourceRowIndex;
			if (idx < 0 || idx >= _modList.Count) return;
			IMod mod = _modList[idx];
			switch (e.Column.FieldName)
			{
				case ColModStatus: e.Value = GetModStatusText(mod); break;
				case ColInstallMethod: e.Value = GetModInstallMethodText(mod); break;
				case ColModName: e.Value = mod.ModName; break;
				case ColSortNumber: e.Value = _viewModel?.GetModSortNumber(mod); break;
				case ColVersion: e.Value = mod.HumanReadableVersion; break;
				case ColLastKnown: e.Value = mod.LastKnownVersion; break;
				case ColAuthor: e.Value = mod.Author; break;
				case ColInstallDate: e.Value = mod.InstallDate; break;
				case ColUninstallDate: e.Value = GetModUninstallDate(mod); break;
				case ColDownloadDate: e.Value = mod.DownloadDate; break;
				case ColDownloadId: e.Value = mod.DownloadId; break;
				case ColCategory:
					e.Value = GetCachedCategoryName(mod);
					break;
				case ColEndorsed:
					e.Value = ModEndorsementPresentation.GetText(mod.IsEndorsed);
					break;
			}
		}

		/// <summary>
		/// Gets the localized cached install-method label shown for an installed mod.
		/// </summary>
		private string GetModInstallMethodText(IMod mod)
		{
			ModInstallMethod? installMethod = _presentationState.GetModInstallMethod(mod);
			if (!installMethod.HasValue)
				return String.Empty;

			switch (installMethod.Value)
			{
				case ModInstallMethod.Direct:
					return _directInstallMethodText;
				case ModInstallMethod.Virtual:
					return _virtualInstallMethodText;
				default:
					return String.Empty;
			}
		}

		private string GetCachedCategoryName(IMod mod)
		{
			return _presentationState.GetCategoryName(mod);
		}

		// ── Grid event handlers ──────────────────────────────────────────────

		private void RebuildActivationStateCache()
		{
			_presentationState.RebuildActivationState();
		}

		private bool IsModActive(IMod mod)
		{
			return _presentationState.IsModActive(mod);
		}

		private bool IsModInstalled(IMod mod)
		{
			return _presentationState.IsModInstalled(mod);
		}

		private ModVisualStatus GetModVisualStatus(IMod mod)
		{
			return _presentationState.GetModVisualStatus(mod);
		}

		private bool IsModOutdated(IMod mod)
		{
			return _presentationState.IsModOutdated(mod);
		}

		private string GetModStatusText(IMod mod)
		{
			switch (GetModVisualStatus(mod))
			{
				case ModVisualStatus.InstalledActive:
					return _installedActiveStatusText;
				case ModVisualStatus.InstalledUnlinked:
					return _installedUnlinkedStatusText;
				default:
					return _uninstalledStatusText;
			}
		}

		private Image GetModStatusIcon(ModVisualStatus status)
		{
			if (status == ModVisualStatus.InstalledActive)
				return _modInstalledActiveIcon ?? (_modInstalledActiveIcon = CloneSemanticIcon(NmmIconAction.ModActive, ModStatusIconSize));
			if (status == ModVisualStatus.InstalledUnlinked)
				return _modInstalledDisabledIcon ?? (_modInstalledDisabledIcon = CloneSemanticIcon(NmmIconAction.ModInstalled, ModStatusIconSize));
			return null;
		}

		private static Image CloneSemanticIcon(NmmIconAction action, int size)
		{
			Image image = NmmIconProvider.GetBitmap(action, size, false);
			return image == null ? null : new Bitmap(image);
		}

		/// <summary>
		/// Updates the archive-missing tooltip while the pointer moves across mod-name cells.
		/// </summary>
		private void GridControl_MouseMove(object sender, MouseEventArgs e)
		{
			GridHitInfo hit = gridView.CalcHitInfo(e.Location);
			int toolTipRowHandle = DevExpress.XtraGrid.GridControl.InvalidRowHandle;
			if (hit.InRowCell && hit.RowHandle >= 0 && hit.Column != null && hit.Column.FieldName == ColModName)
			{
				int sourceIndex = gridView.GetDataSourceRowIndex(hit.RowHandle);
				if (sourceIndex >= 0 && sourceIndex < _modList.Count && IsModArchiveMissing(_modList[sourceIndex]))
					toolTipRowHandle = hit.RowHandle;
			}

			SetMissingArchiveToolTipRow(toolTipRowHandle);
		}

		/// <summary>
		/// Hides the archive-missing tooltip when the pointer leaves the Mods grid.
		/// </summary>
		private void GridControl_MouseLeave(object sender, EventArgs e)
		{
			SetMissingArchiveToolTipRow(DevExpress.XtraGrid.GridControl.InvalidRowHandle);
		}

		/// <summary>
		/// Changes the row that exposes the localized archive-missing tooltip.
		/// </summary>
		private void SetMissingArchiveToolTipRow(int rowHandle)
		{
			if (_missingArchiveToolTipRowHandle == rowHandle)
				return;

			_missingArchiveToolTipRowHandle = rowHandle;
			_missingArchiveToolTip.SetToolTip(gridControl,
				rowHandle >= 0 ? _missingArchiveToolTipText : null);
		}

		private void QueueMissingArchiveScan()
		{
			if (_missingArchiveScanQueued)
			{
				_missingArchiveRescanRequested = true;
				return;
			}

			var snapshot = _modList
				.Where(x => x != null && !string.IsNullOrEmpty(x.Filename))
				.Select(x => x.Filename)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();

			if (snapshot.Count == 0)
			{
				_missingArchiveRescanRequested = false;
				return;
			}

			_missingArchiveScanQueued = true;
			_missingArchiveRescanRequested = false;
			System.Threading.ThreadPool.QueueUserWorkItem(_ =>
			{
				var results = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
				foreach (string fileName in snapshot)
					results[fileName] = !File.Exists(fileName);

				if (IsDisposed || !IsHandleCreated)
				{
					_missingArchiveScanQueued = false;
					return;
				}

				try
				{
					BeginInvoke((MethodInvoker)(() =>
					{
						_presentationState.SetMissingArchiveResults(results);
						_missingArchiveScanQueued = false;
						gridView.InvalidateRows();
						_categoryModListSurface?.InvalidateView();
						if (_missingArchiveRescanRequested)
							QueueMissingArchiveScan();
					}));
				}
				catch (InvalidOperationException)
				{
					_missingArchiveScanQueued = false;
				}
			});
		}

		private bool IsModArchiveMissing(IMod mod)
		{
			return _presentationState.IsModArchiveMissing(mod);
		}
		private static bool IsModArchiveMissingOnDisk(IMod mod)
		{
			return mod != null && !string.IsNullOrEmpty(mod.Filename) && !File.Exists(mod.Filename);
		}

		/// <summary>
		/// Determines whether an action may safely read the selected mod's physical source archive.
		/// </summary>
		private static bool HasUsableSourceArchive(IMod mod)
		{
			return mod != null &&
				!(mod is Nexus.Client.ModManagement.InstallationLog.InstallLog.DummyMod) &&
				!String.IsNullOrEmpty(mod.Filename) &&
				File.Exists(mod.Filename);
		}
		private void RefreshActivationState()
		{
			RebuildActivationStateCache();
			// Activation changes do not alter _modList membership. Refresh only the
			// displayed values instead of rebinding either frontend.
			_gridModListSurface.RefreshData();
			_gridModListSurface.InvalidateRows();
			_categoryModListSurface?.RefreshData();
			SetCommandExecutableStatus();
			UpdateModsCount?.Invoke(this, EventArgs.Empty);
		}

		private void GridView_CustomColumnSort(object sender, DevExpress.XtraGrid.Views.Base.CustomColumnSortEventArgs e)
		{
			if (e.Column == null)
				return;

			if (e.Column.FieldName == ColSortNumber)
			{
				int? sortLeft = ReadSortNumber(e.Value1);
				int? sortRight = ReadSortNumber(e.Value2);
				bool descending = e.SortOrder == DevExpress.Data.ColumnSortOrder.Descending;
				int result = ModSortOrderComparer.Compare(sortLeft, sortRight, descending);
				// XtraGrid applies descending direction after the custom comparison. Compensate
				// here so blank values remain last instead of being inverted to the front.
				e.Result = descending ? -result : result;
				e.Handled = true;
				return;
			}

			if (e.Column.FieldName != ColInstallDate && e.Column.FieldName != ColUninstallDate && e.Column.FieldName != ColDownloadDate)
				return;

			DateTime left;
			DateTime right;
			bool hasLeft = TryParseGridDate(Convert.ToString(e.Value1, CultureInfo.CurrentCulture), out left);
			bool hasRight = TryParseGridDate(Convert.ToString(e.Value2, CultureInfo.CurrentCulture), out right);

			if (hasLeft && hasRight)
				e.Result = left.CompareTo(right);
			else if (hasLeft)
				e.Result = 1;
			else if (hasRight)
				e.Result = -1;
			else
				e.Result = StringComparer.CurrentCultureIgnoreCase.Compare(Convert.ToString(e.Value1, CultureInfo.CurrentCulture), Convert.ToString(e.Value2, CultureInfo.CurrentCulture));

			e.Handled = true;
		}

		private static bool TryParseGridDate(string value, out DateTime result)
		{
			if (DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out result))
				return true;
			if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out result))
				return true;

			string[] formats =
			{
				"dd.MM.yyyy", "d.M.yyyy", "dd.MM.yyyy HH:mm", "d.M.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss", "d.M.yyyy HH:mm:ss",
				"dd/MM/yyyy", "d/M/yyyy", "dd\\MM\\yyyy", "d\\M\\yyyy", "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss"
			};
			return DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out result);
		}
		private void GridView_RowCellStyle(
			object sender,
			RowCellStyleEventArgs e)
		{
			if (_viewModel == null || e.RowHandle < 0)
				return;

			int sourceIndex = gridView.GetDataSourceRowIndex(e.RowHandle);
			if (sourceIndex < 0 || sourceIndex >= _modList.Count)
				return;

			IMod mod = _modList[sourceIndex];
			ModVisualStatus status = GetModVisualStatus(mod);
			bool isActive = status == ModVisualStatus.InstalledActive;
			bool isInstalled = status != ModVisualStatus.Uninstalled;
			bool isSelected =
				gridView.IsRowSelected(e.RowHandle) ||
				e.RowHandle == gridView.FocusedRowHandle;

			bool useProfileRowHighlights = _usesLightRowPalette || NmmIconProvider.CurrentColorProfile != NmmIconColorProfile.Base;
			if (useProfileRowHighlights && _showRowHighlights &&
				isActive)
			{
				e.Appearance.BackColor = isSelected
					? _colorPalette.ModActiveSelectedRowBackColor
					: _colorPalette.ModActiveRowBackColor;
				e.Appearance.ForeColor = _colorPalette.ModRowForeColor;
			}
			else if (useProfileRowHighlights && _showRowHighlights &&
					 isInstalled)
			{
				e.Appearance.BackColor = isSelected
					? _colorPalette.ModInstalledSelectedRowBackColor
					: _colorPalette.ModInstalledRowBackColor;
				e.Appearance.ForeColor = _colorPalette.ModRowForeColor;
			}

			if (_showActiveModsInBold && isActive)
				e.Appearance.Font = _gridBoldFont;

			if (e.Column.FieldName == ColLastKnown &&
				!String.IsNullOrEmpty(mod.LastKnownVersion))
			{
				bool outdated = IsModOutdated(mod);

				if (!isSelected)
				{
					e.Appearance.ForeColor = outdated
						? _outdatedVersionForeColor
						: _latestVersionForeColor;
				}

				e.Appearance.Font = _showActiveModsInBold && isActive
					? _gridBoldUnderlineFont
					: _gridUnderlineFont;
			}

			bool isSecondaryColumn =
				e.Column.FieldName == ColInstallDate ||
				e.Column.FieldName == ColUninstallDate ||
				e.Column.FieldName == ColDownloadDate ||
				e.Column.FieldName == ColDownloadId;

			if (!isSelected && isSecondaryColumn)
			{
				if (_usesLightRowPalette)
					e.Appearance.ForeColor = DevExpressDisplaySettingsApplier.GetMutedSkinTextColor();

				e.Appearance.Font = _showActiveModsInBold && isActive
					? _gridSecondaryBoldFont
					: _gridSecondaryFont;
			}
		}

		private void DrawModStatusCell(DevExpress.XtraGrid.Views.Base.RowCellCustomDrawEventArgs e)
		{
			int src = gridView.GetDataSourceRowIndex(e.RowHandle);
			if (src < 0 || src >= _modList.Count)
				return;

			ModVisualStatus status = GetModVisualStatus(_modList[src]);
			Image icon = GetModStatusIcon(status);
			string displayText = e.DisplayText;
			e.DisplayText = string.Empty;
			e.DefaultDraw();
			e.DisplayText = displayText;

			if (icon != null)
			{
				int x = e.Bounds.Left + (e.Bounds.Width - icon.Width) / 2;
				int y = e.Bounds.Top + (e.Bounds.Height - icon.Height) / 2;
				e.Graphics.DrawImage(icon, x, y, icon.Width, icon.Height);
			}

			e.Handled = true;
		}
		private void GridView_RowCellClick(object sender, DevExpress.XtraGrid.Views.Grid.RowCellClickEventArgs e)
		{
			if (e.Column.FieldName != ColLastKnown) return;
			int src = gridView.GetDataSourceRowIndex(e.RowHandle);
			if (src < 0 || src >= _modList.Count) return;

			IMod mod = _modList[src];
			string gameDomain = _viewModel?.ModRepository?.GameDomainName;
			Uri url = NexusModLinkParser.ResolveNavigationUri(mod.Website, gameDomain, mod.Id, mod.DownloadId, _latestColumnOpensModPage);
			if (url == null) return;

			try { System.Diagnostics.Process.Start(url.ToString()); }
			catch { /* ignore launch errors */ }
		}

		/// <summary>
		/// Starts inline rename only when the focused row's rename button is clicked, while allowing ordinary
		/// clicks and double-clicks on the mod name text to remain grid operations.
		/// </summary>
		private void GridView_MouseDown(object sender, MouseEventArgs e)
		{
			if (e.Button != MouseButtons.Left || _renamingModName) return;

			GridView view = sender as GridView;
			if (view == null) return;

			GridHitInfo hit = view.CalcHitInfo(e.Location);
			if (!hit.InRowCell || !IsDataRowHandle(hit.RowHandle) || hit.Column == null || hit.Column.FieldName != ColModName) return;

			// ShowButtonMode is configured for the focused row, so a click on any other row must only select it.
			if (view.FocusedRowHandle != hit.RowHandle) return;

			view.FocusedColumn = hit.Column;
			_testingRenameButtonHit = true;
			try
			{
				view.ShowEditor();
				ButtonEdit editor = view.ActiveEditor as ButtonEdit;
				ButtonEditViewInfo editorViewInfo = editor?.GetViewInfo() as ButtonEditViewInfo;
				if (editor == null || editorViewInfo == null) return;

				Point screenPoint = view.GridControl.PointToScreen(e.Location);
				EditHitInfo editorHit = editorViewInfo.CalcHitInfo(editor.PointToClient(screenPoint));
				EditorButtonObjectInfoArgs buttonInfo = editorHit.HitTest == EditHitTest.Button
					? editorHit.HitObject as EditorButtonObjectInfoArgs
					: null;
				EditorButton button = buttonInfo?.Button;
				if (button == null || !String.Equals(button.Tag as string, RenameButtonActionRename, StringComparison.Ordinal)) return;

				DevExpress.Utils.DXMouseEventArgs dxMouseEvent = e as DevExpress.Utils.DXMouseEventArgs;
				if (dxMouseEvent != null) dxMouseEvent.Handled = true;

				view.HideEditor();
				BeginInvoke((MethodInvoker)(() => StartInlineRename(hit.RowHandle)));
			}
			finally
			{
				_testingRenameButtonHit = false;
				if (!_renamingModName && view.ActiveEditor != null)
					view.HideEditor();
			}
		}

		/// <summary>Draws the endorsement icon while keeping readable state text available to filtering and export.</summary>
		private void DrawEndorsementCell(DevExpress.XtraGrid.Views.Base.RowCellCustomDrawEventArgs e)
		{
			int source = gridView.GetDataSourceRowIndex(e.RowHandle);
			if (source < 0 || source >= _modList.Count) return;
			Image image = GetEndorsementImage(_modList[source]);
			string text = e.DisplayText;
			e.DisplayText = String.Empty;
			e.DefaultDraw();
			e.DisplayText = text;
			if (image != null)
			{
				int size = Math.Min(image.Width, Math.Max(1, Math.Min(e.Bounds.Width, e.Bounds.Height) - 4));
				e.Graphics.DrawImage(image, new Rectangle(e.Bounds.Left + (e.Bounds.Width - size) / 2, e.Bounds.Top + (e.Bounds.Height - size) / 2, size, size));
			}
			e.Handled = true;
		}

		private void GridView_CustomDrawCell(object sender, DevExpress.XtraGrid.Views.Base.RowCellCustomDrawEventArgs e)
		{
			bool handledByModName = false;
			if (e.Column.FieldName == ColModStatus && e.RowHandle >= 0)
			{
				DrawModStatusCell(e);
				return;
			}

			if (e.Column.FieldName == ColEndorsed && e.RowHandle >= 0)
			{
				DrawEndorsementCell(e);
				return;
			}

			if (e.Column.FieldName == ColModName)
			{
				DrawModNameCell(e);
				handledByModName = e.Handled;
			}

			if (!handledByModName && e.Column.FieldName == ColCategory)
			{
				DrawCategoryBadge(e);
				return;
			}

			bool drawsLatestWarning = false;
			if (!handledByModName && e.Column.FieldName == ColLastKnown && e.RowHandle >= 0)
			{
				int src = gridView.GetDataSourceRowIndex(e.RowHandle);
				if (src >= 0 && src < _modList.Count)
					drawsLatestWarning = IsModOutdated(_modList[src]);
			}

			if (handledByModName)
			{
				return;
			}

			if (!drawsLatestWarning)
			{
				return;
			}

			// Draw default cell content first (background, text, hyperlink colour from RowCellStyle)
			e.DefaultDraw();

			// Overlay flat warning icon at the right edge so the centred text is unaffected
			Bitmap icon = GetWarningIcon();
			if (e.Bounds.Width >= icon.Width + 4)
			{
				int x = e.Bounds.Right - icon.Width - 2;
				int y = e.Bounds.Top + (e.Bounds.Height - icon.Height) / 2;
				e.Graphics.DrawImage(icon, x, y, icon.Width, icon.Height);
			}
			e.Handled = true;
		}

		private bool DrawAutoFilterMatchHighlight(DevExpress.XtraGrid.Views.Base.RowCellCustomDrawEventArgs e)
		{
			if (e.RowHandle < 0 || e.Column == null || e.Column.FieldName == ColEndorsed)
				return false;

			string filterText = GetAutoFilterText(e.Column);
			if (string.IsNullOrWhiteSpace(filterText))
				return false;

			string displayText = gridView.GetRowCellDisplayText(e.RowHandle, e.Column);
			if (string.IsNullOrEmpty(displayText))
				return false;

			int matchIndex = displayText.IndexOf(filterText, StringComparison.CurrentCultureIgnoreCase);
			if (matchIndex < 0)
				return false;

			if (!e.Handled)
				e.DefaultDraw();

			Rectangle textBounds = GetCellTextBounds(e, displayText);
			using (var brush = new SolidBrush(_colorPalette.ModFilterMatchColor))
			{
				while (matchIndex >= 0)
				{
					Rectangle matchBounds = GetTextRangeBounds(e.Graphics, e.Appearance.GetFont(), displayText, matchIndex, filterText.Length, textBounds);
					e.Graphics.FillRectangle(brush, matchBounds);
					matchIndex = displayText.IndexOf(filterText, matchIndex + filterText.Length, StringComparison.CurrentCultureIgnoreCase);
				}
			}

			e.Handled = true;
			return true;
		}

		private string GetAutoFilterText(GridColumn column)
		{
			object filterInfo = column.GetType().GetProperty("FilterInfo")?.GetValue(column, null);
			object value = filterInfo?.GetType().GetProperty("Value")?.GetValue(filterInfo, null);
			return value?.ToString()?.Trim();
		}

		private Rectangle GetCellTextBounds(DevExpress.XtraGrid.Views.Base.RowCellCustomDrawEventArgs e, string displayText)
		{
			Rectangle bounds = e.Bounds;
			bounds.Inflate(-4, 0);

			Size textSize = TextRenderer.MeasureText(displayText, e.Appearance.GetFont(), bounds.Size, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
			if (e.Appearance.TextOptions.HAlignment == HorzAlignment.Center)
				bounds.X += Math.Max(0, (bounds.Width - textSize.Width) / 2);
			else if (e.Appearance.TextOptions.HAlignment == HorzAlignment.Far)
				bounds.X = bounds.Right - textSize.Width;

			bounds.Width = Math.Min(bounds.Width, textSize.Width);
			return bounds;
		}

		private static Rectangle GetTextRangeBounds(Graphics graphics, Font font, string text, int start, int length, Rectangle textBounds)
		{
			string prefix = start > 0 ? text.Substring(0, start) : string.Empty;
			string match = text.Substring(start, length);
			int prefixWidth = string.IsNullOrEmpty(prefix)
				? 0
				: TextRenderer.MeasureText(graphics, prefix, font, textBounds.Size, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
			int matchWidth = TextRenderer.MeasureText(graphics, match, font, textBounds.Size, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;

			return new Rectangle(textBounds.Left + prefixWidth, textBounds.Top + 2, Math.Max(2, matchWidth), Math.Max(2, textBounds.Height - 4));
		}
		/// <summary>
		/// Returns a lazy-initialised 13×13 flat amber warning triangle with a white "!".
		/// Drawn with GDI+ so there is no dependency on external image resources.
		/// </summary>
		private Bitmap GetWarningIcon()
		{
			if (_warningIcon != null) return _warningIcon;
			const int sz = 13;
			Image semanticWarning = NmmIconProvider.GetBitmap(NmmIconAction.Warning, sz, false);
			if (semanticWarning != null)
				return _warningIcon = new Bitmap(semanticWarning);

			var bmp = new Bitmap(sz, sz);
			using (var g = Graphics.FromImage(bmp))
			{
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.Clear(Color.Transparent);
				// flat amber filled triangle
				PointF[] tri =
				{
					new PointF(sz / 2f,     0.5f),
					new PointF(sz - 0.5f,  sz - 0.5f),
					new PointF(0.5f,       sz - 0.5f),
				};
				using (var fill = new SolidBrush(Color.FromArgb(242, 160, 2)))
					g.FillPolygon(fill, tri);
				// white "!" centred inside the triangle
				using (var font = new Font("Segoe UI", sz * 0.50f, FontStyle.Bold, GraphicsUnit.Pixel))
				using (var white = new SolidBrush(Color.White))
				{
					var sf = new StringFormat
					{
						Alignment = StringAlignment.Center,
						LineAlignment = StringAlignment.Center,
					};
					g.DrawString("!", font, white, new RectangleF(0f, 2f, sz, sz - 2f), sf);
				}
			}
			return _warningIcon = bmp;
		}

		/// <summary>Highlights the active sort column header in blue.</summary>
		private void GridView_CustomDrawColumnHeader(object sender, ColumnHeaderCustomDrawEventArgs e)
		{
			if (!_usesLightRowPalette ||
				e.Column == null ||
				e.Column.SortOrder == DevExpress.Data.ColumnSortOrder.None)
			{
				return;
			}

			e.Appearance.BackColor = _colorPalette.ModSortHeaderBackColor;
			e.Appearance.BackColor2 = _colorPalette.ModSortHeaderBackColor;
			e.Appearance.ForeColor = _colorPalette.ModSortHeaderForeColor;

			e.DefaultDraw();
			e.Handled = true;
		}

		/// <summary>Draws a coloured pill badge for the category cell.</summary>
		private void DrawCategoryBadge(
			DevExpress.XtraGrid.Views.Base.RowCellCustomDrawEventArgs e)
		{
			if (e.RowHandle < 0 || !_showColouredCategories)
				return;

			int sourceIndex = gridView.GetDataSourceRowIndex(e.RowHandle);
			if (sourceIndex < 0 || sourceIndex >= _modList.Count)
				return;

			// Do not depend on e.DisplayText here. During row invalidation (for
			// example when the mouse enters/leaves the Mod Name cell), DevExpress
			// may repaint the category cell before its unbound display text has
			// been refreshed. Resolve the stable cached value from the row instead.
			string categoryName = GetCachedCategoryName(_modList[sourceIndex]);

			string originalDisplayText = e.DisplayText;
			e.DisplayText = String.Empty;
			e.DefaultDraw();
			e.DisplayText = originalDisplayText;

			if (String.IsNullOrEmpty(categoryName) || _gridBadgeFont == null)
			{
				e.Handled = true;
				return;
			}

			const int horizontalPadding = 6;
			const int verticalPadding = 2;
			const int radius = 4;

			Size textSize = GetCachedCategoryTextSize(categoryName);
			int availableWidth = Math.Max(0, e.Bounds.Width - 4);
			int availableHeight = Math.Max(0, e.Bounds.Height - 2);
			int badgeWidth = Math.Min(
				textSize.Width + horizontalPadding * 2,
				availableWidth);
			int badgeHeight = Math.Min(
				textSize.Height + verticalPadding * 2,
				availableHeight);

			if (badgeWidth <= 0 || badgeHeight <= 0)
			{
				e.Handled = true;
				return;
			}

			Rectangle badgeBounds = new Rectangle(
				e.Bounds.Left + (e.Bounds.Width - badgeWidth) / 2,
				e.Bounds.Top + (e.Bounds.Height - badgeHeight) / 2,
				badgeWidth,
				badgeHeight);

			Color badgeColor = GetCachedCategoryColor(categoryName);
			SolidBrush badgeBrush = GetCachedCategoryBrush(badgeColor);

			SmoothingMode originalSmoothingMode = e.Graphics.SmoothingMode;
			e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			using (GraphicsPath path = GetRoundedRectPath(badgeBounds, radius))
				e.Graphics.FillPath(badgeBrush, path);
			e.Graphics.SmoothingMode = originalSmoothingMode;

			TextRenderer.DrawText(
				e.Graphics,
				categoryName,
				_gridBadgeFont,
				badgeBounds,
				NmmColorPalette.GetContrastingTextColor(badgeColor),
				TextFormatFlags.HorizontalCenter |
				TextFormatFlags.VerticalCenter |
				TextFormatFlags.EndEllipsis |
				TextFormatFlags.SingleLine |
				TextFormatFlags.NoPadding);

			e.Handled = true;
		}

		private Size GetCachedCategoryTextSize(string categoryName)
		{
			Size size;
			if (!_categoryTextSizeCache.TryGetValue(categoryName, out size))
			{
				size = TextRenderer.MeasureText(
					categoryName,
					_gridBadgeFont,
					new Size(Int32.MaxValue, Int32.MaxValue),
					TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
				_categoryTextSizeCache[categoryName] = size;
			}

			return size;
		}

		private Color GetCachedCategoryColor(string categoryName)
		{
			Color color;
			if (!_categoryColorCache.TryGetValue(categoryName, out color))
			{
				color = GetCategoryColor(categoryName);
				_categoryColorCache[categoryName] = color;
			}

			return color;
		}

		private SolidBrush GetCachedCategoryBrush(Color color)
		{
			int key = color.ToArgb();
			SolidBrush brush;
			if (!_categoryBrushCache.TryGetValue(key, out brush))
			{
				brush = new SolidBrush(color);
				_categoryBrushCache[key] = brush;
			}

			return brush;
		}

		private static GraphicsPath GetRoundedRectPath(Rectangle r, int radius)
		{
			int d = radius * 2;
			var path = new GraphicsPath();
			path.AddArc(r.Left, r.Top, d, d, 180, 90);
			path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
			path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
			path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
			path.CloseFigure();
			return path;
		}

		/// <summary>Maps a category name to a semantic badge colour via keyword matching.</summary>
		/// <summary>Maps a category name to a semantic badge colour.</summary>
		private Color GetCategoryColor(string categoryName)
		{
			// Empty or explicitly unassigned → neutral grey
			if (string.IsNullOrWhiteSpace(categoryName) ||
				categoryName.Equals("unassigned", StringComparison.OrdinalIgnoreCase))
				return _colorPalette.CategoryNeutralColor;

			string n = categoryName.ToLowerInvariant();
			Color[] categoryPalette = _colorPalette.CategoryColors;

			// Semantic keyword matches
			if (n.Contains("armor") || n.Contains("armour") || n.Contains("weapon"))
				return categoryPalette[0];
			if (n.Contains("bug") || n.Contains("fix") || n.Contains("patch"))
				return categoryPalette[1];
			if (n.Contains("body") || n.Contains("face") || n.Contains("skin") ||
				n.Contains("hair") || n.Contains("race"))
				return categoryPalette[2];
			if (n.Contains("follower") || n.Contains("companion") || n.Contains("npc"))
				return categoryPalette[3];
			if (n.Contains("creature") || n.Contains("animal") || n.Contains("monster") ||
				n.Contains("beast"))
				return categoryPalette[4];

			// Any other named category — deterministic colour from hash so the same
			// category always gets the same colour and different categories look different.
			uint hash = 2166136261u;
			foreach (char c in n)
				hash = (hash ^ (uint)c) * 16777619u;
			return categoryPalette[hash % (uint)categoryPalette.Length];
		}

		/// <summary>
		/// Sizes all columns to their content, pins Author at 128 px,
		/// and lets MOD NAME absorb the remaining grid width.
		/// </summary>
		private static ColumnSizingDefinition GetColumnSizingDefinition(string fieldName)
		{
			foreach (ColumnSizingDefinition definition in GridColumnSizingDefinitions) if (string.Equals(definition.FieldName, fieldName, StringComparison.Ordinal)) return definition;
			throw new ArgumentOutOfRangeException(nameof(fieldName), fieldName, "A sizing definition is required for every mod grid column.");
		}
		private static void ApplyColumnSizingDefinition(GridColumn column, ColumnSizingDefinition definition) { column.MinWidth = definition.MinimumWidth; column.MaxWidth = definition.MaximumWidth; column.Width = definition.DefaultWidth; }
		private void ApplyDefaultColumnSizing()
		{
			gridView.BeginUpdate();
			try
			{
				int assignedWidth = 0;
				GridColumn primaryFlexibleColumn = null;
				foreach (GridColumn column in gridView.Columns)
				{
					ColumnSizingDefinition definition = GetColumnSizingDefinition(column.FieldName);
					ApplyColumnSizingDefinition(column, definition);
					if (definition.Role == ColumnSizingRole.Bounded)
					{
						column.BestFit();
						int bestFitWidth = Math.Max(definition.MinimumWidth, column.Width);
						if (definition.MaximumWidth > 0)
							bestFitWidth = Math.Min(definition.MaximumWidth, bestFitWidth);
						column.Width = bestFitWidth;
					}
					if (column.Visible)
						assignedWidth += column.Width;
					if (definition.Role == ColumnSizingRole.FlexiblePrimary)
						primaryFlexibleColumn = column;
				}

				int availableWidth = Math.Max(0, gridControl.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
				if (primaryFlexibleColumn != null && availableWidth > assignedWidth)
					primaryFlexibleColumn.Width += availableWidth - assignedWidth;
			}
			finally
			{
				gridView.EndUpdate();
			}
		}
		private void BestFitColumn(GridColumn column)
		{
			if (column == null) return;
			ColumnSizingDefinition definition = GetColumnSizingDefinition(column.FieldName); gridView.BeginUpdate(); try { column.BestFit(); int width = Math.Max(definition.MinimumWidth, column.Width); if (definition.MaximumWidth > 0) width = Math.Min(definition.MaximumWidth, width); column.Width = width; } finally { gridView.EndUpdate(); }
			SaveGridLayout();
		}

		/// <summary>
		/// Ensures date columns can display their scaled header and cell content while preserving
		/// any wider user-defined widths restored from settings.
		/// </summary>
		private void EnsureDateColumnsFitScaledContent()
		{
			bool wasRestoring = _restoringGridLayout;
			_restoringGridLayout = true;
			gridView.BeginUpdate();
			try
			{
				EnsureColumnFitsScaledContent(gridView.Columns[ColInstallDate]);
				EnsureColumnFitsScaledContent(gridView.Columns[ColUninstallDate]);
				EnsureColumnFitsScaledContent(gridView.Columns[ColDownloadDate]);
			}
			finally
			{
				gridView.EndUpdate();
				_restoringGridLayout = wasRestoring;
			}
		}

		/// <summary>
		/// Expands one column to its DevExpress best-fit width without shrinking a restored width.
		/// </summary>
		/// <param name="column">The column to resize.</param>
		private void EnsureColumnFitsScaledContent(GridColumn column)
		{
			if (column == null)
				return;

			ColumnSizingDefinition definition = GetColumnSizingDefinition(column.FieldName);
			int restoredWidth = column.Width;
			column.MinWidth = definition.MinimumWidth;
			column.MaxWidth = 0;
			column.BestFit();
			int scaledMinimumWidth = Math.Max(definition.MinimumWidth,
				Math.Max(column.Width, GetScaledDateContentWidth()));
			column.MinWidth = scaledMinimumWidth;
			column.Width = Math.Max(restoredWidth, scaledMinimumWidth);
		}

		/// <summary>
		/// Measures a representative localized date/time using the active grid font and DPI.
		/// </summary>
		/// <returns>The minimum pixel width required for a date cell, including cell padding.</returns>
		private int GetScaledDateContentWidth()
		{
			Font font = _gridRegularFont ?? gridControl.Font ?? Font;
			string currentCultureSample = DateTime.Now.ToString(CultureInfo.CurrentCulture);
			string invariantCultureSample = DateTime.Now.ToString(CultureInfo.InvariantCulture);
			TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
			int currentCultureWidth = TextRenderer.MeasureText(currentCultureSample, font, Size.Empty, flags).Width;
			int invariantCultureWidth = TextRenderer.MeasureText(invariantCultureSample, font, Size.Empty, flags).Width;
			return Math.Max(currentCultureWidth, invariantCultureWidth) + 24;
		}
		// Keep the grid layout with the existing UI layout settings so Reset UI can clear it.
		private bool RestoreGridLayout()
		{
			if (_viewModel?.Settings == null)
			{
				return false;
			}

			bool restored = false;
			_restoringGridLayout = true;
			try
			{
				try
				{
					if (_viewModel.Settings.DockPanelLayouts.ContainsKey(GridLayoutKey))
					{
						string layout = _viewModel.Settings.DockPanelLayouts[GridLayoutKey];
						if (!string.IsNullOrWhiteSpace(layout))
						{
							byte[] bytes = Encoding.UTF8.GetBytes(layout);
							using (var stream = new MemoryStream(bytes))
							{
								gridView.RestoreLayoutFromStream(stream);
							}
							restored = true;
						}
					}
				}
				catch
				{
					_viewModel.Settings.DockPanelLayouts.Remove(GridLayoutKey);
				}

				// Category View no longer uses GridView grouping. Old saved layouts can still
				// contain a Category GroupIndex, so strip all grouping as part of migration.
				gridView.ClearGrouping();
				gridView.GroupSummary.Clear();
				gridView.OptionsView.ShowGroupPanel = false;
				DevExpressGridLayoutPersistence.ClearTransientFilters(gridView);
				gridView.OptionsView.ShowColumnHeaders = true;
				RestoreGridDisplayMetricsAndColumnWidths();
				EnsureGridColumnInvariants();

				ApplyAutoFilterDefaults();
				ApplyDateSortDefaults();
				EnsureDateColumnsFitScaledContent();
				return restored;
			}
			finally
			{
				_restoringGridLayout = false;
			}
		}

		/// <summary>
		/// Reapplies the selected density and explicit column widths after DevExpress layout or DPI initialization.
		/// </summary>
		private void RestoreGridDisplayMetricsAndColumnWidths()
		{
			if (gridView == null || _viewModel?.Settings == null)
				return;

			bool wasRestoring = _restoringGridLayout;
			_restoringGridLayout = true;
			try
			{
				ApplyGridFont(_gridFontFamilyName);
				if (_viewModel.Settings.DockPanelLayouts.ContainsKey(GridColumnWidthsKey))
					DevExpressGridLayoutPersistence.RestoreColumnWidths(gridView, _viewModel.Settings.DockPanelLayouts[GridColumnWidthsKey]);
			}
			finally
			{
				_restoringGridLayout = wasRestoring;
			}
		}

		private void RestoreGridSort()
		{
			if (_viewModel?.Settings?.DockPanelLayouts.ContainsKey(GridSortKey) != true)
			{
				return;
			}

			string sortLayout = _viewModel.Settings.DockPanelLayouts[GridSortKey];
			if (string.IsNullOrWhiteSpace(sortLayout))
			{
				return;
			}

			_restoringGridSort = true;
			gridView.SortInfo.BeginUpdate();
			try
			{
				gridView.SortInfo.Clear();
				foreach (string item in sortLayout.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
				{
					string[] parts = item.Split('|');
					if (parts.Length != 2) continue;

					GridColumn column = gridView.Columns[parts[0]];
					if (column == null) continue;

					if (Enum.TryParse(parts[1], out DevExpress.Data.ColumnSortOrder order) &&
						order != DevExpress.Data.ColumnSortOrder.None)
					{
						gridView.SortInfo.Add(column, order);
					}
				}
			}
			finally
			{
				gridView.SortInfo.EndUpdate();
				_lastGridSortSignature = GetGridSortSignature();
				_restoringGridSort = false;
			}
		}

		/// <summary>
		/// Restores the persisted Mods frontend and performs legacy Category View migration when required.
		/// </summary>
		private void RestoreModViewMode()
		{
			bool wasRestoring = _restoringGridLayout;
			_restoringGridLayout = true;
			try
			{
				ModViewMode mode = GetPersistedModViewModeAndMigrateLegacyState();
				// Do not expand here: the TreeList restores its own collapsed-node state.
				SetModViewMode(mode, false);
			}
			finally
			{
				_restoringGridLayout = wasRestoring;
			}
		}

		/// <summary>
		/// Reads the current view-mode setting and migrates legacy Grid Group By state to the Tree Category View settings.
		/// </summary>
		private ModViewMode GetPersistedModViewModeAndMigrateLegacyState()
		{
			if (_viewModel?.Settings == null)
				return ModViewMode.Default;

			bool changed = false;
			ModViewMode mode = ModViewMode.Default;
			string value;
			// Prefer the new explicit view-mode setting. Legacy Group By settings are used
			// only when this key is absent, then removed so migration is strictly one-shot.
			if (_viewModel.Settings.DockPanelLayouts.TryGetValue(ModViewModeKey, out value))
			{
				ModViewMode persistedMode;
				if (Enum.TryParse(value, true, out persistedMode))
					mode = persistedMode;
			}
			else
			{
				bool legacyCategoryView =
					_viewModel.Settings.DockPanelLayouts.TryGetValue(LegacyGridCategoryViewKey, out value) &&
					String.Equals(value, Boolean.TrueString, StringComparison.OrdinalIgnoreCase);
				mode = legacyCategoryView ? ModViewMode.Category : ModViewMode.Default;
				_viewModel.Settings.DockPanelLayouts[ModViewModeKey] = mode.ToString();
				changed = true;
			}

			if (!_viewModel.Settings.DockPanelLayouts.ContainsKey(CategoryTreeCollapsedCategoriesKey) &&
				_viewModel.Settings.DockPanelLayouts.TryGetValue(LegacyGridCollapsedCategoriesKey, out value))
			{
				_viewModel.Settings.DockPanelLayouts[CategoryTreeCollapsedCategoriesKey] = value ?? String.Empty;
				changed = true;
			}

			if (_viewModel.Settings.DockPanelLayouts.Remove(LegacyGridCategoryViewKey))
				changed = true;
			if (_viewModel.Settings.DockPanelLayouts.Remove(LegacyGridCollapsedCategoriesKey))
				changed = true;

			if (changed)
				_viewModel.Settings.Save();

			return mode;
		}

		/// <summary>
		/// Switches the active Mods frontend and updates the associated toolbar text.
		/// </summary>
		private void SetModViewMode(ModViewMode mode, bool expandAll)
		{
			SwitchModListSurface(mode, expandAll);
			UpdateSwitchViewText();
		}

		/// <summary>
		/// Activates the requested Mods surface while preserving the focused mod and shared filter state.
		/// </summary>
		private void SwitchModListSurface(ModViewMode mode, bool expandAll)
		{
			InvalidateQueuedFocusFirstVisibleDataRow();
			_modCategoryTreeControl?.InvalidateGestureTarget();
			IMod focusedMod = _activeModListSurface?.FocusedMod;
			IModListSurface nextSurface;

			if (mode == ModViewMode.Category)
			{
				EnsureCategorySurface();
				nextSurface = _categoryModListSurface;
			}
			else
			{
				if (_flatGridCategoryDataDirty)
				{
					ModGridViewState gridState = CaptureModGridViewState();
					_gridModListSurface.RefreshData();
					RestoreModGridViewState(gridState, false);
					_flatGridCategoryDataDirty = false;
				}
				nextSurface = _gridModListSurface;
			}

			// Both frontends share the same backing list and command layer. Only visibility
			// changes here; the focused mod is re-established after the target surface is active.
			if (!ReferenceEquals(_activeModListSurface, nextSurface))
			{
				if (_activeModListSurface?.ViewControl != null)
					_activeModListSurface.ViewControl.Visible = false;
				_activeModListSurface = nextSurface;
				_activeModListSurface.ViewControl.Visible = true;
				_activeModListSurface.ViewControl.BringToFront();
			}

			_viewMode = mode;
			if (mode != ModViewMode.Category && _showOnlyCategoriesWithNewMods)
				SetShowOnlyCategoriesWithNewMods(false);

			_activeModListSurface.ApplyTextFilter(_currentTextFilter);
			// During startup restoration the flat grid is only a temporary source surface.
			// Re-focusing its incidental current row in Category View would expand that mod's
			// parent and override the persisted collapsed-category state we just restored.
			// Preserve focus on normal user-initiated switches, where revealing the selected
			// mod is intentional.
			bool restoreFocusedMod = focusedMod != null &&
				!(mode == ModViewMode.Category && _restoringGridLayout);
			if (restoreFocusedMod)
				_activeModListSurface.FocusMod(focusedMod);

			if (mode == ModViewMode.Category && expandAll)
				_categoryModListSurface.ExpandAllCategories();

			SetCommandExecutableStatus();
			UpdateCategoryMenuVisibility();
		}

		/// <summary>
		/// Lazily creates and wires the TreeList-based Category View surface.
		/// </summary>
		private void EnsureCategorySurface()
		{
			if (_categoryModListSurface != null)
				return;

			// Category View construction is intentionally lazy so users of the flat grid do
			// not pay TreeList initialization or node-building cost during normal startup.
			_modCategoryTreeControl = new ModCategoryTreeDXControl
			{
				Dock = DockStyle.Fill,
				Visible = false
			};
			viewHost.Controls.Add(_modCategoryTreeControl);
			ConfigureLocalFileDrop(_modCategoryTreeControl.TreeList);

			_categoryModListSurface = new TreeModListSurface(
				_modCategoryTreeControl,
				_modList,
				GetCachedCategoryName,
				GetModStatusText,
				mod => _viewModel?.GetModSortNumber(mod),
				mod => _newModTracker.IsNew(mod),
				mod => GetModVisualStatus(mod) == ModVisualStatus.InstalledActive,
				(activeCount, totalCount) => String.Format(_categoryNodeCountFormat, activeCount, totalCount),
				GetModUninstallDate);
			_categoryModListSurface.SelectionChanged += (sender, args) => SetCommandExecutableStatus();
			_categoryModListSurface.EditReconciliationCompleted += CategoryModListSurface_EditReconciliationCompleted;

			_modCategoryTreeControl.ModToggleRequested += (sender, args) =>
			{
				if (args.Mod != null && _modList.Contains(args.Mod))
					ToggleMod(args.Mod);
			};
			_modCategoryTreeControl.DeleteRequested += (sender, args) => DeleteSelectedModsFromKey();
			_modCategoryTreeControl.ContextMenuRequested += (sender, args) => ShowCurrentModContextMenu();
			_modCategoryTreeControl.TreeList.PopupMenuShowing += ModCategoryTree_PopupMenuShowing;
			_modCategoryTreeControl.LatestLinkRequested += (sender, args) => NavigateModLatest(args.Mod);
			_modCategoryTreeControl.ModInteractionOccurred += (sender, args) => AcknowledgeSelectedNewMods(-1);
			_modCategoryTreeControl.UserNavigationOccurred += (sender, args) => InvalidateQueuedFocusFirstVisibleDataRow();
			_modCategoryTreeControl.CategoryExpansionChanged += (sender, args) => QueueGridLayoutSave();
			_modCategoryTreeControl.LayoutStateChanged += (sender, args) => QueueGridLayoutSave();
			_modCategoryTreeControl.SortingCompleted += ModCategoryTree_SortingCompleted;
			_modCategoryTreeControl.RenameRequested += ModCategoryTree_RenameRequested;
			_modCategoryTreeControl.SortNumberEditRequested += ModCategoryTree_SortNumberEditRequested;

			// Restore column/layout state before the expensive first node population.
			// Filter state is also established up-front so the initial tree is laid out once.
			ApplyCategoryTreePresentation();
			RestoreCategoryTreeLayout();
			ApplyNewModsCategoryFilterToTree();
			_categoryModListSurface.ApplyTextFilter(_currentTextFilter);
			ConfigureCategoryTreeCategories();
		}

		/// <summary>
		/// Applies the current shared palette, fonts, density and semantic resolvers to the Category Tree.
		/// </summary>
		private void ApplyCategoryTreePresentation()
		{
			if (_modCategoryTreeControl == null)
				return;

			_modCategoryTreeControl.ConfigurePresentation(
				GetModVisualStatus,
				mod => GetModStatusIcon(GetModVisualStatus(mod)),
				GetEndorsementImage,
				IsModOutdated,
				mod => _newModTracker.IsNew(mod),
				IsModArchiveMissing,
				GetCachedCategoryColor,
				() => GetWarningIcon(),
				_colorPalette,
				_usesLightRowPalette,
				_showRowHighlights,
				_showActiveModsInBold,
				_showColouredCategories,
				_latestVersionForeColor,
				_outdatedVersionForeColor,
				_gridRegularFont,
				_gridBoldFont,
				_gridUnderlineFont,
				_gridBoldUnderlineFont,
				_gridSecondaryFont,
				_gridSecondaryBoldFont,
				GetGridRowHeight(_gridDensity, _gridFontSizePt));
			_modCategoryTreeControl.SetShowCategoryModCountIcons(_showCategoryModCountIcons);
		}

		/// <summary>
		/// Commits a validated Category Tree rename through the same ViewModel path used by the flat grid.
		/// </summary>
		private void ModCategoryTree_RenameRequested(object sender, ModTreeRenameEventArgs e)
		{
			if (_viewModel == null || e?.Mod == null || String.IsNullOrWhiteSpace(e.NewName))
				return;

			// Keep the operation path identical to the flat Grid inline rename: the
			// manager owns the ViewModel mutation and the surface only owns the editor.
			_viewModel.UpdateModName(e.Mod, e.NewName);
			_categoryModListSurface?.RefreshMod(e.Mod, ColModName);
		}

		/// <summary>
		/// Durably commits a Category Tree Sort-number edit and rolls the displayed value back on failure.
		/// </summary>
		private void ModCategoryTree_SortNumberEditRequested(object sender, ModTreeSortNumberEditEventArgs e)
		{
			if (_viewModel == null || e?.Mod == null)
				return;

			if (TryPersistSortNumber(e.Mod, e.SortNumber))
			{
				_gridModListSurface.RefreshData();
				// The editor has already posted the cell value, so force reconciliation
				// against the persisted Sort number even when the displayed value matches.
				_categoryModListSurface?.RefreshData();
			}
			else
			{
				_categoryModListSurface?.RefreshMod(e.Mod, ColSortNumber);
			}
		}

		/// <summary>
		/// Restores the persisted Category Tree layout, Find Panel visibility and collapsed categories.
		/// </summary>
		private void RestoreCategoryTreeLayout()
		{
			if (_categoryModListSurface == null || _viewModel?.Settings == null)
				return;

			// Use the existing layout-restore guard so TreeList events cannot queue saves
			// while persisted state is still being replayed.
			bool wasRestoring = _restoringGridLayout;
			_restoringGridLayout = true;
			try
			{
				string layout;
				if (_viewModel.Settings.DockPanelLayouts.TryGetValue(CategoryTreeLayoutKey, out layout))
					_categoryModListSurface.RestoreLayout(layout);

				bool findPanelVisible = false;
				string findPanelValue;
				if (_viewModel.Settings.DockPanelLayouts.TryGetValue(CategoryTreeFindPanelVisibleKey, out findPanelValue))
					Boolean.TryParse(findPanelValue, out findPanelVisible);
				_categoryModListSurface.SetFindPanelVisible(findPanelVisible);

				string collapsedValue;
				if (_viewModel.Settings.DockPanelLayouts.TryGetValue(CategoryTreeCollapsedCategoriesKey, out collapsedValue))
				{
					_categoryModListSurface.RestoreCollapsedCategories(
						(collapsedValue ?? String.Empty).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));
				}
			}
			finally
			{
				_restoringGridLayout = wasRestoring;
			}
		}

		/// <summary>
		/// Captures the current Category Tree layout and expansion state into Mod Manager settings.
		/// </summary>
		private void SaveCategoryTreeLayout()
		{
			if (_categoryModListSurface == null || _viewModel?.Settings == null)
				return;

			try
			{
				_viewModel.Settings.DockPanelLayouts[CategoryTreeLayoutKey] = _categoryModListSurface.SaveLayout();
			}
			catch
			{
				_viewModel.Settings.DockPanelLayouts.Remove(CategoryTreeLayoutKey);
			}
			_viewModel.Settings.DockPanelLayouts[CategoryTreeFindPanelVisibleKey] =
				_categoryModListSurface.IsFindPanelVisible.ToString();

			List<string> collapsed = new List<string>(_categoryModListSurface.GetCollapsedCategoryNames());
			// Persist an explicit empty value as well so Expand All survives restarts.
			_viewModel.Settings.DockPanelLayouts[CategoryTreeCollapsedCategoriesKey] = String.Join("\n", collapsed);
		}

		/// <summary>
		/// Gets the endorsement-state image shared with the Category Tree.
		/// </summary>
		private Image GetEndorsementImage(IMod mod)
		{
			if (mod == null || !mod.IsEndorsed.HasValue) return null;
			return mod.IsEndorsed.Value
				? _endorsedYesImage ?? (_endorsedYesImage = CloneSemanticIcon(NmmIconAction.Endorsed, ModStatusIconSize))
				: _endorsedNoImage ?? (_endorsedNoImage = CloneSemanticIcon(NmmIconAction.Abstained, ModStatusIconSize));
		}

		/// <summary>
		/// Navigates a specific mod's Latest cell using the configured file-page or mod-page behavior.
		/// </summary>
		private void NavigateModLatest(IMod mod)
		{
			if (mod == null || !_modList.Contains(mod) || String.IsNullOrEmpty(mod.LastKnownVersion)) return;

			string gameDomain = _viewModel?.ModRepository?.GameDomainName;
			Uri url = NexusModLinkParser.ResolveNavigationUri(mod.Website, gameDomain, mod.Id, mod.DownloadId, _latestColumnOpensModPage);
			if (url == null) return;

			try { System.Diagnostics.Process.Start(url.ToString()); }
			catch { }
		}

		/// <summary>
		/// Stores the currently active Mods frontend in the shared settings dictionary.
		/// </summary>
		private void SaveModViewMode()
		{
			if (_viewModel?.Settings == null)
				return;

			_viewModel.Settings.DockPanelLayouts[ModViewModeKey] = _viewMode.ToString();
		}

		/// <summary>
		/// Updates the Tree Category View with the current Category Manager definitions and empty-category preference.
		/// </summary>
		private void ConfigureCategoryTreeCategories()
		{
			if (_categoryModListSurface == null)
				return;

			IEnumerable<IModCategory> categories = _viewModel?.CategoryManager?.Categories == null
				? Enumerable.Empty<IModCategory>()
				: _viewModel.CategoryManager.Categories
					.Where(category => category != null && !String.IsNullOrWhiteSpace(category.CategoryName));

			_categoryModListSurface.SetAvailableCategories(
				categories,
				_viewModel?.Settings?.ShowEmptyCategory == true);
			ApplyDefaultNexusCategoryVisibilityToTree();
		}

		/// <summary>
		/// Captures stable selection and viewport anchors used to restore the flat grid after data-source changes.
		/// </summary>
		private sealed class ModGridViewState
		{
			public IMod FocusedMod { get; set; }
			public List<IMod> SelectedMods { get; set; }
			public int FocusedVisibleIndex { get; set; }
			public IMod TopMod { get; set; }
			public int TopVisibleIndex { get; set; }
		}

		private void UpdateSwitchViewText()
		{
			if (tsbSwitchView == null)
				return;

			tsbSwitchView.Caption = IsCategoryViewActive ? LanguageManager.Get("Mods.CategoryView.SwitchDefault.Name", "Switch to Default View") : LanguageManager.Get("Mods.CategoryView.SwitchCategory.Name", "Switch to Category View");
			tsbSwitchView.Hint = IsCategoryViewActive ? LanguageManager.Get("Mods.CategoryView.SwitchDefault.Tooltip", "Show the default flat mod list") : LanguageManager.Get("Mods.CategoryView.SwitchCategory.Tooltip", "Show mods grouped by category");
		}
		private void QueueGridLayoutSave()
		{
			if (_restoringGridLayout ||
				_viewModel?.Settings == null ||
				_gridLayoutSaveTimer == null ||
				IsDisposed)
			{
				return;
			}

			_gridLayoutSaveTimer.Stop();
			_gridLayoutSaveTimer.Start();
		}

		private void GridLayoutSaveTimer_Tick(object sender, EventArgs e)
		{
			_gridLayoutSaveTimer.Stop();
			SaveGridLayout();
		}

		private void SaveGridLayout()
		{
			if (_restoringGridLayout || _viewModel?.Settings == null)
			{
				return;
			}

			_gridLayoutSaveTimer?.Stop();

			bool findPanelVisible = gridView.IsFindPanelVisible;

			gridView.OptionsFind.AlwaysVisible = false;

			try
			{
				using (var stream = new MemoryStream())
				{
					gridView.SaveLayoutToStream(stream);
					_viewModel.Settings.DockPanelLayouts[GridLayoutKey] = Encoding.UTF8.GetString(stream.ToArray());
				}
				_viewModel.Settings.DockPanelLayouts[GridColumnWidthsKey] = DevExpressGridLayoutPersistence.SerializeColumnWidths(gridView);
			}
			catch
			{
				_viewModel.Settings.DockPanelLayouts.Remove(GridLayoutKey);
				_viewModel.Settings.DockPanelLayouts.Remove(GridColumnWidthsKey);
			}

			_viewModel.Settings.DockPanelLayouts[GridFindPanelVisibleKey] = findPanelVisible.ToString();

			SaveGridSort();
			SaveModViewMode();
			SaveCategoryTreeLayout();
			_viewModel.Settings.Save();
		}

		/// <summary>
		/// Flushes any pending Mods grid layout change to persistent settings.
		/// </summary>
		internal void SavePersistedLayout()
		{
			SaveGridLayout();
		}

		private void SaveGridSort()
		{
			string sortSignature = GetGridSortSignature();
			if (string.IsNullOrEmpty(sortSignature))
				_viewModel.Settings.DockPanelLayouts.Remove(GridSortKey);
			else
				_viewModel.Settings.DockPanelLayouts[GridSortKey] = sortSignature;
		}

		private string GetGridSortSignature()
		{
			List<string> parts = new List<string>();
			foreach (GridColumnSortInfo sortInfo in gridView.SortInfo)
			{
				if (sortInfo.Column == null || sortInfo.SortOrder == DevExpress.Data.ColumnSortOrder.None) continue;
				parts.Add(sortInfo.Column.FieldName + "|" + sortInfo.SortOrder);
			}
			return string.Join(";", parts);
		}
		protected override void OnClosed(EventArgs e)
		{
			_gridLayoutSaveTimer?.Stop();
			SaveGridLayout();
			base.OnClosed(e);
		}

		private void DisposePerformanceResources()
		{
			ModUninstallHistory.Changed -= ModUninstallHistory_Changed;
			if (_gridLayoutSaveTimer != null)
			{
				_gridLayoutSaveTimer.Stop();
				_gridLayoutSaveTimer.Tick -= GridLayoutSaveTimer_Tick;
			}

			DisposeFont(_gridRegularFont);
			DisposeFont(_gridBoldFont);
			DisposeFont(_gridUnderlineFont);
			DisposeFont(_gridBoldUnderlineFont);
			DisposeFont(_gridSecondaryFont);
			DisposeFont(_gridSecondaryBoldFont);
			DisposeFont(_gridHeaderFont);
			DisposeFont(_gridBadgeFont);

			foreach (Font retiredFont in _retiredGridFonts)
				DisposeFont(retiredFont);

			_retiredGridFonts.Clear();

			_gridRegularFont = null;
			_gridBoldFont = null;
			_gridUnderlineFont = null;
			_gridBoldUnderlineFont = null;
			_gridSecondaryFont = null;
			_gridSecondaryBoldFont = null;
			_gridHeaderFont = null;
			_gridBadgeFont = null;

			_endorsedYesImage?.Dispose();
			_endorsedNoImage?.Dispose();
			_modInstalledDisabledIcon?.Dispose();
			_modInstalledActiveIcon?.Dispose();
			_warningIcon?.Dispose();
			_inlineEditIcon?.Dispose();
			_inlineAcceptIcon?.Dispose();
			_inlineCancelIcon?.Dispose();

			_endorsedYesImage = null;
			_endorsedNoImage = null;
			_modInstalledDisabledIcon = null;
			_modInstalledActiveIcon = null;
			_warningIcon = null;
			_inlineEditIcon = null;
			_inlineAcceptIcon = null;
			_inlineCancelIcon = null;

			ClearGridPopupItems();
			_gridPopupMenu?.Dispose();
			_gridPopupMenu = null;
			ClearPopupMenuItems(popupDeactivate);

			foreach (SolidBrush brush in _categoryBrushCache.Values)
				brush.Dispose();
			_categoryBrushCache.Clear();
			_categoryColorCache.Clear();
			_categoryTextSizeCache.Clear();
			_presentationState.ClearDerivedCaches();
		}

		private enum InlineEditGlyph
		{
			Pencil,
			Accept,
			Cancel,
		}

		/// <summary>
		/// Creates the nullable signed integer editor shared by all flat-grid Sort cells.
		/// </summary>
		private void InitializeSortNumberEditor()
		{
			_sortNumberSpinEdit = new RepositoryItemSpinEdit
			{
				AutoHeight = false,
				IsFloatValue = false,
				MinValue = Int32.MinValue,
				MaxValue = Int32.MaxValue,
				AllowNullInput = DefaultBoolean.True,
				NullText = String.Empty,
				InplaceModeImmediatePostChanges = DefaultBoolean.False
			};
			gridControl.RepositoryItems.Add(_sortNumberSpinEdit);
		}

		private void InitializeInlineRenameEditor()
		{
			_renameButtonEdit = new RepositoryItemButtonEdit
			{
				AutoHeight = false,
			};
			_renameButtonEdit.ButtonClick += RenameButtonEdit_ButtonClick;
			ConfigureRenameEditorButtons(false);
			gridControl.RepositoryItems.Add(_renameButtonEdit);
		}

		private void ConfigureRenameEditorButtons(bool editing)
		{
			if (_renameButtonEdit == null) return;

			_renameButtonEdit.Buttons.Clear();
			_renameButtonEdit.TextEditStyle = editing ? TextEditStyles.Standard : TextEditStyles.DisableTextEditor;
			if (editing)
			{
				_renameButtonEdit.Buttons.Add(CreateRenameEditorButton(InlineEditGlyph.Accept, RenameButtonActionAccept, LanguageManager.Get("Mods.Rename.Accept.Tooltip", "Accept rename")));
				_renameButtonEdit.Buttons.Add(CreateRenameEditorButton(InlineEditGlyph.Cancel, RenameButtonActionCancel, LanguageManager.Get("Mods.Rename.Cancel.Tooltip", "Cancel rename")));
			}
			else
			{
				_renameButtonEdit.Buttons.Add(CreateRenameEditorButton(InlineEditGlyph.Pencil, RenameButtonActionRename, LanguageManager.Get("Mods.Rename.Name", "Rename mod")));
			}
		}

		private EditorButton CreateRenameEditorButton(InlineEditGlyph glyph, string action, string toolTip)
		{
			var button = new EditorButton(ButtonPredefines.Glyph)
			{
				Tag = action,
				ToolTip = toolTip,
			};
			button.ImageOptions.Image = GetInlineEditIcon(glyph);
			return button;
		}

		private bool IsDataRowHandle(int rowHandle)
		{
			return rowHandle >= 0;
		}

		private void DrawModNameCell(DevExpress.XtraGrid.Views.Base.RowCellCustomDrawEventArgs e)
		{
			if (!IsDataRowHandle(e.RowHandle)) return;

			int sourceRow = gridView.GetDataSourceRowIndex(e.RowHandle);
			IMod mod = sourceRow >= 0 && sourceRow < _modList.Count ? _modList[sourceRow] : null;
			if (!IsModArchiveMissing(mod)) return;

			e.DefaultDraw();
			Bitmap warningIcon = GetWarningIcon();
			int x = e.Bounds.Right - warningIcon.Width - 5;
			int y = e.Bounds.Top + (e.Bounds.Height - warningIcon.Height) / 2;
			e.Graphics.DrawImage(warningIcon, x, y, warningIcon.Width, warningIcon.Height);
			e.Handled = true;
		}

		private bool StartInlineRename(int rowHandle)
		{
			int src = gridView.GetDataSourceRowIndex(rowHandle);
			if (_viewModel == null || src < 0 || src >= _modList.Count) return false;

			GridColumn column = gridView.Columns[ColModName];
			if (column == null) return false;

			_renameMod = _modList[src];
			_renameOriginalName = _renameMod.ModName ?? string.Empty;
			_renameRowHandle = rowHandle;
			_renamingModName = true;
			_cancelRenameEdit = false;
			_refreshAfterRename = false;
			_suppressNextDoubleClick = true;
			gridControl.Cursor = Cursors.Default;

			ConfigureRenameEditorButtons(true);
			gridView.MakeRowVisible(rowHandle, false);
			gridView.FocusedRowHandle = rowHandle;
			gridView.FocusedColumn = column;
			gridView.ShowEditor();
			if (gridView.ActiveEditor == null)
			{
				EndInlineRename();
				return false;
			}

			return true;
		}

		private void GridView_ShowingEditor(object sender, CancelEventArgs e)
		{
			long editorSession = ++_editorSessionGeneration;
			if (gridView.FocusedRowHandle == DevExpress.XtraGrid.GridControl.AutoFilterRowHandle)
			{
				InvalidateQueuedFocusFirstVisibleDataRow();
				InvalidateSortNumberEditSession();
				e.Cancel = false;
				return;
			}

			if (gridView.FocusedColumn != null && gridView.FocusedColumn.FieldName == ColSortNumber && IsDataRowHandle(gridView.FocusedRowHandle))
			{
				_sortEditMod = GetModForRowHandle(gridView.FocusedRowHandle);
				_sortEditOriginalValue = _viewModel?.GetModSortNumber(_sortEditMod);
				_editingSortNumber = _sortEditMod != null;
				_sortEditSessionGeneration = _editingSortNumber ? editorSession : 0;
				e.Cancel = !_editingSortNumber;
				return;
			}

			InvalidateSortNumberEditSession();
			if (gridView.FocusedColumn == null || gridView.FocusedColumn.FieldName != ColModName || !IsDataRowHandle(gridView.FocusedRowHandle))
			{
				e.Cancel = true;
				return;
			}

			if (_testingRenameButtonHit)
			{
				e.Cancel = false;
				return;
			}

			e.Cancel = !_renamingModName || gridView.FocusedRowHandle != _renameRowHandle;
		}

		private void GridView_ShownEditor(object sender, EventArgs e)
		{
			if (_editingSortNumber || gridView.FocusedRowHandle == DevExpress.XtraGrid.GridControl.AutoFilterRowHandle) return;

			_renameActiveEditor = gridView.ActiveEditor as Control;
			if (_renameActiveEditor != null)
				_renameActiveEditor.KeyDown += RenameEditor_KeyDown;

			ButtonEdit buttonEdit = gridView.ActiveEditor as ButtonEdit;
			if (!_renamingModName)
			{
				if (buttonEdit != null)
					buttonEdit.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
				return;
			}

			if (buttonEdit != null)
			{
				buttonEdit.Properties.TextEditStyle = TextEditStyles.Standard;
				buttonEdit.Properties.Buttons.Clear();
				buttonEdit.Properties.Buttons.Add(CreateRenameEditorButton(InlineEditGlyph.Accept, RenameButtonActionAccept, LanguageManager.Get("Mods.Rename.Accept.Tooltip", "Accept rename")));
				buttonEdit.Properties.Buttons.Add(CreateRenameEditorButton(InlineEditGlyph.Cancel, RenameButtonActionCancel, LanguageManager.Get("Mods.Rename.Cancel.Tooltip", "Cancel rename")));
			}

			TextEdit textEdit = gridView.ActiveEditor as TextEdit;
			if (textEdit != null)
				textEdit.SelectAll();
		}

		private void GridView_HiddenEditor(object sender, EventArgs e)
		{
			if (_editingSortNumber)
			{
				// CustomUnboundColumnData can complete as the editor is being hidden.
				// Clear only the session that scheduled this callback; a newer editor may already be active.
				long closingSession = _sortEditSessionGeneration;
				BeginInvoke((MethodInvoker)(() => EndSortNumberEdit(closingSession)));
				return;
			}

			if (_renameActiveEditor != null)
			{
				_renameActiveEditor.KeyDown -= RenameEditor_KeyDown;
				_renameActiveEditor = null;
			}

			if (!_renamingModName) return;

			int rowHandle = _renameRowHandle;
			bool refresh = _refreshAfterRename;
			EndInlineRename();

			if (refresh)
				gridControl.RefreshDataSource();
			if (rowHandle >= 0)
				gridView.InvalidateRow(rowHandle);
		}

		/// <summary>
		/// Commits the current flat-grid Sort edit against the mod identity captured before any resort can occur.
		/// </summary>
		private void CommitSortNumberValue(object value)
		{
			IMod mod = _sortEditMod;
			if (!_editingSortNumber || mod == null) return;

			int? sortNumber;
			if (!TryReadSortNumber(value, out sortNumber))
			{
				ShowSortNumberValidationError();
				_gridModListSurface.RefreshData();
				return;
			}

			if (sortNumber == _sortEditOriginalValue)
				return;

			ModGridViewState state = CaptureModGridViewState();
			if (!TryPersistSortNumber(mod, sortNumber))
			{
				_gridModListSurface.RefreshData();
				RestoreModGridViewState(state, false);
				return;
			}

			_gridModListSurface.RefreshData();
			_categoryModListSurface?.RefreshMod(mod, ColSortNumber);
			RestoreModGridViewState(state, false);
		}

		/// <summary>
		/// Persists one Sort edit and reports storage failures without leaving an uncommitted value visible.
		/// </summary>
		private bool TryPersistSortNumber(IMod mod, int? sortNumber)
		{
			try
			{
				_viewModel.SetModSortNumber(mod, sortNumber);
				return true;
			}
			catch (Exception ex)
			{
				string message = LanguageManager.Get("Mods.SortNumber.SaveFailed.Message", "NMM couldn't save the Sort number. The previous value has been restored.");
				if (!String.IsNullOrWhiteSpace(ex.Message))
					message += Environment.NewLine + Environment.NewLine + ex.Message;
				XtraMessageBox.Show(this, message, LanguageManager.Get("Common.Dialog.ErrorTitle", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
				return false;
			}
		}

		/// <summary>
		/// Converts a SpinEdit value to the nullable signed integer Sort contract.
		/// </summary>
		private static bool TryReadSortNumber(object value, out int? sortNumber)
		{
			sortNumber = null;
			if (value == null || value == DBNull.Value || String.IsNullOrWhiteSpace(Convert.ToString(value)))
				return true;

			try
			{
				decimal numeric = Convert.ToDecimal(value, CultureInfo.CurrentCulture);
				if (numeric != Decimal.Truncate(numeric) || numeric < Int32.MinValue || numeric > Int32.MaxValue)
					return false;
				sortNumber = Decimal.ToInt32(numeric);
				return true;
			}
			catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is OverflowException)
			{
				return false;
			}
		}

		/// <summary>
		/// Reads a previously resolved Sort value used by custom comparison and rollback paths.
		/// </summary>
		private static int? ReadSortNumber(object value)
		{
			int? sortNumber;
			return TryReadSortNumber(value, out sortNumber) ? sortNumber : null;
		}

		/// <summary>
		/// Shows the localized validation message for an invalid Sort-number edit.
		/// </summary>
		private void ShowSortNumberValidationError()
		{
			XtraMessageBox.Show(this,
				LanguageManager.Get("Mods.SortNumber.Invalid.Message", "Enter a whole number between -2147483648 and 2147483647, or leave the cell blank."),
				LanguageManager.Get("Common.Dialog.ErrorTitle", "Error"),
				MessageBoxButtons.OK, MessageBoxIcon.Error);
		}

		/// <summary>
		/// Clears the captured flat-grid Sort edit only when the deferred callback still owns the active session.
		/// </summary>
		private void EndSortNumberEdit(long sessionGeneration)
		{
			if (!_editingSortNumber || _sortEditSessionGeneration != sessionGeneration) return;
			InvalidateSortNumberEditSession();
		}

		/// <summary>
		/// Invalidates stale Sort-edit state before another editor session becomes authoritative.
		/// </summary>
		private void InvalidateSortNumberEditSession()
		{
			_editingSortNumber = false;
			_sortEditMod = null;
			_sortEditOriginalValue = null;
			_sortEditSessionGeneration = 0;
		}

		private void RenameEditor_KeyDown(object sender, KeyEventArgs e)
		{
			if (!_renamingModName)
			{
				if (e.KeyCode == Keys.F2)
				{
					int rowHandle = GetKeyboardRenameRowHandle();
					if (rowHandle >= 0)
					{
						e.Handled = true;
						e.SuppressKeyPress = true;
						gridView.HideEditor();
						BeginInvoke((MethodInvoker)(() => StartInlineRename(rowHandle)));
					}
				}
				else if (e.KeyCode == Keys.Escape)
				{
					e.Handled = true;
					e.SuppressKeyPress = true;
					gridView.HideEditor();
				}
				return;
			}

			if (e.KeyCode == Keys.Enter)
			{
				e.Handled = true;
				e.SuppressKeyPress = true;
				CommitActiveInlineRename();
			}
			else if (e.KeyCode == Keys.Escape)
			{
				e.Handled = true;
				e.SuppressKeyPress = true;
				CancelActiveInlineRename();
			}
		}

		private void RenameButtonEdit_ButtonClick(object sender, ButtonPressedEventArgs e)
		{
			string action = e.Button.Tag as string;
			if (String.Equals(action, RenameButtonActionAccept, StringComparison.Ordinal))
			{
				CommitActiveInlineRename();
				return;
			}

			if (String.Equals(action, RenameButtonActionCancel, StringComparison.Ordinal))
			{
				CancelActiveInlineRename();
				return;
			}

			if (String.Equals(action, RenameButtonActionRename, StringComparison.Ordinal))
			{
				int rowHandle = gridView.FocusedRowHandle;
				gridView.HideEditor();
				BeginInvoke((MethodInvoker)(() => StartInlineRename(rowHandle)));
			}
		}

		private void CommitActiveInlineRename()
		{
			if (!_renamingModName) return;
			gridView.PostEditor();
			gridView.CloseEditor();
		}

		private void CancelActiveInlineRename()
		{
			if (!_renamingModName) return;
			_cancelRenameEdit = true;
			gridView.HideEditor();
		}

		private void CommitInlineRenameValue(int listSourceRowIndex, object value)
		{
			if (!_renamingModName || _cancelRenameEdit) return;

			IMod mod = _renameMod;
			if (mod == null && listSourceRowIndex >= 0 && listSourceRowIndex < _modList.Count)
				mod = _modList[listSourceRowIndex];

			string newName = (value == null ? string.Empty : value.ToString()).Trim();
			if (mod != null && !string.IsNullOrEmpty(newName) &&
				!string.Equals(newName, _renameOriginalName, StringComparison.Ordinal))
			{
				_viewModel.UpdateModName(mod, newName);
				_refreshAfterRename = true;
			}
		}

		private void EndInlineRename()
		{
			if (_renameActiveEditor != null)
			{
				_renameActiveEditor.KeyDown -= RenameEditor_KeyDown;
				_renameActiveEditor = null;
			}

			_renameMod = null;
			_renameOriginalName = null;
			_renameRowHandle = DevExpress.XtraGrid.GridControl.InvalidRowHandle;
			_renamingModName = false;
			_cancelRenameEdit = false;
			_refreshAfterRename = false;
			_suppressNextDoubleClick = false;
			ConfigureRenameEditorButtons(false);
			gridControl.Cursor = Cursors.Default;
		}

		private Bitmap GetInlineEditIcon(InlineEditGlyph glyph)
		{
			switch (glyph)
			{
				case InlineEditGlyph.Accept:
					return _inlineAcceptIcon ?? (_inlineAcceptIcon = LoadInlineEditIcon(glyph));
				case InlineEditGlyph.Cancel:
					return _inlineCancelIcon ?? (_inlineCancelIcon = LoadInlineEditIcon(glyph));
				default:
					return _inlineEditIcon ?? (_inlineEditIcon = LoadInlineEditIcon(glyph));
			}
		}

		private static Bitmap LoadInlineEditIcon(InlineEditGlyph glyph)
		{
			NmmIconAction action;
			switch (glyph)
			{
				case InlineEditGlyph.Accept:
					action = NmmIconAction.Apply;
					break;
				case InlineEditGlyph.Cancel:
					action = NmmIconAction.Cancel;
					break;
				default:
					action = NmmIconAction.Rename;
					break;
			}

			Image image = NmmIconProvider.GetBitmap(action, InlineEditIconSize, false);
			if (image != null) return new Bitmap(image);
			return CreateInlineEditIcon(glyph);
		}

		private static Bitmap CreateInlineEditIcon(InlineEditGlyph glyph)
		{
			const int sz = InlineEditIconSize;
			var bmp = new Bitmap(sz, sz);
			using (var g = Graphics.FromImage(bmp))
			{
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.Clear(Color.Transparent);
				Color fill = glyph == InlineEditGlyph.Accept ? Color.FromArgb(234, 248, 240) : Color.FromArgb(243, 246, 250);
				Color stroke = glyph == InlineEditGlyph.Accept ? Color.FromArgb(36, 163, 90) : Color.FromArgb(75, 85, 99);
				var rect = new Rectangle(2, 2, sz - 4, sz - 4);
				using (var path = GetRoundedRectPath(rect, 4))
				using (var brush = new SolidBrush(fill))
				using (var pen = new Pen(stroke, 1.4f))
				{
					g.FillPath(brush, path);
					g.DrawPath(pen, path);
				}

				using (var pen = new Pen(stroke, glyph == InlineEditGlyph.Accept ? 1.8f : 1.6f))
				{
					pen.StartCap = LineCap.Round;
					pen.EndCap = LineCap.Round;
					pen.LineJoin = LineJoin.Round;
					if (glyph == InlineEditGlyph.Accept)
					{
						g.DrawLines(pen, new[] { new PointF(5.8f, 9.1f), new PointF(8.4f, 11.6f), new PointF(13.2f, 6.6f) });
					}
					else if (glyph == InlineEditGlyph.Cancel)
					{
						g.DrawLine(pen, 6.7f, 6.7f, 11.3f, 11.3f);
						g.DrawLine(pen, 11.3f, 6.7f, 6.7f, 11.3f);
					}
					else
					{
						g.DrawPolygon(pen, new[] { new PointF(6.0f, 12.0f), new PointF(7.0f, 9.3f), new PointF(11.5f, 4.8f), new PointF(13.2f, 6.5f), new PointF(8.7f, 11.0f) });
						g.DrawLine(pen, 10.8f, 5.5f, 12.5f, 7.2f);
						g.DrawLine(pen, 6.0f, 12.0f, 8.0f, 11.3f);
					}
				}
			}
			return bmp;
		}

		private void RefreshSemanticCompatibilityIcons()
		{
			_endorsedYesImage?.Dispose();
			_endorsedNoImage?.Dispose();
			_endorsedYesImage = null;
			_endorsedNoImage = null;
			_modInstalledActiveIcon?.Dispose();
			_modInstalledDisabledIcon?.Dispose();
			_warningIcon?.Dispose();
			_inlineEditIcon?.Dispose();
			_inlineAcceptIcon?.Dispose();
			_inlineCancelIcon?.Dispose();

			_modInstalledActiveIcon = null;
			_modInstalledDisabledIcon = null;
			_warningIcon = null;
			_inlineEditIcon = null;
			_inlineAcceptIcon = null;
			_inlineCancelIcon = null;

			if (_renameButtonEdit != null)
				ConfigureRenameEditorButtons(_renamingModName);
		}

		private void GridView_DoubleClick(object sender, EventArgs e)
		{
			if (_suppressNextDoubleClick) { _suppressNextDoubleClick = false; return; }
			if (_renamingModName) return;

			var info = gridView.CalcHitInfo(gridView.GridControl.PointToClient(Control.MousePosition));
			if (info.HitTest == GridHitTest.ColumnEdge && info.Column != null)
			{
				BestFitColumn(info.Column);
				return;
			}

			if (info.InRowCell && info.Column != null && info.Column.FieldName == ColSortNumber)
				return;

			if (info.InRow || info.InRowCell)
				ToggleSelectedMod();
		}

		private void GridView_KeyDown(object sender, KeyEventArgs e)
		{
			if (_renamingModName) return;
			if (_editingSortNumber) return;
			if (e.KeyCode == Keys.F2 && TryStartModNameRenameFromKeyboard()) { e.Handled = true; return; }
			if (e.KeyCode == Keys.Return) { e.Handled = true; ToggleSelectedMod(); return; }
			if (e.KeyCode == Keys.Delete) { e.Handled = true; DeleteSelectedModsFromKey(); return; }
			if (e.KeyData == (Keys.Control | Keys.F)) { SetTextBoxFocus?.Invoke(this, e); return; }

			if (!e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.Home)
			{
				int rowHandle = GetFirstVisibleDataRowHandle();
				if (rowHandle >= 0) { FocusGridRow(rowHandle); e.Handled = true; }
				return;
			}
			if (!e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.End)
			{
				int rowHandle = GetLastVisibleDataRowHandle();
				if (rowHandle >= 0) { FocusGridRow(rowHandle); e.Handled = true; }
				return;
			}
			if (!e.Control && !e.Alt && !e.Shift && e.KeyCode >= Keys.A && e.KeyCode <= Keys.Z)
			{
				char letter = (char)e.KeyCode;
				if (NavigateToModByLetter(letter))
					e.Handled = true;
			}
		}

		private bool TryStartModNameRenameFromKeyboard()
		{
			int rowHandle = GetKeyboardRenameRowHandle();
			return rowHandle >= 0 && StartInlineRename(rowHandle);
		}

		private int GetKeyboardRenameRowHandle()
		{
			int rowHandle = GetSelectedModNameRowHandle();
			return rowHandle >= 0 ? rowHandle : GetHoveredModNameRowHandle();
		}

		private int GetSelectedModNameRowHandle()
		{
			int[] rows = gridView.GetSelectedRows();
			if (rows == null || rows.Length == 0)
				return DevExpress.XtraGrid.GridControl.InvalidRowHandle;

			int focusedRowHandle = gridView.FocusedRowHandle;
			foreach (int rowHandle in rows)
			{
				if (rowHandle == focusedRowHandle && IsDataRowHandle(rowHandle))
					return rowHandle;
			}

			foreach (int rowHandle in rows)
			{
				if (IsDataRowHandle(rowHandle))
					return rowHandle;
			}

			return DevExpress.XtraGrid.GridControl.InvalidRowHandle;
		}

		private bool TryStartHoveredModNameRename()
		{
			int rowHandle = GetHoveredModNameRowHandle();
			return rowHandle >= 0 && StartInlineRename(rowHandle);
		}

		private int GetHoveredModNameRowHandle()
		{
			Point clientPoint = gridControl.PointToClient(Control.MousePosition);
			var hit = gridView.CalcHitInfo(clientPoint);
			if (!hit.InRowCell || !IsDataRowHandle(hit.RowHandle) || hit.Column == null || hit.Column.FieldName != ColModName)
				return DevExpress.XtraGrid.GridControl.InvalidRowHandle;

			return hit.RowHandle;
		}

		private void DeleteSelectedModsFromKey()
		{
			if (_viewModel == null || !_viewModel.DeleteModCommand.CanExecute) return;

			var mods = SelectedMods;
			if (mods.Count == 0) return;
			if (!ConfirmModFileDeletion(mods)) return;
			if (!ConfirmMissingArchiveUninstall(mods)) return;

			DeactivateAllMods(mods, true, true, false);

			var oclMods = new ThreadSafeObservableList<IMod>(mods);
			_viewModel.DeleteMultipleMods(new ReadOnlyObservableList<IMod>(oclMods), true, true, false);
		}

		// ── keyboard navigation & row focus helpers ─────────────────────────────────────

		private void FocusGridRow(int rowHandle)
		{
			if (rowHandle < 0) return;
			gridView.ClearSelection();
			gridView.FocusedRowHandle = rowHandle;
			gridView.SelectRow(rowHandle);
			gridView.MakeRowVisible(rowHandle, false);
		}

		private int GetFirstVisibleDataRowHandle()
		{
			for (int i = 0; i < gridView.RowCount; i++)
			{
				int h = gridView.GetVisibleRowHandle(i);
				if (h >= 0)
					return h;
			}
			return DevExpress.XtraGrid.GridControl.InvalidRowHandle;
		}

		private int GetLastVisibleDataRowHandle()
		{
			for (int i = gridView.RowCount - 1; i >= 0; i--)
			{
				int h = gridView.GetVisibleRowHandle(i);
				if (h >= 0)
					return h;
			}
			return DevExpress.XtraGrid.GridControl.InvalidRowHandle;
		}

		/// <summary>
		/// Focuses the first visible data row whose mod name begins with <paramref name="letter"/>.
		/// Returns true when a match is found.
		/// </summary>
		private bool NavigateToModByLetter(char letter)
		{
			for (int i = 0; i < gridView.RowCount; i++)
			{
				int rowHandle = gridView.GetVisibleRowHandle(i);
				if (rowHandle < 0) continue;
				int src = gridView.GetDataSourceRowIndex(rowHandle);
				if (src < 0 || src >= _modList.Count) continue;
				string modName = _modList[src].ModName;
				if (!string.IsNullOrEmpty(modName) && char.ToUpperInvariant(modName[0]) == letter)
				{
					FocusGridRow(rowHandle);
					return true;
				}
			}
			return false;
		}

		// ── column auto-fit toggle ─────────────────────────────────────────────────────

		/// <summary>
		/// Toggles auto-fit for <paramref name="column"/>. First double-click saves the current
		/// width and applies BestFit; a second double-click restores the saved width.
		/// </summary>
		private void GridView_EndSorting(object sender, EventArgs e)
		{
			string sortSignature = GetGridSortSignature();
			bool sortChanged = !string.Equals(_lastGridSortSignature, sortSignature, StringComparison.Ordinal);
			_lastGridSortSignature = sortSignature;

			QueueGridLayoutSave();
			if (_focusTopRowAfterSorting && sortChanged && !_restoringGridLayout && !_restoringGridSort)
			{
				int rowHandle = GetFirstVisibleDataRowHandle();
				if (rowHandle >= 0)
					FocusGridRow(rowHandle);
			}
		}

		private void SetFocusTopRowAfterSorting(bool enabled, bool save)
		{
			_focusTopRowAfterSorting = enabled;
			if (_focusTopRowAfterSortingMenuItem != null)
				_focusTopRowAfterSortingMenuItem.Down = enabled;
			SaveGridDisplayOption(GridFocusTopAfterSortKey, enabled, save);
		}

		private void SetFocusTopRowAfterInstallDateChange(bool enabled, bool save)
		{
			_focusTopRowAfterInstallDateChange = enabled;
			if (_focusTopRowAfterInstallDateChangeMenuItem != null)
				_focusTopRowAfterInstallDateChangeMenuItem.Down = enabled;
			SaveGridDisplayOption(GridFocusTopAfterInstallDateChangeKey, enabled, save);
		}

		/// <summary>
		/// Rebuilds the visible Mod Manager toolbar in the canonical order after all dynamic
		/// toolbar items have been created.
		/// </summary>
		private void RebuildToolbarLinks()
		{
			barModActions.ClearLinks();

			AddToolbarLink(tsbAddMod);
			AddToolbarLink(tsbActivate);
			AddToolbarLink(tsbDeactivate);
			AddToolbarLink(_toolbarSeparatorAfterDisable);
			AddToolbarLink(tsbTagMod);
			AddToolbarLink(tsbModOnlineChecks);
			AddToolbarLink(tsbToggleEndorse);
			AddToolbarLink(_toolbarSeparatorAfterEndorse);
			AddToolbarLink(tsbResetCategories);
			AddToolbarLink(tsbSwitchView);
			AddToolbarLink(_toolbarSeparatorAfterCategoryView);
			AddToolbarLink(tsbShowUpdatesOnly);
			AddToolbarLink(tsbExportModList);
			AddToolbarLink(tsbSkyrimDownloads);
			AddToolbarLink(_toolbarPositionButton);
			AddToolbarLink(_displayOptionsButton);
		}

		/// <summary>
		/// Adds one item to the Mod Manager action bar.
		/// </summary>
		/// <param name="item">The toolbar item to add.</param>
		private void AddToolbarLink(BarItem item)
		{
			if (item != null)
				barModActions.AddItem(item);
		}

		/// <summary>
		/// Creates the explicit visual separators used by the Mod Manager toolbar.
		/// </summary>
		private void InitializeToolbarSeparators()
		{
			_toolbarSeparatorAfterDisable = CreateToolbarSeparator();
			_toolbarSeparatorAfterEndorse = CreateToolbarSeparator();
			_toolbarSeparatorAfterCategoryView = CreateToolbarSeparator();
			UpdateToolbarSeparators(_toolbarPositionLeft);
		}

		/// <summary>
		/// Creates a skin-aware static separator that remains visible in both horizontal and vertical toolbar layouts.
		/// </summary>
		private BarStaticItem CreateToolbarSeparator()
		{
			return new BarStaticItem
			{
				Manager = barManagerMods,
				AutoSize = BarStaticItemSize.Content,
				Border = BorderStyles.NoBorder,
				PaintStyle = BarItemPaintStyle.Caption,
				ShowInCustomizationForm = false
			};
		}

		/// <summary>
		/// Updates toolbar separators so they are vertical in the top toolbar and horizontal in the side toolbar.
		/// </summary>
		/// <param name="left">Whether the toolbar is currently docked on the left.</param>
		private void UpdateToolbarSeparators(bool left)
		{
			string caption = left ? GetSideToolbarSeparatorCaption() : "│";

			if (_toolbarSeparatorAfterDisable != null)
				_toolbarSeparatorAfterDisable.Caption = caption;
			if (_toolbarSeparatorAfterEndorse != null)
				_toolbarSeparatorAfterEndorse.Caption = caption;
			if (_toolbarSeparatorAfterCategoryView != null)
				_toolbarSeparatorAfterCategoryView.Caption = caption;
		}

		private static string GetSideToolbarSeparatorCaption()
		{
			int glyphCount;
			switch (NmmIconProvider.GetButtonPresentation(NmmButtonPresentationScope.Mods))
			{
				case NmmButtonPresentation.IconsOnly:
					glyphCount = Math.Max(3, NmmIconProvider.CurrentIconSize / 6);
					break;
				case NmmButtonPresentation.TextOnly:
					glyphCount = 8;
					break;
				default:
					glyphCount = Math.Max(7, 5 + NmmIconProvider.CurrentIconSize / 4);
					break;
			}

			return new string('─', glyphCount);
		}

		/// <summary>
		/// Adds the toolbar-position action to the right side of the DevExpress mod toolbar.
		/// </summary>
		private void InitializeToolbarPositionButton()
		{
			_toolbarPositionButton = new BarButtonItem(barManagerMods, LanguageManager.Get("Mods.ToolbarLayout.Name", "Toolbar Layout"))
			{
				Alignment = BarItemLinkAlignment.Right,
				Hint = LanguageManager.Get("Mods.ToolbarLayout.MoveLeft.Tooltip", "Toolbar Layout – move to Left"),
				PaintStyle = BarItemPaintStyle.CaptionGlyph
			};
			NmmIconProvider.Bind(_toolbarPositionButton, NmmIconAction.Layout);
			_toolbarPositionButton.ItemClick += (sender, args) => SetToolbarPosition(!_toolbarPositionLeft, true);
		}

		/// <summary>
		/// Moves the DevExpress mod toolbar between the top and left edges and optionally persists the choice.
		/// </summary>
		/// <param name="left">Whether the toolbar should be docked on the left.</param>
		/// <param name="save">Whether the choice should be persisted.</param>
		private void SetToolbarPosition(bool left, bool save)
		{
			_toolbarPositionLeft = left;

			barManagerMods.BeginUpdate();
			try
			{
				barModActions.OptionsBar.RotateWhenVertical = false;
				barModActions.OptionsBar.UseWholeRow = !left;
				barModActions.DockStyle = left ? BarDockStyle.Left : BarDockStyle.Top;
				barModActions.DockCol = 0;
				barModActions.DockRow = 0;
				barModActions.Visible = true;
				NmmIconProvider.BindBar(barModActions, NmmButtonPresentationScope.Mods, left);
				UpdateToolbarSeparators(left);

				if (_toolbarPositionButton != null)
				{
					_toolbarPositionButton.Caption = LanguageManager.Get("Mods.ToolbarLayout.Name", "Toolbar Layout");
					_toolbarPositionButton.Hint = left ? LanguageManager.Get("Mods.ToolbarLayout.MoveTop.Tooltip", "Toolbar Layout – move to Top") : LanguageManager.Get("Mods.ToolbarLayout.MoveLeft.Tooltip", "Toolbar Layout – move to Left");
				}
			}
			finally
			{
				barManagerMods.EndUpdate();
			}

			if (left)
				barDockControlLeft.BringToFront();
			else
				barDockControlTop.BringToFront();

			PerformLayout();
			SaveGridDisplayOption(GridToolbarPositionKey, left, save);
		}

		private void ToggleSelectedMod()
		{
			ToggleMod(SelectedMod);
		}

		/// <summary>
		/// Toggles activation for the specified mod without depending on the current UI focus.
		/// </summary>
		private void ToggleMod(IMod mod)
		{
			if (mod == null || _viewModel == null || _viewModel.IsInstalledDirectMod(mod)) return;
			SetCommandExecutableStatus();
			bool active = _viewModel.VirtualModActivator.ActiveModList
				.Contains(Path.GetFileName(mod.Filename).ToLowerInvariant());
			if (active)
				_viewModel.DisableModCommand.Execute(new List<IMod> { mod });
			else
				_viewModel.ActivateModCommand.Execute(new List<IMod> { mod });
		}

		// ── Context menu (popup) ─────────────────────────────────────────────

		/// <summary>
		/// Builds and shows the DevExpress row popup for the currently selected mod or mod set.
		/// </summary>
		private void gridView_PopupMenuShowing(object sender, DevExpress.XtraGrid.Views.Grid.PopupMenuShowingEventArgs e)
		{
			if (e.MenuType != GridMenuType.Row) return;

			int rowHandle = e.HitInfo.RowHandle;
			bool wasSelected = gridView.IsRowSelected(rowHandle);
			if (!wasSelected)
			{
				gridView.ClearSelection();
				gridView.SelectRow(rowHandle);
			}

			gridView.FocusedRowHandle = rowHandle;
			if (SelectedMod == null) return;
			ShowCurrentModContextMenu();
			e.Allow = false;
		}

		/// <summary>
		/// Builds and shows the shared mod context menu for the current selection, regardless of active frontend.
		/// </summary>
		private void ShowCurrentModContextMenu()
		{
			IMod mod = SelectedMod;
			if (mod == null) return;

			List<IMod> mods = SelectedMods;
			if (mods.Count == 0) mods = new List<IMod> { mod };
			bool singleMod = mods.Count == 1;
			bool active = IsModActive(mod);
			bool installed = IsModInstalled(mod);
			bool directInstalled = installed && _viewModel.IsInstalledDirectMod(mod);

			EnsureGridPopupMenu();
			ClearGridPopupItems();

			BarButtonItem itemHeader = CreatePopupButton(Path.GetFileName(mod.Filename), Properties.Resources.document_save, null);
			itemHeader.Enabled = false;
			_gridPopupMenu.AddItem(itemHeader);

			if (singleMod)
			{
				if (!installed)
				{
					AddGridPopupItem(CreatePopupButton(LanguageManager.Get("Mods.Context.InstallActivate.Name", "Install and activate"), NmmIconAction.InstallEnable,
						() => _viewModel?.ActivateModCommand.Execute(new List<IMod> { mod })), true);

					if (_viewModel?.ModManager?.GameMode?.SupportsGameRootModInstall == true)
					{
						string gameModeName = _viewModel.ModManager.GameMode.Name;
						if (String.IsNullOrWhiteSpace(gameModeName)) gameModeName = "game";
						AddGridPopupItem(CreatePopupButton(String.Format(LanguageManager.GetFormat("Mods.Context.InstallGameRoot.Name", "Install to {0} root (eg. SKSE)"), gameModeName), NmmIconAction.InstallRoot,
							() => _viewModel?.ActivateModInGameRoot(mod)));
					}
				}
				else if (!active && !directInstalled)
				{
					AddGridPopupItem(CreatePopupButton(LanguageManager.Get("Mods.Context.Activate.Name", "Activate"), NmmIconAction.InstallEnable,
						() => _viewModel?.ActivateModCommand.Execute(new List<IMod> { mod })), true);
				}
				else
				{
					if (!directInstalled)
						AddGridPopupItem(CreatePopupButton(LanguageManager.Get("Mods.Context.Deactivate.Name", "Deactivate"), NmmIconAction.Disable,
							() => _viewModel?.DisableModCommand.Execute(new List<IMod> { mod })), true);
					if (HasUsableSourceArchive(mod))
						AddGridPopupItem(CreatePopupButton(LanguageManager.Get("Mods.Context.Reinstall.Name", "Reinstall Mod"), NmmIconAction.Reinstall,
							() => _viewModel?.ReinstallMod(mod, null)));
				}
			}
			else
			{
				if (mods.All(HasUsableSourceArchive))
					AddGridPopupItem(CreatePopupButton(LanguageManager.Get("Mods.Context.ReinstallMultiple.Name", "Reinstall Mod/s"), NmmIconAction.Reinstall,
						() => _viewModel?.ReinstallMultipleMods(mods)), true);
			}

			AddOppositeInstallMethodSubmenu(mods, installed);

			BarSubItem itemUninstall = CreatePopupSubItem(LanguageManager.Get("Mods.Context.UninstallDelete.Name", "Uninstall or Delete"), NmmIconAction.Uninstall);
			if (singleMod)
			{
				itemUninstall.AddItem(CreatePopupButton(LanguageManager.Get("Mods.Context.FromActiveProfile.Name", "From active profile"), NmmIconAction.Uninstall, () =>
				{
					if (_viewModel != null && ConfirmMissingArchiveUninstall(mods))
						_viewModel.DeactivateMod(mod);
				}));
				itemUninstall.AddItem(CreatePopupButton(LanguageManager.Get("Mods.Context.FromAllProfiles.Name", "From all profiles"), NmmIconAction.Uninstall, () =>
				{
					if (_viewModel == null || !ConfirmMissingArchiveUninstall(mods)) return;
					IBackgroundTaskSet btsDeactivate = _viewModel.ModManager.DeactivateMod(mod, _viewModel.ModManager.ActiveMods);
					if (btsDeactivate != null)
					{
						btsDeactivate.TaskSetCompleted += (taskSender, taskArgs) =>
						{
							if (!taskArgs.Success) return;
							if (InvokeRequired)
								Invoke((MethodInvoker)(() => UninstallModFromProfiles?.Invoke(this, new ModEventArgs(mod))));
							else
								UninstallModFromProfiles?.Invoke(this, new ModEventArgs(mod));
						};
						_viewModel.ModManager.ModActivationMonitor.AddActivity(btsDeactivate);
					}
					else
					{
						UninstallModFromProfiles?.Invoke(this, new ModEventArgs(mod));
					}
				}));

				BarButtonItem deleteItem = CreatePopupButton(LanguageManager.Get("Mods.Context.DeletePermanently.Name", "Delete mod (permanently) and uninstall."), NmmIconAction.Delete, () =>
				{
					if (_viewModel == null) return;
					if (!ConfirmModFileDeletion(mods) || !ConfirmMissingArchiveUninstall(mods)) return;

					IBackgroundTaskSet btsDeactivate = _viewModel.ModManager.DeactivateMod(mod, _viewModel.ModManager.ActiveMods);
					Action deleteAfterDeactivate = () =>
					{
						UninstallModFromProfiles?.Invoke(this, new ModEventArgs(mod));
						var oclMods = new ThreadSafeObservableList<IMod>(mods);
						_viewModel.DeleteMultipleMods(new ReadOnlyObservableList<IMod>(oclMods), true, true, false);
					};

					if (btsDeactivate != null)
					{
						btsDeactivate.TaskSetCompleted += (taskSender, taskArgs) =>
						{
							if (!taskArgs.Success)
							{
								System.Diagnostics.Trace.TraceError("Delete stopped while uninstalling '{0}' ({1}): {2}",
									mod.ModName, mod.Filename, taskArgs.Message);
								TaskSet_TaskSetCompleted(taskSender, taskArgs);
								return;
							}
							if (InvokeRequired) Invoke((MethodInvoker)(() => deleteAfterDeactivate()));
							else deleteAfterDeactivate();
						};
						_viewModel.ModManager.ModActivationMonitor.AddActivity(btsDeactivate);
					}
					else
					{
						deleteAfterDeactivate();
					}
				});
				BarItemLink deleteLink = itemUninstall.AddItem(deleteItem);
				deleteLink.BeginGroup = true;
			}
			else
			{
				itemUninstall.AddItem(CreatePopupButton(LanguageManager.Get("Mods.Context.FromActiveProfile.Name", "From active profile"), NmmIconAction.Uninstall, () =>
				{
					if (_viewModel != null && ConfirmMissingArchiveUninstall(mods))
						_viewModel.DeactivateSelectedMods(mods);
				}));
				BarButtonItem deleteItem = CreatePopupButton(LanguageManager.Get("Mods.Context.DeletePermanently.Name", "Delete mod (permanently) and uninstall."),
					NmmIconAction.Delete, DeleteSelectedModsFromKey);
				itemUninstall.AddItem(deleteItem).BeginGroup = true;
			}
			AddGridPopupItem(itemUninstall);

			BarSubItem itemWarnings = CreatePopupSubItem(LanguageManager.Get("Mods.Context.UpdateWarnings.Name", "Mod Update Warnings"), NmmIconAction.Warning);
			BuildUpdateWarningsSubmenu(itemWarnings, mods);
			if (itemWarnings.ItemLinks.Count > 0) AddGridPopupItem(itemWarnings);

			BarSubItem itemChecks = CreatePopupSubItem(LanguageManager.Get("Mods.Context.UpdateChecksRename.Name", "Mod Update Checks and Automatic Mod Rename"), NmmIconAction.CheckUpdates);
			BuildUpdateChecksSubmenu(itemChecks, mods);
			if (itemChecks.ItemLinks.Count > 0) AddGridPopupItem(itemChecks);

			if (_viewModel?.CategoryManager != null)
			{
				BarSubItem itemMoveTo = CreatePopupSubItem(LanguageManager.Get("Mods.Context.MoveTo.Name", "Move to"), NmmIconAction.Categories);
				foreach (IModCategory cat in _viewModel.CategoryManager.Categories.OrderBy(category => category.CategoryName))
				{
					int catId = cat.Id;
					string catName = cat.CategoryName;
					itemMoveTo.AddItem(CreatePopupButton(catName, null, () => _viewModel?.SwitchModsToCategory(mods, catId)));
				}
				if (itemMoveTo.ItemLinks.Count > 0) AddGridPopupItem(itemMoveTo, true);
			}

			if (singleMod && HasUsableSourceArchive(mod))
				AddGridPopupItem(CreatePopupButton(LanguageManager.Get("Mods.Actions.ResetCache.Name", "Reset Mod Cache"), NmmIconAction.Reset, () => ResetSelectedModCache(mod)), true);

			_gridPopupMenu.ShowPopup(Control.MousePosition);
		}

		/// <summary>
		/// Adds the explicit install-method submenu opposite to the current per-game preference.
		/// </summary>
		private void AddOppositeInstallMethodSubmenu(List<IMod> p_lstMods, bool p_booFocusedModInstalled)
		{
			if (_viewModel == null || p_lstMods == null || p_lstMods.Count == 0 || !p_lstMods.All(HasUsableSourceArchive))
				return;

			ModInstallMethod explicitMethod = _viewModel.PreferredInstallMethod == ModInstallMethod.Virtual
				? ModInstallMethod.Direct
				: ModInstallMethod.Virtual;
			string caption = explicitMethod == ModInstallMethod.Direct
				? LanguageManager.Get("Mods.Context.DirectInstall.Name", "Direct Install")
				: LanguageManager.Get("Mods.Context.VirtualInstall.Name", "Virtual Install");
			BarSubItem methodMenu = CreatePopupSubItem(caption, NmmIconAction.Reinstall);

			if (p_lstMods.Count == 1)
			{
				IMod mod = p_lstMods[0];
				if (!p_booFocusedModInstalled)
				{
					methodMenu.AddItem(CreatePopupButton(LanguageManager.Get("Mods.Context.InstallActivate.Name", "Install and activate"), NmmIconAction.InstallEnable,
						() => _viewModel.ActivateMod(mod, explicitMethod, ModInstallRoot.Default)));

					if (_viewModel.ModManager?.GameMode?.SupportsGameRootModInstall == true)
					{
						string gameModeName = _viewModel.ModManager.GameMode.Name;
						if (String.IsNullOrWhiteSpace(gameModeName))
							gameModeName = "game";
						methodMenu.AddItem(CreatePopupButton(String.Format(LanguageManager.GetFormat("Mods.Context.InstallGameRoot.Name", "Install to {0} root (eg. SKSE)"), gameModeName), NmmIconAction.InstallRoot,
							() => _viewModel.ActivateMod(mod, explicitMethod, ModInstallRoot.GameRoot)));
					}
				}
				else
				{
					methodMenu.AddItem(CreatePopupButton(LanguageManager.Get("Mods.Context.Reinstall.Name", "Reinstall Mod"), NmmIconAction.Reinstall,
						() => _viewModel.ReinstallMod(mod, null, explicitMethod)));
				}
			}
			else if (p_lstMods.All(IsModInstalled))
			{
				methodMenu.AddItem(CreatePopupButton(LanguageManager.Get("Mods.Context.ReinstallMultiple.Name", "Reinstall Mod/s"), NmmIconAction.Reinstall,
					() => _viewModel.ReinstallMultipleMods(p_lstMods, explicitMethod)));
			}

			if (methodMenu.ItemLinks.Count > 0)
				AddGridPopupItem(methodMenu, true);
			else
				methodMenu.Dispose();
		}

		/// <summary>
		/// Extends the TreeList native category-node menu with NMM category actions.
		/// </summary>
		private void ModCategoryTree_PopupMenuShowing(object sender, DevExpress.XtraTreeList.PopupMenuShowingEventArgs e)
		{
			if (e == null || e.MenuType != DevExpress.XtraTreeList.Menu.TreeListMenuType.Node || e.Menu == null || e.HitInfo?.Node == null)
				return;

			ModCategoryTreeCategory treeCategory = e.HitInfo.Node.Tag as ModCategoryTreeCategory;
			if (treeCategory == null || _viewModel?.CategoryManager == null)
				return;

			TreeList tree = sender as TreeList;
			if (tree != null)
			{
				// Keep right-click semantics deterministic without changing the node's
				// expanded state. The native Full Expand/Full Collapse commands remain intact.
				tree.FocusedNode = e.HitInfo.Node;
				tree.Selection.Clear();
				tree.Selection.Add(e.HitInfo.Node);
			}

			IModCategory category = treeCategory.Id >= 0
				? _viewModel.CategoryManager.FindCategory(treeCategory.Id)
				: _viewModel.CategoryManager.Categories.FirstOrDefault(item =>
					item != null && String.Equals(item.CategoryName, treeCategory.Name, StringComparison.CurrentCultureIgnoreCase));
			if (category == null)
				return;

			DXMenuItem deleteCategory = new DXMenuItem(
				LanguageManager.Get("Mods.CategoryView.Context.DeleteCategory.Name", "Delete Category"),
				(menuSender, args) => DeleteCategoryFromTree(category))
			{
				BeginGroup = true,
				Enabled = category.Id != 0
			};

			e.Menu.Items.Add(deleteCategory);
		}

		/// <summary>
		/// Removes a category through the same confirmation and reassignment rules used by Category Manager.
		/// </summary>
		private void DeleteCategoryFromTree(IModCategory category)
		{
			if (_viewModel?.CategoryManager == null || category == null)
				return;

			if (category.Id == 0)
			{
				XtraMessageBox.Show(
					this,
					LanguageManager.Get("Categories.Remove.UnassignedBlocked.Message", "The Unassigned category cannot be removed."),
					LanguageManager.Get("Mods.CategoryView.Context.DeleteCategory.Name", "Delete Category"),
					MessageBoxButtons.OK,
					MessageBoxIcon.Warning);
				return;
			}

			if (XtraMessageBox.Show(
					this,
					LanguageManager.Format("Categories.Remove.Confirm.Message", "Remove category \"{0}\"?\nMods in this category will be moved to Unassigned.", category.CategoryName),
					LanguageManager.Get("Mods.CategoryView.Context.DeleteCategory.Name", "Delete Category"),
					MessageBoxButtons.YesNo,
					MessageBoxIcon.Question) != DialogResult.Yes)
			{
				return;
			}

			_viewModel.SwitchModsToUnassigned(category);
			_viewModel.CategoryManager.RemoveCategory(category);
		}


		/// <summary>
		/// Creates the persistent DevExpress popup used for mod-grid row actions.
		/// </summary>
		private void EnsureGridPopupMenu()
		{
			if (_gridPopupMenu == null)
				_gridPopupMenu = new PopupMenu(barManagerMods);
		}

		/// <summary>
		/// Adds an item to the row popup and optionally starts a visual group before it.
		/// </summary>
		/// <param name="item">The item to add.</param>
		/// <param name="beginGroup">Whether the item starts a new visual group.</param>
		private void AddGridPopupItem(BarItem item, bool beginGroup = false)
		{
			BarItemLink link = _gridPopupMenu.AddItem(item);
			link.BeginGroup = beginGroup;
		}

		/// <summary>
		/// Creates a transient DevExpress popup button and optionally wires an action.
		/// </summary>
		/// <param name="caption">The item caption.</param>
		/// <param name="image">The optional raster image.</param>
		/// <param name="action">The optional action executed when clicked.</param>
		/// <returns>The configured popup button.</returns>
		private BarButtonItem CreatePopupButton(string caption, Image image, Action action)
		{
			var item = new BarButtonItem(barManagerMods, caption);
			if (image != null)
				item.ImageOptions.Image = DevExpressDisplaySettingsApplier.ResizeBarItemImage(image, new Size(16, 16));
			if (action != null) item.ItemClick += (sender, args) => action();
			return item;
		}

		private BarButtonItem CreatePopupButton(string caption, NmmIconAction iconAction, Action action)
		{
			var item = new BarButtonItem(barManagerMods, caption);
			NmmIconProvider.Bind(item, iconAction);
			if (action != null) item.ItemClick += (sender, args) => action();
			return item;
		}

		/// <summary>
		/// Creates a transient DevExpress popup submenu.
		/// </summary>
		/// <param name="caption">The submenu caption.</param>
		/// <param name="image">The optional submenu image.</param>
		/// <returns>The configured submenu.</returns>
		private BarSubItem CreatePopupSubItem(string caption, Image image)
		{
			var item = new BarSubItem(barManagerMods, caption);
			if (image != null)
				item.ImageOptions.Image = DevExpressDisplaySettingsApplier.ResizeBarItemImage(image, new Size(16, 16));
			return item;
		}

		private BarSubItem CreatePopupSubItem(string caption, NmmIconAction iconAction)
		{
			var item = new BarSubItem(barManagerMods, caption);
			NmmIconProvider.Bind(item, iconAction);
			return item;
		}

		/// <summary>
		/// Removes and disposes all transient items from the reusable mod-grid popup.
		/// </summary>
		private void ClearGridPopupItems()
		{
			if (_gridPopupMenu == null) return;

			List<BarItem> items = _gridPopupMenu.ItemLinks.Cast<BarItemLink>()
				.Select(link => link.Item)
				.Where(item => item != null)
				.Distinct()
				.ToList();
			_gridPopupMenu.ClearLinks();
			foreach (BarItem item in items)
				DisposePopupItem(item);
		}

		/// <summary>
		/// Recursively disposes one transient popup item and any nested submenu items.
		/// </summary>
		/// <param name="item">The item to dispose.</param>
		private static void DisposePopupItem(BarItem item)
		{
			BarSubItem subItem = item as BarSubItem;
			if (subItem != null)
			{
				List<BarItem> children = subItem.ItemLinks.Cast<BarItemLink>()
					.Select(link => link.Item)
					.Where(child => child != null)
					.Distinct()
					.ToList();
				subItem.ClearLinks();
				foreach (BarItem child in children) DisposePopupItem(child);
			}
			item.Dispose();
		}

		private void ResetSelectedModCache(IMod mod)
		{
			if (_viewModel == null || mod == null) return;

			try
			{
				_viewModel.ResetModCacheCommand.Execute(mod);
				RebuildActivationStateCache();
				gridView.RefreshData();
			}
			catch (Exception ex)
			{
				XtraMessageBox.Show(this,
					LanguageManager.Get("Mods.ResetCache.Failed.Message", "Unable to reset the selected mod cache.") + Environment.NewLine + Environment.NewLine + ex.Message,
					LanguageManager.Get("Mods.Actions.ResetCache.Name", "Reset Mod Cache"), MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		private void BuildUpdateWarningsSubmenu(BarSubItem parent, List<IMod> mods)
		{
			if (mods == null || mods.Count == 0) return;

			if (mods.Count == 1)
			{
				IMod mod = mods[0];
				parent.AddItem(CreatePopupButton(mod.UpdateWarningEnabled ? LanguageManager.Get("Mods.UpdateWarnings.DisableOne.Name", "Disable update warning") : LanguageManager.Get("Mods.UpdateWarnings.EnableOne.Name", "Enable update warning"), NmmIconAction.Warning,
					() => _viewModel?.ToggleModUpdateWarning(new HashSet<IMod>(mods), !mod.UpdateWarningEnabled)));
			}
			else
			{
				bool hasEnabled = mods.Any(mod => mod.UpdateWarningEnabled);
				bool hasDisabled = mods.Any(mod => !mod.UpdateWarningEnabled);
				if (hasDisabled)
					parent.AddItem(CreatePopupButton(LanguageManager.Get("Mods.UpdateWarnings.EnableSelected.Name", "Enable for selected files"), NmmIconAction.Warning,
						() => _viewModel?.ToggleModUpdateWarning(new HashSet<IMod>(mods), true)));
				if (hasEnabled)
					parent.AddItem(CreatePopupButton(LanguageManager.Get("Mods.UpdateWarnings.DisableSelected.Name", "Disable for selected files"), NmmIconAction.Warning,
						() => _viewModel?.ToggleModUpdateWarning(new HashSet<IMod>(mods), false)));
			}

			BarButtonItem enableAll = CreatePopupButton(LanguageManager.Get("Mods.UpdateWarnings.EnableAll.Name", "Enable for all files"), NmmIconAction.Warning,
				() => _viewModel?.ToggleModUpdateWarning(new HashSet<IMod>(_viewModel.ManagedMods), true));
			BarItemLink enableAllLink = parent.AddItem(enableAll);
			enableAllLink.BeginGroup = parent.ItemLinks.Count > 1;
			parent.AddItem(CreatePopupButton(LanguageManager.Get("Mods.UpdateWarnings.DisableAll.Name", "Disable for all files"), NmmIconAction.Warning,
				() => _viewModel?.ToggleModUpdateWarning(new HashSet<IMod>(_viewModel.ManagedMods), false)));
		}

		private void BuildUpdateChecksSubmenu(BarSubItem parent, List<IMod> mods)
		{
			if (mods == null || mods.Count == 0) return;

			if (mods.Count == 1)
			{
				IMod mod = mods[0];
				parent.AddItem(CreatePopupButton(mod.UpdateChecksEnabled ? LanguageManager.Get("Mods.UpdateChecks.DisableOne.Name", "Disable for this mod") : LanguageManager.Get("Mods.UpdateChecks.EnableOne.Name", "Enable for this mod"), NmmIconAction.CheckUpdates,
					() => _viewModel?.ToggleModUpdateCheck(new HashSet<IMod>(mods), !mod.UpdateChecksEnabled)));
			}
			else
			{
				bool hasEnabled = mods.Any(mod => mod.UpdateChecksEnabled);
				bool hasDisabled = mods.Any(mod => !mod.UpdateChecksEnabled);
				if (hasDisabled)
					parent.AddItem(CreatePopupButton(LanguageManager.Get("Mods.UpdateChecks.EnableSelected.Name", "Enable for selected mods"), NmmIconAction.CheckUpdates,
						() => _viewModel?.ToggleModUpdateCheck(new HashSet<IMod>(mods), true)));
				if (hasEnabled)
					parent.AddItem(CreatePopupButton(LanguageManager.Get("Mods.UpdateChecks.DisableSelected.Name", "Disable for selected mods"), NmmIconAction.CheckUpdates,
						() => _viewModel?.ToggleModUpdateCheck(new HashSet<IMod>(mods), false)));
			}

			BarButtonItem enableAll = CreatePopupButton(LanguageManager.Get("Mods.UpdateChecks.EnableAll.Name", "Enable for all mods"), NmmIconAction.CheckUpdates,
				() => _viewModel?.ToggleModUpdateCheck(new HashSet<IMod>(_viewModel.ManagedMods), true));
			BarItemLink enableAllLink = parent.AddItem(enableAll);
			enableAllLink.BeginGroup = parent.ItemLinks.Count > 1;
		}

		// ── Toolbar helpers ──────────────────────────────────────────────────

		/// <summary>
		/// Loads an embedded SVG resource and renders it as a bitmap of the requested size.
		/// </summary>
		private static Image LoadSvgIcon(string resourceName, int size)
		{
			var assembly = typeof(ModManagerDXControl).Assembly;
			string fullName = assembly.GetManifestResourceNames()
				.FirstOrDefault(name => name.EndsWith("." + resourceName, StringComparison.OrdinalIgnoreCase));

			if (fullName == null)
				return null;

			using (Stream stream = assembly.GetManifestResourceStream(fullName))
			{
				if (stream == null)
					return null;

				var svgImage = DevExpress.Utils.Svg.SvgImage.FromStream(stream);
				var svgBitmap = DevExpress.Utils.Svg.SvgBitmap.Create(svgImage);

				return svgBitmap.Render(
					new Size(size, size),
					null,
					DefaultBoolean.False,
					DefaultBoolean.False);
			}
		}

		private IMod GetSelectedMod() => SelectedMod;
		private List<IMod> GetSelectedMods()
		{
			var list = SelectedMods;
			return list.Count > 0 ? list : null;
		}

		/// <summary>
		/// Rebuilds the DevExpress Disable Mod popup with the profile-uninstall and permanent-delete actions.
		/// </summary>
		private void ConfigureDeactivateDropDown()
		{
			ClearPopupMenuItems(popupDeactivate);
			BarButtonItem uninstallItem = AddDeactivateDropDownItem(LanguageManager.Get("Mods.Context.UninstallCurrentProfile.Name", "Uninstall mod from current profile"), UninstallSelectedModsFromCurrentProfile);
			NmmIconProvider.Bind(uninstallItem, NmmIconAction.Uninstall);
			BarButtonItem deleteItem = AddDeactivateDropDownItem(LanguageManager.Get("Mods.Context.Delete.Name", "Delete mod"), DeleteSelectedModsFromKey);
			NmmIconProvider.Bind(deleteItem, NmmIconAction.Delete);
		}

		/// <summary>
		/// Adds one action to the Disable Mod popup.
		/// </summary>
		/// <param name="text">The action caption.</param>
		/// <param name="action">The action to execute.</param>
		private BarButtonItem AddDeactivateDropDownItem(string text, Action action)
		{
			var item = new BarButtonItem(barManagerMods, text);
			item.ItemClick += (sender, args) => action();
			popupDeactivate.AddItem(item);
			return item;
		}

		/// <summary>
		/// Clears and disposes transient items owned by a DevExpress popup menu.
		/// </summary>
		/// <param name="popupMenu">The popup menu to clear.</param>
		private static void ClearPopupMenuItems(PopupMenu popupMenu)
		{
			if (popupMenu == null) return;

			List<BarItem> items = popupMenu.ItemLinks.Cast<BarItemLink>()
				.Select(link => link.Item)
				.Where(item => item != null)
				.Distinct()
				.ToList();
			popupMenu.ClearLinks();
			foreach (BarItem item in items) DisposePopupItem(item);
		}

		private void UninstallSelectedModsFromCurrentProfile()
		{
			if (_viewModel == null) return;

			List<IMod> mods = SelectedMods;
			if (mods.Count == 0 || !ConfirmMissingArchiveUninstall(mods)) return;

			if (mods.Count == 1)
				_viewModel.DeactivateMod(mods[0]);
			else
				_viewModel.DeactivateSelectedMods(mods);
		}

		private void UpdateToolbarState()
		{
			bool canDisable = _viewModel != null && _viewModel.DisableModCommand.CanExecute;
			// The popup also contains permanent deletion, which remains available for disabled and missing-archive entries.
			tsbDeactivate.Enabled = canDisable || (_viewModel != null && _viewModel.DeleteModCommand.CanExecute);
			tsbDeactivate.ActAsDropDown = !canDisable;
			ApplyToolbarActionLabels();
		}

		private void UpdateModCountLabel()
		{
			toolStripLabelModCount.Caption = String.Format(_modCountFormat, _modList.Count);
		}

		// ── Toolbar button handlers ──────────────────────────────────────────

		private void tsbDeactivate_ButtonClick(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null || !_viewModel.DisableModCommand.CanExecute) return;

			List<IMod> mods = GetSelectedMods();
			if (mods == null) return;

			_viewModel.DisableModCommand.Execute(mods);
		}
		private void tsbAddMod_ButtonClick(object sender, ItemClickEventArgs e)
		{
			addModToolStripMenuItem_Click(sender, e);
		}

		/// <summary>
		/// Describes one category choice in the Add Mod from File dialog.
		/// </summary>
		private sealed class AddModCategoryOption
		{
			/// <summary>
			/// Gets the explicit category ID, or <c>null</c> for Nexus Default.
			/// </summary>
			public Int32? CategoryId { get; private set; }

			/// <summary>
			/// Gets the display name of the category option.
			/// </summary>
			public string Name { get; private set; }

			/// <summary>
			/// Creates a category choice.
			/// </summary>
			public AddModCategoryOption(Int32? categoryId, string name)
			{
				CategoryId = categoryId;
				Name = name;
			}

			/// <summary>
			/// Returns the display text used by the category editor.
			/// </summary>
			public override string ToString()
			{
				return Name;
			}
		}

		/// <summary>
		/// Collects the archive files and optional category override for Add Mod from File.
		/// </summary>
		private sealed class AddModFromFileDialog : XtraForm
		{
			private readonly ButtonEdit _filesEdit;
			private readonly ComboBoxEdit _categoryEdit;

			/// <summary>
			/// Gets the selected archive paths.
			/// </summary>
			public string[] FileNames { get; private set; }

			/// <summary>
			/// Gets the explicit category ID, or <c>null</c> when Nexus Default is selected.
			/// </summary>
			public Int32? CategoryOverrideId
			{
				get
				{
					AddModCategoryOption option = _categoryEdit.SelectedItem as AddModCategoryOption;
					return option == null ? null : option.CategoryId;
				}
			}

			/// <summary>
			/// Creates the Add Mod from File dialog and populates all current categories.
			/// </summary>
			public AddModFromFileDialog(IEnumerable<IModCategory> categories)
			{
				FileNames = new string[0];
				Text = LanguageManager.Get("Mods.Actions.AddFromFile.Name", "Add Mod from File");
				StartPosition = FormStartPosition.CenterParent;
				ShowInTaskbar = false;
				MinimizeBox = false;
				MaximizeBox = false;
				FormBorderStyle = FormBorderStyle.FixedDialog;
				ClientSize = new Size(620, 142);

				var layout = new TableLayoutPanel
				{
					Dock = DockStyle.Fill,
					Padding = new Padding(12),
					ColumnCount = 2,
					RowCount = 3
				};
				layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90F));
				layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
				layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
				layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
				layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

				var filesLabel = new LabelControl
				{
					Text = LanguageManager.Get("Mods.AddFromFile.FilesLabel", "Files:"),
					AutoSizeMode = LabelAutoSizeMode.None,
					Dock = DockStyle.Fill
				};
				filesLabel.Appearance.TextOptions.VAlignment = DevExpress.Utils.VertAlignment.Center;

				_filesEdit = new ButtonEdit { Dock = DockStyle.Fill };
				_filesEdit.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
				_filesEdit.Properties.NullValuePrompt = LanguageManager.Get("Mods.AddFromFile.FilesPrompt", "Select one or more mod archives...");
				_filesEdit.ButtonClick += FilesEdit_ButtonClick;

				var categoryLabel = new LabelControl
				{
					Text = LanguageManager.Get("Mods.AddFromFile.CategoryLabel", "Category:"),
					AutoSizeMode = LabelAutoSizeMode.None,
					Dock = DockStyle.Fill
				};
				categoryLabel.Appearance.TextOptions.VAlignment = DevExpress.Utils.VertAlignment.Center;

				_categoryEdit = new ComboBoxEdit { Dock = DockStyle.Fill };
				_categoryEdit.Properties.TextEditStyle = TextEditStyles.DisableTextEditor;
				_categoryEdit.Properties.Items.Add(new AddModCategoryOption(null, LanguageManager.Get("Mods.AddFromFile.NexusDefault", "Nexus Default")));
				if (categories != null)
				{
					foreach (IModCategory category in categories.Where(x => x != null).OrderBy(x => x.CategoryName, StringComparer.CurrentCultureIgnoreCase))
						_categoryEdit.Properties.Items.Add(new AddModCategoryOption(category.Id, category.CategoryName));
				}
				_categoryEdit.SelectedIndex = 0;

				var buttons = new FlowLayoutPanel
				{
					Dock = DockStyle.Fill,
					FlowDirection = FlowDirection.RightToLeft,
					WrapContents = false,
					Padding = new Padding(0, 8, 0, 0)
				};

				var cancelButton = new SimpleButton
				{
					Text = LanguageManager.Get("Common.Action.Cancel", "Cancel"),
					DialogResult = DialogResult.Cancel,
					Width = 90
				};
				var addButton = new SimpleButton
				{
					Text = LanguageManager.Get("Mods.AddFromFile.AddButton", "Add"),
					Width = 90
				};
				addButton.Click += AddButton_Click;
				buttons.Controls.Add(cancelButton);
				buttons.Controls.Add(addButton);

				layout.Controls.Add(filesLabel, 0, 0);
				layout.Controls.Add(_filesEdit, 1, 0);
				layout.Controls.Add(categoryLabel, 0, 1);
				layout.Controls.Add(_categoryEdit, 1, 1);
				layout.Controls.Add(buttons, 0, 2);
				layout.SetColumnSpan(buttons, 2);
				Controls.Add(layout);

				AcceptButton = addButton;
				CancelButton = cancelButton;
			}

			/// <summary>
			/// Opens the existing DevExpress multi-file picker.
			/// </summary>
			private void FilesEdit_ButtonClick(object sender, ButtonPressedEventArgs e)
			{
				SelectFiles();
			}

			/// <summary>
			/// Validates the file selection and accepts the dialog.
			/// </summary>
			private void AddButton_Click(object sender, EventArgs e)
			{
				if (FileNames.Length == 0)
				{
					SelectFiles();
					if (FileNames.Length == 0) return;
				}

				DialogResult = DialogResult.OK;
				Close();
			}

			/// <summary>
			/// Lets the user select one or more mod archives and updates the file summary.
			/// </summary>
			private void SelectFiles()
			{
				using (var dialog = new XtraOpenFileDialog())
				{
					dialog.RestoreDirectory = true;
					dialog.Filter = LanguageManager.Get("Mods.FileDialog.ModArchivesLabel", "Mod Archives") + "|*.zip;*.7z;*.rar;*.fomod;*.omod|" + LanguageManager.Get("Common.FileDialog.AllFilesLabel", "All Files") + "|*.*";
					dialog.Multiselect = true;
					if (DevExpressFileDialog.ShowDialog(dialog, this, "Mods.AddArchive") != DialogResult.OK) return;

					FileNames = dialog.FileNames;
					_filesEdit.Text = FileNames.Length == 1
						? FileNames[0]
						: String.Format(LanguageManager.GetFormat("Mods.AddFromFile.FilesSelected", "{0} files selected"), FileNames.Length);
					_filesEdit.ToolTip = String.Join(Environment.NewLine, FileNames);
				}
			}
		}

		/// <summary>Restores external archive drops on each native Mods frontend.</summary>
		private void ConfigureLocalFileDrop(Control target)
		{
			target.AllowDrop = true;
			target.DragEnter += ModFiles_DragEnter;
			target.DragOver += ModFiles_DragEnter;
			target.DragDrop += ModFiles_DragDrop;
		}

		/// <summary>Accepts disk files only when the ordinary Add Mod command is available.</summary>
		private void ModFiles_DragEnter(object sender, DragEventArgs e)
		{
			string[] files = e.Data?.GetData(DataFormats.FileDrop) as string[];
			e.Effect = Enabled && _viewModel?.AddModCommand?.CanExecute == true &&
				(e.AllowedEffect & DragDropEffects.Copy) != 0 && files != null && files.Any(File.Exists)
				? DragDropEffects.Copy : DragDropEffects.None;
		}

		/// <summary>Queues each dropped file through the existing command without changing category or activation state.</summary>
		private void ModFiles_DragDrop(object sender, DragEventArgs e)
		{
			ModFiles_DragEnter(sender, e);
			if (e.Effect != DragDropEffects.Copy) return;
			foreach (string file in (string[])e.Data.GetData(DataFormats.FileDrop))
				if (File.Exists(file)) _viewModel.AddModCommand.Execute(file);
		}

		private void addModToolStripMenuItem_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;

			using (var dialog = new AddModFromFileDialog(_viewModel.CategoryManager.Categories))
			{
				if (dialog.ShowDialog(this) != DialogResult.OK) return;

				foreach (string fileName in dialog.FileNames)
					_viewModel.AddMod(fileName, dialog.CategoryOverrideId);
			}
		}

		private void addModFromURLToolStripMenuItem_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			string strDefault = "nxm://";
			if (Clipboard.ContainsText())
			{
				string clip = Clipboard.GetText();
				if (!string.IsNullOrEmpty(clip) && clip.StartsWith("nxm://", StringComparison.OrdinalIgnoreCase))
					strDefault = clip;
			}
			var dlg = PromptDialog.ShowDialog(null, this,
				LanguageManager.Get("Mods.AddFromUrl.Prompt", "NMM URL: (eg. nxm://Skyrim/mods/193/files/8998)"),
				LanguageManager.Get("Mods.AddFromUrl.Title", "Choose URL"), strDefault,
				@"nxm://\w+/mods/\d+/files/\d+",
				LanguageManager.Get("Mods.AddFromUrl.Validation", "Must be a Nexus Mod URL."));
			if (dlg != null && !string.IsNullOrEmpty(dlg.EnteredText))
				_viewModel.AddModCommand.Execute(dlg.EnteredText);
		}

		private void tsbSkyrimDownloads_Click(object sender, ItemClickEventArgs e)
		{
			try { _viewModel?.ToggleDownloadMode(); }
			catch (Exception error)
			{
				XtraMessageBox.Show(this, LanguageManager.Format("Mods.DownloadMode.SaveFailed", "Could not save the download destination: {0}", error.Message),
					LanguageManager.Get("Mods.DownloadMode.Name", "Download Mode"), MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
			SetSkyrimDownloadModeFeedback();
		}

		private void tsb_SaveModLoadOrder_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel?.ModManager.GameMode.UsesModLoadOrder == true)
				_viewModel.SaveModLoadOrder();
		}

		private void tsb_ModUpLoadOrder_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel?.ModManager.GameMode.UsesModLoadOrder != true) return;
			var mods = SelectedMods;
			if (mods.Count == 0 && SelectedMod != null) mods = new List<IMod> { SelectedMod };
			foreach (var mod in mods)
				_viewModel.UpdateModLoadOrder(mod, mod.NewPlaceInModLoadOrder == -1 ? -1 : mod.NewPlaceInModLoadOrder - 1);
			gridView.InvalidateRows();
		}

		private void tsb_ModDownLoadOrder_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel?.ModManager.GameMode.UsesModLoadOrder != true) return;
			var mods = SelectedMods;
			if (mods.Count == 0 && SelectedMod != null) mods = new List<IMod> { SelectedMod };
			foreach (var mod in mods)
				_viewModel.UpdateModLoadOrder(mod, mod.NewPlaceInModLoadOrder == int.MaxValue ? int.MaxValue : mod.NewPlaceInModLoadOrder + 1);
			gridView.InvalidateRows();
		}

		private void tsbModOnlineChecks_ButtonClick(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			try
			{
				_disableSummary = true;
				_viewModel.CheckForUpdates(false);
				_disableSummary = false;
			}
			catch (Exception ex)
			{
				if (ex.Message != "Login required")
					XtraMessageBox.Show(this,
						LanguageManager.Get("Mods.UpdateCheck.Failed.Message", "Couldn't perform the update check, retry later.") + Environment.NewLine + Environment.NewLine + ex.Message,
						LanguageManager.Get("Mods.UpdateCheck.Title", "Update check"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private void withinTheLastDayToolStripMenuItem_Click(object sender, ItemClickEventArgs e)
		{
			RunUpdatedModsCheck("1d");
		}

		private void withinTheLastWeekToolStripMenuItem_Click(object sender, ItemClickEventArgs e)
		{
			RunUpdatedModsCheck("1w");
		}

		private void withinTheLastMonthToolStripMenuItem_Click(object sender, ItemClickEventArgs e)
		{
			RunUpdatedModsCheck("1m");
		}

		/// <summary>
		/// Starts an unrestricted update check through the existing background-task UI.
		/// </summary>
		private void fullModUpdates_Click(object sender, ItemClickEventArgs e)
		{
			RunUpdatedModsCheck(string.Empty, true);
		}

		private void RunUpdatedModsCheck(string period, bool fullUpdateCheck = false)
		{
			if (_viewModel == null) return;
			try
			{
				_disableSummary = true;
				if (fullUpdateCheck)
					_viewModel.CheckFullModUpdates();
				else
					_viewModel.CheckUpdatedMods(period);
			}
			catch (Exception ex)
			{
				if (ex.Message != "Login required")
					XtraMessageBox.Show(this,
						LanguageManager.Get("Mods.UpdateCheck.Failed.Message", "Couldn't perform the update check, retry later.") + Environment.NewLine + Environment.NewLine + ex.Message,
						LanguageManager.Get("Mods.UpdateCheck.Title", "Update check"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
			finally
			{
				_disableSummary = false;
			}
		}

		private void checkFileDownloadId_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			try
			{
				_disableSummary = true;
				_viewModel.CheckModFileDownloadId(null);
				_disableSummary = false;
			}
			catch (Exception ex)
			{
				if (ex.Message != "Login required")
					XtraMessageBox.Show(this,
						LanguageManager.Get("Mods.UpdateCheck.Failed.Message", "Couldn't perform the update check, retry later.") + Environment.NewLine + Environment.NewLine + ex.Message,
						LanguageManager.Get("Mods.UpdateCheck.Title", "Update check"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private void checkMissingDownloadId_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			try
			{
				_disableSummary = true;
				_viewModel.CheckModFileDownloadId(true);
				_disableSummary = false;
			}
			catch (Exception ex)
			{
				if (ex.Message != "Login required")
					XtraMessageBox.Show(this,
						LanguageManager.Get("Mods.UpdateCheck.Failed.Message", "Couldn't perform the update check, retry later.") + Environment.NewLine + Environment.NewLine + ex.Message,
						LanguageManager.Get("Mods.UpdateCheck.Title", "Update check"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private void tsbToggleEndorse_Click(object sender, ItemClickEventArgs e)
		{
			var mod = SelectedMod;
			if (mod == null || _viewModel == null) return;
			tsbToggleEndorse.Enabled = false;
			bool? current = mod.IsEndorsed;
			try
			{
				var hashMods = new System.Collections.Generic.HashSet<IMod>(SelectedMods);
				if (hashMods.Count == 0) hashMods.Add(mod);
				_viewModel.ToggleModEndorsement(mod, hashMods, null);
			}
			catch (Exception ex)
			{
				XtraMessageBox.Show(this,
					(current != true ? LanguageManager.Get("Mods.Endorse.Failed.Message", "Unable to endorse this file:") : LanguageManager.Get("Mods.Unendorse.Failed.Message", "Unable to unendorse this file:")) + Environment.NewLine + ex.Message,
					LanguageManager.Get("Mods.Endorse.Error.Title", "Endorsement Error:"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
			finally
			{
				tsbToggleEndorse.Enabled = true;
			}
			SetCommandExecutableStatus();
		}

		private void tsbShowUpdatesOnly_Click(object sender, ItemClickEventArgs e)
		{
			_showUpdatesOnly = !_showUpdatesOnly;
			tsbShowUpdatesOnly.Down = _showUpdatesOnly;
			gridView.ActiveFilterString = _showUpdatesOnly
				? $"[{ColLastKnown}] != null And [{ColLastKnown}] != '' And [{ColVersion}] != [{ColLastKnown}]"
				: string.Empty;
			ApplyNewModsCategoryFilterToTree();
		}

		private string GetExportToFileArgs()
		{
			if (_viewModel == null) return null;
			using (var sfd = new XtraSaveFileDialog())
			{
				sfd.FileName = _viewModel.GetDefaultExportFilename();
				sfd.Filter = _viewModel.GetExportFilterString();
				return DevExpressFileDialog.ShowDialog(sfd, this, "Mods.ExportList") == DialogResult.OK ? sfd.FileName : null;
			}
		}

		// ── Category toolbar handlers ────────────────────────────────────────

		private void addNewCategory_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			_viewModel.CategoryManager.AddCategory();
		}

		private void collapseAllCategories_Click(object sender, ItemClickEventArgs e)
			=> CollapseAllCategories();

		private void expandAllCategories_Click(object sender, ItemClickEventArgs e)
			=> ExpandAllCategories();

		/// <summary>Collapses all category nodes (callable from CategoryManagerControl).</summary>
		public void CollapseAllCategories()
		{
			if (!IsCategoryViewActive)
				SetModViewMode(ModViewMode.Category, true);
			_categoryModListSurface?.CollapseAllCategories();
			SaveGridLayout();
		}

		/// <summary>Expands all category nodes (callable from CategoryManagerControl).</summary>
		public void ExpandAllCategories()
		{
			if (!IsCategoryViewActive)
				SetModViewMode(ModViewMode.Category, false);
			_categoryModListSurface?.ExpandAllCategories();
			SaveGridLayout();
		}

		/// <summary>
		/// Updates Nexus and custom categories without clearing existing custom assignments.
		/// </summary>
		/// <param name="sender">The object that raised the event.</param>
		/// <param name="e">The event arguments.</param>
		private void updateNexusAndCustomCategories_Click(object sender, ItemClickEventArgs e)
		{
			try
			{
				_viewModel?.UpdateNexusAndCustomCategories();
			}
			catch (Exception ex)
			{
				if (ex.Message != "Login required")
					ExtendedMessageBox.Show(this, LanguageManager.Get("Categories.Update.Failed.Message", "Couldn't perform the category update, retry later.") + Environment.NewLine + Environment.NewLine + ex.Message, LanguageManager.Get("Categories.Update.Title", "Category update"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private void resetDefaultCategories_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			try
			{
				_disableSummary = true;
				_viewModel.CheckCategoriesUpdates();
				_disableSummary = false;
			}
			catch (Exception ex)
			{
				if (ex.Message != "Login required")
					XtraMessageBox.Show(this,
						LanguageManager.Get("Mods.UpdateCheck.Failed.Message", "Couldn't perform the update check, retry later.") + Environment.NewLine + Environment.NewLine + ex.Message,
						LanguageManager.Get("Mods.UpdateCheck.Title", "Update check"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private void resetUnassignedToDefaultCategories_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			var lstSelectedMods = _viewModel.ManagedMods
				.Where(m => m.CategoryId > 0 && m.CustomCategoryId == 0)
				.ToList();
			if (lstSelectedMods.Count > 0)
				_viewModel.SwitchModsToCategory(lstSelectedMods, -1);
			_viewModel.CheckForUpdates(true);
			_gridModListSurface.InvalidateRows();
			ConfigureCategoryTreeCategories();
			ResetSearchBox?.Invoke(this, EventArgs.Empty);
		}

		private void resetModsCategory_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			_viewModel.ResetToUnassigned();
			_gridModListSurface.InvalidateRows();
			ConfigureCategoryTreeCategories();
		}

		private void removeAllCategories_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel == null) return;
			if (_viewModel.RemoveAllCategories())
			{
				_gridModListSurface.InvalidateRows();
				ConfigureCategoryTreeCategories();
				ResetSearchBox?.Invoke(this, EventArgs.Empty);
			}
		}

		private void toggleHiddenCategories_Click(object sender, ItemClickEventArgs e)
		{
			if (_viewModel?.Settings == null || !IsCategoryViewActive)
				return;

			_viewModel.Settings.ShowEmptyCategory = !_viewModel.Settings.ShowEmptyCategory;
			_viewModel.Settings.Save();
			toggleHiddenCategories.Down = _viewModel.Settings.ShowEmptyCategory;
			ConfigureCategoryTreeCategories();
		}

		private void tsbSwitchView_Click(object sender, ItemClickEventArgs e)
		{
			SetModViewMode(IsCategoryViewActive ? ModViewMode.Default : ModViewMode.Category, false);
			SaveGridLayout();
		}

		// ── VM event handlers (progress dialogs, dialogs) ────────────────────

		private void VM_UpdatingCategory(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_UpdatingCategory, sender, e); return; }
			_disableSummary = true;
			ProgressDialog.ShowDialog(this, e.Argument);
			_viewModel?.VirtualModActivator.SaveList();
			RefreshActivationState();
			_disableSummary = false;
		}

		private void VM_UpdatingMods(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_UpdatingMods, sender, e); return; }
			_disableSummary = true;
			ProgressDialog.ShowDialog(this, e.Argument);
			_disableSummary = false;
			if (e.Argument.ReturnValue is Dictionary<string, string> dct)
				_viewModel?.UpdateVirtualListDownloadId(dct);
			else if (e.Argument.ReturnValue != null)
			{
				string msg = e.Argument.ReturnValue.ToString();
				if (msg.Length > 2)
					ExtendedMessageBox.Show(this, msg, LanguageManager.Get("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		private void VM_UpdatingCategories(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_UpdatingCategories, sender, e); return; }
			_disableSummary = true;
			ProgressDialog.ShowDialog(this, e.Argument);
			_disableSummary = false;
			if (e.Argument.ReturnValue != null)
				ExtendedMessageBox.Show(this, LanguageManager.Get("Categories.Update.Failed.Preserved.Message", "Unable to update the category list online. No category reset will be performed:") + Environment.NewLine + e.Argument.ReturnValue, LanguageManager.Get("Common.Dialog.WarningTitle", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
			CategoriesUpdateCheckTask categoryUpdateTask = e.Argument as CategoriesUpdateCheckTask;
			bool resetCategoryAssignments = categoryUpdateTask == null || categoryUpdateTask.ResetCategoryAssignmentsAfterUpdate;
			_viewModel?.CompleteCategoriesUpdate(e.Argument.ReturnValue != null, resetCategoryAssignments);
			ResetSearchBox?.Invoke(this, e);
		}

		private void VM_TogglingAllWarning(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_TogglingAllWarning, sender, e); return; }
			_disableSummary = true;
			ProgressDialog.ShowDialog(this, e.Argument);
			_disableSummary = false;
		}

		private void VM_TogglingModUpdateChecks(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_TogglingModUpdateChecks, sender, e); return; }
			_disableSummary = true;
			ProgressDialog.ShowDialog(this, e.Argument);
			_disableSummary = false;
		}

		private void VM_ReadMeManagerSetup(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_ReadMeManagerSetup, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
		}

		private void VM_AddingMod(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_AddingMod, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
		}

		private void VM_DeletingMod(object sender, EventArgs<IBackgroundTaskSet> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTaskSet>>)VM_DeletingMod, sender, e); return; }
			e.Argument.TaskStarted += TaskSet_TaskStarted;
			e.Argument.TaskSetCompleted += TaskSet_TaskSetCompleted;
		}

		private void VM_ActivatingMultipleMods(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_ActivatingMultipleMods, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
		}

		private void VM_ActivatingMod(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_ActivatingMod, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
			if (e.Argument is LinkActivationTask task && task.Status == Nexus.Client.BackgroundTasks.TaskStatus.Error)
				XtraMessageBox.Show(this, task.OverallMessage,
					task.MissingStagedFiles ? LanguageManager.Get("Common.Dialog.MessageTitle", "Message") : LanguageManager.Get("Common.Dialog.ErrorTitle", "Error"),
					MessageBoxButtons.OK, task.MissingStagedFiles ? MessageBoxIcon.Information : MessageBoxIcon.Error);
			RefreshActivationState();
		}

		private void VM_ReinstallingMod(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_ReinstallingMod, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
			RefreshActivationState();
		}

		private void VM_ReinstallCompleted(object sender, EventArgs e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs>)VM_ReinstallCompleted, sender, e); return; }
			RefreshActivationState();
		}

		private void VM_DisablingMultipleMods(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_DisablingMultipleMods, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
			RefreshActivationState();
			UninstalledAllMods?.Invoke(this, System.EventArgs.Empty);
		}

		private void VM_DeletingMultipleMods(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_DeletingMultipleMods, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
			// Missing archives are represented by InstallLog placeholders rather than registered archive objects.
			ActiveMods_CollectionChanged(_subscribedActiveMods, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
			UninstalledAllMods?.Invoke(this, System.EventArgs.Empty);
		}

		private void VM_DeactivatingMultipleMods(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_DeactivatingMultipleMods, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
			RefreshActivationState();
			UninstalledAllMods?.Invoke(this, System.EventArgs.Empty);
			ModManagerVM.ShowBulkUninstallFailure(this, e.Argument);
		}

		private void VM_AutomaticDownloading(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)VM_AutomaticDownloading, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument, false);
		}

		private void VM_ChangingModActivation(object sender, EventArgs<IBackgroundTaskSet> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTaskSet>>)VM_ChangingModActivation, sender, e); return; }
			e.Argument.TaskStarted += TaskSet_TaskStarted;
			e.Argument.TaskSetCompleted += TaskSet_TaskSetCompleted;
		}

		private void VM_TaggingMod(object sender, EventArgs<ModTaggerVM> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<ModTaggerVM>>)VM_TaggingMod, sender, e); return; }
			if (_viewModel != null && !_viewModel.ModRepository.IsOffline)
				new ModTaggerForm(e.Argument).ShowDialog(this);
		}

		private void VM_ExportFailed(object sender, ExportFailedEventArgs e)
		{
			if (InvokeRequired) { Invoke((Action<object, ExportFailedEventArgs>)VM_ExportFailed, sender, e); return; }
			string msg = LanguageManager.Get("Mods.Export.Failed.Message", "An error was encountered trying to export the current mod list.")
				+ Environment.NewLine + Environment.NewLine
				+ LanguageManager.Get("Mods.Export.Failed.TraceHint", "Full details are available in the trace log.");
			string details = LanguageManager.Get("Common.Dialog.ErrorHtmlLabel", "<b>Error:</b> ") + e.Message;
			ExtendedMessageBox.Show(this, msg, LanguageManager.Get("Mods.Export.Failed.Title", "Export Failed"), details, MessageBoxButtons.OK, MessageBoxIcon.Error);
		}

		private void VM_ExportSucceeded(object sender, ExportSucceededEventArgs e)
		{
			if (InvokeRequired) { Invoke((Action<object, ExportSucceededEventArgs>)VM_ExportSucceeded, sender, e); return; }
			string msg = LanguageManager.Get("Mods.Export.Succeeded.Message", "The current mod list was successfully exported to");
			if (string.IsNullOrEmpty(e.Filename))
				msg += LanguageManager.Get("Mods.Export.ClipboardSuffix", " the clipboard.");
			else
				msg += ":" + Environment.NewLine + Environment.NewLine + e.Filename;
			string details = String.Format(e.ExportedModCount == 1
                ? LanguageManager.GetFormat("Mods.Export.Count.One", "{0} mod was successfully exported.")
                : LanguageManager.GetFormat("Mods.Export.Count.Many", "{0} mods were successfully exported."),
                e.ExportedModCount);
			ExtendedMessageBox.Show(this, msg, LanguageManager.Get("Mods.Export.Succeeded.Title", "Export Succeeded"), details, MessageBoxButtons.OK, MessageBoxIcon.Information);
		}

		// ── Background task set handlers ─────────────────────────────────────

		private void TaskSet_TaskStarted(object sender, EventArgs<IBackgroundTask> e)
		{
			if (InvokeRequired) { Invoke((Action<object, EventArgs<IBackgroundTask>>)TaskSet_TaskStarted, sender, e); return; }
			ProgressDialog.ShowDialog(this, e.Argument);
		}

		private void TaskSet_TaskSetCompleted(object sender, TaskSetCompletedEventArgs e)
		{
			if (InvokeRequired) { Invoke((Action<object, TaskSetCompletedEventArgs>)TaskSet_TaskSetCompleted, sender, e); return; }
			((IBackgroundTaskSet)sender).TaskStarted -= TaskSet_TaskStarted;
			((IBackgroundTaskSet)sender).TaskSetCompleted -= TaskSet_TaskSetCompleted;

			if (!string.IsNullOrEmpty(e.Message))
			{
				if (e.Success)
					XtraMessageBox.Show(this, e.Message, LanguageManager.Get("Common.Dialog.SuccessTitle", "Success"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				else
					XtraMessageBox.Show(this, e.Message, LanguageManager.Get("Common.Dialog.FailureTitle", "Failure"), MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		// ── Confirm dialogs ──────────────────────────────────────────────────

		private bool ConfirmModFileDeletion(List<IMod> mods)
		{
			if (InvokeRequired)
			{
				bool r = false;
				Invoke((MethodInvoker)(() => r = ConfirmModFileDeletion(mods)));
				return r;
			}
			int n = 0;
			string msg = string.Empty;
			foreach (IMod m in mods)
			{
				if (++n > 25) { msg += String.Format(LanguageManager.GetFormat("Mods.Delete.MoreMods", "And {0} more mods.\r\n"), mods.Count - 25); break; }
				msg += $"- {m.ModName}\r\n";
			}
			msg += LanguageManager.Get("Mods.Delete.Confirm.Message", "\r\nThese mods will be uninstalled and permanently deleted from your hard drive.\r\nAre you sure?\r\n\r\nThis operation cannot be undone.");
			return ShowModDeletionConfirmation(msg, mods.Count);
		}

		/// <summary>Uses NMM's themed warning graphic and explicit actions for irreversible mod/archive deletion.</summary>
		private bool ShowModDeletionConfirmation(string message, int modCount)
		{
			using (DevExpressDisplaySettings settings = DevExpressDisplaySettings.CreateFromSettings(Properties.Settings.Default))
			using (ManagedFontXtraForm dialog = new ManagedFontXtraForm())
			{
				dialog.Text = LanguageManager.Get("Mods.Delete.Confirm.Title", "Delete selected mods");
				dialog.Font = settings.Font;
				dialog.AutoScaleMode = AutoScaleMode.Font;
				dialog.StartPosition = FormStartPosition.CenterParent;
				dialog.MinimizeBox = false;
				dialog.MaximizeBox = false;
				dialog.ShowInTaskbar = false;
				dialog.MinimumSize = new Size(480, 260);
				dialog.ClientSize = new Size(620, modCount > 4 ? 420 : 290);
				dialog.Padding = new Padding(12);
				LabelControl heading = new LabelControl
				{
					Dock = DockStyle.Top, AutoSizeMode = LabelAutoSizeMode.Vertical,
					ImageAlignToText = ImageAlignToText.LeftCenter, IndentBetweenImageAndText = 12,
					Padding = new Padding(0, 0, 0, 12),
					Text = LanguageManager.Get("Mods.Delete.Confirm.Question", "Delete these mods and their downloaded archives?")
				};
				heading.Appearance.FontStyleDelta = FontStyle.Bold;
				heading.Appearance.TextOptions.WordWrap = WordWrap.Wrap;
				heading.Appearance.Options.UseTextOptions = true;
				MemoEdit details = new MemoEdit { Dock = DockStyle.Fill, Text = message };
				details.Properties.ReadOnly = true;
				details.Properties.BorderStyle = BorderStyles.NoBorder;
				details.Properties.ScrollBars = ScrollBars.Vertical;
				PanelControl buttons = new PanelControl
				{
					Dock = DockStyle.Bottom, Height = settings.Font.Height * 3,
					BorderStyle = BorderStyles.NoBorder, Padding = new Padding(0, 8, 0, 0)
				};
				SimpleButton cancel = new SimpleButton
				{
					Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(8), DialogResult = DialogResult.Cancel,
					Text = LanguageManager.Get("Common.Action.Cancel", "Cancel")
				};
				SimpleButton delete = new SimpleButton
				{
					Dock = DockStyle.Right, AutoSize = true, Padding = new Padding(8), DialogResult = DialogResult.OK,
					Text = LanguageManager.Get("Mods.Delete.Confirm.Action", "Delete mods")
				};
				NmmIconProvider.BindDialogButton(delete, NmmIconAction.Delete);
				NmmIconProvider.BindDialogButton(cancel, NmmIconAction.Cancel);
				buttons.Controls.Add(delete);
				buttons.Controls.Add(cancel);
				dialog.Controls.Add(details);
				dialog.Controls.Add(heading);
				dialog.Controls.Add(buttons);
				dialog.AcceptButton = cancel;
				dialog.CancelButton = cancel;
				DevExpressDisplaySettingsApplier.ApplyToControlTree(dialog, settings);
				heading.ImageOptions.Image = NmmIconProvider.GetBitmap(NmmIconAction.Warning, 32, false);
				dialog.Shown += (sender, args) => cancel.Focus();
				return dialog.ShowDialog(this) == DialogResult.OK;
			}
		}

		private bool ConfirmMissingArchiveUninstall(List<IMod> mods)
		{
			if (InvokeRequired)
			{
				bool r = false;
				Invoke((MethodInvoker)(() => r = ConfirmMissingArchiveUninstall(mods)));
				return r;
			}

			var missingMods = mods.Where(IsModArchiveMissingOnDisk).ToList();
			if (missingMods.Count == 0) return true;

			var msg = new StringBuilder();
			if (missingMods.Count == 1)
			{
				msg.AppendLine(LanguageManager.Get("Mods.MissingArchive.One.Message", "The archive for this mod is missing. NMM can uninstall it from the current setup, but it will not be reinstallable from the mod manager unless the archive is restored."));
				msg.AppendLine();
				msg.AppendLine(LanguageManager.Get("Mods.MissingArchive.One.Heading", "Missing archive:"));
			}
			else
			{
				msg.AppendLine(String.Format(LanguageManager.GetFormat("Mods.MissingArchive.Many.Message", "{0} selected mod archives are missing. NMM can uninstall these mods from the current setup, but they will not be reinstallable from the mod manager unless the archives are restored."), missingMods.Count));
				msg.AppendLine();
				msg.AppendLine(LanguageManager.Get("Mods.MissingArchive.Many.Heading", "Missing archives:"));
			}

			int n = 0;
			foreach (IMod mod in missingMods)
			{
				if (++n > 10) { msg.AppendLine(String.Format(LanguageManager.GetFormat("Mods.MissingArchive.MoreMods", "And {0} more mods."), missingMods.Count - 10)); break; }
				msg.AppendLine($"- {mod.ModName}");
			}

			msg.AppendLine();
			msg.AppendLine(LanguageManager.Get("Common.Action.ContinuePrompt", "Continue?"));
			return ExtendedMessageBox.Show(this, msg.ToString(), LanguageManager.Get("Mods.MissingArchive.Title", "Missing Mod Archive"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
		}

		private string ConfirmModFileOverwrite(string oldPath, string newPath)
		{
			if (InvokeRequired)
			{
				string r = null;
				Invoke((MethodInvoker)(() => r = ConfirmModFileOverwrite(oldPath, newPath)));
				return r;
			}

			if (!File.Exists(oldPath))
				return oldPath;

			switch (XtraMessageBox.Show(this,
				String.Format(LanguageManager.GetFormat("Mods.Overwrite.Message", "A mod archive already exists at:\r\n{0}\r\n\r\nWould you like to overwrite it?"), oldPath),
				LanguageManager.Get("Mods.Overwrite.Title", "Overwrite?"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question))
			{
				case DialogResult.Yes: return oldPath;
				case DialogResult.No: return newPath;
				default: return null;
			}
		}

		private OverwriteResult ConfirmItemOverwrite(string itemMessage, bool allowPerGroup, bool allowPerMod)
		{
			if (InvokeRequired)
			{
				OverwriteResult r = OverwriteResult.No;
				Invoke((MethodInvoker)(() => r = ConfirmItemOverwrite(itemMessage, allowPerGroup, allowPerMod)));
				return r;
			}
			return OverwriteForm.ShowDialog(this, itemMessage, allowPerGroup, allowPerMod);
		}

		private ConfirmUpgradeResult ConfirmModUpgrade(IMod oldMod, IMod newMod)
		{
			if (InvokeRequired)
			{
				ConfirmUpgradeResult r = ConfirmUpgradeResult.Cancel;
				Invoke((MethodInvoker)(() => r = ConfirmModUpgrade(oldMod, newMod)));
				return r;
			}
			switch (XtraMessageBox.Show(this,
				String.Format(LanguageManager.GetFormat("Mods.Upgrade.ConfirmMessage", "A newer version of '{0}' has been found.\r\nWould you like to upgrade?"), oldMod.ModName),
				LanguageManager.Get("Mods.Upgrade.ConfirmTitle", "Upgrade Mod?"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question))
			{
				case DialogResult.Yes: return ConfirmUpgradeResult.Upgrade;
				case DialogResult.No: return ConfirmUpgradeResult.NormalActivation;
				default: return ConfirmUpgradeResult.Cancel;
			}
		}
	}
}


