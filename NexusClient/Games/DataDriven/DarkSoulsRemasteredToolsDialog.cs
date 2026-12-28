using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.XtraEditors;
using Nexus.Client.CollectionManagement;
using Nexus.Client.ModRepositories;
using Nexus.Client.Mods;
using Nexus.Client.OnlineServices.NexusMods.V1;
using Nexus.Client.UI;
using Nexus.Client.Util.Localization;

namespace Nexus.Client.Games.DataDriven
{
	/// <summary>Guides tool setup and keeps the owner window modal while the stock tool can change game files.</summary>
	internal sealed class DarkSoulsRemasteredToolsDialog : XtraForm
	{
		private readonly MainFormVM _view;
		private readonly DarkSoulsRemasteredTool _tool;
		private readonly SimpleButton _download;
		private readonly SimpleButton _repack;
		private readonly SimpleButton _import;
		private readonly SimpleButton _locate;
		private readonly SimpleButton _copyToGameDrive;
		private readonly SimpleButton _close;
		private readonly LabelControl _status;
		private readonly CancellationTokenSource _cancellation = new CancellationTokenSource();
		private bool _busy;
		private bool _canCancel;
		internal bool Applied { get; private set; }
		internal List<IMod> SelectedArchives { get; private set; }

		/// <summary>Creates a themed modal tool window for the current Dark Souls Remastered session.</summary>
		public DarkSoulsRemasteredToolsDialog(MainFormVM view, bool startRepack)
		{
			_view = view;
			_tool = new DarkSoulsRemasteredTool(view.ModRepository, view.EnvironmentInfo.Settings,
				view.GameMode.GameModeEnvironmentInfo.ExecutablePath);
			Text = L("Title", "Dark Souls Remastered textures");
			StartPosition = FormStartPosition.CenterParent;
			MinimizeBox = false;
			MaximizeBox = false;
			ShowInTaskbar = false;
			AutoSize = true;
			AutoSizeMode = AutoSizeMode.GrowAndShrink;

			var layout = new FlowLayoutPanel
			{
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				Padding = new Padding(12),
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false
			};
			Controls.Add(layout);
			_status = new LabelControl { AutoSizeMode = LabelAutoSizeMode.Vertical, Width = 480 };
			layout.Controls.Add(_status);
			var tools = new FlowLayoutPanel { AutoSize = true };
			layout.Controls.Add(tools);
			_download = AddButton(tools, L("Download", "Download and install TPUP"), NmmIconAction.InstallEnable, Download);
			_import = AddButton(tools, L("Import", "Import TPUP ZIP…"), NmmIconAction.ImportFromFile, Import);
			_locate = AddButton(tools, L("Locate", "Locate TPUP…"), NmmIconAction.Browse, Locate);
			_copyToGameDrive = AddButton(layout, L("CopyToGameDrive", "Copy TPUP to game drive"), NmmIconAction.Copy, CopyToGameDrive);
			var actions = new FlowLayoutPanel { AutoSize = true };
			layout.Controls.Add(actions);
			_repack = AddButton(actions, L("Repack", "Repack textures…"), NmmIconAction.Sync, Repack);
			AddButton(actions, L("Nexus", "TPUP on Nexus Mods"), NmmIconAction.ExternalLink, () => OpenPage(DarkSoulsRemasteredTool.FilesUrl));
			AddButton(actions, L("PackChecklist", "DSR 2020 setup…"), NmmIconAction.Tools, Show2020Pack);
			_close = AddButton(actions, L("Close", "Close"), NmmIconAction.Cancel, CloseOrCancel);
			RefreshTool();
			if (startRepack && _tool.DirectoryPath != null)
				Shown += (sender, args) => Repack();
		}

		/// <summary>Prevents closing the modal window while TPUP can modify the game.</summary>
		protected override void OnFormClosing(FormClosingEventArgs e)
		{
			if (_busy && e.CloseReason == CloseReason.UserClosing)
			{
				e.Cancel = true;
				if (_canCancel)
					_cancellation.Cancel();
			}
			base.OnFormClosing(e);
		}

