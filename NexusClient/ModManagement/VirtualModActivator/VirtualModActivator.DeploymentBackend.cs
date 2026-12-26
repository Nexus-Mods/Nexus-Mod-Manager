namespace Nexus.Client.ModManagement
{
	using System;
	using System.Collections.Generic;
	using System.Diagnostics;
	using System.IO;
	using System.Linq;
	using System.Threading;

	using ChinhDo.Transactions;

	using Nexus.Client.Mods;
	using Nexus.Client.Util.Collections;
	using Nexus.Transactions;

	/// <summary>
	/// Coordinator-facing Virtual deployment backend. These operations deliberately avoid fallback selection,
	/// plugin changes, and immediate VMA persistence. Promoted-target state is durably prepared for crash recovery;
	/// pure-Virtual state keeps the existing commit-time persistence path.
	/// </summary>
	public partial class VirtualModActivator
	{
		private readonly object m_objDeploymentTransactionLock = new object();
		private Dictionary<string, VirtualDeploymentTransactionEnlistment> m_dicDeploymentTransactionEnlistments;
		private bool m_booDeploymentPublicationPending;
		private readonly AsyncLocal<VirtualRemovalOwnerLookup> m_alcRemovalOwnerLookup = new AsyncLocal<VirtualRemovalOwnerLookup>();

		/// <summary>Reuses owner recovery while one removal changes link footprints without changing native registrations.</summary>
		internal IDisposable BeginVirtualRemovalOwnerLookup()
		{
			if (Transaction.Current == null)
				throw new InvalidOperationException("Virtual removal owner lookup requires an ambient transaction.");
			return BeginVirtualOwnerLookup();
		}

		/// <summary>Bounds cached native identities to one stable read pass or serialized removal.</summary>
		private IDisposable BeginVirtualOwnerLookup()
		{
			var lookup = new VirtualRemovalOwnerLookup(this, m_alcRemovalOwnerLookup.Value);
			m_alcRemovalOwnerLookup.Value = lookup;
			return lookup;
		}

		/// <summary>Bounds successful and unsuccessful legacy owner resolutions to one serialized removal operation.</summary>
		private sealed class VirtualRemovalOwnerLookup : IDisposable
		{
			private readonly VirtualModActivator m_vmaOwner;
			private readonly VirtualRemovalOwnerLookup m_previous;
			private readonly Dictionary<IVirtualModInfo, IMod> m_matches =
				new Dictionary<IVirtualModInfo, IMod>(ReferenceEqualityComparer<IVirtualModInfo>.Instance);
			private Dictionary<string, List<IMod>> m_upgradeCandidates;
			private HashSet<string> m_managedFileNames;
			private Dictionary<string, IMod> m_managedDownloads;
			private int m_nextLinkIndex;
			public bool IsDisposed { get; private set; }

			/// <summary>Starts a fresh lookup while retaining a possible outer removal context.</summary>
			public VirtualRemovalOwnerLookup(VirtualModActivator owner, VirtualRemovalOwnerLookup previous)
			{
				m_vmaOwner = owner;
				m_previous = previous;
			}

			/// <summary>Resolves a registration before its files are removed and retains misses as well as matches.</summary>
			public IMod Resolve(IVirtualModInfo modInfo)
			{
				IMod mod;
				if (!m_matches.TryGetValue(modInfo, out mod))
				{
					mod = m_vmaOwner.ResolveManagedMod(modInfo);
					m_matches.Add(modInfo, mod);
				}
				return mod;
			}

			/// <summary>Reuses the shifted position for adjacent owner links, verifying identity before every removal.</summary>
			public bool RemoveLink(IVirtualModLink link)
			{
				return m_vmaOwner.m_tslVirtualModList.Remove(link, ReferenceEqualityComparer<IVirtualModLink>.Instance, ref m_nextLinkIndex);
			}

			/// <summary>Indexes the stable library identities once, retaining first-match download precedence.</summary>
			private void EnsureManagedIdentities()
			{
				if (m_managedFileNames != null) return;
				m_managedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				m_managedDownloads = new Dictionary<string, IMod>(StringComparer.OrdinalIgnoreCase);
				foreach (IMod mod in m_vmaOwner.ModManager.ManagedMods)
				{
					string fileName = Path.GetFileName(mod.Filename);
					if (!String.IsNullOrWhiteSpace(fileName)) m_managedFileNames.Add(fileName);
					string downloadId = mod.DownloadId;
					if (!String.IsNullOrWhiteSpace(downloadId) && !m_managedDownloads.ContainsKey(downloadId))
						m_managedDownloads.Add(downloadId, mod);
				}
			}

			/// <summary>Rejects absent archives without triggering a full registry scan, preserving its matching precedence.</summary>
			public IMod GetModByFilename(string fileName)
			{
				EnsureManagedIdentities();
				return !String.IsNullOrWhiteSpace(fileName) && m_managedFileNames.Contains(Path.GetFileName(fileName))
					? m_vmaOwner.ModManager.GetModByFilename(fileName) : null;
			}

			/// <summary>Finds the first library download match without enumerating every archive for each registration.</summary>
			public IMod GetModByDownloadId(string downloadId)
			{
				EnsureManagedIdentities();
				IMod mod;
				return m_managedDownloads.TryGetValue(downloadId, out mod) ? mod : null;
			}

			/// <summary>Groups active candidates once so cleanup does not rescan every active mod for each legacy registration.</summary>
			public IEnumerable<IMod> GetUpgradeCandidates(string modId)
			{
				if (m_upgradeCandidates == null)
				{
					m_upgradeCandidates = new Dictionary<string, List<IMod>>(StringComparer.OrdinalIgnoreCase);
					foreach (IMod mod in m_vmaOwner.ModInstallLog.ActiveMods)
					{
						if (mod == null || String.IsNullOrWhiteSpace(mod.Id)) continue;
						string key = GetModIdKey(mod.Id);
						List<IMod> candidates;
						if (!m_upgradeCandidates.TryGetValue(key, out candidates))
							m_upgradeCandidates.Add(key, candidates = new List<IMod>());
						candidates.Add(mod);
					}
				}
				List<IMod> matches;
				return m_upgradeCandidates.TryGetValue(GetModIdKey(modId), out matches) ? matches : Enumerable.Empty<IMod>();
			}

			/// <summary>Mirrors legacy Nexus page comparison, keeping numeric and nonnumeric identities distinct.</summary>
			private static string GetModIdKey(string modId)
			{
				string digits = new string(modId.Where(Char.IsDigit).ToArray());
				return String.IsNullOrEmpty(digits) ? "name:" + modId.Trim() : "id:" + digits;
			}

			/// <summary>Releases the lookup before native registration removal, rollback or later operations can change ownership.</summary>
			public void Dispose()
			{
				if (IsDisposed) return;
				IsDisposed = true;
				m_vmaOwner.m_alcRemovalOwnerLookup.Value = m_previous;
				m_matches.Clear();
				m_upgradeCandidates?.Clear();
				m_managedFileNames?.Clear();
				m_managedDownloads?.Clear();
			}
		}

		/// <inheritdoc />
		public IReadOnlyList<string> GetVirtualOwnerKeys(ModDeploymentTarget p_mdtTarget)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));

			IEnumerable<IVirtualModLink> links = GetVirtualOwnerLinksForTarget(p_mdtTarget)
				.OrderBy(x => x.Active ? 1 : 0)
				.ThenByDescending(x => x.Priority);
			var ownerKeys = new List<string>();

			foreach (IVirtualModLink link in links)
			{
				string ownerKey = GetVirtualOwnerKey(link);
				if (string.IsNullOrWhiteSpace(ownerKey))
					continue;

				int existingIndex = ownerKeys.FindIndex(x => x.Equals(ownerKey, StringComparison.OrdinalIgnoreCase));
				if (existingIndex >= 0)
					ownerKeys.RemoveAt(existingIndex);
				ownerKeys.Add(ownerKey);
			}

			return ownerKeys;
		}

		/// <inheritdoc />
		public IReadOnlyCollection<ModDeploymentTarget> GetVirtualTargetsForMod(IMod p_modMod)
		{
			if (p_modMod == null)
				throw new ArgumentNullException(nameof(p_modMod));

			string ownerKey = ModInstallLog.GetModKey(p_modMod);
			if (string.IsNullOrWhiteSpace(ownerKey))
				return new ModDeploymentTarget[0];

			string modFileName = Path.GetFileName(p_modMod.Filename);
			var targets = new HashSet<ModDeploymentTarget>();
			foreach (IVirtualModLink link in GetVirtualLinksForOwnerKey(ownerKey))
			{
				if (link == null || !VirtualModLinkMatchesMod(link, p_modMod, modFileName))
					continue;

				targets.Add(ModDeploymentTargetResolver.Resolve(
					GameMode,
					p_modMod,
					link.VirtualModPath,
					link.InstallRoot));
			}

			return targets.ToArray();
		}

		/// <inheritdoc />
		public string GetVirtualSourceForOwner(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey)
		{
			IVirtualModLink link = FindVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			return link == null ? null : ResolveVirtualSourcePath(link, p_mdtTarget);
		}

		/// <inheritdoc />
		public string GetVirtualOverwritePath(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey)
		{
			IVirtualModLink link = FindVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			if (link == null || link.ModInfo == null || string.IsNullOrWhiteSpace(link.ModInfo.ModFileName))
				return null;

			// Older upgrades could retain more than one entry for the same native owner.
			// Its original backup may still be attached to the predecessor archive's entry.
			foreach (IVirtualModLink candidate in GetVirtualOwnerLinksForTarget(p_mdtTarget))
			{
				if (!StringComparer.OrdinalIgnoreCase.Equals(GetVirtualOwnerKey(candidate), p_strOwnerKey))
					continue;
				string backup = GetLegacyVirtualOverwritePath(candidate);
				if (backup != null && File.Exists(backup))
					return backup;
			}
			return GetLegacyVirtualOverwritePath(link);
		}

		/// <summary>
		/// Captures hardlink topology before a staging write can modify a deployed file through its shared inode.
		/// </summary>
		internal void PreserveHardLinkRollbackForStagingWrite(IMod mod, string stagingPath, TxFileManager fileManager)
		{
			if (Transaction.Current == null || String.IsNullOrWhiteSpace(stagingPath))
				return;
			string realPath = GetRealFilePathFromSource(stagingPath);
			string ownerKey = ModInstallLog.GetModKey(mod);
			if (realPath == null || String.IsNullOrWhiteSpace(ownerKey))
				return;
			foreach (IVirtualModLink link in GetVirtualLinksForOwnerKey(ownerKey))
			{
				if (!link.Active || !StringComparer.OrdinalIgnoreCase.Equals(link.RealModPath, realPath))
					continue;
				ModDeploymentTarget target = ModDeploymentTargetResolver.Resolve(GameMode, mod, link.VirtualModPath, link.InstallRoot);
				string deployedPath = GetDeploymentPathForTarget(target);
				if (fileManager.GetFileEntryKind(deployedPath, stagingPath) != FileEntryKind.HardLink)
					continue;
				VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
				enlistment.Touch(link, target, true);
				// Journal this link before the source write. Rollback restores the source bytes first,
				// then reconnects the deployment to the restored source rather than the superseded inode.
				fileManager.DeleteLink(deployedPath, stagingPath);
				if (!fileManager.CreateHardLink(deployedPath, stagingPath))
					throw new IOException(String.Format("Could not retain the deployed hardlink at '{0}'.", deployedPath));
				enlistment.MarkDirty();
			}
		}

		/// <summary>
		/// Retires previous entries for a reinstalled native owner while retaining its unmanaged original backup.
		/// </summary>
		internal void RetireReplacedVirtualLinks(IMod mod, List<IVirtualModLink> links)
		{
			if (links == null || links.Count == 0)
				return;
			IVirtualModLink[] replaced = links.Where(x => x != null &&
				IsSameInstallLogOwner(FindManagedMod(x.ModInfo), mod)).ToArray();
			if (replaced.Length == 0)
				return;

			var fileManager = new TxFileManager();
			VirtualDeploymentTransactionEnlistment enlistment = Transaction.Current == null ? null : GetVirtualDeploymentEnlistment();
			foreach (IVirtualModLink link in replaced)
			{
				ModDeploymentTarget target = ModDeploymentTargetResolver.Resolve(GameMode, mod, link.VirtualModPath, link.InstallRoot);
				enlistment?.Touch(link, target, true);
				if (enlistment != null && link.Active)
				{
					fileManager.DeleteLink(GetDeploymentPathForTarget(target), ResolveVirtualSourcePath(link, target));
					link.Active = false;
				}
				string backup = GetLegacyVirtualOverwritePath(link);
				string replacementBackup = GetVirtualOverwritePath(mod.Filename, link.VirtualModPath, link.InstallRoot);
				if (backup != null && File.Exists(backup) &&
					!StringComparer.OrdinalIgnoreCase.Equals(backup, replacementBackup))
				{
					if (File.Exists(replacementBackup))
						throw new IOException(String.Format("An original-file backup already exists at '{0}'.", replacementBackup));
					if (!Directory.Exists(Path.GetDirectoryName(replacementBackup)))
						fileManager.CreateDirectory(Path.GetDirectoryName(replacementBackup));
					fileManager.Move(backup, replacementBackup);
				}

				RemoveVirtualLink(link, mod);
				enlistment?.SetLinkPresent(link, false);
				links.RemoveAll(x => ReferenceEquals(x, link));
			}
			enlistment?.MarkDirty();
		}

		/// <summary>
		/// Resolves the original-file backup attached to one legacy Virtual entry.
		/// </summary>
		private string GetLegacyVirtualOverwritePath(IVirtualModLink link)
		{
			if (link == null || link.ModInfo == null || String.IsNullOrWhiteSpace(link.ModInfo.ModFileName))
				return null;
			string path = GetVirtualOverwritePath(link.ModInfo.ModFileName, link.VirtualModPath, link.InstallRoot);
			if (link.InstallRoot != ModInstallRoot.GameRoot || File.Exists(path))
				return path;
			// Existing GameRoot installs used the same backup layout as Data installs.
			return GetVirtualOverwritePath(link.ModInfo.ModFileName, link.VirtualModPath, ModInstallRoot.Data);
		}

		/// <summary>Separates newly captured game-folder originals from Data-folder backups for the same archive.</summary>
		private string GetVirtualOverwritePath(string modFileName, string relativePath, ModInstallRoot installRoot)
		{
			string root = installRoot == ModInstallRoot.GameRoot
				? m_strVirtualActivatorOverwritePath + ".GameRoot" : m_strVirtualActivatorOverwritePath;
			return Path.Combine(root, Path.GetFileNameWithoutExtension(modFileName), relativePath);
		}

		/// <summary>
		/// Returns promoted targets whose Virtual link still references the pre-upgrade archive after the upgrade
		/// file pass. Targets that were reinstalled already point at the replacement archive and are excluded.
		/// </summary>
		public IReadOnlyList<ModDeploymentTarget> GetStalePromotedVirtualTargetsForUpgrade(IMod p_modOldMod)
		{
			if (p_modOldMod == null)
				throw new ArgumentNullException(nameof(p_modOldMod));

			string ownerKey = ModInstallLog.GetModKey(p_modOldMod);
			if (string.IsNullOrWhiteSpace(ownerKey))
				return new ModDeploymentTarget[0];

			string oldModFileName = Path.GetFileName(p_modOldMod.Filename);
			var staleTargets = new List<ModDeploymentTarget>();
			foreach (ModDeploymentTarget target in ModInstallLog.GetDeploymentTargetsForMod(ownerKey))
			{
				if (!ModInstallLog.IsDeploymentTargetPromoted(target))
					continue;

				IVirtualModLink link = FindVirtualOwnerLink(target, ownerKey);
				if (link != null && link.ModInfo != null &&
					!string.IsNullOrEmpty(link.ModInfo.ModFileName) &&
					link.ModInfo.ModFileName.Equals(oldModFileName, StringComparison.OrdinalIgnoreCase))
				{
					staleTargets.Add(target);
				}
			}

			return staleTargets;
		}

		/// <summary>
		/// Finds obsolete Virtual deployments, including targets in the previous installation folder.
		/// </summary>
		internal IReadOnlyList<ModDeploymentTarget> GetStaleVirtualTargetsForUpgrade(IMod oldMod, ModInstallRoot? replacementRoot = null)
		{
			if (oldMod == null)
				throw new ArgumentNullException(nameof(oldMod));
			string ownerKey = ModInstallLog.GetModKey(oldMod);
			if (String.IsNullOrWhiteSpace(ownerKey))
				return new ModDeploymentTarget[0];
			return GetVirtualLinksForOwnerKey(ownerKey)
				.Where(x => x != null && x.ModInfo != null &&
					StringComparer.OrdinalIgnoreCase.Equals(x.ModInfo.ModFileName, Path.GetFileName(oldMod.Filename)) &&
					(!VirtualInstallSourceFileExists(x.RealModPath) || (replacementRoot.HasValue && x.InstallRoot != replacementRoot.Value)))
				.Select(x => ModDeploymentTargetResolver.Resolve(GameMode, oldMod, x.VirtualModPath, x.InstallRoot))
				.Distinct().ToArray();
		}

		/// <summary>
		/// Rebinds legacy Virtual owner metadata to the replacement archive during a native Virtual upgrade.
		/// </summary>
		/// <remarks>
		/// InstallLog replacement preserves the native owner key, but legacy VMA records identify their owner by
		/// archive/file metadata. Without this rebind an upgrade can leave Virtual links resolving to the old, now
		/// inactive library archive. The mutation participates in the existing deployment transaction so rollback and
		/// crash recovery restore the previous VMA state.
		/// </remarks>
		internal void RebindVirtualModInfoForUpgrade(IMod p_modOldMod, IMod p_modNewMod)
		{
			if (p_modOldMod == null)
				throw new ArgumentNullException(nameof(p_modOldMod));
			if (p_modNewMod == null)
				throw new ArgumentNullException(nameof(p_modNewMod));

			string oldModFileName = Path.GetFileName(p_modOldMod.Filename);
			IVirtualModInfo[] oldModInfos = m_tslVirtualModInfo
				.Where(x => VirtualModInfoMatchesMod(x, p_modOldMod, oldModFileName))
				.ToArray();
			if (oldModInfos.Length == 0)
				return;

			VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
			bool changed = false;
			foreach (IVirtualModInfo oldModInfo in oldModInfos)
			{
				IVirtualModLink[] links = m_tslVirtualModList
					.Where(x => x != null && ReferenceEquals(x.ModInfo, oldModInfo))
					.ToArray();
				if (links.Length == 0)
				{
					enlistment.TouchModInfo(oldModInfo, true);
					m_tslVirtualModInfo.RemoveAll(x => ReferenceEquals(x, oldModInfo));
					enlistment.SetModInfoPresent(oldModInfo, false);
					changed = true;
					continue;
				}

				IVirtualModInfo replacementInfo = FindVirtualModInfoByFileName(Path.GetFileName(p_modNewMod.Filename));
				bool addedReplacementInfo = replacementInfo == null || ReferenceEquals(replacementInfo, oldModInfo);
				if (addedReplacementInfo)
				{
					// The links now belong to the replacement archive. Retaining the old filename/file ID
					// leaves the previous version appearing installed and makes future lookups ambiguous.
					replacementInfo = new VirtualModInfo(p_modNewMod.Id, p_modNewMod.DownloadId,
						p_modNewMod.ModName, p_modNewMod.Filename, p_modNewMod.HumanReadableVersion);
					enlistment.TouchModInfo(replacementInfo, false);
					AddVirtualModInfo(replacementInfo);
					enlistment.SetModInfoPresent(replacementInfo, true);
				}

				foreach (IVirtualModLink link in links)
				{
					ModDeploymentTarget target = ModDeploymentTargetResolver.Resolve(
						GameMode, p_modNewMod, link.VirtualModPath, link.InstallRoot);
					enlistment.Touch(link, target, true);
					link.ModInfo = replacementInfo;

					string upgradedRealPath = ResolveUpgradedVirtualRealPath(p_modNewMod, link.VirtualModPath);
					if (!String.IsNullOrWhiteSpace(upgradedRealPath))
						link.RealModPath = upgradedRealPath;
				}

				enlistment.TouchModInfo(oldModInfo, true);
				m_tslVirtualModInfo.RemoveAll(x => ReferenceEquals(x, oldModInfo));
				enlistment.SetModInfoPresent(oldModInfo, false);
				changed = true;
			}

			if (!changed)
				return;

			MarkVirtualModInfoLookupDirty();
			MarkVirtualLinkIndexDirty();
			enlistment.MarkDirty();
		}

		/// <summary>
		/// Resolves the replacement staging path for a Virtual link when the upgraded archive contains that path.
		/// </summary>
		private string ResolveUpgradedVirtualRealPath(IMod p_modNewMod, string p_strVirtualPath)
		{
			string relativePath = GetRealFilePath(p_modNewMod, p_strVirtualPath, m_strVirtualActivatorPath);
			if (!String.IsNullOrWhiteSpace(relativePath) && File.Exists(Path.Combine(m_strVirtualActivatorPath, relativePath)))
				return relativePath;

			if (MultiHDMode && !String.IsNullOrWhiteSpace(HDLinkFolder))
			{
				relativePath = GetRealFilePath(p_modNewMod, p_strVirtualPath, HDLinkFolder);
				if (!String.IsNullOrWhiteSpace(relativePath) && File.Exists(Path.Combine(HDLinkFolder, relativePath)))
					return relativePath;
			}

			return null;
		}

		/// <summary>Checks that normal Virtual owner lookup can resolve a reconstructed link to the uninstalling mod.</summary>
		internal bool CanResolveRecoveryOwner(IMod mod, string ownerKey)
		{
			string fileName = Path.GetFileName(mod.Filename);
			IVirtualModInfo info = FindVirtualModInfoByFileName(fileName);
			IMod registeredMod = info == null ? ModManager.GetModByFilename(fileName) : FindManagedMod(info);
			return registeredMod != null && StringComparer.OrdinalIgnoreCase.Equals(ModInstallLog.GetModKey(registeredMod), ownerKey);
		}

		/// <inheritdoc />
		public void RegisterVirtualLink(ModDeploymentTarget p_mdtTarget, IMod p_modMod, string p_strLogicalPath,
			string p_strStagedSource, ModInstallRoot p_mirInstallRoot, int p_intPriority)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));
			if (p_modMod == null)
				throw new ArgumentNullException(nameof(p_modMod));
			if (string.IsNullOrWhiteSpace(p_strLogicalPath))
				throw new ArgumentException("A logical Virtual destination is required.", nameof(p_strLogicalPath));
			if (string.IsNullOrWhiteSpace(p_strStagedSource) || !File.Exists(p_strStagedSource))
				throw new FileNotFoundException("The staged Virtual source could not be found.", p_strStagedSource);

			string ownerKey = ModInstallLog.GetModKey(p_modMod);
			if (string.IsNullOrWhiteSpace(ownerKey))
				throw new InvalidOperationException("The Virtual mod must be registered with InstallLog before its link is registered.");
			if (FindVirtualOwnerLink(p_mdtTarget, ownerKey) != null)
				throw new InvalidOperationException(string.Format("Virtual owner '{0}' is already registered for deployment target '{1}'.", ownerKey, p_mdtTarget));

			string realPath = GetRealFilePathFromSource(p_strStagedSource);
			if (string.IsNullOrWhiteSpace(realPath))
				throw new InvalidDataException(string.Format("Staged Virtual source '{0}' is outside VirtualInstall/NMMLink.", p_strStagedSource));

			VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
			IVirtualModInfo modInfo = FindVirtualModInfoByFileName(Path.GetFileName(p_modMod.Filename));
			if (modInfo == null)
			{
				modInfo = new VirtualModInfo(p_modMod.Id, p_modMod.DownloadId, p_modMod.ModName, p_modMod.Filename, p_modMod.HumanReadableVersion);
				enlistment.TouchModInfo(modInfo, false);
				AddVirtualModInfo(modInfo);
				enlistment.SetModInfoPresent(modInfo, true);
			}

			var link = new VirtualModLink(realPath, p_strLogicalPath, p_intPriority, false, modInfo, p_mirInstallRoot);
			enlistment.Touch(link, p_mdtTarget, false);
			AddVirtualLink(link, p_modMod);
			enlistment.SetLinkPresent(link, true);
			enlistment.MarkDirty();

			if (FindVirtualOwnerLink(p_mdtTarget, ownerKey) == null)
				throw new InvalidOperationException(string.Format("The registered Virtual link did not resolve to deployment target '{0}'.", p_mdtTarget));
		}

		/// <inheritdoc />
		public void DetachVirtualLinkWithoutFallback(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, TxFileManager p_tfmFileManager)
		{
			TryDetachVirtualLinkWithoutFallback(p_mdtTarget, p_strOwnerKey, p_tfmFileManager);
		}

		/// <summary>Returns false when an inactive record cannot be matched to the deployed file.</summary>
		internal bool TryDetachVirtualLinkWithoutFallback(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, TxFileManager p_tfmFileManager)
		{
			if (p_tfmFileManager == null)
				throw new ArgumentNullException(nameof(p_tfmFileManager));

			IVirtualModLink link = RequireVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
			enlistment.Touch(link, p_mdtTarget, true);

			string deployedPath = GetDeploymentPathForTarget(p_mdtTarget);
			if (link.Active || p_tfmFileManager.GetFileEntryKind(deployedPath, null) != FileEntryKind.Absent)
			{
				string sourcePath = ResolveVirtualSourcePath(link, p_mdtTarget);
				// A stale inactive record can still own a deployed link. Require filesystem identity before removing it.
				if (!link.Active && !p_tfmFileManager.IsSameFile(deployedPath, sourcePath))
					return false;
				p_tfmFileManager.DeleteLink(deployedPath, sourcePath);
			}

			link.Active = false;
			enlistment.MarkDirty();
			return true;
		}

		/// <summary>Checks whether the deployed file can be attributed to this owner despite stale link state.</summary>
		internal bool IsOnlyDeployedVirtualOwner(ModDeploymentTarget target, string ownerKey, TxFileManager fileManager)
		{
			string deploymentPath = GetDeploymentPathForTarget(target);
			if (!fileManager.IsSameFile(deploymentPath, GetVirtualSourceForOwner(target, ownerKey)))
				return false;

			foreach (IVirtualModLink link in GetVirtualOwnerLinksForTarget(target))
			{
				string otherKey = GetVirtualOwnerKey(link);
				if (StringComparer.OrdinalIgnoreCase.Equals(otherKey, ownerKey))
					continue;

				if (String.IsNullOrEmpty(otherKey) || fileManager.IsSameFile(deploymentPath, ResolveVirtualSourcePath(link, target)))
					return false;
			}
			return true;
		}

		/// <inheritdoc />
		public void DeploySpecificVirtualLink(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, TxFileManager p_tfmFileManager)
		{
			if (p_tfmFileManager == null)
				throw new ArgumentNullException(nameof(p_tfmFileManager));

			IVirtualModLink link = RequireVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			string sourcePath = ResolveVirtualSourcePath(link, p_mdtTarget);
			if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
				throw new FileNotFoundException("The staged Virtual source for the requested deployment owner could not be found.", sourcePath);

			VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
			enlistment.Touch(link, p_mdtTarget, true);

			string deployedPath = GetDeploymentPathForTarget(p_mdtTarget);
			string deployedDirectory = Path.GetDirectoryName(deployedPath);
			if (!string.IsNullOrWhiteSpace(deployedDirectory) && !Directory.Exists(deployedDirectory))
				p_tfmFileManager.CreateDirectory(deployedDirectory);
			if (File.Exists(deployedPath))
				p_tfmFileManager.Delete(deployedPath);

			DeployVirtualSource(p_tfmFileManager, sourcePath, deployedPath);
			string relativeSource = GetRealFilePathFromSource(sourcePath);
			if (!String.IsNullOrWhiteSpace(relativeSource))
				link.RealModPath = relativeSource;
			link.Active = true;
			enlistment.MarkDirty();
		}

		/// <inheritdoc />
		public void RecoverVirtualDeploymentWinner(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, FileEntryKind p_fekExpectedKind)
		{
			if (p_fekExpectedKind == FileEntryKind.Absent)
				throw new ArgumentOutOfRangeException(nameof(p_fekExpectedKind));

			IVirtualModLink link = RequireVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			string sourcePath = ResolveVirtualSourcePath(link, p_mdtTarget);
			string deployedPath = GetDeploymentPathForTarget(p_mdtTarget);
			string deployedDirectory = Path.GetDirectoryName(deployedPath);
			if (!String.IsNullOrWhiteSpace(deployedDirectory) && !Directory.Exists(deployedDirectory))
				Directory.CreateDirectory(deployedDirectory);

			if (String.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
				throw new FileNotFoundException("The staged Virtual source required for deployment recovery could not be found.", sourcePath);

			var recoveryFileManager = new TxFileManager { TxEnabled = false };
			if (IsRecoveredVirtualEntry(recoveryFileManager, deployedPath, sourcePath, p_fekExpectedKind))
			{
				link.Active = true;
				return;
			}

			recoveryFileManager.DeleteFileEntryIfPresent(deployedPath);
			RestoreVirtualDeploymentEntry(recoveryFileManager, sourcePath, deployedPath, p_fekExpectedKind);
			VerifyRecoveredVirtualEntry(recoveryFileManager, deployedPath, sourcePath, p_fekExpectedKind);
			link.Active = true;
		}

		/// <summary>
		/// Determines whether crash recovery can leave an already-restored Virtual deployment entry untouched.
		/// </summary>
		private static bool IsRecoveredVirtualEntry(TxFileManager p_tfmFileManager, string p_strDeployedPath,
			string p_strSourcePath, FileEntryKind p_fekExpectedKind)
		{
			if (p_fekExpectedKind == FileEntryKind.Unknown)
				return p_tfmFileManager.IsSameFile(p_strDeployedPath, p_strSourcePath);
			if (p_fekExpectedKind != FileEntryKind.HardLink && p_fekExpectedKind != FileEntryKind.SymbolicLink)
				return false;

			return p_tfmFileManager.GetFileEntryKind(p_strDeployedPath, p_strSourcePath) == p_fekExpectedKind &&
				p_tfmFileManager.IsSameFile(p_strDeployedPath, p_strSourcePath);
		}

		/// <summary>
		/// Recreates a Virtual deployment entry using the topology captured before the interrupted mutation.
		/// </summary>
		private void RestoreVirtualDeploymentEntry(TxFileManager p_tfmFileManager, string p_strSourcePath,
			string p_strDeployedPath, FileEntryKind p_fekExpectedKind)
		{
			switch (p_fekExpectedKind)
			{
				case FileEntryKind.Unknown:
					DeployVirtualSource(p_tfmFileManager, p_strSourcePath, p_strDeployedPath);
					break;
				case FileEntryKind.RegularFile:
					p_tfmFileManager.Copy(p_strSourcePath, p_strDeployedPath, true);
					break;
				case FileEntryKind.HardLink:
					if (!p_tfmFileManager.CreateHardLink(p_strDeployedPath, p_strSourcePath))
						throw new IOException(string.Format("Unable to restore hard link '{0}' -> '{1}' during deployment recovery.",
							p_strDeployedPath, p_strSourcePath));
					break;
				case FileEntryKind.SymbolicLink:
					p_tfmFileManager.CreateSymbolicLink(p_strDeployedPath, p_strSourcePath);
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(p_fekExpectedKind));
			}
		}

		/// <summary>
		/// Verifies the topology and source identity of a recreated Virtual deployment entry.
		/// </summary>
		private static void VerifyRecoveredVirtualEntry(TxFileManager p_tfmFileManager, string p_strDeployedPath,
			string p_strSourcePath, FileEntryKind p_fekExpectedKind)
		{
			FileEntryKind actualKind = p_tfmFileManager.GetFileEntryKind(p_strDeployedPath, p_strSourcePath);
			if (actualKind == FileEntryKind.Absent)
				throw new IOException(string.Format("Deployment recovery did not recreate '{0}' from '{1}'.", p_strDeployedPath, p_strSourcePath));

			if (p_fekExpectedKind == FileEntryKind.Unknown)
				return;
			if (actualKind != p_fekExpectedKind)
			{
				throw new IOException(string.Format(
					"Deployment recovery restored '{0}' with topology '{1}' instead of '{2}'. Source: '{3}'.",
					p_strDeployedPath, actualKind, p_fekExpectedKind, p_strSourcePath));
			}

			if ((p_fekExpectedKind == FileEntryKind.HardLink || p_fekExpectedKind == FileEntryKind.SymbolicLink) &&
				!p_tfmFileManager.IsSameFile(p_strDeployedPath, p_strSourcePath))
			{
				throw new IOException(string.Format(
					"Deployment recovery restored link '{0}', but it does not resolve to the expected source '{1}'.",
					p_strDeployedPath, p_strSourcePath));
			}
		}

		/// <inheritdoc />
		public void RemoveVirtualLinkRecord(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey)
		{
			RequireVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			IVirtualModLink[] links = GetVirtualOwnerLinksForTarget(p_mdtTarget)
				.Where(x => StringComparer.OrdinalIgnoreCase.Equals(GetVirtualOwnerKey(x), p_strOwnerKey)).ToArray();
			VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
			foreach (IVirtualModLink link in links)
			{
				enlistment.Touch(link, p_mdtTarget, true);
				RemoveVirtualLink(link, FindManagedMod(link.ModInfo));
				enlistment.SetLinkPresent(link, false);
			}
			enlistment.MarkDirty();
		}

		/// <inheritdoc />
		public void SetVirtualLinkActiveState(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey, bool p_booActive)
		{
			IVirtualModLink link = RequireVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			if (link.Active == p_booActive)
				return;

			VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
			enlistment.Touch(link, p_mdtTarget, true);
			link.Active = p_booActive;
			enlistment.MarkDirty();
		}

		/// <inheritdoc />
		public void RemoveVirtualModInfoIfUnused(IMod p_modMod)
		{
			if (p_modMod == null)
				throw new ArgumentNullException(nameof(p_modMod));

			string ownerKey = ModInstallLog.GetModKey(p_modMod);
			string modFileName = Path.GetFileName(p_modMod.Filename);
			if (!string.IsNullOrWhiteSpace(ownerKey) && GetVirtualLinksForOwnerKey(ownerKey).Length > 0)
				return;
			if (string.IsNullOrWhiteSpace(ownerKey) && m_tslVirtualModList.Any(x => VirtualModLinkMatchesMod(x, p_modMod, modFileName)))
				return;

			// The transactional removal path also replaces legacy DisableMod's cached INI cleanup.
			if (File.Exists(m_strVirtualActivatorIniEditsPath))
			{
				new TxFileManager().Snapshot(m_strVirtualActivatorIniEditsPath);
				RemoveIniEdits(p_modMod);
			}

			IVirtualModInfo[] modInfos = m_tslVirtualModInfo
				.Where(x => VirtualModInfoBelongsToMod(x, p_modMod, modFileName))
				.ToArray();
			if (modInfos.Length == 0)
				return;

			VirtualDeploymentTransactionEnlistment enlistment = GetVirtualDeploymentEnlistment();
			foreach (IVirtualModInfo modInfo in modInfos)
			{
				enlistment.TouchModInfo(modInfo, true);
				m_tslVirtualModInfo.Remove(modInfo);
				enlistment.SetModInfoPresent(modInfo, false);
			}
			MarkVirtualModInfoLookupDirty();
			enlistment.MarkDirty();
		}

		/// <summary>Gets every Virtual record at the target, including records with unresolved owner keys.</summary>
		internal IVirtualModLink[] GetVirtualOwnerLinksForTarget(ModDeploymentTarget p_mdtTarget)
		{
			return GetVirtualOwnerLinksForDeploymentPath(GetDeploymentPathForTarget(p_mdtTarget));
		}

		/// <summary>Finds Virtual records whose adjusted destination is the requested physical file.</summary>
		private IVirtualModLink[] GetVirtualOwnerLinksForDeploymentPath(string deploymentPath)
		{
			if (string.IsNullOrEmpty(deploymentPath))
				return Array.Empty<IVirtualModLink>();
			EnsureVirtualLinkIndex();

			IVirtualModLink[] links;
			lock (m_objVirtualLinkIndexLock)
			{
				VirtualLinkIndexBucket bucket = m_vliVirtualLinkIndex.FindByDeploymentPath(deploymentPath);
				if (bucket == null)
					return Array.Empty<IVirtualModLink>();
				links = bucket.ToArray();
			}

			return links
				.Where(x => x != null && string.Equals(GetDeployedFilePath(x), deploymentPath, StringComparison.OrdinalIgnoreCase))
				.ToArray();
		}

		private IVirtualModLink FindVirtualOwnerLink(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey)
		{
			if (p_mdtTarget == null)
				throw new ArgumentNullException(nameof(p_mdtTarget));
			if (string.IsNullOrWhiteSpace(p_strOwnerKey))
				throw new ArgumentException("A Virtual deployment owner key is required.", nameof(p_strOwnerKey));

			return GetVirtualOwnerLinksForTarget(p_mdtTarget)
				.OrderBy(x => x.Active ? 1 : 0)
				.ThenByDescending(x => x.Priority)
				.LastOrDefault(x => string.Equals(GetVirtualOwnerKey(x), p_strOwnerKey, StringComparison.OrdinalIgnoreCase));
		}

		private IVirtualModLink RequireVirtualOwnerLink(ModDeploymentTarget p_mdtTarget, string p_strOwnerKey)
		{
			IVirtualModLink link = FindVirtualOwnerLink(p_mdtTarget, p_strOwnerKey);
			if (link == null)
				throw new InvalidOperationException(string.Format("Virtual owner '{0}' is not registered for deployment target '{1}'.", p_strOwnerKey, p_mdtTarget));
			return link;
		}

		private string GetVirtualOwnerKey(IVirtualModLink p_vmlLink)
		{
			if (p_vmlLink == null || p_vmlLink.ModInfo == null)
				return null;

			IMod mod = FindManagedMod(p_vmlLink.ModInfo);
			return mod == null ? null : ModInstallLog.GetModKey(mod);
		}

		/// <summary>
		/// Gets the Virtual links owned by one managed mod without scanning the complete VMA link list.
		/// </summary>
		private IVirtualModLink[] GetVirtualLinksForOwnerKey(string p_strOwnerKey)
		{
			while (true)
			{
				EnsureVirtualLinkIndex();
				lock (m_objVirtualLinkIndexLock)
				{
					if (m_booVirtualLinkIndexDirty)
						continue;

					VirtualLinkOwnerIndexBucket bucket = m_vliVirtualLinkIndex.FindByOwnerKey(p_strOwnerKey);
					return bucket == null ? new IVirtualModLink[0] : bucket.ToArray();
				}
			}
		}

		private string GetDeploymentPathForTarget(ModDeploymentTarget p_mdtTarget)
		{
			return ModDeploymentTargetResolver.GetPhysicalPath(GameMode, p_mdtTarget);
		}

		private string ResolveVirtualSourcePath(IVirtualModLink p_vmlLink, ModDeploymentTarget p_mdtTarget)
		{
			if (p_vmlLink == null || string.IsNullOrWhiteSpace(p_vmlLink.RealModPath))
				return null;

			string virtualSource = Path.Combine(m_strVirtualActivatorPath, p_vmlLink.RealModPath);
			string linkSource = null;
			if (MultiHDMode)
			{
				try
				{
					if (!string.IsNullOrWhiteSpace(HDLinkFolder))
						linkSource = Path.Combine(HDLinkFolder, p_vmlLink.RealModPath);
				}
				catch
				{
					linkSource = null;
				}
			}

			string deployedPath = GetDeploymentPathForTarget(p_mdtTarget);
			string extension = Path.GetExtension(deployedPath);
			bool hardLinkRequired = GameMode.HardlinkRequiredFilesType(deployedPath) ||
				extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
				extension.Equals(".jar", StringComparison.OrdinalIgnoreCase);

			if (hardLinkRequired && MultiHDMode && !string.IsNullOrWhiteSpace(linkSource) && File.Exists(linkSource))
				return linkSource;
			if (File.Exists(virtualSource))
				return virtualSource;
			if (!string.IsNullOrWhiteSpace(linkSource) && File.Exists(linkSource))
				return linkSource;

			// Older inactive links used the archive name even when extraction staged under the Nexus file ID.
			// Resolve only within this exact native owner's existing storage; Collection verification still proves bytes.
			IMod mod = FindManagedMod(p_vmlLink.ModInfo);
			if (mod != null && !p_vmlLink.Active)
			{
				// Archive metadata can acquire a newer download ID without moving the installed payload.
				// The installed link retains the original ID and remains authoritative for its source.
				string legacySource = ResolveLegacyVirtualSourcePath(p_vmlLink, m_strVirtualActivatorPath);
				if (legacySource != null)
					return legacySource;
				if (MultiHDMode && !String.IsNullOrEmpty(HDLinkFolder))
				{
					legacySource = ResolveLegacyVirtualSourcePath(p_vmlLink, HDLinkFolder);
					if (legacySource != null)
						return legacySource;
				}

				string relative = GetRealFilePath(mod, p_vmlLink.VirtualModPath, m_strVirtualActivatorPath);
				if (!String.IsNullOrEmpty(relative))
					return Path.Combine(m_strVirtualActivatorPath, relative);
				if (MultiHDMode && !String.IsNullOrEmpty(HDLinkFolder))
				{
					relative = GetRealFilePath(mod, p_vmlLink.VirtualModPath, HDLinkFolder);
					if (!String.IsNullOrEmpty(relative)) return Path.Combine(HDLinkFolder, relative);
				}
			}

			return virtualSource;
		}

		/// <summary>
		/// Resolves an inactive legacy link within the original download's existing staging directory.
		/// </summary>
		private string ResolveLegacyVirtualSourcePath(IVirtualModLink p_vmlLink, string p_strSourceRoot)
		{
			string downloadId = p_vmlLink.ModInfo == null ? null : p_vmlLink.ModInfo.DownloadId;
			if (String.IsNullOrWhiteSpace(downloadId) || String.IsNullOrWhiteSpace(p_strSourceRoot) ||
				downloadId.Any(character => character < '0' || character > '9'))
				return null;

			string ownerRoot = Path.Combine(p_strSourceRoot, downloadId);
			string sourcePath = Path.Combine(ownerRoot, p_vmlLink.VirtualModPath);
			string relativePath;
			return TryGetPathRelativeToRoot(sourcePath, ownerRoot, out relativePath) && File.Exists(sourcePath)
				? sourcePath : null;
		}

		private void DeployVirtualSource(TxFileManager p_tfmFileManager, string p_strSourcePath, string p_strDeployedPath)
		{
			string extension = Path.GetExtension(p_strDeployedPath);
			if (!extension.StartsWith(".", StringComparison.Ordinal))
				extension = "." + extension;

			bool hardLinkRequired = GameMode.HardlinkRequiredFilesType(p_strDeployedPath) ||
				extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
				extension.Equals(".jar", StringComparison.OrdinalIgnoreCase);

			if (GameMode.RealFileRequired(extension))
			{
				p_tfmFileManager.Copy(p_strSourcePath, p_strDeployedPath, true);
				return;
			}

			if (hardLinkRequired)
			{
				if (!p_tfmFileManager.CreateHardLink(p_strDeployedPath, p_strSourcePath))
					p_tfmFileManager.Copy(p_strSourcePath, p_strDeployedPath, true);
				return;
			}

			if (DisableLinkCreation)
				throw new InvalidOperationException("Virtual link creation is disabled for the current game mode.");

			if (p_tfmFileManager.CreateFileLink(p_strDeployedPath, p_strSourcePath))
				return;

			throw new IOException(string.Format("Failed to create a Virtual link for '{0}' at '{1}'.", p_strSourcePath, p_strDeployedPath));
		}

		/// <summary>
		/// Finds the current topology enlistment without creating one for an ordinary legacy link operation.
		/// </summary>
		private VirtualDeploymentTransactionEnlistment GetExistingVirtualDeploymentEnlistment()
		{
			Transaction transaction = Transaction.Current;
			if (transaction == null)
				return null;
			lock (m_objDeploymentTransactionLock)
			{
				VirtualDeploymentTransactionEnlistment enlistment;
				return m_dicDeploymentTransactionEnlistments != null &&
					m_dicDeploymentTransactionEnlistments.TryGetValue(transaction.TransactionInformation.LocalIdentifier, out enlistment)
					? enlistment : null;
			}
		}

		private VirtualDeploymentTransactionEnlistment GetVirtualDeploymentEnlistment()
		{
			Transaction transaction = Transaction.Current;
			if (transaction == null)
				throw new InvalidOperationException("Coordinator-facing Virtual deployment mutations require an ambient transaction.");

			string transactionId = transaction.TransactionInformation.LocalIdentifier;
			lock (m_objDeploymentTransactionLock)
			{
				if (m_dicDeploymentTransactionEnlistments == null)
					m_dicDeploymentTransactionEnlistments = new Dictionary<string, VirtualDeploymentTransactionEnlistment>();

				VirtualDeploymentTransactionEnlistment enlistment;
				if (!m_dicDeploymentTransactionEnlistments.TryGetValue(transactionId, out enlistment))
				{
					enlistment = new VirtualDeploymentTransactionEnlistment(this, transaction, transactionId);
					m_dicDeploymentTransactionEnlistments.Add(transactionId, enlistment);
				}
				return enlistment;
			}
		}

		private void ReleaseVirtualDeploymentEnlistment(string p_strTransactionId)
		{
			lock (m_objDeploymentTransactionLock)
			{
				if (m_dicDeploymentTransactionEnlistments != null)
					m_dicDeploymentTransactionEnlistments.Remove(p_strTransactionId);
			}
		}

		/// <summary>
		/// Records that a committed deployment transaction has externally visible VMA changes to publish.
		/// </summary>
		private void MarkDeploymentPublicationPending()
		{
			lock (m_objDeploymentTransactionLock)
				m_booDeploymentPublicationPending = true;
		}

		/// <summary>
		/// Clears a deferred deployment publication when another final-state notification supersedes it.
		/// </summary>
		private void ClearDeploymentPublicationPending()
		{
			lock (m_objDeploymentTransactionLock)
				m_booDeploymentPublicationPending = false;
		}

		/// <inheritdoc />
		public void PublishPendingDeploymentChanges()
		{
			EventHandler handler;
			lock (m_objDeploymentTransactionLock)
			{
				if (!m_booDeploymentPublicationPending)
					return;

				m_booDeploymentPublicationPending = false;
				handler = ModActivationChanged;
			}

			try
			{
				if (handler != null)
					handler(null, EventArgs.Empty);
			}
			catch (Exception ex)
			{
				Trace.TraceError("Unable to publish committed Virtual deployment changes: {0}", ex);
			}
		}

		private sealed class VirtualDeploymentTransactionEnlistment : IEnlistmentNotification
		{
			private readonly VirtualModActivator m_vmaOwner;
			private readonly Transaction m_trnTransaction;
			private readonly string m_strTransactionId;
			private readonly List<VirtualLinkSnapshot> m_lstTouchedLinks = new List<VirtualLinkSnapshot>();
			private readonly Dictionary<IVirtualModLink, VirtualLinkSnapshot> m_dicTouchedLinks =
				new Dictionary<IVirtualModLink, VirtualLinkSnapshot>(ReferenceEqualityComparer<IVirtualModLink>.Instance);
			private readonly List<VirtualModInfoSnapshot> m_lstTouchedModInfos = new List<VirtualModInfoSnapshot>();
			private readonly Dictionary<IVirtualModInfo, VirtualModInfoSnapshot> m_dicTouchedModInfos =
				new Dictionary<IVirtualModInfo, VirtualModInfoSnapshot>(ReferenceEqualityComparer<IVirtualModInfo>.Instance);
			private readonly Dictionary<ModDeploymentTarget, string[]> m_dicInitialOwnerStacks = new Dictionary<ModDeploymentTarget, string[]>();
			private bool m_booDirty;
			private bool m_booPreparedDurably;
			private bool m_booPreparePersistenceAttempted;
			private string m_strRecoveryJournalPath;

			public VirtualDeploymentTransactionEnlistment(VirtualModActivator p_vmaOwner, Transaction p_trnTransaction, string p_strTransactionId)
			{
				m_vmaOwner = p_vmaOwner;
				m_trnTransaction = p_trnTransaction;
				m_strTransactionId = p_strTransactionId;
				m_trnTransaction.TransactionCompleted += TransactionCompleted;
				p_trnTransaction.EnlistVolatile(this, EnlistmentOptions.None);
			}

			/// <summary>
			/// Captures the pre-mutation state of one Virtual link and its deployment owner stack.
			/// </summary>
			public void Touch(IVirtualModLink p_vmlLink, ModDeploymentTarget p_mdtTarget, bool p_booWasPresent)
			{
				if (p_vmlLink == null)
					return;

				if (p_mdtTarget != null && !m_dicInitialOwnerStacks.ContainsKey(p_mdtTarget))
				{
					string[] ownerStack = m_vmaOwner.ModInstallLog.GetDeploymentOwnerKeys(p_mdtTarget).ToArray();
					m_dicInitialOwnerStacks.Add(p_mdtTarget, ownerStack);
					// Pure-Virtual target mutations need the same durable commit marker as promoted
					// mutations so a prepared VMA recovery journal can choose pre/post state after restart.
					m_vmaOwner.ModInstallLog.EnlistDeploymentRecoveryTransaction();
				}

				if (m_dicTouchedLinks.ContainsKey(p_vmlLink))
					return;

				var snapshot = new VirtualLinkSnapshot(
					p_vmlLink,
					new VirtualModLink(p_vmlLink),
					p_booWasPresent,
					p_mdtTarget);
				m_lstTouchedLinks.Add(snapshot);
				m_dicTouchedLinks.Add(p_vmlLink, snapshot);
			}

			/// <summary>
			/// Updates the transaction-local membership state after a coordinator link add/remove.
			/// </summary>
			public void SetLinkPresent(IVirtualModLink p_vmlLink, bool p_booPresent)
			{
				VirtualLinkSnapshot snapshot;
				if (p_vmlLink != null && m_dicTouchedLinks.TryGetValue(p_vmlLink, out snapshot))
					snapshot.IsPresent = p_booPresent;
			}

			public void MarkDirty()
			{
				m_booDirty = true;
			}

			public void TouchModInfo(IVirtualModInfo p_vmiModInfo, bool p_booWasPresent)
			{
				if (p_vmiModInfo == null || m_dicTouchedModInfos.ContainsKey(p_vmiModInfo))
					return;

				var snapshot = new VirtualModInfoSnapshot(p_vmiModInfo, p_booWasPresent);
				m_lstTouchedModInfos.Add(snapshot);
				m_dicTouchedModInfos.Add(p_vmiModInfo, snapshot);
			}

			/// <summary>
			/// Updates the transaction-local membership state after a coordinator mod-info add/remove.
			/// </summary>
			public void SetModInfoPresent(IVirtualModInfo p_vmiModInfo, bool p_booPresent)
			{
				VirtualModInfoSnapshot snapshot;
				if (p_vmiModInfo != null && m_dicTouchedModInfos.TryGetValue(p_vmiModInfo, out snapshot))
					snapshot.IsPresent = p_booPresent;
			}

			public void Commit(Enlistment p_enlEnlistment)
			{
				try
				{
					if (m_booDirty && !m_booPreparedDurably && !m_vmaOwner.SaveList(false))
						Trace.TraceError("Unable to persist pure-Virtual VMA state during transaction commit.");
				}
				finally
				{
					// The recovery journal is finalized only after the transaction reaches its
					// terminal status, when the durable InstallLog outcome is known.
					Cleanup();
					p_enlEnlistment.Done();
				}
			}

			public void InDoubt(Enlistment p_enlEnlistment)
			{
				Rollback(p_enlEnlistment);
			}

			/// <summary>
			/// Finalizes or reconciles the VMA recovery journal once the transaction reaches a terminal state.
			/// </summary>
			private void TransactionCompleted(object p_objSender, EventArgs p_eaEventArgs)
			{
				m_trnTransaction.TransactionCompleted -= TransactionCompleted;
				if (m_trnTransaction.TransactionInformation.Status == TransactionStatus.Committed && m_booDirty)
				m_vmaOwner.MarkDeploymentPublicationPending();

				if (String.IsNullOrWhiteSpace(m_strRecoveryJournalPath) || !File.Exists(m_strRecoveryJournalPath))
					return;

				try
				{
					if (m_trnTransaction.TransactionInformation.Status == TransactionStatus.Committed)
						m_vmaOwner.DeleteVirtualDeploymentRecoveryJournal(m_strRecoveryJournalPath);
					else if (m_trnTransaction.TransactionInformation.Status == TransactionStatus.Aborted)
						m_vmaOwner.RecoverVirtualDeploymentTransaction(m_strRecoveryJournalPath);
				}
				catch (Exception ex)
				{
					Trace.TraceError("Unable to finalize VMA deployment recovery journal '{0}': {1}", m_strRecoveryJournalPath, ex);
				}
			}

			public void Prepare(PreparingEnlistment p_prePreparingEnlistment)
			{
				if (!m_booDirty || !HasDeploymentRecoveryBoundary())
				{
					p_prePreparingEnlistment.Prepared();
					return;
				}

				try
				{
					m_strRecoveryJournalPath = m_vmaOwner.WriteVirtualDeploymentRecoveryJournal(
						m_strTransactionId, m_lstTouchedLinks, m_lstTouchedModInfos, m_dicInitialOwnerStacks);
					m_booPreparePersistenceAttempted = true;
					if (!m_vmaOwner.SaveList(false))
						throw new IOException("VMA persistence did not report a successful write during transaction prepare.");
					m_booPreparedDurably = true;
					p_prePreparingEnlistment.Prepared();
				}
				catch (Exception ex)
				{
					Trace.TraceError("Unable to persist crash-recoverable VMA state during transaction prepare: {0}", ex);
					p_prePreparingEnlistment.ForceRollback();
				}
			}

			/// <summary>
			/// Returns whether this transaction touched a concrete deployment target whose VMA state must be crash-recoverable.
			/// </summary>
			private bool HasDeploymentRecoveryBoundary()
			{
				return m_dicInitialOwnerStacks.Count > 0;
			}

			public void Rollback(Enlistment p_enlEnlistment)
			{
				try
				{
					for (int i = m_lstTouchedLinks.Count - 1; i >= 0; i--)
						RestoreSnapshot(m_lstTouchedLinks[i]);

					for (int i = m_lstTouchedModInfos.Count - 1; i >= 0; i--)
						RestoreModInfoSnapshot(m_lstTouchedModInfos[i]);

					if (m_lstTouchedModInfos.Count > 0)
						m_vmaOwner.MarkVirtualModInfoLookupDirty();

					if (m_booPreparePersistenceAttempted)
					{
						if (!m_vmaOwner.SaveList(false))
							throw new IOException("Unable to persist compensated VMA state during transaction rollback.");
						m_vmaOwner.DeleteVirtualDeploymentRecoveryJournal(m_strRecoveryJournalPath);
					}
				}
				finally
				{
					Cleanup();
					p_enlEnlistment.Done();
				}
			}

			private void RestoreModInfoSnapshot(VirtualModInfoSnapshot p_vmsSnapshot)
			{
				if (p_vmsSnapshot.WasPresent)
				{
					if (!p_vmsSnapshot.IsPresent)
						m_vmaOwner.AddVirtualModInfo(p_vmsSnapshot.ModInfo);
				}
				else if (p_vmsSnapshot.IsPresent)
				{
					m_vmaOwner.m_tslVirtualModInfo.RemoveAll(x => ReferenceEquals(x, p_vmsSnapshot.ModInfo));
				}
			}

			private void RestoreSnapshot(VirtualLinkSnapshot p_vlsSnapshot)
			{
				if (!p_vlsSnapshot.WasPresent)
				{
					if (p_vlsSnapshot.IsPresent)
						m_vmaOwner.RemoveVirtualLink(p_vlsSnapshot.Link);
					return;
				}

				bool reindex = p_vlsSnapshot.IsPresent && RequiresReindex(p_vlsSnapshot);
				if (reindex)
				{
					m_vmaOwner.RemoveVirtualLink(p_vlsSnapshot.Link, m_vmaOwner.FindManagedMod(p_vlsSnapshot.Link.ModInfo));
					p_vlsSnapshot.IsPresent = false;
				}

				p_vlsSnapshot.Link.VirtualModPath = p_vlsSnapshot.State.VirtualModPath;
				p_vlsSnapshot.Link.RealModPath = p_vlsSnapshot.State.RealModPath;
				p_vlsSnapshot.Link.Priority = p_vlsSnapshot.State.Priority;
				p_vlsSnapshot.Link.Active = p_vlsSnapshot.State.Active;
				p_vlsSnapshot.Link.ModInfo = p_vlsSnapshot.State.ModInfo;
				p_vlsSnapshot.Link.InstallRoot = p_vlsSnapshot.State.InstallRoot;

				if (!p_vlsSnapshot.IsPresent)
				{
					m_vmaOwner.AddVirtualLink(p_vlsSnapshot.Link, m_vmaOwner.FindManagedMod(p_vlsSnapshot.State.ModInfo));
					p_vlsSnapshot.IsPresent = true;
				}
			}

			/// <summary>
			/// Returns whether restoring the snapshot changes a value used by the Virtual-link indexes.
			/// </summary>
			private static bool RequiresReindex(VirtualLinkSnapshot p_vlsSnapshot)
			{
				return !String.Equals(p_vlsSnapshot.Link.VirtualModPath, p_vlsSnapshot.State.VirtualModPath, StringComparison.OrdinalIgnoreCase) ||
					!String.Equals(p_vlsSnapshot.Link.RealModPath, p_vlsSnapshot.State.RealModPath, StringComparison.OrdinalIgnoreCase) ||
					!ReferenceEquals(p_vlsSnapshot.Link.ModInfo, p_vlsSnapshot.State.ModInfo) ||
					p_vlsSnapshot.Link.InstallRoot != p_vlsSnapshot.State.InstallRoot;
			}

			private void Cleanup()
			{
				m_lstTouchedLinks.Clear();
				m_dicTouchedLinks.Clear();
				m_lstTouchedModInfos.Clear();
				m_dicTouchedModInfos.Clear();
				m_dicInitialOwnerStacks.Clear();
				m_vmaOwner.ReleaseVirtualDeploymentEnlistment(m_strTransactionId);
			}
		}

		private sealed class VirtualModInfoSnapshot
		{
			public VirtualModInfoSnapshot(IVirtualModInfo p_vmiModInfo, bool p_booWasPresent)
			{
				ModInfo = p_vmiModInfo;
				State = p_vmiModInfo == null ? null : new VirtualModInfo(
					p_vmiModInfo.ModId, p_vmiModInfo.DownloadId, p_vmiModInfo.UpdatedDownloadId,
					p_vmiModInfo.ModName, p_vmiModInfo.ModFileName, p_vmiModInfo.NewFileName,
					p_vmiModInfo.ModFilePath, p_vmiModInfo.FileVersion);
				WasPresent = p_booWasPresent;
				IsPresent = p_booWasPresent;
			}

			public IVirtualModInfo ModInfo { get; private set; }
			public IVirtualModInfo State { get; private set; }
			public bool WasPresent { get; private set; }
			public bool IsPresent { get; set; }
		}

		private sealed class VirtualLinkSnapshot
		{
			/// <summary>
			/// Captures one Virtual-link state for rollback and crash recovery.
			/// </summary>
			public VirtualLinkSnapshot(IVirtualModLink p_vmlLink, VirtualModLink p_vmlState, bool p_booWasPresent, ModDeploymentTarget p_mdtTarget)
			{
				Link = p_vmlLink;
				State = p_vmlState;
				WasPresent = p_booWasPresent;
				IsPresent = p_booWasPresent;
				Target = p_mdtTarget;
			}

			public IVirtualModLink Link { get; private set; }
			public VirtualModLink State { get; private set; }
			public bool WasPresent { get; private set; }
			public bool IsPresent { get; set; }
			public ModDeploymentTarget Target { get; private set; }
		}
	}
}
