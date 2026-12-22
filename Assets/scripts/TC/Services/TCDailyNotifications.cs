using System;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR && !TALLCRAWL_META
using Unity.Notifications.Android;
#endif

/// <summary>
/// Daily local notifications (Unity Mobile Notifications, com.unity.mobile.notifications), shown on the same
/// high-importance channel FCM uses (PushNotificationService.ChannelId) with the ic_stat_tallcrawl icon.
/// Every day in the player's LOCAL time:
///   12:00  daily reward ready (skipped today once the reward is claimed)
///   14:00  play reminder
///   19:00  play reminder (a different variant than 14:00)
/// Plus a leaderboard reset notification at every Play Games reset (07:00 UTC daily, Sunday 07:00 UTC weekly).
/// The next DaysAhead days are cancelled and rescheduled on start, pause, resume and after a daily claim, with a
/// random text variant per day, so the copy changes day to day. Times already passed today are skipped.
/// Scheduling is inexact (no exact-alarm permission); Android may deliver a few minutes late in Doze.
/// Remote pushes (campaigns, leaderboard "overtaken") still come through Firebase Messaging.
/// Logcat: adb logcat -s Unity | grep TCDailyNotif
/// </summary>
public sealed class TCDailyNotifications : MonoBehaviour
{
    const int DaysAhead = 7;
    const int IdBase = 71000;          // ids 71000 .. 71000 + DaysAhead*3 - 1
    const int SlotsPerDay = 3;
    const int ResetIdBase = IdBase + 500; // leaderboard reset notifications, one per day
    const int ResetHourUtc = 7;
    const string SmallIcon = "ic_stat_tallcrawl";
    const string LogPrefix = "[TCDailyNotif] ";

    // { title, body } — the user's own phrase is variant 0 of the reminders.
    static readonly string[][] RewardTexts =
    {
        new[] { "Your daily reward is ready! 🎁", "Claim today's free reward in Tall Crawl before it's gone." },
        new[] { "Free loot alert! 🕷️", "Your daily reward is waiting. Tap to claim it." },
        new[] { "Daily gift unlocked 🎉", "Grab today's coins and keep your streak alive!" },
        new[] { "Don't break the streak! 🔥", "Today's reward is ready to claim in Tall Crawl." },
    };

    // Play Games leaderboard resets: daily at 07:00 UTC, weekly at Sunday 07:00 UTC (fixed UTC, no DST).
    static readonly string[][] DailyResetTexts =
    {
        new[] { "New day, fresh leaderboard! 🏁", "Today's Tall Crawl board just reset. Claim the #1 spot today!" },
        new[] { "The daily board is wide open 🕷️", "Everyone starts at zero. Climb first, climb highest!" },
        new[] { "Fresh start, fresh scores ⬆️", "Today's leaderboard reset. Can you top it before tomorrow?" },
        new[] { "Daily leaderboard reset! 🔄", "A new race to the top begins now. Are you ready to climb higher than before?" },
    };

    static readonly string[][] WeeklyResetTexts =
    {
        new[] { "New week, new leaderboard! 🏆", "The weekly Tall Crawl board just reset. Take the #1 spot this week!" },
        new[] { "Weekly board reset 🕸️", "Seven days to become this week's top climber. Start now!" },
        new[] { "The weekly race is on 🧗", "Scores are back to zero. Climb your way to the top of the week!" },
        new[] { "Fresh week, empty podium 🥇", "Be the first name on this week's Tall Crawl leaderboard!" },
    };

    static readonly string[][] ReminderTexts =
    {
        new[] { "Tall Crawl 🕷️", "Are you ready to climb higher than before?" },
        new[] { "Your best climb is waiting 🧗", "Can you beat your record today? Start crawling!" },
        new[] { "The wall is calling 🕸️", "One more climb could be your highest ever." },
        new[] { "Time to climb! ⬆️", "Dodge, crawl and reach new heights in Tall Crawl." },
    };

