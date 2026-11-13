using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Compilation;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace GAToolkit.EditorTools.Integrations
{
    /// <summary>What changed about an integration since the last check on this machine.</summary>
    public enum GAIntegrationChange { None, Added, Removed, Updated }

    /// <summary>The current state of one registered integration.</summary>
    public sealed class GAIntegrationStatus
    {
        public GAIntegrationAttribute Info;
        public bool Installed;
        public string Version;
        public bool Enabled;
        public GAIntegrationChange Change;
    }

    /// <summary>
    /// Detects third-party packages that GA packages have adapters for, and manages the scripting
    /// defines that switch those adapters on.
    ///
    /// Runs after every script reload and whenever an asmdef or package.json is imported or
    /// deleted. It compares what is installed now against a snapshot of what it saw last time,
    /// stored per machine in Library/, and opens the Integrations window only when something
    /// changed: a package was added, removed or updated.
    ///
    /// Enabling an adapter is always the user's choice (a button in the window). Disabling is
    /// automatic when the package disappears: a define left behind for a missing package would
    /// make the adapter fail to compile and block Play mode for the whole project.
    ///
    /// This class never references any third-party type, so it keeps compiling even when an
    /// adapter assembly is broken.
    /// </summary>
    [InitializeOnLoad]
    public static class GAIntegrations
    {
        private const string SnapshotPath = "Library/GAToolkit/IntegrationsSnapshot.json";

        static GAIntegrations()
        {
            EditorApplication.delayCall += () => Refresh(openWindowOnChange: true);
        }

        /// <summary>
        /// Re-checks every registered integration, auto-disables adapters whose package is gone,
        /// saves the snapshot, and optionally opens the window if anything changed.
        /// </summary>
        public static List<GAIntegrationStatus> Refresh(bool openWindowOnChange)
        {
            var statuses = new List<GAIntegrationStatus>();
            var registrations = GetRegistrations();
            if (registrations.Count == 0)
                return statuses;

            var compiledAssemblies = new HashSet<string>(CompilationPipeline.GetAssemblies().Select(a => a.name));
            var snapshot = LoadSnapshot();
            bool anyChange = false;

            foreach (var registration in registrations)
            {
                var status = new GAIntegrationStatus
                {
                    Info = registration,
                    Installed = compiledAssemblies.Contains(registration.DetectAssembly),
                    Enabled = IsDefineEnabled(registration.Define),
                };
                status.Version = status.Installed ? FindVersion(registration.DetectAssembly) : null;

                snapshot.TryGetValue(registration.Id, out var previous);
                bool wasInstalled = previous != null && previous.installed;

                if (status.Installed && !wasInstalled)
                    status.Change = GAIntegrationChange.Added;
                else if (!status.Installed && wasInstalled)
                    status.Change = GAIntegrationChange.Removed;
                else if (status.Installed && previous != null && previous.version != status.Version)
                    status.Change = GAIntegrationChange.Updated;

                // Safety: never leave an adapter switched on for a package that is not there.
                if (!status.Installed && status.Enabled)
                {
                    SetDefine(registration.Define, false);
                    status.Enabled = false;
                    status.Change = GAIntegrationChange.Removed;
                    Debug.Log($"[GA Integrations] {registration.DisplayName} is no longer installed. " +
                              $"Disabled \"{registration.Enables}\" (removed {registration.Define}).");
                }

                if (status.Installed && status.Enabled)
                    EnsureTags(registration);

                if (status.Change != GAIntegrationChange.None)
                    anyChange = true;

                statuses.Add(status);
            }

            SaveSnapshot(statuses);

            if (anyChange && openWindowOnChange && !Application.isBatchMode)
                GAIntegrationsWindow.Open(statuses);

            return statuses;
        }

        /// <summary>Every [assembly: GAIntegration] found in the loaded assemblies.</summary>
        public static List<GAIntegrationAttribute> GetRegistrations()
        {
            return AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(ReadRegistrations)
                .GroupBy(r => r.Id)
                .Select(g => g.First())
                .OrderBy(r => r.DisplayName)
                .ToList();
        }

        private static IEnumerable<GAIntegrationAttribute> ReadRegistrations(System.Reflection.Assembly assembly)
        {
            try { return assembly.GetCustomAttributes<GAIntegrationAttribute>().ToList(); }
            catch { return Enumerable.Empty<GAIntegrationAttribute>(); }
        }

        #region Scripting defines

        /// <summary>
        /// The build targets an integration define is written to: the active one, plus
        /// Standalone (where GA interactives ship) if that is not already the active one.
        /// </summary>
        private static IEnumerable<NamedBuildTarget> DefineTargets()
        {
            var active = ActiveTarget;
            yield return active;
            if (active != NamedBuildTarget.Standalone)
                yield return NamedBuildTarget.Standalone;
        }

        private static NamedBuildTarget ActiveTarget =>
            NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget));

        public static bool IsDefineEnabled(string define)
        {
            PlayerSettings.GetScriptingDefineSymbols(ActiveTarget, out string[] defines);
            return defines.Contains(define);
        }

        /// <summary>Adds or removes a define. Unity recompiles scripts afterwards.</summary>
        public static void SetDefine(string define, bool enabled)
        {
            foreach (var target in DefineTargets())
            {
                PlayerSettings.GetScriptingDefineSymbols(target, out string[] defines);
                var list = defines.ToList();
                bool changed = enabled ? AddIfMissing(list, define) : list.Remove(define);
                if (changed)
                    PlayerSettings.SetScriptingDefineSymbols(target, list.ToArray());
            }
        }

        private static bool AddIfMissing(List<string> list, string value)
        {
            if (list.Contains(value)) return false;
            list.Add(value);
            return true;
        }

        #endregion

        #region Tags

        /// <summary>
        /// Adds any of the integration's RequiredTags that the project does not have yet.
        /// Safe to call repeatedly; does nothing when every tag already exists.
        /// </summary>
        public static void EnsureTags(GAIntegrationAttribute registration)
        {
            if (registration.RequiredTags == null || registration.RequiredTags.Length == 0)
                return;

            var missing = registration.RequiredTags
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Except(UnityEditorInternal.InternalEditorUtility.tags)
                .Distinct()
                .ToList();
            if (missing.Count == 0)
                return;

            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            if (assets == null || assets.Length == 0)
                return;

            var tagManager = new SerializedObject(assets[0]);
            var tags = tagManager.FindProperty("tags");
            foreach (string tag in missing)
            {
                tags.InsertArrayElementAtIndex(tags.arraySize);
                tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
            }
            tagManager.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();

            Debug.Log($"[GA Integrations] Added tag(s) required by {registration.DisplayName}: {string.Join(", ", missing)}.");
        }

        #endregion

        #region Version lookup

        [Serializable]
        private class PackageJson { public string version; }

        /// <summary>
        /// Version of the package that owns an assembly. Uses the Package Manager when the package
        /// is a UPM package (e.g. COZY), otherwise the nearest package.json above the asmdef
        /// (e.g. Stylized Water 3 imported into Assets/). Null if neither is found.
        /// </summary>
        private static string FindVersion(string assemblyName)
        {
            string asmdefPath = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assemblyName);
            if (string.IsNullOrEmpty(asmdefPath))
                return null;

            var package = PackageInfo.FindForAssetPath(asmdefPath);
            if (package != null)
                return package.version;

            string directory = Path.GetDirectoryName(asmdefPath)?.Replace('\\', '/');
            while (!string.IsNullOrEmpty(directory) && directory.Contains('/'))
            {
                string packageJsonPath = directory + "/package.json";
                if (File.Exists(packageJsonPath))
                {
                    try
                    {
                        string version = JsonUtility.FromJson<PackageJson>(File.ReadAllText(packageJsonPath)).version;
                        if (!string.IsNullOrEmpty(version))
                            return version;
                    }
                    catch { /* unreadable package.json - keep looking upwards */ }
                }
                directory = Path.GetDirectoryName(directory)?.Replace('\\', '/');
            }
            return null;
        }

        #endregion

        #region Snapshot

        [Serializable]
        private class SnapshotEntry { public string id; public bool installed; public string version; }

        [Serializable]
        private class Snapshot { public List<SnapshotEntry> entries = new List<SnapshotEntry>(); }

        private static Dictionary<string, SnapshotEntry> LoadSnapshot()
        {
            try
            {
                if (File.Exists(SnapshotPath))
                {
                    var snapshot = JsonUtility.FromJson<Snapshot>(File.ReadAllText(SnapshotPath));
                    if (snapshot?.entries != null)
                        return snapshot.entries.Where(e => e.id != null).GroupBy(e => e.id).ToDictionary(g => g.Key, g => g.First());
                }
            }
            catch { /* corrupt snapshot - treat as first run */ }
            return new Dictionary<string, SnapshotEntry>();
        }

        private static void SaveSnapshot(List<GAIntegrationStatus> statuses)
        {
            var snapshot = new Snapshot
            {
                entries = statuses.Select(s => new SnapshotEntry { id = s.Info.Id, installed = s.Installed, version = s.Version }).ToList()
            };
            Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath));
            File.WriteAllText(SnapshotPath, JsonUtility.ToJson(snapshot, true));
        }

        #endregion
    }

    /// <summary>
    /// Re-checks integrations when packages are imported or removed. Script reloads are already
    /// covered by GAIntegrations' static constructor; this catches the case where removing a
    /// package leaves the project with compile errors, so no reload ever happens.
    /// </summary>
    internal class GAIntegrationsPostprocessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool packagesChanged = imported.Concat(deleted).Concat(moved).Concat(movedFrom)
                .Any(path => path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) ||
                             path.EndsWith("package.json", StringComparison.OrdinalIgnoreCase));

            if (packagesChanged)
                EditorApplication.delayCall += () => GAIntegrations.Refresh(openWindowOnChange: true);
        }
    }
}
