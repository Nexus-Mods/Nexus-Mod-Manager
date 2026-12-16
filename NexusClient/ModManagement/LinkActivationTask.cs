namespace Nexus.Client.ModManagement
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.IO;
    using System.Linq;
    using BackgroundTasks;
    using ChinhDo.Transactions;

    using Nexus.Transactions;

    using Nexus.Client.Mods;
    using Nexus.Client.PluginManagement;
    using Nexus.Client.UI;
    using Nexus.Client.Util;
    using Nexus.Client.Util.Localization;

    public class LinkActivationTask : ThreadedBackgroundTask
	{
		#region Properties

		/// <summary>
		/// Gets the current PluginManager.
		/// </summary>
		/// <value>The current PluginManager.</value>
		protected IPluginManager PluginManager { get; }

		/// <summary>
		/// Gets the current VirtualModActivator.
		/// </summary>
		/// <value>The current VirtualModActivator.</value>
		protected IVirtualModActivator VirtualModActivator { get; }

        protected IVirtualDeploymentService VirtualDeploymentService { get; }

        protected IModDeploymentManager DeploymentManager { get; }

		protected ConfirmActionMethod ConfirmActionMethod { get; }

		protected bool MultiHDMode => VirtualModActivator.MultiHDMode;

        protected IMod Mod { get; }

        protected ModInstallRoot InstallRoot { get; }

		public bool Disabling { get; }

		/// <summary>Gets whether reactivation stopped because the mod's staged files were missing.</summary>
		internal bool MissingStagedFiles { get; private set; }

		#endregion

		private readonly HashSet<string> m_hstDeployedPluginPaths =
			new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		private readonly string _activatingFileFormat;
		private readonly string _disablingFileFormat;
		private readonly string _activatingOverallFormat;
		private readonly string _disablingOverallFormat;
		private readonly string _activatingText;
		private readonly string _disablingText;
		private readonly string _updatingPluginStateText;

		private void UpdateActivationProgress(VirtualDeploymentProgress progress)
		{
			if (progress.IsStarting)
			{
				if (progress.FileCount <= 1000)
				{
					ItemProgressMaximum = progress.FileCount;
					ItemProgressStepSize = 1;
				}
				else
				{
					ItemProgressMaximum = 1000;
				}
				return;
			}

			ItemMessage = String.Format(_activatingFileFormat, progress.CurrentFilePath);
			if (ItemProgress >= ItemProgressMaximum)
				return;

			if (progress.FileCount > 1000)
			{
				double ratio = 1000 / progress.FileCount;
				ItemProgress = (int)Math.Floor(progress.ProcessedFileCount * ratio);
			}
			else
			{
				StepItemProgress();
			}
		}
		private bool HandleLinkedFile(string filePath)
		{
			if (PluginManager == null || !PluginManager.IsActivatiblePluginFile(filePath))
				return false;

			m_hstDeployedPluginPaths.Add(filePath);
			return true;
		}

		/// <summary>
		/// Completes activation after deployment and plugin collection have finished.
		/// </summary>
		private void CompleteActivationAfterDeployment(VirtualDeploymentResult deploymentResult)
		{
			if (PluginManager != null && m_hstDeployedPluginPaths.Count > 0)
			{
				ItemMessage = _updatingPluginStateText;
				PluginManager.IntegrateDeployedPlugins(m_hstDeployedPluginPaths.ToList());
			}

			if (deploymentResult.FileCount > 0)
				VirtualModActivator.FinalizeModActivation(Mod);
		}
		#region Constructors

		/// <summary>
		/// A simple constructor that initializes the object with its dependencies.
		/// </summary>
		/// <param name="pluginManager">The current <see cref="IPluginManager"/>.</param>
		/// <param name="virtualModActivator">The <see cref="IVirtualModActivator"/></param>
		/// <param name="virtualDeploymentService">The virtual deployment service.</param>
		/// <param name="mod">The mod.</param>
		/// <param name="disable">Whether or not we're disabling the given mod.</param>
		/// <param name="confirmActionMethod">The delegate to call to confirm an action.</param>
		/// <param name="deploymentManager">The method-neutral deployment coordinator, when available.</param>
		public LinkActivationTask(IPluginManager pluginManager, IVirtualModActivator virtualModActivator, IVirtualDeploymentService virtualDeploymentService, IMod mod, bool disable, ConfirmActionMethod confirmActionMethod, ModInstallRoot installRoot, IModDeploymentManager deploymentManager = null)
		{
			PluginManager = pluginManager;
			VirtualModActivator = virtualModActivator;
            VirtualDeploymentService = virtualDeploymentService;
            DeploymentManager = deploymentManager;
			Mod = mod;
            InstallRoot = installRoot;
			Disabling = disable;
			ConfirmActionMethod = confirmActionMethod;
			_activatingFileFormat = LanguageManager.GetFormat("Tasks.ModLinks.ActivatingFile", "Activating: {0}");
			_disablingFileFormat = LanguageManager.GetFormat("Tasks.ModLinks.DisablingFile", "Disabling: {0}");
			_activatingOverallFormat = LanguageManager.GetFormat("Tasks.ModLinks.ActivatingOverall", "Activating Mod Links: {0}");
			_disablingOverallFormat = LanguageManager.GetFormat("Tasks.ModLinks.DisablingOverall", "Disabling Mod Links: {0}");
			_activatingText = LanguageManager.Get("Tasks.ModLinks.Activating", "Activating...");
			_disablingText = LanguageManager.Get("Tasks.ModLinks.Disabling", "Disabling...");
			_updatingPluginStateText = LanguageManager.Get("Tasks.ModLinks.UpdatingPluginState", "Updating plugin state...");
		}

		#endregion

        /// <summary>
        /// Disables a Virtual mod through the transactional coordinator, including legacy overwrite restoration.
        /// </summary>
        private bool DisableVirtualMod()
        {
            if (Mod == null || DeploymentManager == null)
                return false;

            ItemProgressMaximum = 1;
            ItemProgressStepSize = 1;

            IReadOnlyCollection<string> absentPaths;
            try
            {
                using (TransactionScope transaction = new TransactionScope())
                {
                    ModDeploymentManager deploymentManager = DeploymentManager as ModDeploymentManager;
                    absentPaths = deploymentManager == null
                        ? DeploymentManager.UninstallMixedMod(Mod, new TxFileManager())
                        : deploymentManager.UninstallMixedMod(Mod, new TxFileManager(), UpdatePromotedDisableProgress, IsPromotedDisableCancellationRequested);
                    if (Status == TaskStatus.Cancelling)
                        return true;
                    transaction.Complete();
                }
            }
            catch (OperationCanceledException) when (Status == TaskStatus.Cancelling || Status == TaskStatus.Cancelled)
            {
                return true;
            }

            if (PluginManager != null && absentPaths.Count > 0)
            {
                List<string> removedPlugins = absentPaths
                    .Where(PluginManager.IsPluginRegistered)
                    .ToList();
                if (removedPlugins.Count > 0)
                    PluginManager.RemovePlugins(removedPlugins);
            }

            ItemProgress = ItemProgressMaximum;
            VirtualModActivator.FinalizeModDeactivation(Mod);
            return true;
        }

        /// <summary>
        /// Updates promoted-target disable progress without changing the existing 1000-step UI cap.
        /// </summary>
        private void UpdatePromotedDisableProgress(ModDeploymentTarget p_mdtTarget, int p_intProcessed, int p_intTotal)
        {
            int progressMaximum = Math.Max(1, Math.Min(1000, p_intTotal));
            ItemProgressMaximum = progressMaximum;
            if (p_mdtTarget != null)
                ItemMessage = String.Format(_disablingFileFormat, p_mdtTarget.RelativePath);

            if (p_intTotal <= 1000)
                ItemProgress = Math.Min(p_intProcessed, progressMaximum);
            else
                ItemProgress = Math.Min(progressMaximum, (int)Math.Floor(p_intProcessed * (1000d / p_intTotal)));
        }

        /// <summary>
        /// Gets whether cancellation was requested while disabling promoted targets.
        /// </summary>
        private bool IsPromotedDisableCancellationRequested()
        {
            return Status == TaskStatus.Cancelling || Status == TaskStatus.Cancelled;
        }

		/// <summary>
		/// Starts the update.
		/// </summary>
		/// <param name="confirmActionMethod">The delegate to call to confirm an action.</param>
		public void Update(ConfirmActionMethod confirmActionMethod)
		{
			Start(confirmActionMethod);
		}

		/// <summary>
		/// Resumes the task.
		/// </summary>
		/// <exception cref="InvalidOperationException">Thrown if the task is not paused.</exception>
		public override void Resume()
		{
			Update(ConfirmActionMethod);
		}

		/// <summary>
		/// The method that is called to start the background task.
		/// </summary>
		/// <param name="args">Arguments to for the task execution.</param>
		/// <returns>Always <c>null</c>.</returns>
		protected override object DoWork(object[] args)
		{
			try
			{
				return ChangeModActivation();
			}
			catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
			{
				TraceUtil.TraceException(error);
				OverallMessage = LanguageManager.Format("Tasks.ModLinks.Failed", "LinkActivationTask failed: {0}", error.Message);
				const int sharingViolation = 32;
				const int sharingViolationHResult = unchecked((int)0x80070020);
				if (error.HResult == sharingViolationHResult ||
					(error.InnerException is Win32Exception nativeError && nativeError.NativeErrorCode == sharingViolation))
				{
					OverallMessage = LanguageManager.Format("Tasks.ModLinks.FileInUse",
						"A file is in use by another program. Close the program using it, then retry.{0}{1}", Environment.NewLine, error.Message);
				}
				Status = TaskStatus.Error;
				return null;
			}
		}

		/// <summary>Changes deployment state while leaving expected filesystem failures to the task boundary.</summary>
		private object ChangeModActivation()
		{
            MissingStagedFiles = false;
            var lotsOfLinks = false;
			var intProgress = 0;
			double dblRatio = 0;

			OverallMessage = String.Format(Disabling ? _disablingOverallFormat : _activatingOverallFormat, Mod.ModName);
			ItemMessage = Disabling ? _disablingText : _activatingText;
			OverallProgress = 0;
			OverallProgressStepSize = 1;
			OverallProgressMaximum = 1;
			ShowItemProgress = true;
			ItemProgress = 0;

			if (!Disabling)
			{
				m_hstDeployedPluginPaths.Clear();

				VirtualDeploymentOptions deploymentOptions = new VirtualDeploymentOptions
				{
					LinkedFileHandler = HandleLinkedFile,
					Progress = UpdateActivationProgress,
                    InstallRoot = InstallRoot,
				};
				VirtualDeploymentResult deploymentResult = VirtualDeploymentService.ActivateModLinks(Mod, deploymentOptions);

				if (deploymentResult.Failure != null)
				{
					VirtualModActivator.PublishPendingDeploymentChanges();
					TraceUtil.TraceException(deploymentResult.Failure);
					MissingStagedFiles = deploymentResult.MissingStagedFiles;
					OverallMessage = MissingStagedFiles
						? LanguageManager.Format("Tasks.ModLinks.MissingStagedFiles",
							"NMM could not find the VirtualInstall files for '{0}'. Uninstall and reinstall the mod to restore the missing files.", Mod.ModName)
						: LanguageManager.Format("Tasks.ModLinks.Failed", "LinkActivationTask failed: {0}", deploymentResult.Failure.Message);
					Status = TaskStatus.Error;
					return null;
				}

				CompleteActivationAfterDeployment(deploymentResult);
			}
			else
			{
				if (Mod != null && !DisableVirtualMod())
				{
					var ivlLinks = VirtualModActivator.VirtualLinks
                        .Where(x => x.ModInfo != null && string.Equals(x.ModInfo.ModFileName, Path.GetFileName(Mod.Filename), StringComparison.OrdinalIgnoreCase))
                        .ToList();
					
                    if (ivlLinks.Count > 0)
					{
						if (ivlLinks.Count <= 1000)
						{
							ItemProgressMaximum = ivlLinks.Count;
							ItemProgressStepSize = 1;
						}
						else
						{
							ItemProgressMaximum = 1000;
							lotsOfLinks = true;
							dblRatio = 1000 / ivlLinks.Count;
						}

						foreach (var link in ivlLinks)
						{
							ItemMessage = String.Format(Disabling ? _disablingFileFormat : _activatingFileFormat, link.VirtualModPath);
							VirtualModActivator.RemoveFileLink(link, Mod);

							if (ItemProgress < ItemProgressMaximum)
							{
								if (lotsOfLinks)
                                {
                                    ItemProgress = (int)Math.Floor(++intProgress * dblRatio);
                                }
                                else
                                {
                                    StepItemProgress();
                                }
                            }
						}
					}

					VirtualModActivator.FinalizeModDeactivation(Mod);
				}
			}


			if (OverallProgress < OverallProgressMaximum)
            {
                StepOverallProgress();
            }

            return null;
		}
	}
}
