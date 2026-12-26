using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Nexus.Client.BackgroundTasks;
using Nexus.Client.Games;
using Nexus.Client.ModManagement;
using Nexus.Client.Mods;
using Nexus.Client.UI;
using Nexus.Client.Util;
using Nexus.Client.Util.Collections;
using Nexus.Client.ModManagement.InstallationLog;
using Nexus.Client.ModManagement.Scripting;
using ChinhDo.Transactions;
using Nexus.Client.Util.Localization;

namespace Nexus.Client.ModManagement
{
	public class DeactivateMultipleModsTask : ThreadedBackgroundTask
	{
		/// <summary>
		/// Gets the current ModManager.
		/// </summary>
		/// <value>The current ModManager.</value>
		protected VirtualModActivator VirtualModActivator { get; private set; }

		private IInstallLog m_iilInstallLog = null;
		private ModInstallerFactory m_mifModInstallerFactory = null;
		private ReadOnlyObservableList<IMod> m_rolModList = null;
		private string m_strLogPath = String.Empty;
		private bool m_booFilesOnly = false;
		private ModManager m_mmgModManager = null;
		bool m_booCancel = false;
		internal string FailureSummary { get; private set; }

		#region Constructors

		/// <summary>
		/// A simple constructor that initializes the object with its dependencies.
		/// </summary>
		public DeactivateMultipleModsTask(ReadOnlyObservableList<IMod> p_rolModList, IInstallLog p_iilInstallLog, ModInstallerFactory p_mifModInstallerFactory, VirtualModActivator p_vmaVirtualModActivator, string p_strScriptedLogPath, bool p_booFilesOnly)
			: this(p_rolModList, p_iilInstallLog, p_mifModInstallerFactory, p_vmaVirtualModActivator, p_strScriptedLogPath, p_booFilesOnly, null)
		{
		}

		/// <summary>
		/// Initializes the task with optional Collection drift tracking for ordinary user deactivation.
		/// </summary>
		public DeactivateMultipleModsTask(ReadOnlyObservableList<IMod> p_rolModList, IInstallLog p_iilInstallLog, ModInstallerFactory p_mifModInstallerFactory, VirtualModActivator p_vmaVirtualModActivator, string p_strScriptedLogPath, bool p_booFilesOnly, ModManager p_mmgModManager)
		{
			m_iilInstallLog = p_iilInstallLog;
			m_mifModInstallerFactory = p_mifModInstallerFactory;
			m_rolModList = p_rolModList;
			VirtualModActivator = p_vmaVirtualModActivator;
			m_strLogPath = p_strScriptedLogPath;
			m_booFilesOnly = p_booFilesOnly;
			m_mmgModManager = p_mmgModManager;
		}

		#endregion

		#region Event Raising

		/// <summary>
		/// Raises the <see cref="IBackgroundTask.TaskEnded"/> event.
		/// </summary>
		/// <param name="e">A <see cref="TaskEndedEventArgs"/> describing the event arguments.</param>
		protected override void OnTaskEnded(TaskEndedEventArgs e)
		{
			base.OnTaskEnded(e);
		}
		#endregion

		/// <summary>
		/// Starts the update.
		/// </summary>
		/// <param name="p_camConfirm">The delegate to call to confirm an action.</param>
		public void Update(ConfirmActionMethod p_camConfirm)
		{
			Start(p_camConfirm);
		}

		/// <summary>
		/// Cancels the update.
		/// </summary>
		public override void Cancel()
		{
			base.Cancel();
			m_booCancel = true;
		}

		/// <summary>
		/// The method that is called to start the backgound task.
		/// </summary>
		/// <param name="args">Arguments to for the task execution.</param>
		/// <returns>Always <c>null</c>.</returns>
		protected override object DoWork(object[] args)
		{
			var mods = new List<IMod>();
			foreach (IMod mod in m_rolModList)
				mods.Add(mod);
			OverallMessage = LanguageManager.Get("Tasks.Mods.UninstallingAllActive", "Uninstalling all the active mods...");
			OverallProgress = 0;
			OverallProgressStepSize = 1;
			OverallProgressMaximum = mods.Count;
			ShowItemProgress = true;
			ItemProgressStepSize = 1;
			ItemProgressMaximum = 4;

			ConfirmActionMethod camConfirm = (ConfirmActionMethod)args[0];
			string uninstallingFormat = LanguageManager.GetFormat("Tasks.Mods.UninstallingMod", "Uninstalling: {0}");
			string setupFormat = LanguageManager.GetFormat("Tasks.Mods.SettingUpUninstall", "Setting up uninstall: {0}");
			string removingLogsFormat = LanguageManager.GetFormat("Tasks.Mods.RemovingXmlLogs", "Removing XML logs: {0}");

			foreach (IMod modMod in mods)
			{
				OverallMessage = String.Format(uninstallingFormat, modMod.ModName);
				ItemProgress = 0;

				if (ItemProgress < ItemProgressMaximum)
				{
					ItemMessage = String.Format(setupFormat, modMod.ModName);
					StepItemProgress();
				}
				
				CollectionManagement.CollectionManualMutationCapture driftCapture = m_mmgModManager == null ? null :
					m_mmgModManager.BeginManualCollectionMutation(modMod, CollectionManagement.CollectionManualMutationKind.Deactivate);
				ModUninstaller munUninstaller = m_mifModInstallerFactory.CreateUninstaller(modMod, m_rolModList);
				munUninstaller.DisableVirtualFilesOnly = m_booFilesOnly;
				munUninstaller.Install();

				if (ItemProgress < ItemProgressMaximum)
				{
					ItemMessage = String.Format(uninstallingFormat, modMod.ModName);
					StepItemProgress();
				}
				
				TaskSetWaiter.Wait(munUninstaller);
				if (!munUninstaller.Succeeded)
				{
					if (m_mmgModManager != null)
						m_mmgModManager.RecordAmbiguousManualCollectionMutation(driftCapture, null);
					ItemMessage = munUninstaller.CompletionMessage;
					FailureSummary = LanguageManager.Format("Mods.UninstallAll.Stopped.Message",
						"Uninstall stopped at {0}. Completed {1} of {2} selected mods.", modMod.ModName, OverallProgress, mods.Count);
					Status = TaskStatus.Error;
					System.Diagnostics.Trace.TraceError("Bulk uninstall stopped at '{0}' ({1}): {2}",
						modMod.ModName, modMod.Filename, munUninstaller.CompletionMessage);
					return false;
				}

				if (m_mmgModManager != null)
					m_mmgModManager.CompleteManualCollectionMutation(driftCapture, null);

				if (ItemProgress < ItemProgressMaximum)
				{
					ItemMessage = String.Format(removingLogsFormat, modMod.ModName);
					StepItemProgress();
				}

				if (OverallProgress < OverallProgressMaximum)
					StepOverallProgress();

				if (m_booCancel)
					return false;
			}
			return null;
		}

		/// <summary>
		/// If the mod is scripted, deletes the XMLInstalledFiles file inside the InstallInfo\Scripted folder.
		/// </summary>
		private void DeleteXMLInstalledFile(IMod p_modMod)
		{
			string strInstallFilesPath = Path.Combine(m_strLogPath, "Scripted", Path.GetFileNameWithoutExtension(p_modMod.Filename)) + ".xml";
			ScriptedFileSelectionCache.DeleteArtifacts(strInstallFilesPath);
		}
	}
}
