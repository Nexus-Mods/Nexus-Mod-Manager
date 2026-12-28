using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Windows.Forms;
using Nexus.Client.Games.Settings;
using Nexus.Client.Settings;
using Nexus.Client.UI;
using Nexus.Client.Util;
using Nexus.Client.Util.Localization;

namespace Nexus.Client.Games.DataDriven
{
    public class DataDrivenGameModeFactory : IGameModeFactory
    {
        private readonly IEnvironmentInfo _environmentInfo;
        private readonly GameModeDefinition _definition;
        private readonly DataDrivenGameModeDescriptor _descriptor;

        public DataDrivenGameModeFactory(IEnvironmentInfo environmentInfo, GameModeDefinition definition)
        {
            _environmentInfo = environmentInfo ?? throw new ArgumentNullException(nameof(environmentInfo));
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));
            _descriptor = CreateDescriptor(environmentInfo, definition);
        }

        public IGameModeDescriptor GameModeDescriptor => _descriptor;
        // Quick discovery reads store metadata without invoking the legacy recursive detector.
        internal GameModeDefinition Definition => _definition;
        public bool LegacyFallback => _definition.LegacyFallback;
        public string DefinitionPath => _definition.DefinitionPath;

        internal static DataDrivenGameModeDescriptor CreateDescriptor(IEnvironmentInfo environmentInfo, GameModeDefinition definition)
        {
            if (string.Equals(definition.BehaviorProfile, "gamebryo", StringComparison.OrdinalIgnoreCase))
                return new DataDrivenGamebryoGameModeDescriptor(environmentInfo, definition);
            if (string.Equals(definition.BehaviorProfile, "baldursgate3", StringComparison.OrdinalIgnoreCase))
                return new DataDrivenBaldursGate3GameModeDescriptor(environmentInfo, definition);
            if (string.Equals(definition.BehaviorProfile, "witcher3remastered", StringComparison.OrdinalIgnoreCase))
                return new DataDrivenWitcher3RemasteredGameModeDescriptor(environmentInfo, definition);
            if (string.Equals(definition.BehaviorProfile, "managed-content", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(definition.BehaviorProfile, DataDrivenDarkSoulsRemasteredGameMode.Profile, StringComparison.Ordinal) ||
                string.Equals(definition.BehaviorProfile, "generic", StringComparison.OrdinalIgnoreCase))
                return new DataDrivenGameModeDescriptor(environmentInfo, definition);
            throw new InvalidOperationException("Unsupported data-driven behavior profile: " + definition.BehaviorProfile);
        }

        public string GetInstallationPath()
        {
            IEnumerable<GameStoreInstallInfo> stores = BuildStoreDiscovery(_definition.Discovery);
            var editionValidator = _descriptor as IGameInstallationCandidateValidator;
            if (editionValidator == null)
                return GameStoreInstallationPathDetector.Instance.GetInstallationPath(stores);

            // A DX12 executable is present in both 4.x and 5.x. A rejected Steam
            // candidate must not prevent discovery of a valid GOG/Epic installation.
            return SelectEditionValidStorePath(stores,
                store => GameStoreInstallationPathDetector.Instance.GetInstallationPath(store),
                editionValidator.IsValidInstallationCandidate);
        }

        /// <summary>
        /// Selects the first *edition-valid* store candidate, not merely the first root with
        /// a matching executable. This is a discovery helper, never a native write permit.
        /// </summary>
        internal static string SelectEditionValidStorePath(IEnumerable<GameStoreInstallInfo> stores,
            Func<GameStoreInstallInfo, string> detectPath, Func<string, bool> isEditionValid)
        {
            if (detectPath == null) throw new ArgumentNullException(nameof(detectPath));
            if (isEditionValid == null) throw new ArgumentNullException(nameof(isEditionValid));
            if (stores == null) return null;

            var examinedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GameStoreInstallInfo store in stores)
            {
                if (store == null) continue;
                try
                {
                    string path = detectPath(store);
                    if (String.IsNullOrWhiteSpace(path) || !examinedPaths.Add(path))
                        continue;
                    if (isEditionValid(path))
                        return path;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is SecurityException || error is ArgumentException || error is NotSupportedException)
                {
                    Trace.TraceWarning("Unable to verify Witcher 3 store installation: {0}", error.Message);
                }
            }
            return null;
        }

        internal static IEnumerable<GameStoreInstallInfo> BuildStoreDiscovery(GameModeDiscoveryDefinition discovery)
        {
            if (discovery == null)
                yield break;

            if (discovery.Stores != null)
            {
                foreach (GameModeStoreDiscoveryDefinition store in discovery.Stores)
                    yield return CreateStoreInfo(store);
            }

            if (!string.IsNullOrWhiteSpace(discovery.SteamAppId))
            {
                yield return new GameStoreInstallInfo
                {
                    Store = GameStore.Steam,
                    Id = discovery.SteamAppId,
                    InstallFolderName = discovery.SteamInstallFolderName,
                    ExecutableName = discovery.SteamExecutableName
                };
            }

            if (!string.IsNullOrWhiteSpace(discovery.GogRegistryKey))
            {
                yield return new GameStoreInstallInfo
                {
                    Store = GameStore.Gog,
                    RegistryKey = discovery.GogRegistryKey,
                    RegistryValueName = discovery.GogPathValueName
                };
            }
        }

        private static GameStoreInstallInfo CreateStoreInfo(GameModeStoreDiscoveryDefinition store)
        {
            if (store == null)
                throw new InvalidOperationException("Store discovery entry cannot be null.");
            if (string.IsNullOrWhiteSpace(store.Store))
                throw new InvalidOperationException("Store discovery entry has no store name.");

            GameStore parsedStore;
            if (!Enum.TryParse(store.Store, true, out parsedStore) || !Enum.IsDefined(typeof(GameStore), parsedStore))
                throw new InvalidOperationException("Unsupported game store: " + store.Store);

            return new GameStoreInstallInfo
            {
                Store = parsedStore,
                Id = store.Id,
                InstallFolderName = store.InstallFolderName,
                ExecutableName = store.ExecutableName,
                RegistryKey = store.RegistryKey,
                RegistryValueName = store.RegistryValueName,
                PathSuffix = store.PathSuffix
            };
        }

        public string GetInstallationPath(string p_strGameInstallPath)
        {
            if (string.Equals(_definition.BehaviorProfile, "baldursgate3", StringComparison.OrdinalIgnoreCase))
                return DataDrivenBaldursGate3GameModeDescriptor.ResolveManagedInstallationPath(_environmentInfo, _definition.ModeId);
            if (_definition.BehaviorProfile == DataDrivenDarkSoulsRemasteredGameMode.Profile)
                return DataDrivenPathResolver.ResolvePath(_definition.ModInstall.ManagedInstallationPath,
                    new DataDrivenPathContext(_environmentInfo, p_strGameInstallPath, p_strGameInstallPath, _definition.ModeId, null),
                    p_strGameInstallPath);
            return p_strGameInstallPath;
        }

        public string GetExecutablePath(string p_strGameInstallPath)
        {
            return p_strGameInstallPath;
        }

        // Explicit release gate: code for basic layout mapping is not an authorization to write.
        private static bool RemasteredNativeActivationApproved => Witcher3RemasteredReleasePolicy.NativeActivationApproved;

        public IGameMode BuildGameMode(FileUtil p_futFileUtility, out ViewMessage p_imsWarning)
        {
            Trace.TraceInformation("Building data-driven GameMode: {0} ({1})", _definition.Name, _definition.ModeId);
            p_imsWarning = null;
            try
            {
                if (_definition.StructuredEffects != null) DataDrivenStructuredEffects.Create(_definition);
                if (_definition.PackageFiles != null) GameModePackageFilesDefinition.Create(_definition);
                if (_definition.ManagedContent != null &&
                    !string.Equals(_definition.BehaviorProfile, "managed-content", StringComparison.Ordinal) &&
                    !string.Equals(_definition.BehaviorProfile, "witcher3remastered", StringComparison.Ordinal))
                    throw new InvalidOperationException("The declared managed-content capabilities cannot fall back to another behavior profile.");
                // Runtime evidence for the bounded native workflow is still required for release.
                // Optional features are outside that release scope. Never fall through to a generic host.
                if (Witcher3DefinitionPolicy.IsNativeHost(_definition))
                {
                    if (!RemasteredNativeActivationApproved)
                    {
                        p_imsWarning = Witcher3RemasteredReleasePolicy.CreateActivationBlockMessage();
                        return null;
                    }
                    return new DataDrivenWitcher3RemasteredGameMode(_environmentInfo, p_futFileUtility, _definition);
                }
                if (string.Equals(_definition.BehaviorProfile, "gamebryo", StringComparison.OrdinalIgnoreCase))
                {
                    EnsureLegacyReadOnlySettingsDefaults();
                    return new DataDrivenGamebryoGameMode(_environmentInfo, p_futFileUtility, _definition);
                }
                if (string.Equals(_definition.BehaviorProfile, "baldursgate3", StringComparison.OrdinalIgnoreCase))
                {
                    EnsureLegacyReadOnlySettingsDefaults();
                    return new DataDrivenBaldursGate3GameMode(_environmentInfo, p_futFileUtility, _definition);
                }
                if (string.Equals(_definition.BehaviorProfile, "managed-content", StringComparison.OrdinalIgnoreCase))
                    return new DataDrivenManagedContentGameMode(_environmentInfo, p_futFileUtility, _definition);
                if (_definition.BehaviorProfile == DataDrivenDarkSoulsRemasteredGameMode.Profile)
                    return new DataDrivenDarkSoulsRemasteredGameMode(_environmentInfo, p_futFileUtility, _definition);
                if (string.Equals(_definition.BehaviorProfile, "generic", StringComparison.OrdinalIgnoreCase))
                    return new DataDrivenGameMode(_environmentInfo, p_futFileUtility, _definition);
                throw new InvalidOperationException("Unsupported data-driven behavior profile: " + _definition.BehaviorProfile);
            }
            catch (Exception ex)
            {
                Trace.TraceError("Could not build data-driven GameMode {0} ({1}).", _definition.Name, _definition.ModeId);
                TraceUtil.TraceException(ex);
                p_imsWarning = CreateBuildFailureMessage(ex);
                return null;
            }
        }

        /// <summary>Restores the legacy startup defaults without replacing an existing read-only-file choice.</summary>
        private void EnsureLegacyReadOnlySettingsDefaults()
        {
            if (_environmentInfo.Settings.CustomGameModeSettings[_definition.ModeId] == null)
                _environmentInfo.Settings.CustomGameModeSettings[_definition.ModeId] = new PerGameModeSettings<object>();
            if (_environmentInfo.Settings.CustomGameModeSettings[_definition.ModeId].ContainsKey("AskAboutReadOnlySettingsFiles"))
                return;

            _environmentInfo.Settings.CustomGameModeSettings[_definition.ModeId]["AskAboutReadOnlySettingsFiles"] = true;
            if (!_environmentInfo.Settings.CustomGameModeSettings[_definition.ModeId].ContainsKey("UnReadOnlySettingsFiles"))
                _environmentInfo.Settings.CustomGameModeSettings[_definition.ModeId]["UnReadOnlySettingsFiles"] = true;
            _environmentInfo.Settings.Save();
        }

        private ViewMessage CreateBuildFailureMessage(Exception exception)
        {
            string message = LanguageManager.Format("GameModes.DataDriven.InitializationError.Message", "Could not initialize {0} Game Mode.{1}{1}{2}", _definition.Name, Environment.NewLine, exception.Message);
            string details = LanguageManager.Format("GameModes.DataDriven.InitializationError.Details", "Mode ID: {0}{1}Definition: {2}{1}Behavior profile: {3}{1}{1}{4}", _definition.ModeId, Environment.NewLine, _definition.DefinitionPath ?? LanguageManager.Get("Common.Value.Unknown", "unknown"), _definition.BehaviorProfile ?? LanguageManager.Get("Common.Value.Unknown", "unknown"), exception);
            return new ViewMessage(message, details, LanguageManager.Get("Startup.Initialization.GameModeFailed.Title", "Game Mode Initialization Error"), MessageBoxIcon.Error);
        }

        public bool PerformInitialSetup(ShowViewDelegate p_dlgShowView, ShowMessageDelegate p_dlgShowMessage)
        {
            if (_definition.Setup == null || _definition.Setup.UseGenericSetup != true)
                return false;

            var setupVm = new SetupBaseVM(_environmentInfo, GameModeDescriptor);
            var setupForm = new DataDrivenSetupForm(setupVm);
            return (DialogResult)p_dlgShowView(setupForm, true) != DialogResult.Cancel && setupVm.IsSetupComplete;
        }

        public bool PerformInitialization(ShowViewDelegate p_dlgShowView, ShowMessageDelegate p_dlgShowMessage)
        {
            return true;
        }
    }

    /// <summary>
    /// Loads and registers data-driven Game Modes after legacy DLL factories have been discovered.
    /// </summary>
    public static class DataDrivenGameModeRegistration
    {
        public static GameModeDefinitionLoadResult RegisterDefinitions(GameModeRegistry registry, IEnvironmentInfo environmentInfo, string definitionsDirectory)
        {
            if (registry == null)
                throw new ArgumentNullException(nameof(registry));
            if (environmentInfo == null)
                throw new ArgumentNullException(nameof(environmentInfo));

            GameModeDefinitionLoadResult loadResult = new GameModeDefinitionLoader().LoadFromDirectory(definitionsDirectory);
            GameModeRuntimeConfiguration.Publish(loadResult.Definitions);
            foreach (GameModeDefinition definition in loadResult.Definitions)
            {
                bool hasExistingFactory = registry.IsRegistered(definition.ModeId);
                if (hasExistingFactory && definition.LegacyFallback)
                {
                    IGameModeFactory existingFactory = registry.GetGameMode(definition.ModeId);
                    string existingName = existingFactory == null || existingFactory.GameModeDescriptor == null
                        ? definition.ModeId
                        : existingFactory.GameModeDescriptor.Name;
                    Trace.TraceInformation(
                        "Keeping legacy Game Mode factory '{0}' ({1}); data-driven definition requested legacyFallback. Definition: {2}",
                        existingName,
                        definition.ModeId,
                        definition.DefinitionPath ?? "unknown");
                    continue;
                }

                if (hasExistingFactory)
                {
                    Trace.TraceInformation(
                        "Replacing the registered legacy Game Mode factory for {0} with data-driven definition: {1}",
                        definition.ModeId,
                        definition.DefinitionPath ?? "unknown");
                }
                else
                {
                    Trace.TraceInformation(
                        "Registering data-driven Game Mode {0} from: {1}",
                        definition.ModeId,
                        definition.DefinitionPath ?? "unknown");
                }

                registry.RegisterGameMode(new DataDrivenGameModeFactory(environmentInfo, definition));
            }

            return loadResult;
        }
    }

}
