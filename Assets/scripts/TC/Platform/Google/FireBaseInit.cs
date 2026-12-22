#if !TALLCRAWL_META
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Firebase.Analytics;
using Firebase;
using Firebase.Extensions;

public class FireBaseInit : MonoBehaviour
{
    void Start()
    {
#if !UNITY_EDITOR
        // Single Firebase init shared with PushNotificationService (FirebaseBootstrap.ReadyTask).
        // A second CheckAndFixDependenciesAsync throws "Don't call other Firebase functions while CheckDependencies is running."
        FirebaseBootstrap.ReadyTask.ContinueWithOnMainThread(task =>
        {
            if (task.IsFaulted || task.IsCanceled)
            {
                UnityEngine.Debug.LogError("Firebase dependency check failed: " + (task.Exception != null ? task.Exception.GetBaseException().Message : "canceled"));
                return;
            }
            var dependencyStatus = task.Result;
            if (dependencyStatus == Firebase.DependencyStatus.Available)
            {
                Firebase.FirebaseApp app = Firebase.FirebaseApp.DefaultInstance;
                FirebaseAnalytics.SetAnalyticsCollectionEnabled(true);
                Debug.Log("FirebaseInitialized");
            }
            else
            {
                UnityEngine.Debug.LogError(System.String.Format(
                  "Could not resolve all Firebase dependencies: {0}", dependencyStatus));
            }
        });
#else
        Debug.Log("[FireBaseInit] Firebase disabled in Editor to prevent native runtime deadlock.");
#endif
    }

    public void SendCustomEvent(string logString)
    {
#if !UNITY_EDITOR
        FirebaseAnalytics.LogEvent(name: logString);
#endif
        Debug.Log("FireBase Log Sent: " + logString);
    }
}


#else
using UnityEngine;
public class FireBaseInit : MonoBehaviour { }
#endif
