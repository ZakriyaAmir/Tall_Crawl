# Tall Crawl: dev, Google Play, and Meta Quest

`dev` is the branch for shared game code. Google Play (`polish4`) and Meta Quest (`meta-quest`) both take changes from `dev`. Do not develop on `polish4` or `main`. Do not force-push.

```
polish4  (Google Play release; merge dev into it when a Play build should pick up shared work)
   ^
   |
  dev  ---->  meta-quest
```

Package name stays `com.sillycon.tallcrawl`. Version stays `1.2`.

## Day to day

1. Branch from `dev` for a gameplay change, or commit straight to `dev` if you are the only one on it.
2. Push `dev`.
3. Bring that commit to each store branch with a normal merge (no rebase of published history, no force-push):

```bash
git checkout meta-quest
git merge dev
git push origin meta-quest

git checkout polish4
git merge dev
git push origin polish4
```

`meta-quest` was cut from `dev` after the store interfaces landed. A merge that only touches gameplay (`player`, track, UI copy, economy) should apply cleanly. These files differ on purpose and are the ones to keep from `meta-quest` when a merge conflicts:

- `Packages/manifest.json` and `Packages/packages-lock.json` (Meta XR packages; no Google ads or Unity Purchasing)
- `Assets/csc.rsp` and the `TALLCRAWL_META` scripting define
- `Assets/Plugins/Android/AndroidManifest.xml`, `mainTemplate.gradle`, `settingsTemplate.gradle`
- `ProjectSettings/ProjectSettings.asset` (Quest min SDK, landscape, scripting define)
- `ProjectSettings/AndroidResolverDependencies.xml`
- deleted Google plugin trees (`Assets/Firebase`, `Assets/GooglePlayGames`, `Assets/GoogleMobileAds`, `Assets/GeneratedLocalRepo`, `Assets/Plugins/Android/FirebaseApp.androidlib`, `Assets/Plugins/Android/GooglePlayGamesManifest.androidlib`)

If `dev` edits a file that `meta-quest` deleted, keep the deletion. Google C# under `Assets/scripts/TC/Platform/Google/` is wrapped in `#if !TALLCRAWL_META`, so it can come back without compiling into the Quest player.

## Two checkouts with git worktree

```bash
git fetch origin
git worktree add ../TallCrawl-dev dev
git worktree add ../TallCrawl-quest meta-quest
```

Open `../TallCrawl-dev` for the phone game and `../TallCrawl-quest` for the Quest player. Each folder has its own `Library`. Do not copy `Library` between them.

## What is shared

Gameplay and UI call `PlatformServices` (`IStoreIAPService`, `IStoreAdsService`, `IStoreAnalyticsService`, `IStorePlatformService`). They do not reference Google Play Games, Google Play Billing, Unity IAP, AdMob, Firebase, or the Meta Platform SDK.

`TCSteerInput` is the controller hook used by `player`. Touch and keyboard stay in place. A source that sets `SuppressTouch` skips the drag path for that frame so a thumbstick does not fight a finger. `TCSettingsExtras` is where a store adds settings rows. Product ids live in `StoreCatalog` and match `IAPProductCatalog.json`.

Google Play implementations live in `Assets/scripts/TC/Platform/Google/` (Play Games, Firebase, AdMob, Unity IAP). Vendor plugin trees stay at the paths those plugins require (`Assets/Firebase`, `Assets/GooglePlayGames`, the Google Mobile Ads package).

## Meta Quest branch

`TALLCRAWL_META` selects `MetaPlatformServices` (`Assets/scripts/TC/Platform/Meta/`). That build:

- Initialises the Meta Platform SDK with Horizon app id `1463400690198189` (Sillycon org `1463392990198959`) and runs `Entitlements.IsUserEntitledToApplication`.
- Sells the seven add-ons in `StoreCatalog`. Consumables are granted once (see `TCIapLedger`) and then consumed. `noads` is durable and restored from the viewer's purchases.
- Logs gameplay events through the shared analytics interface. Horizon's own dashboards fill in once the build is published and has enough active users.
- Ships a no-op ads service. Rewarded buttons hide on device. Quest policy does not allow in-game ads without Meta's written agreement.
- Removes Google Play Services, Play Games, Play Billing, AdMob, and GMS Firebase from the player, the manifest, and Gradle.
- Builds ARM64 IL2CPP. The manifest requests VR head tracking, lists Quest devices, and does not request passthrough.

### Controls

Settings (main menu and pause) stores `tc_quest_steer_mode` in `PlayerPrefs`.

- **Stick:** right thumbstick left/right turns the same way as the keyboard. Left thumbstick is used if the right controller is not tracked.
- **Motion:** yaw of the right controller relative to a neutral pose. About 8 degrees is a deadzone. Past that, sway maps to a turn rate with smoothing. Holding still recenters the neutral pose slowly. Switch to Motion, or the start of a run, captures a fresh neutral.
- **A** jumps. **B** spends a slow-mo charge. Both modes.
- The index trigger clicks world-space UI. While a menu or pause screen has gameplay input blocked, the thumbstick moves the selection and A confirms.

### VR view

`QuestRuntime` places the tracking rig on the mobile camera pose (local offset about `(0, -1.15, 3.25)` on the player, looking back at the trunk). The head is tracked on top of that pose, so a neutral gaze matches the phone framing. An opaque sky dome follows the rig, passthrough stays off, and the camera clears to the skybox. Height fog hides trunk and branches well above and below the spider. A soft stereo fade covers the top and bottom of each eye so the wider headset view does not show chunks spawning or despawning. Menus sit on a world-space panel in front of the rig. The gameplay HUD uses a larger transparent canvas so the score and currencies stay at the edges and the trunk stays visible through the middle. A controller ray drives buttons.

## Before a signed Quest upload

1. On the Meta Horizon dashboard, add Sillycon payment details, then set prices on the seven draft add-ons. The SKUs above are already created. Consumables must be consumed by the build (this branch does that) or Meta refunds them after three days.
2. Open the `meta-quest` worktree in Unity `6000.3.26f1` and let packages resolve (`com.meta.xr.sdk.core` and `com.meta.xr.sdk.platform` 210.0.0 from `https://npm.developer.oculus.com`).
3. In Project Settings, confirm Android, IL2CPP, ARM64, and the Meta XR / OpenXR loader that the Core SDK installs. Run Meta's Project Setup Tool if it offers fixes. Do not enable passthrough.
4. Build a signed ARM64 APK or AAB with your release keystore. Do not commit the keystore password.
5. Sideload with `adb install` or the Meta Quest Developer Hub and check entitlement, a consumable purchase (it should disappear from unconsumed purchases), No Ads restore, Stick and Motion turning, A / B, and the pointer on Pause and the shop.
