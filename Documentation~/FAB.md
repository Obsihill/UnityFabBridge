# Fab integration review · 2026-12-13

UnityFabBridge is an independent Unity Editor client. Unity and Epic Games do not sponsor or endorse this project.

- The [Fab Agent API instructions](https://www.fab.com/llms.txt) describe anonymous discovery and downloading eligible free files. Epic describes the API as experimental in the [Unreal Engine 5.9 release notes](https://dev.epicgames.com/documentation/unreal-engine/unreal-engine-5-9-release-notes). Availability and limits can change.
- The browser requests Quixel FBX listings. It checks the listing and license metadata, requests consent for mixed prices and stores Fab EULA acceptance per user and project. Only use the anonymous download path for eligible free listings covered by the [Fab EULA](https://www.fab.com/eula). Purchases, legacy agreements and account entitlements must be handled on Fab. Check the license on the listing, including any attribution obligations.
- Opening Quixel Online sends search requests, tags and listing IDs to Fab. Preview images and downloads come from the service's content hosts. Files are cached locally. Local Library can be used independently. Launcher integration listens on loopback and can be paused in Settings.
- Source code licensing does not cover Fab content. Do not include downloaded assets, cache folders, temporary URLs, or account data in this repository. See the [Fab legal hub](https://www.fab.com/legal) and [terms](https://www.fab.com/terms-of-service).

## Before distribution

The [Fab Terms of Service](https://www.fab.com/terms-of-service?lang=en) displayed October 9, 2024 as the update date when reviewed. Section 1.6 restricts providing Fab services to others. Section 1.8 calls for Epic-provided or approved interfaces and restricts scraping for the purposes listed there. Section 1.10 also requires compliance with applicable service-specific terms.

Epic documents the API for AI agents. The reviewed documents do not expressly address publishing a standalone non-agent Unity client. They establish neither an explicit approval nor a blanket ban on this particular integration. The MIT license covers UnityFabBridge code only. Avoid redistributing catalogs, previews, signed URLs or standalone models.

Before publishing the online integration, ask [Fab Support](https://www.fab.com/support) for clarification and record the answer. Suggested question for the maintainer:

> May we distribute UnityFabBridge, an unofficial MIT-licensed Unity Editor extension, on GitHub and via UPM? Users directly search Quixel, view previews and request eligible free FBX downloads through the documented Agent API after license checks. There is no shared proxy or bundled catalog. Does a non-agent client require separate approval, attribution or additional API terms?
