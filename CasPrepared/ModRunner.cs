using System;
using UnityEngine;

namespace CasPrepared
{
    /// <summary>
    /// Runs our per-frame work on a hidden DontDestroyOnLoad object instead of the plugin object.
    /// With BepInEx's default HideManagerGameObject = false the game destroys the plugin's manager
    /// object soon after start, which would silently stop Update/OnGUI.
    /// </summary>
    internal sealed class ModRunner : MonoBehaviour
    {
        private static ModRunner _instance;
        private static Action _update;
        private static Action _gui;

        public static void Start(Action update, Action gui)
        {
            _update = update;
            _gui = gui;
            if (_instance != null) return;
            var go = new GameObject("CasPreparedRunner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<ModRunner>();
        }

        private void Update() => _update?.Invoke();

        private void OnGUI() => _gui?.Invoke();
    }
}
