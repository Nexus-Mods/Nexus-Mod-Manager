using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Nexus.Client.BackgroundTasks;
using Nexus.Client.Games;
using Nexus.Client.PluginManagement.InstallationLog;
using Nexus.Client.PluginManagement.OrderLog;
using Nexus.Client.Plugins;
using Nexus.Client.UI;
using Nexus.Client.Util.Collections;

namespace Nexus.Client.PluginManagement
{
	/// <summary>
	/// The class the encapsulates managing plugins.
	/// </summary>
	/// <remarks>
	/// The list of managed plugins needs to be centralized to ensure integrity; having multiple managers, each
	/// with a potentially different list of managed plugins, would be disastrous. As such, this
	/// object is a singleton to help enforce that policy.
	/// Note, however, that the singleton nature of the manager is not meant to provide global access to the object.
	/// As such, there is no static accessor to retrieve the singleton instance. Instead, the
	/// <see cref="Initialize"/> method returns the only instance that should be used.
	/// </remarks>
	public class PluginManager : IPluginManager, ICollectionPluginStateManager
	{
		#region Singleton

		private static IPluginManager m_pmgCurrent = null;

		/// <summary>
		/// Initializes the singleton intances of the mod manager.
		/// </summary>
		/// <param name="p_gmdGameMode">The current game mode.</param>
		/// <param name="p_mprManagedPluginRegistry">The <see cref="PluginRegistry"/> that contains the list
		/// of managed <see cref="Plugin"/>s.</param>
		/// <param name="p_aplPluginLog">The <see cref="ActivePluginLog"/> tracking plugin activations for the
		/// current game mode.</param>
		/// <param name="p_polOrderLog">The <see cref="IPluginOrderLog"/> tracking plugin order for the
		/// current game mode.</param>
		/// <param name="p_povOrderValidator">The object that validates plugin order.</param>
		/// <exception cref="InvalidOperationException">Thrown if the plugin manager has already
		/// been initialized.</exception>
		public static IPluginManager Initialize(IGameMode p_gmdGameMode, PluginRegistry p_mprManagedPluginRegistry, ActivePluginLog p_aplPluginLog, IPluginOrderLog p_polOrderLog, IPluginOrderValidator p_povOrderValidator)
		{
			return Initialize(p_gmdGameMode, p_mprManagedPluginRegistry, p_aplPluginLog, p_polOrderLog, p_povOrderValidator, false);
		}

		public static IPluginManager Initialize(IGameMode p_gmdGameMode, PluginRegistry p_mprManagedPluginRegistry, ActivePluginLog p_aplPluginLog, IPluginOrderLog p_polOrderLog, IPluginOrderValidator p_povOrderValidator, bool p_booPluginRestrictionsDisabled)
		{
			if (m_pmgCurrent != null)
			{
				throw new InvalidOperationException(
					"The Plugin Manager has already been initialized.");
			}

			m_pmgCurrent = new PluginManager(p_gmdGameMode, p_mprManagedPluginRegistry, p_aplPluginLog, p_polOrderLog, p_povOrderValidator,	p_booPluginRestrictionsDisabled);

			return m_pmgCurrent;
		}

		/// <summary>
		/// Releases the singleton plugin manager and detaches its snapshot invalidation handlers.
		/// </summary>
		public void Release()
		{
			UnhookSnapshotInvalidation();
			InvalidateCurrentSnapshot();
			m_pmgCurrent = null;
		}

		#endregion

		private readonly PluginSnapshotBuilder m_psbSnapshotBuilder = new PluginSnapshotBuilder();
		private volatile PluginSnapshot m_psnCurrentSnapshot;
		private bool m_booPluginRestrictionsDisabled;

		#region Properties

		/// <summary>
		/// Gets the current game mode.
		/// </summary>
		/// <value>The current game mode.</value>
		protected IGameMode GameMode { get; private set; }

		/// <summary>
		/// Gets the <see cref="PluginRegistry"/> that contains the list
		/// of managed <see cref="Plugin"/>s.
		/// </summary>
		/// <value>The <see cref="PluginRegistry"/> that contains the list
		/// of managed <see cref="Plugin"/>s.</value>
		public PluginRegistry ManagedPluginRegistry { get; set; }

		/// <summary>
		/// Gets the <see cref="ActivePluginLog"/> tracking plugin activations for the current game mode.
		/// </summary>
		/// <value>The <see cref="ActivePluginLog"/> tracking plugin activations for the current game mode.</value>
		public ActivePluginLog ActivePluginLog { get; private set; }

		/// <summary>
		/// Gets the <see cref="IPluginOrderLog"/> tracking plugin order for the current game mode.
		/// </summary>
		/// <value>The <see cref="IPluginOrderLog"/> tracking plugin order for the current game mode.</value>
		public IPluginOrderLog PluginOrderLog { get; private set; }

		/// <summary>
		/// Gets the object that validates plugin order.
		/// </summary>
		/// <value>The object that validates plugin order.</value>
		protected IPluginOrderValidator OrderValidator { get; private set; }

		/// <summary>
		/// Gets the list of mods being managed by the mod manager.
		/// </summary>
		/// <value>The list of mods being managed by the mod manager.</value>
		public ReadOnlyObservableList<Plugin> ManagedPlugins
		{
			get
			{
				return PluginOrderLog.OrderedPlugins;
			}
		}

		/// <summary>
		/// Gets the list of mods being managed by the mod manager.
		/// </summary>
		/// <value>The list of mods being managed by the mod manager.</value>
		public ReadOnlyObservableList<Plugin> ActivePlugins
		{
			get
			{
				return ActivePluginLog.ActivePlugins;
			}
		}

		/// <summary>Gets the committed ordered collection for UI subscriptions and snapshot invalidation.</summary>
		internal ReadOnlyObservableList<Plugin> ObservedManagedPlugins
		{
			get
			{
				PluginOrderLog log = PluginOrderLog as PluginOrderLog;
				return log == null ? ManagedPlugins : log.CommittedOrderedPlugins;
			}
		}

		/// <summary>Gets the committed active collection for UI subscriptions and snapshot invalidation.</summary>
		internal ReadOnlyObservableList<Plugin> ObservedActivePlugins { get { return ActivePluginLog.CommittedActivePlugins; } }

		/// <summary>
		/// Gets the max allowed number of active plugins.
		/// </summary>
		/// <value>The max allowed number of active plugins (0 if there's no limit).</value>
		public Int32 MaxAllowedActivePluginsCount
		{
			get
			{
				return GameMode.MaxAllowedActivePluginsCount;
			}
		}

		/// <summary>
		/// Gets the current validated plugin snapshot, rebuilding it only after plugin state changes.
		/// </summary>
		public PluginSnapshot CurrentSnapshot
		{
			get
			{
				PluginSnapshot psnSnapshot = m_psnCurrentSnapshot;

				if (psnSnapshot != null)
					return psnSnapshot;

				psnSnapshot = BuildPluginSnapshot();
				m_psnCurrentSnapshot = psnSnapshot;
				return psnSnapshot;
			}
		}

		public bool PluginRestrictionsDisabled
		{
			get
			{
				return m_booPluginRestrictionsDisabled;
			}
		}

		#endregion

		private PluginManagementPolicy Policy
		{
			get
			{
				return GameMode.PluginManagementPolicy ?? new PluginManagementPolicy();
			}
		}

		private PluginSnapshot BuildPluginSnapshot()
		{
			return BuildPluginSnapshot(
				new List<Plugin>(ManagedPlugins),
				new HashSet<Plugin>(
					ActivePlugins.Where(x => x != null),
					PluginComparer.Filename));
		}

		private PluginSnapshot BuildPluginSnapshot(IList<Plugin> p_lstOrderedPlugins, ISet<Plugin> p_setActivePlugins)
		{
			return BuildPluginSnapshot(
				p_lstOrderedPlugins,
				p_setActivePlugins,
				PluginRestrictionsDisabled
					? PluginRestrictionMode.Disabled
					: PluginRestrictionMode.Enforced);
		}

		private PluginSnapshot BuildPluginSnapshot(IList<Plugin> p_lstOrderedPlugins, ISet<Plugin> p_setActivePlugins, PluginRestrictionMode p_prmRestrictionMode)
		{
			return m_psbSnapshotBuilder.Build(
				Policy,
				p_lstOrderedPlugins,
				ResolveGameManagedActivation(p_lstOrderedPlugins, p_setActivePlugins),
				p_prmRestrictionMode);
		}

		/// <summary>Derives game-controlled activation before validation or persistence without changing ordering permissions.</summary>
		private ISet<Plugin> ResolveGameManagedActivation(IList<Plugin> installed, ISet<Plugin> requested)
		{
			PluginManagementPolicy policy = Policy;
			if (!policy.UseStarfieldActivationRules) return requested;
			HashSet<string> activeNames = policy.ResolveActivePluginNames(installed.Where(x => x != null).Select(x => x.Filename),
				(requested ?? new HashSet<Plugin>()).Where(x => x != null).Select(x => x.Filename));
			return new HashSet<Plugin>(installed.Where(x => x != null && activeNames.Contains(Path.GetFileName(x.Filename))), PluginComparer.Filename);
		}

		/// <summary>Refreshes derived activation inside an existing registration transaction without validating an incomplete install.</summary>
		private void RefreshGameManagedActivation()
		{
			if (!Policy.UseStarfieldActivationRules) return;
			var current = new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename);
			ISet<Plugin> effective = ResolveGameManagedActivation(new List<Plugin>(PluginOrderLog.OrderedPlugins), current);
			List<Plugin> removed = current.Where(x => !effective.Contains(x)).ToList();
			List<Plugin> added = effective.Where(x => !current.Contains(x)).ToList();
			if (removed.Count > 0) ActivePluginLog.DeactivatePlugins(removed);
			if (added.Count > 0) ActivePluginLog.ActivatePlugins(added);
		}

		/// <summary>
		/// Hooks the plugin collections that invalidate the cached snapshot when their contents change.
		/// </summary>
		private void HookSnapshotInvalidation()
		{
			ObservedManagedPlugins.CollectionChanged += PluginStateCollectionChanged;
			ObservedActivePlugins.CollectionChanged += PluginStateCollectionChanged;
		}

		/// <summary>
		/// Unhooks the plugin collections used to invalidate the cached snapshot.
		/// </summary>
		private void UnhookSnapshotInvalidation()
		{
			ObservedManagedPlugins.CollectionChanged -= PluginStateCollectionChanged;
			ObservedActivePlugins.CollectionChanged -= PluginStateCollectionChanged;
		}

