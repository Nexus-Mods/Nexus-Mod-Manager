namespace NexusClientTests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;

    using Nexus.Client.Games;
    using Nexus.Client.PluginManagement;
    using Nexus.Client.PluginManagement.InstallationLog;
    using Nexus.Client.PluginManagement.OrderLog;
    using Nexus.Client.Plugins;

    using NUnit.Framework;

    /// <summary>
    /// Exercises scripted plugin reconciliation against the real plugin dependency validator and activation logs.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ScriptedPluginReconciliationIntegrationTests
    {
        /// <summary>Removing a deleted plugin updates both committed collections observed by the Plugins tab.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DeletedPluginCleanupUpdatesCommittedDisplayCollections(bool starfieldActivation)
        {
            using (var context = new PluginManagerTestContext(new[] {
                new PluginDefinition("Removed.esp"), new PluginDefinition("Keep.esp") },
                new[] { "Removed.esp", "Keep.esp" }, starfieldActivation: starfieldActivation))
            {
                string path = context.PathOf("Removed.esp");
                File.Delete(path);
                Assert.That(context.Manager.IsActivatiblePluginFile(path), Is.False);
                Assert.That(context.Manager.IsPluginRegistered(path), Is.True);
                PluginManager manager = (PluginManager)context.Manager;
                int orderChanges = 0;
                int activeChanges = 0;
                manager.ObservedManagedPlugins.CollectionChanged += (sender, args) => orderChanges++;
                manager.ObservedActivePlugins.CollectionChanged += (sender, args) => activeChanges++;
                var installer = new Nexus.Client.ModManagement.ModFileInstaller(null, null, null, context.Manager,
                    null, null, null, true, null, Path.GetDirectoryName(path));

                using (var transaction = new Nexus.Transactions.TransactionScope())
                {
                    installer.PluginCheck(path, true);
                    transaction.Complete();
                }

                Assert.That(context.Manager.IsPluginRegistered(path), Is.False);
                Assert.That(manager.ObservedManagedPlugins.Select(plugin => Path.GetFileName(plugin.Filename)),
                    Is.EquivalentTo(new[] { "Keep.esp" }));
                Assert.That(manager.ObservedActivePlugins.Select(plugin => Path.GetFileName(plugin.Filename)),
                    Is.EquivalentTo(new[] { "Keep.esp" }));
                Assert.That(orderChanges, Is.GreaterThan(0));
                Assert.That(activeChanges, Is.GreaterThan(0));
                Assert.That(File.Exists(context.PathOf("Keep.esp")), Is.True);
            }
        }

        /// <summary>Direct and bulk actions preserve official state while blueprints follow their editable parents.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void StarfieldActivation_DirectBulkAndImportUseEffectiveState(bool restrictionsDisabled)
        {
            using (var context = new PluginManagerTestContext(new[] {
                new PluginDefinition("Starfield.esm") { OfficialFlag = true, MasterFlag = true },
                new PluginDefinition("CCC-Official.esm") { OfficialFlag = true, MasterFlag = true },
                new PluginDefinition("SFTA03.esm", "Starfield.esm") { MasterFlag = true },
                new PluginDefinition("BlueprintShips-Starfield.esm", "Starfield.esm") { BlueprintFlag = true, MasterFlag = true },
                new PluginDefinition("BlueprintShips-SFTA03.esm", "SFTA03.esm") { BlueprintFlag = true, MasterFlag = true },
                new PluginDefinition("FlagOnly.esm") { BlueprintFlag = true, MasterFlag = true },
                new PluginDefinition("User.esp") }, p_booRestrictionsDisabled: restrictionsDisabled, starfieldActivation: true))
            {
                Plugin official = context.Manager.GetRegisteredPlugin(context.PathOf("CCC-Official.esm"));
                Plugin blueprint = context.Manager.GetRegisteredPlugin(context.PathOf("BlueprintShips-SFTA03.esm"));
                Assert.IsFalse(context.Manager.CanChangeActiveState(official));
                Assert.IsFalse(context.Manager.CanChangeActiveState(blueprint));
                Assert.IsTrue(context.Manager.CanChangeActiveState(context.Manager.GetRegisteredPlugin(context.PathOf("FlagOnly.esm"))),
                    "The Blueprint header flag alone must not apply the parent filename rule.");
                Assert.IsTrue(context.Manager.CanChangePluginOrder(blueprint), "Activation locking must not introduce a new order lock.");
                IList<PluginValidationDiagnostic> diagnostics;
                Assert.IsTrue(context.Manager.TrySetPluginActivation(context.Manager.ManagedPlugins.ToList(), true, out diagnostics));
                Assert.That(context.ActivePluginNames, Does.Contain("BlueprintShips-SFTA03.esm"));
                Assert.IsTrue(context.Manager.TrySetPluginActivation(new[] { blueprint }, false, out diagnostics));
                Assert.That(context.ActivePluginNames, Does.Contain("BlueprintShips-SFTA03.esm"));
                Assert.IsTrue(context.Manager.TrySetPluginActivation(context.Manager.ManagedPlugins.ToList(), false, out diagnostics));
                CollectionAssert.AreEquivalent(new[] { "Starfield.esm", "CCC-Official.esm", "BlueprintShips-Starfield.esm" }, context.ActivePluginNames);

                context.Manager.ApplyPluginState(context.Manager.ManagedPlugins.ToList(), new[] { blueprint });
                Assert.That(context.ActivePluginNames, Does.Not.Contain("BlueprintShips-SFTA03.esm"));
                Assert.That(context.ActivePluginNames, Does.Contain("CCC-Official.esm"));
                Assert.AreEqual(restrictionsDisabled, context.Manager.PluginRestrictionsDisabled);
            }
        }

        /// <summary>Starfield's native Blueprint section survives startup and imported orders with sorting restrictions disabled.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void StarfieldOrder_BlueprintsRemainAfterParentsAndOrdinaryMods(bool restrictionsDisabled)
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Starfield.esm") { ProtectedFlag = true },
                new PluginDefinition("SFBGS003.esm", "Starfield.esm") { ProtectedFlag = true },
                new PluginDefinition("BlueprintShips-SFTA03.esm", "Starfield.esm", "SFTA03.esm") { BlueprintFlag = true },
                new PluginDefinition("BlueprintShips-SFTA06.esm", "Starfield.esm", "SFTA06.esm") { BlueprintFlag = true },
                new PluginDefinition("BlueprintShips-Starfield.esm", "Starfield.esm") { BlueprintFlag = true, ProtectedFlag = true },
                new PluginDefinition("User.esm", "Starfield.esm"),
                new PluginDefinition("SFTA03.esm", "Starfield.esm"),
                new PluginDefinition("SFTA06.esm", "Starfield.esm")
            }, new[] { "SFTA03.esm", "SFTA06.esm" }, p_booRestrictionsDisabled: restrictionsDisabled,
                p_booIgnoreOfficialOrder: true, starfieldActivation: true))
            {
                Assert.That(context.Manager.CurrentSnapshot.Diagnostics.Any(x => x.Kind == PluginValidationIssueKind.MasterBelowDependent), Is.False);
                Plugin[] requested = new[] { "Starfield.esm", "SFBGS003.esm", "BlueprintShips-SFTA03.esm",
                    "BlueprintShips-SFTA06.esm", "BlueprintShips-Starfield.esm", "User.esm", "SFTA03.esm", "SFTA06.esm" }
                    .Select(name => context.Manager.GetRegisteredPlugin(context.PathOf(name))).ToArray();
                string[] resolved = context.Manager.ResolvePluginOrder(requested).Select(plugin => Path.GetFileName(plugin.Filename)).ToArray();
                foreach (string[] order in new[] { context.ManagedPluginNames.ToArray(), resolved })
                {
                    Assert.That(Array.FindIndex(order, name => name.StartsWith("BlueprintShips-", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(5));
                    CollectionAssert.AreEquivalent(new[] { "BlueprintShips-SFTA03.esm", "BlueprintShips-SFTA06.esm", "BlueprintShips-Starfield.esm" }, order.Skip(5));
                    Assert.That(Array.IndexOf(order, "SFTA03.esm"), Is.LessThan(Array.IndexOf(order, "BlueprintShips-SFTA03.esm")));
                    Assert.That(Array.IndexOf(order, "SFTA06.esm"), Is.LessThan(Array.IndexOf(order, "BlueprintShips-SFTA06.esm")));
                }
                Assert.That(context.ActivePluginNames, Does.Contain("BlueprintShips-SFTA03.esm"));
                Assert.That(context.ActivePluginNames, Does.Contain("BlueprintShips-SFTA06.esm"));
            }
        }

        /// <summary>Collection requests cannot toggle a blueprint independently, and dependency checks use its derived state.</summary>
        [Test]
        public void StarfieldActivation_CollectionAndDependenciesFollowParent()
        {
            using (var context = new PluginManagerTestContext(new[] {
                new PluginDefinition("Starfield.esm") { OfficialFlag = true, MasterFlag = true },
                new PluginDefinition("SFTA06.esm", "Starfield.esm") { MasterFlag = true },
                new PluginDefinition("BlueprintShips-SFTA06.esm", "SFTA06.esm") { BlueprintFlag = true, MasterFlag = true },
                new PluginDefinition("Dependent.esp", "BlueprintShips-SFTA06.esm") }, starfieldActivation: true))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                Assert.IsTrue(((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(new string[0],
                    new Dictionary<string, bool> {
                        { context.PathOf("SFTA06.esm"), true },
                        { context.PathOf("BlueprintShips-SFTA06.esm"), false },
                        { context.PathOf("Starfield.esm"), false } }, new List<IList<string>>(), out diagnostics));
                Assert.That(context.ActivePluginNames, Does.Contain("BlueprintShips-SFTA06.esm"));
                Plugin dependent = context.Manager.GetRegisteredPlugin(context.PathOf("Dependent.esp"));
                Plugin parent = context.Manager.GetRegisteredPlugin(context.PathOf("SFTA06.esm"));
                Assert.IsTrue(context.Manager.TrySetPluginActivation(new[] { dependent }, true, out diagnostics));
                Assert.IsFalse(context.Manager.TrySetPluginActivation(new[] { parent }, false, out diagnostics));
                Assert.That(diagnostics.Any(x => x.Kind == PluginValidationIssueKind.InactiveRequiredMaster), Is.True);
                Assert.IsTrue(context.Manager.TrySetPluginActivation(new[] { dependent, parent }, false, out diagnostics));
                Assert.That(context.ActivePluginNames, Does.Not.Contain("BlueprintShips-SFTA06.esm"));
                Assert.IsTrue(context.Manager.TrySetPluginActivation(new[] { parent }, true, out diagnostics));
                context.Manager.RemovePlugins(new[] { context.PathOf("SFTA06.esm") });
                Assert.That(context.ActivePluginNames, Does.Not.Contain("BlueprintShips-SFTA06.esm"));
            }
        }
        /// <summary>
        /// Verifies that a dependant deployed before its master is activated successfully once the full install state is reconciled.
        /// </summary>
        [Test]
        public void DependentBeforeMaster_FinalReconciliationActivatesBothOnce()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[]
                {
                    new PluginDefinition("Dependent.esp", "Master.esm"),
                    new PluginDefinition("Master.esm")
                }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool reconciled = context.Manager.TryReconcileDeployedPlugins(
                    new[] { context.PathOf("Dependent.esp"), context.PathOf("Master.esm") },
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                    {
                        { context.PathOf("Dependent.esp"), true },
                        { context.PathOf("Master.esm"), true }
                    },
                    out diagnostics);

                Assert.IsTrue(reconciled);
                Assert.AreEqual(0, diagnostics.Count);
                CollectionAssert.AreEquivalent(new[] { "Dependent.esp", "Master.esm" }, context.ActivePluginNames);
                Assert.AreEqual(1, context.ActivePluginSaveCount);
            }
        }

        /// <summary>
        /// Verifies that an unrelated active dependant prevents a scripted installation from disabling its required master.
        /// </summary>
        [Test]
        public void ExplicitMasterDisable_ExternalActiveDependentRejectsDisable()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[]
                {
                    new PluginDefinition("Master.esm"),
                    new PluginDefinition("External.esp", "Master.esm")
                },
                new[] { "Master.esm", "External.esp" }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool reconciled = context.Manager.TryReconcileDeployedPlugins(
                    new[] { context.PathOf("Master.esm") },
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                    {
                        { context.PathOf("Master.esm"), false }
                    },
                    out diagnostics);

                Assert.IsFalse(reconciled);
                CollectionAssert.AreEquivalent(new[] { "Master.esm", "External.esp" }, context.ActivePluginNames);
                Assert.IsTrue(diagnostics.Any(x =>
                    x.Kind == PluginValidationIssueKind.InactiveRequiredMaster &&
                    String.Equals(Path.GetFileName(x.Plugin.Filename), "External.esp", StringComparison.OrdinalIgnoreCase)));
                Assert.AreEqual(0, context.ActivePluginSaveCount);
            }
        }

        /// <summary>
        /// Verifies that a scripted dependant may be dropped so an explicit master-disable request can be honored safely.
        /// </summary>
        [Test]
        public void ExplicitMasterDisable_TrackedDependentIsDroppedAndMasterIsDisabled()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[]
                {
                    new PluginDefinition("Master.esm"),
                    new PluginDefinition("Dependent.esp", "Master.esm")
                },
                new[] { "Master.esm", "Dependent.esp" }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool reconciled = context.Manager.TryReconcileDeployedPlugins(
                    new[] { context.PathOf("Master.esm"), context.PathOf("Dependent.esp") },
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                    {
                        { context.PathOf("Master.esm"), false },
                        { context.PathOf("Dependent.esp"), true }
                    },
                    out diagnostics);

                Assert.IsFalse(reconciled);
                Assert.AreEqual(0, context.ActivePluginNames.Count);
                Assert.IsTrue(diagnostics.Any(x =>
                    x.Kind == PluginValidationIssueKind.InactiveRequiredMaster &&
                    String.Equals(Path.GetFileName(x.Plugin.Filename), "Dependent.esp", StringComparison.OrdinalIgnoreCase)));
                Assert.AreEqual(1, context.ActivePluginSaveCount);
            }
        }

        /// <summary>
        /// Verifies that a dependant whose required master never arrives remains inactive and reports the real dependency error.
        /// </summary>
        [Test]
        public void MissingMaster_FinalReconciliationLeavesDependentInactive()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[] { new PluginDefinition("Dependent.esp", "Missing.esm") }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool reconciled = context.Manager.TryReconcileDeployedPlugins(
                    new[] { context.PathOf("Dependent.esp") },
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                    {
                        { context.PathOf("Dependent.esp"), true }
                    },
                    out diagnostics);

                Assert.IsFalse(reconciled);
                Assert.AreEqual(0, context.ActivePluginNames.Count);
                Assert.IsTrue(diagnostics.Any(x =>
                    x.Kind == PluginValidationIssueKind.MissingMaster &&
                    String.Equals(Path.GetFileName(x.Plugin.Filename), "Dependent.esp", StringComparison.OrdinalIgnoreCase)));
                Assert.AreEqual(0, context.ActivePluginSaveCount);
            }
        }

        /// <summary>Restores an installed Resource Pack at startup, even when the saved activation list omits it.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void RequiredResourcePack_StartupRestoresOnlyInstalledPack(bool installed)
        {
            var definitions = new List<PluginDefinition> { new PluginDefinition("Dependent.esp", "_ResourcePack.esl") };
            if (installed)
                definitions.Add(new PluginDefinition("_ResourcePack.esl") { MasterFlag = true });

            using (var context = new PluginManagerTestContext(definitions, new[] { "Dependent.esp" },
                forcedActivePlugin: "_ResourcePack.esl"))
            {
                string[] expectedActive = installed ? new[] { "_ResourcePack.esl", "Dependent.esp" } : new[] { "Dependent.esp" };
                CollectionAssert.AreEquivalent(expectedActive, context.ActivePluginNames);
                Assert.That(context.ActivePluginSaveCount, Is.EqualTo(installed ? 1 : 0));
                if (!installed)
                    return;

                Plugin pack = context.Manager.GetRegisteredPlugin(context.PathOf("_ResourcePack.esl"));
                Assert.That(context.Manager.CanChangeActiveState(pack), Is.False);
                Assert.That(context.Manager.CanChangePluginOrder(pack), Is.True);
                context.Manager.ApplyPluginState(context.Manager.ManagedPlugins.ToList(), new[]
                {
                    context.Manager.GetRegisteredPlugin(context.PathOf("Dependent.esp"))
                });
                CollectionAssert.AreEquivalent(expectedActive, context.ActivePluginNames);
                Assert.That(context.ActivePluginSaveCount, Is.EqualTo(1));
            }
        }

        /// <summary>Auto-activation allows unrelated existing errors and still rejects new missing-master errors.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void BasicInstall_AutoActivatesValidPluginsDespiteExistingErrors(bool includeInvalidPlugin)
        {
            using (var context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Existing.esp", "MissingExisting.esm"),
                new PluginDefinition("Incoming.esp"),
                new PluginDefinition("Invalid.esp", "MissingIncoming.esm")
            }, new[] { "Existing.esp" }))
            {
                var deployed = new List<string> { context.PathOf("Incoming.esp") };
                if (includeInvalidPlugin)
                    deployed.Add(context.PathOf("Invalid.esp"));

                context.Manager.IntegrateDeployedPlugins(deployed);

                CollectionAssert.AreEquivalent(new[] { "Existing.esp", "Incoming.esp" }, context.ActivePluginNames);
                Assert.That(context.ActivePluginSaveCount, Is.EqualTo(1));
            }
        }

        /// <summary>
        /// Verifies additive final reconciliation preserves unrelated active plugins while applying the incoming plugin request.
        /// </summary>
        [Test]
        public void IncomingPluginActivation_PreservesUnrelatedActivePlugin()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[]
                {
                    new PluginDefinition("Existing.esp"),
                    new PluginDefinition("Incoming.esp")
                },
                new[] { "Existing.esp" }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool reconciled = context.Manager.TryReconcileDeployedPlugins(
                    new[] { context.PathOf("Incoming.esp") },
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                    {
                        { context.PathOf("Incoming.esp"), true }
                    },
                    out diagnostics);

                Assert.IsTrue(reconciled);
                Assert.AreEqual(0, diagnostics.Count);
                CollectionAssert.AreEquivalent(new[] { "Existing.esp", "Incoming.esp" }, context.ActivePluginNames);
                Assert.AreEqual(1, context.ActivePluginSaveCount);
            }
        }

        /// <summary>
        /// Verifies that deployment-only plugin registration preserves the historical generated-file inactive state.
        /// </summary>
        [Test]
        public void DeploymentOnlyPlugin_RemainsInactiveWithoutActivationIntent()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[] { new PluginDefinition("Generated.esp") }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool reconciled = context.Manager.TryReconcileDeployedPlugins(
                    new[] { context.PathOf("Generated.esp") },
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase),
                    out diagnostics);

                Assert.IsTrue(reconciled);
                Assert.AreEqual(0, diagnostics.Count);
                Assert.AreEqual(0, context.ActivePluginNames.Count);
                Assert.AreEqual(0, context.ActivePluginSaveCount);
            }
        }

        /// <summary>
        /// Verifies that a deployment-only plugin can still be activated by a later explicit scripted instruction.
        /// </summary>
        [Test]
        public void DeploymentOnlyPlugin_ExplicitActivationIsApplied()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[] { new PluginDefinition("Generated.esp") }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool reconciled = context.Manager.TryReconcileDeployedPlugins(
                    new[] { context.PathOf("Generated.esp") },
                    new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                    {
                        { context.PathOf("Generated.esp"), true }
                    },
                    out diagnostics);

                Assert.IsTrue(reconciled);
                Assert.AreEqual(0, diagnostics.Count);
                CollectionAssert.AreEquivalent(new[] { "Generated.esp" }, context.ActivePluginNames);
                Assert.AreEqual(1, context.ActivePluginSaveCount);
            }
        }

        /// <summary>Dependency repair must preserve a Collection precedence involving a master of another plugin.</summary>
        [Test]
        public void CollectionOrder_CombinesCuratorAndMasterDependencies_WithoutUndoingEither()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Dependent.esp", "Master.esp"),
                new PluginDefinition("Early.esp"), new PluginDefinition("Master.esp")
            }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = ((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(
                    new[] { context.PathOf("Dependent.esp"), context.PathOf("Early.esp"), context.PathOf("Master.esp") },
                    new Dictionary<string, bool>
                    {
                        { context.PathOf("Dependent.esp"), true }, { context.PathOf("Early.esp"), true }, { context.PathOf("Master.esp"), true }
                    }, new List<IList<string>> { new List<string> { context.PathOf("Early.esp"), context.PathOf("Master.esp") } }, out diagnostics);
                Assert.IsTrue(applied);
                CollectionAssert.AreEqual(new[] { "Early.esp", "Master.esp", "Dependent.esp" }, context.ManagedPluginNames);
                CollectionAssert.AreEquivalent(new[] { "Early.esp", "Master.esp", "Dependent.esp" }, context.ActivePluginNames);
            }
        }

        /// <summary>A Collection preference cannot force a dependant before its master; only that conflicting preference is corrected.</summary>
        [Test]
        public void CollectionOrder_ContradictsRequiredMaster_CorrectsOnlyNativePrecedence()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Master.esp"), new PluginDefinition("Dependent.esp", "Master.esp")
            }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = ((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(
                    new[] { context.PathOf("Dependent.esp"), context.PathOf("Master.esp") },
                    new Dictionary<string, bool> { { context.PathOf("Dependent.esp"), true }, { context.PathOf("Master.esp"), true } },
                    new List<IList<string>> { new List<string> { context.PathOf("Dependent.esp"), context.PathOf("Master.esp") } }, out diagnostics);
                Assert.IsTrue(applied);
                Assert.IsFalse(context.Manager.PluginRestrictionsDisabled, "The Collection must restore the user's preference.");
                CollectionAssert.AreEqual(new[] { "Master.esp", "Dependent.esp" }, context.ManagedPluginNames);
            }
        }

        /// <summary>Reproduces a group preference across ESM sections while preserving compatible curator order and unrelated positions.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CollectionOrder_RepairsLuxGroupPreferenceAndRestoresUserRestrictionPreference(bool restrictionsDisabled)
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Lux - Master plugin.esm"), new PluginDefinition("Lux - Resources.esp") { MasterFlag = true },
                new PluginDefinition("Lux.esp", "Lux - Resources.esp"), new PluginDefinition("Unrelated.esp"),
                new PluginDefinition("Later.esp"), new PluginDefinition("Earlier.esp")
            }))
            {
                PluginSnapshot snapshot;
                if (restrictionsDisabled) Assert.IsTrue(context.Manager.TrySetPluginRestrictionsDisabled(true, out snapshot));
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = ((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(
                    context.ManagedPluginNames.Select(context.PathOf).ToList(),
                    context.ManagedPluginNames.ToDictionary(context.PathOf, name => true), new List<IList<string>>
                    {
                        new List<string> { context.PathOf("Lux.esp"), context.PathOf("Lux - Master plugin.esm") },
                        new List<string> { context.PathOf("Earlier.esp"), context.PathOf("Later.esp") }
                    }, out diagnostics);

                Assert.IsTrue(applied);
                Assert.AreEqual(restrictionsDisabled, context.Manager.PluginRestrictionsDisabled);
                CollectionAssert.AreEqual(new[] { "Lux - Master plugin.esm", "Lux - Resources.esp", "Lux.esp", "Unrelated.esp", "Earlier.esp", "Later.esp" },
                    context.ManagedPluginNames);
            }
        }

        /// <summary>A failed Collection pass also restores the user's restriction setting.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CollectionOrder_UnresolvableCycleRestoresRestrictionPreferenceAndReportsPlugins(bool restrictionsDisabled)
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[] { new PluginDefinition("A.esp"), new PluginDefinition("B.esp") }))
            {
                PluginSnapshot snapshot;
                if (restrictionsDisabled) Assert.IsTrue(context.Manager.TrySetPluginRestrictionsDisabled(true, out snapshot));
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = ((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(new string[0],
                    new Dictionary<string, bool>(), new List<IList<string>>
                    {
                        new List<string> { context.PathOf("A.esp"), context.PathOf("B.esp") },
                        new List<string> { context.PathOf("B.esp"), context.PathOf("A.esp") }
                    }, out diagnostics);

                Assert.IsFalse(applied);
                Assert.AreEqual(restrictionsDisabled, context.Manager.PluginRestrictionsDisabled);
                Assert.IsTrue(diagnostics.Any(x => x.Kind == PluginValidationIssueKind.DependencyCycle && x.Message.Contains("A.esp") && x.Message.Contains("B.esp")));
            }
        }

        /// <summary>Legacy Blueprint master references do not contradict Starfield's final Blueprint section.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CollectionOrder_BlueprintMasterReferencesDoNotCreateArtificialCycle(bool restrictionsDisabled)
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Starfield.esm"),
                new PluginDefinition("BlueprintShips-Starfield.esm", "Starfield.esm") { BlueprintFlag = true },
                new PluginDefinition("AstralGenders.esm", "Starfield.esm", "BlueprintShips-Starfield.esm"),
                new PluginDefinition("BetterNPCs.esm", "Starfield.esm", "BlueprintShips-Starfield.esm"),
                new PluginDefinition("Patch.esp", "AstralGenders.esm", "BlueprintShips-Starfield.esm")
            }))
            {
                PluginSnapshot restrictionSnapshot;
                Assert.IsTrue(context.Manager.TrySetPluginRestrictionsDisabled(restrictionsDisabled, out restrictionSnapshot));
                var collectionManager = (ICollectionPluginStateManager)context.Manager;
                IList<PluginValidationDiagnostic> diagnostics;
                string[] names = { "Starfield.esm", "BlueprintShips-Starfield.esm", "AstralGenders.esm", "BetterNPCs.esm", "Patch.esp" };
                bool applied = collectionManager.TryReconcileCollectionPluginState(names.Select(context.PathOf).ToList(),
                    names.ToDictionary(context.PathOf, name => true), new List<IList<string>>
                    {
                        new List<string> { context.PathOf("BetterNPCs.esm"), context.PathOf("AstralGenders.esm") },
                        new List<string> { context.PathOf("AstralGenders.esm"), context.PathOf("Patch.esp") }
                    }, out diagnostics);

                Assert.IsTrue(applied);
                Assert.AreEqual(restrictionsDisabled, context.Manager.PluginRestrictionsDisabled);
                CollectionAssert.AreEqual(new[] { "Starfield.esm", "BetterNPCs.esm", "AstralGenders.esm", "Patch.esp", "BlueprintShips-Starfield.esm" },
                    context.ManagedPluginNames);
                CollectionAssert.AreEquivalent(names, context.ActivePluginNames);
                Assert.IsFalse(diagnostics.Any(x => x.Kind == PluginValidationIssueKind.DependencyCycle));
            }
        }

        /// <summary>Official Blueprints retained above ordinary plugins must not undo the solved Collection order.</summary>
        [Test]
        public void CollectionOrder_ProtectedBlueprintPositionsDoNotUndoNativeConstraints()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Starfield.esm") { ProtectedFlag = true },
                new PluginDefinition("BlueprintShips-Starfield.esm", "Starfield.esm") { BlueprintFlag = true, ProtectedFlag = true },
                new PluginDefinition("AstralGenders.esm", "Starfield.esm", "BlueprintShips-Starfield.esm"),
                new PluginDefinition("BetterNPCs.esm", "Starfield.esm", "BlueprintShips-Starfield.esm")
            }, p_booRestrictionsDisabled: true))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = ((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(new string[0],
                    new Dictionary<string, bool>(), new List<IList<string>>
                    {
                        new List<string> { context.PathOf("BetterNPCs.esm"), context.PathOf("AstralGenders.esm") }
                    }, out diagnostics);

                Assert.IsTrue(applied, String.Join("; ", diagnostics.Select(x => x.Message)));
                CollectionAssert.AreEqual(new[] { "Starfield.esm", "BetterNPCs.esm", "AstralGenders.esm", "BlueprintShips-Starfield.esm" }, context.ManagedPluginNames);
                Assert.IsTrue(context.Manager.PluginRestrictionsDisabled);
                CollectionAssert.AreEquivalent(new[] { "Starfield.esm", "BlueprintShips-Starfield.esm" }, context.ActivePluginNames);
            }
        }

        /// <summary>Game-owned official slots are untouched while only actual mods are ordered by Collection intent.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void CollectionOrder_OptedInOfficialPluginsAreExcludedFromConstraints(bool restrictionsDisabled)
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("BlueprintShips-Starfield.esm") { BlueprintFlag = true, ProtectedFlag = true },
                new PluginDefinition("A.esm", "BlueprintShips-Starfield.esm"),
                new PluginDefinition("Starfield.esm") { ProtectedFlag = true },
                new PluginDefinition("B.esm", "Starfield.esm")
            }, p_booRestrictionsDisabled: restrictionsDisabled, p_booIgnoreOfficialOrder: true))
            {
                string[] initialActive = context.ActivePluginNames.ToArray();
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = ((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(new string[0],
                    new Dictionary<string, bool>(), new List<IList<string>>
                    {
                        new List<string> { context.PathOf("A.esm"), context.PathOf("BlueprintShips-Starfield.esm") },
                        new List<string> { context.PathOf("B.esm"), context.PathOf("Starfield.esm"), context.PathOf("A.esm") }
                    }, out diagnostics);
                Assert.IsTrue(applied, String.Join("; ", diagnostics.Select(x => x.Message)));
                CollectionAssert.AreEqual(new[] { "BlueprintShips-Starfield.esm", "B.esm", "Starfield.esm", "A.esm" }, context.ManagedPluginNames);
                CollectionAssert.AreEquivalent(initialActive, context.ActivePluginNames);
                Assert.AreEqual(restrictionsDisabled, context.Manager.PluginRestrictionsDisabled);
                Assert.IsFalse(diagnostics.Any(x => x.Kind == PluginValidationIssueKind.InvalidFixedPluginPlacement || x.Kind == PluginValidationIssueKind.MasterBelowDependent));
            }
        }

        /// <summary>The Blueprint correction must preserve protection of other official plugins.</summary>
        [Test]
        public void CollectionOrder_DoesNotMoveOtherProtectedPluginsForCuratorPreference()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("Official.esm") { ProtectedFlag = true }, new PluginDefinition("Mod.esm")
            }, p_booRestrictionsDisabled: true))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                Assert.IsFalse(((ICollectionPluginStateManager)context.Manager).TryReconcileCollectionPluginState(new string[0],
                    new Dictionary<string, bool>(), new List<IList<string>>
                    {
                        new List<string> { context.PathOf("Mod.esm"), context.PathOf("Official.esm") }
                    }, out diagnostics));
                Assert.IsTrue(diagnostics.Any(x => x.Kind == PluginValidationIssueKind.InvalidFixedPluginPlacement && x.Message.Contains("Official.esm")));
                CollectionAssert.AreEqual(new[] { "Official.esm", "Mod.esm" }, context.ManagedPluginNames);
            }
        }

        /// <summary>Unavailable order endpoints must identify the affected plugin instead of returning an empty failure.</summary>
        [Test]
        public void RelativeOrder_MissingPluginProducesDiagnostic()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[] { new PluginDefinition("A.esp") }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                Assert.IsFalse(context.Manager.TrySetRelativePluginOrder(new List<IList<string>>
                {
                    new List<string> { context.PathOf("A.esp"), context.PathOf("Missing.esp") }
                }, out diagnostics));
                Assert.IsTrue(diagnostics.Any(x => x.Message.Contains("Missing.esp")));
                CollectionAssert.AreEqual(new[] { "A.esp" }, context.ManagedPluginNames);
            }
        }

        /// <summary>Newly eligible earlier slots retain priority over older eligible slots, including duplicate constraints.</summary>
        [Test]
        public void RelativeOrder_NewlyReadyEarlierPlugin_PreservesStablePriorityAndUnrelatedSlot()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(new[]
            {
                new PluginDefinition("B.esp"), new PluginDefinition("Unrelated.esp"),
                new PluginDefinition("C.esp"), new PluginDefinition("A.esp"), new PluginDefinition("D.esp")
            }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = context.Manager.TrySetRelativePluginOrder(new List<IList<string>>
                {
                    new List<string> { context.PathOf("A.esp"), context.PathOf("B.esp") },
                    new List<string> { context.PathOf("D.esp"), context.PathOf("C.esp") },
                    new List<string> { context.PathOf("A.esp"), context.PathOf("B.esp") }
                }, out diagnostics);
                Assert.IsTrue(applied);
                CollectionAssert.AreEqual(new[] { "A.esp", "Unrelated.esp", "B.esp", "D.esp", "C.esp" }, context.ManagedPluginNames);
                Assert.AreEqual(0, context.ActivePluginSaveCount);
            }
        }

        [Test]
        public void RelativeOrder_ReordersOnlyConstrainedPluginSlots()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[]
                {
                    new PluginDefinition("A.esp"),
                    new PluginDefinition("Unrelated.esp"),
                    new PluginDefinition("B.esp")
                }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = context.Manager.TrySetRelativePluginOrder(
                    new List<IList<string>>
                    {
                        new List<string> { context.PathOf("B.esp"), context.PathOf("A.esp") }
                    },
                    out diagnostics);

                Assert.IsTrue(applied);
                Assert.AreEqual(0, diagnostics.Count);
                CollectionAssert.AreEqual(new[] { "B.esp", "Unrelated.esp", "A.esp" }, context.ManagedPluginNames);
            }
        }

        [Test]
        public void RelativeOrder_CycleIsRejectedWithoutMutation()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[] { new PluginDefinition("A.esp"), new PluginDefinition("B.esp") }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = context.Manager.TrySetRelativePluginOrder(
                    new List<IList<string>>
                    {
                        new List<string> { context.PathOf("A.esp"), context.PathOf("B.esp") },
                        new List<string> { context.PathOf("B.esp"), context.PathOf("A.esp") }
                    },
                    out diagnostics);

                Assert.IsFalse(applied);
                CollectionAssert.AreEqual(new[] { "A.esp", "B.esp" }, context.ManagedPluginNames);
            }
        }

        [Test]
        public void RelativeOrder_MissingEndpointIsRejectedWithoutMutation()
        {
            using (PluginManagerTestContext context = new PluginManagerTestContext(
                new[] { new PluginDefinition("A.esp"), new PluginDefinition("B.esp") }))
            {
                IList<PluginValidationDiagnostic> diagnostics;
                bool applied = context.Manager.TrySetRelativePluginOrder(
                    new List<IList<string>>
                    {
                        new List<string> { context.PathOf("Missing.esp"), context.PathOf("A.esp") }
                    },
                    out diagnostics);

                Assert.IsFalse(applied);
                CollectionAssert.AreEqual(new[] { "A.esp", "B.esp" }, context.ManagedPluginNames);
            }
        }

        /// <summary>
        /// Describes one plugin and its declared masters for the isolated plugin-manager fixture.
        /// </summary>
        private sealed class PluginDefinition
        {
            /// <summary>
            /// Initializes a plugin definition with an optional master list.
            /// </summary>
            public PluginDefinition(string p_strName, params string[] p_strMasters)
            {
                Name = p_strName;
                Masters = p_strMasters ?? new string[0];
            }

            public string Name { get; private set; }
            public string[] Masters { get; private set; }
            public bool MasterFlag { get; set; }
            public bool BlueprintFlag { get; set; }
            public bool ProtectedFlag { get; set; }
            public bool OfficialFlag { get; set; }
        }

        /// <summary>
        /// Provides an isolated real PluginManager with in-memory serializers and synthetic plugin metadata.
        /// </summary>
        private sealed class PluginManagerTestContext : IDisposable
        {
            private readonly string m_strRoot;
            private readonly Dictionary<string, PluginDefinition> m_dicDefinitions;
            private ActivePluginLog m_aplActivePluginLog;
            private PluginOrderLog m_polPluginOrderLog;

            /// <summary>
            /// Initializes a plugin manager with the supplied plugins and initial active set.
            /// </summary>
            public PluginManagerTestContext(IList<PluginDefinition> p_lstDefinitions, IList<string> p_lstInitiallyActive = null, bool p_booRestrictionsDisabled = false, bool p_booIgnoreOfficialOrder = false, bool starfieldActivation = false, string forcedActivePlugin = null)
            {
                m_strRoot = Path.Combine(Path.GetTempPath(), "NMM-ScriptedPlugin-Reconcile-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(m_strRoot);
                m_dicDefinitions = p_lstDefinitions.ToDictionary(x => PathOf(x.Name), x => x, StringComparer.OrdinalIgnoreCase);

                foreach (string pluginPath in m_dicDefinitions.Keys)
                    File.WriteAllBytes(pluginPath, new byte[] { 0 });

                IPluginFactory factory = InterfaceStub<IPluginFactory>.Create((method, args) =>
                {
                    switch (method.Name)
                    {
                        case "CreatePlugin":
                            PluginDefinition definition;
                            string path = (string)args[0];
                            if (!m_dicDefinitions.TryGetValue(path, out definition))
                                return null;
                            Plugin plugin = new Plugin(path, definition.Name, null);
                            bool isMaster = definition.MasterFlag || String.Equals(Path.GetExtension(definition.Name), ".esm", StringComparison.OrdinalIgnoreCase);
                            plugin.SetMetadata(new PluginMetadata(
                                Path.GetExtension(definition.Name),
                                isMaster ? PluginHeaderFlags.Master : PluginHeaderFlags.None,
                                0,
                                definition.Masters,
                                isMaster,
                                PluginAddressClass.Full,
                                (definition.BlueprintFlag ? PluginSpecialFlags.Blueprint : PluginSpecialFlags.None) |
                                (definition.ProtectedFlag ? PluginSpecialFlags.Official : PluginSpecialFlags.None),
                                PluginParseStatus.Parsed));
                            return plugin;
                        case "GetUpdatedPluginInfo":
                            return null;
                        case "IsActivatiblePluginFile":
                            return File.Exists((string)args[0]) && m_dicDefinitions.ContainsKey((string)args[0]);
                        default:
                            return null;
                    }
                });

                PluginRegistry registry = new PluginRegistry(factory);
                foreach (string pluginPath in m_dicDefinitions.Keys)
                    Assert.IsTrue(registry.RegisterPlugin(pluginPath), "Failed to register test plugin: " + pluginPath);

                HashSet<string> initiallyActive = new HashSet<string>(
                    (p_lstInitiallyActive ?? new string[0]).Select(PathOf),
                    StringComparer.OrdinalIgnoreCase);

                IActivePluginLogSerializer activeSerializer = InterfaceStub<IActivePluginLogSerializer>.Create((method, args) =>
                {
                    switch (method.Name)
                    {
                        case "LoadPluginLog":
                            return initiallyActive.ToList();
                        case "SavePluginLog":
                            ActivePluginSaveCount++;
                            return null;
                        default:
                            return null;
                    }
                });

                IPluginOrderLogSerializer orderSerializer = InterfaceStub<IPluginOrderLogSerializer>.Create((method, args) =>
                {
                    switch (method.Name)
                    {
                        case "LoadPluginOrder":
                            return p_lstDefinitions.Select(x => PathOf(x.Name)).ToList();
                        case "SavePluginOrder":
                            return null;
                        default:
                            return null;
                    }
                });

                IPluginOrderValidator orderValidator = InterfaceStub<IPluginOrderValidator>.Create((method, args) =>
                {
                    if (method.Name == "ValidateOrder")
                        return true;
                    return null;
                });

                PluginManagementPolicy policy = new PluginManagementPolicy { IgnoreOfficialPluginOrder = p_booIgnoreOfficialOrder, UseStarfieldActivationRules = starfieldActivation };
                foreach (PluginDefinition definition in p_lstDefinitions.Where(x => x.ProtectedFlag || x.OfficialFlag)) policy.AddOfficialPlugin(definition.Name);
                if (forcedActivePlugin != null) policy.AddForcedActivePlugin(forcedActivePlugin);
                IGameMode gameMode = InterfaceStub<IGameMode>.Create((method, args) =>
                {
                    switch (method.Name)
                    {
                        case "get_PluginManagementPolicy":
                            return policy;
                        case "get_PluginDirectory":
                            return m_strRoot;
                        case "get_OrderedCriticalPluginNames":
                            return new string[0];
                        case "get_OrderedOfficialUnmanagedPluginNames":
                            return p_lstDefinitions.Where(x => x.ProtectedFlag).Select(x => x.Name).ToArray();
                        case "get_MaxAllowedActivePluginsCount":
                            return 0;
                        case "IsCriticalPlugin":
                            PluginDefinition protectedDefinition;
                            return m_dicDefinitions.TryGetValue(((Plugin)args[0]).Filename, out protectedDefinition) && protectedDefinition.ProtectedFlag;
                        case "GetModFormatAdjustedPath":
                            return args[1];
                        default:
                            return null;
                    }
                });

                try
                {
                    m_aplActivePluginLog = ActivePluginLog.Initialize(registry, activeSerializer);
                    m_polPluginOrderLog = PluginOrderLog.Initialize(registry, orderSerializer, orderValidator);
                    Manager = PluginManager.Initialize(gameMode, registry, m_aplActivePluginLog, m_polPluginOrderLog, orderValidator, p_booRestrictionsDisabled);
                    ActivePluginSaveCount = 0;
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            /// <summary>
            /// Gets the real plugin manager under test.
            /// </summary>
            public IPluginManager Manager { get; private set; }

            /// <summary>
            /// Gets the number of persisted active-plugin updates performed after fixture initialization.
            /// </summary>
            public int ActivePluginSaveCount { get; private set; }

            /// <summary>
            /// Gets the current authoritative managed plugin order.
            /// </summary>
            public IList<string> ManagedPluginNames
            {
                get
                {
                    return Manager.ManagedPlugins
                        .Where(x => x != null)
                        .OrderBy(x => Manager.GetPluginOrderIndex(x))
                        .Select(x => Path.GetFileName(x.Filename))
                        .ToList();
                }
            }

            /// <summary>
            /// Gets the active plugin filenames after the latest reconciliation.
            /// </summary>
            public IList<string> ActivePluginNames
            {
                get
                {
                    return Manager.ActivePlugins
                        .Where(x => x != null)
                        .Select(x => Path.GetFileName(x.Filename))
                        .ToList();
                }
            }

            /// <summary>
            /// Resolves a test plugin filename to its physical fixture path.
            /// </summary>
            public string PathOf(string p_strPluginName)
            {
                return Path.Combine(m_strRoot, p_strPluginName);
            }

            /// <summary>
            /// Releases plugin-management singletons and removes the temporary fixture files.
            /// </summary>
            public void Dispose()
            {
                if (Manager != null)
                {
                    Manager.Release();
                    Manager = null;
                }
                if (m_polPluginOrderLog != null)
                {
                    m_polPluginOrderLog.Release();
                    m_polPluginOrderLog = null;
                }
                if (m_aplActivePluginLog != null)
                {
                    m_aplActivePluginLog.Release();
                    m_aplActivePluginLog = null;
                }
                if (Directory.Exists(m_strRoot))
                    Directory.Delete(m_strRoot, true);
            }
        }
    }
}
