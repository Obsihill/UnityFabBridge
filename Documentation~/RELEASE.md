# Publishing UnityFabBridge

1. The source is MIT licensed, copyright 2026 FabBridge contributors. Check contributor permissions and resolve the distribution question in [Fab integration notes](FAB.md) before publishing the online integration.
2. Push the source tree to the intended repository. Keep the package manifest at the repository root. Exclude dist, project caches, credentials and third-party models.
3. Run the package workflow and Unity tests. For the manual Unity workflow, use a dedicated trusted Windows runner with the label fabbridge-unity, an activated Unity 6000.3.9f1 editor, Git and Node.js. Set UNITY_EDITOR to the editor executable. Use a protected default branch. Never run contributions from unknown forks on this runner.
4. Check the tag matches package.json. Create tag v0.4.0 on the verified commit, mark the GitHub release as a pre-release, and attach the verified .tgz and SHA256 file from the workflow. No workflow publishes automatically.
5. Confirm installation from the repository's HTTPS clone URL ending in .git#v0.4.0 in an empty project. Verify the local and online tabs, native FBX LODs, tier range, retry and Shift removal in URP and HDRP.

Set the repository variable `FABBRIDGE_UNITY_CI` to `true` to also run on pushes to the protected default branch (main or master). Use an isolated, ephemeral runner with PowerShell 7. The Unity workflow tests a minimal project without a render pipeline, so RetryRejectsAClosedScene is expected to skip. Shader conversion, online service availability, real downloads and native desktop input require separate integration checks.