		/// <summary>
		/// Invalidates the cached snapshot after an ordered or active plugin collection change.
		/// </summary>
		/// <param name="p_objSender">The event sender.</param>
		/// <param name="p_nceArgs">The collection-change event arguments.</param>
		private void PluginStateCollectionChanged(object p_objSender, NotifyCollectionChangedEventArgs p_nceArgs)
		{
			InvalidateCurrentSnapshot();
		}

		/// <summary>
		/// Invalidates the cached plugin snapshot.
		/// </summary>
		private void InvalidateCurrentSnapshot()
		{
			m_psnCurrentSnapshot = null;
		}

		private List<Plugin> GetPolicyCorrectedOrder(
			IList<Plugin> p_lstPlugins)
		{
			return GetPolicyCorrectedOrder(
				p_lstPlugins,
				PluginRestrictionsDisabled);
		}

		private List<Plugin> GetPolicyCorrectedOrder(
			IList<Plugin> p_lstPlugins,
			bool p_booRestrictionsDisabled)
		{
			List<Plugin> plugins = new List<Plugin>();
			HashSet<Plugin> seenPlugins = new HashSet<Plugin>(PluginComparer.Filename);

			foreach (Plugin plugin in p_lstPlugins ?? new List<Plugin>())
			{
				if (plugin != null && seenPlugins.Add(plugin))
					plugins.Add(plugin);
			}

			foreach (Plugin plugin in ManagedPlugins)
			{
				if (plugin != null && seenPlugins.Add(plugin))
					plugins.Add(plugin);
			}

			if (!p_booRestrictionsDisabled)
				return m_psbSnapshotBuilder.CorrectStable(Policy, plugins);

			plugins = RestoreProtectedPluginPositions(plugins);
			if (Policy.UseStarfieldActivationRules)
			{
				// Unrestricted mod sorting must still reflect the final section that Starfield actually loads.
				List<Plugin> blueprints = m_psbSnapshotBuilder.CorrectStable(Policy, plugins)
					.Where(IsBlueprintPlugin).ToList();
				plugins.RemoveAll(IsBlueprintPlugin);
				plugins.AddRange(blueprints);
			}
			return plugins;
		}

		/// <summary>Identifies the parsed native Blueprint section independently of activation and order locks.</summary>
		private static bool IsBlueprintPlugin(Plugin plugin)
		{
			return plugin != null && plugin.Metadata != null && (plugin.Metadata.SpecialFlags & PluginSpecialFlags.Blueprint) != 0;
		}

		/// <summary>
		/// Restores the authoritative positions of critical and official unmanaged plugins while preserving the requested order of all other plugins.
		/// </summary>
		/// <param name="p_lstPlugins">The requested plugin order.</param>
		/// <returns>The normalized plugin order with protected plugins restored to their authoritative positions.</returns>
		private List<Plugin> RestoreProtectedPluginPositions(List<Plugin> p_lstPlugins)
		{
			List<Plugin> plugins = p_lstPlugins == null
				? new List<Plugin>()
				: new List<Plugin>(
					p_lstPlugins.Where(x => x != null));

			List<Plugin> protectedPlugins = plugins
				.Where(IsProtectedPlugin)
				.Distinct(PluginComparer.Filename)
				.ToList();

			if (protectedPlugins.Count == 0)
				return plugins;

			List<Plugin> currentOrder =
				new List<Plugin>(
					PluginOrderLog.OrderedPlugins.Where(x => x != null));

			/*
			 * Used only to determine the canonical position of newly discovered
			 * critical plugins. The order of normal plugins is not taken from
			 * this list.
			 */
			List<Plugin> strictReferenceOrder =
				m_psbSnapshotBuilder.CorrectStable(Policy, plugins);

			plugins.RemoveAll(IsProtectedPlugin);

			foreach (Plugin plugin in protectedPlugins.OrderBy(
						 x => GetProtectedPluginTargetIndex(
							 x,
							 currentOrder,
							 strictReferenceOrder)))
			{
				int targetIndex = GetProtectedPluginTargetIndex(
					plugin,
					currentOrder,
					strictReferenceOrder);

				targetIndex = Math.Max(
					0,
					Math.Min(targetIndex, plugins.Count));

				plugins.Insert(targetIndex, plugin);
			}

			return plugins;
		}

		private int GetProtectedPluginTargetIndex(
			Plugin p_plgPlugin,
			IList<Plugin> p_lstCurrentOrder,
			IList<Plugin> p_lstStrictReferenceOrder)
		{
			int currentIndex = FindPluginIndex(
				p_lstCurrentOrder,
				p_plgPlugin);

			int strictIndex = FindPluginIndex(
				p_lstStrictReferenceOrder,
				p_plgPlugin);

			/*
			 * Critical base plugins use their canonical strict position.
			 *
			 * Official unmanaged plugins, including entries loaded from .ccc,
			 * retain their current authoritative position.
			 */
			if (IsOrderedCriticalPlugin(p_plgPlugin))
			{
				return strictIndex >= 0
					? strictIndex
					: Math.Max(0, currentIndex);
			}

			return currentIndex >= 0
				? currentIndex
				: Math.Max(0, strictIndex);
		}

		/// <summary>
		/// Gets whether the specified plugin is protected from activation and ordering changes.
		/// </summary>
		/// <param name="p_plgPlugin">The plugin to inspect.</param>
		/// <returns><c>true</c> if the plugin is critical or officially unmanaged; otherwise, <c>false</c>.</returns>
		private bool IsProtectedPlugin(Plugin p_plgPlugin)
		{
			return p_plgPlugin != null &&
				   GameMode.IsCriticalPlugin(p_plgPlugin);
		}

		/// <summary>Adds installed plugins that the game policy requires to stay active.</summary>
		private void IncludeRequiredActivePlugins(IList<Plugin> p_lstOrderedPlugins, ISet<Plugin> p_setActivePlugins)
		{
			PluginManagementPolicy policy = Policy;
			p_setActivePlugins.UnionWith(p_lstOrderedPlugins.Where(plugin =>
				plugin != null && (IsProtectedPlugin(plugin) || policy.IsForcedActivePlugin(plugin.Filename))));
		}

		/// <summary>Identifies official plugin order owned by the game through its configured policy.</summary>
		private bool IsGameManagedPluginOrder(Plugin plugin)
		{
			return plugin != null && Policy.IsPluginOrderManagedByGame(plugin.Filename,
				plugin.Metadata == null ? PluginSpecialFlags.None : plugin.Metadata.SpecialFlags);
		}

		private bool IsOrderedCriticalPlugin(Plugin p_plgPlugin)
		{
			if (p_plgPlugin == null)
				return false;

			return (GameMode.OrderedCriticalPluginNames ??
					new string[0])
				.Contains(
					p_plgPlugin.Filename,
					StringComparer.OrdinalIgnoreCase);
		}

		private static int FindPluginIndex(
			IList<Plugin> p_lstPlugins,
			Plugin p_plgPlugin)
		{
			if (p_lstPlugins == null || p_plgPlugin == null)
				return -1;

			for (int i = 0; i < p_lstPlugins.Count; i++)
			{
				if (PluginComparer.Filename.Equals(
						p_lstPlugins[i],
						p_plgPlugin))
				{
					return i;
				}
			}

			return -1;
		}

		private bool TryApplyPluginState(IList<Plugin> p_lstOrderedPlugins, ISet<Plugin> p_setActivePlugins)
		{
			IList<PluginValidationDiagnostic> lstBlockingDiagnostics;
			return TryApplyPluginState(p_lstOrderedPlugins, p_setActivePlugins, out lstBlockingDiagnostics);
		}

		/// <summary>
		/// Applies a requested plugin state when it does not introduce validation errors that are absent from the current state.
		/// Existing errors therefore do not prevent incremental repair operations.
		/// </summary>
		/// <param name="p_lstOrderedPlugins">The requested plugin order.</param>
		/// <param name="p_setActivePlugins">The requested active plugin set.</param>
		/// <param name="p_lstBlockingDiagnostics">The newly introduced errors that blocked the operation.</param>
		/// <param name="orderIncludesNativeConstraints">Whether the complete order already satisfies the Collection and native precedence graph.</param>
		/// <returns><c>true</c> if the requested state was applied; otherwise, <c>false</c>.</returns>
		private bool TryApplyPluginState(IList<Plugin> p_lstOrderedPlugins, ISet<Plugin> p_setActivePlugins, out IList<PluginValidationDiagnostic> p_lstBlockingDiagnostics, bool orderIncludesNativeConstraints = false)
		{
			p_lstBlockingDiagnostics = new List<PluginValidationDiagnostic>();

			// Collection graph ordering already includes native precedence. Restoring the old positions
			// of official plugins here would put protected Starfield Blueprints back above ordinary plugins.
			List<Plugin> correctedOrder = orderIncludesNativeConstraints ? new List<Plugin>(p_lstOrderedPlugins) : GetPolicyCorrectedOrder(p_lstOrderedPlugins);
			HashSet<Plugin> desiredActivePlugins = new HashSet<Plugin>(p_setActivePlugins == null ? new List<Plugin>() : p_setActivePlugins.Where(x => x != null), PluginComparer.Filename);

			IncludeRequiredActivePlugins(correctedOrder, desiredActivePlugins);

			PluginSnapshot currentSnapshot = CurrentSnapshot;
			PluginSnapshot snapshot = BuildPluginSnapshot(correctedOrder, desiredActivePlugins);
			List<PluginValidationDiagnostic> blockingDiagnostics = GetNewBlockingDiagnostics(currentSnapshot, snapshot);

			if (blockingDiagnostics.Count > 0)
			{
				p_lstBlockingDiagnostics = blockingDiagnostics;
				TracePluginDiagnostics(blockingDiagnostics);
				return false;
			}

			ApplyValidatedPluginState(correctedOrder, desiredActivePlugins, snapshot);
			return true;
		}

		/// <summary>
		/// Persists a plugin state that has already passed validation.
		/// </summary>
		private void ApplyValidatedPluginState(IList<Plugin> p_lstCorrectedOrder, ISet<Plugin> p_setDesiredActivePlugins, PluginSnapshot p_psnSnapshot)
		{
			p_setDesiredActivePlugins = ResolveGameManagedActivation(p_lstCorrectedOrder, p_setDesiredActivePlugins);
			HashSet<Plugin> currentActivePlugins = new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename);
			bool orderChanged = !PluginOrdersEqual(PluginOrderLog.OrderedPlugins, p_lstCorrectedOrder);
			List<Plugin> pluginsToDeactivate = currentActivePlugins.Where(x => !p_setDesiredActivePlugins.Contains(x)).ToList();
			List<Plugin> pluginsToActivate = p_setDesiredActivePlugins.Where(x => !currentActivePlugins.Contains(x)).ToList();

