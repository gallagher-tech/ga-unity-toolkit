using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace GAToolkit.EditorTools.Integrations
{
    /// <summary>
    /// One window for every optional third-party integration that GA packages register.
    ///
    /// Opens on its own when GAIntegrations detects a package being added, removed or updated,
    /// and any time from Tools > GA > Integrations. Each row shows the package, its version,
    /// what changed, and an Enable / Disable button for its adapter.
    ///
    /// Enabling or disabling changes a scripting define, which makes Unity recompile every
    /// script. The window follows that recompile itself (progress bar, then a result line) so
    /// the user can see what is happening without leaving it. The short "Reload Script
    /// Assemblies" bar Unity shows at the very end belongs to the editor and cannot be hidden.
    /// </summary>
    public sealed class GAIntegrationsWindow : EditorWindow
    {
        private enum Phase { Idle, Compiling, Reloading }

        private List<GAIntegrationStatus> statuses;
        private Vector2 scroll;

        // Serialized so they survive the domain reload that follows Enable / Disable.
        [SerializeField] private bool awaitingReload;
        [SerializeField] private string pendingAction;
        [SerializeField] private string resultMessage;
        [SerializeField] private MessageType resultType;

        // Only needed while compiling; reset by the reload, which is fine.
        private Phase phase;
        private int compiledAssemblies;
        private int totalAssemblies;
        private bool compileHadErrors;
        private double reloadingSince;

        [MenuItem("Tools/GA/Integrations")]
        private static void OpenFromMenu() => Open(GAIntegrations.Refresh(openWindowOnChange: false));

        public static void Open(List<GAIntegrationStatus> current)
        {
            var window = GetWindow<GAIntegrationsWindow>(true, "GA Toolkit: Integrations", true);
            window.statuses = current;
            window.minSize = new Vector2(480, 260);
            window.Show();
        }

        #region Compile tracking

        private void OnEnable()
        {
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
            EditorApplication.update += OnEditorUpdate;

            // Back from the reload that Enable / Disable caused: report the result.
            if (awaitingReload && !EditorApplication.isCompiling)
                Finish($"{pendingAction}. Scripts recompiled.", MessageType.Info);
        }

        private void OnDisable()
        {
            CompilationPipeline.compilationStarted -= OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompiled;
            CompilationPipeline.compilationFinished -= OnCompilationFinished;
            EditorApplication.update -= OnEditorUpdate;
        }

        private void OnCompilationStarted(object context)
        {
            if (!awaitingReload) return;
            phase = Phase.Compiling;
            compiledAssemblies = 0;
            compileHadErrors = false;
            // A define change recompiles every assembly in the project.
            totalAssemblies = Mathf.Max(1, CompilationPipeline.GetAssemblies(AssembliesType.Editor).Length);
            Repaint();
        }

        private void OnAssemblyCompiled(string assemblyPath, CompilerMessage[] messages)
        {
            if (!awaitingReload) return;
            compiledAssemblies++;
            if (messages.Any(m => m.type == CompilerMessageType.Error))
                compileHadErrors = true;
            Repaint();
        }

        private void OnCompilationFinished(object context)
        {
            if (!awaitingReload) return;
            if (compileHadErrors)
            {
                Finish($"{pendingAction}, but scripts have compile errors. See the Console.", MessageType.Error);
                return;
            }
            phase = Phase.Reloading;
            reloadingSince = EditorApplication.timeSinceStartup;
            Repaint();
        }

        private void OnEditorUpdate()
        {
            if (!awaitingReload) return;

            // A define change that produced identical assemblies finishes without a reload.
            if (phase == Phase.Reloading && !EditorApplication.isCompiling &&
                EditorApplication.timeSinceStartup - reloadingSince > 3.0)
            {
                Finish($"{pendingAction}.", MessageType.Info);
                return;
            }
            Repaint();
        }

        private void Begin(string action)
        {
            awaitingReload = true;
            pendingAction = action;
            resultMessage = null;
            phase = Phase.Compiling;
            compiledAssemblies = 0;
            totalAssemblies = 0;
        }

        private void Finish(string message, MessageType type)
        {
            awaitingReload = false;
            phase = Phase.Idle;
            resultMessage = message;
            resultType = type;
            statuses = null; // re-read after the change
            Repaint();
        }

        #endregion

        private void OnGUI()
        {
            // Statuses are not serialized, so after a script reload (e.g. right after Enable)
            // re-read them. Change badges reset at that point, which is expected.
            if (statuses == null)
                statuses = GAIntegrations.Refresh(openWindowOnChange: false);

            EditorGUILayout.HelpBox(
                "GA packages connect to these third-party packages through optional adapters. " +
                "An adapter only compiles once it is enabled here, and is disabled automatically " +
                "if its package is removed.",
                MessageType.Info);

            bool busy = awaitingReload || EditorApplication.isCompiling;

            if (statuses.Count == 0)
            {
                EditorGUILayout.LabelField("No GA integrations are registered in this project.");
            }
            else
            {
                scroll = EditorGUILayout.BeginScrollView(scroll);
                using (new EditorGUI.DisabledScope(busy))
                {
                    foreach (var status in statuses)
                        DrawRow(status);
                }
                EditorGUILayout.EndScrollView();
            }

            GUILayout.FlexibleSpace();
            DrawProgress();

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(busy))
                {
                    if (GUILayout.Button("Done", GUILayout.Width(90)))
                        Close();
                }
            }
        }

        private void DrawProgress()
        {
            if (awaitingReload)
            {
                float fraction;
                string label;
                switch (phase)
                {
                    case Phase.Reloading:
                        fraction = 1f;
                        label = "Reloading scripts…";
                        break;
                    case Phase.Compiling when totalAssemblies > 0:
                        fraction = Mathf.Clamp01((float)compiledAssemblies / totalAssemblies);
                        label = $"Compiling scripts… {Mathf.Min(compiledAssemblies, totalAssemblies)} / {totalAssemblies}";
                        break;
                    default:
                        fraction = 0f;
                        label = "Waiting for Unity to start compiling…";
                        break;
                }
                EditorGUILayout.LabelField(pendingAction, EditorStyles.miniBoldLabel);
                Rect bar = GUILayoutUtility.GetRect(18, 18, GUILayout.ExpandWidth(true));
                EditorGUI.ProgressBar(bar, fraction, label);
                EditorGUILayout.Space(4);
            }
            else if (!string.IsNullOrEmpty(resultMessage))
            {
                EditorGUILayout.HelpBox(resultMessage, resultType);
            }
        }

        private void DrawRow(GAIntegrationStatus status)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(status.Info.DisplayName, EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label(status.Installed ? (status.Version ?? "installed") : "not installed", EditorStyles.miniLabel);

                    string badge = Badge(status.Change);
                    if (badge != null)
                        GUILayout.Label(badge, EditorStyles.miniBoldLabel);
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(status.Info.Enables, EditorStyles.wordWrappedMiniLabel);
                    GUILayout.FlexibleSpace();

                    if (status.Enabled)
                    {
                        GUILayout.Label("Enabled ✓", EditorStyles.miniBoldLabel);
                        if (GUILayout.Button("Disable", GUILayout.Width(80)))
                        {
                            Begin($"Disabled {status.Info.DisplayName} adapter");
                            GAIntegrations.SetDefine(status.Info.Define, false);
                            status.Enabled = false;
                        }
                    }
                    else
                    {
                        using (new EditorGUI.DisabledScope(!status.Installed))
                        {
                            if (GUILayout.Button("Enable", GUILayout.Width(80)))
                            {
                                Begin($"Enabled {status.Info.DisplayName} adapter");
                                GAIntegrations.SetDefine(status.Info.Define, true);
                                status.Enabled = true;
                            }
                        }
                    }
                }

                if (status.Change == GAIntegrationChange.Updated && status.Enabled)
                    EditorGUILayout.HelpBox("This package was updated. Check that the adapter still behaves as expected.", MessageType.Warning);
                else if (status.Change == GAIntegrationChange.Removed)
                    EditorGUILayout.HelpBox("This package was removed, so its adapter was disabled automatically.", MessageType.Info);
            }
        }

        private static string Badge(GAIntegrationChange change)
        {
            switch (change)
            {
                case GAIntegrationChange.Added: return "NEW";
                case GAIntegrationChange.Removed: return "REMOVED";
                case GAIntegrationChange.Updated: return "UPDATED";
                default: return null;
            }
        }
    }
}
