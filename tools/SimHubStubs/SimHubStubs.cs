// Compile-only stubs. See SimHubStubs.csproj.
using System;
using System.Windows.Controls;
using System.Windows.Media;

namespace SimHub.Plugins
{
    public class PluginManager
    {
        public object GetPropertyValue(string propertyName) => null;
    }

    public interface IPlugin
    {
        PluginManager PluginManager { get; set; }
        void Init(PluginManager pluginManager);
        void End(PluginManager pluginManager);
    }

    public interface IDataPlugin : IPlugin
    {
        void DataUpdate(PluginManager pluginManager, ref GameReaderCommon.GameData data);
    }

    public interface IWPFSettingsV2 : IPlugin
    {
        ImageSource PictureIcon { get; }
        string LeftMenuTitle { get; }
        Control GetWPFSettingsControl(PluginManager pluginManager);
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class PluginDescriptionAttribute : Attribute { public PluginDescriptionAttribute(string description) { } }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class PluginAuthorAttribute : Attribute { public PluginAuthorAttribute(string author) { } }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class PluginNameAttribute : Attribute { public PluginNameAttribute(string name) { } }

    public static class PluginExtensions
    {
        public static T ReadCommonSettings<T>(this IPlugin plugin, string settingsName, Func<T> defaultValueProvider) => defaultValueProvider();
        public static void SaveCommonSettings<T>(this IPlugin plugin, string settingsName, T settings) { }
        public static void AttachDelegate<T>(this IPlugin plugin, string propertyName, Func<T> valueProvider) { }
        public static void AddAction(this IPlugin plugin, string actionName, Action<PluginManager, string> actionStart) { }
        public static void AddEvent(this IPlugin plugin, string eventName) { }
        public static void TriggerEvent(this IPlugin plugin, string eventName) { }
    }
}

namespace GameReaderCommon
{
    public class StatusDataBase
    {
        public double SpeedKmh { get; set; }
    }

    public class GameData
    {
        public bool GameRunning { get; set; }
        public bool GameInMenu { get; set; }
        public bool GameReplay { get; set; }
        public StatusDataBase NewData { get; set; }
        public StatusDataBase OldData { get; set; }
    }
}

namespace SimHub
{
    public interface ILogger
    {
        void Info(object message);
        void Warn(object message);
    }

    public static class Logging
    {
        public static ILogger Current { get; set; }
    }
}
