/**
 * Leaderboard "overtaken" alerts for Tall Crawl.
 *
 * Google Play Games Services has no server API or webhook that says "player X was passed", so the game
 * mirrors each player's best score here (POST /submitScore from Assets/scripts/TC/Services/TCLeaderboardMirror.cs). When a player's new
 * best passes people who were in the Top 20, each of them gets an FCM push naming who passed them.
 *
 * Firestore layout: collection "tallcrawl_leaderboard", doc id = Play Games player id
 *   { name, score, token, tz, updatedAt, lastOvertakeAt }
 * Clients never touch Firestore directly (see ../firestore.rules); only this function (Admin SDK) does.
 *
 * Deploy (needs the Blaze plan):  firebase deploy --only functions,firestore --project tall-crawl-8ea97
 */
const { onRequest } = require("firebase-functions/v2/https");
const logger = require("firebase-functions/logger");
const { initializeApp } = require("firebase-admin/app");
const { getFirestore, FieldValue, Timestamp } = require("firebase-admin/firestore");
const { getMessaging } = require("firebase-admin/messaging");

initializeApp();
const db = getFirestore();

const GAME = {
  id: "tallcrawl",
  collection: "tallcrawl_leaderboard",
  channelId: "tallcrawl_alerts",
  icon: "ic_stat_tallcrawl",
  unit: " m",              // appended to scores in the text
  maxScore: 1000000,         // sanity cap against junk submissions
  topN: 20,
  cooldownMs: 2 * 60 * 60 * 1000, // at most one "overtaken" push per player every 2 hours
};

// {name} = who passed you, {rank} = your new rank, {score} = their new score.
const PASSED = [
  ["🕷️ {name} just climbed past you!", "You're now #{rank} in the Tall Crawl Top 20. Climb back up!"],
  ["Overtaken by {name}!", "They climbed {score}. Ready to take your spot back?"],
  ["Your Top 20 spot is under attack ⚠️", "{name} passed you. Are you ready to climb higher than before?"],
  ["{name} is ahead of you now 😤", "You slipped to #{rank}. One more climb could fix that!"]
];
// Used when the pass pushed the player out of the Top 20.
const PUSHED_OUT = [
  ["You dropped out of the Top 20 😱", "{name} climbed {score} and pushed you out. Climb back in!"],
  ["{name} knocked you off the Top 20", "Your spot is gone... for now. Go reclaim it!"]
];

const pick = (arr) => arr[Math.floor(Math.random() * arr.length)];
const fill = (s, v) => s.replace(/\{(\w+)\}/g, (_, k) => (v[k] !== undefined ? String(v[k]) : ""));

function cleanName(raw) {
  const s = String(raw || "").replace(/[\u0000-\u001f\u007f<>]/g, "").trim().slice(0, 32);
  return s || "Someone";
}

exports.submitScore = onRequest(
  { region: "us-central1", maxInstances: 10, memory: "256MiB", timeoutSeconds: 30 },
  async (req, res) => {
    if (req.method !== "POST") return res.status(405).json({ ok: false, error: "POST only" });
    const b = req.body || {};
    const playerId = String(b.playerId || "");
    const score = Number(b.score);
    const token = typeof b.token === "string" ? b.token.slice(0, 4096) : "";
    const tz = typeof b.tz === "string" ? b.tz.slice(0, 64) : "";

    if (b.game && b.game !== GAME.id) return res.status(400).json({ ok: false, error: "wrong game" });
    if (!/^[A-Za-z0-9_.:-]{1,128}$/.test(playerId)) return res.status(400).json({ ok: false, error: "bad playerId" });
    if (!Number.isSafeInteger(score) || score < 0 || score > GAME.maxScore)
      return res.status(400).json({ ok: false, error: "bad score" });
    const name = cleanName(b.name);

    const col = db.collection(GAME.collection);
    const ref = col.doc(playerId);
    try {
      const snap = await ref.get();
      const oldScore = snap.exists ? Number(snap.get("score") || 0) : 0;
      const base = { name, tz, updatedAt: FieldValue.serverTimestamp() };
      if (token) base.token = token;

      if (snap.exists && score <= oldScore) {
        await ref.set(base, { merge: true }); // keep name/token fresh
        return res.json({ ok: true, improved: false });
      }

      // Top N before this score lands.
      const top = await col.orderBy("score", "desc").limit(GAME.topN).get();
      await ref.set({ ...base, score }, { merge: true });

      const now = Date.now();
      const sends = [];
      top.docs.forEach((d, idx) => {
        if (d.id === playerId) return;
        const s = Number(d.get("score") || 0);
        // They were level with or ahead of this player, and are now behind.
        if (!(s >= oldScore && s < score)) return;
        const victimToken = d.get("token");
        if (!victimToken) return;
        const last = d.get("lastOvertakeAt");
        if (last instanceof Timestamp && now - last.toMillis() < GAME.cooldownMs) return;

        const newRank = idx + 2; // this player moved above them
        const vars = { name, rank: newRank, score: `${score}${GAME.unit}` };
        const t = newRank > GAME.topN ? pick(PUSHED_OUT) : pick(PASSED);
        sends.push(
          getMessaging()
            .send({
              token: victimToken,
              notification: { title: fill(t[0], vars), body: fill(t[1], vars) },
              data: { type: "overtaken", by: name, rank: String(newRank) },
              android: {
                priority: "high",
                notification: { channelId: GAME.channelId, icon: GAME.icon, tag: "overtaken" },
              },
            })
            .then(() => d.ref.set({ lastOvertakeAt: FieldValue.serverTimestamp() }, { merge: true }))
            .catch(async (e) => {
              const code = e && e.code;
              if (code === "messaging/registration-token-not-registered" || code === "messaging/invalid-argument")
                await d.ref.set({ token: FieldValue.delete() }, { merge: true });
              logger.warn("overtaken push failed", { victim: d.id, code });
            })
        );
      });
      await Promise.all(sends);
      return res.json({ ok: true, improved: true, notified: sends.length });
    } catch (e) {
      logger.error("submitScore failed", e);
      return res.status(500).json({ ok: false });
    }
  }
);
