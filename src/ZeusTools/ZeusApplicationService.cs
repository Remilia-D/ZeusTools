using System;
using System.Collections.Generic;
using System.IO;

namespace ZeusTweaker
{
    /// <summary>
    /// Shared application entry point for directory inspection and feature services.
    /// Feature-specific plans remain owned by their domain services, while file and
    /// process boundaries are supplied consistently by this facade.
    /// </summary>
    public sealed class ZeusApplicationService
    {
        private readonly string targetDirectory;
        private readonly IModelFileOperations files;
        internal IModelFileOperations OperationFiles { get { return files; } }
        private readonly IGameProcessInspector gameProcesses;
        private ModelCapabilityCatalog modelCapabilities;
        private ModelCapabilityCatalog modelEvidenceCapabilities;
        private ModelTrialCapabilityCatalog modelTrialCapabilities;
        private ModelFieldSchema modelFieldSchema;
        private ModelDisplayCatalog modelDisplayCatalog;
        private ExecutablePatchCatalog executableCatalog;
        private GameVersionIdentityCatalog versionIdentityCatalog;
        private ModelEditBatchService modelBatchEditor;
        private ModelCapabilityCatalog modelBatchCatalog;
        private ModelFieldSchema modelBatchSchema;
        private ModelQuickToggleService modelQuickToggleService;
        private ModelEditBatchService quickToggleModelBatchEditor;
        private ModelCapabilityCatalog quickToggleCatalog;
        private ModelFieldSchema quickToggleSchema;
        private ExecutablePatchService executableEditor;
        private ExecutablePatchCatalog executableEditorCatalog;
        private GameVersionIdentity lastInspectedIdentity;
        private UnifiedPendingChanges pendingChanges;

        internal UnifiedPendingChanges PendingChanges
        {
            get
            {
                if (pendingChanges == null) pendingChanges = new UnifiedPendingChanges(this);
                if (modelBatchEditor != null) pendingChanges.BindModel(modelBatchEditor);
                return pendingChanges;
            }
        }

        public string TargetDirectory { get { return targetDirectory; } }

        internal bool HasUnappliedDrafts
        {
            get { return (pendingChanges != null && pendingChanges.HasChanges) || (modelBatchEditor != null && modelBatchEditor.HasUnappliedDrafts) ||
                (quickToggleModelBatchEditor != null && quickToggleModelBatchEditor.HasUnappliedDrafts) ||
                (executableEditor != null && executableEditor.HasUnappliedDrafts); }
        }

        public ZeusApplicationService(string targetDirectory)
            : this(targetDirectory, new PhysicalModelFileOperations(), new WindowsGameProcessInspector())
        {
        }

        public ZeusApplicationService(string targetDirectory, IModelFileOperations files, IGameProcessInspector gameProcesses)
        {
            if (String.IsNullOrWhiteSpace(targetDirectory)) throw new ArgumentException("必须选择游戏目录。", "targetDirectory");
            if (files == null || gameProcesses == null) throw new ArgumentNullException();
            this.targetDirectory = Path.GetFullPath(targetDirectory);
            this.files = files;
            this.gameProcesses = gameProcesses;
        }

        public DirectoryInspectionResult InspectTarget()
        {
            return GameDirectoryService.Inspect(targetDirectory);
        }

        public ModelCapabilityCatalog LoadModelCapabilities()
        {
            if (modelCapabilities == null)
            {
                if (modelEvidenceCapabilities == null) modelEvidenceCapabilities = ModelCapabilityCatalog.LoadEmbedded();
                modelCapabilities = modelEvidenceCapabilities.WithTrialCapabilities(LoadModelTrialCapabilities());
            }
            return modelCapabilities;
        }

        public ModelTrialCapabilityCatalog LoadModelTrialCapabilities()
        {
            if (modelTrialCapabilities == null)
            {
                if (modelEvidenceCapabilities == null) modelEvidenceCapabilities = ModelCapabilityCatalog.LoadEmbedded();
                modelTrialCapabilities = new ModelTrialCapabilityCatalog(LoadModelFieldSchema(), modelEvidenceCapabilities);
            }
            return modelTrialCapabilities;
        }

        public ModelFieldSchema LoadModelFieldSchema()
        {
            if (modelFieldSchema == null) modelFieldSchema = ModelFieldSchema.LoadEmbedded();
            return modelFieldSchema;
        }