			if (!orderChanged && pluginsToDeactivate.Count == 0 && pluginsToActivate.Count == 0)
			{
				m_psnCurrentSnapshot = p_psnSnapshot;
				return;
			}

			Transactions.TransactionScope transaction = null;

			try
			{
				transaction = new Transactions.TransactionScope();

				if (orderChanged)
					PluginOrderLog.SetPluginOrder(p_lstCorrectedOrder);

				if (pluginsToDeactivate.Count > 0)
					ActivePluginLog.DeactivatePlugins(pluginsToDeactivate);

				if (pluginsToActivate.Count > 0)
					ActivePluginLog.ActivatePlugins(pluginsToActivate);

				transaction.Complete();
				m_psnCurrentSnapshot = p_psnSnapshot;
			}
			finally
			{
				if (transaction != null)
					transaction.Dispose();
			}
		}

		/// <summary>
		/// Gets candidate validation errors that are not already present in the current plugin state.
		/// </summary>
		/// <param name="p_psnCurrentSnapshot">The current plugin snapshot.</param>
		/// <param name="p_psnCandidateSnapshot">The candidate plugin snapshot.</param>
		/// <returns>The newly introduced blocking diagnostics.</returns>
		private static List<PluginValidationDiagnostic> GetNewBlockingDiagnostics(PluginSnapshot p_psnCurrentSnapshot, PluginSnapshot p_psnCandidateSnapshot)
		{
			List<PluginValidationDiagnostic> candidateErrors = p_psnCandidateSnapshot == null
				? new List<PluginValidationDiagnostic>()
				: p_psnCandidateSnapshot.Diagnostics.Where(x => x.Severity == PluginValidationSeverity.Error).ToList();

			if (candidateErrors.Count == 0 || p_psnCurrentSnapshot == null || !p_psnCurrentSnapshot.HasErrors)
				return candidateErrors;

			HashSet<string> currentErrorKeys = new HashSet<string>(
				p_psnCurrentSnapshot.Diagnostics
					.Where(x => x.Severity == PluginValidationSeverity.Error)
					.Select(GetValidationDiagnosticKey),
				StringComparer.OrdinalIgnoreCase);

			return candidateErrors
				.Where(x => !currentErrorKeys.Contains(GetValidationDiagnosticKey(x)))
				.ToList();
		}

		/// <summary>
		/// Adds validation diagnostics without duplicating the same plugin/issue/message identity.
		/// </summary>
		private static void AddUniqueDiagnostics(ICollection<PluginValidationDiagnostic> p_clcTarget, IEnumerable<PluginValidationDiagnostic> p_enmDiagnostics)
		{
			if (p_clcTarget == null)
				return;

			HashSet<string> existingKeys = new HashSet<string>(
				p_clcTarget.Where(x => x != null).Select(GetValidationDiagnosticKey),
				StringComparer.OrdinalIgnoreCase);

			foreach (PluginValidationDiagnostic diagnostic in p_enmDiagnostics ?? Enumerable.Empty<PluginValidationDiagnostic>())
			{
				if (diagnostic != null && existingKeys.Add(GetValidationDiagnosticKey(diagnostic)))
					p_clcTarget.Add(diagnostic);
			}
		}

		/// <summary>
		/// Builds a stable identity for a validation diagnostic so current and candidate states can be compared.
		/// </summary>
		/// <param name="p_pvdDiagnostic">The validation diagnostic.</param>
		/// <returns>A filename-, issue- and message-based diagnostic identity.</returns>
		private static string GetValidationDiagnosticKey(PluginValidationDiagnostic p_pvdDiagnostic)
		{
			if (p_pvdDiagnostic == null)
				return String.Empty;

			string pluginName = p_pvdDiagnostic.Plugin == null
				? String.Empty
				: Path.GetFileName(p_pvdDiagnostic.Plugin.Filename) ?? String.Empty;

			return pluginName + "|" + p_pvdDiagnostic.Kind + "|" + (p_pvdDiagnostic.Message ?? String.Empty).Trim();
		}

		/// <summary>
		/// Determines whether two plugin sequences contain the same plugins in the same order.
		/// </summary>
		/// <param name="p_lstFirst">The first plugin sequence.</param>
		/// <param name="p_lstSecond">The second plugin sequence.</param>
		/// <returns><c>true</c> if both sequences have the same filename-based order; otherwise, <c>false</c>.</returns>
		private static bool PluginOrdersEqual(IList<Plugin> p_lstFirst, IList<Plugin> p_lstSecond)
		{
			if (ReferenceEquals(p_lstFirst, p_lstSecond))
				return true;

			if (p_lstFirst == null || p_lstSecond == null || p_lstFirst.Count != p_lstSecond.Count)
				return false;

			PluginComparer pcpComparer = PluginComparer.Filename;

			for (int intIndex = 0; intIndex < p_lstFirst.Count; intIndex++)
			{
				if (!pcpComparer.Equals(p_lstFirst[intIndex], p_lstSecond[intIndex]))
					return false;
			}

			return true;
		}

		private void TracePluginDiagnostics(PluginSnapshot snapshot)
		{
			TracePluginDiagnostics(snapshot == null ? null : snapshot.Diagnostics);
		}

		/// <summary>
		/// Writes blocking plugin validation diagnostics to the trace log.
		/// </summary>
		/// <param name="p_enmDiagnostics">The diagnostics to trace.</param>
		private void TracePluginDiagnostics(IEnumerable<PluginValidationDiagnostic> p_enmDiagnostics)
		{
			foreach (PluginValidationDiagnostic diagnostic in p_enmDiagnostics ?? Enumerable.Empty<PluginValidationDiagnostic>())
				if (diagnostic != null && diagnostic.Severity == PluginValidationSeverity.Error)
					Trace.TraceWarning("Plugin state rejected: {0} - {1}", diagnostic.Plugin == null ? String.Empty : diagnostic.Plugin.Filename, diagnostic.Message);
		}

		/// <summary>
		/// Attempts to enable or disable non-critical plugin sorting and dependency restrictions.
		/// </summary>
		/// <param name="p_booDisabled">Whether plugin restrictions should be disabled.</param>
		/// <param name="p_psnValidationSnapshot">The resulting snapshot, or the strict snapshot that prevented the transition.</param>
		/// <returns><c>true</c> if the requested mode was applied; otherwise, <c>false</c>.</returns>
		public bool TrySetPluginRestrictionsDisabled(bool p_booDisabled, out PluginSnapshot p_psnValidationSnapshot)
		{
			if (PluginRestrictionsDisabled == p_booDisabled)
			{
				p_psnValidationSnapshot = CurrentSnapshot;
				return true;
			}

			/*
			 * Entering unrestricted mode does not change plugin order or active
			 * state. It only changes how the current state is validated.
			 */
			if (p_booDisabled)
			{
				m_booPluginRestrictionsDisabled = true;
				InvalidateCurrentSnapshot();

				p_psnValidationSnapshot = CurrentSnapshot;
				return true;
			}

			/*
			 * Build the order that would be used under normal restrictions.
			 * Order-only violations can therefore be corrected automatically.
			 */
			List<Plugin> strictOrder = GetPolicyCorrectedOrder(
				new List<Plugin>(PluginOrderLog.OrderedPlugins),
				false);

			HashSet<Plugin> activePlugins = new HashSet<Plugin>(
				ActivePlugins.Where(x => x != null),
				PluginComparer.Filename);

			IncludeRequiredActivePlugins(strictOrder, activePlugins);

			/*
			 * Validate explicitly in strict mode before changing the current mode.
			 * Missing or inactive masters prevent the transition.
			 */
			PluginSnapshot strictSnapshot = BuildPluginSnapshot(
				strictOrder,
				activePlugins,
				PluginRestrictionMode.Enforced);

			if (strictSnapshot.HasErrors)
			{
				TracePluginDiagnostics(strictSnapshot);
				p_psnValidationSnapshot = strictSnapshot;
				return false;
			}

			/*
			 * Temporarily enter strict mode before applying the corrected state,
			 * because TryApplyPluginState uses the current restriction mode.
			 */
			m_booPluginRestrictionsDisabled = false;
			InvalidateCurrentSnapshot();

			if (!TryApplyPluginState(strictOrder, activePlugins))
			{
				/*
				 * Defensive rollback: restoring unrestricted mode is necessary
				 * only if applying the previously validated strict state fails.
				 */
				m_booPluginRestrictionsDisabled = true;
				InvalidateCurrentSnapshot();

				p_psnValidationSnapshot = strictSnapshot;
				return false;
			}

			p_psnValidationSnapshot = CurrentSnapshot;
			return true;
		}

		private Plugin ResolvePluginPath(string p_strPath)
		{
			if (String.IsNullOrWhiteSpace(p_strPath))
				return null;

			string strPath = p_strPath;
			if (!Path.IsPathRooted(strPath))
				strPath = Path.Combine(GameMode.GameModeEnvironmentInfo.InstallationPath, strPath);

			Plugin plugin = ManagedPluginRegistry.GetPlugin(strPath);
			if (plugin == null && ManagedPluginRegistry.IsActivatiblePluginFile(strPath))
			{
				AddPlugin(strPath);
				plugin = ManagedPluginRegistry.GetPlugin(strPath);
			}
			return plugin;
		}

		#region Constructors

		/// <summary>
		/// A simple constructor that initializes the object with its dependencies.
		/// </summary>
		/// <param name="p_gmdGameMode">The current game mode.</param>
		/// <param name="p_mprManagedPluginRegistry">The <see cref="PluginRegistry"/> that contains the list
		/// of managed <see cref="Plugin"/>s.</param>
		/// <param name="p_aplPluginLog">The <see cref="ActivePluginLog"/> tracking plugin activations for the
		/// current game mode.</param>
		/// <param name="p_polOrderLog">The <see cref="IPluginOrderLog"/> tracking plugin order for the
		/// current game mode.</param>
		/// <param name="p_povOrderValidator">The object that validates plugin order.</param>
		private PluginManager(IGameMode p_gmdGameMode, PluginRegistry p_mprManagedPluginRegistry, ActivePluginLog p_aplPluginLog, IPluginOrderLog p_polOrderLog, IPluginOrderValidator p_povOrderValidator, bool p_booPluginRestrictionsDisabled)
		{
			GameMode = p_gmdGameMode;
			ManagedPluginRegistry = p_mprManagedPluginRegistry;
			ActivePluginLog = p_aplPluginLog;
			PluginOrderLog = p_polOrderLog;
			OrderValidator = p_povOrderValidator;

			m_booPluginRestrictionsDisabled = p_booPluginRestrictionsDisabled;

			HookSnapshotInvalidation();

			HashSet<Plugin> activePlugins =	new HashSet<Plugin>(
					ActivePlugins.Where(x => x != null),
					PluginComparer.Filename);

			IEnumerable<string> protectedPluginNames = (GameMode.OrderedCriticalPluginNames ??
				 new string[0])
				.Concat(
					GameMode.OrderedOfficialUnmanagedPluginNames ??
					new string[0])
				.Concat(Policy.ForcedActivePlugins.Select(name => Path.Combine(GameMode.PluginDirectory, name)))
				.Distinct(StringComparer.OrdinalIgnoreCase);

			foreach (string strPlugin in protectedPluginNames)
			{
				Plugin plugin = ResolvePluginPath(strPlugin);

				if (plugin != null)
					activePlugins.Add(plugin);
			}

			TryApplyPluginState(
				new List<Plugin>(
					PluginOrderLog.OrderedPlugins),
				activePlugins);
		}

		#endregion

		#region Plugin Registration

		/// <summary>
		/// Adds the specified plugin to the list of managed plugins.
		/// </summary>
		/// <param name="p_strPluginPath">The path to the plugin to add.</param>
		/// <returns><c>true</c> if the specified plugin was added;
		/// <c>false</c> otherwise.</returns>
		public bool AddPlugin(string p_strPluginPath)
		{
			if (String.IsNullOrWhiteSpace(p_strPluginPath))
				return false;

			Transactions.TransactionScope tsTransaction = null;
			try
			{
				tsTransaction = new Transactions.TransactionScope();

				Plugin plgPlugin = ManagedPluginRegistry.GetPlugin(p_strPluginPath);
				bool booRegisteredNow = false;
				if (plgPlugin == null)
				{
					if (!ManagedPluginRegistry.RegisterPlugin(p_strPluginPath))
						return false;

					plgPlugin = ManagedPluginRegistry.GetPlugin(p_strPluginPath);
					if (plgPlugin == null)
						return false;

					booRegisteredNow = true;
				}

				List<Plugin> plugins = new List<Plugin>(PluginOrderLog.OrderedPlugins.Where(x => x != null));
				List<Plugin> matchingPlugins = plugins.Where(x => PluginComparer.Filename.Equals(x, plgPlugin)).ToList();
				bool booOrderNeedsRepair = matchingPlugins.Count != 1 || !ReferenceEquals(matchingPlugins[0], plgPlugin);

				if (booRegisteredNow || booOrderNeedsRepair)
				{
					plugins.RemoveAll(x => PluginComparer.Filename.Equals(x, plgPlugin));
					plugins.Add(plgPlugin);
					PluginOrderLog.SetPluginOrder(GetPolicyCorrectedOrder(plugins));
				}

				Plugin plgActiveMatch = ActivePlugins.FirstOrDefault(x => x != null && PluginComparer.Filename.Equals(x, plgPlugin));
				if (plgActiveMatch != null && !ReferenceEquals(plgActiveMatch, plgPlugin))
				{
					ActivePluginLog.DeactivatePlugin(plgActiveMatch);
					ActivePluginLog.ActivatePlugin(plgPlugin);
				}

				tsTransaction.Complete();
				return booRegisteredNow || booOrderNeedsRepair;
			}
			finally
			{
				if (tsTransaction != null)
					tsTransaction.Dispose();
			}
		}

		/// <summary>
		/// Registers all deployed plugins before applying the valid requested
		/// activation subset through the authoritative policy pipeline.
		/// </summary>
		public void IntegrateDeployedPlugins(IList<string> p_lstPluginPaths)
		{
			List<Plugin> requestedPlugins = RegisterDeployedPlugins(p_lstPluginPaths);

			if (requestedPlugins.Count == 0)
				return;

			List<Plugin> correctedOrder =
				GetPolicyCorrectedOrder(new List<Plugin>(PluginOrderLog.OrderedPlugins));

			HashSet<Plugin> currentActive =
				new HashSet<Plugin>(
					ActivePlugins.Where(x => x != null),
					PluginComparer.Filename);

			List<Plugin> requestedInactive = requestedPlugins
				.Where(x => !currentActive.Contains(x) && CanChangeActiveState(x))
				.ToList();

			if (requestedInactive.Count == 0)
				return;

			HashSet<Plugin> requestedActive =
				new HashSet<Plugin>(currentActive, PluginComparer.Filename);
			requestedActive.UnionWith(requestedInactive);

			PluginSnapshot currentSnapshot = CurrentSnapshot;
			PluginSnapshot requestedSnapshot = BuildPluginSnapshot(correctedOrder, requestedActive);

			if (GetNewBlockingDiagnostics(currentSnapshot, requestedSnapshot).Count == 0)
			{
				TryApplyPluginState(correctedOrder, requestedActive);
				return;
			}

			// Keep genuinely invalid plugins registered but inactive. Iterate in the
			// corrected order so newly deployed masters are considered before their
			// dependants, independently of archive file order.
			HashSet<Plugin> validActive =
				new HashSet<Plugin>(currentActive, PluginComparer.Filename);
			HashSet<Plugin> pending =
				new HashSet<Plugin>(requestedInactive, PluginComparer.Filename);

			bool stateExpanded;
			do
			{
				stateExpanded = false;

				foreach (Plugin candidate in
					correctedOrder.Where(x => pending.Contains(x)).ToList())
				{
					HashSet<Plugin> testActive =
						new HashSet<Plugin>(validActive, PluginComparer.Filename);
					testActive.Add(candidate);

					if (GetNewBlockingDiagnostics(currentSnapshot, BuildPluginSnapshot(correctedOrder, testActive)).Count > 0)
						continue;

					validActive.Add(candidate);
					pending.Remove(candidate);
					stateExpanded = true;
				}
			}
			while (stateExpanded);

			if (!validActive.SetEquals(currentActive))
				TryApplyPluginState(correctedOrder, validActive);

			if (pending.Count > 0)
			{
				Trace.TraceWarning(
					"Some deployed plugins remain inactive because their requested state is invalid: {0}",
					String.Join(
						", ",
						pending.Select(x => Path.GetFileName(x.Filename)).ToArray()));

				HashSet<Plugin> rejectedActive =
					new HashSet<Plugin>(validActive, PluginComparer.Filename);
				rejectedActive.UnionWith(pending);
				TracePluginDiagnostics(GetNewBlockingDiagnostics(currentSnapshot,
					BuildPluginSnapshot(correctedOrder, rejectedActive)));
			}
		}

		/// <summary>Honors Collection overwrite authorization while restoring ordinary plugin enforcement after the synchronous state update.</summary>
		public bool TryReconcileCollectionPluginState(IList<string> deployedPaths, IDictionary<string, bool> requestedActivation,
			IList<IList<string>> relativeOrder, out IList<PluginValidationDiagnostic> diagnostics)
		{
			bool restrictionsWereDisabled = m_booPluginRestrictionsDisabled;
			try
			{
				// The Collection holds the target mutation lease; no asynchronous work runs inside this policy scope.
				m_booPluginRestrictionsDisabled = true;
				InvalidateCurrentSnapshot();
				if (!TryReconcileDeployedPlugins(deployedPaths, requestedActivation, out diagnostics))
					return false;
				if (relativeOrder != null && relativeOrder.Count > 0)
				{
					// Solve curator rules and native dependencies together. A separate correction afterward
					// can lift a master above another reviewed predecessor and silently undo the Collection order.
					if (!TrySetRelativePluginOrder(relativeOrder, out diagnostics, true)) return false;
				}
				else
				{
					List<Plugin> dependencyOrder = GetPolicyCorrectedOrder(PluginOrderLog.OrderedPlugins.ToList(), false);
					var dependencyActive = new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename);
					ApplyValidatedPluginState(dependencyOrder, dependencyActive, BuildPluginSnapshot(dependencyOrder, dependencyActive));
				}
				diagnostics = CurrentSnapshot.Diagnostics.Where(x => x != null).ToList();
				TracePluginDiagnostics(diagnostics);
				return true;
			}
			finally
			{
				m_booPluginRestrictionsDisabled = restrictionsWereDisabled;
				InvalidateCurrentSnapshot();
			}
		}

		/// <summary>
		/// Registers deployed plugins and applies the maximal valid installation-wide activation state without transient activation changes.
		/// </summary>
		/// <param name="p_lstDeployedPluginPaths">The plugin files deployed by the installation.</param>
		/// <param name="p_dicRequestedActivationStates">The final requested activation state keyed by plugin path.</param>
		/// <param name="p_lstBlockingDiagnostics">Validation errors for requests that could not be honored.</param>
		/// <returns><c>true</c> when every applicable request was honored; otherwise, <c>false</c>.</returns>
		public bool TryReconcileDeployedPlugins(IList<string> p_lstDeployedPluginPaths, IDictionary<string, bool> p_dicRequestedActivationStates, out IList<PluginValidationDiagnostic> p_lstBlockingDiagnostics)
		{
			RegisterDeployedPlugins(p_lstDeployedPluginPaths);

			List<PluginValidationDiagnostic> blockingDiagnostics = new List<PluginValidationDiagnostic>();
			p_lstBlockingDiagnostics = blockingDiagnostics;

			Dictionary<Plugin, bool> requestedStates = new Dictionary<Plugin, bool>(PluginComparer.Filename);
			foreach (KeyValuePair<string, bool> request in p_dicRequestedActivationStates ?? new Dictionary<string, bool>())
			{
				if (String.IsNullOrWhiteSpace(request.Key))
					continue;

				Plugin plugin = GetRegisteredPlugin(request.Key);
				if (plugin != null)
					requestedStates[plugin] = request.Value;
			}

			if (requestedStates.Count == 0)
				return true;

			List<Plugin> correctedOrder = GetPolicyCorrectedOrder(new List<Plugin>(PluginOrderLog.OrderedPlugins));
			HashSet<Plugin> currentActive = new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename);
			PluginSnapshot currentSnapshot = CurrentSnapshot;

			// Most scripted installs already describe a dependency-valid final state. Validate that complete
			// state once and apply it directly; only invalid requests need the granular recovery path below.
			HashSet<Plugin> completeRequestedActive = new HashSet<Plugin>(currentActive, PluginComparer.Filename);
			foreach (KeyValuePair<Plugin, bool> request in requestedStates)
			{
				if (!CanChangeActiveState(request.Key))
					continue;

				if (request.Value)
					completeRequestedActive.Add(request.Key);
				else
					completeRequestedActive.Remove(request.Key);
			}

			IncludeRequiredActivePlugins(correctedOrder, completeRequestedActive);

			PluginSnapshot completeRequestedSnapshot = BuildPluginSnapshot(correctedOrder, completeRequestedActive);
			if (GetNewBlockingDiagnostics(currentSnapshot, completeRequestedSnapshot).Count == 0)
			{
				ApplyValidatedPluginState(correctedOrder, completeRequestedActive, completeRequestedSnapshot);
				return true;
			}

			HashSet<Plugin> resolvedActive = new HashSet<Plugin>(currentActive, PluginComparer.Filename);
			HashSet<Plugin> requestedActive = new HashSet<Plugin>(
				requestedStates.Where(x => x.Value && CanChangeActiveState(x.Key)).Select(x => x.Key),
				PluginComparer.Filename);
			HashSet<Plugin> pendingDeactivation = new HashSet<Plugin>(
				requestedStates.Where(x => !x.Value && CanChangeActiveState(x.Key) && currentActive.Contains(x.Key)).Select(x => x.Key),
				PluginComparer.Filename);

			// Resolve explicit/implicit disables first. Requested-active plugins are controlled by this
			// scripted installation, so they may be dropped while evaluating a disable. Unrelated active
			// plugins are preserved and therefore correctly block an unsafe master deactivation.
			foreach (Plugin candidate in correctedOrder.AsEnumerable().Reverse().Where(x => pendingDeactivation.Contains(x)).ToList())
			{
				HashSet<Plugin> testActive = new HashSet<Plugin>(resolvedActive, PluginComparer.Filename);
				testActive.Remove(candidate);

				List<PluginValidationDiagnostic> candidateDiagnostics = ResolveControlledActivationErrors(
					correctedOrder, currentSnapshot, requestedActive, testActive);

				if (candidateDiagnostics.Count == 0)
				{
					resolvedActive = testActive;
					pendingDeactivation.Remove(candidate);
					continue;
				}

				Trace.TraceWarning(
					"Scripted plugin deactivation request was rejected to preserve the current valid state: {0}",
					candidate.Filename);
				AddUniqueDiagnostics(blockingDiagnostics, candidateDiagnostics);
			}

			// Reapply requested activations against the deactivation-resolved state. Iterating in the
			// corrected order naturally considers masters before their dependants.
			HashSet<Plugin> pendingActivation = new HashSet<Plugin>(
				requestedActive.Where(x => !resolvedActive.Contains(x)),
				PluginComparer.Filename);
			bool stateExpanded;
			do
			{
				stateExpanded = false;

				foreach (Plugin candidate in correctedOrder.Where(x => pendingActivation.Contains(x)).ToList())
				{
					HashSet<Plugin> testActive = new HashSet<Plugin>(resolvedActive, PluginComparer.Filename);
					testActive.Add(candidate);

					if (GetNewBlockingDiagnostics(currentSnapshot, BuildPluginSnapshot(correctedOrder, testActive)).Count > 0)
						continue;

					resolvedActive.Add(candidate);
					pendingActivation.Remove(candidate);
					stateExpanded = true;
				}
			}
			while (stateExpanded);

			foreach (Plugin candidate in pendingActivation)
			{
				HashSet<Plugin> rejectedActive = new HashSet<Plugin>(resolvedActive, PluginComparer.Filename);
				rejectedActive.Add(candidate);
				List<PluginValidationDiagnostic> candidateDiagnostics = GetNewBlockingDiagnostics(
					currentSnapshot, BuildPluginSnapshot(correctedOrder, rejectedActive));

				Trace.TraceWarning(
					"Scripted plugin activation request remains invalid after final reconciliation: {0}",
					candidate.Filename);
				AddUniqueDiagnostics(blockingDiagnostics, candidateDiagnostics);
			}

			IList<PluginValidationDiagnostic> applyDiagnostics;
			bool applied = TryApplyPluginState(correctedOrder, resolvedActive, out applyDiagnostics);
			if (!applied)
				AddUniqueDiagnostics(blockingDiagnostics, applyDiagnostics);

			if (blockingDiagnostics.Count > 0)
				TracePluginDiagnostics(blockingDiagnostics);

			p_lstBlockingDiagnostics = blockingDiagnostics;
			return applied && pendingDeactivation.Count == 0 && pendingActivation.Count == 0;
		}

		/// <summary>
		/// Registers deployed plugin files and repairs plugin-order/canonical references without changing requested activation state.
		/// </summary>
		/// <param name="p_lstPluginPaths">The deployed plugin paths to register.</param>
		/// <returns>The canonical registered plugin instances corresponding to the supplied paths.</returns>
		private List<Plugin> RegisterDeployedPlugins(IList<string> p_lstPluginPaths)
		{
			List<string> pluginPaths = (p_lstPluginPaths ?? new List<string>())
				.Where(x => !String.IsNullOrWhiteSpace(x) && IsActivatiblePluginFile(x))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();
			List<Plugin> registeredPlugins = new List<Plugin>();

			if (pluginPaths.Count == 0)
				return registeredPlugins;

			HashSet<Plugin> registeredPluginSet = new HashSet<Plugin>(PluginComparer.Filename);
			Transactions.TransactionScope registrationTransaction = null;

			try
			{
				registrationTransaction = new Transactions.TransactionScope();

				foreach (string pluginPath in pluginPaths)
				{
					Plugin plugin = ManagedPluginRegistry.GetPlugin(pluginPath);

					if (!File.Exists(pluginPath))
						throw new FileNotFoundException("A deployed plugin disappeared before it could be registered.", pluginPath);

					if (plugin == null)
					{
						if (!ManagedPluginRegistry.RegisterPlugin(pluginPath))
							throw new InvalidOperationException(string.Format("Failed to register deployed plugin '{0}'.", pluginPath));

						plugin = ManagedPluginRegistry.GetPlugin(pluginPath);
						if (plugin == null)
							throw new InvalidOperationException(string.Format("Plugin '{0}' was reported as registered but could not be loaded from the managed plugin registry.", pluginPath));
					}

					if (registeredPluginSet.Add(plugin))
						registeredPlugins.Add(plugin);
				}

				if (registeredPlugins.Count > 0)
				{
					Dictionary<Plugin, Plugin> canonicalRegisteredPlugins = new Dictionary<Plugin, Plugin>(PluginComparer.Filename);
					foreach (Plugin plugin in registeredPlugins)
						canonicalRegisteredPlugins[plugin] = plugin;

					List<Plugin> repairedOrder = new List<Plugin>();
					HashSet<Plugin> orderedPlugins = new HashSet<Plugin>(PluginComparer.Filename);

					foreach (Plugin orderedPlugin in PluginOrderLog.OrderedPlugins.Where(x => x != null))
					{
						Plugin canonicalPlugin;
						Plugin plugin = canonicalRegisteredPlugins.TryGetValue(orderedPlugin, out canonicalPlugin)
							? canonicalPlugin
							: orderedPlugin;

						if (orderedPlugins.Add(plugin))
							repairedOrder.Add(plugin);
					}

					foreach (Plugin plugin in registeredPlugins)
					{
						if (orderedPlugins.Add(plugin))
							repairedOrder.Add(plugin);
					}

					List<Plugin> correctedRegistrationOrder = GetPolicyCorrectedOrder(repairedOrder);
					if (!PluginOrdersEqual(PluginOrderLog.OrderedPlugins, correctedRegistrationOrder) ||
						!PluginOrderLog.OrderedPlugins.SequenceEqual(correctedRegistrationOrder))
					{
						PluginOrderLog.SetPluginOrder(correctedRegistrationOrder);
					}

					Dictionary<Plugin, Plugin> activePluginsByFilename = new Dictionary<Plugin, Plugin>(PluginComparer.Filename);
					foreach (Plugin activePlugin in ActivePlugins.Where(x => x != null))
						activePluginsByFilename[activePlugin] = activePlugin;

					foreach (Plugin plugin in registeredPlugins)
					{
						Plugin activeMatch;

						if (activePluginsByFilename.TryGetValue(plugin, out activeMatch) && !ReferenceEquals(activeMatch, plugin))
						{
							ActivePluginLog.DeactivatePlugin(activeMatch);
							ActivePluginLog.ActivatePlugin(plugin);
						}
					}
				}

				RefreshGameManagedActivation();
				registrationTransaction.Complete();
			}
			finally
			{
				if (registrationTransaction != null)
					registrationTransaction.Dispose();
			}

			return registeredPlugins;
		}

		/// <summary>
		/// Removes requested-active plugins that become newly invalid while evaluating a scripted deactivation.
		/// </summary>
		private List<PluginValidationDiagnostic> ResolveControlledActivationErrors(IList<Plugin> p_lstCorrectedOrder, PluginSnapshot p_psnCurrentSnapshot, ISet<Plugin> p_setRequestedActive, HashSet<Plugin> p_hstCandidateActive)
		{
			while (true)
			{
				List<PluginValidationDiagnostic> diagnostics = GetNewBlockingDiagnostics(
					p_psnCurrentSnapshot, BuildPluginSnapshot(p_lstCorrectedOrder, p_hstCandidateActive));

				List<Plugin> controlledInvalidPlugins = diagnostics
					.Where(x => x != null && x.Plugin != null && p_setRequestedActive.Contains(x.Plugin) && p_hstCandidateActive.Contains(x.Plugin))
					.Select(x => x.Plugin)
					.Distinct(PluginComparer.Filename)
					.ToList();

				if (controlledInvalidPlugins.Count == 0)
					return diagnostics;

				foreach (Plugin plugin in controlledInvalidPlugins)
					p_hstCandidateActive.Remove(plugin);
			}
		}

		/// <summary>
		/// Removes the given plugin from the list of managed plugins.
		/// </summary>
		/// <param name="p_plgPlugin">The plugin to remove.</param>
		public void RemovePlugin(Plugin p_plgPlugin)
		{
			RemovePluginsInternal(p_plgPlugin == null ? new List<Plugin>() : new List<Plugin> { p_plgPlugin });
		}

		/// <summary>
		/// Removes the specified plugin from the list of managed plugins.
		/// </summary>
		/// <param name="p_strPluginPath">The path to the plugin to remove.</param>
		public void RemovePlugin(string p_strPluginPath)
		{
			RemovePlugins(new List<string> { p_strPluginPath });
		}

		/// <summary>
		/// Removes multiple plugins from the managed, ordered and active collections as one transaction.
		/// </summary>
		/// <param name="p_lstPluginPaths">The plugin paths to remove.</param>
		public void RemovePlugins(IList<string> p_lstPluginPaths)
		{
			List<Plugin> plugins = new List<Plugin>();
			HashSet<Plugin> seenPlugins = new HashSet<Plugin>(PluginComparer.Filename);

			foreach (string pluginPath in p_lstPluginPaths ?? new List<string>())
			{
				if (String.IsNullOrWhiteSpace(pluginPath))
					continue;

				Plugin plugin = GetRegisteredPlugin(pluginPath);

				if (plugin != null && seenPlugins.Add(plugin))
					plugins.Add(plugin);
			}

			RemovePluginsInternal(plugins);
		}

		/// <summary>
		/// Removes resolved plugin instances with one transaction and one active/load-order persistence pass.
		/// </summary>
		/// <param name="p_lstPlugins">The resolved plugins to remove.</param>
		private void RemovePluginsInternal(IList<Plugin> p_lstPlugins)
		{
			List<Plugin> plugins = (p_lstPlugins ?? new List<Plugin>())
				.Where(x => x != null)
				.Distinct(PluginComparer.Filename)
				.ToList();

			if (plugins.Count == 0)
				return;

			Transactions.TransactionScope tsTransaction = null;

			try
			{
				tsTransaction = new Transactions.TransactionScope();

				// Registration lifecycle changes must not go through TryApplyPluginState().
				// That method preserves omitted managed plugins and validates the final state,
				// both of which are incorrect while physically adding or removing plugins.
				ActivePluginLog.DeactivatePlugins(plugins);
				PluginOrderLog.RemovePlugins(plugins);
				ManagedPluginRegistry.UnregisterPlugins(plugins);
				RefreshGameManagedActivation();

				tsTransaction.Complete();
			}
			finally
			{
				if (tsTransaction != null)
					tsTransaction.Dispose();
			}
		}

		/// <summary>
		/// Automatically sorts the managed plugins.
		/// </summary>
		/// <param name="p_camConfirm">The delegate to call to confirm an action.</param>
		/// <returns>The background task that will run the sorting.</returns>
		public IBackgroundTask AutoPluginSorting(ConfirmActionMethod p_camConfirm)
		{
			AutoPluginSortingTask pstPluginSortingTask = new AutoPluginSortingTask(GameMode, ManagedPlugins, p_camConfirm);
			pstPluginSortingTask.Update(p_camConfirm);
			return pstPluginSortingTask;
		}

		/// <summary>
		/// Determines if the specified plugin is registered.
		/// </summary>
		/// <param name="p_strPath">The path to the plugin whose registration status is to be determined.</param>
		/// <returns><c>true</c> if the specified plugin is registered;
		/// <c>false</c> otherwise.</returns>
		public bool IsPluginRegistered(string p_strPath)
		{
			return GetRegisteredPlugin(p_strPath) != null;
		}

		/// <summary>
		/// Gets the specified plugin.
		/// </summary>
		/// <param name="p_strPath">The path of the plugin to retrieve.</param>
		/// <returns>The specified plugin, or <c>null</c> if the plugin is not registered.</returns>
		public Plugin GetRegisteredPlugin(string p_strPath)
		{
			//TODO this check doesn't work for Gamebryo based games
			// GetFormatSpecificInstallPath() (or whatever it is called) should be
			// used instead of InstallationPath
			// but we can't use it because asking for the mod format here makes no
			// sense
			// as such, mods should pass in the full path, or at least a path relative to
			// InstallationPath
			// Really, I think GetFormatSpecificInstallPath() should be scrapped,
			// and mods should adjust for the current game mode, not the game mode for the
			// current mod format
			string strPath = p_strPath;
			if (!Path.IsPathRooted(p_strPath))
				strPath = Path.Combine(GameMode.PluginDirectory, GameMode.GetModFormatAdjustedPath(null, p_strPath, ModPathContext.VirtualStorage));
			return ManagedPluginRegistry.GetPlugin(strPath);
		}

		#endregion

		#region Plugin Activation/Deactivation

		/// <summary>
		/// Sets the activations status of the specified plugin.
		/// </summary>
		/// <param name="p_strPath">The path to the plugin whose status is to be set.</param>
		/// <param name="p_booActive">Whether to activate the plugin, or deactivate it.</param>
		public void SetPluginActivation(string p_strPath, bool p_booActive)
		{
			if (p_booActive)
				ActivatePlugin(p_strPath);
			else
				DeactivatePlugin(p_strPath);
		}

		/// <summary>
		/// Activates the given plugin.
		/// </summary>
		/// <param name="p_plgPlugin">The plugin to activate.</param>
		public void ActivatePlugin(Plugin p_plgPlugin)
		{
			SetPluginActivation(new List<Plugin> { p_plgPlugin }, true);
		}

		/// <summary>
		/// Activates the specified plugin.
		/// </summary>
		/// <param name="p_strPath">The path to the plugin to activate.</param>
		public void ActivatePlugin(string p_strPath)
		{
			ActivatePlugin(ResolvePluginPath(p_strPath));
		}

		/// <summary>
		/// Deactivates the given plugin.
		/// </summary>
		/// <param name="p_plgPlugin">The plugin to deactivate.</param>
		public void DeactivatePlugin(Plugin p_plgPlugin)
		{
			SetPluginActivation(new List<Plugin> { p_plgPlugin }, false);
		}

		/// <summary>
		/// Deactivates the specified plugin.
		/// </summary>
		/// <param name="p_strPath">The path to the plugin to deactivate.</param>
		public void DeactivatePlugin(string p_strPath)
		{
			DeactivatePlugin(ResolvePluginPath(p_strPath));
		}

		public void SetPluginActivation(IList<Plugin> p_lstPlugins, bool p_booActive)
		{
			IList<PluginValidationDiagnostic> lstBlockingDiagnostics;
			TrySetPluginActivation(p_lstPlugins, p_booActive, out lstBlockingDiagnostics);
		}

		/// <summary>
		/// Attempts to change multiple plugin activation states without allowing the operation to introduce new validation errors.
		/// </summary>
		/// <param name="p_lstPlugins">The plugins whose activation state should be changed.</param>
		/// <param name="p_booActive">Whether the plugins should be active.</param>
		/// <param name="p_lstBlockingDiagnostics">The newly introduced validation errors that blocked the operation.</param>
		/// <returns><c>true</c> if the requested activation state was applied; otherwise, <c>false</c>.</returns>
		public bool TrySetPluginActivation(IList<Plugin> p_lstPlugins, bool p_booActive, out IList<PluginValidationDiagnostic> p_lstBlockingDiagnostics)
		{
			HashSet<Plugin> activePlugins = new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename);

			foreach (Plugin plugin in p_lstPlugins ?? new List<Plugin>())
			{
				if (plugin == null || !CanChangeActiveState(plugin))
					continue;

				if (p_booActive)
					activePlugins.Add(plugin);
				else
					activePlugins.Remove(plugin);
			}

			return TryApplyPluginState(new List<Plugin>(PluginOrderLog.OrderedPlugins), activePlugins, out p_lstBlockingDiagnostics);
		}

		public void ApplyPluginState(IList<Plugin> p_lstOrderedPlugins, IList<Plugin> p_lstActivePlugins)
		{
			List<Plugin> correctedOrder = GetPolicyCorrectedOrder(p_lstOrderedPlugins);
			HashSet<Plugin> activePlugins = new HashSet<Plugin>(p_lstActivePlugins == null ? new List<Plugin>() : p_lstActivePlugins.Where(x => x != null), PluginComparer.Filename);

			IncludeRequiredActivePlugins(correctedOrder, activePlugins);

			PluginSnapshot requestedSnapshot = BuildPluginSnapshot(correctedOrder, activePlugins);

			if (requestedSnapshot.HasErrors || !TryApplyPluginState(correctedOrder, activePlugins))
			{
				if (requestedSnapshot.HasErrors)
					TracePluginDiagnostics(requestedSnapshot);

				throw new InvalidOperationException("The requested plugin state is invalid for the current game policy.");
			}
		}

		/// <summary>
		/// Determines if the specified plugin is active.
		/// </summary>
		/// <param name="p_strPath">The path to the plugin whose active status is to be determined.</param>
		/// <returns><c>true</c> if the specified plugin is active;
		/// <c>false</c> otherwise.</returns>
		public bool IsPluginActive(string p_strPath)
		{
			string strPath = p_strPath;
			if (!Path.IsPathRooted(p_strPath))
				strPath = Path.Combine(GameMode.PluginDirectory, GameMode.GetModFormatAdjustedPath(null, p_strPath, ModPathContext.VirtualStorage));
			return ActivePlugins.Contains(ManagedPluginRegistry.GetPlugin(strPath));
		}

		/// <summary>
		/// Determines if the active state of the given plugin can be changed.
		/// </summary>
		/// <param name="p_plgPlugin">The plugin for which it is to be determined if the active state can be changed.</param>
		/// <returns><c>true</c> if the given plugin's active state can be changed;
		/// <c>false</c> otherwise.</returns>
		public bool CanChangeActiveState(Plugin p_plgPlugin)
		{
			if (p_plgPlugin == null || IsProtectedPlugin(p_plgPlugin))
				return false;

			PluginManagementPolicy policy = Policy;
			return !policy.IsForcedActivePlugin(p_plgPlugin.Filename) && !policy.IsPluginActivationManagedByGame(p_plgPlugin.Filename);
		}

		public bool CanChangePluginOrder(Plugin p_plgPlugin)
		{
			return p_plgPlugin != null && !IsProtectedPlugin(p_plgPlugin);
		}

		#endregion

		#region Plugin Ordering

		/// <summary>
		/// Gets the load order of the specifid plugin.
		/// </summary>
		/// <param name="p_plgPlugin">The plugin whose load order is to be returned.</param>
		/// <returns>The index of the given plugin, or -1 if the plugin is not being managed.</returns>
		public Int32 GetPluginOrderIndex(Plugin p_plgPlugin)
		{
			return PluginOrderLog.OrderedPlugins.IndexOf(p_plgPlugin);
		}

		/// <summary>
		/// Sets the load order of the specifid plugin.
		/// </summary>
		/// <param name="p_plgPlugin">The plugin whose load order is to be set.</param>
		/// <param name="p_intNewIndex">The new load order index of the plugin.</param>
		public void SetPluginOrderIndex(Plugin p_plgPlugin, int p_intNewIndex)
		{
			if (!CanChangePluginOrder(p_plgPlugin))
				return;

			List<Plugin> plugins = new List<Plugin>(PluginOrderLog.OrderedPlugins);
			plugins.Remove(p_plgPlugin);
			p_intNewIndex = Math.Max(0, Math.Min(p_intNewIndex, plugins.Count));
			plugins.Insert(p_intNewIndex, p_plgPlugin);
			TryApplyPluginState(plugins, new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename));
		}

		/// <summary>
		/// Sets the order of the plugins to the given order.
		/// </summary>
		/// <remarks>
		/// If the given list does not include all registered plugins, then the plugins are ordered in a manner
		/// so as to not displace the positions of the plugins whose order was not specified.
		/// </remarks>
		/// <param name="p_lstOrderedPlugins">The list indicating the desired order of the plugins.</param>
		public void SetPluginOrder(IList<Plugin> p_lstOrderedPlugins)
		{
			IList<PluginValidationDiagnostic> lstBlockingDiagnostics;
			TrySetPluginOrder(p_lstOrderedPlugins, out lstBlockingDiagnostics);
		}

		/// <summary>
		/// Attempts to set the plugin order without allowing the operation to introduce new validation errors.
		/// </summary>
		/// <param name="p_lstOrderedPlugins">The requested plugin order.</param>
		/// <param name="p_lstBlockingDiagnostics">The newly introduced validation errors that blocked the operation.</param>
		/// <returns><c>true</c> if the requested order was applied; otherwise, <c>false</c>.</returns>
		public bool TrySetPluginOrder(IList<Plugin> p_lstOrderedPlugins, out IList<PluginValidationDiagnostic> p_lstBlockingDiagnostics)
		{
			return TryApplyPluginState(p_lstOrderedPlugins, new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename), out p_lstBlockingDiagnostics);
		}

		/// <summary>
		/// Applies relative plugin-order constraints while preserving the occupied slots of unrelated plugins.
		/// The final candidate is still corrected and validated by the authoritative game plugin policy.
		/// </summary>
		public bool TrySetRelativePluginOrder(IList<IList<string>> p_lstRelativeOrderConstraints, out IList<PluginValidationDiagnostic> p_lstBlockingDiagnostics)
		{
			return TrySetRelativePluginOrder(p_lstRelativeOrderConstraints, out p_lstBlockingDiagnostics, false);
		}

		/// <summary>Optionally includes native master, section and blueprint constraints in the Collection's final order graph.</summary>
		private bool TrySetRelativePluginOrder(IList<IList<string>> p_lstRelativeOrderConstraints,
			out IList<PluginValidationDiagnostic> p_lstBlockingDiagnostics, bool includeNativeDependencies)
		{
			p_lstBlockingDiagnostics = new List<PluginValidationDiagnostic>();
			if (p_lstRelativeOrderConstraints == null)
				throw new ArgumentNullException(nameof(p_lstRelativeOrderConstraints));

			List<Plugin> current = GetPolicyCorrectedOrder(new List<Plugin>(PluginOrderLog.OrderedPlugins.Where(x => x != null)),
				includeNativeDependencies ? false : PluginRestrictionsDisabled);
			var currentIndex = new Dictionary<Plugin, int>(PluginComparer.Filename);
			for (int index = 0; index < current.Count; index++)
				currentIndex[current[index]] = index;

			NativePluginOrderConstraints nativeConstraints = includeNativeDependencies
				? new NativePluginOrderConstraints(current.Where(plugin => !IsGameManagedPluginOrder(plugin)).Select(plugin => new NativePluginOrderNode(plugin.Filename, plugin.Masters,
					plugin.Metadata != null && plugin.Metadata.EffectiveMaster,
					plugin.Metadata != null && (plugin.Metadata.SpecialFlags & PluginSpecialFlags.Blueprint) != 0)), Policy.MasterPluginsMustLoadBeforeNonMasters)
				: null;
			var involved = new HashSet<Plugin>(PluginComparer.Filename);
			var edges = new Dictionary<Plugin, HashSet<Plugin>>(PluginComparer.Filename);
			var indegree = new Dictionary<Plugin, int>(PluginComparer.Filename);
			foreach (IList<string> constraint in p_lstRelativeOrderConstraints)
			{
				if (constraint == null || constraint.Count < 2)
					throw new ArgumentException("A relative plugin-order constraint must contain at least two plugin paths.", nameof(p_lstRelativeOrderConstraints));

				IList<string> managedConstraint = constraint.Where(path => !Policy.IsPluginOrderManagedByGame(path) &&
					!IsGameManagedPluginOrder(GetRegisteredPlugin(path))).ToList();
				for (int edgeIndex = 0; edgeIndex + 1 < managedConstraint.Count; edgeIndex++)
				{
					Plugin lower = GetRegisteredPlugin(managedConstraint[edgeIndex]);
					Plugin higher = GetRegisteredPlugin(managedConstraint[edgeIndex + 1]);
					if (lower == null || higher == null || !currentIndex.ContainsKey(lower) || !currentIndex.ContainsKey(higher) ||
						PluginComparer.Filename.Equals(lower, higher))
					{
						p_lstBlockingDiagnostics.Add(new PluginValidationDiagnostic(PluginValidationIssueKind.UnsupportedPluginClass,
							PluginValidationSeverity.Error, lower ?? higher, "Cannot resolve distinct registered plugins for relative order: '" +
							managedConstraint[edgeIndex] + "' before '" + managedConstraint[edgeIndex + 1] + "'."));
						return false;
					}

					if (nativeConstraints != null && nativeConstraints.RequiresBefore(higher.Filename, lower.Filename))
					{
						Trace.TraceWarning("Collection plugin preference '{0}' before '{1}' was corrected to preserve native master/section precedence.",
							lower.Filename, higher.Filename);
						continue;
					}
					involved.Add(lower);
					involved.Add(higher);
					HashSet<Plugin> outgoing;
					if (!edges.TryGetValue(lower, out outgoing))
					{
						outgoing = new HashSet<Plugin>(PluginComparer.Filename);
						edges.Add(lower, outgoing);
					}
					if (!indegree.ContainsKey(lower)) indegree.Add(lower, 0);
					if (!indegree.ContainsKey(higher)) indegree.Add(higher, 0);
					if (outgoing.Add(higher)) indegree[higher]++;
				}
			}

			if (includeNativeDependencies)
			{
				foreach (Plugin plugin in current.Where(plugin => !IsGameManagedPluginOrder(plugin)))
					foreach (string masterName in (IEnumerable<string>)plugin.Masters ?? Enumerable.Empty<string>())
					{
						Plugin master = GetRegisteredPlugin(masterName);
						if (master != null && !IsGameManagedPluginOrder(master) && currentIndex.ContainsKey(master) && PluginManagementPolicy.RequiresMasterBeforeDependent(
							master.Metadata != null && (master.Metadata.SpecialFlags & PluginSpecialFlags.Blueprint) != 0,
							plugin.Metadata != null && (plugin.Metadata.SpecialFlags & PluginSpecialFlags.Blueprint) != 0))
							AddPluginOrderEdge(master, plugin, involved, edges, indegree);
					}
				if (Policy.MasterPluginsMustLoadBeforeNonMasters)
				{
					List<Plugin> masters = current.Where(x => !IsGameManagedPluginOrder(x) && x.Metadata != null && x.Metadata.EffectiveMaster &&
						(x.Metadata.SpecialFlags & PluginSpecialFlags.Blueprint) == 0).ToList();
					List<Plugin> others = current.Where(x => !IsGameManagedPluginOrder(x) && (x.Metadata == null || !x.Metadata.EffectiveMaster)).ToList();
					foreach (Plugin master in masters)
						foreach (Plugin other in others) AddPluginOrderEdge(master, other, involved, edges, indegree);
				}
				List<Plugin> blueprints = current.Where(x => !IsGameManagedPluginOrder(x) && x.Metadata != null && (x.Metadata.SpecialFlags & PluginSpecialFlags.Blueprint) != 0).ToList();
				foreach (Plugin blueprint in blueprints)
					foreach (Plugin other in current.Where(x => !IsGameManagedPluginOrder(x) && !blueprints.Contains(x)))
						AddPluginOrderEdge(other, blueprint, involved, edges, indegree);
			}

			if (involved.Count == 0) return true;
			var remaining = new HashSet<Plugin>(involved, PluginComparer.Filename);
			// Preserve the earliest occupied slot among all eligible plugins without
			// rescanning and sorting every remaining plugin on each iteration.
			var ready = new SortedSet<int>(involved.Where(x => indegree[x] == 0).Select(x => currentIndex[x]));
			var sortedInvolved = new List<Plugin>(involved.Count);
			while (remaining.Count > 0)
			{
				if (ready.Count == 0)
				{
					p_lstBlockingDiagnostics.Add(new PluginValidationDiagnostic(PluginValidationIssueKind.DependencyCycle,
						PluginValidationSeverity.Error, null, "Plugin order constraints form a cycle involving: " +
						String.Join(", ", remaining.OrderBy(x => currentIndex[x]).Select(x => Path.GetFileName(x.Filename)))));
					return false;
				}
				int nextIndex = ready.Min;
				ready.Remove(nextIndex);
				Plugin next = current[nextIndex];
				remaining.Remove(next);
				sortedInvolved.Add(next);
				HashSet<Plugin> outgoing;
				if (edges.TryGetValue(next, out outgoing))
					foreach (Plugin target in outgoing)
						if (--indegree[target] == 0) ready.Add(currentIndex[target]);
			}

			List<int> occupiedSlots = current.Select((plugin, index) => new { plugin, index })
				.Where(x => involved.Contains(x.plugin)).Select(x => x.index).ToList();
			List<Plugin> requested = new List<Plugin>(current);
			for (int index = 0; index < occupiedSlots.Count; index++)
				requested[occupiedSlots[index]] = sortedInvolved[index];

			List<Plugin> corrected = includeNativeDependencies ? requested : GetPolicyCorrectedOrder(requested);
			var correctedIndex = new Dictionary<Plugin, int>(PluginComparer.Filename);
			for (int index = 0; index < corrected.Count; index++) correctedIndex[corrected[index]] = index;
			if (includeNativeDependencies)
				foreach (Plugin plugin in current.Where(IsProtectedPlugin))
				{
					// Official Blueprints follow their native final section. Other protected plugins
					// must retain their canonical native positions rather than follow curator preferences.
					if (plugin.Metadata != null && (plugin.Metadata.SpecialFlags & PluginSpecialFlags.Blueprint) != 0) continue;
					if (correctedIndex[plugin] != currentIndex[plugin])
					{
						p_lstBlockingDiagnostics.Add(new PluginValidationDiagnostic(PluginValidationIssueKind.InvalidFixedPluginPlacement,
							PluginValidationSeverity.Error, plugin, "Collection plugin order would move protected plugin '" + Path.GetFileName(plugin.Filename) + "' from its native position."));
						return false;
					}
				}
			foreach (KeyValuePair<Plugin, HashSet<Plugin>> edge in edges)
				foreach (Plugin target in edge.Value)
					if (correctedIndex[edge.Key] >= correctedIndex[target])
					{
						p_lstBlockingDiagnostics.Add(new PluginValidationDiagnostic(PluginValidationIssueKind.InvalidFixedPluginPlacement,
							PluginValidationSeverity.Error, target, "Native plugin policy could not preserve relative order: '" +
							Path.GetFileName(edge.Key.Filename) + "' before '" + Path.GetFileName(target.Filename) + "'."));
						return false;
					}

			return TryApplyPluginState(corrected, new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename), out p_lstBlockingDiagnostics, includeNativeDependencies);
		}

		/// <summary>Adds a native precedence once, sharing the same cycle detection as reviewed plugin rules.</summary>
		private static void AddPluginOrderEdge(Plugin lower, Plugin higher, ISet<Plugin> involved,
			IDictionary<Plugin, HashSet<Plugin>> edges, IDictionary<Plugin, int> indegree)
		{
			if (PluginComparer.Filename.Equals(lower, higher)) return;
			involved.Add(lower);
			involved.Add(higher);
			HashSet<Plugin> outgoing;
			if (!edges.TryGetValue(lower, out outgoing))
			{
				outgoing = new HashSet<Plugin>(PluginComparer.Filename);
				edges.Add(lower, outgoing);
			}
			if (!indegree.ContainsKey(lower)) indegree.Add(lower, 0);
			if (!indegree.ContainsKey(higher)) indegree.Add(higher, 0);
			if (outgoing.Add(higher)) indegree[higher]++;
		}

		/// <summary>
		/// Resolves a plugin order through the current game policy without modifying the plugin registry or load-order log.
		/// </summary>
		/// <param name="p_lstOrderedPlugins">The plugin order to policy-correct.</param>
		/// <returns>The policy-corrected plugin order.</returns>
		public IList<Plugin> ResolvePluginOrder(IList<Plugin> p_lstOrderedPlugins)
		{
			return GetPolicyCorrectedOrder(p_lstOrderedPlugins);
		}

		/// <summary>
		/// Resolves a requested plugin state through the current game policy without modifying plugin order or activation logs.
		/// </summary>
		/// <param name="p_lstCurrentOrderedPlugins">The effective plugin order before the requested change.</param>
		/// <param name="p_lstCurrentActivePlugins">The effective active plugin set before the requested change.</param>
		/// <param name="p_lstRequestedOrderedPlugins">The requested plugin order.</param>
		/// <param name="p_lstRequestedActivePlugins">The requested active plugin set.</param>
		/// <returns>The policy-corrected requested state and whether it introduces new blocking diagnostics relative to the supplied effective state.</returns>
		public PluginStateResolution ResolvePluginState(IList<Plugin> p_lstCurrentOrderedPlugins, IList<Plugin> p_lstCurrentActivePlugins, IList<Plugin> p_lstRequestedOrderedPlugins, IList<Plugin> p_lstRequestedActivePlugins)
		{
			List<Plugin> lstCurrentOrder = GetPolicyCorrectedOrder(p_lstCurrentOrderedPlugins);
			HashSet<Plugin> hstCurrentActivePlugins = new HashSet<Plugin>(p_lstCurrentActivePlugins == null ? new List<Plugin>() : p_lstCurrentActivePlugins.Where(x => x != null), PluginComparer.Filename);
			IncludeRequiredActivePlugins(lstCurrentOrder, hstCurrentActivePlugins);

			List<Plugin> lstRequestedOrder = GetPolicyCorrectedOrder(p_lstRequestedOrderedPlugins);
			HashSet<Plugin> hstRequestedActivePlugins = new HashSet<Plugin>(p_lstRequestedActivePlugins == null ? new List<Plugin>() : p_lstRequestedActivePlugins.Where(x => x != null), PluginComparer.Filename);
			IncludeRequiredActivePlugins(lstRequestedOrder, hstRequestedActivePlugins);

			PluginSnapshot psnCurrentSnapshot = BuildPluginSnapshot(lstCurrentOrder, hstCurrentActivePlugins);
			PluginSnapshot psnCandidateSnapshot = BuildPluginSnapshot(lstRequestedOrder, hstRequestedActivePlugins);
			List<PluginValidationDiagnostic> lstBlockingDiagnostics = GetNewBlockingDiagnostics(psnCurrentSnapshot, psnCandidateSnapshot);
			List<Plugin> lstResolvedActivePlugins = lstRequestedOrder.Where(hstRequestedActivePlugins.Contains).ToList();
			return new PluginStateResolution(lstBlockingDiagnostics.Count == 0, lstRequestedOrder, lstResolvedActivePlugins);
		}

		/// <summary>
		/// Determines if the specified plugin order is valid.
		/// </summary>
		/// <param name="p_lstPlugins">The plugins whose order is to be validated.</param>
		/// <returns><c>true</c> if the given plugins are in a valid order;
		/// <c>false</c> otherwise.</returns>
		public bool ValidateOrder(IList<Plugin> p_lstPlugins)
		{
			return !BuildPluginSnapshot(GetPolicyCorrectedOrder(p_lstPlugins), new HashSet<Plugin>(ActivePlugins.Where(x => x != null), PluginComparer.Filename)).HasErrors;
		}

		#endregion

		/// <summary>
		/// Runs the managed updaters.
		/// </summary>
		/// <param name="p_hashMods">The hash of mods.</param>
		/// <param name="p_booEnable">Enable/Disable/Toggle.</param>
		/// <param name="p_camConfirm">The delegate to call to confirm an action.</param>
		/// <returns>The background task that will run the updaters.</returns>
		public IBackgroundTask ManageMultiplePluginsTask(List<Plugin> p_lstPlugins, bool p_booEnable, ConfirmActionMethod p_camConfirm)
		{
			ManageMultiplePluginsTask mptManageMultiplePlugins = new ManageMultiplePluginsTask(p_lstPlugins, this, p_booEnable);
			mptManageMultiplePlugins.Update(p_camConfirm);
			return mptManageMultiplePlugins;
		}

		/// <summary>
		/// Determines if the specified file is a plugin that can be activated for the game mode.
		/// </summary>
		/// <param name="p_strPath">The path to the file for which it is to be determined if it is a plugin file.</param>
		/// <returns><c>true</c> if the specified file is a plugin file that can be activated in the game mode;
		/// <c>false</c> otherwise.</returns>
		public bool IsActivatiblePluginFile(string p_strPath)
		{
			string strPath = p_strPath;
			if (!Path.IsPathRooted(p_strPath))
				strPath = Path.Combine(GameMode.GameModeEnvironmentInfo.InstallationPath, p_strPath);

			return ManagedPluginRegistry.IsActivatiblePluginFile(strPath);
		}

		/// <summary>
		/// Determines if the game mode can handle more active plugins.
		/// </summary>
		/// <returns><c>true</c> if it can;
		/// <c>false</c> otherwise.</returns>
		public bool CanActivatePlugins()
		{
			foreach (PluginAddressSpacePolicy addressSpace in Policy.AddressSpaces)
			{
				if (addressSpace == null || addressSpace.MaxCount <= 0 || addressSpace.AddressClass == PluginAddressClass.None)
					continue;
				int activePlugins = ActivePlugins.Count(x => x != null && x.Metadata.AddressClass == addressSpace.AddressClass);
				if (activePlugins >= addressSpace.MaxCount)
					return false;
			}
			return true;
		}

		public List<Plugin> GetOrphanedPlugins(string p_strMasterName)
		{
			List<Plugin> lstPlugins = new List<Plugin>();
			string strMasterName = Path.GetFileName(p_strMasterName);

			foreach (Plugin plugin in ManagedPlugins)
			{
				if (plugin.Masters.Contains(strMasterName, StringComparer.OrdinalIgnoreCase))
				{
					lstPlugins.Add(plugin);
				}
			}

			return lstPlugins;
		}

		/// <summary>
		/// Gets the plugin description.
		/// </summary>
		public string GetPluginDescription(string p_strPlugin)
		{
			return ManagedPluginRegistry.PluginFactory.GetUpdatedPluginInfo(p_strPlugin);
		}

		/// <summary>
		/// Applies the load order specified by the given list of registered plugins
		/// </summary>
		/// <param name="p_kvpRegisteredPlugins">The list of registered plugins.</param>
		/// <param name="p_booSortingOnly">Whether we just want to apply the sorting.</param>
		public IBackgroundTask ApplyLoadOrder(Dictionary<Plugin, string> p_kvpRegisteredPlugins, bool p_booSortingOnly)
		{
			return ApplyLoadOrder(p_kvpRegisteredPlugins, p_booSortingOnly, false);
		}

		/// <summary>
		/// Applies an imported load order and optionally replaces the current active-plugin state.
		/// </summary>
		/// <param name="p_kvpRegisteredPlugins">The ordered plugins and their requested active states.</param>
		/// <param name="p_booSortingOnly">Whether only plugin ordering should be changed.</param>
		/// <param name="p_booReplaceActiveState">Whether unspecified non-protected plugins should be deactivated.</param>
		/// <returns>The background task applying the requested state.</returns>
		public IBackgroundTask ApplyLoadOrder(Dictionary<Plugin, string> p_kvpRegisteredPlugins, bool p_booSortingOnly, bool p_booReplaceActiveState)
		{
			ApplyLoadOrderTask altApplyLoadOrder = new ApplyLoadOrderTask(this, p_kvpRegisteredPlugins, p_booSortingOnly, p_booReplaceActiveState);
			if (GameMode.LoadOrderManager != null)
				GameMode.LoadOrderManager.MonitorExternalTask(altApplyLoadOrder);
			else
				altApplyLoadOrder.Update();

			return altApplyLoadOrder;
		}
	}
}
