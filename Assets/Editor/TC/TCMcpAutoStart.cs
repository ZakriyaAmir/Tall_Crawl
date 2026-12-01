using UnityEditor;

/// <summary>
/// Ensures MCP for Unity is configured to auto-start whenever the project opens.
/// </summary>
[InitializeOnLoad]
public static class TCMcpAutoStart
{
    private const string AutoStartKey = "MCPForUnity.AutoStartOnLoad";
    private const string HttpConfirmedKey = "MCPForUnity.HttpServerLaunchConfirmed";

    static TCMcpAutoStart()
    {
        if (!EditorPrefs.GetBool(AutoStartKey, false))
            EditorPrefs.SetBool(AutoStartKey, true);
        if (!EditorPrefs.GetBool(HttpConfirmedKey, false))
            EditorPrefs.SetBool(HttpConfirmedKey, true);
    }
}
