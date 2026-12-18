/// <summary>Custom analytics events. Parameter values are strings, numbers, or bools.</summary>
public interface IStoreAnalyticsService
{
    void Log(string eventName, (string key, object value)[] parameters);
}
