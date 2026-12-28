using System.Collections.Generic;
using UnityEngine;

/// Endless, fair track generator with pooling. Replaces the old levelManager/hurdlesSpawner/bonusSpawner.
/// Rows of branches always leave an open angular window; the window follows a "safe path" whose
/// turn rate and row spacing ramp with difficulty. Bee swarms (jump hazards) only on empty rows.
public class TCTrack : MonoBehaviour
{
    public GameObject trunkPrefab, branchPrefab, beesPrefab, coinPrefab, heartPrefab, boostPrefab;
    public GameObject pineconePrefab, waspPrefab, squirrelPrefab, cooldownPrefab, magnetPrefab;
    public Transform stemParent, hazardParent, bonusParent;
    public Transform player;

    TCPool trunkPool, branchPool, beePool, coinPool, heartPool, boostPool, cooldownPool, magnetPool;
    TCPool pineconePool, waspPool, squirrelPool, snakePool;
    TCPool[] snakePools; // by TCSnake.Variant (Green, Yellow, Red)
    readonly List<TCPooled> live = new List<TCPooled>(256);
    readonly List<float> angles = new List<float>(8);
    float nextTrunkY, nextRowY, safeAngle, lastCoinY = -999f;
    float lastHazardY = -999f, lastBonusY = -999f;
    float nextHeartEligibleTime;
    float nextLetterEligibleTime;
    bool letterEligible;
    bool letterMissRetry;
    float runActiveTimer;
    float clearUntilY = -999f;
    float lastSnakeY = -999f;
    TCPool letterPool;

    // Actual health-pickup cadence in GenerateRow.
    // Every 10 s a 40% roll may place a heart on the next bonus slot (2x previous 20% rate),
    // capped at 3 collected hearts per run (missed hearts do not consume the count).
    public const float HeartCheckInterval = 10f;
    public const float HeartCheckChance = 0.40f;
    public const int MaxHeartsPerRun = 3;
    int heartsCollectedThisRun;
    bool heartCurrentlyLive;
    // WEB letters: 25% chance every 20 s (1.25x the previous 20%/20s rate, expected 1 / 80 s)
    // until the single WEB swing of the run is earned. A letter that scrolls past uncollected
    // is guaranteed to respawn at another spot after 8–12 s (no extra roll).
    public const float LetterCheckInterval = HeartCheckInterval * 2f;
    public const float LetterCheckChance = 0.25f;
    public float CurrentLetterCheckChance => (gameManager.Instance != null) ? gameManager.Instance.webPickupSpawnProbability : LetterCheckChance;
    public float CurrentChilliChance => (gameManager.Instance != null) ? gameManager.Instance.chilliSpawnProbability : (C != null ? C.boostChance : 0.0624f);
    public float CurrentCooldownChance => (gameManager.Instance != null) ? gameManager.Instance.slowMoSpawnProbability : (C != null ? C.cooldownChance : 0.042f);
    public float CurrentMagnetChance => (gameManager.Instance != null) ? gameManager.Instance.coinMagnetSpawnProbability : (C != null ? C.magnetChance : 0.042f);
    public const float LetterMissRetryMin = 8f;
    public const float LetterMissRetryMax = 12f;
    int rowIndex; bool lastWasBee; player pl;
    public static System.Action<float, float, float, float, float, float> OnRow; // y, safe angle, required turn deg, window deg (360 = bees), seconds available, metres
    public int LiveCount => live.Count;
    public TCPool[] Pools => new[] { trunkPool, branchPool, beePool, coinPool, heartPool, boostPool, cooldownPool, magnetPool, pineconePool, waspPool, squirrelPool, snakePool, SnakePoolFor(TCSnake.Variant.Yellow), SnakePoolFor(TCSnake.Variant.Red) };
    public static TCTrack Instance;
    TCConfig C;

    const float UniformCoinSpacing = 0.38f; // Constant uniform distance between consecutive coins in any string
    const float MinHazardSpacing = 1.0f;
    const float MinBonusSpacing = 1.5f;
    const float BonusCoinMargin = 0.8f; // absolute clearance between any bonus pickup and any coin

    void Awake()
    {
        Instance = this;
        ResetChilliRegulation();
    }

    // Chilli Regulation: if player collects >= 3 chillies under 6 seconds, suppress new chilli spawns for 6 seconds
    static readonly List<float> chilliPickupTimestamps = new List<float>();
    static float chilliSpawnBlockedUntil = 0f;

    public static bool CanSpawnChilli => Time.time >= chilliSpawnBlockedUntil;

    public static void ResetChilliRegulation()
    {
        chilliPickupTimestamps.Clear();
        chilliSpawnBlockedUntil = 0f;
    }

    public static void OnChilliCollected()
    {
        float now = Time.time;

        // Purge timestamps older than 6 seconds
        for (int i = chilliPickupTimestamps.Count - 1; i >= 0; i--)
        {
            if (now - chilliPickupTimestamps[i] > 6f)
                chilliPickupTimestamps.RemoveAt(i);
        }

        // Record this collection
        chilliPickupTimestamps.Add(now);

        // Check if 3 or more chillies have been collected in the sliding 6-second window
        if (chilliPickupTimestamps.Count >= 3)
        {
            chilliSpawnBlockedUntil = Mathf.Max(chilliSpawnBlockedUntil, now + 6f);
            chilliPickupTimestamps.Clear();

            if (Instance != null)
            {
                Instance.ClearActiveChilliesAhead();
            }
        }
    }