        public ModelDisplayCatalog LoadModelDisplayCatalog()
        {
            if (modelDisplayCatalog == null) modelDisplayCatalog = ModelDisplayCatalog.LoadEmbedded();
            return modelDisplayCatalog;
        }

        public ExecutablePatchCatalog LoadExecutablePatchCatalog()
        {
            if (executableCatalog == null)
            {
                GameVersionIdentity identity = InspectVersionIdentity();
                if (identity != null && identity.Family == GameVersionFamily.ChineseCompact)
                {
                    executableCatalog = ExecutablePatchCatalog.ForChineseCompact(
                        !String.IsNullOrEmpty(identity.BaselineSha256) ? identity.BaselineSha256 : ExecutablePatchCatalog.ChineseCompactBaselineSha256);
                }
                else
                {
                    executableCatalog = identity != null && identity.Family == GameVersionFamily.EngGog
                        ? ExecutablePatchCatalog.ForEngGog(identity.BaselineSha256)
                        : ExecutablePatchCatalog.ForEngGog();
                }
            }
            return executableCatalog;
        }

        public ExecutablePatchCatalog LoadExecutablePatchCatalog(GameVersionFamily family)
        {
            if (family == GameVersionFamily.ChineseCompact)
            {
                GameVersionIdentity identity = InspectVersionIdentity();
                return ExecutablePatchCatalog.ForChineseCompact(
                    (identity != null && !String.IsNullOrEmpty(identity.BaselineSha256)) ? identity.BaselineSha256 : ExecutablePatchCatalog.ChineseCompactBaselineSha256);
            }
            GameVersionIdentity englishIdentity = InspectVersionIdentity();
            return englishIdentity != null && englishIdentity.Family == GameVersionFamily.EngGog
                ? ExecutablePatchCatalog.ForEngGog(englishIdentity.BaselineSha256)
                : ExecutablePatchCatalog.ForEngGog();
        }

        public GameVersionIdentityCatalog LoadVersionIdentityCatalog()
        {
            if (versionIdentityCatalog == null) versionIdentityCatalog = GameVersionIdentityCatalog.LoadEmbedded();
            return versionIdentityCatalog;
        }

        public GameVersionIdentity InspectVersionIdentity()
        {
            string exePath = Path.Combine(targetDirectory, "Zeus.exe");
            GameVersionIdentity identity;
            try { identity = GameVersionIdentityService.InspectExecutable(exePath, files, gameProcesses, LoadVersionIdentityCatalog()); }
            catch (Exception error)
            {
                if (HasUnappliedDrafts) PendingChanges.InvalidateForExternalIdentity("游戏身份无法重新核验；待执行目标已保留，请显式放弃后重新选择目录。原因：" + error.Message);
                throw;
            }
            if (lastInspectedIdentity != null)
            {
                if (!String.Equals(ModelBindingKey(lastInspectedIdentity), ModelBindingKey(identity),
                    StringComparison.OrdinalIgnoreCase))
                {
                    if (HasUnappliedDrafts)
                    {
                        string reason = "游戏版本或数值绑定已变化；待执行目标已保留。请显式放弃后重新选择目录，禁止对新身份执行旧目标。";
                        PendingChanges.InvalidateForExternalIdentity(reason);
                        throw new InvalidOperationException(reason);
                    }
                    InvalidateTargetBoundServices();
                }
                else if (!String.Equals(lastInspectedIdentity.Sha256, identity.Sha256,
                    StringComparison.OrdinalIgnoreCase))
                    InvalidateExecutableServices(identity.Sha256);
            }
            lastInspectedIdentity = identity;
            return identity;
        }

        public ModelEditService CreateModelEditor(ModelCapabilityCatalog catalog)
        {
            return new ModelEditService(targetDirectory, catalog, files, gameProcesses);
        }

        public ModelEditService CreateModelEditor(ModelCapabilityCatalog catalog, string capabilityId)
        {
            return new ModelEditService(targetDirectory, catalog, capabilityId, files, gameProcesses);
        }

        public ModelEditBatchService CreateModelBatchEditor(ModelCapabilityCatalog catalog)
        {
            return CreateModelBatchEditor(catalog, LoadModelFieldSchema());
        }

