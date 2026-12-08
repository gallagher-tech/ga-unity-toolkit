using System.IO;
using GAToolkit.Examples.CozyDesignerV2;
using GAToolkit.Examples.StylizedWater3DesignerV2;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace GAToolkit.Examples.ComboDesignerV2
{
    /// <summary>
    /// Saving for the combined weather + water designer (editor only). Three assets: the pair
    /// ("X"), its weather ("X Weather") and its water ("X Water"). Save writes the parts that
    /// changed; Save As writes all three under a new name. The weather and water parts are saved
    /// by their own designers' saving, so each still works on its own.
    /// When Play stops, the scene's drivers are pointed at what was saved.
    /// </summary>
    public static class WeatherWaterSaving
    {
        /// <summary>Which parts have changes not saved yet.</summary>
        public struct Changes
        {
            public bool weather, water;
            public bool Any => weather || water;
        }

        /// <summary>
        /// Saves. newName = null: saves the changed parts into the current pair (needs one).
        /// newName set: saves all three as new assets named after it.
        /// </summary>
        public static string Save(WeatherWaterDriver driver, string folder, string newName, Changes changes)
        {
#if UNITY_EDITOR
            if (driver.Weather == null || driver.Water == null) return "Nothing to save.";
            var pair = newName == null ? driver.Source : null;
            if (newName == null && pair == null) return "Not saved yet: type a name, then Save As.";
            if (newName == null && !Writable(pair)) return "This one can't be changed (it's inside a package): type a name, then Save As.";

            string name = newName != null ? newName.Trim() : pair.name;
            var weather = driver.Weather;
            var water = driver.Water;
            int parts = 0;

            // Each part: saved over its own asset when it has one we can write to; otherwise a new "X Weather" / "X Water".
            if (newName != null || changes.weather || !Writable(weather.Source))
            {
                EnvironmentSaving.Save(weather, folder, newName != null || !Writable(weather.Source) ? name + " Weather" : null);
                parts++;
            }
            if (newName != null || changes.water || !Writable(water.Source))
            {
                WaterEnvironmentSaving.Save(water, folder, newName != null || !Writable(water.Source) ? name + " Water" : null);
                parts++;
            }

            if (pair == null)
            {
                EnsureFolder(folder);
                string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.asset");
                pair = ScriptableObject.CreateInstance<WeatherWaterEnvironment>();
                pair.name = Path.GetFileNameWithoutExtension(path);
                AssetDatabase.CreateAsset(pair, path);
            }
            pair.weather = weather.Source;
            pair.water = water.Source;
            EditorUtility.SetDirty(pair);
            AssetDatabase.SaveAssets();

            driver.SetSource(pair);
            string saved = AssetDatabase.GetAssetPath(pair);
            SessionState.SetString(PendingKey, saved);
            Debug.Log($"[Weather + Water Designer V2] Saved {saved} (weather: {AssetDatabase.GetAssetPath(pair.weather)}, water: {AssetDatabase.GetAssetPath(pair.water)}).", pair);
            string what = newName != null ? "weather and water" : parts == 0 ? "no changes" : parts == 2 ? "weather and water" : changes.weather ? "weather" : "water";
            return $"Saved {pair.name} ({what}). The scene will use it after Play stops.";
#else
            return "Saving only works in the Unity editor.";
#endif
        }

        /// <summary>After New: when Play stops, all three drivers are unlinked from their saved assets.</summary>
        public static void MarkNew()
        {
            EnvironmentSaving.MarkNew();
            WaterEnvironmentSaving.MarkNew();
#if UNITY_EDITOR
            SessionState.SetString(PendingKey, NoneMarker);
#endif
        }

        #region Change tracking

        /// <summary>
        /// A snapshot of everything a part saves, to tell whether it changed. Empty outside the editor.
        /// The weather's time of day is left out: scrubbing the timeline or a running clock isn't an edit.
        /// </summary>
        public static string Fingerprint(CozyEnvironment env)
        {
#if UNITY_EDITOR
            if (env == null) return "";
            float time = env.timeOfDay;
            env.timeOfDay = 0f;
            string json = EditorJsonUtility.ToJson(env);
            env.timeOfDay = time;
            return json + (env.atmosphere != null ? EditorJsonUtility.ToJson(env.atmosphere) : "");
#else
            return "";
#endif
        }

        public static string Fingerprint(WaterEnvironment env)
        {
#if UNITY_EDITOR
            if (env == null) return "";
            return EditorJsonUtility.ToJson(env) + (env.material != null ? EditorJsonUtility.ToJson(env.material) : "");
#else
            return "";
#endif
        }
        #endregion

#if UNITY_EDITOR
        private const string PendingKey = "GAToolkit.ComboDesignerV2.PendingEnvironment";
        private const string NoneMarker = "<none>";

        private static bool Writable(Object asset)
        {
            if (asset == null) return false;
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

        /// <summary>Points the scene's pair driver at the pair saved during Play (the part drivers are re-pointed by their own saving).</summary>
        private static void ApplyPending()
        {
            string path = SessionState.GetString(PendingKey, "");
            SessionState.EraseString(PendingKey);
            if (string.IsNullOrEmpty(path)) return;
            var asset = path == NoneMarker ? null : AssetDatabase.LoadAssetAtPath<WeatherWaterEnvironment>(path);
            if (asset == null && path != NoneMarker) return;
            foreach (var driver in Object.FindObjectsByType<WeatherWaterDriver>(FindObjectsSortMode.None))
            {
                var so = new SerializedObject(driver);
                var prop = so.FindProperty("environment");
                if (prop == null || prop.objectReferenceValue == asset) continue;
                prop.objectReferenceValue = asset;
                so.ApplyModifiedProperties();
                EditorSceneManager.MarkSceneDirty(driver.gameObject.scene);
                Debug.Log(asset == null
                    ? $"[Weather + Water Designer V2] {driver.gameObject.scene.name} no longer uses a saved pair (New). Save the scene to keep it."
                    : $"[Weather + Water Designer V2] {driver.gameObject.scene.name} now uses {path}. Save the scene to keep it.", driver);
            }
        }
#endif
    }
}
