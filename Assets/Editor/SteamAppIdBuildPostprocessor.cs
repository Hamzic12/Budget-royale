using System;
using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ClashRoyale.EditorTools
{
    /// <summary>
    /// Copies the project's steam_appid.txt next to the built player executable so standalone
    /// builds connect to Steam (Spacewar 480 in development) without manual file placement.
    /// </summary>
    public class SteamAppIdBuildPostprocessor : IPostprocessBuildWithReport
    {
        private const string SteamAppIdFileName = "steam_appid.txt";

        public int callbackOrder => 0;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report == null || report.summary.result != BuildResult.Succeeded) return;
            if (string.IsNullOrEmpty(report.summary.outputPath)) return;

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string source = Path.Combine(projectRoot, SteamAppIdFileName);
            if (!File.Exists(source))
            {
                Debug.LogWarning("[SteamAppId] Missing " + SteamAppIdFileName + " in project root; build will not include it.");
                return;
            }

            string outputDir = Path.GetDirectoryName(Path.GetFullPath(report.summary.outputPath));
            if (string.IsNullOrEmpty(outputDir)) return;

            try
            {
                string destination = Path.Combine(outputDir, SteamAppIdFileName);
                File.Copy(source, destination, true);
                Debug.Log("[SteamAppId] Copied " + SteamAppIdFileName + " to " + destination);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[SteamAppId] Failed to copy " + SteamAppIdFileName + ": " + ex.Message);
            }
        }
    }
}