        public ModelEditBatchService CreateModelBatchEditor(ModelCapabilityCatalog catalog, ModelFieldSchema schema)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (schema == null) throw new ArgumentNullException("schema");
            if (modelBatchEditor == null || !Object.ReferenceEquals(modelBatchCatalog, catalog) ||
                !Object.ReferenceEquals(modelBatchSchema, schema))
            {
                if (modelBatchEditor != null) modelBatchEditor.DiscardDraft();
                modelBatchEditor = new ModelEditBatchService(targetDirectory, catalog, files, gameProcesses, schema);
                modelBatchCatalog = catalog;
                modelBatchSchema = schema;
                ClearQuickToggleService();
            }
            PendingChanges.BindModel(modelBatchEditor);
            return modelBatchEditor;
        }

        public ModelQuickToggleService CreateModelQuickToggleService(ModelCapabilityCatalog catalog,
            ModelFieldSchema schema)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (schema == null) throw new ArgumentNullException("schema");
            ModelEditBatchService editor = CreateModelBatchEditor(catalog, schema);
            if (modelQuickToggleService == null || !Object.ReferenceEquals(quickToggleModelBatchEditor, editor) ||
                !Object.ReferenceEquals(quickToggleCatalog, catalog) || !Object.ReferenceEquals(quickToggleSchema, schema))
            {
                modelQuickToggleService = new ModelQuickToggleService(editor);
                quickToggleModelBatchEditor = editor;
                quickToggleCatalog = catalog;
                quickToggleSchema = schema;
            }
            PendingChanges.BindQuick(modelQuickToggleService);
            return modelQuickToggleService;
        }

        /// <summary>
        /// Drops state bound to the selected game identity. Embedded schemas,
        /// translations, version data, and baseline evidence remain reusable.
        /// Current Model values are always reread by the returned services.
        /// </summary>
        public void InvalidateTargetBoundServices()
        {
            DiscardSharedDrafts();
            modelBatchEditor = null;
            modelBatchCatalog = null;
            modelBatchSchema = null;
            modelCapabilities = null;
            ClearQuickToggleService();
            InvalidateExecutableServices();
        }

        private void InvalidateExecutableServices()
        {
            if (executableEditor != null) executableEditor.DiscardDraft();
            executableEditor = null;
            executableEditorCatalog = null;
            executableCatalog = null;
        }

        private void InvalidateExecutableServices(string currentExecutableSha256)
        {
            bool keepCurrentExecutableDraft = executableEditor != null &&
                executableEditor.ReconcileObservedExecutable(currentExecutableSha256);
            if (!keepCurrentExecutableDraft)
            {
                if (executableEditor != null) executableEditor.DiscardDraft();
                executableEditor = null;
                executableEditorCatalog = null;
                executableCatalog = null;
            }
        }

        internal ModelEditBatchService CreateIsolatedModelBatchEditor(ModelCapabilityCatalog catalog,
            ModelFieldSchema schema)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            return new ModelEditBatchService(targetDirectory, catalog, files, gameProcesses, schema);
        }

        internal void ReconcileVerifiedModelPlan(ModelEditBatchService source, ModelEditBatchPlan plan)
        {
            // Called only after the unified transaction and its readback succeeded.
            if (plan != null && modelBatchEditor != null && !Object.ReferenceEquals(modelBatchEditor, source))
                modelBatchEditor.AcceptVerifiedExternalPlan(plan, false);
        }

        public ModelFieldInventoryService CreateModelInventory(ModelCapabilityCatalog catalog, ModelFieldSchema schema)
        {
            return new ModelFieldInventoryService(targetDirectory, schema, catalog, files);
        }

        public ExecutablePatchService CreateExecutableEditor(ExecutablePatchCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (executableEditor == null || !Object.ReferenceEquals(executableEditorCatalog, catalog))
            {
                executableEditor = new ExecutablePatchService(targetDirectory, catalog, files, gameProcesses);
                executableEditorCatalog = catalog;
            }
            return executableEditor;
        }

        internal ExecutablePatchService CreateIsolatedExecutableEditor(ExecutablePatchCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            return ExecutablePatchService.CreateWithPackagedResolutionCandidates(
                targetDirectory, catalog, files, gameProcesses);
        }

        public GameFileTransaction CreateFileTransaction()
        {
            return new GameFileTransaction(targetDirectory, files, gameProcesses);
        }

        public ZeusUserProfileService CreateUserProfileService(bool resolutionCandidateTesting)
        {
            return new ZeusUserProfileService(this, resolutionCandidateTesting);
        }

        public ZeusUserProfileService CreateUserProfileService(bool resolutionCandidateTesting,
            bool productionCandidateTesting)
        {
            return new ZeusUserProfileService(this, resolutionCandidateTesting, productionCandidateTesting);
        }





        public void DiscardSharedDrafts()
        {
            if (pendingChanges != null) pendingChanges.DiscardAll();
            if (modelBatchEditor != null) modelBatchEditor.DiscardDraft();
            if (executableEditor != null) executableEditor.DiscardDraft();
        }

        private void ClearQuickToggleService()
        {
            modelQuickToggleService = null;
            quickToggleModelBatchEditor = null;
            quickToggleCatalog = null;
            quickToggleSchema = null;
        }

        internal static string ModelBindingKey(GameVersionIdentity identity)
        {
            if (identity == null) return String.Empty;
            return identity.Family.ToString() + "|" + identity.SupportsModelEditing + "|" +
                identity.SupportsPoseidonExpansion + "|" + ModelEditionBinding(identity) + "|" +
                ModelBaselineBinding(identity);
        }

        private static string ModelEditionBinding(GameVersionIdentity identity)
        {
            switch (identity.Family)
            {
                case GameVersionFamily.EngGog: return "ENG GOG";
                case GameVersionFamily.ChineseCompact: return "波塞冬汉化版 compact";
                case GameVersionFamily.ChineseB042: return "波塞冬汉化版 b042";
                case GameVersionFamily.OfficialChinese: return "宙斯官方中文版";
                default: return identity.Edition ?? String.Empty;
            }
        }

        private static string ModelBaselineBinding(GameVersionIdentity identity)
        {
            GameVersionIdentityCatalog identities = GameVersionIdentityService.GetDefaultCatalog();
            if (String.Equals(identity.ManifestSource, "states", StringComparison.OrdinalIgnoreCase))
            {
                GameVersionIdentity registered = identities.Find(identity.Sha256);
                if (IsRegisteredModelBaseline(identity, registered)) return CanonicalModelBaseline(identity);
                return identity.BaselineSha256 ?? String.Empty;
            }

            GameVersionIdentity baseline = identities.Find(identity.BaselineSha256);
            if (IsRegisteredModelBaseline(identity, baseline)) return CanonicalModelBaseline(baseline);
            return identity.BaselineSha256 ?? String.Empty;
        }

        private static bool IsRegisteredModelBaseline(GameVersionIdentity identity, GameVersionIdentity candidate)
        {
            return identity != null && candidate != null &&
                String.Equals(candidate.ManifestSource, "states", StringComparison.OrdinalIgnoreCase) &&
                candidate.Family == identity.Family &&
                candidate.SupportsModelEditing == identity.SupportsModelEditing &&
                candidate.SupportsPoseidonExpansion == identity.SupportsPoseidonExpansion &&
                String.Equals(ModelEditionBinding(identity), ModelEditionBinding(candidate), StringComparison.Ordinal);
        }

        private static string CanonicalModelBaseline(GameVersionIdentity identity)
        {
            if (identity.Family == GameVersionFamily.EngGog) return ExecutablePatchCatalog.EngGogBaselineSha256;
            if (identity.Family == GameVersionFamily.ChineseCompact) return ExecutablePatchCatalog.ChineseCompactBaselineSha256;
            return identity.BaselineSha256 ?? String.Empty;
        }

        internal void ReconcileManagedRestore(IEnumerable<string> restoredFiles)
        {
            if (restoredFiles == null) throw new ArgumentNullException("restoredFiles");
            List<string> restored = new List<string>(restoredFiles);
            if (modelBatchEditor != null)
                modelBatchEditor.ReconcileRestoredFiles(restored);
            if (executableEditor != null && restored.Exists(path => String.Equals(path.Replace('\\', '/'), "Zeus.exe", StringComparison.OrdinalIgnoreCase)))
                executableEditor.AcceptManagedRestore();
        }
    }
}