		/// <summary>Releases the download cancellation source with the dialog.</summary>
		protected override void Dispose(bool disposing)
		{
			if (disposing)
				_cancellation.Dispose();
			base.Dispose(disposing);
		}

		/// <summary>Creates a skinned command button without a generated designer.</summary>
		private static SimpleButton AddButton(Control parent, string caption, NmmIconAction icon, Action action)
		{
			var button = new SimpleButton { Text = caption, AutoSize = true, Padding = new Padding(4) };
			NmmIconProvider.BindDialogButton(button, icon);
			button.Click += (sender, args) => action();
			parent.Controls.Add(button);
			return button;
		}

		/// <summary>Starts the exact release download and installs the verified package off the UI thread.</summary>
		private async void Download()
		{
			await Install((token, progress) => _tool.DownloadAndInstall(token, progress));
		}

		/// <summary>Installs a copy of the official ZIP already downloaded through Nexus.</summary>
		private async void Import()
		{
			using (var picker = new OpenFileDialog { Filter = L("ZipFilter", "ZIP archives (*.zip)|*.zip"), CheckFileExists = true })
				if (picker.ShowDialog(this) == DialogResult.OK)
					await Install((token, progress) => _tool.InstallArchive(picker.FileName, token));
		}

		/// <summary>Copies the managed TPUP release to the game drive and selects it for later launches.</summary>
		private async void CopyToGameDrive()
		{
			await Install((token, progress) => _tool.CopyToGameDrive(token));
		}

		/// <summary>Reuses an existing tool folder after validating its executable, converter and configuration.</summary>
		private async void Locate()
		{
			using (var picker = new FolderBrowserDialog { SelectedPath = _tool.DirectoryPath ?? String.Empty })
				if (picker.ShowDialog(this) == DialogResult.OK)
					await Install((token, progress) => picker.SelectedPath);
		}

		/// <summary>Shows separate download and activation status for the three main archives and published updates.</summary>
		private async void Show2020Pack()
		{
			if (_busy)
				return;
			if (_view.ModRepository.IsOffline || !(_view.ModRepository is NexusModsApiRepository repository))
			{
				OpenPage(DarkSoulsRemasteredTool.TexturesUrl);
				return;
			}

			try
			{
				SetBusy(true, true);
				_status.Text = L("LoadingFiles", "Reading the DSR 2020 Textures file list…");
				var files = await repository.GetDarkSoulsRemasteredFilesAsync(220, _cancellation.Token);
				var main = files.Where(file => file.Category == NexusV1FileCategory.Main).OrderBy(file => file.FileId).ToArray();
				if (main.Length != 3 || main.Select(file => file.FileId).Distinct().Count() != 3)
				{
					OpenPage(DarkSoulsRemasteredTool.TexturesUrl);
					return;
				}
				var updates = files.Where(file => file.Category == NexusV1FileCategory.Update)
					.OrderBy(file => file.UploadedTimestamp).ThenBy(file => file.FileId).ToArray();
				Show2020Selection(main.Concat(updates).ToArray(), main.Length);
			}
			catch (OperationCanceledException)
			{
				CloseAfterWork();
			}
			catch (Exception error)
			{
				ShowFailure(error);
			}
			finally
			{
				SetBusy(false, false);
				RefreshTool();
			}
		}

