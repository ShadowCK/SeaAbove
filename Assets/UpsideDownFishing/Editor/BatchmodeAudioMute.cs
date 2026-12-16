using UnityEditor;
using UnityEngine;

namespace UpsideDownFishing.EditorTools
{
    /// <summary>
    /// Mutes Unity Editor master audio when running in batchmode to prevent audio device
    /// initialization warnings or hangs during headless CI / build runs.
    /// </summary>
    [InitializeOnLoad]
    public static class BatchmodeAudioMute
    {
        static BatchmodeAudioMute()
        {
            if (Application.isBatchMode)
            {
                EditorUtility.audioMasterMute = true;
            }
        }
    }
}
