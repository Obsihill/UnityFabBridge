# UnityFabBridge compatibility

The UPM minimum is 2021.2. Unity 2021.1.28f1 lacks the required public drag handlers and several UI Toolkit APIs. The editor extension requires URP or HDRP.

## Compiler checks for 0.4.0

The editor and test sources compiled against the following Windows editor reference assemblies using Roslyn, C# 9 and .NET Standard 2.1. These checks cover API availability. They do not validate the rendering pipeline, user input or installation on every patch.

| Family | Reference versions |
| --- | --- |
| 2021 | 2021.2.0f1, 2021.2.19f1, 2021.3.45f1 |
| 2022 and 2023 | 2022.2.0f1, 2022.3.62f1, 2023.2.20f1 |
| Unity 6 | 6000.0.40f1, 6000.2.0f1, 6000.3.0f1, 6000.3.9f1, 6000.4.1f1, 6000.6.4f1 |
| Unity 7 preview | 7000.0.0a23 (experimental) |

Before 6.3 the editor uses integer Project drop IDs. Before Unity 6, search hints use a non-interactive label. Before 2022.2, normal maps requiring an inverted green channel are converted to a project-local PNG. Keep the original file for reimport at higher resolution.

## Editor tests

Run `node .github/scripts/pack.mjs`, then `./.github/scripts/test.ps1` in PowerShell 7 with `UNITY_EDITOR` set to Unity.exe. For non-Hub installations set `UNITY_VERSION` to the full release identifier. The minimal test project skips one scene test requiring URP or HDRP. For full coverage use a separate project for each pipeline with the package in `testables`. Check search, thumbnail dragging, shader assignment and LODs interactively before production use.
