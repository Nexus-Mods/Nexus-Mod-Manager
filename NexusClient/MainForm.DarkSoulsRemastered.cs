using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using Nexus.Client.BackgroundTasks;
using Nexus.Client.Commands;
using Nexus.Client.Games.DataDriven;
using Nexus.Client.Util;

namespace Nexus.Client
{
	public partial class MainForm
	{
		private bool IsDarkSoulsRemastered => ViewModel?.GameMode is DataDrivenDarkSoulsRemasteredGameMode;

		/// <summary>Shows TPUP setup and repack work through a single modal entry point.</summary>
		private void ShowDarkSoulsTextureTools(bool repack)
		{
			if (!IsDarkSoulsRemastered)
				return;
			using (var dialog = new DarkSoulsRemasteredToolsDialog(ViewModel, repack))
			{
				dialog.ShowDialog(this);
				if (dialog.Applied)
				{
					_darkSoulsTexturesPending = false;
					_darkSoulsTextureRevision++;
					_darkSoulsRepack.Caption = L("DarkSoulsRemastered.UI.Repack", "Repack textures…");
				}
				if (dialog.SelectedArchives != null)
					ViewModel.ModManagerVM.ActivateMods(dialog.SelectedArchives);
			}
			BindSupportedToolsCommands();
		}

		private bool _darkSoulsTexturesPending;
		private bool _darkSoulsToolOffered;
		private int _darkSoulsTextureRevision;

		/// <summary>Checks pending inputs on startup so the last confirmed state survives a restart.</summary>
		private async void RefreshDarkSoulsTextureStatus()
		{
			int revision = _darkSoulsTextureRevision;
			var operation = new DarkSoulsRemasteredRepack(
				(DataDrivenDarkSoulsRemasteredGameMode)ViewModel.GameMode, ViewModel.ModManager);
			bool pending;
			try
			{
				pending = await Task.Run(operation.HasPendingTextures);
			}
			catch (Exception error)
			{
				Trace.TraceWarning("Could not read the Dark Souls Remastered texture status: {0}", error.Message);
				pending = true;
			}
			if (!IsDisposed && IsDarkSoulsRemastered && revision == _darkSoulsTextureRevision && pending)
				MarkDarkSoulsTexturesPending();
		}

		/// <summary>Observes the Virtual enable/disable path, which uses the deployment task instead of the installer.</summary>
		private void DarkSoulsVirtualActivationStarted(object sender, EventArgs<IBackgroundTask> e)
		{
			IBackgroundTask task = e.Argument;
			if (task == null)
				return;
			int handled = 0;
			EventHandler<TaskEndedEventArgs> completed = null;
			completed = (source, result) =>
			{
				if (System.Threading.Interlocked.Exchange(ref handled, 1) != 0)
					return;
				task.TaskEnded -= completed;
				if (task.Status == BackgroundTasks.TaskStatus.Complete && !IsDisposed)
					MarkDarkSoulsTexturesPending();
			};
			task.TaskEnded += completed;
			if (!task.IsActive && task.Status != BackgroundTasks.TaskStatus.Queued)
				completed(task, null);
		}

		/// <summary>Offers to apply pending textures before using the selected game launch command.</summary>
		private void LaunchDarkSoulsRemastered(Command launch)
		{
			if (_darkSoulsTexturesPending)
			{
				DialogResult choice = XtraMessageBox.Show(this,
					L("DarkSoulsRemastered.UI.LaunchPending", "The game may still have the previous texture set. Open Repack textures before launching?"),
					L("DarkSoulsRemastered.UI.Title", "Dark Souls Remastered textures"), MessageBoxButtons.YesNoCancel,
					MessageBoxIcon.Question);
				if (choice == DialogResult.Yes)
					ShowDarkSoulsTextureTools(true);
				if (choice != DialogResult.No)
					return;
			}
			launch.Execute();
		}

		/// <summary>Updates the toolbar after a native activation or a committed profile switch.</summary>
		private void MarkDarkSoulsTexturesPending()
		{
			if (IsDisposed || Disposing)
				return;
			if (InvokeRequired)
			{
				BeginInvoke((Action)MarkDarkSoulsTexturesPending);
				return;
			}
			_darkSoulsTexturesPending = true;
			_darkSoulsTextureRevision++;
			_darkSoulsRepack.Caption = L("DarkSoulsRemastered.UI.Pending", "Repack needed…");
			if (_darkSoulsToolOffered || ViewModel.IsInstalling || ViewModel.ModManager.ActiveMods.Count == 0)
				return;
			var tool = new DarkSoulsRemasteredTool(ViewModel.ModRepository, ViewModel.EnvironmentInfo.Settings,
				ViewModel.GameMode.GameModeEnvironmentInfo.ExecutablePath);
			if (tool.DirectoryPath != null)
				return;
			_darkSoulsToolOffered = true;
			BeginInvoke((Action)(() =>
			{
				if (IsDarkSoulsRemastered && !ViewModel.IsInstalling &&
					XtraMessageBox.Show(this, L("DarkSoulsRemastered.UI.Offer", "Texture packs are staged. Set up TPUP now to apply them to the game?"),
						L("DarkSoulsRemastered.UI.Title", "Dark Souls Remastered textures"), MessageBoxButtons.YesNo,
						MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
					ShowDarkSoulsTextureTools(false);
			}));
		}
	}
}
