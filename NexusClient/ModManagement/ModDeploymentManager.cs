namespace Nexus.Client.ModManagement
{
	using System;
	using System.Collections.Generic;
	using System.Diagnostics;
	using System.IO;
	using System.Linq;
	using System.Security.Cryptography;
	using System.Text;

	using ChinhDo.Transactions;
	using Nexus.Client.Games;
	using Nexus.Client.ModManagement.InstallationLog;
	using Nexus.Client.Mods;
	using Nexus.Transactions;

	/// <summary>
	/// Coordinates method-neutral deployment ownership queries while preserving VMA as the authority for pure Virtual targets.
	/// </summary>
	public sealed partial class ModDeploymentManager : IModDeploymentManager
	{
		private readonly IInstallLog m_ilgInstallLog;
		private readonly IVirtualModActivator m_vmaVirtualModActivator;
		private readonly IGameMode m_gmdGameMode;
		internal NativeDeploymentMutationSignal NativeOwnerMutations { get; } = new NativeDeploymentMutationSignal();

		/// <summary>
		/// Initializes the deployment coordinator.
		/// </summary>
		public ModDeploymentManager(IInstallLog p_ilgInstallLog, IVirtualModActivator p_vmaVirtualModActivator)
			: this(p_ilgInstallLog, p_vmaVirtualModActivator, null)
		{
		}

		/// <summary>
		/// Initializes the deployment coordinator with the game paths required for filesystem mutations.
		/// </summary>
		public ModDeploymentManager(IInstallLog p_ilgInstallLog, IVirtualModActivator p_vmaVirtualModActivator, IGameMode p_gmdGameMode)
		{
			if (p_ilgInstallLog == null)
				throw new ArgumentNullException(nameof(p_ilgInstallLog));
			if (p_vmaVirtualModActivator == null)
				throw new ArgumentNullException(nameof(p_vmaVirtualModActivator));

			m_ilgInstallLog = p_ilgInstallLog;
			m_vmaVirtualModActivator = p_vmaVirtualModActivator;
			m_gmdGameMode = p_gmdGameMode;
			if (m_gmdGameMode != null)
				RecoverPendingDeploymentTransactions();
		}

		/// <inheritdoc />
		public bool HasPromotedTargets => m_ilgInstallLog.HasDeploymentTargets;

		/// <inheritdoc />
		public bool IsPromoted(ModDeploymentTarget p_mdtTarget)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));

			return m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget);
		}

		/// <inheritdoc />
		public IReadOnlyList<string> GetOwnerKeys(ModDeploymentTarget p_mdtTarget)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));

			return m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget)
				? m_ilgInstallLog.GetDeploymentOwnerKeys(p_mdtTarget)
				: m_vmaVirtualModActivator.GetVirtualOwnerKeys(p_mdtTarget);
		}

		/// <inheritdoc />
		public string GetCurrentOwnerKey(ModDeploymentTarget p_mdtTarget)
		{
			IReadOnlyList<string> owners = GetOwnerKeys(p_mdtTarget);
			return owners.Count == 0 ? null : owners[owners.Count - 1];
		}

		/// <inheritdoc />
		public string GetDeploymentPath(ModDeploymentTarget p_mdtTarget)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));

			return ModDeploymentTargetResolver.GetPhysicalPath(m_gmdGameMode, p_mdtTarget);
		}

		/// <inheritdoc />
		public IReadOnlyCollection<ModDeploymentTarget> GetPromotedTargets()
		{
			if (!m_ilgInstallLog.HasDeploymentTargets)
				return new ModDeploymentTarget[0];

			var targets = new HashSet<ModDeploymentTarget>();
			foreach (IMod mod in m_ilgInstallLog.ActiveMods)
			{
				string modKey = m_ilgInstallLog.GetModKey(mod);
				if (string.IsNullOrWhiteSpace(modKey))
					continue;

				targets.UnionWith(m_ilgInstallLog.GetDeploymentTargetsForMod(modKey));
			}

			return targets.ToArray();
		}

		/// <inheritdoc />
		public IMod GetOwnerMod(string p_strOwnerKey)
		{
			if (string.IsNullOrWhiteSpace(p_strOwnerKey) ||
				p_strOwnerKey.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}

			return m_ilgInstallLog.ActiveMods.FirstOrDefault(mod =>
				p_strOwnerKey.Equals(m_ilgInstallLog.GetModKey(mod), StringComparison.OrdinalIgnoreCase));
		}

		/// <inheritdoc />
		public string GetOwnerSourcePath(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));
			if (string.IsNullOrWhiteSpace(p_strOwnerKey) ||
				p_strOwnerKey.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}

			if (GetOwnerMethod(p_strOwnerKey) == ModInstallMethod.Virtual)
				return m_vmaVirtualModActivator.GetVirtualSourceForOwner(p_mdtTarget, p_strOwnerKey);

			string currentOwnerKey = GetCurrentOwnerKey(p_mdtTarget);
			if (p_strOwnerKey.Equals(currentOwnerKey, StringComparison.OrdinalIgnoreCase))
			{
				string deploymentPath = GetDeploymentPath(p_mdtTarget);
				return File.Exists(deploymentPath) ? deploymentPath : null;
			}

			string backupPath = GetOwnerBackupPath(p_mdtTarget, p_strOwnerKey);
			return File.Exists(backupPath) ? backupPath : null;
		}

		/// <inheritdoc />
		public void SwitchPromotedOwner(ModDeploymentTarget p_mdtTarget, string p_strSelectedOwnerKey)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));
			if (string.IsNullOrWhiteSpace(p_strSelectedOwnerKey))
				throw new ArgumentException("A deployment owner key is required.", nameof(p_strSelectedOwnerKey));
			if (!m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget))
				throw new InvalidOperationException("Only promoted deployment targets may use method-neutral owner switching.");
			if (p_strSelectedOwnerKey.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase))
				throw new InvalidOperationException("The original loose file is a restoration fallback and cannot be selected as a mod owner.");

			var owners = new List<string>(m_ilgInstallLog.GetDeploymentOwnerKeys(p_mdtTarget));
			int selectedIndex = owners.FindIndex(x => x.Equals(p_strSelectedOwnerKey, StringComparison.OrdinalIgnoreCase));
			if (selectedIndex < 0)
				throw new InvalidOperationException("The selected mod is not an owner of this deployment target.");
			if (selectedIndex == owners.Count - 1)
				return;

			string currentOwnerKey = owners[owners.Count - 1];
			string deploymentPath = GetDeploymentPath(p_mdtTarget);
			// Collections and profile operations can switch promoted winners without
			// a ModActivationMonitor task. Block an in-flight Witcher index read.
			using (NativeOwnerMutations.Begin())
			{
				using (var transaction = new TransactionScope())
				{
					var fileManager = new TxFileManager();
					TouchDeploymentRecoveryTarget(p_mdtTarget);
					DisplaceCurrentOwner(p_mdtTarget, currentOwnerKey, deploymentPath, fileManager);

					if (GetOwnerMethod(p_strSelectedOwnerKey) == ModInstallMethod.Virtual)
						m_vmaVirtualModActivator.DeploySpecificVirtualLink(p_mdtTarget, p_strSelectedOwnerKey, fileManager);
					else
						RestoreBackup(p_mdtTarget, p_strSelectedOwnerKey, deploymentPath, fileManager);

					owners.RemoveAt(selectedIndex);
					owners.Add(p_strSelectedOwnerKey);
					m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, owners);
					transaction.Complete();
				}

				m_vmaVirtualModActivator.PublishPendingDeploymentChanges();
			}
		}

		/// <inheritdoc />
		public void RestorePromotedOwnerStack(ModDeploymentTarget p_mdtTarget, IReadOnlyList<string> p_lstOwnerKeys)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));
			if (p_lstOwnerKeys == null || p_lstOwnerKeys.Count == 0)
				throw new ArgumentException("A persisted promoted owner stack is required.", nameof(p_lstOwnerKeys));
			if (!m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget))
				throw new InvalidOperationException("The profile requires a promoted target that is not present in the current deployment registry.");

			var desiredOwners = new List<string>(p_lstOwnerKeys);
			if (desiredOwners.Any(String.IsNullOrWhiteSpace) || desiredOwners.Count != desiredOwners.Distinct(StringComparer.OrdinalIgnoreCase).Count())
				throw new InvalidDataException("The profile contains an invalid promoted owner stack.");

			int originalIndex = desiredOwners.FindIndex(x => x.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase));
			if (originalIndex > 0)
				throw new InvalidDataException("The unmanaged original owner must be the bottom fallback in a promoted stack.");

			var currentOwners = new List<string>(m_ilgInstallLog.GetDeploymentOwnerKeys(p_mdtTarget));
			if (currentOwners.Count != desiredOwners.Count ||
				currentOwners.Except(desiredOwners, StringComparer.OrdinalIgnoreCase).Any() ||
				desiredOwners.Except(currentOwners, StringComparer.OrdinalIgnoreCase).Any())
			{
				throw new InvalidOperationException(String.Format("The installed owners for promoted target '{0}' do not match the selected profile.", p_mdtTarget));
			}

			string desiredWinner = desiredOwners[desiredOwners.Count - 1];
			if (desiredWinner.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase))
				throw new InvalidDataException("A profile cannot select the unmanaged original file as the winner while managed owners remain.");

			string currentWinner = currentOwners[currentOwners.Count - 1];
			using (NativeOwnerMutations.Begin())
			{
				if (!desiredWinner.Equals(currentWinner, StringComparison.OrdinalIgnoreCase))
					SwitchPromotedOwner(p_mdtTarget, desiredWinner);

				m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, desiredOwners);
			}
		}

		/// <inheritdoc />
		public string InstallDirectFile(IMod p_modMod, ModDeploymentTarget p_mdtTarget, FileStream p_fstPayload, TxFileManager p_tfmFileManager)
		{
			if (p_fstPayload == null)
				throw new ArgumentNullException(nameof(p_fstPayload));

			return InstallDirectFileCore(p_modMod, p_mdtTarget, p_tfmFileManager,
				p_strDeploymentPath => p_tfmFileManager.WriteFileStream(p_strDeploymentPath, p_fstPayload));
		}

		/// <summary>
		/// Writes generated Direct payload bytes transactionally to the final deployment target.
		/// </summary>
		public string InstallDirectFile(IMod p_modMod, ModDeploymentTarget p_mdtTarget, byte[] p_btePayload, TxFileManager p_tfmFileManager)
		{
			if (p_btePayload == null)
				throw new ArgumentNullException(nameof(p_btePayload));

			return InstallDirectFileCore(p_modMod, p_mdtTarget, p_tfmFileManager,
				p_strDeploymentPath => p_tfmFileManager.WriteAllBytes(p_strDeploymentPath, p_btePayload));
		}

		/// <inheritdoc />
		public string UpgradeDirectFile(IMod p_modMod, ModDeploymentTarget p_mdtTarget, FileStream p_fstPayload, TxFileManager p_tfmFileManager)
		{
			if (p_fstPayload == null)
				throw new ArgumentNullException(nameof(p_fstPayload));

			return UpgradeDirectFileCore(p_modMod, p_mdtTarget, p_tfmFileManager,
				p_strPath => p_tfmFileManager.WriteFileStream(p_strPath, p_fstPayload));
		}

		/// <inheritdoc />
		public string UpgradeDirectFile(IMod p_modMod, ModDeploymentTarget p_mdtTarget, byte[] p_btePayload, TxFileManager p_tfmFileManager)
		{
			if (p_btePayload == null)
				throw new ArgumentNullException(nameof(p_btePayload));

			return UpgradeDirectFileCore(p_modMod, p_mdtTarget, p_tfmFileManager,
				p_strPath => p_tfmFileManager.WriteAllBytes(p_strPath, p_btePayload));
		}

		/// <inheritdoc />
		public string RemoveOwnedTarget(IMod p_modMod, ModDeploymentTarget p_mdtTarget, TxFileManager p_tfmFileManager)
		{
			RequireMutationArguments(p_modMod, p_mdtTarget, p_tfmFileManager);
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));

			string modKey = RequireModKey(p_modMod);
			var absentPaths = new List<string>(1);
			if (m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget))
				RemovePromotedOwner(p_mdtTarget, modKey, p_tfmFileManager, absentPaths);
			else if (m_ilgInstallLog.GetModInstallMethod(p_modMod) == ModInstallMethod.Virtual)
				RemovePureVirtualOwner(p_mdtTarget, modKey, p_tfmFileManager, absentPaths);

			return absentPaths.Count == 0 ? null : absentPaths[0];
		}

		/// <summary>
		/// Replaces an existing Direct owner's bytes without changing overwrite precedence.
		/// </summary>
		private string UpgradeDirectFileCore(IMod p_modMod, ModDeploymentTarget p_mdtTarget,
			TxFileManager p_tfmFileManager, Action<string> p_actWritePayload)
		{
			RequireDirectMutationArguments(p_modMod, p_mdtTarget, p_tfmFileManager);
			if (p_actWritePayload == null)
				throw new ArgumentNullException(nameof(p_actWritePayload));

			string modKey = RequireDirectModKey(p_modMod);
			if (!m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget))
				return InstallDirectFileCore(p_modMod, p_mdtTarget, p_tfmFileManager, p_actWritePayload);

			var owners = new List<string>(m_ilgInstallLog.GetDeploymentOwnerKeys(p_mdtTarget));
			int ownerIndex = owners.FindIndex(x => x.Equals(modKey, StringComparison.OrdinalIgnoreCase));
			if (ownerIndex < 0)
				return InstallDirectFileCore(p_modMod, p_mdtTarget, p_tfmFileManager, p_actWritePayload);

			TouchDeploymentRecoveryTarget(p_mdtTarget);
			if (ownerIndex == owners.Count - 1)
			{
				string deploymentPath = GetDeploymentPath(p_mdtTarget);
				string deploymentDirectory = Path.GetDirectoryName(deploymentPath);
				if (!Directory.Exists(deploymentDirectory))
					p_tfmFileManager.CreateDirectory(deploymentDirectory);

				p_actWritePayload(deploymentPath);
				return deploymentPath;
			}

			string backupPath = GetOwnerBackupPath(p_mdtTarget, modKey);
			if (!File.Exists(backupPath))
				throw new FileNotFoundException("The inactive Direct owner backup required for upgrade is missing.", backupPath);

			p_actWritePayload(backupPath);
			return string.Empty;
		}

		/// <summary>
		/// Applies Direct ownership transitions and invokes the supplied transactional payload writer.
		/// </summary>
		private string InstallDirectFileCore(IMod p_modMod, ModDeploymentTarget p_mdtTarget,
			TxFileManager p_tfmFileManager, Action<string> p_actWritePayload)
		{
			RequireDirectMutationArguments(p_modMod, p_mdtTarget, p_tfmFileManager);
			if (p_actWritePayload == null)
				throw new ArgumentNullException(nameof(p_actWritePayload));

			string modKey = RequireDirectModKey(p_modMod);
			TouchDeploymentRecoveryTarget(p_mdtTarget);
			List<string> owners = GetOrPromoteOwnerStack(p_mdtTarget, p_tfmFileManager);
			string deploymentPath = GetDeploymentPath(p_mdtTarget);
			int existingOwnerIndex = owners.FindIndex(x => x.Equals(modKey, StringComparison.OrdinalIgnoreCase));

			if (existingOwnerIndex >= 0 && existingOwnerIndex != owners.Count - 1)
			{
				DeleteBackupIfPresent(p_mdtTarget, modKey, p_tfmFileManager);
				owners.RemoveAt(existingOwnerIndex);
			}

			string currentOwnerKey = owners.Count == 0 ? null : owners[owners.Count - 1];
			bool replacingCurrentOwner = modKey.Equals(currentOwnerKey, StringComparison.OrdinalIgnoreCase);
			if (!replacingCurrentOwner)
			{
				if (currentOwnerKey == null && File.Exists(deploymentPath))
				{
					currentOwnerKey = m_ilgInstallLog.OriginalValuesKey;
					owners.Add(currentOwnerKey);
				}

				if (currentOwnerKey != null)
					DisplaceCurrentOwner(p_mdtTarget, currentOwnerKey, deploymentPath, p_tfmFileManager);

				owners.Add(modKey);
			}

			string deploymentDirectory = Path.GetDirectoryName(deploymentPath);
			if (!Directory.Exists(deploymentDirectory))
				p_tfmFileManager.CreateDirectory(deploymentDirectory);

			p_actWritePayload(deploymentPath);
			m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, owners);
			return deploymentPath;
		}

		/// <inheritdoc />
		public string InstallVirtualFile(IMod p_modMod, ModDeploymentTarget p_mdtTarget, string p_strLogicalPath,
			string p_strStagedSource, ModInstallRoot p_mirInstallRoot, bool p_booActivate, TxFileManager p_tfmFileManager)
		{
			RequireMutationArguments(p_modMod, p_mdtTarget, p_tfmFileManager);
			string modKey = RequireVirtualModKey(p_modMod);
			if (!m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget))
				throw new InvalidOperationException("Only promoted Virtual targets may use the method-neutral deployment path.");

			TouchDeploymentRecoveryTarget(p_mdtTarget);
			var owners = new List<string>(m_ilgInstallLog.GetDeploymentOwnerKeys(p_mdtTarget));
			int existingOwnerIndex = owners.FindIndex(x => x.Equals(modKey, StringComparison.OrdinalIgnoreCase));
			if (existingOwnerIndex >= 0)
			{
				bool isCurrentWinner = existingOwnerIndex == owners.Count - 1;
				int preservedPriority = CountVirtualOwnersAbove(owners, existingOwnerIndex);

				if (isCurrentWinner)
					m_vmaVirtualModActivator.DetachVirtualLinkWithoutFallback(p_mdtTarget, modKey, p_tfmFileManager);
				m_vmaVirtualModActivator.RemoveVirtualLinkRecord(p_mdtTarget, modKey);
				m_vmaVirtualModActivator.RegisterVirtualLink(
					p_mdtTarget,
					p_modMod,
					p_strLogicalPath,
					p_strStagedSource,
					p_mirInstallRoot,
					preservedPriority);

				if (!isCurrentWinner)
					return string.Empty;

				m_vmaVirtualModActivator.DeploySpecificVirtualLink(p_mdtTarget, modKey, p_tfmFileManager);
				return GetDeploymentPath(p_mdtTarget);
			}

			int priority = p_booActivate ? 0 : CountVirtualOwners(owners);
			m_vmaVirtualModActivator.RegisterVirtualLink(
				p_mdtTarget,
				p_modMod,
				p_strLogicalPath,
				p_strStagedSource,
				p_mirInstallRoot,
				priority);

			if (!p_booActivate)
			{
				int insertionIndex = owners.Count > 0 &&
					owners[0].Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
				owners.Insert(insertionIndex, modKey);
				m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, owners);
				return string.Empty;
			}

			string deploymentPath = GetDeploymentPath(p_mdtTarget);
			string currentOwnerKey = owners.Count == 0 ? null : owners[owners.Count - 1];
			if (currentOwnerKey != null)
				DisplaceCurrentOwner(p_mdtTarget, currentOwnerKey, deploymentPath, p_tfmFileManager);

			owners.Add(modKey);
			m_vmaVirtualModActivator.DeploySpecificVirtualLink(p_mdtTarget, modKey, p_tfmFileManager);
			m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, owners);
			return deploymentPath;
		}

		/// <inheritdoc />
		public IReadOnlyCollection<string> UninstallDirectMod(IMod p_modMod, TxFileManager p_tfmFileManager)
		{
			RequireDirectModKey(p_modMod);
			return UninstallMixedMod(p_modMod, p_tfmFileManager);
		}

		/// <inheritdoc />
		public IReadOnlyCollection<string> UninstallMixedMod(IMod p_modMod, TxFileManager p_tfmFileManager)
		{
			return UninstallMixedMod(p_modMod, p_tfmFileManager, null, null);
		}

		/// <summary>
		/// Removes the mod from method-neutral ownership stacks while reporting target-level progress and honoring cooperative cancellation.
		/// </summary>
		public IReadOnlyCollection<string> UninstallMixedMod(IMod p_modMod, TxFileManager p_tfmFileManager,
			Action<ModDeploymentTarget, int, int> p_actProgress, Func<bool> p_fncCancellationRequested)
		{
			return UninstallMixedMod(p_modMod, p_tfmFileManager, p_actProgress, p_fncCancellationRequested, false);
		}

		/// <summary>Removes deployment targets and optionally recovers missing links during a full manual uninstall.</summary>
		internal IReadOnlyCollection<string> UninstallMixedMod(IMod p_modMod, TxFileManager p_tfmFileManager,
			Action<ModDeploymentTarget, int, int> p_actProgress, Func<bool> p_fncCancellationRequested, bool recoverMissingVirtualLinks)
		{
			RequireMutationArguments(p_modMod, null, p_tfmFileManager);
			string modKey = RequireModKey(p_modMod);
			ModInstallMethod installMethod = m_ilgInstallLog.GetModInstallMethod(p_modMod);
			VirtualModActivator virtualActivator = m_vmaVirtualModActivator as VirtualModActivator;
			bool allowUninstallRecovery = !Nexus.Client.Games.GameModeRuntimePolicies.For(m_gmdGameMode.ModeId).RequiresReviewedNativeInstall;
			using (virtualActivator == null ? null : virtualActivator.BeginVirtualRemovalOwnerLookup())
			{
				Stopwatch stopwatch = Stopwatch.StartNew();
				Trace.TraceInformation("Deployment removal '{0}': enumerating owned targets.", p_modMod.Filename);
				var targets = new HashSet<ModDeploymentTarget>(m_ilgInstallLog.GetDeploymentTargetsForMod(modKey));
				var virtualTargets = new HashSet<ModDeploymentTarget>();
				if (installMethod == ModInstallMethod.Virtual)
					virtualTargets.UnionWith(m_vmaVirtualModActivator.GetVirtualTargetsForMod(p_modMod));

				var absentPaths = new List<string>();
				int processedTargetCount = 0;
				Stopwatch targetStopwatch = new Stopwatch();
				using (installMethod == ModInstallMethod.Virtual ? new VirtualModDeploymentBatch(m_vmaVirtualModActivator, 0) : null)
				{
					if (recoverMissingVirtualLinks && allowUninstallRecovery && installMethod == ModInstallMethod.Virtual && virtualActivator != null)
						RecoverMissingVirtualLinks(p_modMod, modKey, virtualActivator, virtualTargets, p_tfmFileManager, p_fncCancellationRequested);
					targets.UnionWith(virtualTargets);
					Trace.TraceInformation("Deployment removal '{0}': found {1} targets at {2} ms.",
						p_modMod.Filename, targets.Count, stopwatch.ElapsedMilliseconds);
					foreach (ModDeploymentTarget target in targets)
					{
						ThrowIfUninstallCancelled(p_fncCancellationRequested);
						if (processedTargetCount == 0)
							Trace.TraceInformation("Deployment removal '{0}': starting target '{1}'.", p_modMod.Filename, target);
						p_actProgress?.Invoke(target, processedTargetCount, targets.Count);
						targetStopwatch.Restart();
						if (m_ilgInstallLog.IsDeploymentTargetPromoted(target))
							RemovePromotedOwner(target, modKey, p_tfmFileManager, absentPaths, allowUninstallRecovery);
						else if (installMethod == ModInstallMethod.Virtual)
							RemovePureVirtualOwner(target, modKey, p_tfmFileManager, absentPaths, allowUninstallRecovery);
						if (targetStopwatch.ElapsedMilliseconds >= 1000)
							Trace.TraceWarning("Deployment removal '{0}': target '{1}' took {2} ms.",
								p_modMod.Filename, target, targetStopwatch.ElapsedMilliseconds);

						processedTargetCount++;
						p_actProgress?.Invoke(target, processedTargetCount, targets.Count);
					}

					ThrowIfUninstallCancelled(p_fncCancellationRequested);
					Trace.TraceInformation("Deployment removal '{0}': target loop finished at {1} ms; removing unused Virtual metadata.",
						p_modMod.Filename, stopwatch.ElapsedMilliseconds);
					if (installMethod == ModInstallMethod.Virtual)
						m_vmaVirtualModActivator.RemoveVirtualModInfoIfUnused(p_modMod);
					Trace.TraceInformation("Deployment removal '{0}': metadata cleanup finished at {1} ms; closing update batch.",
						p_modMod.Filename, stopwatch.ElapsedMilliseconds);
				}
				Trace.TraceInformation("Deployment removal '{0}': finished in {1} ms.", p_modMod.Filename, stopwatch.ElapsedMilliseconds);
				return absentPaths;
			}
		}

		/// <summary>Recovers missing Virtual records only when a game file links to staging owned by this mod.</summary>
		private void RecoverMissingVirtualLinks(IMod mod, string modKey, VirtualModActivator activator,
			HashSet<ModDeploymentTarget> virtualTargets, TxFileManager fileManager, Func<bool> cancellationRequested)
		{
			if (!activator.CanResolveRecoveryOwner(mod, modKey))
				return;

			ModInstallRoot installRoot = m_ilgInstallLog.GetModInstallRoot(mod);
			ILookup<string, ModDeploymentTarget> promotedByPath = null;
			foreach (string source in m_ilgInstallLog.GetInstalledModFiles(mod))
			{
				ThrowIfUninstallCancelled(cancellationRequested);
				if (!Path.IsPathRooted(source) || !activator.TryGetLogicalVirtualPathFromInstalledFile(source, out string logicalPath))
					continue;

				ModDeploymentTarget target;
				try
				{
					target = ModDeploymentTargetResolver.Resolve(m_gmdGameMode, mod, logicalPath, installRoot);
				}
				catch (Exception error) when (error is ArgumentException || error is InvalidDataException)
				{
					// An older staging entry may no longer map to a valid game destination.
					continue;
				}
				if (virtualTargets.Contains(target))
					continue;

				string deploymentPath = GetDeploymentPath(target);
				if (String.Equals(Path.GetFullPath(source), deploymentPath, StringComparison.OrdinalIgnoreCase) ||
					!fileManager.IsSameFile(deploymentPath, source))
					continue;

				if (!StringComparer.OrdinalIgnoreCase.Equals(m_ilgInstallLog.GetCurrentFileOwnerKey(source), modKey) ||
					m_ilgInstallLog.GetCurrentFileOwnerKey(deploymentPath) != null ||
					m_ilgInstallLog.GetCurrentFileOwnerKey(target.RelativePath) != null ||
					activator.GetVirtualOwnerLinksForTarget(target).Length != 0 ||
					fileManager.GetFileEntryKind(source, null) != FileEntryKind.RegularFile ||
					!UninstalledModDirectoryCleanup.IsUnlinkedDirectory(Path.GetDirectoryName(source)) ||
					!UninstalledModDirectoryCleanup.IsUnlinkedDirectory(Path.GetDirectoryName(deploymentPath)))
					continue;

				if (m_ilgInstallLog.IsDeploymentTargetPromoted(target) &&
					!StringComparer.OrdinalIgnoreCase.Equals(GetCurrentOwnerKey(target), modKey))
					continue;

				if (promotedByPath == null)
					promotedByPath = GetPromotedTargets().ToLookup(GetDeploymentPath, StringComparer.OrdinalIgnoreCase);
				if (promotedByPath[deploymentPath].Any(promoted => !promoted.Equals(target)))
					continue;

				activator.RegisterVirtualLink(target, mod, logicalPath, source, installRoot, 0);
				virtualTargets.Add(target);
				Trace.TraceInformation("Recovered missing Virtual link for '{0}' at '{1}' during uninstall.", mod.Filename, deploymentPath);
			}
		}

		/// <summary>
		/// Throws when the caller requested cancellation of a mixed deployment uninstall.
		/// </summary>
		private static void ThrowIfUninstallCancelled(Func<bool> p_fncCancellationRequested)
		{
			if (p_fncCancellationRequested != null && p_fncCancellationRequested())
				throw new OperationCanceledException();
		}

		/// <inheritdoc />
		public bool HasPromotedFiles(IMod p_modMod)
		{
			if (p_modMod == null)
				return false;

			string modKey = m_ilgInstallLog.GetModKey(p_modMod);
			return !string.IsNullOrWhiteSpace(modKey) &&
				m_ilgInstallLog.GetDeploymentTargetsForMod(modKey).Count > 0;
		}

		/// <inheritdoc />
		public bool HasManagedFiles(IMod p_modMod)
		{
			if (p_modMod == null)
				return false;

			string modKey = m_ilgInstallLog.GetModKey(p_modMod);
			if (!string.IsNullOrWhiteSpace(modKey) && m_ilgInstallLog.GetDeploymentTargetsForMod(modKey).Count > 0)
				return true;

			return m_vmaVirtualModActivator.CheckHasActiveLinks(p_modMod);
		}

		private void RequireDirectMutationArguments(IMod p_modMod, ModDeploymentTarget p_mdtTarget, TxFileManager p_tfmFileManager)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));
			RequireMutationArguments(p_modMod, p_mdtTarget, p_tfmFileManager);
		}

		private static void RequireMutationArguments(IMod p_modMod, ModDeploymentTarget p_mdtTarget, TxFileManager p_tfmFileManager)
		{
			if (p_modMod == null)
				throw new ArgumentNullException(nameof(p_modMod));
			if (p_tfmFileManager == null)
				throw new ArgumentNullException(nameof(p_tfmFileManager));

			RequireAmbientTransaction();
		}

		private static void RequireAmbientTransaction()
		{
			if (Transaction.Current == null)
				throw new InvalidOperationException("Direct deployment mutations require an ambient transaction.");
		}

		private string RequireDirectModKey(IMod p_modMod)
		{
			string modKey = m_ilgInstallLog.GetModKey(p_modMod);
			if (string.IsNullOrWhiteSpace(modKey))
				throw new InvalidOperationException("The Direct mod must be registered with InstallLog before deploying files.");
			if (m_ilgInstallLog.GetModInstallMethod(p_modMod) != ModInstallMethod.Direct)
				throw new InvalidOperationException("Standalone Direct deployment requires a mod recorded with the Direct install method.");

			return modKey;
		}

		private string RequireVirtualModKey(IMod p_modMod)
		{
			string modKey = RequireModKey(p_modMod);
			if (m_ilgInstallLog.GetModInstallMethod(p_modMod) != ModInstallMethod.Virtual)
				throw new InvalidOperationException("Promoted Virtual deployment requires a mod recorded with the Virtual install method.");
			return modKey;
		}

		private string RequireModKey(IMod p_modMod)
		{
			string modKey = m_ilgInstallLog.GetModKey(p_modMod);
			if (string.IsNullOrWhiteSpace(modKey))
				throw new InvalidOperationException("The mod must be registered with InstallLog before changing deployment ownership.");
			return modKey;
		}

		private List<string> GetOrPromoteOwnerStack(ModDeploymentTarget p_mdtTarget, TxFileManager p_tfmFileManager)
		{
			if (m_ilgInstallLog.IsDeploymentTargetPromoted(p_mdtTarget))
				return new List<string>(m_ilgInstallLog.GetDeploymentOwnerKeys(p_mdtTarget));

			IReadOnlyList<string> virtualOwners = m_vmaVirtualModActivator.GetVirtualOwnerKeys(p_mdtTarget);
			var owners = new List<string>(virtualOwners.Count + 1);
			string legacyOverwritePath = FindExistingVirtualOverwritePath(p_mdtTarget, virtualOwners);
			if (!string.IsNullOrEmpty(legacyOverwritePath))
			{
				ClaimLegacyOriginalBackup(p_mdtTarget, legacyOverwritePath, p_tfmFileManager);
				owners.Add(m_ilgInstallLog.OriginalValuesKey);
			}
			owners.AddRange(virtualOwners);
			return owners;
		}

		private void DisplaceCurrentOwner(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey,
			string p_strDeploymentPath, TxFileManager p_tfmFileManager)
		{
			if (GetOwnerMethod(p_strOwnerKey) == ModInstallMethod.Virtual)
			{
				m_vmaVirtualModActivator.DetachVirtualLinkWithoutFallback(p_mdtTarget, p_strOwnerKey, p_tfmFileManager);
				if (File.Exists(p_strDeploymentPath))
					throw new IOException(string.Format("Virtual deployment target '{0}' remained attached after detachment.", p_mdtTarget));
				return;
			}

			if (!File.Exists(p_strDeploymentPath))
				throw new FileNotFoundException("The current deployment winner is missing and cannot be backed up.", p_strDeploymentPath);
			MoveToBackup(p_mdtTarget, p_strOwnerKey, p_strDeploymentPath, p_tfmFileManager);
		}

		/// <summary>Removes a promoted owner and restores the highest available replacement when needed.</summary>
		private void RemovePromotedOwner(ModDeploymentTarget p_mdtTarget, string p_strModKey,
			TxFileManager p_tfmFileManager, ICollection<string> p_colAbsentPaths, bool p_booAllowMissingVirtualLinks = false)
		{
			var owners = new List<string>(m_ilgInstallLog.GetDeploymentOwnerKeys(p_mdtTarget));
			int ownerIndex = owners.FindIndex(x => x.Equals(p_strModKey, StringComparison.OrdinalIgnoreCase));
			if (ownerIndex < 0)
				return;

			bool virtualOwner = GetOwnerMethod(p_strModKey) == ModInstallMethod.Virtual;
			bool currentWinner = ownerIndex == owners.Count - 1;
			string deploymentPath = GetDeploymentPath(p_mdtTarget);
			IReadOnlyList<string> virtualOwners = p_booAllowMissingVirtualLinks ? m_vmaVirtualModActivator.GetVirtualOwnerKeys(p_mdtTarget) : null;
			bool missingVirtualLink = virtualOwner && virtualOwners != null && !virtualOwners.Contains(p_strModKey, StringComparer.OrdinalIgnoreCase);
			if (missingVirtualLink)
			{
				Trace.TraceWarning("Promoted deployment target '{1}' refers to Virtual owner '{0}', whose link is missing.", p_strModKey, p_mdtTarget);
				if (currentWinner && p_tfmFileManager.GetFileEntryKind(deploymentPath, null) != FileEntryKind.Absent)
				{
					// With competing owners, clearing the stack or restoring a backup would misattribute or replace this file.
					if (virtualOwners.Count > 0 || owners.Any(key => GetOwnerMethod(key) != ModInstallMethod.Virtual))
						throw new IOException(String.Format("Cannot safely remove Virtual owner '{1}' from '{0}': the deployed file is still present and the target has other owners.", p_mdtTarget, p_strModKey));

					m_ilgInstallLog.RemoveDeploymentTarget(p_mdtTarget);
					Trace.TraceWarning("Leaving '{0}' in place during uninstall because its Virtual link is missing.", deploymentPath);
					return;
				}
			}

			if (!missingVirtualLink || currentWinner)
				TouchDeploymentRecoveryTarget(p_mdtTarget);
			if (currentWinner && !missingVirtualLink)
			{
				if (virtualOwner)
					m_vmaVirtualModActivator.DetachVirtualLinkWithoutFallback(p_mdtTarget, p_strModKey, p_tfmFileManager);
				else if (p_tfmFileManager.GetFileEntryKind(deploymentPath, null) != FileEntryKind.Absent)
					p_tfmFileManager.Delete(deploymentPath);
			}

			if (virtualOwner && !missingVirtualLink)
				m_vmaVirtualModActivator.RemoveVirtualLinkRecord(p_mdtTarget, p_strModKey);
			else if (!virtualOwner && !currentWinner)
				DeleteBackupIfPresent(p_mdtTarget, p_strModKey, p_tfmFileManager);

			owners.RemoveAt(ownerIndex);
			if (!currentWinner)
			{
				m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, owners);
				return;
			}

			RestorePromotedWinner(p_mdtTarget, deploymentPath, owners, p_tfmFileManager, p_colAbsentPaths, virtualOwners);
		}

		/// <summary>Restores a promoted winner, dropping stale Virtual references during ordinary uninstall.</summary>
		private void RestorePromotedWinner(ModDeploymentTarget p_mdtTarget, string p_strDeploymentPath,
			List<string> p_lstOwners, TxFileManager p_tfmFileManager, ICollection<string> p_colAbsentPaths, IReadOnlyList<string> p_lstVirtualOwners)
		{
			for (int index = p_lstOwners.Count - 1; index >= 0; index--)
			{
				string restoreOwnerKey = p_lstOwners[index];
				if (GetOwnerMethod(restoreOwnerKey) == ModInstallMethod.Virtual)
				{
					if (p_lstVirtualOwners != null && !p_lstVirtualOwners.Contains(restoreOwnerKey, StringComparer.OrdinalIgnoreCase))
					{
						Trace.TraceWarning("Removing stale Virtual replacement '{0}' from promoted deployment target '{1}': no Virtual link is registered.", restoreOwnerKey, p_mdtTarget);
						p_lstOwners.RemoveAt(index);
						continue;
					}
					if (!TryRestoreVirtualWinnerAfterRemoval(p_mdtTarget, restoreOwnerKey, p_tfmFileManager))
						continue;
				}
				else
				{
					if (IsReplacementSourceMissing(p_mdtTarget, restoreOwnerKey, GetOwnerBackupPath(p_mdtTarget, restoreOwnerKey)))
						continue;
					RestoreBackup(p_mdtTarget, restoreOwnerKey, p_strDeploymentPath, p_tfmFileManager);
				}

				if (p_lstOwners.Count == 1 && restoreOwnerKey.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase))
					m_ilgInstallLog.RemoveDeploymentTarget(p_mdtTarget);
				else
				{
					// The owner stack ends with the physical winner; retain skipped owners below it for later repair.
					p_lstOwners.RemoveAt(index);
					p_lstOwners.Add(restoreOwnerKey);
					m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, p_lstOwners);
				}
				return;
			}

			VerifyRemovedDeploymentEntry(p_mdtTarget, p_tfmFileManager);
			p_colAbsentPaths.Add(p_strDeploymentPath);
			if (p_lstOwners.Count == 0)
				m_ilgInstallLog.RemoveDeploymentTarget(p_mdtTarget);
			else
				m_ilgInstallLog.SetDeploymentOwners(p_mdtTarget, p_lstOwners);
		}

		private void RemovePureVirtualOwner(ModDeploymentTarget p_mdtTarget, string p_strModKey,
			TxFileManager p_tfmFileManager, ICollection<string> p_colAbsentPaths, bool p_booPreserveUnverifiedFiles = false)
		{
			var owners = new List<string>(m_vmaVirtualModActivator.GetVirtualOwnerKeys(p_mdtTarget));
			int ownerIndex = owners.FindIndex(x => x.Equals(p_strModKey, StringComparison.OrdinalIgnoreCase));
			if (ownerIndex < 0)
				return;

			string deploymentPath = GetDeploymentPath(p_mdtTarget);
			string legacyOverwritePath = FindExistingVirtualOverwritePath(p_mdtTarget, owners);
			VirtualModActivator activator = p_booPreserveUnverifiedFiles ? m_vmaVirtualModActivator as VirtualModActivator : null;
			// An older owner can still be deployed when the recorded order and link state have drifted.
			bool currentWinner = ownerIndex == owners.Count - 1 ||
				(activator != null && activator.IsOnlyDeployedVirtualOwner(p_mdtTarget, p_strModKey, p_tfmFileManager) &&
					m_ilgInstallLog.GetCurrentFileOwnerKey(deploymentPath) == null &&
					m_ilgInstallLog.GetCurrentFileOwnerKey(p_mdtTarget.RelativePath) == null);
			bool preserveFile = false;
			if (currentWinner)
			{
				if (activator != null)
				{
					bool detached = activator.TryDetachVirtualLinkWithoutFallback(p_mdtTarget, p_strModKey, p_tfmFileManager);
					// The last owner must still restore any original backup. Legacy file ownership is handled by the legacy uninstaller.
					preserveFile = !detached && (owners.Count > 1 || string.IsNullOrEmpty(legacyOverwritePath)) &&
						!StringComparer.OrdinalIgnoreCase.Equals(m_ilgInstallLog.GetCurrentFileOwnerKey(p_mdtTarget.RelativePath), p_strModKey) &&
						!StringComparer.OrdinalIgnoreCase.Equals(m_ilgInstallLog.GetCurrentFileOwnerKey(deploymentPath), p_strModKey);
				}
				else
					m_vmaVirtualModActivator.DetachVirtualLinkWithoutFallback(p_mdtTarget, p_strModKey, p_tfmFileManager);
			}
			m_vmaVirtualModActivator.RemoveVirtualLinkRecord(p_mdtTarget, p_strModKey);
			owners.RemoveAt(ownerIndex);
			if (preserveFile)
				Trace.TraceWarning("Leaving '{0}' in place during uninstall: its inactive Virtual record does not match the deployed file.", deploymentPath);

			bool restoreFallback = currentWinner && !preserveFile;
			if (owners.Count > 0)
			{
				RelocateLegacyVirtualOverwrite(p_mdtTarget, legacyOverwritePath, owners[0], p_tfmFileManager);
				if (restoreFallback)
				{
					for (int index = owners.Count - 1; index >= 0; index--)
						if (TryRestoreVirtualWinnerAfterRemoval(p_mdtTarget, owners[index], p_tfmFileManager))
							return;
					VerifyRemovedDeploymentEntry(p_mdtTarget, p_tfmFileManager);
					p_colAbsentPaths.Add(deploymentPath);
				}
				return;
			}

			if (restoreFallback && !string.IsNullOrEmpty(legacyOverwritePath) && File.Exists(legacyOverwritePath))
				MoveOrCopyDelete(legacyOverwritePath, deploymentPath, p_tfmFileManager);
			else if (restoreFallback)
			{
				VerifyRemovedDeploymentEntry(p_mdtTarget, p_tfmFileManager);
				p_colAbsentPaths.Add(deploymentPath);
			}
		}

		/// <summary>Tries a Virtual replacement, retaining missing sources as inactive owners while selection continues.</summary>
		private bool TryRestoreVirtualWinnerAfterRemoval(ModDeploymentTarget target, string ownerKey, TxFileManager fileManager)
		{
			string sourcePath = m_vmaVirtualModActivator.GetVirtualSourceForOwner(target, ownerKey);
			if (IsReplacementSourceMissing(target, ownerKey, sourcePath))
			{
				m_vmaVirtualModActivator.SetVirtualLinkActiveState(target, ownerKey, false);
				return false;
			}

			m_vmaVirtualModActivator.DeploySpecificVirtualLink(target, ownerKey, fileManager);
			return true;
		}

		/// <summary>Identifies absent replacement content without treating access or destination failures as missing files.</summary>
		private static bool IsReplacementSourceMissing(ModDeploymentTarget target, string ownerKey, string sourcePath)
		{
			try
			{
				if (String.IsNullOrWhiteSpace(sourcePath))
					throw new FileNotFoundException("No staged replacement source was recorded.");
				// GetAttributes distinguishes an absent source from access failures, which must still roll back removal.
				File.GetAttributes(sourcePath);
			}
			catch (Exception error) when (error is FileNotFoundException || error is DirectoryNotFoundException)
			{
				Trace.TraceWarning("Skipping replacement for '{0}': owner '{1}' source '{2}' is missing; checking lower-priority owners.",
					target, ownerKey, sourcePath);
				return true;
			}

			return false;
		}

		/// <summary>
		/// Confirms the last owner's deployment entry was removed before reporting an absent target.
		/// </summary>
		private void VerifyRemovedDeploymentEntry(ModDeploymentTarget target, TxFileManager fileManager)
		{
			string path = GetDeploymentPath(target);
			if (fileManager.GetFileEntryKind(path, null) != FileEntryKind.Absent)
				throw new IOException(String.Format("NMM could not finish removing '{0}': the deployed file is still present.", path));
		}

		private void RelocateLegacyVirtualOverwrite(ModDeploymentTarget p_mdtTarget, string p_strSourcePath,
			string p_strDestinationOwnerKey, TxFileManager p_tfmFileManager)
		{
			if (string.IsNullOrEmpty(p_strSourcePath) || !File.Exists(p_strSourcePath))
				return;

			string destinationPath = m_vmaVirtualModActivator.GetVirtualOverwritePath(p_mdtTarget, p_strDestinationOwnerKey);
			if (string.IsNullOrWhiteSpace(destinationPath) ||
				string.Equals(p_strSourcePath, destinationPath, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			if (File.Exists(destinationPath))
				throw new IOException(string.Format("Legacy Virtual overwrite destination '{0}' already exists.", destinationPath));

			string directory = Path.GetDirectoryName(destinationPath);
			if (!Directory.Exists(directory))
				p_tfmFileManager.CreateDirectory(directory);
			MoveOrCopyDelete(p_strSourcePath, destinationPath, p_tfmFileManager);
		}

		private string FindExistingVirtualOverwritePath(ModDeploymentTarget p_mdtTarget, IEnumerable<string> p_enmOwnerKeys)
		{
			foreach (string ownerKey in p_enmOwnerKeys)
			{
				string overwritePath = m_vmaVirtualModActivator.GetVirtualOverwritePath(p_mdtTarget, ownerKey);
				if (!string.IsNullOrEmpty(overwritePath) && File.Exists(overwritePath))
					return overwritePath;
			}
			return null;
		}

		private void ClaimLegacyOriginalBackup(ModDeploymentTarget p_mdtTarget, string p_strLegacyPath,
			TxFileManager p_tfmFileManager)
		{
			string backupPath = GetOwnerBackupPath(p_mdtTarget, m_ilgInstallLog.OriginalValuesKey);
			if (File.Exists(backupPath))
				throw new IOException(string.Format("A shared original backup already exists for '{0}'.", p_mdtTarget));

			string backupDirectory = Path.GetDirectoryName(backupPath);
			if (!Directory.Exists(backupDirectory))
				p_tfmFileManager.CreateDirectory(backupDirectory);
			MoveOrCopyDelete(p_strLegacyPath, backupPath, p_tfmFileManager);
		}

		private ModInstallMethod GetOwnerMethod(string p_strOwnerKey)
		{
			if (p_strOwnerKey.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase))
				return ModInstallMethod.Direct;
			return m_ilgInstallLog.GetModInstallMethod(p_strOwnerKey);
		}

		private int CountVirtualOwners(IEnumerable<string> p_enmOwnerKeys)
		{
			return p_enmOwnerKeys.Count(x =>
				!x.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase) &&
				GetOwnerMethod(x) == ModInstallMethod.Virtual);
		}

		/// <summary>
		/// Counts Virtual owners above an existing owner so its VMA priority can be preserved during an in-place upgrade.
		/// </summary>
		private int CountVirtualOwnersAbove(IList<string> p_lstOwnerKeys, int p_intOwnerIndex)
		{
			int count = 0;
			for (int i = p_intOwnerIndex + 1; i < p_lstOwnerKeys.Count; i++)
			{
				string ownerKey = p_lstOwnerKeys[i];
				if (!ownerKey.Equals(m_ilgInstallLog.OriginalValuesKey, StringComparison.OrdinalIgnoreCase) &&
					GetOwnerMethod(ownerKey) == ModInstallMethod.Virtual)
				{
					count++;
				}
			}
			return count;
		}

		/// <inheritdoc />
		public string GetOwnerBackupPath(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey)
		{
			string overwriteDirectory = m_gmdGameMode.GameModeEnvironmentInfo.OverwriteDirectory;
			if (string.IsNullOrWhiteSpace(overwriteDirectory))
				throw new InvalidOperationException("The overwrite backup directory is not configured for the current game mode.");

			string relativeDirectory = Path.GetDirectoryName(p_mdtTarget.RelativePath);
			string backupDirectory = Path.Combine(overwriteDirectory, "deployment", p_mdtTarget.Root.ToString());
			if (!string.IsNullOrEmpty(relativeDirectory))
				backupDirectory = Path.Combine(backupDirectory, relativeDirectory);

			string backupName = Path.GetFileName(p_mdtTarget.RelativePath) + "." + GetOwnerHash(p_strOwnerKey) + ".nmmbackup";
			return GetContainedPath(backupDirectory, backupName, "overwrite backup");
		}

		private static string GetOwnerHash(string p_strOwnerKey)
		{
			if (string.IsNullOrWhiteSpace(p_strOwnerKey))
				throw new ArgumentException("A deployment owner key is required.", nameof(p_strOwnerKey));

			using (SHA256 hash = SHA256.Create())
			{
				byte[] bytes = hash.ComputeHash(Encoding.UTF8.GetBytes(p_strOwnerKey.ToUpperInvariant()));
				var result = new StringBuilder(bytes.Length * 2);
				foreach (byte value in bytes)
					result.Append(value.ToString("x2"));
				return result.ToString();
			}
		}

		private static string GetContainedPath(string p_strRootPath, string p_strRelativePath, string p_strDescription)
		{
			string rootPath = Path.GetFullPath(p_strRootPath);
			string rootPrefix = rootPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
				rootPath.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal)
					? rootPath
					: rootPath + Path.DirectorySeparatorChar;
			string path = Path.GetFullPath(Path.Combine(rootPath, p_strRelativePath));
			if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
				throw new InvalidDataException(string.Format("The {0} path '{1}' escapes its configured root.", p_strDescription, p_strRelativePath));

			return path;
		}

		private void MoveToBackup(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, string p_strDeploymentPath, TxFileManager p_tfmFileManager)
		{
			string backupPath = GetOwnerBackupPath(p_mdtTarget, p_strOwnerKey);
			if (File.Exists(backupPath))
				throw new IOException(string.Format("A Direct overwrite backup already exists for '{0}'.", p_mdtTarget));

			string backupDirectory = Path.GetDirectoryName(backupPath);
			if (!Directory.Exists(backupDirectory))
				p_tfmFileManager.CreateDirectory(backupDirectory);

			MoveOrCopyDelete(p_strDeploymentPath, backupPath, p_tfmFileManager);
		}

		private void RestoreBackup(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, string p_strDeploymentPath, TxFileManager p_tfmFileManager)
		{
			string backupPath = GetOwnerBackupPath(p_mdtTarget, p_strOwnerKey);
			if (!File.Exists(backupPath))
				throw new FileNotFoundException("The Direct overwrite backup required for restoration is missing.", backupPath);

			string deploymentDirectory = Path.GetDirectoryName(p_strDeploymentPath);
			if (!Directory.Exists(deploymentDirectory))
				p_tfmFileManager.CreateDirectory(deploymentDirectory);

			MoveOrCopyDelete(backupPath, p_strDeploymentPath, p_tfmFileManager);
		}

		private void DeleteBackupIfPresent(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, TxFileManager p_tfmFileManager)
		{
			string backupPath = GetOwnerBackupPath(p_mdtTarget, p_strOwnerKey);
			if (File.Exists(backupPath))
				p_tfmFileManager.Delete(backupPath);
		}

		private static void MoveOrCopyDelete(string p_strSourcePath, string p_strDestinationPath, TxFileManager p_tfmFileManager)
		{
			string sourceRoot = Path.GetPathRoot(Path.GetFullPath(p_strSourcePath));
			string destinationRoot = Path.GetPathRoot(Path.GetFullPath(p_strDestinationPath));
			if (string.Equals(sourceRoot, destinationRoot, StringComparison.OrdinalIgnoreCase))
			{
				p_tfmFileManager.Move(p_strSourcePath, p_strDestinationPath);
				return;
			}

			p_tfmFileManager.Copy(p_strSourcePath, p_strDestinationPath, true);
			p_tfmFileManager.Delete(p_strSourcePath);
		}
	}
}
