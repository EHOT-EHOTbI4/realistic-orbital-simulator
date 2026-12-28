using UnityEngine;
using UnityEngine.SceneManagement;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Keeps the hand-authored LaunchScene small while ensuring a player starts
    /// with the orbital smoke game. Test scenes do not bootstrap automatically.
    /// </summary>
    public static class GameBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BootstrapLaunchScene()
        {
            if (SceneManager.GetActiveScene().name != "LaunchScene") return;
            if (Object.FindObjectOfType<OrbitalGame>() != null) return;

            var host = new GameObject("Orbital Game");
            host.AddComponent<OrbitalGame>();
        }
    }
}