    public void ClearActiveChilliesAhead()
    {
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var item = live[i];
            if (item != null && item.kind == "boost" && item.gameObject.activeSelf)
            {
                item.Release();
                live.RemoveAt(i);
            }
        }
    }

    void Start()
    {
        C = TCConfig.I;
        pl = player.GetComponentInParent<global::player>() ?? FindObjectOfType<global::player>();
        trunkPool = new TCPool(trunkPrefab, stemParent, C.chunksAhead + 4);
        branchPool = new TCPool(branchPrefab, hazardParent, 24);
        beePool = new TCPool(beesPrefab, hazardParent, 3);
        coinPool = new TCPool(coinPrefab, bonusParent, 120);
        var hProto = heartPrefab;
        if (!hProto) hProto = Resources.Load<GameObject>("PowerUps/Health_Pickup_Root");
        if (hProto != null) hProto.SetActive(false);
        heartPool = new TCPool(hProto, bonusParent, 2);

        var bProto = boostPrefab;
        if (!bProto) bProto = Resources.Load<GameObject>("PowerUps/Chilli_Pickup_Root");
        if (bProto != null) bProto.SetActive(false);
        boostPool = new TCPool(bProto, bonusParent, 2);
        var cProto = cooldownPrefab;
        if (!cProto) cProto = Resources.Load<GameObject>("PowerUps/Cooldown_Pickup_Root");
        if (!cProto) cProto = TCTimeDilation.CreateCooldownPickupPrefab(bonusParent);
        if (cProto != null) cProto.SetActive(false);
        cooldownPool = new TCPool(cProto, bonusParent, 3);

        var mProto = magnetPrefab;
        if (!mProto) mProto = Resources.Load<GameObject>("PowerUps/Magnet_Pickup_Root");
        if (!mProto) mProto = TCCoinMagnet.CreateMagnetPickupPrefab(bonusParent);
        if (mProto != null) mProto.SetActive(false);
        magnetPool = new TCPool(mProto, bonusParent, 3);

        if (!FindObjectOfType<TCWebBonus>())
        {
            var wb = new GameObject("TCWebBonus");
            wb.AddComponent<TCWebBonus>();
        }
        var letterProto = TCWebBonus.CreateLetterPrefab(bonusParent, 'W');
        if (letterProto) letterProto.SetActive(false);
        letterPool = letterProto ? new TCPool(letterProto, bonusParent, 4) : null;
        clearUntilY = -999f;

        // Enemy prefabs (editable in the editor): scene field -> Resources/Enemies/Prefabs/<name> -> procedural fallback
        var pProto = pineconePrefab ? pineconePrefab : (LoadEnemyPrefab("Pinecone_Enemy") ?? SafeCreateEnemy(() => TCEnemy.CreatePineconePrefab(hazardParent)));
        pineconePool = pProto ? new TCPool(pProto, hazardParent, 5) : null;

        var sProto = squirrelPrefab ? squirrelPrefab : (LoadEnemyPrefab("Squirrel_Enemy") ?? SafeCreateEnemy(() => TCEnemy.CreateSquirrelPrefab(hazardParent)));
        squirrelPool = sProto ? new TCPool(sProto, hazardParent, 5) : null;

        var wProto = waspPrefab ? waspPrefab : (LoadEnemyPrefab("Wasp_Enemy") ?? SafeCreateEnemy(() => TCEnemy.CreateWaspPrefab(hazardParent)));
        waspPool = wProto ? new TCPool(wProto, hazardParent, 5) : null;

        snakePools = new TCPool[3];
        for (int v = 0; v < 3; v++)
        {
            var variant = (TCSnake.Variant)v;
            var snProto = LoadEnemyPrefab("Snake_" + variant) ?? SafeCreateEnemy(() => TCSnake.CreateSnakePrefab(hazardParent, variant));
            snakePools[v] = snProto ? new TCPool(snProto, hazardParent, 2) : null;
        }
        snakePool = snakePools[0];
        lastSnakeY = -999f;

        float py = player.position.y;
        float chunkH = C.trunkChunkHeight;
        nextTrunkY = Mathf.Floor((py - 2f * chunkH) / chunkH) * chunkH;
        bool isTutorial = TCGameUI.Instance != null ? TCGameUI.Instance.IsTutorialRun : (!TCSave.TutorialDone || TCSave.TutorialRequested);
        nextRowY = py + (!isTutorial ? C.safeStartHeight : 100f);
        safeAngle = TCPlayerAngle();
        lastCoinY = -999f;
        lastHazardY = -999f;
        lastBonusY = -999f;
        runActiveTimer = 0f;
        nextHeartEligibleTime = Time.time + HeartCheckInterval;
        heartsCollectedThisRun = 0;
        heartCurrentlyLive = false;
        nextLetterEligibleTime = Time.time + LetterCheckInterval;
        letterEligible = false;
        letterMissRetry = false;
        EnsureLetterPool();
        Debug.Log(string.Format(
            "[TCTrack] Health pickup: every {0:0}s at {1:0}% (expected 1 per {2:0}s). WEB letters: every {3:0}s at {4:0}% (expected 1 per {5:0}s), missed letters retry in {6:0}–{7:0}s, once per run. letterPool={8}",
            HeartCheckInterval, HeartCheckChance * 100f, HeartCheckInterval / HeartCheckChance,
            LetterCheckInterval, CurrentLetterCheckChance * 100f, LetterCheckInterval / Mathf.Max(0.01f, CurrentLetterCheckChance),
            LetterMissRetryMin, LetterMissRetryMax,
            letterPool != null ? "ready" : "MISSING"));

        // Spawn High Score Milestone Tag & Ribbon on trunk if previous high score exists
        if (TCSave.Best >= 10 && player != null)
        {
            TCHighScoreMarker.Spawn(stemParent, player, TCSave.Best, C.metresPerUnit);
        }

        // Spawn Top 20 leaderboard rival rings above the player's personal best
        if (player != null)
        {
            TCLeaderboardRingMarkers.Spawn(stemParent, player, TCSave.Best, C.metresPerUnit);
        }

        Tick();
    }

    float TCPlayerAngle()
    {
        var sp = FindObjectOfType<playerInteract>();
        if (!sp) return 0;
        var p = sp.transform.position; return Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg;
    }

    void Update() => Tick();

    void Tick()
    {
        if (trunkPool == null || !player) return;
        if (pl && !pl.paused && !pl.GameOver)
        {
            runActiveTimer += Time.deltaTime;
        }

        float py = player.position.y;
        float metres = pl ? pl.currentScore : 0f; // same distance the HUD/difficulty uses

        int trunkIterations = 0;
        float trunkAheadY = py + C.chunksAhead * C.trunkChunkHeight;
        while (nextTrunkY < trunkAheadY && ++trunkIterations <= 64)
        {
            Spawn(trunkPool, "trunk", nextTrunkY, 0);
            nextTrunkY += C.trunkChunkHeight;
        }

        bool isTutorial = TCGameUI.Instance != null ? TCGameUI.Instance.IsTutorialRun : (!TCSave.TutorialDone || TCSave.TutorialRequested);
        bool isGameOver = (pl && pl.GameOver) || (gameManager.Instance != null && gameManager.Instance.runEnded) || (playerInteract.Instance != null && playerInteract.Instance.IsDead);
        if (!isTutorial && !isGameOver)
        {
            int rowIterations = 0;
            float rowAheadY = py + 12f;
            while (nextRowY < rowAheadY && ++rowIterations <= 64)
            {
                GenerateRow(metres + (nextRowY - py) * C.metresPerUnit);
            }
        }

        // Recycle everything far below the player (iterate backwards, no allocations)
        // Keep trunk chunks buffered much further below (14m) during Web Boost to prevent any bottom pop-out
        bool webSwinging = TCWebBonus.Instance != null && TCWebBonus.Instance.IsSwinging;
        float cut = webSwinging ? (py - 14.0f) : (py - 3.5f);
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var p = live[i];
            if (!p) { live.RemoveAt(i); continue; }
            // collected / smashed items are hidden by gameplay: return them to their pool (was leaking)
            if (!p.gameObject.activeSelf) { if (p.kind == "heart") heartCurrentlyLive = false; p.Release(); live.RemoveAt(i); continue; }
            if (p.y < cut)
            {
                if (p.kind == "webletter") NoteMissedLetter(p);
                if (p.kind == "heart") heartCurrentlyLive = false;
                p.Release();
                live.RemoveAt(i);
            }
        }
    }

    void GenerateRow(float metres)
    {
        float d = C.Difficulty(metres);
        float y = Mathf.Max(nextRowY, lastHazardY + MinHazardSpacing);
        rowIndex++;
        float gap = Mathf.Lerp(C.rowGapEasy, C.rowGapHard, d) * Random.Range(0.95f, 1.15f);
        // Once max climb speed (2.5x) is reached, cut hurdle density by 30% (wider gaps).
        if (C.SpeedMultiplierAtDistance(metres) >= 2.49f)
            gap /= 0.70f;
        bool breather = C.breatherEvery > 0 && rowIndex % C.breatherEvery == 0;
        if (y < clearUntilY)
            breather = true;

        bool webSwinging = TCWebBonus.Instance && TCWebBonus.Instance.IsSwinging;

        // Enemies (squirrel, snake, bees, wasps/bats) only unlock once the player has started moving and covered at least 200m
        float playerCoveredMetres = pl ? pl.currentScore : 0f;
        bool gameStarted = pl != null && !pl.paused && (TCGameUI.Instance == null || TCGameUI.Instance.Started);
        bool enemiesUnlocked = gameStarted && playerCoveredMetres >= 200f;

        // Heart check: every HeartCheckInterval seconds, HeartCheckChance probability,
        // only when player is below MaxLife and under MaxHeartsPerRun (3) collected per run.
        var pi = playerInteract.Instance;
        bool needsHealth = pi != null && pi.life < pi.MaxLife;
        bool canSpawnHeart = needsHealth && heartsCollectedThisRun < MaxHeartsPerRun && !heartCurrentlyLive;
        bool heartEligible = false;
        if (canSpawnHeart && Time.time >= nextHeartEligibleTime)
        {
            nextHeartEligibleTime = Time.time + HeartCheckInterval;
            heartEligible = (Random.value < HeartCheckChance);
        }
        if (Time.time >= nextLetterEligibleTime)
        {
            nextLetterEligibleTime = Time.time + LetterCheckInterval;
            if (letterMissRetry)
            {
                // Guaranteed retry of the same uncollected letter, no extra roll.
                letterEligible = true;
                letterMissRetry = false;
            }
            else
            {
                letterEligible = letterEligible || (Random.value < CurrentLetterCheckChance);
            }
        }

        if (breather)
        {
            // Breather: clear row with no hazards.
            float bonusY = y + gap * 0.5f;
            float from = safeAngle;
            safeAngle += Random.value < 0.5f ? -60f : 60f;
            lastWasBee = false;

            bool canSpawnBreatherBonus = !webSwinging && bonusY > lastBonusY + MinBonusSpacing && Mathf.Abs(bonusY - lastCoinY) > BonusCoinMargin;

            float playerTraveledMetres = pl ? pl.currentScore : 0f;
            bool canSpawnCooldown = playerTraveledMetres >= C.cooldownMinMetres && metres >= C.cooldownMinMetres;
            bool canSpawnMagnet = playerTraveledMetres >= C.magnetMinMetres && metres >= C.magnetMinMetres;

            if (letterEligible && !webSwinging && bonusY > lastBonusY + MinBonusSpacing)
            {
                float letterY = Mathf.Max(bonusY, lastCoinY + 0.55f);
                if (TrySpawnLetter(letterY, safeAngle, metres))
                {
                    lastBonusY = letterY;
                    letterEligible = false;
                }
            }
            else if (canSpawnBreatherBonus)
                {
                    // Weighted random probability selection across unlocked powerups
                    float wHeart = heartEligible ? C.heartChance * 1.5f : 0f;
                    float wChilli = CanSpawnChilli ? CurrentChilliChance * 1.5f : 0f;
                    float wCooldown = canSpawnCooldown ? CurrentCooldownChance * 1.5f : 0f;
                    float wMagnet = canSpawnMagnet ? CurrentMagnetChance * 1.5f : 0f;
                    float totalWeight = wHeart + wChilli + wCooldown + wMagnet;

                    if (totalWeight > 0f && Random.value < Mathf.Clamp01(totalWeight))
                    {
                        float roll = Random.Range(0f, totalWeight);
                        if (wHeart > 0f && (roll -= wHeart) <= 0f)
                        {
                            Spawn(heartPool, "heart", bonusY, safeAngle);
                            lastBonusY = bonusY;
                            heartEligible = false;
                            heartCurrentlyLive = true;
                        }
                        else if (wChilli > 0f && (roll -= wChilli) <= 0f)
                        {
                            Spawn(boostPool, "boost", bonusY, safeAngle);
                            lastBonusY = bonusY;
                        }
                        else if (wCooldown > 0f && (roll -= wCooldown) <= 0f)
                        {
                            Spawn(cooldownPool, "cooldown", bonusY, safeAngle);
                            lastBonusY = bonusY;
                        }
                        else if (wMagnet > 0f)
                        {
                            Spawn(magnetPool, "magnet", bonusY, safeAngle);
                            lastBonusY = bonusY;
                        }
                    }
                    else
                    {
                        // Coin string in open breather: 18% spiral (clockwise/counter-clockwise), remainder divided among other types
                        SpawnBreatherCoinString(y, gap, from, safeAngle);
                    }
            }
            else
            {
                // Coin string in open breather: 18% spiral (clockwise/counter-clockwise), remainder divided among other types
                SpawnBreatherCoinString(y, gap, from, safeAngle);
            }

            nextRowY = y + gap * 1.3f;
            return;
        }

        // Bee swarms only spawn after player has started the game and covered 200 metres (never during WEB boost)
        float beeMinDistance = C != null ? C.beeMinMetres : 200f;
        if (!webSwinging && !lastWasBee && enemiesUnlocked && playerCoveredMetres >= beeMinDistance && Random.value < C.beeChance * d + 0.02f)
        {
            // Bee swarm row: full 360 jump ring hazard. Spawns an arching coin string over the bees!
            float beeY = y + gap * 0.4f;
            Spawn(beePool, "bees", beeY, 0);
            lastHazardY = beeY + 0.3f;
            lastWasBee = true;
            OnRow?.Invoke(beeY, safeAngle, 0, 360, gap / C.ClimbSpeedAtDistance(metres), metres);

            // Vertical arc string over bees so spider can jump and collect coins over the swarm
            // In classic endless runners (like Subway Surfers), jump coin arcs are canonical:
            // exactly 8 coins, fixed uniform angle along the track, farthest uniform flight & landing span (3.5m).
            const float jumpSpan = LongestArcSpan;
            // Parabolic symmetric apex is at t = 0.5 (dead center); place apex directly over the bee swarm centre (beeY)
            float arcStartY = Mathf.Max(beeY - jumpSpan * 0.5f, Mathf.Max(lastCoinY + UniformCoinSpacing, lastBonusY + BonusCoinMargin));
            float arcEndY = arcStartY + jumpSpan;
            SpawnCoinArc(arcStartY, arcEndY, safeAngle, SpiderJumpHeight, 8);

            nextRowY = beeY + gap * 1.5f;
            return;
        }

        // Snake row: a low-poly snake spirals down the trunk from above (like the squirrel, but wrapping the trunk).
        // Own row with no branches so the jump over it is always clean. Unlocks after player covered 200m, ramps 5% -> 12% of rows,
        // never back-to-back, at least 25u (500m) apart, and cut by 30% once max speed (2.5x) is reached.
        if (!webSwinging && !lastWasBee && snakePool != null && enemiesUnlocked && playerCoveredMetres >= SnakeUnlockMetres && y > lastSnakeY + SnakeMinSpacing)
        {
            float snakeProb = Mathf.Lerp(0.05f, 0.12f, d);
            if (C.SpeedMultiplierAtDistance(metres) >= 2.49f) snakeProb *= 0.70f;
            if (Random.value < snakeProb)
            {
                float snakeY = y + gap * 0.55f;
                var variant = PickSnakeVariant(metres, d);
                // faster / slower variants start higher / lower so the spider still meets them at the same spot as a
                // green one (the cleared snake row), never down in the previous row's hazards
                float vc = C.ClimbSpeedAtDistance(metres), dropPerPath = TCSnake.RisePerRadian / TCSnake.ArcPerRadian;
                float vg = TCSnake.PathSpeed * dropPerPath, vs = TCSnake.PathSpeed * TCSnake.SpeedMulFor(variant) * dropPerPath;
                float headY = player.position.y + (snakeY - player.position.y) * (vc + vs) / (vc + vg);
                // Start the snake at a random rotation around the tree trunk (0 to 360 degrees)
                float spawnAngle = Random.Range(0f, 360f);
                Spawn(SnakePoolFor(variant) ?? snakePool, "snake", headY, spawnAngle);
                lastSnakeY = snakeY;
                Debug.Log($"[TCTrack] {variant} snake row at {metres:0}m (p={snakeProb:0.00})");
                // the snake descends ~0.37u/s while the spider climbs, so keep the stretch below it clear too
                lastHazardY = Mathf.Max(snakeY, headY) + 0.6f;
                OnRow?.Invoke(snakeY, safeAngle, 0, 360, gap / C.ClimbSpeedAtDistance(metres), metres);
                nextRowY = snakeY + gap * 1.6f;
                return;
            }
        }

        lastWasBee = false;
        // Fairness: the turn between rows can never exceed what a player can steer in the time available.
        float secs = Mathf.Max(0.1f, Mathf.Min(y - lastHazardY, gap * 3f) / C.ClimbSpeedAtDistance(metres));
        float turn = Mathf.Min(Mathf.Lerp(C.maxTurnEasy, C.maxTurnHard, d), C.maxTurnRate * secs);
        float newSafe = safeAngle + Random.Range(-turn, turn);
        float window = Mathf.Lerp(C.openWindowEasy, C.openWindowHard, d);

        // Branch row: spawn branches according to branchChance (default 0.5 = 50% reduced branch probability)
        bool spawnBranches = Random.value < C.branchChance;
        if (spawnBranches)
        {
            // Branches fill the rest of the circle with spacing; count ramps with difficulty.
            int maxBranches = Mathf.RoundToInt(Mathf.Lerp(1.5f, 4.2f, d));
            int count = Random.Range(1, maxBranches + 1);
            angles.Clear();
            float blocked = 360 - window;
            for (int k = 0; k < count; k++)
            {
                float a = newSafe + window * 0.5f + 20 + (blocked - 40) * ((k + Random.Range(0.2f, 0.8f)) / count);
                angles.Add(a);
                var b = Spawn(branchPool, "branch", y, a);
                if (!b) continue;
                b.transform.rotation = Quaternion.Euler(0, a, 0);

                // Apply flower/foliage variant (None, Red, Yellow, Pink, Thorn):
                var bv = b.GetComponent<TCBranchVariant>();
                if (!bv) bv = b.gameObject.AddComponent<TCBranchVariant>();
                var flowerType = (TCBranchVariant.FlowerType)Random.Range(0, 5);
                bv.SetVariant(flowerType);
            }
        }
        float prevRowY = lastHazardY;
        if (spawnBranches) lastHazardY = y;
        OnRow?.Invoke(y, newSafe, Mathf.Abs(Mathf.DeltaAngle(safeAngle, newSafe)), window, secs, metres);

        // Enemy / Hurdle Spawns based on distance and probability rules:
        // - Wasps: unlock after player has started and covered 200m, scaling with distance difficulty d (12% base up to 26%)
        // - Squirrels: unlock after player has started and covered 200m with advance leaf warning (15% base up to 28%)
        if (!webSwinging)
        {
            float waspProb = enemiesUnlocked ? Mathf.Lerp(0.12f, 0.26f, d) : 0f;
            // Reduce bats during night by 30%
            if (gameManager.Instance != null && gameManager.Instance.IsBatPhase)
            {
                waspProb *= 0.70f;
            }
            float squirrelProb = enemiesUnlocked ? Mathf.Lerp(0.15f, 0.28f, d) : 0f;

            if (waspProb > 0f && Random.value < waspProb)
            {
                float waspY = y + gap * Random.Range(0.65f, 0.78f);
                float waspAngle = newSafe + (Random.value < 0.5f ? -1f : 1f) * Random.Range(32f, 48f);
                Spawn(waspPool, "wasp", waspY, waspAngle);
            }

            if (squirrelProb > 0f && Random.value < squirrelProb)
            {
                float squirrelY = y + gap * Random.Range(0.48f, 0.62f);
                float squirrelAngle = newSafe + (Random.value < 0.5f ? -1f : 1f) * Random.Range(28f, 44f);
                Spawn(squirrelPool, "squirrel", squirrelY, squirrelAngle);
            }
        }

        // In the safe gap between rows, spawn strictly ONE item type (letter, powerup, or coin trail) with proper margins
        float bonusYPos = y + gap * 0.5f;
        bool canSpawnBonus = !webSwinging && bonusYPos > lastBonusY + MinBonusSpacing && Mathf.Abs(bonusYPos - lastCoinY) > BonusCoinMargin;

        float playerDistance = pl ? pl.currentScore : 0f;
        bool canSpawnCooldownGap = playerDistance >= C.cooldownMinMetres && metres >= C.cooldownMinMetres;
        bool canSpawnMagnetGap = playerDistance >= C.magnetMinMetres && metres >= C.magnetMinMetres;

        bool spawnedPowerup = false;
        if (letterEligible && !webSwinging && bonusYPos > lastBonusY + MinBonusSpacing)
        {
            float letterY = Mathf.Max(bonusYPos, lastCoinY + 0.55f);
            if (TrySpawnLetter(letterY, newSafe, metres))
            {
                lastBonusY = letterY;
                letterEligible = false;
                spawnedPowerup = true;
            }
        }
        else if (canSpawnBonus)
        {
            // Weighted random selection across available powerups
                float wHeart = heartEligible ? C.heartChance : 0f;
                float wChilli = CanSpawnChilli ? CurrentChilliChance : 0f;
                float wCooldown = canSpawnCooldownGap ? CurrentCooldownChance : 0f;
                float wMagnet = canSpawnMagnetGap ? CurrentMagnetChance : 0f;
                float totalPowerupWeight = wHeart + wChilli + wCooldown + wMagnet;

                if (totalPowerupWeight > 0f && Random.value < Mathf.Clamp01(totalPowerupWeight))
                {
                    float roll = Random.Range(0f, totalPowerupWeight);
                    if (wHeart > 0f && (roll -= wHeart) <= 0f)
                    {
                        Spawn(heartPool, "heart", bonusYPos, newSafe);
                        lastBonusY = bonusYPos;
                        heartEligible = false;
                        heartCurrentlyLive = true;
                        spawnedPowerup = true;
                    }
                    else if (wChilli > 0f && (roll -= wChilli) <= 0f)
                    {
                        Spawn(boostPool, "boost", bonusYPos, newSafe);
                        lastBonusY = bonusYPos;
                        spawnedPowerup = true;
                    }
                    else if (wCooldown > 0f && (roll -= wCooldown) <= 0f)
                    {
                        Spawn(cooldownPool, "cooldown", bonusYPos, newSafe);
                        lastBonusY = bonusYPos;
                        spawnedPowerup = true;
                    }
                    else if (wMagnet > 0f)
                    {
                        Spawn(magnetPool, "magnet", bonusYPos, newSafe);
                        lastBonusY = bonusYPos;
                        spawnedPowerup = true;
                    }
                }
        }

        if (!spawnedPowerup && Random.value < C.coinTrailChance)
        {
            // Coin string generation:
            // - Arc / Jump string: 10%
            // - Spiral string (spirals around the tree): 18% (User requested 18%)
            // - Zigzag string: 24%
            // - Straight string: 24%
            // - Curving string: 24%
            float roll = Random.value;
            int stringCount = Random.Range(6, 11); // 6 to 10 coins
            float trailSpan = (stringCount - 1) * UniformCoinSpacing;
            float trailEndY = y - 0.35f;
            float trailStartY = Mathf.Max(trailEndY - trailSpan, Mathf.Max(prevRowY + 0.35f, lastBonusY + BonusCoinMargin));

            // Only spawn if there is sufficient vertical space for a clean string (never squeeze into a cluster)
            if (trailEndY - trailStartY >= 1.0f)
            {
                if (roll < 0.10f)
                {
                    // Vertical jump arc string: 10% weight (straight vertical constant angle, spider hops in arc)
                    const float jumpSpan = LongestArcSpan;
                    float arcEndY = y - 0.35f;
                    float arcStartY = Mathf.Max(arcEndY - jumpSpan, Mathf.Max(prevRowY + 0.35f, lastBonusY + BonusCoinMargin));
                    if (arcEndY - arcStartY >= jumpSpan * 0.9f)
                    {
                        SpawnCoinArc(arcStartY, arcEndY, newSafe, SpiderJumpHeight, 8);
                    }
                }
                else if (roll < 0.28f)
                {
                    // Spiral string: 18% weight (0.10f to 0.28f), randomly counter-clockwise (-1) or clockwise (+1)
                    float sEndY = y - 0.35f;
                    float sStartY = Mathf.Max(sEndY - Mathf.Max(trailSpan, 2.2f), Mathf.Max(prevRowY + 0.35f, lastBonusY + BonusCoinMargin));
                    if (sEndY - sStartY >= 1.0f)
                    {
                        float spiralDir = (Random.value < 0.5f) ? -1f : 1f; // 50% counter-clockwise, 50% clockwise
                        SpawnCoinSpiral(sStartY, sEndY, newSafe, 180f, spiralDir);
                    }
                }
                else if (roll < 0.52f)
                {
                    // Zigzag string: 24% weight (0.28f to 0.52f), intense left/right weaving
                    float zigzagAmp = Mathf.Min(Random.Range(38f, 44f), window * 0.42f);
                    float zEndY = y - 0.35f;
                    float zSpan = Mathf.Max(trailSpan, 2.4f);
                    float zStartY = Mathf.Max(zEndY - zSpan, Mathf.Max(prevRowY + 0.35f, lastBonusY + BonusCoinMargin));
                    if (zEndY - zStartY >= 1.0f)
                    {
                        SpawnCoinZigzag(zStartY, zEndY, newSafe, zigzagAmp, 0);
                    }
                }
                else if (roll < 0.76f)
                {
                    // Straight vertical string: 24% weight (0.52f to 0.76f, dead straight at newSafe angle)
                    SpawnCoinTrail(trailStartY, trailEndY, newSafe, newSafe, stringCount);
                }
                else
                {
                    // Curving string: 24% weight (0.76f to 1.00f, smoothly curves from previous safe angle towards newSafe)
                    float curveFrom = Mathf.LerpAngle(safeAngle, newSafe, 0.25f);
                    SpawnCoinTrail(trailStartY, trailEndY, curveFrom, newSafe, stringCount);
                }
            }
        }

        safeAngle = newSafe;
        nextRowY = y + gap;
    }

    void SpawnCoinTrail(float startY, float endY, float fromAngle, float toAngle, int preferredCount = 0)
    {
        float minY = Mathf.Max(startY, Mathf.Max(lastCoinY + UniformCoinSpacing, lastBonusY + BonusCoinMargin));
        float spanY = endY - minY;
        // Require at least 1.1m vertical span so coins only ever spawn in extended, clear strings/formations (never clumps or isolated pairs)
        if (spanY < 1.1f) return;

        // Trunk cylinder surface metric: distance ds^2 = dy^2 + (R * da_radians)^2
        const float trunkRadius = 0.603f;
        float deltaAngleDeg = Mathf.DeltaAngle(fromAngle, toAngle);
        float deltaAngleRad = deltaAngleDeg * Mathf.Deg2Rad;
        float arcDistance = trunkRadius * deltaAngleRad;
        float totalPathLength = Mathf.Sqrt(spanY * spanY + arcDistance * arcDistance);

        // Derive coin count directly from path length and UniformCoinSpacing to guarantee consistent spacing
        int count = Mathf.RoundToInt(totalPathLength / UniformCoinSpacing) + 1;
        if (preferredCount > 0)
        {
            count = Mathf.Min(count, preferredCount);
        }

        // Coins should only appear in extended strings / formations (minimum 4 coins). Never single coins or tight pairs.
        if (count < 4) return;

        int steps = count - 1;
        // Strict guard: ensure minimum vertical rise per step (at least 0.22m) so coins never cluster laterally
        if (spanY / steps < 0.22f)
        {
            steps = Mathf.FloorToInt(spanY / 0.22f);
            count = steps + 1;
            if (count < 4) return;
        }

        // Advance along the path in strictly uniform distance steps with guaranteed vertical progression
        float stepY = spanY / steps;
        float stepAngle = deltaAngleDeg / steps;

        var coinNodes = new List<TCPooled>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            float cy = minY + i * stepY;
            float ca = fromAngle + i * stepAngle;
            var c = Spawn(coinPool, "coin", cy, ca);
            if (c) coinNodes.Add(c);
            lastCoinY = cy;
        }

        if (coinNodes.Count > 0)
        {
            new TCCoinString(coinNodes);
        }
    }

    void SpawnBreatherCoinString(float y, float gap, float fromAngle, float toAngle)
    {
        float startY = Mathf.Max(y + 0.35f, Mathf.Max(lastCoinY + UniformCoinSpacing, lastBonusY + BonusCoinMargin));
        float endY = y + gap - 0.35f;
        if (endY - startY < 1.0f) return;

        float roll = Random.value;
        if (roll < 0.18f)
        {
            // Spiral string: 18% weight, randomly counter-clockwise (-1) or clockwise (+1)
            float spiralDir = (Random.value < 0.5f) ? -1f : 1f;
            SpawnCoinSpiral(startY, endY, fromAngle, 180f, spiralDir);
        }
        else if (roll < 0.45f)
        {
            // Zigzag string: 27% weight
            float zigzagAmp = 40f;
            SpawnCoinZigzag(startY, endY, fromAngle, zigzagAmp, 0);
        }
        else if (roll < 0.72f)
        {
            // Straight trail: 27% weight
            SpawnCoinTrail(startY, endY, fromAngle, fromAngle);
        }
        else
        {
            // Curving trail: 28% weight
            SpawnCoinTrail(startY, endY, fromAngle, toAngle);
        }
    }

    /// <summary>
    /// Spawns a string of coins that spirals around the tree cylinder.
    /// startAngle: starting angle around the tree trunk.
    /// totalTurnDeg: total angle to wind around the trunk (180 degrees for a half spiral loop).
    /// direction: +1 (clockwise) or -1 (counter-clockwise). If 0, randomly picks 50/50.
    /// </summary>
    public void SpawnCoinSpiral(float startY, float endY, float startAngle, float totalTurnDeg = 180f, float direction = 0f, int preferredCount = 0)
    {
        float minY = Mathf.Max(startY, Mathf.Max(lastCoinY + UniformCoinSpacing, lastBonusY + BonusCoinMargin));
        float spanY = endY - minY;
        if (spanY < 1.0f) return;

        const float trunkRadius = 0.603f;
        // Randomly choose counter-clockwise (-1) or clockwise (+1) when not explicitly set
        float dir;
        if (direction > 0.01f) dir = 1f;
        else if (direction < -0.01f) dir = -1f;
        else dir = (Random.value < 0.5f) ? -1f : 1f;

        float turnDeg = Mathf.Abs(totalTurnDeg);
        float deltaAngleRad = turnDeg * Mathf.Deg2Rad;
        float arcDistance = trunkRadius * deltaAngleRad;
        float totalPathLength = Mathf.Sqrt(spanY * spanY + arcDistance * arcDistance);

        // Derive coin count directly from 3D helical path length and UniformCoinSpacing
        int steps = Mathf.Max(5, Mathf.RoundToInt(totalPathLength / UniformCoinSpacing));
        if (preferredCount > 0)
        {
            steps = Mathf.Max(5, preferredCount - 1);
        }

        float stepY = spanY / steps;
        float stepAngle = (dir * turnDeg) / steps;

        var coinNodes = new List<TCPooled>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            float cy = minY + i * stepY;
            float ca = startAngle + i * stepAngle;
            var c = Spawn(coinPool, "coin", cy, ca);
            if (c) coinNodes.Add(c);
            lastCoinY = cy;
        }

        if (coinNodes.Count > 0)
        {
            new TCCoinString(coinNodes);
        }
    }

    public void SpawnCoinZigzag(float startY, float endY, float centerAngle, float amplitudeDeg = 40f, int count = 0)
    {
        float minY = Mathf.Max(startY, Mathf.Max(lastCoinY + UniformCoinSpacing, lastBonusY + BonusCoinMargin));
        float spanY = endY - minY;
        if (spanY < 1.1f || (count > 0 && count < 4)) return;

        const float trunkRadius = 0.603f;
        // Start zigzag direction randomly (-1 or +1)
        float dir = Random.value < 0.5f ? -1f : 1f;
        float cycles = (spanY >= 2.8f) ? 2f : 1f;
        float freq = Mathf.PI * 2f * cycles;

        // Discretize the continuous zigzag path at high resolution to measure true arc-length on the trunk cylinder
        const int Samples = 240;
        float[] sampleY = new float[Samples + 1];
        float[] sampleAngle = new float[Samples + 1];
        float[] cumDist = new float[Samples + 1];
        cumDist[0] = 0f;

        float prevY = minY;
        float prevAngle = centerAngle;
        sampleY[0] = prevY;
        sampleAngle[0] = prevAngle;

        for (int s = 1; s <= Samples; s++)
        {
            float t = (float)s / Samples;
            float cy = minY + t * spanY;
            float ca = centerAngle + Mathf.Sin(t * freq) * amplitudeDeg * dir;

            sampleY[s] = cy;
            sampleAngle[s] = ca;

            float dy = cy - prevY;
            float dAngleRad = Mathf.DeltaAngle(prevAngle, ca) * Mathf.Deg2Rad;
            float dArc = trunkRadius * dAngleRad;
            float ds = Mathf.Sqrt(dy * dy + dArc * dArc);

            cumDist[s] = cumDist[s - 1] + ds;
            prevY = cy;
            prevAngle = ca;
        }

        float totalPathLen = cumDist[Samples];
        if (totalPathLen < UniformCoinSpacing * 0.7f) return;

        // Determine number of steps matching UniformCoinSpacing (allowing dynamic expansion for wide zigzags)
        int steps = Mathf.Max(4, Mathf.RoundToInt(totalPathLen / UniformCoinSpacing));
        if (count > 0)
        {
            steps = Mathf.Min(steps, count - 1);
        }

        float targetSpacing = totalPathLen / steps;

        // Spawn coins along the zigzag trajectory with strictly uniform surface distance between consecutive coins
        int sampleIdx = 0;
        int sampleSafety = 0;
        var coinNodes = new List<TCPooled>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            float targetDist = i * targetSpacing;
            while (sampleIdx < Samples && cumDist[sampleIdx + 1] < targetDist && ++sampleSafety < 1000)
            {
                sampleIdx++;
            }

            float d0 = cumDist[sampleIdx];
            float d1 = (sampleIdx < Samples) ? cumDist[sampleIdx + 1] : d0;
            float segFrac = (d1 > d0) ? Mathf.Clamp01((targetDist - d0) / (d1 - d0)) : 0f;

            float coinY = Mathf.Lerp(sampleY[sampleIdx], sampleY[Mathf.Min(sampleIdx + 1, Samples)], segFrac);
            float coinAngle = Mathf.LerpAngle(sampleAngle[sampleIdx], sampleAngle[Mathf.Min(sampleIdx + 1, Samples)], segFrac);

            var c = Spawn(coinPool, "coin", coinY, coinAngle);
            if (c) coinNodes.Add(c);
            lastCoinY = coinY;
        }

        if (coinNodes.Count > 0)
        {
            new TCCoinString(coinNodes);
        }
    }

    public const float SpiderJumpHeight = 0.785f;
    public const float LongestArcSpan = 1.75f; // Canonical landing span reduced by 50% from 3.50m (matches single jump climb distance)

    /// <summary>
    /// Computes normalized jump trajectory height [0..1] at normalized flight progress t [0..1].
    /// In Subway Surfers and canonical platformers, the jump arc is a symmetric parabola:
    /// h(t) = 4 * t * (1 - t)
    /// - Launches from bark at t = 0 (h = 0)
    /// - Smoothly peaks at apex at t = 0.5 (h = 1.0)
    /// - Lands back on tree bark at t = 1.0 (h = 0)
    /// </summary>
    public static float EvaluateJumpTrajectory(float t)
    {
        t = Mathf.Clamp01(t);
        return 4.0f * t * (1.0f - t);
    }

    void SpawnCoinArc(float startY, float endY, float angle, float peakArcHeight = SpiderJumpHeight, int count = 8)
    {
        float minY = Mathf.Max(startY, Mathf.Max(lastCoinY + UniformCoinSpacing, lastBonusY + BonusCoinMargin));
        // Use the uniform canonical span (LongestArcSpan = 1.75m, 50% reduced) consistently across all arc strings
        float spanY = LongestArcSpan;
        if (count < 3) return;

        const float trunkRadius = 0.603f;
        float stepY = spanY / (count - 1);

        var coinNodes = new List<TCPooled>(count);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / (count - 1);
            float cy = minY + i * stepY;
            // Straight vertical line: angle is constant across all coins in the arc
            float ca = angle;

            // Canonical Subway Surfers symmetric parabolic jump arc:
            // - t = 0: height = 0 (on tree bark)
            // - t = 0.5: apex height = peakArcHeight (exact peak centered)
            // - t = 1.0: height = 0 (landing back on tree bark at farthest point)
            float normHeight = EvaluateJumpTrajectory(t);
            float r = trunkRadius + normHeight * peakArcHeight;

            var c = SpawnCoinAtRadius(cy, ca, r);
            if (c) coinNodes.Add(c);
            lastCoinY = cy;
        }

        if (coinNodes.Count > 0)
        {
            new TCCoinString(coinNodes);
        }
    }

    TCPooled SpawnCoinAtRadius(float y, float angle, float radius)
    {
        var p = Spawn(coinPool, "coin", y, angle);
        if (!p) return null;
        for (int i = 0; i < p.transform.childCount; i++)
        {
            var ch = p.transform.GetChild(i);
            ch.localPosition = new Vector3(0f, 0f, radius);
        }
        return p;
    }

    public void AttractCoins(Vector3 spiderPos, float maxMetresDiff, float maxMove)
    {
        float spiderY = spiderPos.y;
        float spiderAngle = Mathf.Atan2(spiderPos.x, spiderPos.z) * Mathf.Rad2Deg;
        float spiderRadius = Mathf.Sqrt(spiderPos.x * spiderPos.x + spiderPos.z * spiderPos.z);
        const float trunkRadius = 0.603f;
        float mpu = (C != null && C.metresPerUnit > 0f) ? C.metresPerUnit : 20f;

        for (int i = live.Count - 1; i >= 0; i--)
        {
            var p = live[i];
            if (p == null || !p.gameObject.activeSelf || p.kind != "coin") continue;

            Transform coinChild = (p.transform.childCount > 0) ? p.transform.GetChild(0) : p.transform;
            if (coinChild == null || !coinChild.gameObject.activeSelf)
            {
                p.Release();
                live.RemoveAt(i);
                continue;
            }

            float coinY = p.transform.position.y;
            float dy = spiderY - coinY;
            // Height distance converted to true game metres (1 world unit = 20m)
            float heightDiffMetres = Mathf.Abs(dy) * mpu;

            // Only attract coins when height distance is within maxMetresDiff (40m)
            if (heightDiffMetres > maxMetresDiff) continue;

            float coinAngle = p.transform.eulerAngles.y;
            float dAngle = Mathf.DeltaAngle(coinAngle, spiderAngle);
            float arc = trunkRadius * dAngle * Mathf.Deg2Rad;
            float dist = Mathf.Sqrt(dy * dy + arc * arc);

            bool webSwing = TCWebBonus.Instance && TCWebBonus.Instance.IsSwinging;

            // Check if coin has reached the spider -> collect it immediately!
            float collectDist = webSwing ? 0.65f : 0.45f;
            if (dist <= collectDist)
            {
                var coinItem = p.GetComponent<TCCoinItem>();
                Vector3 collectPos = p.transform.position;
                if (coinItem != null && coinItem.stringParent != null)
                {
                    coinItem.stringParent.OnCoinCollected(coinItem, collectPos);
                }

                coinChild.gameObject.SetActive(false);
                coinChild.localPosition = new Vector3(0f, 0f, 0.603f);
                coinChild.localRotation = Quaternion.Euler(0f, 0f, 90f);

                p.gameObject.SetActive(false);
                p.Release();
                live.RemoveAt(i);

                TCSfx.Play("coin", 0.55f);
                playerInteract.Instance?.OnCoinCollected();
                gameManager.Instance?.addCoin();
                playerInteract.OnEvent?.Invoke("coin", spiderPos);
                continue;
            }

            // Fly coin smoothly with curved acceleration: gentle drift from far, swooping curve closer in
            float tNear = Mathf.Clamp01(1f - (heightDiffMetres / maxMetresDiff)); // 0 when at 40m, 1 when at spider height
            float smoothSpeed = webSwing
                ? Mathf.Lerp(26.0f, 68.0f, tNear * tNear)
                : Mathf.Lerp(8.0f, 26.0f, tNear * tNear);
            float step = smoothSpeed * Time.deltaTime;

            // Smooth interpolation along height (Y)
            float moveRatio = Mathf.Clamp01(step / Mathf.Max(0.001f, dist));
            float newY = Mathf.MoveTowards(coinY, spiderY, step * Mathf.Clamp01(Mathf.Abs(dy) / Mathf.Max(0.001f, dist)));

            // Smooth angular tracking around cylinder trunk
            float angleSpeed = webSwing
                ? Mathf.Lerp(320f, 960f, tNear)
                : Mathf.Lerp(90f, 360f, tNear);
            float newAngle = Mathf.MoveTowardsAngle(coinAngle, spiderAngle, angleSpeed * Time.deltaTime);

            // Lift coin gently off bark along an arc as it glides in
            float targetR = Mathf.Max(trunkRadius, spiderRadius);
            float arcLift = Mathf.Sin(tNear * Mathf.PI) * 0.12f;
            float rLerp = webSwing ? Mathf.Clamp01(tNear * 1.15f) : tNear;
            float currentR = Mathf.Lerp(trunkRadius, targetR, rLerp) + arcLift;

            p.transform.position = new Vector3(0f, newY, 0f);
            p.transform.rotation = Quaternion.Euler(0f, newAngle, 0f);
            p.y = newY;
            coinChild.localPosition = new Vector3(0f, 0f, currentR);
        }
    }

    TCPooled Spawn(TCPool pool, string kind, float y, float angle)
    {
        if (pool == null) return null;
        var g = pool.Get(new Vector3(0, y, 0), Quaternion.Euler(0, angle, 0));
        if (!g) return null;
        var p = g.GetComponent<TCPooled>();
        if (!p) p = g.AddComponent<TCPooled>();
        p.pool = pool; p.kind = kind; p.y = y;

        var enemy = g.GetComponent<TCEnemy>();
        if (enemy)
        {
            enemy.pooled = p;
            enemy.Init(y, angle, Random.Range(35f, 60f), Random.Range(1.8f, 2.8f));
        }

        // re-enable children that were hidden on pickup
        for (int i = 0; i < g.transform.childCount; i++)
        {
            var ch = g.transform.GetChild(i);
            ch.gameObject.SetActive(true);
            if (kind == "coin")
            {
                ch.localPosition = new Vector3(0f, 0f, 0.603f);
                ch.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
            else if (kind == "webletter")
            {
                ch.localPosition = new Vector3(0f, 0f, 0.72f);
                ch.localRotation = Quaternion.identity;
            }
            else if (kind == "heart")
            {
                if (ch.CompareTag("health") || ch.name.IndexOf("Heart", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ch.localPosition = new Vector3(0f, -0.4105f, 0.6253f);
                    ch.localRotation = Quaternion.Euler(0f, 119.2f, 0f);
                    ch.localScale = new Vector3(3f, 3f, 3f);

                    var anim = ch.GetComponent<Animator>();
                    if (anim) anim.enabled = false;
                }
                else if (ch.name.IndexOf("CircularGlow", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                         ch.name.IndexOf("Circle", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ch.localPosition = new Vector3(0f, -0.105f, 0.5464f);
                    ch.localRotation = Quaternion.identity;
                    ch.localScale = new Vector3(0.8f, 0.8f, 0.8f);

                    var glow = ch.GetComponent<TCPickupGlow>();
                    if (glow)
                    {
                        glow.pulseSpeed = 0f;
                        glow.pulseMagnitude = 0f;
                    }
                }
            }
        }
        var cols = g.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
        {
            if (cols[i]) cols[i].enabled = true;
        }
        live.Add(p);
        return p;
    }

    public void OnTutorialFinished()
    {
        float py = player ? player.position.y : 0f;
        nextRowY = py + C.safeStartHeight;
        lastHazardY = py;
        lastBonusY = py;
    }

    static GameObject SafeCreateEnemy(System.Func<GameObject> factory)
    {
        try { return factory != null ? factory() : null; }
        catch (System.Exception e) { Debug.LogWarning("[TCTrack] Enemy prefab creation failed: " + e); return null; }
    }

    public TCPooled SpawnTutorialBranch(float y, float angle)
    {
        var b = Spawn(branchPool, "branch", y, angle);
        if (!b) return null;
        b.transform.rotation = Quaternion.Euler(0, angle, 0);
        var bv = b.GetComponent<TCBranchVariant>();
        if (!bv) bv = b.gameObject.AddComponent<TCBranchVariant>();
        bv.SetVariant(TCBranchVariant.FlowerType.Red);
        return b;
    }

    public TCWasp SpawnTutorialWasp(float y, float angle)
    {
        var p = Spawn(waspPool, "wasp", y, angle);
        if (!p) return null;
        var wasp = p.GetComponent<TCWasp>();
        if (wasp) wasp.Init(y, angle, 0f, 0f);
        return wasp;
    }

    public TCPooled SpawnTutorialBees(float y)
    {
        return Spawn(beePool, "bees", y, 0);
    }

    public TCSnake SpawnTutorialSnake(float y, float angle, int dir = 0, TCSnake.Variant variant = TCSnake.Variant.Green)
    {
        var p = Spawn(SnakePoolFor(variant) ?? snakePool, "snake", y, angle);
        var sn = p ? p.GetComponent<TCSnake>() : null;
        if (sn)
        {
            int spinDir = (dir != 0) ? dir : (Random.value < 0.5f ? 1 : -1);
            float th0 = angle * Mathf.Deg2Rad - spinDir * TCSnake.BodyLen / TCSnake.ArcPerRadian;
            float y0 = y + TCSnake.RisePerRadian * TCSnake.BodyLen / TCSnake.ArcPerRadian;
            sn.SetupHelix(th0, y0, spinDir, TCSnake.BodyLen);
        }
        return sn;
    }

    public const float SnakeUnlockMetres = 200f, SnakeMinSpacing = 25f, RedSnakeUnlockMetres = 1000f;
    public const string EnemyPrefabDir = "Enemies/Prefabs/";
    static GameObject LoadEnemyPrefab(string name) { var g = Resources.Load<GameObject>(EnemyPrefabDir + name); return g ? g : null; }
    TCPool SnakePoolFor(TCSnake.Variant v) => snakePools != null && snakePools.Length > (int)v ? snakePools[(int)v] : null;

    /// Green (normal) and yellow (slow) from the unlock; red (2.2x fast) joins at 2000m, 15% -> 35% of snakes as difficulty ramps.
    static TCSnake.Variant PickSnakeVariant(float metres, float d)
    {
        float red = metres >= RedSnakeUnlockMetres ? Mathf.Lerp(0.15f, 0.35f, d) : 0f;
        if (Random.value < red) return TCSnake.Variant.Red;
        return Random.value < 0.5f ? TCSnake.Variant.Yellow : TCSnake.Variant.Green;
    }

    /// Debug / capture: snake with its head at (y, angle).
    public TCSnake SpawnDebugSnake(float y, float angle, int dir, int variant)
    {
        var p = Spawn(SnakePoolFor((TCSnake.Variant)variant) ?? snakePool, "snake", y, angle);
        var sn = p ? p.GetComponent<TCSnake>() : null;
        if (sn) sn.SetupHelix(angle * Mathf.Deg2Rad - dir * TCSnake.BodyLen / TCSnake.ArcPerRadian, y + TCSnake.RisePerRadian * TCSnake.BodyLen / TCSnake.ArcPerRadian, dir, TCSnake.BodyLen);
        return sn;
    }

    /// Jump-clearance harness: a snake whose body MIDDLE crosses the lane at laneAngle exactly when a spider climbing
    /// at climbSpeed from yHit reaches it, T seconds from now. bandY = height of the band on that lane.
    public TCSnake SpawnDebugSnakeCrossing(float laneAngle, float yHit, float climbSpeed, float T, int variant, out float bandY)
    {
        bandY = yHit + climbSpeed * T;
        var p = Spawn(SnakePoolFor((TCSnake.Variant)variant) ?? snakePool, "snake", bandY, laneAngle);
        var sn = p ? p.GetComponent<TCSnake>() : null;
        if (!sn) return null;
        float sLane = TCSnake.BodyLen + sn.Speed * T - TCSnake.BodyLen * 0.5f;
        float th0 = laneAngle * Mathf.Deg2Rad - sLane / TCSnake.ArcPerRadian;
        // band centre = body centre-line height; the rings sit 0.07 behind the head and the hit spheres are on the centre line
        float y0 = bandY + TCSnake.RisePerRadian * sLane / TCSnake.ArcPerRadian;
        sn.SetupHelix(th0, y0, 1, TCSnake.BodyLen);
        return sn;
    }

    public TCSquirrel SpawnTutorialSquirrel(float y, float angle)
    {
        var p = Spawn(squirrelPool, "squirrel", y, angle);
        if (!p) return null;
        var squirrel = p.GetComponent<TCSquirrel>();
        if (squirrel) squirrel.Init(y, angle, 0f, 0f);
        return squirrel;
    }

    public TCPooled SpawnTutorialChilli(float y, float angle)
    {
        return Spawn(boostPool, "boost", y, angle);
    }

    public TCPooled SpawnTutorialCooldown(float y, float angle)
    {
        return Spawn(cooldownPool, "cooldown", y, angle);
    }

    public System.Collections.Generic.List<TCPooled> SpawnTutorialCoins(float startY, float angle, int count = 4, float spacing = UniformCoinSpacing)
    {
        var list = new System.Collections.Generic.List<TCPooled>(count);
        for (int i = 0; i < count; i++)
        {
            float cy = startY + i * spacing;
            var c = Spawn(coinPool, "coin", cy, angle);
            lastCoinY = cy;
            if (c) list.Add(c);
        }
        if (list.Count > 0)
        {
            new TCCoinString(list);
        }
        return list;
    }

    /// Called when the player collects a heart pickup (caps at MaxHeartsPerRun = 3 per run; missed hearts do not count).
    public static void OnHeartCollected()
    {
        if (Instance == null) return;
        Instance.heartsCollectedThisRun++;
        Instance.heartCurrentlyLive = false;
    }

    /// Capture helper: place a health pickup at a world Y / yaw so it can sit next to a letter.
    public TCPooled SpawnHeartNow(float y, float angle)
    {
        return Spawn(heartPool, "heart", y, angle);
    }

    void EnsureLetterPool()
    {
        if (letterPool != null) return;
        if (!FindObjectOfType<TCWebBonus>())
        {
            var wb = new GameObject("TCWebBonus");
            wb.AddComponent<TCWebBonus>();
        }
        var letterProto = TCWebBonus.CreateLetterPrefab(bonusParent, 'W');
        if (!letterProto)
        {
            Debug.LogWarning("[TCTrack] WEB letter prefab failed to build — letters will not spawn");
            return;
        }
        letterProto.SetActive(false);
        letterPool = new TCPool(letterProto, bonusParent, 4);
    }

    /// A letter scrolled past the player uncollected. Respawn the same letter
    /// (NextLetterToSpawn is unchanged until it is collected) after 8–12 s, guaranteed.
    void NoteMissedLetter(TCPooled p)
    {
        var web = TCWebBonus.Instance;
        if (web == null || !web.CanSpawnLetter(0f)) return;
        var letter = p ? p.GetComponentInChildren<TCWebLetter>(true) : null;
        if (letter && web.HasLetter(letter.letter)) return;
        letterMissRetry = true;
        letterEligible = false;
        nextLetterEligibleTime = Time.time + Random.Range(LetterMissRetryMin, LetterMissRetryMax);
        Debug.Log("[TCTrack] Missed WEB letter " + (letter ? letter.letter.ToString() : "?") +
                  " — retry in " + (nextLetterEligibleTime - Time.time).ToString("0.0") + "s");
    }

    bool TrySpawnLetter(float y, float angle, float metres)
    {
        EnsureLetterPool();
        var web = TCWebBonus.Instance;
        if (web == null)
        {
            var wb = FindObjectOfType<TCWebBonus>();
            if (!wb) wb = new GameObject("TCWebBonus").AddComponent<TCWebBonus>();
            web = wb;
        }
        if (web == null || letterPool == null) return false;
        if (!web.CanSpawnLetter(metres)) return false;
        char L = web.NextLetterToSpawn();
        var p = Spawn(letterPool, "webletter", y, angle);
        if (!p) return false;
        var letter = p.GetComponentInChildren<TCWebLetter>(true);
        if (letter)
        {
            letter.letter = L;
            letter.gameObject.name = "LetterItem";
        }
        TCWebBonus.ApplyLetterVisual(p.gameObject, L);
        p.gameObject.name = "WebLetter_" + L;
        web.MarkLetterSpawned(metres);
        Debug.Log("[TCTrack] Spawned WEB letter " + L + " at " + metres.ToString("0") + " m");
        return true;
    }

    /// Capture/debug: place a letter on the upcoming path using the real pool and prefab.
    public bool SpawnLetterNow()
    {
        if (!player || C == null) return false;
        // Place the letter on the upcoming stretch, in the player's current
        // facing lane, close enough to read in a normal-run screenshot.
        float ahead = 1.7f;
        float y = player.position.y + ahead;
        float metres = (pl ? pl.currentScore : 0f) + ahead * C.metresPerUnit;
        float ang = pl ? pl.CurrentYaw : TCPlayerAngle();
        letterEligible = true;
        bool ok = TrySpawnLetter(y, ang, metres);
        if (ok) { lastBonusY = y; letterEligible = false; }
        return ok;
    }

    public void ClearHazardsAhead(float worldDist)
    {
        if (!player) return;
        float py = player.position.y;
        ClearHazardsInRange(py - 8f, py + worldDist);
    }

    /// Release any live enemies (wasps, bees, squirrels) ahead while keeping branches & coins intact.
    public void ClearEnemiesAhead(float worldDist)
    {
        if (!player) return;
        float yMin = player.position.y - 4f;
        float yMax = player.position.y + worldDist;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var item = live[i];
            if (!item) { live.RemoveAt(i); continue; }
            if (item.y < yMin || item.y > yMax) continue;
            if (item.kind == "bees" || item.kind == "wasp" || item.kind == "squirrel" || item.kind == "snake")
            {
                item.Release();
                live.RemoveAt(i);
            }
        }
    }

    /// Release every live non-trunk item in [yMin, yMax] (world Y).
    public void ClearHazardsInRange(float yMin, float yMax)
    {
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var item = live[i];
            if (!item) { live.RemoveAt(i); continue; }
            if (item.kind == "trunk") continue;
            if (item.y >= yMin && item.y <= yMax)
            {
                if (item.kind == "webletter" && player && item.y < player.position.y)
                    NoteMissedLetter(item);
                if (item.kind == "heart") heartCurrentlyLive = false;
                item.Release();
                live.RemoveAt(i);
            }
        }
    }

    /// Push the next hazard row past a stretch of empty trunk (metres of climb).
    public void ReserveClearRun(float metres)
    {
        if (!player || C == null) return;
        float world = metres / Mathf.Max(0.01f, C.metresPerUnit);
        float until = player.position.y + world;
        clearUntilY = Mathf.Max(clearUntilY, until);
        nextRowY = Mathf.Max(nextRowY, until);
    }

}
