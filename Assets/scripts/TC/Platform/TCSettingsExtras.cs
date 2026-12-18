using System;
using UnityEngine;

/// <summary>
/// Store builds add settings rows without editing the shared settings layout on every merge.
/// dev leaves these unset. The Quest branch registers the Stick / Motion control toggle.
/// </summary>
public static class TCSettingsExtras
{
    public static Action<RectTransform> BuildMenu;
    public static Action<RectTransform> BuildPause;
}