		/// <summary>Routes selected files through the native download queue or activation monitor.</summary>
		private void Show2020Selection(NexusV1ModFile[] files, int mainCount)
		{
			var mods = files.Select(file =>
			{
				string id = file.FileId.ToString(CultureInfo.InvariantCulture);
				var matches = _view.ModManager.ManagedMods.Where(mod => mod.Id == "220" && mod.DownloadId == id).ToArray();
				return matches.Length == 1 ? matches[0] : matches.FirstOrDefault(mod => _view.ModManager.ActiveMods.Contains(mod));
			}).ToArray();
			using (var checklist = new XtraForm
			{
				Text = "DSR 2020 Textures", StartPosition = FormStartPosition.CenterParent,
				ClientSize = new Size(640, 275), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false
			})
			{
				var panel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(12) };
				panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
				panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
				panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
				checklist.Controls.Add(panel);
				panel.Controls.Add(new LabelControl
				{
					Text = L("PackInstructions", "Install all three main files. Select any applicable updates after the main files are active."),
					Dock = DockStyle.Fill, AutoSizeMode = LabelAutoSizeMode.Vertical
				});
				var list = new CheckedListBoxControl { Dock = DockStyle.Fill, CheckOnClick = true };
				panel.Controls.Add(list);
				for (int index = 0; index < files.Length; index++)
				{
					bool active = mods[index] != null && _view.ModManager.ActiveMods.Contains(mods[index]);
					string status = active ? L("PackActive", "Active") :
						mods[index] == null ? L("PackMissing", "Missing") : L("PackReady", "Downloaded");
					list.Items.Add(files[index].Name + "  [" + status + "]", index < mainCount ? CheckState.Checked : CheckState.Unchecked);
				}

				var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
				panel.Controls.Add(buttons);
				AddButton(buttons, L("PackOnNexus", "DSR 2020 files on Nexus Mods"), NmmIconAction.ExternalLink,
					() => OpenPage(DarkSoulsRemasteredTool.TexturesUrl));
				var download = AddButton(buttons, L("DownloadSelected", "Download missing files"), NmmIconAction.DownloadMode, () =>
				{
					foreach (int index in Enumerable.Range(0, files.Length).Where(index => mods[index] == null &&
						(index < mainCount || list.GetItemChecked(index))))
					{
						string id = files[index].FileId.ToString(CultureInfo.InvariantCulture);
						string url = "nxm://darksoulsremastered/mods/220/files/" + id;
						if (_view.CheckAlreadyDownloading(url, files[index].FileName) == false)
							_view.ModManagerVM.AddMod(url, null);
					}
					checklist.Close();
				});
				download.Enabled = _tool.CanDownload && mods.Any(mod => mod == null);
				var activate = AddButton(buttons, L("ActivateSelected", "Activate files"), NmmIconAction.InstallEnable, () =>
				{
					bool mainActive = mods.Take(mainCount).All(mod => _view.ModManager.ActiveMods.Contains(mod));
					var selected = Enumerable.Range(0, files.Length).Where(index =>
						(mainActive ? index >= mainCount && list.GetItemChecked(index) : index < mainCount) &&
						mods[index] != null && !_view.ModManager.ActiveMods.Contains(mods[index])).Select(index => mods[index]).ToList();
					checklist.Close();
					SelectedArchives = selected;
					CloseAfterWork();
				});
				activate.Enabled = !_view.IsInstalling && mods.Take(mainCount).All(mod => mod != null);
				checklist.ShowDialog(this);
			}
		}

		/// <summary>Registers a tool only after its complete package is available.</summary>
		private async Task Install(Func<CancellationToken, Action<long, long>, string> acquire)
		{
			if (_busy || _cancellation.IsCancellationRequested)
				return;
			try
			{
				SetBusy(true, true);
				_status.Text = L("Installing", "Preparing TPUP 1.5…");
				var progress = new Progress<int>(percentage =>
				{
					if (_busy && _canCancel && !IsDisposed)
						_status.Text = LanguageManager.Format("DarkSoulsRemastered.UI.Downloading", "Downloading TPUP 1.5 ({0}%)…", percentage);
				});
				string directory = await Task.Run(() =>
				{
					string path = acquire(_cancellation.Token, (done, total) =>
					{
						if (total > 0 && done >= 0)
							((IProgress<int>)progress).Report((int)(100.0 * done / total));
					});
					DarkSoulsRemasteredTool.ValidateTool(path);
					return path;
				});
				_cancellation.Token.ThrowIfCancellationRequested();
				_tool.Register(directory);
			}
			catch (OperationCanceledException)
			{
				CloseAfterWork();
			}
			catch (Exception error)
			{
				ShowFailure(error);
			}
			finally
			{
				SetBusy(false, false);
				RefreshTool();
			}
		}

