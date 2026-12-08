using System.IO;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace GAToolkit.Examples.CozyDesignerV2
{
    /// <summary>
    /// Saving for the V2 weather designer (editor only; in a build, Save just reports that).
    /// The environment is one asset with its atmosphere stored inside it. Assets inside packages
    /// (COZY's, the toolkit's) are never overwritten: saving then makes a new asset instead.
    /// When Play stops, the scene's driver is pointed at the last saved environment.
    /// </summary>
    public static class EnvironmentSaving
    {
        public static bool CanSave => Application.isEditor;

        /// <summary>Saves the working environment. newName = null saves over the current asset if it can.</summary>
        public static string Save(CozyEnvironmentDriver driver, string folder, string newName)
        {
#if UNITY_EDITOR
            var working = driver.Working;
            if (working == null) return "Nothing to save.";
            var target = newName == null ? driver.Source : null;

            if (target != null && Writable(target))
            {
                var atmosphereAsset = target.atmosphere;
                string keepName = target.name;
                EditorUtility.CopySerialized(working, target);
                target.name = keepName;
                target.atmosphere = atmosphereAsset;
                StoreAtmosphere(target, working);
                EditorUtility.SetDirty(target);
            }
            else
            {
                EnsureFolder(folder);
                string name = string.IsNullOrWhiteSpace(newName) ? working.name : newName.Trim();
                string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.asset");
                target = Object.Instantiate(working);
                target.name = Path.GetFileNameWithoutExtension(path);
                target.atmosphere = null;
                AssetDatabase.CreateAsset(target, path);
                StoreAtmosphere(target, working);
                working.name = target.name;
            }

            AssetDatabase.SaveAssets();
            driver.SetSource(target);
            string saved = AssetDatabase.GetAssetPath(target);
            SessionState.SetString(PendingKey, saved);
            Debug.Log($"[Weather Designer V2] Saved environment to {saved}.", target);
            return "Saved to " + saved + ". The scene will use it after Play stops.";
#else
            return "Saving only works in the Unity editor.";
#endif
        }

        /// <summary>
        /// After New: when Play stops, the scene's driver is unlinked from its saved environment, so
        /// the next Play starts new too. A Save before then links the new asset instead.
        /// </summary>
        public static void MarkNew()
        {
#if UNITY_EDITOR
            SessionState.SetString(PendingKey, NoneMarker);
#endif
        }

#if UNITY_EDITOR
        private const string PendingKey = "GAToolkit.CozyDesignerV2.PendingEnvironment";
        private const string NoneMarker = "<none>";

        /// <summary>Puts the working atmosphere inside the environment asset.</summary>
        private static void StoreAtmosphere(CozyEnvironment target, CozyEnvironment working)
        {
            if (working.atmosphere == null) return;
            if (target.atmosphere != null && AssetDatabase.GetAssetPath(target.atmosphere) == AssetDatabase.GetAssetPath(target))
            {
                string keepName = target.atmosphere.name;
                EditorUtility.CopySerialized(working.atmosphere, target.atmosphere);
                target.atmosphere.name = keepName;
                EditorUtility.SetDirty(target.atmosphere);
                return;
            }
            var copy = Object.Instantiate(working.atmosphere);
            copy.name = target.name + " Atmosphere";
            AssetDatabase.AddObjectToAsset(copy, target);
            target.atmosphere = copy;
            EditorUtility.SetDirty(target);
        }

        private static bool Writable(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/");
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        [InitializeOnLoadMethod]
        private static void Hook()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode) ApplyPending();
            };
        }

        /// <summary>Points the scene's driver at the environment saved during Play.</summary>
        private static void ApplyPending()
        {
            string path = SessionState.GetString(PendingKey, "");
            SessionState.EraseString(PendingKey);
            if (string.IsNullOrEmpty(path)) return;
            var asset = path == NoneMarker ? null : AssetDatabase.LoadAssetAtPath<CozyEnvironment>(path);
            if (asset == null && path != NoneMarker) return;
            foreach (var driver in Object.FindObjectsByType<CozyEnvironmentDriver>(FindObjectsSortMode.None))
            {
                var so = new SerializedObject(driver);
                var prop = so.FindProperty("environment");
                if (prop == null || prop.objectReferenceValue == asset) continue;
                prop.objectReferenceValue = asset;
                so.ApplyModifiedProperties();
                EditorSceneManager.MarkSceneDirty(driver.gameObject.scene);
                Debug.Log(asset == null
                    ? $"[Weather Designer V2] {driver.gameObject.scene.name} no longer uses a saved environment (New). Save the scene to keep it."
                    : $"[Weather Designer V2] {driver.gameObject.scene.name} now uses {path}. Save the scene to keep it.", driver);
            }
        }
#endif
    }
}