    static TCDailyNotifications _instance;
    static bool _booted;
#if UNITY_ANDROID && !UNITY_EDITOR && !TALLCRAWL_META
    static bool _channelReady;
    int _lastOpenedId = -1;
#endif
    readonly System.Random _rng = new System.Random();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (_booted) return;
        _booted = true;
        var go = new GameObject(nameof(TCDailyNotifications));
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<TCDailyNotifications>();
    }

    /// <summary>Call after the daily reward is claimed so today's 12:00 reminder is dropped.</summary>
    public static void RescheduleNow(string reason)
    {
        if (_instance != null) _instance.Reschedule(reason);
    }

    void Start()
    {
        LogOpenedFromNotification();
        Reschedule("start");
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused) LogOpenedFromNotification();
        Reschedule(paused ? "pause" : "resume");
    }

    void Reschedule(string reason)
    {
#if UNITY_ANDROID && !UNITY_EDITOR && !TALLCRAWL_META
        try
        {
            if (TCAutomation.IsAutomatedRun()) return;
            if (!AndroidNotificationCenter.Initialize()) { Debug.Log(LogPrefix + "Initialize failed"); return; }
            EnsureChannel();

            for (int i = 0; i <= DaysAhead; i++)
                AndroidNotificationCenter.CancelScheduledNotification(ResetIdBase + i);
            for (int i = 0; i < DaysAhead * SlotsPerDay; i++)
                AndroidNotificationCenter.CancelScheduledNotification(IdBase + i);

            DateTime now = DateTime.Now;
            bool claimedToday = !TCSave.DailyAvailable(out _);
            int lastReward = -1, lastReminder = -1, scheduled = 0;

            for (int d = 0; d < DaysAhead; d++)
            {
                DateTime day = now.Date.AddDays(d);
                int baseId = IdBase + d * SlotsPerDay;

                int r = Pick(RewardTexts.Length, lastReward, -1);
                lastReward = r;
                if (!(d == 0 && claimedToday))
                    scheduled += Schedule(baseId, day.AddHours(12), RewardTexts[r], "daily_reward", now);

                int a = Pick(ReminderTexts.Length, lastReminder, -1);
                int b = Pick(ReminderTexts.Length, a, -1);
                lastReminder = b;
                scheduled += Schedule(baseId + 1, day.AddHours(14), ReminderTexts[a], "reminder_14", now);
                scheduled += Schedule(baseId + 2, day.AddHours(19), ReminderTexts[b], "reminder_19", now);
            }
            scheduled += ScheduleResets(now);
            Debug.Log(LogPrefix + "rescheduled " + scheduled + " notifications (" + reason + ", claimedToday=" + claimedToday
                + ", permission=" + AndroidNotificationCenter.UserPermissionToPost + ")");
        }
        catch (Exception e)
        {
            Debug.LogWarning(LogPrefix + "reschedule failed (" + e.Message + ")");
        }
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR && !TALLCRAWL_META
    /// One notification per Play Games reset instant over the next DaysAhead days. The instants are fixed UTC
    /// (07:00 UTC; Sunday 07:00 UTC is the weekly reset, which replaces the daily one that day), converted to a
    /// local DateTime only for the API, so they fire at the same absolute moment worldwide. If a reset lands within
    /// 15 minutes of the 12:00 local reward notification (e.g. UTC+5), it is pushed 5 minutes later.
    int ScheduleResets(DateTime nowLocal)
    {
        int count = 0, lastDaily = -1, lastWeekly = -1;
        DateTime todayUtc = DateTime.UtcNow.Date;
        for (int k = 0; k <= DaysAhead; k++)
        {
            var instantUtc = DateTime.SpecifyKind(todayUtc.AddDays(k).AddHours(ResetHourUtc), DateTimeKind.Utc);
            bool weekly = instantUtc.DayOfWeek == DayOfWeek.Sunday;
            DateTime fire = instantUtc.ToLocalTime();
            DateTime reward = fire.Date.AddHours(12);
            if (Math.Abs((fire - reward).TotalMinutes) <= 15) fire = fire.AddMinutes(5);
            string[] text;
            if (weekly) { int i = Pick(WeeklyResetTexts.Length, lastWeekly, -1); lastWeekly = i; text = WeeklyResetTexts[i]; }
            else { int i = Pick(DailyResetTexts.Length, lastDaily, -1); lastDaily = i; text = DailyResetTexts[i]; }
            count += Schedule(ResetIdBase + k, fire, text, weekly ? "lb_reset_weekly" : "lb_reset_daily", nowLocal);
        }
        return count;
    }
#endif

    int Pick(int count, int avoidA, int avoidB)
    {
        for (int tries = 0; tries < 8; tries++)
        {
            int i = _rng.Next(count);
            if (i != avoidA && i != avoidB) return i;
        }
        return _rng.Next(count);
    }

#if UNITY_ANDROID && !UNITY_EDITOR && !TALLCRAWL_META
    static void EnsureChannel()
    {
        if (_channelReady) return;
        // Same id as the FCM channel. If PushNotificationService already created it this only refreshes the
        // description; Android keeps the existing (high) importance.
        var channel = new AndroidNotificationChannel(PushNotificationService.ChannelId, "Tall Crawl",
            "Daily rewards, reminders and leaderboard alerts", Importance.High);
        AndroidNotificationCenter.RegisterNotificationChannel(channel);
        _channelReady = true;
    }

    static int Schedule(int id, DateTime fireTime, string[] text, string type, DateTime now)
    {
        if (fireTime <= now.AddMinutes(1)) return 0;
        var n = new AndroidNotification(text[0], text[1], fireTime)
        {
            SmallIcon = SmallIcon,
            ShouldAutoCancel = true,
            ShowInForeground = false,
            IntentData = type,
        };
        AndroidNotificationCenter.SendNotificationWithExplicitID(n, PushNotificationService.ChannelId, id);
        return 1;
    }

    void LogOpenedFromNotification()
    {
        try
        {
            if (!AndroidNotificationCenter.Initialize()) return;
            var data = AndroidNotificationCenter.GetLastNotificationIntent();
            if (data == null || data.Id == _lastOpenedId) return;
            _lastOpenedId = data.Id;
            string type = data.Notification.IntentData ?? "unknown";
            Debug.Log(LogPrefix + "opened from local notification " + data.Id + " (" + type + ")");
            TCServices.Log("local_notification_opened", ("type", (object)type));
        }
        catch (Exception e)
        {
            Debug.LogWarning(LogPrefix + "could not read notification intent (" + e.Message + ")");
        }
    }
#else
    void LogOpenedFromNotification() { }
#endif
}
