# FabBridge

**v0.3.0 Public Beta** · Unity 6.3 Editor · URP and HDRP

Unofficial community extension. Neither Unity Technologies nor Epic Games sponsors or endorses FabBridge.

[한국어 설명서](README.ko.md) · [Changelog](CHANGELOG.md) · [Fab integration notes](Documentation~/FAB.md)

Find Quixel Megascans FBX models, preview them and drag thumbnails directly into Project or Scene. FabBridge builds Lit materials, saves a prefab and can combine multiple mesh qualities into a Unity LODGroup.

![FabBridge in the dark editor theme with a 2K texture limit and LOD 0–3](Documentation~/Images/import-dark.png)

## Install

In Package Manager, choose **Install package from git URL** and paste the versioned URL below.

```text
https://github.com/Obsihill/FabBridge.git#v0.3.0
```

1. Open a Unity 6000.3 or later project with URP or HDRP. HDRP requires Linear color space.
2. In **Window → Package Management → Package Manager**, use **+ → Install package from tarball** and select `com.unityfab.bridge-0.3.0.tgz`. For a source checkout use **Install package from disk** and select the root `package.json`.
3. For a Git install, use the URL above instead of the tarball. Git must be on your PATH.
4. Choose **Window → FabBridge**. If upgrading from Unity Fab Bridge, keep the existing package ID `com.unityfab.bridge` and update its source.

## Import a model

- In **Quixel Online**, select a tag or search by keyword. Click a thumbnail for a larger image. **Preview FBX** downloads the selected source for interactive preview. The final Lit materials are applied on import.
- Expand **Import Settings**. **Textures** caps the imported texture size between 512 and 8K. It cannot add detail beyond the original file.
- Drop a thumbnail into a Project folder to save the prefab there. Drop into Scene to place an instance. Scene imports default to `Assets/Fab Imports` and can reuse an existing matching prefab.
- Use **Cancel** during transfer and **Retry** to restart a download. Retry preserves the original drop target if it is still valid. Synchronous Unity asset conversion cannot be canceled.

| Source | Mesh selection |
| --- | --- |
| Auto | Requests Low for 512/1K, Medium for 2K, High for 4K or Raw for 8K. Prefers native FBX levels. For LOD1–3 or ranges including them, a single-level FBX can trigger additional tier downloads. |
| Raw, High, Medium or Low | Downloads one specified archive. Use **Use source LODs** to keep its own levels or select a native level or range. |
| Fab LODs | Maps Raw to 0, High to 1, Medium to 2 and Low to 3. Select **All Fab levels**, a range or a single quality. Missing tiers are skipped in groups. Unity numbers the resulting slots from zero. |

![FabBridge in the light editor theme](Documentation~/Images/import-light.png)

## Local Library

Extract ZIPs, register a folder with **Folder…** and use the type, tag and keyword filters. Alternatively choose **Settings → Open FBX…**. For Launcher exports use **Custom (socket port)** with FBX and match the port under **Settings → Launcher connection…** (default 31337).

Use Shift+click or Shift+arrows for a range, Ctrl/Cmd+click to toggle and Ctrl/Cmd+A to select the filtered list. **Delete** hides selected entries. **Undo** restores the batch. Source files and imported prefabs stay on disk. The bottom slider switches to list view at its left edge.

## Support and known limitations

- Target environment — Windows, Unity 6000.3.9f1, URP or HDRP. Built-in Render Pipeline is unsupported. Other platforms and editor versions have not been verified.
- The source determines available mesh levels and texture detail. A single source mesh cannot produce missing LODs. Check the selected tier and available FBX files if a range is incomplete.
- If Fab returns HTTP 429, wait for the indicated interval. If availability or license checks fail, open the listing on Fab. Local Library remains available.
- Epic documents the Agent API for agents. Distribution of this standalone Unity integration has not been confirmed by Epic. See the [terms review](Documentation~/FAB.md).

The online browser uses the experimental [Fab Agent API](https://www.fab.com/llms.txt) anonymously. It supports eligible free Quixel FBX listings. Paid assets, unsupported agreements or unclear license data require visiting Fab. Review the [Fab EULA](https://www.fab.com/eula) and the license for each item. Cache files live in `Library/UnityFabBridge/Quixel`. Large Raw downloads and 8K texture processing can require substantial disk space and memory.

The primary test environment is Windows with Unity 6000.3.9f1. Material matching depends on source naming. Inspect unmatched slots and check LOD transitions before shipping a scene.

## Development

Run `node .github/scripts/pack.mjs` with Node.js 22 and npm. To run EditMode tests, install Unity Test Framework and add `com.unityfab.bridge` to the project's top-level `testables` array. See [release checks](Documentation~/RELEASE.md).

## License

[MIT](LICENSE) covers the source code. Third-party models, textures, trademarks and services retain their own terms.
