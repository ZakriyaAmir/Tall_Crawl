# Leaderboard "overtaken" alerts (Firebase)

Play Games has no server hook for "someone passed you", so the game mirrors each signed-in player's best
distance + FCM token to `submitScore` (Assets/scripts/TC/Services/TCLeaderboardMirror.cs). When a new best passes
players who were in the Top 20, each of them gets a push naming who passed them (max one per player per 2 h).

Until this is deployed the game gets a 404 and silently skips the mirror; nothing else is affected.

## One-time setup (project tall-crawl-8ea97)
1. Firebase console > Upgrade to the **Blaze** plan (Cloud Functions need it; this traffic stays within the free tier).
2. Firebase console > Firestore Database > Create database (production mode, any region).
3. From the repo root:
   ```
   npm i -g firebase-tools && firebase login
   cd functions && npm install && cd ..
   firebase deploy --only functions,firestore --project tall-crawl-8ea97
   ```
4. The URL must match `TCLeaderboardMirror.Endpoint`:
   `https://us-central1-tall-crawl-8ea97.cloudfunctions.net/submitScore`
