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

            OrbitalGame orbital = Object.FindObjectOfType<OrbitalGame>();
            GameObject host;
            if (orbital == null)
            {
                host = new GameObject("Orbital Game");
                host.AddComponent<OrbitalGame>();
            }
            else
            {
                host = orbital.gameObject;
            }

            if (host.GetComponent<RocketGameplay>() == null)
                host.AddComponent<RocketGameplay>();
        }
    }
}