		/// <summary>Prepares the export, launches the stock tool and verifies the user-confirmed result.</summary>
		private async void Repack()
		{
			if (_busy || _tool.DirectoryPath == null)
				return;

			CollectionTargetMutationLease lease = null;
			try
			{
				if (_view.IsInstalling || !CollectionTargetMutationLeaseManager.Shared.TryAcquireTextureTool(out lease))
					throw new InvalidOperationException(L("Busy", "Wait for NMM to finish the current mod operation."));
				SetBusy(true, false);
				_status.Text = L("Preparing", "Checking the game and preparing texture overrides…");
				string toolDirectory = _tool.DirectoryPath;
				var operation = new DarkSoulsRemasteredRepack((DataDrivenDarkSoulsRemasteredGameMode)_view.GameMode, _view.ModManager);
				await Task.Run(operation.Prepare);

				while (!operation.IsCurrent)
				{
					if (!Review(operation, toolDirectory))
						return;
					_status.Text = L("Waiting", "Finish the operation in TPUP and close it to return to NMM.");
					await Task.Run(() =>
					{
						DarkSoulsRemasteredTool.ValidateTool(toolDirectory);
						operation.Begin();
						using (Process process = Process.Start(new ProcessStartInfo(Path.Combine(toolDirectory, DarkSoulsRemasteredTool.Exe))
						{
							WorkingDirectory = toolDirectory,
							UseShellExecute = false
						}))
						{
							if (process == null)
								throw new IOException(L("LaunchFailed", "TPUP could not start."));
							process.WaitForExit();
							if (process.ExitCode != 0)
								throw new IOException(L("RuntimeFailed", "TPUP closed with an error. Check that the x64 Visual C++ runtime is installed."));
						}
					});

					if (XtraMessageBox.Show(this, operation.RestoreFirst
							? L("ConfirmRestore", "Did TPUP report that it restored the backups successfully?")
							: L("ConfirmRepack", "Did the TPUP log report that textures were repacked successfully, without errors or skipped textures?"),
						Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
					{
						_status.Text = L("ResultUnknown", "Review required. NMM could not confirm what TPUP changed.");
						return;
					}

					await Task.Run(operation.Confirm);
					_status.Text = operation.RestoreFirst ? L("Restored", "Original textures restored.") :
						L("Applied", "Textures applied (user confirmed).");
					if (!operation.RestoreFirst || !operation.HasTextures)
					{
						Applied = true;
						return;
					}

					// Restore is a separate verified operation. Keep the reservation as the remaining set is prepared.
					await Task.Run(operation.Prepare);
				}
				Applied = true;
				_status.Text = operation.HasTextures ? L("Applied", "Textures applied (user confirmed).") :
					L("NoTextures", "No texture packs are active.");
			}
			catch (Exception error)
			{
				_status.Text = L("ResultUnknown", "Review required. NMM could not confirm what TPUP changed.");
				ShowFailure(error);
			}
			finally
			{
				lease?.Dispose();
				SetBusy(false, false);
			}
		}

		/// <summary>Provides selectable paths and asks for the specific next action in TPUP.</summary>
		private bool Review(DarkSoulsRemasteredRepack operation, string toolDirectory)
		{
			using (var review = new XtraForm
			{
				Text = Text, StartPosition = FormStartPosition.CenterParent, AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimizeBox = false, MaximizeBox = false,
				ShowInTaskbar = false
			})
			{
				var content = new FlowLayoutPanel
				{
					AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.TopDown, Padding = new Padding(12)
				};
				review.Controls.Add(content);
				content.Controls.Add(new LabelControl
				{
					Width = 510, AutoSizeMode = LabelAutoSizeMode.Vertical,
					Text = operation.RestoreFirst
						? L("RestoreDirections", "A previously applied texture has been removed. Confirm the Game Directory in TPUP, then click Restore in the Repack tab. This restores all verified TPUP backups for this game. Close TPUP when it finishes.")
						: L("RepackDirections", "Confirm the Game and Override directories in TPUP. In the Repack tab, leave Preserve Converted Textures unchecked and click Repack. Check the log and close TPUP when it finishes.")
				});
				AddPath(content, L("GameDirectory", "Game Directory"), operation.GameRoot);
				if (!operation.RestoreFirst)
					AddPath(content, L("OverrideDirectory", "Override Directory"), operation.OverridePath);
				AddPath(content, L("Executable", "TPUP executable"), Path.Combine(toolDirectory, DarkSoulsRemasteredTool.Exe));
				var buttons = new FlowLayoutPanel { AutoSize = true };
				content.Controls.Add(buttons);
				AddButton(buttons, L("OpenTpup", "Open TPUP"), NmmIconAction.Launch, () => review.DialogResult = DialogResult.OK);
				review.CancelButton = AddButton(buttons, L("Cancel", "Cancel"), NmmIconAction.Cancel, () => review.DialogResult = DialogResult.Cancel);
				return review.ShowDialog(this) == DialogResult.OK;
			}
		}

		/// <summary>Adds a selectable path and a copy command.</summary>
		private static void AddPath(Control parent, string label, string path)
		{
			parent.Controls.Add(new LabelControl { Text = label });
			var row = new FlowLayoutPanel { AutoSize = true };
			var value = new TextEdit { Text = path, Width = 445 };
			value.Properties.ReadOnly = true;
			row.Controls.Add(value);
			AddButton(row, L("Copy", "Copy"), NmmIconAction.Copy, () => Clipboard.SetText(path));
			parent.Controls.Add(row);
		}

		/// <summary>Displays the tool and the current account's acquisition options.</summary>
		private void RefreshTool()
		{
			string path = _tool.DirectoryPath;
			_status.Text = path != null ? LanguageManager.Format("DarkSoulsRemastered.UI.Installed", "TPUP 1.5 is configured at {0}", path) :
				L("Missing", "Install TPUP 1.5 to apply staged texture packs. Premium users can download it here. You can also import the ZIP or locate an existing copy.");
			_download.Enabled = !_busy && path == null && _tool.CanDownload;
			_copyToGameDrive.Visible = _tool.CanCopyToGameDrive;
			_repack.Enabled = !_busy && path != null;
		}

		/// <summary>Disables competing actions while the modal workflow is running.</summary>
		private void SetBusy(bool busy, bool canCancel)
		{
			_busy = busy;
			_canCancel = canCancel;
			_download.Enabled = !busy && _tool.DirectoryPath == null && _tool.CanDownload;
			_repack.Enabled = !busy && _tool.DirectoryPath != null;
			_import.Enabled = _locate.Enabled = !busy;
			_copyToGameDrive.Enabled = !busy;
			_close.Enabled = !busy || canCancel;
			_close.Text = busy && canCancel ? L("Cancel", "Cancel") : L("Close", "Close");
		}

		/// <summary>Cancels acquisition without interrupting a stock TPUP write.</summary>
		private void CloseOrCancel()
		{
			if (_busy)
				_cancellation.Cancel();
			else
				Close();
		}

		/// <summary>Closes after the asynchronous operation has released its resources.</summary>
		private void CloseAfterWork()
		{
			BeginInvoke((Action)Close);
		}

		/// <summary>Shows a recoverable workflow failure without exposing signed download URLs.</summary>
		private void ShowFailure(Exception error)
		{
			Trace.TraceWarning("Dark Souls Remastered tool operation failed: {0}", error.GetType().Name);
			XtraMessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}

		/// <summary>Opens the corresponding fixed Nexus Files page.</summary>
		private void OpenPage(string page)
		{
			try
			{
				Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();
			}
			catch (Exception error)
			{
				ShowFailure(error);
			}
		}

		private static string L(string key, string text) => LanguageManager.Get("DarkSoulsRemastered.UI." + key, text);
	}
}
